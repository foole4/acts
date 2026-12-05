using POE2Radar.Core.Game;
using POE2Radar.Core.Pathfinding;
using POE2Radar.Overlay.Input;
using NumVec2 = System.Numerics.Vector2;

namespace POE2Radar.Overlay.Plugins;

/// <summary>
/// Runs the character along one selected guidance line. The cursor is placed on the on-screen
/// route, never more than <c>radius</c> grid cells ahead, and the move key (Only Move, default Q)
/// is held until the end of the line or the stop hotkey. The route itself is still built by the
/// overlay; this plugin only follows it.
/// </summary>
internal sealed class RadarRoutePlugin : IRadarPlugin
{
    private readonly object _gate = new();
    private string _radiusText = "20";
    private string _keyText = "Q";
    private string _stopText = "F4";
    private string _status = "Выключен";
    private string _targetId = "";
    private bool _held;
    private ushort _heldVk;
    private bool _stopDown;
    private long _area;
    private long _waitStart;
    private NumVec2 _headingAnchor;
    private bool _hasAnchor;
    private (int x, int y)[]? _course;
    private Poe2Live.TerrainData? _terrain;
    private bool _hasWorld;
    private Vector3 _world;
    private bool _arrived;

    public bool Running { get { lock (_gate) return _targetId.Length > 0; } }
    public bool Arrived { get { lock (_gate) return _arrived; } }
    public bool YieldMove { get; set; }

    public void RequestStart(string id)
    {
        Enabled = true;
        lock (_gate) _arrived = false;
        Start(id);
    }

    public void CancelRun() => Disarm("Остановлено");

    public string Id => "radar";
    public string Title => "Radar";
    public string Summary =>
        "Автобег по линии маршрута. Кнопка «>» у цели в списке строит маршрут и ведёт персонажа: курсор едет по линии на экране, не дальше заданного радиуса (клетки сетки), и держится клавиша Only Move. В конце линии или по хоткею бег останавливается.";
    public bool Enabled { get; set; }
    public string Status { get { lock (_gate) return _status; } }
    /// <summary>Target id currently being run. Empty when the run is off. The legend highlights that row.</summary>
    public string ActiveId { get { lock (_gate) return _targetId; } }

    public IReadOnlyList<PluginField> Fields
    {
        get
        {
            lock (_gate) return
            [
                new("radius", "Радиус курсора (клетки сетки)", "text", _radiusText),
                new("key", "Клавиша бега (Only Move)", "text", _keyText),
                new("stop", "Хоткей остановки", "text", _stopText),
            ];
        }
    }

    public void SetField(string key, string value)
    {
        lock (_gate)
        {
            switch (key)
            {
                case "radius": _radiusText = value.Trim(); break;
                case "key": _keyText = value.Trim(); break;
                case "stop": _stopText = value.Trim(); break;
            }
        }
    }

    public bool Handles(int vk)
    {
        string stop;
        lock (_gate) stop = _stopText;
        return Enabled && TryHotkey(stop, out var key) && key == vk;
    }

    /// <summary>Select happened on the legend. Arms the run when the plugin is enabled.</summary>
    public void Start(string id)
    {
        if (string.IsNullOrEmpty(id)) return;
        lock (_gate)
        {
            if (!Enabled)
            {
                _status = "Включите плагин Radar на сайте";
                return;
            }
            _targetId = id;
            _waitStart = 0;
            _stopDown = true; // a key already held must be released before it can stop the run
            _status = "Строю маршрут";
        }
    }

    /// <summary>Called on the render thread just before <see cref="Tick"/> with this frame's route and ground.</summary>
    public void Prepare(IReadOnlyList<POE2Radar.Overlay.SelectedPath> paths, Poe2Live.TerrainData? terrain, Vector3? playerWorld)
    {
        string id;
        lock (_gate) id = _targetId;
        (int x, int y)[]? course = null;
        if (id.Length > 0)
        {
            foreach (var path in paths)
            {
                if (!string.Equals(path.Id, id, StringComparison.Ordinal)) continue;
                course = path.Points.Count == 0 ? null : path.Points.ToArray();
                break;
            }
        }
        _course = course;
        _terrain = terrain;
        _hasWorld = playerWorld is { } w && float.IsFinite(w.X) && float.IsFinite(w.Y) && float.IsFinite(w.Z);
        _world = playerWorld ?? default;
    }

    public void Release() => Disarm("Выключен");

    public void Tick(Poe2LiveReader live, IReadOnlyList<Poe2Live.EntityDot> entities, PluginFrame frame)
    {
        string id, radiusText, keyText, stopText;
        lock (_gate)
        {
            id = _targetId;
            radiusText = _radiusText;
            keyText = _keyText;
            stopText = _stopText;
        }
        void Set(string status) { lock (_gate) _status = status; }

        if (!Enabled)
        {
            if (id.Length > 0) Disarm("Выключен");
            else Set("Выключен");
            return;
        }

        if (TryHotkey(stopText, out var stopVk))
        {
            var down = GameInput.IsDown(stopVk);
            var edge = down && !_stopDown;
            _stopDown = down;
            if (edge && id.Length > 0 && stopVk != AutoMapPlugin.ClaimedVk && !AutoFollowerPlugin.Claims(stopVk))
            {
                Disarm("Остановлено хоткеем");
                return;
            }
        }

        if (id.Length == 0)
        {
            _area = frame.AreaHash;
            Set("Включите и нажмите «>» у цели");
            return;
        }

        if (frame.AreaHash != _area)
        {
            _area = frame.AreaHash;
            _hasAnchor = false;
            Disarm("Смена зоны");
            return;
        }

        if (!frame.InputEnabled) { Lift(); Set("Пауза (F8)"); return; }
        if (!frame.InGame) { Lift(); Set("Не в зоне"); return; }
        if (!frame.Focused) { Lift(); Set("Окно игры не в фокусе"); return; }
        if (!TryKey(keyText, out var moveVk)) { Lift(); Set("Клавиша бега — одна буква или цифра"); return; }

        if (frame.LocalPlayer != 0)
        {
            var life = live.PlayerVitals(frame.LocalPlayer);
            if (life is { HpCur: <= 0 })
            {
                Lift();
                Set("Персонаж мёртв — бег на паузе");
                return;
            }
        }

        var course = _course;
        if (course is null || course.Length == 0)
        {
            Lift();
            var now = Environment.TickCount64;
            if (_waitStart == 0) _waitStart = now;
            if (now - _waitStart > 8000)
            {
                Disarm("Маршрута нет");
                return;
            }
            Set("Строю маршрут");
            return;
        }
        _waitStart = 0;

        var player = frame.PlayerGrid;
        var heading = TravelHeading(player);
        if (!AimPoint(player, heading, course, ParseRadius(radiusText), out var aim, out var atEnd))
        {
            Disarm("Маршрута нет");
            return;
        }
        if (atEnd)
        {
            Disarm("Конец маршрута");
            return;
        }
        if (YieldMove)
        {
            Lift();
            Set("Пауза — подбор лута");
            return;
        }

        var playerZ = _hasWorld ? _world.Z : 0f;
        PlaceCursor(frame, aim, player, playerZ);
        if (!_held || _heldVk != moveVk)
        {
            if (_held) Lift();
            GameInput.KeyDown(moveVk);
            _held = true;
            _heldVk = moveVk;
        }
        var ahead = NumVec2.Distance(player, aim);
        Set($"Бегу по линии, курсор впереди на {ahead:0} клеток");
    }

    /// <summary>
    /// Point on the remaining route, <paramref name="radius"/> grid cells ahead of the player.
    /// Waypoints the player has already passed — along the next leg, or behind the way they are
    /// moving — are skipped, so a missed key point does not turn the cursor around.
    /// <paramref name="atEnd"/> when the player is already on the last cell.
    /// </summary>
    private static bool AimPoint(NumVec2 player, NumVec2 heading, (int x, int y)[] pts, float radius, out NumVec2 aim, out bool atEnd)
    {
        atEnd = false;
        aim = player;
        if (pts.Length == 0) return false;
        var last = new NumVec2(pts[^1].x, pts[^1].y);
        if (NumVec2.Distance(player, last) <= 3f)
        {
            aim = last;
            atEnd = true;
            return true;
        }

        var i = 0;
        var moving = heading.LengthSquared() > 1f;
        while (i < pts.Length - 1)
        {
            var a = new NumVec2(pts[i].x, pts[i].y);
            var b = new NumVec2(pts[i + 1].x, pts[i + 1].y);
            var outgoing = b - a;
            var passedLeg = outgoing.LengthSquared() > 1e-3f && NumVec2.Dot(player - a, outgoing) > 0f;
            // The point is already more than 2 cells behind the way the character is running.
            var passedMove = moving && NumVec2.Dot(player - a, heading) > 2f * heading.Length();
            if (passedLeg || passedMove) { i++; continue; }
            break;
        }

        var prev = player;
        var left = radius;
        for (; i < pts.Length; i++)
        {
            var next = new NumVec2(pts[i].x, pts[i].y);
            var seg = next - prev;
            var len = seg.Length();
            if (len < 0.05f) { prev = next; continue; }
            if (len >= left)
            {
                aim = prev + seg * (left / len);
                return true;
            }
            left -= len;
            prev = next;
        }
        aim = last;
        return true;
    }

    private void PlaceCursor(PluginFrame frame, NumVec2 aimGrid, NumVec2 playerGrid, float playerZ)
    {
        var wx = aimGrid.X * GridConstants.GridToWorld;
        var wy = aimGrid.Y * GridConstants.GridToWorld;
        var z = _terrain is null
            ? playerZ
            : GroundHeight.At(_terrain, (int)MathF.Round(aimGrid.X), (int)MathF.Round(aimGrid.Y), playerGrid.X, playerGrid.Y, playerZ);
        var world = new Vector3 { X = wx, Y = wy, Z = z };

        float sx, sy;
        if (!(frame.Camera is { Length: >= 16 } m) || !Project(m, world, frame.Width, frame.Height, out sx, out sy))
        {
            var dx = aimGrid.X - playerGrid.X;
            var dy = aimGrid.Y - playerGrid.Y;
            var md = MapProjection.GridDeltaToMapDelta(new Vector2 { X = dx, Y = dy }, 1f);
            var len = MathF.Sqrt(md.X * md.X + md.Y * md.Y);
            var reach = MathF.Min(frame.Width, frame.Height) * 0.42f;
            if (len < 0.001f || reach < 1f)
            {
                sx = frame.Width / 2f;
                sy = frame.Height / 2f;
            }
            else
            {
                sx = frame.Width / 2f + md.X / len * reach;
                sy = frame.Height / 2f + md.Y / len * reach;
            }
        }

        var margin = 12f;
        sx = Math.Clamp(sx, margin, MathF.Max(margin, frame.Width - margin));
        sy = Math.Clamp(sy, margin, MathF.Max(margin, frame.Height - margin));
        GameInput.MoveMouse(frame.OriginX + (int)sx, frame.OriginY + (int)sy);
    }

    private static bool Project(float[] m, Vector3 w, int width, int height, out float sx, out float sy)
    {
        var cw = w.X * m[3] + w.Y * m[7] + w.Z * m[11] + m[15];
        if (cw <= 0.05f || width <= 0 || height <= 0) { sx = sy = 0; return false; }
        var cxp = w.X * m[0] + w.Y * m[4] + w.Z * m[8] + m[12];
        var cyp = w.X * m[1] + w.Y * m[5] + w.Z * m[9] + m[13];
        sx = (cxp / cw / 2f + 0.5f) * width;
        sy = (0.5f - cyp / cw / 2f) * height;
        return true;
    }

    /// <summary>Direction of the last few grid cells of travel. A single frame is too short to tell.</summary>
    private NumVec2 TravelHeading(NumVec2 player)
    {
        if (!_hasAnchor)
        {
            _headingAnchor = player;
            _hasAnchor = true;
            return NumVec2.Zero;
        }
        var heading = player - _headingAnchor;
        if (heading.LengthSquared() > 16f)
            _headingAnchor = player - NumVec2.Normalize(heading) * 2f;
        return heading;
    }

    private void Disarm(string status)
    {
        Lift();
        _hasAnchor = false;
        lock (_gate)
        {
            _targetId = "";
            _arrived = status == "Конец маршрута";
            _status = status;
            _waitStart = 0;
        }
    }

    private void Lift()
    {
        if (!_held) return;
        GameInput.KeyUp(_heldVk);
        _held = false;
    }

    private static float ParseRadius(string text)
        => float.TryParse(text, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var n)
            ? Math.Clamp(n, 2f, 200f)
            : 20f;

    private static bool TryKey(string text, out ushort vk)
    {
        vk = 0;
        if (text.Length != 1) return false;
        var c = char.ToUpperInvariant(text[0]);
        if (c is >= 'A' and <= 'Z') { vk = c; return true; }
        if (c is >= '0' and <= '9') { vk = c; return true; }
        return false;
    }

    private static bool TryHotkey(string text, out int vk)
    {
        vk = 0;
        text = (text ?? "").Trim();
        if (text.Length == 1)
        {
            var c = char.ToUpperInvariant(text[0]);
            if (c is >= 'A' and <= 'Z' or >= '0' and <= '9') { vk = c; return true; }
            return false;
        }
        if (text.Length >= 2 && (text[0] == 'F' || text[0] == 'f') && int.TryParse(text[1..], out var n) && n is >= 1 and <= 12)
        {
            vk = 0x70 + n - 1;
            return true;
        }
        return false;
    }
}
