using System.Globalization;
using POE2Radar.Core.Game;
using POE2Radar.Core.Pathfinding;
using POE2Radar.Overlay.Input;
using POE2Radar.Overlay.Navigation;
using NumVec2 = System.Numerics.Vector2;

namespace POE2Radar.Overlay.Plugins;

/// <summary>
/// Runs to the Guild Stash sign, opens it, selects the named tab, and Ctrl+left-clicks every
/// item in the 12×5 backpack until that bag is empty. Equipped gear is a different inventory and is left alone.
/// </summary>
internal sealed class InventoryCleanerPlugin : IRadarPlugin
{
    private const int Idle = 0;
    private const int Approach = 1;
    private const int SignHover = 2;
    private const int SignDown = 3;
    private const int WaitWindow = 4;
    private const int TabHover = 5;
    private const int TabDown = 6;
    private const int WaitGrid = 7;
    private const int ItemHover = 8;
    private const int ItemDown = 9;
    private const ushort Ctrl = 0x11;

    private readonly FollowChase _chase;
    private readonly object _gate = new();
    private readonly Dictionary<(int X, int Y), int> _tries = new();
    private readonly HashSet<(int X, int Y)> _skip = new();

    private string _radiusText = "20";
    private string _keyText = "Q";
    private string _hotkey = "F11";
    private string _tab = "МУСОР";
    private string _status = "Выключен";
    private bool _enabled;

    private int _phase;
    private long _phaseAt;
    private long _stageAt;
    private bool _hotDown;
    private bool _moveHeld;
    private ushort _moveVk;
    private bool _ctrlHeld;
    private bool _mouseDown;
    private bool _ownClick;
    private long _area;
    private List<Poe2Live.GroundLabel> _labels = [];
    private bool _haveScan;
    private nint _el;
    private string _sign = "";
    private nint _grid;
    private (int X, int Y) _slot;
    private int _stall;
    private int _seenCount = -1;
    private bool _aimed;
    private float _aimX;
    private float _aimY;
    private long _windowAt;
    private int _misses;
    private int _clicks;
    private long _uiAt;
    private Poe2Live.StashDumpUi _ui;
    private bool _haveUi;
    private NumVec2 _headingAnchor;
    private bool _hasAnchor;
    private Poe2Live.TerrainData? _terrain;
    private bool _hasWorld;
    private Vector3 _world;
    private (int x, int y)[]? _shown;

    public InventoryCleanerPlugin(FollowChase chase) => _chase = chase;

    public string Id => "clean";
    public string Title => "Очистка сумки";
    public string Summary => "Хоткей. Подходит к табличке Guild Stash, открывает её, жмёт вкладку и с зажатым Ctrl перекладывает вещи из рюкзака 12×5, пока он не опустеет. Надетые вещи не трогает.";
    public bool Enabled { get => _enabled; set => _enabled = value; }
    public string Status { get { lock (_gate) return _status; } }
    public (int x, int y)[]? ShownRoute => _shown;

    public IReadOnlyList<PluginField> Fields
    {
        get
        {
            lock (_gate) return
            [
                new("radius", "Дистанция клика по табличке (клетки)", "text", _radiusText),
                new("key", "Клавиша бега", "text", _keyText),
                new("hotkey", "Хоткей", "text", _hotkey),
                new("tab", "Вкладка гильдейского сундука", "text", _tab),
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
                case "hotkey": _hotkey = value.Trim(); break;
                case "tab": _tab = value.Trim(); break;
            }
        }
    }

    public void Ingest(List<Poe2Live.GroundLabel> labels)
    {
        lock (_gate) { _labels = labels; _haveScan = true; }
    }

    public void Prepare(Poe2Live.TerrainData? terrain, Vector3? playerWorld)
    {
        _terrain = terrain;
        _hasWorld = playerWorld is { } w && float.IsFinite(w.X) && float.IsFinite(w.Y) && float.IsFinite(w.Z);
        _world = playerWorld ?? default;
    }

    public bool Handles(int vk)
    {
        string hot;
        lock (_gate) hot = _hotkey;
        return _enabled && TryHotkey(hot, out var key) && key == vk;
    }

    public bool Busy => _phase != Idle || _startReq;
    public bool StepOk { get; private set; }
    private bool _startReq;

    public void RequestStart()
    {
        Enabled = true;
        StepOk = false;
        _startReq = true;
    }

    public void CancelStep()
    {
        _startReq = false;
        if (_phase != Idle) Stop("Остановлено");
    }

    public void Release() => Stop("Выключен");

    public void Tick(Poe2LiveReader live, IReadOnlyList<Poe2Live.EntityDot> entities, PluginFrame frame)
    {
        string radiusText, keyText, hotkey, tab;
        lock (_gate)
        {
            radiusText = _radiusText;
            keyText = _keyText;
            hotkey = _hotkey;
            tab = _tab;
        }
        void Set(string status) { lock (_gate) _status = status; }

        if (frame.AreaHash != _area)
        {
            _area = frame.AreaHash;
            lock (_gate) { _labels = []; _haveScan = false; }
            if (_phase != Idle) Stop("Смена зоны");
        }

        var edge = Edge(hotkey, ref _hotDown) && !AutoMapPlugin.Taken(hotkey) && !AutoFollowerPlugin.Taken(hotkey);
        if (_enabled && frame.InputEnabled && frame.Focused && frame.InGame && edge)
        {
            if (_phase == Idle) Begin();
            else Stop("Остановлено");
        }
        if (_startReq && _phase == Idle && _enabled && frame.InputEnabled && frame.Focused && frame.InGame)
            Begin();

        if (!_enabled) { Stop("Выключен"); return; }
        if (_phase == Idle)
        {
            lock (_gate) if (_status is "Выключен" or "Остановлено") _status = hotkey + " — открыть Guild Stash и очистить рюкзак";
            return;
        }
        if (!frame.InputEnabled) { Halt(); Set("Пауза (F8)"); return; }
        if (!frame.InGame || !frame.UiReady) { Halt(); Set("Не в зоне"); return; }
        if (!frame.Focused) { Halt(); Set("Окно игры не в фокусе"); return; }
        if (frame.LocalPlayer != 0)
        {
            var life = live.PlayerVitals(frame.LocalPlayer);
            if (life is { HpCur: <= 0 }) { Halt(); Set("Персонаж мёртв — пауза"); return; }
        }

        if (_phase == Approach)
        {
            if (!TryKey(keyText, out var moveVk)) { Stop("Клавиша бега — одна буква или цифра"); return; }
            ApproachSign(live, frame, radiusText, moveVk, Set);
            return;
        }
        if (_phase is SignHover or SignDown)
        {
            ClickSign(live, frame, Set);
            return;
        }
        if (_phase == WaitWindow)
        {
            WaitForWindow(live, frame, tab, Set);
            return;
        }
        if (_phase is TabHover or TabDown)
        {
            ClickTab(live, frame, tab, Set);
            return;
        }
        if (_phase == WaitGrid)
        {
            WaitForGrid(live, frame, tab, Set);
            return;
        }
        Dump(live, frame, tab, Set);
    }

    private void Begin()
    {
        Stop("");
        _startReq = false;
        StepOk = false;
        _phase = Approach;
        _el = 0;
        _sign = "";
        _grid = 0;
        _tries.Clear();
        _skip.Clear();
        _stall = 0;
        _seenCount = -1;
        _aimed = false;
        _windowAt = 0;
        _misses = 0;
        _clicks = 0;
        _haveUi = false;
        lock (_gate) _status = "Ищу табличку Guild Stash";
    }

    private void ApproachSign(Poe2LiveReader live, PluginFrame frame, string radiusText, ushort moveVk, Action<string> set)
    {
        if (!RefreshSign(live, frame, out var sx, out var sy, out var gx, out var gy, out var onScreen, out var grounded))
        {
            ReleaseMove();
            _shown = null;
            _chase.SetTarget(false, 0, 0);
            set(!_haveScan ? "Ищу надписи…" : "Таблички Guild Stash рядом нет");
            return;
        }

        var radius = ParseRadius(radiusText);
        var player = frame.PlayerGrid;
        var dist = MathF.Sqrt((gx - player.X) * (gx - player.X) + (gy - player.Y) * (gy - player.Y));
        var arrived = radius <= 0f ? onScreen : grounded && dist <= radius;
        if (!grounded && radius > 0f)
        {
            ReleaseMove();
            _shown = null;
            _chase.SetTarget(false, 0, 0);
            set("Вижу табличку, но не понимаю расстояние до неё");
            return;
        }
        if (arrived)
        {
            ReleaseMove();
            _shown = null;
            _chase.SetTarget(false, 0, 0);
            _phase = SignHover;
            _phaseAt = Environment.TickCount64;
            OwnClick(true);
            GameInput.MoveMouse(frame.OriginX + (int)sx, frame.OriginY + (int)sy);
            set("Рядом с табличкой — открываю");
            return;
        }

        _chase.SetTarget(true, gx, gy);
        var pts = _chase.Points;
        _shown = pts.Length > 1 ? pts : null;
        var aim = new NumVec2(gx, gy);
        if (pts.Length > 1) AimAlong(player, TravelHeading(player), pts, out aim);
        Place(frame, aim, player);
        HoldMove(moveVk);
        set($"Бегу к Guild Stash — {dist:0} клеток");
    }

    private void ClickSign(Poe2LiveReader live, PluginFrame frame, Action<string> set)
    {
        if (_el != 0 && live.TryUiElementRect(_el, frame.Width, frame.Height, out var x, out var y, out var w, out var h, _sign))
            GameInput.MoveMouse(frame.OriginX + (int)(x + w / 2f), frame.OriginY + (int)(y + h / 2f));
        var now = Environment.TickCount64;
        if (_phase == SignHover)
        {
            if (now - _phaseAt < 60) return;
            GameInput.LeftDown();
            _mouseDown = true;
            _phase = SignDown;
            _phaseAt = now;
            return;
        }
        if (now - _phaseAt < 70) return;
        GameInput.LeftUp();
        _mouseDown = false;
        OwnClick(false);
        _phase = WaitWindow;
        _stageAt = now;
        _windowAt = 0;
        _haveUi = false;
        set("Жду окно Guild Stash");
    }

    private void WaitForWindow(Poe2LiveReader live, PluginFrame frame, string tab, Action<string> set)
    {
        var now = Environment.TickCount64;
        if (now - _stageAt > 4000)
        {
            Stop("Окно Guild Stash не открылось");
            return;
        }
        if (!PollUi(live, frame, tab, now)) return;
        if (!_ui.WindowOpen)
        {
            set("Жду окно Guild Stash");
            return;
        }
        if (_windowAt == 0) _windowAt = now;
        if (!_ui.HasTab)
        {
            set($"Окно открыто, ищу вкладку «{tab}»");
            if (now - _windowAt > 2000) Stop($"Вкладки «{tab}» в окне нет");
            return;
        }
        _phase = TabHover;
        _phaseAt = now;
        OwnClick(true);
        GameInput.MoveMouse(frame.OriginX + (int)(_ui.TabX + _ui.TabW / 2f), frame.OriginY + (int)(_ui.TabY + _ui.TabH / 2f));
        set($"Открываю вкладку «{tab}»");
    }

    private void ClickTab(Poe2LiveReader live, PluginFrame frame, string tab, Action<string> set)
    {
        var now = Environment.TickCount64;
        if (PollUi(live, frame, tab, now) && _ui.HasTab)
            GameInput.MoveMouse(frame.OriginX + (int)(_ui.TabX + _ui.TabW / 2f), frame.OriginY + (int)(_ui.TabY + _ui.TabH / 2f));
        if (_phase == TabHover)
        {
            if (now - _phaseAt < 60) return;
            GameInput.LeftDown();
            _mouseDown = true;
            _phase = TabDown;
            _phaseAt = now;
            return;
        }
        if (now - _phaseAt < 70) return;
        GameInput.LeftUp();
        _mouseDown = false;
        OwnClick(false);
        _phase = WaitGrid;
        _stageAt = Environment.TickCount64;
        _haveUi = false;
        set("Жду сетку рюкзака");
    }

    private void WaitForGrid(Poe2LiveReader live, PluginFrame frame, string tab, Action<string> set)
    {
        var now = Environment.TickCount64;
        if (now - _stageAt < 250) return;
        if (now - _stageAt > 3000) { Stop("Сетка рюкзака 12×5 не видна"); return; }
        if (!PollUi(live, frame, tab, now)) return;
        if (!_ui.WindowOpen) { Stop("Окно Guild Stash закрылось"); return; }
        if (!_ui.HasGrid) { set("Жду сетку рюкзака"); return; }
        _grid = _ui.Grid;
        _phase = ItemHover;
        _phaseAt = now;
        PressCtrl();
        set("Перекладываю вещи из рюкзака");
    }

    private void Dump(Poe2LiveReader live, PluginFrame frame, string tab, Action<string> set)
    {
        var now = Environment.TickCount64;
        PressCtrl();
        if (_clicks > 200) { Stop("Слишком много кликов — останавливаюсь"); return; }
        if (PollUi(live, frame, tab, now) && !_ui.WindowOpen)
        {
            Stop("Окно Guild Stash закрылось");
            return;
        }

        if (_phase == ItemDown)
        {
            GameInput.MoveMouse(frame.OriginX + (int)_aimX, frame.OriginY + (int)_aimY);
            if (!_mouseDown && now - _phaseAt >= 40)
            {
                GameInput.LeftDown();
                _mouseDown = true;
                _phaseAt = now;
            }
            else if (_mouseDown && now - _phaseAt >= 45)
            {
                GameInput.LeftUp();
                _mouseDown = false;
                OwnClick(false);
                _phase = ItemHover;
                _phaseAt = now;
                _aimed = false;
                _clicks++;
                var n = _tries.GetValueOrDefault(_slot) + 1;
                _tries[_slot] = n;
                if (n >= 3) _skip.Add(_slot);
            }
            return;
        }

        if (_aimed)
        {
            GameInput.MoveMouse(frame.OriginX + (int)_aimX, frame.OriginY + (int)_aimY);
            if (now - _phaseAt < 50) return;
            _phase = ItemDown;
            _phaseAt = now;
            _aimed = false;
            return;
        }

        if (now - _phaseAt < 80) return;
        if (!live.TryReadMainBag(frame.AreaInstance, out var bag))
        {
            if (++_misses >= 8) Stop("Сумка персонажа не читается");
            return;
        }
        _misses = 0;
        if (bag.Columns != 12 || bag.Rows != 5)
        {
            Stop("Рюкзак не сетка 12×5");
            return;
        }
        if (bag.Count == 0)
        {
            Stop("Рюкзак пуст", ok: true);
            return;
        }

        Poe2Live.BagItem? pick = null;
        foreach (var item in bag.Items.OrderBy(it => it.Y).ThenBy(it => it.X))
        {
            if (item.X is < 0 or > 11 || item.Y is < 0 or > 4) continue;
            if (_skip.Contains((item.X, item.Y))) continue;
            pick = item;
            break;
        }
        if (pick is not { } itemPick)
        {
            Stop("Оставшиеся вещи не перекладываются");
            return;
        }

        if (!GridRect(live, frame, out var gx, out var gy, out var gw, out var gh))
        {
            set("Сетка рюкзака пропала — ищу снова");
            return;
        }
        var cx = gx + (itemPick.X + 0.5f) * gw / 12f;
        var cy = gy + (itemPick.Y + 0.5f) * gh / 5f;
        if (_seenCount >= 0 && bag.Count >= _seenCount) _stall++;
        else _stall = 0;
        _seenCount = bag.Count;
        if (_stall >= 16)
        {
            Stop("Вещи не уходят во вкладку");
            return;
        }
        _slot = (itemPick.X, itemPick.Y);
        _aimX = cx;
        _aimY = cy;
        _aimed = true;
        _phaseAt = now;
        OwnClick(true);
        GameInput.MoveMouse(frame.OriginX + (int)cx, frame.OriginY + (int)cy);
        set($"Ctrl+клик {itemPick.X},{itemPick.Y} — в рюкзаке {bag.Count}");
    }

    private bool GridRect(Poe2LiveReader live, PluginFrame frame, out float x, out float y, out float w, out float h)
    {
        if (_grid != 0 && live.TryLiveUiRect(_grid, frame.Width, frame.Height, out x, out y, out w, out h)
            && w > 80f && h > 40f)
            return true;
        _grid = 0;
        x = y = w = h = 0f;
        if (!_haveUi || !_ui.HasGrid) return false;
        _grid = _ui.Grid;
        return _grid != 0 && live.TryLiveUiRect(_grid, frame.Width, frame.Height, out x, out y, out w, out h);
    }

    private bool PollUi(Poe2LiveReader live, PluginFrame frame, string tab, long now)
    {
        if (_haveUi && now - _uiAt < 200) return true;
        _uiAt = now;
        _haveUi = frame.InGameState != 0 && live.TryStashDumpUi(frame.InGameState, frame.Width, frame.Height, tab, out _ui);
        return _haveUi;
    }

    private bool RefreshSign(Poe2LiveReader live, PluginFrame frame, out float sx, out float sy, out int gx, out int gy, out bool onScreen, out bool grounded)
    {
        sx = sy = 0f;
        gx = gy = 0;
        onScreen = false;
        grounded = false;
        List<Poe2Live.GroundLabel> labels;
        lock (_gate) labels = _labels;

        if (_el != 0 && live.TryUiElementRect(_el, frame.Width, frame.Height, out var x, out var y, out var w, out var h, _sign)
            && PlaceOf(frame, x, y, w, h, out sx, out sy, out gx, out gy, out onScreen, out grounded))
            return true;

        _el = 0;
        (nint el, string text, float rank) best = default;
        var any = false;
        foreach (var label in labels)
        {
            if (label.Item != 0) continue;
            if (!label.Text.Contains("Guild Stash", StringComparison.OrdinalIgnoreCase)) continue;
            if (!live.TryUiElementRect(label.El, frame.Width, frame.Height, out var lx, out var ly, out var lw, out var lh, null)) continue;
            if (lw > 500f || lh > 200f) continue;
            if (!PlaceOf(frame, lx, ly, lw, lh, out _, out _, out var lgx, out var lgy, out var labelOnScreen, out var labelGrounded)) continue;
            if (!labelGrounded && !labelOnScreen) continue;
            var rank = MathF.Abs(lgx - frame.PlayerGrid.X) + MathF.Abs(lgy - frame.PlayerGrid.Y);
            if (!labelGrounded) rank += 100000f;
            if (!any || rank < best.rank)
            {
                any = true;
                best = (label.El, label.Text, rank);
            }
        }
        if (!any) return false;
        _el = best.el;
        _sign = best.text ?? "";
        return live.TryUiElementRect(_el, frame.Width, frame.Height, out var fx, out var fy, out var fw, out var fh, _sign)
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
        var world = new Vector3
        {
            X = aimGrid.X * GridConstants.GridToWorld,
            Y = aimGrid.Y * GridConstants.GridToWorld,
            Z = _terrain is null
                ? playerZ
                : GroundHeight.At(_terrain, (int)MathF.Round(aimGrid.X), (int)MathF.Round(aimGrid.Y), playerGrid.X, playerGrid.Y, playerZ),
        };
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

    private void HoldMove(ushort vk)
    {
        if (_phase != Approach) return;
        if (!_moveHeld || _moveVk != vk)
        {
            ReleaseMove();
            GameInput.KeyDown(vk);
            _moveHeld = true;
            _moveVk = vk;
        }
    }

    private void ReleaseMove()
    {
        if (!_moveHeld) return;
        GameInput.KeyUp(_moveVk);
        _moveHeld = false;
    }

    private void PressCtrl()
    {
        if (_ctrlHeld) return;
        GameInput.KeyDown(Ctrl);
        _ctrlHeld = true;
    }

    private void ReleaseCtrl()
    {
        if (!_ctrlHeld) return;
        GameInput.KeyUp(Ctrl);
        _ctrlHeld = false;
    }

    private void Halt()
    {
        ReleaseMove();
        ReleaseCtrl();
        if (_mouseDown) { GameInput.LeftUp(); _mouseDown = false; }
        OwnClick(false);
        _shown = null;
        _chase.SetTarget(false, 0, 0);
    }

    private void Stop(string status, bool ok = false)
    {
        Halt();
        _phase = Idle;
        _el = 0;
        _grid = 0;
        _hasAnchor = false;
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

    private static float ParseRadius(string text)
        => float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var n)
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
