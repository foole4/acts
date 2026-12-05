using POE2Radar.Core.Game;
using POE2Radar.Core.Pathfinding;
using POE2Radar.Overlay.Input;
using POE2Radar.Overlay.Navigation;
using NumVec2 = System.Numerics.Vector2;

namespace POE2Radar.Overlay.Plugins;

/// <summary>
/// Follows another character the way a move-skill follow does: put the cursor on them
/// (or toward them when they are off screen) and hold the move key. Releases the key when
/// they are close, missing, the game loses focus, or F8 is off.
/// </summary>
internal sealed class FollowerPlugin : IRadarPlugin
{
    private readonly object _gate = new();
    private readonly Dictionary<nint, string> _names = new();
    private readonly FollowChase _chase;
    private string _target = "";
    private string _keyText = "Q";
    private string _stopText = "15";
    private string _far = "straight";
    private string _status = "Off";
    private long _area;
    private bool _held;
    private ushort _heldVk;
    private NumVec2 _headingAnchor;
    private bool _hasAnchor;
    private Poe2Live.TerrainData? _terrain;
    private bool _hasWorld;
    private Vector3 _world;
    private (int x, int y)[]? _shown;

    public FollowerPlugin(FollowChase chase) => _chase = chase;

    /// <summary>Waypoints the follower is running this frame, so the overlay can draw the line. Null when it is sticking to the leader or standing.</summary>
    public (int x, int y)[]? ShownRoute => _shown;

    public string Id => "follower";
    public string Title => "Follower";
    public string Summary => "Пока цель на экране, курсор держится на ней и зажата клавиша бега. Если цель пропала с экрана: бежать по прямой, бежать по построенному маршруту или остановиться.";
    public bool Enabled { get; set; }
    /// <summary>Lift the move key for this frame so loot, a sign, or a teleport can use the cursor. The target stays.</summary>
    public bool Yield { get; set; }
    public string Status { get { lock (_gate) return _status; } }
    /// <summary>Character name typed on the dashboard. Read by the party-teleport plugin.</summary>
    public string TargetName { get { lock (_gate) return _target; } }

    public IReadOnlyList<PluginField> Fields
    {
        get
        {
            lock (_gate) return
            [
                new("name", "Character name", "text", _target),
                new("key", "Move key", "text", _keyText),
                new("stop", "Stop distance (grids)", "text", _stopText),
                new("far", "Если цель не на экране", "select", _far, "straight=По прямой|route=По маршруту|stop=Остановиться"),
            ];
        }
    }

    public void SetField(string key, string value)
    {
        lock (_gate)
        {
            switch (key)
            {
                case "name": _target = value.Trim(); break;
                case "key": _keyText = value.Trim(); break;
                case "stop": _stopText = value.Trim(); break;
                case "far":
                    _far = value.Equals("route", StringComparison.OrdinalIgnoreCase) ? "route"
                        : value.Equals("stop", StringComparison.OrdinalIgnoreCase) ? "stop"
                        : "straight";
                    break;
            }
        }
    }

    public void Release()
    {
        _shown = null;
        _chase.SetTarget(false, 0, 0);
        Lift();
    }

    /// <summary>Render thread, just before <see cref="Tick"/>. Ground for the route cursor.</summary>
    public void Prepare(Poe2Live.TerrainData? terrain, Vector3? playerWorld)
    {
        _terrain = terrain;
        _hasWorld = playerWorld is { } w && float.IsFinite(w.X) && float.IsFinite(w.Y) && float.IsFinite(w.Z);
        _world = playerWorld ?? default;
    }

    public void Tick(Poe2LiveReader live, IReadOnlyList<Poe2Live.EntityDot> entities, PluginFrame frame)
    {
        string target, keyText, stopText, far;
        var zoned = false;
        lock (_gate)
        {
            target = _target;
            keyText = _keyText;
            stopText = _stopText;
            far = _far;
            if (frame.AreaHash != _area) { _area = frame.AreaHash; _names.Clear(); _hasAnchor = false; zoned = true; }
        }
        if (zoned) StopChase();
        void Set(string status) { lock (_gate) _status = status; }

        if (!Enabled) { StopChase(); Lift(); Set("Off"); return; }
        if (!frame.InputEnabled) { StopChase(); Lift(); Set("Paused (F8)"); return; }
        if (!frame.InGame) { StopChase(); Lift(); Set("Not in a zone"); return; }
        if (!frame.Focused) { StopChase(); Lift(); Set("Paused (PoE2 not focused)"); return; }
        if (target.Length == 0) { StopChase(); Lift(); Set("Type the character name"); return; }
        if (!TryKey(keyText, out var vk)) { StopChase(); Lift(); Set("Move key must be one letter or digit"); return; }
        if (Yield) { StopChase(); Lift(); Set("Пауза"); return; }

        Poe2Live.EntityDot? found = null;
        foreach (var e in entities)
        {
            if (e.Category != Poe2Live.EntityCategory.Player) continue;
            if (!_names.TryGetValue(e.Address, out var name))
            {
                name = live.PlayerName(e.Address);
                if (name.Length > 0) _names[e.Address] = name;
            }
            if (name.Length == 0 || !name.Equals(target, StringComparison.OrdinalIgnoreCase)) continue;
            found = e;
            break;
        }

        if (found is not { } hit)
        {
            StopChase();
            Lift();
            Set($"No character named \"{target}\" in this zone");
            return;
        }

        var world = hit.World;
        if (live.TryWorld(hit.Address, out var liveWorld)) world = liveWorld;
        var dx = hit.Grid.X - frame.PlayerGrid.X;
        var dy = hit.Grid.Y - frame.PlayerGrid.Y;
        if (live.TryWorld(hit.Address, out _))
        {
            // Grid on the snapshot is from the last world pass. Recompute from the live feet.
            var ratio = Poe2.WorldToGridRatio;
            if (ratio > 0)
            {
                dx = world.X / ratio - frame.PlayerGrid.X;
                dy = world.Y / ratio - frame.PlayerGrid.Y;
            }
        }
        var dist = MathF.Sqrt(dx * dx + dy * dy);
        var stop = ParseStop(stopText);
        var keep = _held ? stop * 0.7f : stop;
        if (dist <= keep)
        {
            StopChase();
            Lift();
            Set($"Close to {target} — {dist:0} grids, move key up");
            return;
        }

        if (OnScreen(frame, world, out var sx, out var sy))
        {
            StopChase();
            MoveClamped(frame, sx, sy);
            Hold(vk);
            Set($"Following {target} — {dist:0} grids, holding {keyText}");
            return;
        }

        if (far == "stop")
        {
            StopChase();
            Lift();
            Set($"\"{target}\" не на экране — стою");
            return;
        }

        if (far != "route")
        {
            StopChase();
            Aim(frame, world, dx, dy);
            Hold(vk);
            Set($"Following {target} — {dist:0} grids, по прямой");
            return;
        }

        var gx = (int)MathF.Round(frame.PlayerGrid.X + dx);
        var gy = (int)MathF.Round(frame.PlayerGrid.Y + dy);
        _chase.SetTarget(true, gx, gy);
        var pts = _chase.Points;
        _shown = pts.Length > 1 ? pts : null;
        // Run straight at the leader while the route is still being built, instead of standing on "Строю маршрут".
        if (pts.Length > 1 && AimAlong(frame.PlayerGrid, TravelHeading(frame.PlayerGrid), pts, out var aim, out _))
        {
            var playerZ = _hasWorld ? _world.Z : 0f;
            PlaceOnRoute(frame, aim, frame.PlayerGrid, playerZ);
            Hold(vk);
            Set($"Бегу по маршруту к {target} — {dist:0} клеток");
            return;
        }
        Aim(frame, world, dx, dy);
        Hold(vk);
        Set($"Бегу к {target} — {dist:0} клеток, маршрут строится");
    }

    private void StopChase()
    {
        _shown = null;
        _chase.SetTarget(false, 0, 0);
    }

    private void Hold(ushort vk)
    {
        if (!_held || _heldVk != vk)
        {
            if (_held) Lift();
            GameInput.KeyDown(vk);
            _held = true;
            _heldVk = vk;
        }
    }

    /// <summary>True when the leader's feet project inside the game window.</summary>
    private static bool OnScreen(PluginFrame frame, Vector3 world, out float sx, out float sy)
    {
        sx = sy = 0f;
        if (frame.Camera is not { Length: >= 16 } m || frame.Width <= 0 || frame.Height <= 0) return false;
        if (!Project(m, world, frame.Width, frame.Height, out sx, out sy)) return false;
        return sx >= 0f && sy >= 0f && sx < frame.Width && sy < frame.Height;
    }

    private static void MoveClamped(PluginFrame frame, float sx, float sy)
    {
        var margin = 12f;
        sx = Math.Clamp(sx, margin, MathF.Max(margin, frame.Width - margin));
        sy = Math.Clamp(sy, margin, MathF.Max(margin, frame.Height - margin));
        GameInput.MoveMouse(frame.OriginX + (int)sx, frame.OriginY + (int)sy);
    }

    private static void Aim(PluginFrame frame, Vector3 world, float dx, float dy)
    {
        float sx, sy;
        if (frame.Camera is { Length: >= 16 } m && Project(m, world, frame.Width, frame.Height, out sx, out sy))
        {
            // On-screen (or past the edge). Clamp below keeps the cursor inside the game window.
        }
        else
        {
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
        var maxX = MathF.Max(margin, frame.Width - margin);
        var maxY = MathF.Max(margin, frame.Height - margin);
        sx = Math.Clamp(sx, margin, maxX);
        sy = Math.Clamp(sy, margin, maxY);
        GameInput.MoveMouse(frame.OriginX + (int)sx, frame.OriginY + (int)sy);
    }

    /// <summary>Window-relative pixels. False when the point is behind the camera.</summary>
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

    /// <summary>Cursor on the route, at most 20 grid cells ahead. Passed key points are skipped.</summary>
    private static bool AimAlong(NumVec2 player, NumVec2 heading, (int x, int y)[] pts, out NumVec2 aim, out bool atEnd)
    {
        const float radius = 20f;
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

    private void PlaceOnRoute(PluginFrame frame, NumVec2 aimGrid, NumVec2 playerGrid, float playerZ)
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
        MoveClamped(frame, sx, sy);
    }

    private void Lift()
    {
        if (!_held) return;
        GameInput.KeyUp(_heldVk);
        _held = false;
    }

    private static bool TryKey(string text, out ushort vk)
    {
        vk = 0;
        if (text.Length != 1) return false;
        var c = char.ToUpperInvariant(text[0]);
        if (c is >= 'A' and <= 'Z') { vk = c; return true; }
        if (c is >= '0' and <= '9') { vk = c; return true; }
        return false;
    }

    private static float ParseStop(string text)
        => float.TryParse(text, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var n) && n >= 1f
            ? n : 15f;
}
