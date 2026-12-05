using POE2Radar.Core.Game;
using POE2Radar.Overlay.Input;

namespace POE2Radar.Overlay.Plugins;

/// <summary>
/// Two hotkeys on the open atlas. The first clicks the camera icon that recenters on the character.
/// The second does that, then left-clicks the nearest map the character can run on the shortest route
/// to a chosen target (Unique, Citadel, a map name, …). The route is the same node graph the atlas
/// overlay uses. Blue tiles are unlocked and not yet run; green tiles are already run; the yellow tile
/// is the one the character is standing on.
/// </summary>
internal sealed class AtlasPlugin : IRadarPlugin
{
    private readonly object _gate = new();
    private string _hotkey = "H";
    private string _go = "F2";
    private string _targets = "Unique";
    private string _radius = "200";
    private string _drag = "400";
    private bool _stones = true;
    private bool _tablets = true;
    private string _status = "Выключен";
    private bool _enabled;
    private bool _hotDown;
    private bool _goDown;
    private int _phase;
    private int _mode; // 1 = center only, 2 = center then click the route node
    private long _phaseAt;
    private bool _mouseDown;
    private bool _ownClick;
    private float _x, _y, _w, _h;
    private float _sx, _sy, _ex, _ey;
    private float _lastDist;
    private int _stall;
    private int _strokes;
    private int _miss;
    private int _panSide = 1;
    private int _dragSign = 1;
    private nint _node;
    private string _step = "";
    private string _portal = "";
    private (int X, int Y) _goal;
    private bool _haveGoal;
    private string _goalTargets = "";
    private string _label = "";
    private nint _labelEl;
    private long _area;
    private List<Poe2Live.GroundLabel> _labels = [];
    private bool _haveLabels;
    private bool _ctrl;
    private nint _plate;
    private float _px, _py, _pw, _ph;
    private float _aimX, _aimY;
    private long _uiAt;
    private int _put;
    private int _putTries;
    private readonly List<(int X, int Y, int Stack, bool Tablet)> _puts = new();
    private const ushort Ctrl = 0x11;

    public string Id => "atlas";
    public string Title => "Atlas";
    public string Summary => "F1 ставит камеру на персонажа. F2 доводит узел к центру, кликает его, вставляет Waystone и жмёт Traverse, затем кликает портал с именем этого узла.";
    public bool Enabled { get => _enabled; set => _enabled = value; }
    public string Status { get { lock (_gate) return _status; } }

    public IReadOnlyList<PluginField> Fields
    {
        get
        {
            lock (_gate) return
            [
                new("hotkey", "Хоткей центра", "text", _hotkey),
                new("go", "Хоткей перехода", "text", _go),
                new("radius", "Радиус клика, px", "text", _radius),
                new("drag", "Радиус перетаскивания, px", "text", _drag),
                new("targets", "Цели", "text", _targets),
                new("stones", "Вставлять Waystone", "text", _stones ? "1" : "0"),
                new("tablets", "Вставлять таблички", "text", _tablets ? "1" : "0"),
            ];
        }
    }

    public void SetField(string key, string value)
    {
        lock (_gate)
        {
            if (key == "hotkey") _hotkey = value.Trim();
            else if (key == "go") _go = value.Trim();
            else if (key == "radius") _radius = value.Trim();
            else if (key == "drag") _drag = value.Trim();
            else if (key == "targets") _targets = value.Trim();
            else if (key == "stones") _stones = On(value);
            else if (key == "tablets") _tablets = On(value);
        }
    }

    public bool Handles(int vk)
    {
        string hot, go;
        lock (_gate) { hot = _hotkey; go = _go; }
        return _enabled && ((TryHotkey(hot, out var a) && a == vk) || (TryHotkey(go, out var b) && b == vk));
    }

    public bool Busy => _phase != 0 || _goReq;
    public bool StepOk { get; private set; }
    private bool _goReq;

    public void RequestStart()
    {
        Enabled = true;
        StepOk = false;
        _goReq = true;
    }

    public void CancelStep()
    {
        _goReq = false;
        if (_phase != 0) Stop("Остановлено");
    }

    public void Ingest(List<Poe2Live.GroundLabel> labels)
    {
        lock (_gate) { _labels = labels; _haveLabels = true; }
    }

    public void Release() => Stop("Выключен");

    public void Tick(Poe2LiveReader live, IReadOnlyList<Poe2Live.EntityDot> entities, PluginFrame frame)
    {
        string hotkey, go, targets, radiusText, dragText;
        bool stones, tablets;
        lock (_gate) { hotkey = _hotkey; go = _go; targets = _targets; radiusText = _radius; dragText = _drag; stones = _stones; tablets = _tablets; }
        var clickR = Px(radiusText, 200f);
        var dragR = Px(dragText, 400f);
        void Set(string status) { lock (_gate) _status = status; }

        if (frame.AreaHash != _area)
        {
            var changed = _area != 0;
            _area = frame.AreaHash;
            lock (_gate) { _labels = []; _haveLabels = false; }
            if (changed && _phase >= 30) Stop("Смена зоны");
        }

        if (!_enabled) { Stop("Выключен"); return; }
        if (!frame.InputEnabled) { Halt(); Set("Пауза (F8) — включи ввод, потом хоткей"); return; }
        if (!frame.InGame || !frame.UiReady || !frame.Focused)
        {
            Halt();
            Set(frame.Focused ? "Не в зоне" : "Окно игры не в фокусе");
            return;
        }
        if (frame.LocalPlayer != 0)
        {
            var life = live.PlayerVitals(frame.LocalPlayer);
            if (life is { HpCur: <= 0 }) { Halt(); Set("Персонаж мёртв — пауза"); return; }
        }

        var centerEdge = Edge(hotkey, ref _hotDown) && !AutoMapPlugin.Taken(hotkey) && !AutoFollowerPlugin.Taken(hotkey);
        var goEdge = Edge(go, ref _goDown) && !AutoMapPlugin.Taken(go) && !AutoFollowerPlugin.Taken(go);
        var same = SameKey(hotkey, go);
        if (_phase > 0 && (goEdge || (centerEdge && !same)))
        {
            Stop("Остановлено");
            return;
        }
        if (_phase >= 30) { EnterPortal(live, frame); return; }
        if (_phase >= 20) { Launch(live, frame, tablets); return; }

        if (_phase == 0)
        {
            if (goEdge || _goReq)
            {
                _goReq = false;
                if (frame.Atlas == null) { Set("Атлас ещё не готов"); return; }
                if (!string.Equals(_goalTargets, targets, StringComparison.Ordinal))
                {
                    _haveGoal = false;
                    _goalTargets = targets;
                }
                if (!TryPick(frame.Atlas, frame.InGameState, targets, _haveGoal, _goal, out var chosen, out _node, out _step, out _portal, out var why))
                {
                    Set(why);
                    return;
                }
                _goal = chosen;
                _haveGoal = true;
                if (!Aim(live, frame, camera: true)) { Set("Иконка персонажа на атласе не видна"); return; }
                _mode = 2;
                _stall = 0;
                _strokes = 0;
                _miss = 0;
                _lastDist = 0f;
                _panSide = 1;
                _dragSign = 1;
                Begin(1, "Центрирую камеру");
                return;
            }
            if (centerEdge && !same)
            {
                if (!Aim(live, frame, camera: true)) { Set("Иконка персонажа на атласе не видна"); return; }
                _mode = 1;
                Begin(1, "Кликаю иконку персонажа");
                return;
            }
            lock (_gate) if (_status is "Выключен" or "Остановлено") _status = hotkey + " — центр, " + go + " — ближайший узел к " + targets;
            return;
        }

        var now = Environment.TickCount64;
        if (_phase is 1 or 2)
        {
            if (!Aim(live, frame, camera: true)) { Stop("Иконка персонажа пропала"); return; }
            GameInput.MoveMouse(frame.OriginX + (int)(_x + _w / 2f), frame.OriginY + (int)(_y + _h / 2f));
            if (_phase == 1)
            {
                if (now - _phaseAt < 60) return;
                GameInput.LeftDown();
                _mouseDown = true;
                _phase = 2;
                _phaseAt = now;
                return;
            }
            if (now - _phaseAt < 70) return;
            GameInput.LeftUp();
            _mouseDown = false;
            if (_mode == 1) { Stop("Кликнул иконку персонажа"); return; }
            _phase = 3;
            _phaseAt = now;
            Set("Жду, пока камера встанет на персонажа");
            return;
        }

        if (_phase == 3)
        {
            if (now - _phaseAt < 450) return;
            _phase = 6;
        }

        if (_phase == 6)
        {
            if (!NodeBox(live, frame))
            {
                if (++_miss < 8) return;
                Stop("Не вижу положение узла на атласе");
                return;
            }
            _miss = 0;
            var dist = DistCenter(frame);
            if (dist <= clickR && OnScreen(frame))
            {
                GameInput.MoveMouse(frame.OriginX + (int)(_x + _w / 2f), frame.OriginY + (int)(_y + _h / 2f));
                _phase = 4;
                _phaseAt = now;
                Set("Кликаю " + _step);
                return;
            }
            if (_strokes >= 28)
            {
                Stop("Не удалось подвести узел к центру (" + (int)dist + " px)");
                return;
            }
            if (_lastDist > 0f && dist > _lastDist - 12f) _stall++;
            else _stall = 0;
            if (_stall >= 3) { _panSide = -_panSide; _dragSign = -_dragSign; _stall = 0; }
            _lastDist = dist;
            if (!PlanDrag(frame, dragR))
            {
                Stop("Нет свободного места, чтобы тянуть карту");
                return;
            }
            _strokes++;
            GameInput.MoveMouse(frame.OriginX + (int)_sx, frame.OriginY + (int)_sy);
            _phase = 10;
            _phaseAt = now;
            Set("Тяну карту к узлу, " + (int)dist + " px от центра");
            return;
        }

        if (_phase == 10)
        {
            GameInput.MoveMouse(frame.OriginX + (int)_sx, frame.OriginY + (int)_sy);
            if (now - _phaseAt < 40) return;
            GameInput.LeftDown();
            _mouseDown = true;
            _phase = 12;
            _phaseAt = now;
            return;
        }

        if (_phase == 12)
        {
            var t = (now - _phaseAt) / 220f;
            if (t > 1f) t = 1f;
            var mx = _sx + (_ex - _sx) * t;
            var my = _sy + (_ey - _sy) * t;
            GameInput.MoveMouse(frame.OriginX + (int)mx, frame.OriginY + (int)my);
            if (t < 1f) return;
            GameInput.LeftUp();
            _mouseDown = false;
            _phase = 13;
            _phaseAt = now;
            return;
        }

        if (_phase == 13)
        {
            if (now - _phaseAt < 140) return;
            _phase = 6;
            return;
        }

        if (!Aim(live, frame, camera: false) || DistCenter(frame) > clickR)
        {
            _phase = 6;
            return;
        }
        GameInput.MoveMouse(frame.OriginX + (int)(_x + _w / 2f), frame.OriginY + (int)(_y + _h / 2f));
        if (_phase == 4)
        {
            if (now - _phaseAt < 60) return;
            GameInput.LeftDown();
            _mouseDown = true;
            _phase = 5;
            _phaseAt = now;
            return;
        }
        if (now - _phaseAt < 70) return;
        GameInput.LeftUp();
        _mouseDown = false;
        if (_mode == 2 && stones)
        {
            _puts.Clear();
            _put = 0;
            _putTries = 0;
            _plate = 0;
            _phase = 20;
            _phaseAt = Environment.TickCount64;
            lock (_gate) _status = "Жду окно карты";
            return;
        }
        Stop("Кликнул " + _step, ok: true);
    }

    /// <summary>The map device and the backpack are open. Ctrl+click a Waystone, then any tablets, then Traverse.</summary>
    private void Launch(Poe2LiveReader live, PluginFrame frame, bool tablets)
    {
        var now = Environment.TickCount64;
        void Set(string status) { lock (_gate) _status = status; }

        if (_phase == 20)
        {
            if (now - _phaseAt > 5000) { Stop("Окно карты не открылось"); return; }
            if (now - _uiAt < 180) return;
            _uiAt = now;
            if (!live.TryMapLaunchUi(frame.InGameState, frame.Width, frame.Height, out var ui)) return;
            if (!live.TryReadMainBag(frame.AreaInstance, out var bag) || bag.Columns != 12 || bag.Rows != 5)
            {
                Set("Жду рюкзак 12×5");
                return;
            }
            Poe2Live.BagItem? stone = null;
            foreach (var it in bag.Items.OrderBy(i => i.Y).ThenBy(i => i.X))
                if (stone == null && IsWaystone(it)) stone = it;
            if (stone == null) { Stop("В рюкзаке нет Waystone"); return; }
            _puts.Clear();
            _puts.Add((stone.Value.X, stone.Value.Y, stone.Value.Stack, false));
            if (tablets)
            {
                var n = 0;
                foreach (var it in bag.Items.OrderBy(i => i.Y).ThenBy(i => i.X))
                {
                    if (!IsTablet(it)) continue;
                    _puts.Add((it.X, it.Y, it.Stack, true));
                    if (++n >= 4) break;
                }
            }
            _plate = ui.Plate;
            _px = ui.X; _py = ui.Y; _pw = ui.W; _ph = ui.H;
            _put = 0;
            _putTries = 0;
            AimPut(live, frame);
            _phase = 21;
            _phaseAt = now;
            Set(_puts.Count > 1 ? "Вставляю Waystone и таблички" : "Вставляю Waystone");
            return;
        }

        if (_phase is 21 or 22)
        {
            GameInput.MoveMouse(frame.OriginX + (int)_aimX, frame.OriginY + (int)_aimY);
            if (_phase == 21)
            {
                if (now - _phaseAt < 70) return;
                PressCtrl();
                GameInput.LeftDown();
                _mouseDown = true;
                _phase = 22;
                _phaseAt = now;
                return;
            }
            if (now - _phaseAt < 60) return;
            GameInput.LeftUp();
            _mouseDown = false;
            _phase = 23;
            _phaseAt = now;
            return;
        }

        if (_phase == 23)
        {
            if (now - _phaseAt < 180) return;
            var item = _puts[_put];
            var gone = true;
            if (live.TryReadMainBag(frame.AreaInstance, out var bag))
                gone = !Still(bag, item);
            if (!gone && _putTries < 2)
            {
                _putTries++;
                AimPut(live, frame);
                _phase = 21;
                _phaseAt = now;
                return;
            }
            if (!gone && !item.Tablet) { Stop("Waystone не вставился"); return; }
            _put++;
            _putTries = 0;
            if (_put < _puts.Count)
            {
                AimPut(live, frame);
                _phase = 21;
                _phaseAt = now;
                var left = _puts.Count - _put;
                Set(item.Tablet ? "Вставляю табличку" : "Вставляю Waystone");
                if (left > 0 && _puts[_put].Tablet) Set("Вставляю табличку");
                return;
            }
            ReleaseCtrl();
            _phase = 24;
            _phaseAt = now;
            Set("Жму Traverse");
            return;
        }

        if (_phase == 24)
        {
            if (now - _phaseAt < 120) return;
            if (now - _uiAt < 180) return;
            _uiAt = now;
            if (!live.TryMapLaunchUi(frame.InGameState, frame.Width, frame.Height, out var ui) || !ui.HasButton)
            {
                if (now - _phaseAt > 2000) Stop("Камень вставлен, кнопка Traverse не видна");
                return;
            }
            _x = ui.ButtonX; _y = ui.ButtonY; _w = ui.ButtonW; _h = ui.ButtonH;
            GameInput.MoveMouse(frame.OriginX + (int)(_x + _w / 2f), frame.OriginY + (int)(_y + _h / 2f));
            _phase = 25;
            _phaseAt = now;
            return;
        }

        GameInput.MoveMouse(frame.OriginX + (int)(_x + _w / 2f), frame.OriginY + (int)(_y + _h / 2f));
        if (_phase == 25)
        {
            if (now - _phaseAt < 60) return;
            GameInput.LeftDown();
            _mouseDown = true;
            _phase = 26;
            _phaseAt = now;
            return;
        }
        if (now - _phaseAt < 70) return;
        GameInput.LeftUp();
        _mouseDown = false;
        OwnClick(false);
        _phase = 30;
        _phaseAt = now;
        Set(_portal.Length > 0 ? "Жду портал «" + _portal + "»" : "Жду портал");
    }

    /// <summary>After Traverse, the hideout grows a portal whose ground label is the node's map name.</summary>
    private void EnterPortal(Poe2LiveReader live, PluginFrame frame)
    {
        var now = Environment.TickCount64;
        void Set(string status) { lock (_gate) _status = status; }
        if (_portal.Length < 2) { Stop("У узла нет имени — портал не выбрать"); return; }

        if (_phase == 30)
        {
            if (now - _phaseAt > 12000) { Stop("Портал «" + _portal + "» не появился"); return; }
            if (!FindPortal(live, frame, out var sx, out var sy))
            {
                Set(_haveLabels ? "Жду портал «" + _portal + "»" : "Ищу надписи портала");
                return;
            }
            OwnClick(true);
            GameInput.MoveMouse(frame.OriginX + (int)sx, frame.OriginY + (int)sy);
            _phase = 31;
            _phaseAt = now;
            Set("Вхожу в «" + _portal + "»");
            return;
        }

        if (_labelEl != 0 && live.TryUiElementRect(_labelEl, frame.Width, frame.Height, out var x, out var y, out var w, out var h, _label))
            GameInput.MoveMouse(frame.OriginX + (int)(x + w / 2f), frame.OriginY + (int)(y + h / 2f));
        if (_phase == 31)
        {
            if (now - _phaseAt < 60) return;
            GameInput.LeftDown();
            _mouseDown = true;
            _phase = 32;
            _phaseAt = now;
            return;
        }
        if (now - _phaseAt < 70) return;
        GameInput.LeftUp();
        _mouseDown = false;
        Stop("В портал: " + _portal, ok: true);
    }

    private bool FindPortal(Poe2LiveReader live, PluginFrame frame, out float sx, out float sy)
    {
        sx = sy = 0f;
        List<Poe2Live.GroundLabel> labels;
        bool have;
        lock (_gate) { labels = _labels; have = _haveLabels; }
        if (!have) return false;
        var best = float.MaxValue;
        var any = false;
        foreach (var label in labels)
        {
            if (label.Item != 0 || label.Text.Length is < 2 or > 80) continue;
            if (!PortalHit(label.Text)) continue;
            if (!live.TryUiElementRect(label.El, frame.Width, frame.Height, out var x, out var y, out var w, out var h, label.Text)) continue;
            if (w > 500f || h > 200f) continue;
            var cx = x + w / 2f;
            var cy = y + h / 2f;
            if (cx < 2f || cy < 2f || cx > frame.Width - 2f || cy > frame.Height - 2f) continue;
            var exact = label.Text.Equals(_portal, StringComparison.OrdinalIgnoreCase);
            var rank = MathF.Abs(cx - frame.Width / 2f) + MathF.Abs(cy - frame.Height / 2f);
            if (exact) rank -= 100000f;
            if (rank >= best) continue;
            best = rank;
            any = true;
            _labelEl = label.El;
            _label = label.Text;
            sx = cx;
            sy = cy;
        }
        return any;
    }

    private bool PortalHit(string text)
    {
        var t = text.Trim();
        if (t.Length < 2 || _portal.Length < 2) return false;
        if (t.Equals(_portal, StringComparison.OrdinalIgnoreCase)) return true;
        return _portal.Length >= 4 && t.Contains(_portal, StringComparison.OrdinalIgnoreCase);
    }

    private void AimPut(Poe2LiveReader live, PluginFrame frame)
    {
        if (_plate != 0 && live.TryLiveUiRect(_plate, frame.Width, frame.Height, out var x, out var y, out var w, out var h) && w > 80f)
        {
            _px = x; _py = y; _pw = w; _ph = h;
        }
        var it = _puts[_put];
        _aimX = _px + (it.X + 0.5f) * _pw / 12f;
        _aimY = _py + (it.Y + 0.5f) * _ph / 5f;
        OwnClick(true);
        GameInput.MoveMouse(frame.OriginX + (int)_aimX, frame.OriginY + (int)_aimY);
    }

    private static bool Still(Poe2Live.PlayerBag bag, (int X, int Y, int Stack, bool Tablet) item)
    {
        foreach (var it in bag.Items)
        {
            if (it.X != item.X || it.Y != item.Y) continue;
            if (item.Tablet ? IsTablet(it) : IsWaystone(it))
                return it.Stack >= item.Stack;
        }
        return false;
    }

    private static bool IsWaystone(Poe2Live.BagItem it)
        => !IsTablet(it) && (Has(it.Path, "Waystone") || Has(it.Name, "Waystone"));

    private static bool IsTablet(Poe2Live.BagItem it)
        => Has(it.Path, "Tablet") || Has(it.Name, "Tablet");

    private void PressCtrl()
    {
        if (_ctrl) return;
        GameInput.KeyDown(Ctrl);
        _ctrl = true;
    }

    private void ReleaseCtrl()
    {
        if (!_ctrl) return;
        GameInput.KeyUp(Ctrl);
        _ctrl = false;
    }

    private static bool On(string value)
    {
        value = (value ?? "").Trim();
        return value.Equals("1", StringComparison.OrdinalIgnoreCase)
            || value.Equals("true", StringComparison.OrdinalIgnoreCase)
            || value.Equals("on", StringComparison.OrdinalIgnoreCase)
            || value.Equals("yes", StringComparison.OrdinalIgnoreCase)
            || value.Equals("да", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Press inside the drag circle, on the side toward the node, and pull the mouse
    /// the other way. The atlas camera travels opposite the cursor, so the node comes toward center.
    /// The stroke stays off the node itself and inside the drag radius.</summary>
    private bool PlanDrag(PluginFrame frame, float dragR)
    {
        float cx = frame.Width / 2f, cy = frame.Height / 2f;
        float nx = _x + _w / 2f, ny = _y + _h / 2f;
        float dx = nx - cx, dy = ny - cy;
        var dist = MathF.Sqrt(dx * dx + dy * dy);
        if (dist < 1f) { dx = 1f; dy = 0f; dist = 1f; }
        var dirx = dx / dist;
        var diry = dy / dist;
        var perpx = -diry * _panSide;
        var perpy = dirx * _panSide;
        var reach = dragR * 0.72f;
        var side = MathF.Min(150f, dragR * 0.35f);
        for (var attempt = 0; attempt < 4; attempt++)
        {
            var sign = _dragSign;
            _sx = cx + dirx * reach * sign + perpx * side;
            _sy = cy + diry * reach * sign + perpy * side;
            _ex = cx - dirx * reach * sign + perpx * side;
            _ey = cy - diry * reach * sign + perpy * side;
            if (HitsNode(_sx, _sy) || HitsNode(_ex, _ey))
            {
                perpx = -perpx; perpy = -perpy;
                _sx = cx + dirx * reach * sign + perpx * side;
                _sy = cy + diry * reach * sign + perpy * side;
                _ex = cx - dirx * reach * sign + perpx * side;
                _ey = cy - diry * reach * sign + perpy * side;
            }
            if (Inside(frame, _sx, _sy, dragR) && Inside(frame, _ex, _ey, dragR)
                && MathF.Abs(_ex - _sx) + MathF.Abs(_ey - _sy) > 70f)
                return true;
            reach *= 0.7f;
            side *= 0.7f;
        }
        return false;
    }

    private bool HitsNode(float x, float y)
        => x >= _x - 28f && x <= _x + _w + 28f && y >= _y - 28f && y <= _y + _h + 28f;

    private static bool Inside(PluginFrame frame, float x, float y, float dragR)
    {
        if (x < 36f || y < 36f || x > frame.Width - 36f || y > frame.Height - 36f) return false;
        float dx = x - frame.Width / 2f, dy = y - frame.Height / 2f;
        return dx * dx + dy * dy <= dragR * dragR;
    }

    private bool NodeBox(Poe2LiveReader live, PluginFrame frame)
    {
        if (!live.TryLiveUiRect(_node, frame.Width, frame.Height, out _x, out _y, out _w, out _h)) return false;
        if (_w is < 8f or > 320f || _h is < 8f or > 320f) return false;
        var cx = _x + _w / 2f;
        var cy = _y + _h / 2f;
        return float.IsFinite(cx) && float.IsFinite(cy) && MathF.Abs(cx) < 30000f && MathF.Abs(cy) < 30000f;
    }

    private bool OnScreen(PluginFrame frame)
    {
        var cx = _x + _w / 2f;
        var cy = _y + _h / 2f;
        return cx > 2f && cy > 2f && cx < frame.Width - 2f && cy < frame.Height - 2f;
    }

    private float DistCenter(PluginFrame frame)
    {
        float dx = _x + _w / 2f - frame.Width / 2f;
        float dy = _y + _h / 2f - frame.Height / 2f;
        return MathF.Sqrt(dx * dx + dy * dy);
    }

    private static float Px(string text, float fallback)
    {
        text = (text ?? "").Trim().Replace(',', '.');
        if (!float.TryParse(text, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var v))
            v = fallback;
        if (v < 40f) v = 40f;
        if (v > 900f) v = 900f;
        return v;
    }

    private void Begin(int phase, string status)
    {
        OwnClick(true);
        _phase = phase;
        _phaseAt = Environment.TickCount64;
        lock (_gate) _status = status;
    }

    /// <summary>Shortest hop-route from the yellow tile to a matching target, then the first blue tile on it.</summary>
    private static bool TryPick(Poe2Atlas atlas, nint inGameState, string targets, bool havePrefer, (int X, int Y) prefer,
        out (int X, int Y) chosen, out nint el, out string step, out string portal, out string why)
    {
        el = 0;
        step = "";
        portal = "";
        chosen = default;
        why = "Атлас закрыт";
        var tokens = (targets ?? "").Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (tokens.Length == 0) { why = "Укажи цель, например Unique"; return false; }

        var nodes = atlas.ReadNodes(inGameState);
        if (nodes.Count == 0) return false;

        Poe2Atlas.AtlasNodeLive player = default;
        var havePlayer = false;
        var goals = new List<(int, int)>();
        var byGrid = new Dictionary<(int, int), Poe2Atlas.AtlasNodeLive>(nodes.Count);
        foreach (var n in nodes)
        {
            byGrid[n.Grid] = n;
            if (!havePlayer && atlas.IsPlayerNode(n.Element)) { player = n; havePlayer = true; }
            if (n.Visited) continue;
            if (Matches(n, tokens)) goals.Add(n.Grid);
        }
        if (!havePlayer) { why = "Не вижу жёлтый узел персонажа"; return false; }
        goals.RemoveAll(g => g == player.Grid);
        if (goals.Count == 0) { why = "Нет непройденных целей: " + targets; return false; }

        var routes = atlas.RoutesFromSources(new[] { player.Grid }, goals);
        if (routes.Count == 0) { why = "От персонажа нет маршрута к целям"; return false; }

        List<(int X, int Y)>? best = null;
        if (havePrefer && routes.TryGetValue(prefer, out var kept) && HasOpenStep(kept, byGrid))
            best = kept;
        if (best == null)
        {
            var shortest = int.MaxValue;
            var tied = new List<List<(int X, int Y)>>();
            foreach (var path in routes.Values)
            {
                if (path.Count < 2) continue;
                if (path.Count < shortest) { shortest = path.Count; tied.Clear(); }
                if (path.Count == shortest) tied.Add(path);
            }
            if (tied.Count == 0) { why = "Цель уже на узле персонажа"; return false; }
            best = tied.Count == 1 ? tied[0] : tied[Random.Shared.Next(tied.Count)];
        }
        chosen = best[^1];

        var goalName = byGrid.TryGetValue(best[^1], out var goal) && goal.MapName.Length > 0 ? goal.MapName : "цель";
        for (var i = 1; i < best.Count; i++)
        {
            if (!byGrid.TryGetValue(best[i], out var stepNode)) continue;
            if (!stepNode.Unlocked || stepNode.Visited) continue;
            el = stepNode.Element;
            portal = stepNode.MapName.Trim();
            var name = portal.Length > 0 ? portal : "узел";
            step = name + " → " + goalName + ", " + (best.Count - 1) + " узлов";
            why = "";
            return true;
        }
        why = "На маршруте к " + goalName + " нет доступного узла";
        return false;
    }

    private static bool HasOpenStep(List<(int X, int Y)> path, Dictionary<(int, int), Poe2Atlas.AtlasNodeLive> byGrid)
    {
        for (var i = 1; i < path.Count; i++)
        {
            if (!byGrid.TryGetValue(path[i], out var step)) continue;
            if (step.Unlocked && !step.Visited) return true;
        }
        return false;
    }

    private static bool Matches(in Poe2Atlas.AtlasNodeLive n, string[] tokens)
    {
        foreach (var token in tokens)
        {
            if (token.Length == 0) continue;
            if (Eq(n.Kind, token) || Eq(n.MapType, token) || Eq(n.MapGroup, token) || Eq(n.MapName, token) || Eq(n.MapCode, token))
                return true;
            if (n.Tags != null) foreach (var tag in n.Tags) if (Eq(tag, token) || Has(tag, token)) return true;
            if (n.MapDataTags != null) foreach (var tag in n.MapDataTags) if (Eq(tag, token) || Has(tag, token)) return true;
            if (Has(n.Kind, token) || Has(n.MapType, token) || Has(n.MapName, token) || Has(n.MapCode, token)) return true;
        }
        return false;
    }

    private static bool Eq(string value, string token)
        => value.Length > 0 && value.Equals(token, StringComparison.OrdinalIgnoreCase);

    private static bool Has(string value, string token)
        => token.Length >= 4 && value.Length > 0 && value.Contains(token, StringComparison.OrdinalIgnoreCase);

    private bool Aim(Poe2LiveReader live, PluginFrame frame, bool camera)
    {
        bool ok;
        if (camera) ok = live.TryAtlasPlayerButton(frame.InGameState, frame.Width, frame.Height, out _x, out _y, out _w, out _h);
        else ok = live.TryLiveUiRect(_node, frame.Width, frame.Height, out _x, out _y, out _w, out _h);
        if (!ok) return false;
        if (_w is < 8f or > 320f || _h is < 8f or > 320f) return false;
        var cx = _x + _w / 2f;
        var cy = _y + _h / 2f;
        return cx > 2f && cy > 2f && cx < frame.Width - 2f && cy < frame.Height - 2f;
    }

    private void Halt()
    {
        if (_mouseDown) { GameInput.LeftUp(); _mouseDown = false; }
        ReleaseCtrl();
        OwnClick(false);
    }

    private void Stop(string status, bool ok = false)
    {
        Halt();
        _phase = 0;
        _mode = 0;
        _node = 0;
        if (status.Length > 0)
        {
            StepOk = ok;
            lock (_gate) _status = status;
        }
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

    private static bool SameKey(string a, string b)
        => TryHotkey(a, out var va) && TryHotkey(b, out var vb) && va == vb;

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
