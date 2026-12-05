using System.Text.Json;
using IOPath = System.IO.Path;
using POE2Radar.Core.Game;
using POE2Radar.Core.Pathfinding;
using POE2Radar.Overlay.Input;
using POE2Radar.Overlay.Navigation;
using NumVec2 = System.Numerics.Vector2;

namespace POE2Radar.Overlay.Plugins;

/// <summary>
/// Finds a world label (a portal name, a sign, any ground text), runs to it, and left-clicks
/// only once the character is close enough. Two hotkeys: the nearest label, or the first
/// label that matches the saved list.
/// </summary>
internal sealed class SignsPlugin : IRadarPlugin, IEditorPlugin
{
    private sealed record Entry(string Text, bool Exact, bool Hot);

    private readonly FollowChase _chase;
    private readonly object _gate = new();
    private readonly List<Entry> _entries = [new("Portal to", false, false)];
    private string _radiusText = "20";
    private string _keyText = "Q";
    private string _hotNear = "F2";
    private string _hotList = "F3";
    private string _hotPick = "F1";
    private string _status = "Выключен";
    private bool _enabled;

    private string _mode = "";          // "" idle, "near", "list"
    private nint _el;
    private string _text = "";
    private int _phase;                 // 0 approach, 1 aim, 2 down, 3 up
    private long _phaseAt;
    private bool _held;
    private ushort _heldVk;
    private bool _ownClick;
        private bool _nearDown, _listDown, _pickDown;
    private long _area;
    private List<Poe2Live.GroundLabel> _labels = [];
    private bool _haveScan;
    private string? _storePath;
    private DateTime _storeStamp;
    private long _storeCheck;
    private NumVec2 _headingAnchor;
    private bool _hasAnchor;
    private Poe2Live.TerrainData? _terrain;
    private bool _hasWorld;
    private Vector3 _world;
    private (int x, int y)[]? _shown;

    public SignsPlugin(FollowChase chase) => _chase = chase;

    public string Id => "signs";
    public string Title => "Надписи";
    public string Editor => "signs";
    public string Summary => "Три хоткея. Ближайшая надпись, весь список, или только фразы, отмеченные для отдельного хоткея. Лут не трогает — его подбирает Автолут. Клик только когда персонаж уже рядом.";
    public bool Enabled { get => _enabled; set => _enabled = value; }
    public string Status { get { lock (_gate) return _status; } }
    public (int x, int y)[]? ShownRoute => _shown;
    public bool Running => _mode.Length > 0;
    private bool _pickReq;

    /// <summary>Start the "checked phrases" run. Does not toggle off if that run is already active.</summary>
    public void RequestPick() => _pickReq = true;

    public void CancelRun() => Stop("Стоп");

    public IReadOnlyList<PluginField> Fields
    {
        get
        {
            lock (_gate) return
            [
                new("radius", "Дистанция клика (клетки, 0 = как только на экране)", "text", _radiusText),
                new("key", "Клавиша бега", "text", _keyText),
                new("hotNear", "Хоткей: ближайшая надпись", "text", _hotNear),
                new("hotList", "Хоткей: по списку", "text", _hotList),
                new("hotPick", "Хоткей: только отмеченные", "text", _hotPick),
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
                case "hotNear": _hotNear = value.Trim(); break;
                case "hotList": _hotList = value.Trim(); break;
                case "hotPick": _hotPick = value.Trim(); break;
            }
        }
    }

    public object Panel()
    {
        lock (_gate) return new
        {
            radius = _radiusText,
            key = _keyText,
            hotNear = _hotNear,
            hotList = _hotList,
            hotPick = _hotPick,
            entries = _entries.Select(e => new { text = e.Text, exact = e.Exact, hot = e.Hot }).ToArray(),
            file = _storePath ?? "",
        };
    }

    public void ApplyPanel(JsonElement panel)
    {
        lock (_gate)
        {
            if (panel.TryGetProperty("radius", out var radius)) _radiusText = radius.GetString()?.Trim() ?? _radiusText;
            if (panel.TryGetProperty("key", out var key)) _keyText = key.GetString()?.Trim() ?? _keyText;
            if (panel.TryGetProperty("hotNear", out var near)) _hotNear = near.GetString()?.Trim() ?? _hotNear;
            if (panel.TryGetProperty("hotList", out var list)) _hotList = list.GetString()?.Trim() ?? _hotList;
            if (panel.TryGetProperty("hotPick", out var pick)) _hotPick = pick.GetString()?.Trim() ?? _hotPick;
            if (panel.TryGetProperty("entries", out var entries) && entries.ValueKind == JsonValueKind.Array)
            {
                _entries.Clear();
                foreach (var el in entries.EnumerateArray())
                {
                    var text = el.TryGetProperty("text", out var t) ? t.GetString()?.Trim() ?? "" : "";
                    if (text.Length == 0) continue;
                    var exact = el.TryGetProperty("exact", out var ex) && ex.ValueKind == JsonValueKind.True;
                    var hot = el.TryGetProperty("hot", out var h) && h.ValueKind == JsonValueKind.True;
                    _entries.Add(new Entry(text, exact, hot));
                }
            }
        }
    }

    public void LoadStore(string directory)
    {
        try
        {
            _storePath = IOPath.Combine(directory, "signs.json");
            if (!File.Exists(_storePath)) { SaveStore(directory); return; }
            using var doc = JsonDocument.Parse(File.ReadAllText(_storePath));
            ApplyPanel(doc.RootElement);
            _storeStamp = File.GetLastWriteTimeUtc(_storePath);
        }
        catch { /* a broken file keeps the defaults */ }
    }

    public void SaveStore(string directory)
    {
        try
        {
            Directory.CreateDirectory(directory);
            var path = IOPath.Combine(directory, "signs.json");
            List<Entry> entries;
            lock (_gate) entries = _entries.ToList();
            var json = JsonSerializer.Serialize(new
            {
                entries = entries.Select(e => new { text = e.Text, exact = e.Exact, hot = e.Hot }).ToArray(),
            }, new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(path, json);
            _storePath = path;
            _storeStamp = File.GetLastWriteTimeUtc(path);
        }
        catch { /* the dashboard can save again */ }
    }

    /// <summary>World thread. Refreshes the label snapshot and reloads signs.json if the file changed on disk.</summary>
    public void Ingest(List<Poe2Live.GroundLabel> labels)
    {
        ReloadStoreIfChanged();
        lock (_gate) { _labels = labels; _haveScan = true; }
    }

    private void ReloadStoreIfChanged()
    {
        var path = _storePath;
        if (string.IsNullOrEmpty(path)) return;
        var now = Environment.TickCount64;
        if (now - _storeCheck < 1000) return;
        _storeCheck = now;
        DateTime stamp;
        try { stamp = File.GetLastWriteTimeUtc(path); }
        catch { return; }
        if (stamp == _storeStamp) return;
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(path));
            ApplyPanel(doc.RootElement);
            _storeStamp = stamp;
        }
        catch { /* keep the list already in memory */ }
    }

    public bool Handles(int vk)
    {
        string near, list, pick;
        lock (_gate) { near = _hotNear; list = _hotList; pick = _hotPick; }
        return _enabled && ((TryHotkey(near, out var a) && a == vk) || (TryHotkey(list, out var b) && b == vk) || (TryHotkey(pick, out var c) && c == vk));
    }

    public void Prepare(Poe2Live.TerrainData? terrain, Vector3? playerWorld)
    {
        _terrain = terrain;
        _hasWorld = playerWorld is { } w && float.IsFinite(w.X) && float.IsFinite(w.Y) && float.IsFinite(w.Z);
        _world = playerWorld ?? default;
    }

    public void Release() => Stop("Выключен");

    public void Tick(Poe2LiveReader live, IReadOnlyList<Poe2Live.EntityDot> entities, PluginFrame frame)
    {
        string radiusText, keyText, hotNear, hotList, hotPick;
        List<Entry> entries;
        lock (_gate)
        {
            radiusText = _radiusText;
            keyText = _keyText;
            hotNear = _hotNear;
            hotList = _hotList;
            hotPick = _hotPick;
            entries = _entries.ToList();
        }
        void Set(string status) { lock (_gate) _status = status; }

        if (frame.AreaHash != _area)
        {
            _area = frame.AreaHash;
            lock (_gate) { _labels = []; _haveScan = false; }
            if (_mode.Length > 0) Stop("Смена зоны");
        }

        var nearEdge = Edge(hotNear, ref _nearDown) && !AutoMapPlugin.Taken(hotNear) && !AutoFollowerPlugin.Taken(hotNear);
        var listEdge = Edge(hotList, ref _listDown) && !AutoMapPlugin.Taken(hotList) && !AutoFollowerPlugin.Taken(hotList);
        var pickEdge = Edge(hotPick, ref _pickDown) && !AutoMapPlugin.Taken(hotPick) && !AutoFollowerPlugin.Taken(hotPick);
        if (_pickReq)
        {
            _pickReq = false;
            if (_enabled && frame.InputEnabled && frame.Focused && frame.InGame) Begin("pick", force: true);
        }
        if (_enabled && frame.InputEnabled && frame.Focused && frame.InGame)
        {
            if (nearEdge) Begin("near");
            else if (pickEdge) Begin("pick");
            else if (listEdge) Begin("list");
        }

        if (!_enabled) { Stop("Выключен"); return; }
        if (_mode.Length == 0)
        {
            lock (_gate) if (_status == "Выключен") _status = "F2 ближайшая, F1 отмеченные, F3 весь список";
            return;
        }
        if (!frame.InputEnabled) { Lift(); OwnClick(false); Set("Пауза (F8)"); return; }
        if (!frame.InGame || !frame.UiReady) { Lift(); OwnClick(false); Set("Не в зоне"); return; }
        if (!frame.Focused) { Lift(); OwnClick(false); Set("Окно игры не в фокусе"); return; }
        if (!TryKey(keyText, out var moveVk)) { Stop("Клавиша бега — одна буква или цифра"); return; }

        if (frame.LocalPlayer != 0)
        {
            var life = live.PlayerVitals(frame.LocalPlayer);
            if (life is { HpCur: <= 0 }) { Lift(); OwnClick(false); Set("Персонаж мёртв — пауза"); return; }
        }

        if (_phase > 0)
        {
            Click(frame, live);
            return;
        }

        if (!Refresh(live, frame, entries, out var sx, out var sy, out var gx, out var gy, out var onScreen, out var grounded))
        {
            Lift();
            _shown = null;
            _chase.SetTarget(false, 0, 0);
            Set(!_haveScan
                ? "Ищу надписи…"
                : _mode == "pick" ? "Среди отмеченных такой надписи нет"
                : _mode == "list" ? "В списке такой надписи нет" : "Надписей на земле нет");
            return;
        }

        var radius = ParseRadius(radiusText);
        var player = frame.PlayerGrid;
        var dist = MathF.Sqrt((gx - player.X) * (gx - player.X) + (gy - player.Y) * (gy - player.Y));
        if (!grounded)
        {
            if (!(radius <= 0f && onScreen))
            {
                Lift();
                _shown = null;
                _chase.SetTarget(false, 0, 0);
                Set($"Вижу «{_text}», но не понимаю расстояние до неё");
                return;
            }
        }
        var arrived = radius <= 0f ? onScreen : grounded && dist <= radius;
        if (arrived)
        {
            Lift();
            _shown = null;
            _chase.SetTarget(false, 0, 0);
            _phase = 1;
            _phaseAt = Environment.TickCount64;
            OwnClick(true);
            GameInput.MoveMouse(frame.OriginX + (int)sx, frame.OriginY + (int)sy);
            Set($"Рядом с «{_text}» — кликаю");
            return;
        }

        _chase.SetTarget(true, gx, gy);
        var pts = _chase.Points;
        _shown = pts.Length > 1 ? pts : null;
        var aim = new NumVec2(gx, gy);
        if (pts.Length > 1) AimAlong(player, TravelHeading(player), pts, out aim);
        Place(frame, aim, player);
        Hold(moveVk);
        Set(pts.Length > 1
            ? $"Бегу к «{_text}» — {dist:0} клеток"
            : $"Бегу к «{_text}» — {dist:0} клеток, маршрут ещё строится");
    }

    private void Begin(string mode, bool force = false)
    {
        if (!force && _mode == mode && _phase == 0)
        {
            Stop("Остановлено");
            return;
        }
        Stop("");
        _mode = mode;
        _phase = 0;
        _el = 0;
        _text = "";
        lock (_gate) _status = mode switch
        {
            "list" => "Ищу по списку",
            "pick" => "Ищу отмеченные",
            _ => "Ищу ближайшую надпись",
        };
    }

    private void Click(PluginFrame frame, Poe2LiveReader live)
    {
        if (_el != 0 && live.TryUiElementRect(_el, frame.Width, frame.Height, out var x, out var y, out var w, out var h, _text))
            GameInput.MoveMouse(frame.OriginX + (int)(x + w / 2f), frame.OriginY + (int)(y + h / 2f));

        var now = Environment.TickCount64;
        if (_phase == 1)
        {
            if (now - _phaseAt < 60) return;
            GameInput.LeftDown();
            _phase = 2;
            _phaseAt = now;
            return;
        }
        if (_phase == 2)
        {
            if (now - _phaseAt < 70) return;
            GameInput.LeftUp();
            var text = _text;
            Stop($"Кликнул: {text}");
        }
    }

    /// <summary>Lock onto one label and report its screen center plus a ground-grid estimate.</summary>
    private bool Refresh(Poe2LiveReader live, PluginFrame frame, List<Entry> entries,
        out float sx, out float sy, out int gx, out int gy, out bool onScreen, out bool grounded)
    {
        sx = sy = 0f;
        gx = gy = 0;
        onScreen = false;
        grounded = false;
        List<Poe2Live.GroundLabel> labels;
        lock (_gate) labels = _labels;

        if (_el != 0 && live.TryUiElementRect(_el, frame.Width, frame.Height, out var x, out var y, out var w, out var h, _text)
            && PlaceOf(frame, x, y, w, h, out sx, out sy, out gx, out gy, out onScreen, out grounded))
            return true;

        _el = 0;
        (nint el, string text, float rank) best = default;
        var any = false;
        foreach (var label in labels)
        {
            if (label.Item != 0) continue;
            if (label.Text.Length is < 2 or > 80) continue;
            if (_mode == "list" && !entries.Any(e => Hit(label.Text, e))) continue;
            if (_mode == "pick" && !entries.Any(e => e.Hot && Hit(label.Text, e))) continue;
            if (!live.TryUiElementRect(label.El, frame.Width, frame.Height, out var lx, out var ly, out var lw, out var lh, null)) continue;
            if (lw > 500f || lh > 200f) continue;
            if (!PlaceOf(frame, lx, ly, lw, lh, out _, out _, out var lgx, out var lgy, out var labelOnScreen, out var labelGrounded)) continue;
            if (!labelGrounded && !labelOnScreen) continue;
            var rank = MathF.Abs(lgx - frame.PlayerGrid.X) + MathF.Abs(lgy - frame.PlayerGrid.Y);
            if (!labelGrounded) rank += 100000f;
            if (_mode is "list" or "pick")
            {
                var exact = entries.Any(e => e.Exact && label.Text.Equals(e.Text, StringComparison.OrdinalIgnoreCase));
                if (exact) rank -= 10000f;
            }
            if (!any || rank < best.rank)
            {
                any = true;
                best = (label.El, label.Text, rank);
            }
        }
        if (!any) return false;
        _el = best.el;
        _text = best.text ?? "";
        return live.TryUiElementRect(_el, frame.Width, frame.Height, out var fx, out var fy, out var fw, out var fh, _text)
               && PlaceOf(frame, fx, fy, fw, fh, out sx, out sy, out gx, out gy, out onScreen, out grounded);
    }

    private bool PlaceOf(PluginFrame frame, float x, float y, float w, float h,
        out float sx, out float sy, out int gx, out int gy, out bool onScreen, out bool grounded)
    {
        sx = x + w / 2f;
        sy = y + h / 2f;
        gx = (int)MathF.Round(frame.PlayerGrid.X);
        gy = (int)MathF.Round(frame.PlayerGrid.Y);
        onScreen = sx >= 0f && sy >= 0f && sx < frame.Width && sy < frame.Height;
        grounded = false;
        var z = _hasWorld ? _world.Z : 0f;
        if (frame.Camera is not { Length: >= 16 } m || !Unproject(m, sx, sy, z, frame.Width, frame.Height, out var wx, out var wy))
            return onScreen;
        var ratio = Poe2.WorldToGridRatio;
        if (ratio <= 0f) return onScreen;
        var ngx = wx / ratio;
        var ngy = wy / ratio;
        if (!float.IsFinite(ngx) || !float.IsFinite(ngy)) return onScreen;
        if (MathF.Abs(ngx - frame.PlayerGrid.X) > 1500f || MathF.Abs(ngy - frame.PlayerGrid.Y) > 1500f) return onScreen;
        gx = (int)MathF.Round(ngx);
        gy = (int)MathF.Round(ngy);
        grounded = true;
        return true;
    }

    private static bool Hit(string label, Entry entry)
        => entry.Exact
            ? label.Equals(entry.Text, StringComparison.OrdinalIgnoreCase)
            : label.Contains(entry.Text, StringComparison.OrdinalIgnoreCase);

    private static bool Unproject(float[] m, float sx, float sy, float z, int width, int height, out float wx, out float wy)
    {
        wx = wy = 0f;
        if (width <= 0 || height <= 0) return false;
        var ndcX = (sx / width - 0.5f) * 2f;
        var ndcY = (0.5f - sy / height) * 2f;
        var a00 = m[0] - ndcX * m[3];
        var a01 = m[4] - ndcX * m[7];
        var b0 = ndcX * (z * m[11] + m[15]) - (z * m[8] + m[12]);
        var a10 = m[1] - ndcY * m[3];
        var a11 = m[5] - ndcY * m[7];
        var b1 = ndcY * (z * m[11] + m[15]) - (z * m[9] + m[13]);
        var det = a00 * a11 - a01 * a10;
        if (MathF.Abs(det) < 1e-6f) return false;
        wx = (b0 * a11 - a01 * b1) / det;
        wy = (a00 * b1 - b0 * a10) / det;
        return float.IsFinite(wx) && float.IsFinite(wy);
    }

    private static bool AimAlong(NumVec2 player, NumVec2 heading, (int x, int y)[] pts, out NumVec2 aim)
    {
        const float radius = 20f;
        aim = player;
        if (pts.Length == 0) return false;
        var last = new NumVec2(pts[^1].x, pts[^1].y);
        if (NumVec2.Distance(player, last) <= 3f) { aim = last; return true; }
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
            if (len >= left) { aim = prev + seg * (left / len); return true; }
            left -= len;
            prev = next;
        }
        aim = last;
        return true;
    }

    private NumVec2 TravelHeading(NumVec2 player)
    {
        if (!_hasAnchor) { _headingAnchor = player; _hasAnchor = true; return NumVec2.Zero; }
        var heading = player - _headingAnchor;
        if (heading.LengthSquared() > 16f)
            _headingAnchor = player - NumVec2.Normalize(heading) * 2f;
        return heading;
    }

    private void Place(PluginFrame frame, NumVec2 aimGrid, NumVec2 playerGrid)
    {
        var playerZ = _hasWorld ? _world.Z : 0f;
        var wx = aimGrid.X * GridConstants.GridToWorld;
        var wy = aimGrid.Y * GridConstants.GridToWorld;
        var z = _terrain is null
            ? playerZ
            : GroundHeight.At(_terrain, (int)MathF.Round(aimGrid.X), (int)MathF.Round(aimGrid.Y), playerGrid.X, playerGrid.Y, playerZ);
        var world = new Vector3 { X = wx, Y = wy, Z = z };
        float sx, sy;
        if (!(frame.Camera is { Length: >= 16 } cam) || !Project(cam, world, frame.Width, frame.Height, out sx, out sy))
        {
            var dx = aimGrid.X - playerGrid.X;
            var dy = aimGrid.Y - playerGrid.Y;
            var md = MapProjection.GridDeltaToMapDelta(new Vector2 { X = dx, Y = dy }, 1f);
            var len = MathF.Sqrt(md.X * md.X + md.Y * md.Y);
            var reach = MathF.Min(frame.Width, frame.Height) * 0.42f;
            if (len < 0.001f || reach < 1f) { sx = frame.Width / 2f; sy = frame.Height / 2f; }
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

    private void Hold(ushort vk)
    {
        if (_phase > 0) return;
        if (!_held || _heldVk != vk)
        {
            if (_held) Lift();
            GameInput.KeyDown(vk);
            _held = true;
            _heldVk = vk;
        }
    }

    private void Stop(string status)
    {
        Lift();
        OwnClick(false);
        _shown = null;
        _chase.SetTarget(false, 0, 0);
        _mode = "";
        _phase = 0;
        _el = 0;
        _hasAnchor = false;
        if (status.Length > 0) lock (_gate) _status = status;
    }

    private void Lift()
    {
        if (!_held) return;
        GameInput.KeyUp(_heldVk);
        _held = false;
    }

    private void OwnClick(bool on)
    {
        if (on) { GameInput.HoldClickThrough = true; _ownClick = true; }
        else if (_ownClick) { GameInput.HoldClickThrough = false; _ownClick = false; }
    }

    private static bool Edge(string hotkey, ref bool wasDown)
    {
        var down = TryHotkey(hotkey, out var vk) && GameInput.IsDown(vk);
        var edge = down && !wasDown;
        wasDown = down;
        return edge;
    }

    private static float ParseRadius(string text)
        => float.TryParse(text, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var n)
            ? Math.Clamp(n, 0f, 200f)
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
