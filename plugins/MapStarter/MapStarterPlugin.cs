using System.Globalization;
using POE2Radar.Core.Game;
using POE2Radar.Core.Pathfinding;
using POE2Radar.Overlay.Input;
using POE2Radar.Overlay.Navigation;
using NumVec2 = System.Numerics.Vector2;

namespace POE2Radar.Overlay.Plugins;

/// <summary>
/// Runs to the Guild Stash sign, opens the waystone tab, selects a tier and takes one map from
/// its six 12×8 grids. Optionally takes up to four tablets from another tab, then closes the window.
/// </summary>
internal sealed class MapStarterPlugin : IRadarPlugin
{
    private const int Idle = 0;
    private const int Approach = 1;
    private const int SignHover = 2;
    private const int SignDown = 3;
    private const int WaitWindow = 4;
    private const int TabHover = 5;
    private const int TabDown = 6;
    private const int WaitTier = 7;
    private const int TierHover = 8;
    private const int TierDown = 9;
    private const int Scan = 10;
    private const int PageHover = 11;
    private const int PageDown = 12;
    private const int TakeHover = 13;
    private const int TakeDown = 14;
    private const int TakeCheck = 15;
    private const int TabletHover = 16;
    private const int TabletDown = 17;
    private const int TabletScan = 18;
    private const int CloseHover = 19;
    private const int CloseDown = 20;
    private const int WaitClosed = 21;
    private const int Device = 22;
    private const int DeviceHover = 23;
    private const int DeviceDown = 24;
    private const ushort Ctrl = 0x11;

    private readonly FollowChase _chase;
    private readonly object _gate = new();
    private string _radiusText = "20";
    private string _keyText = "Q";
    private string _hotkey = "N";
    private string _tab = "КАРТИШКИ";
    private string _tier = "1";
    private bool _tablets;
    private string _tabletTab = "";
    private string _status = "Выключен";
    private bool _enabled;
    private bool _hotDown;
    private int _phase;
    private long _phaseAt;
    private long _stageAt;
    private long _windowAt;
    private long _area;
    private bool _mouseDown;
    private bool _ownClick;
    private bool _moveHeld;
    private ushort _moveVk;
    private bool _ctrl;
    private bool _haveScan;
    private bool _haveUi;
    private long _uiAt;
    private Poe2Live.GuildMapUi _ui;
    private List<Poe2Live.GroundLabel> _labels = [];
    private nint _el;
    private string _sign = "";
    private int _page = 1;
    private int _tries;
    private int _before;
    private int _tabletsGot;
    private bool _gotMap;
    private bool _forTablets;
    private bool _missingTab;
    private nint _item;
    private nint _skip;
    private float _aimX, _aimY;
    private (int x, int y)[]? _shown;
    private Poe2Live.TerrainData? _terrain;
    private Vector3 _world;
    private bool _hasWorld;
    private NumVec2 _headingAnchor;
    private bool _hasAnchor;

    public MapStarterPlugin(FollowChase chase) => _chase = chase;

    public string Id => "maps";
    public string Title => "MapStarter";
    public string Summary => "Хоткей. Подходит к Guild Stash, берёт Waystone выбранного тира, по желанию таблички, закрывает окно и открывает атлас кликом по табличке Map Device.";
    public bool Enabled { get => _enabled; set => _enabled = value; }
    public string Status { get { lock (_gate) return _status; } }
    public (int x, int y)[]? ShownRoute => _shown is { Length: > 1 } pts ? pts : null;

    public IReadOnlyList<PluginField> Fields
    {
        get
        {
            lock (_gate) return
            [
                new("hotkey", "Хоткей", "text", _hotkey),
                new("radius", "Подойти ближе, клетки", "text", _radiusText),
                new("key", "Клавиша бега", "text", _keyText),
                new("tab", "Вкладка с картами", "text", _tab),
                new("tier", "Тир карты", "select", _tier, TierOptions()),
                new("tablets", "Брать таблички", "check", _tablets ? "1" : "0"),
                new("tabletTab", "Вкладка с табличками", "text", _tabletTab),
            ];
        }
    }

    public void SetField(string key, string value)
    {
        lock (_gate)
        {
            switch (key)
            {
                case "hotkey": _hotkey = value.Trim(); break;
                case "radius": _radiusText = value.Trim(); break;
                case "key": _keyText = value.Trim(); break;
                case "tab": _tab = value.Trim(); break;
                case "tier": _tier = ParseTier(value).ToString(); break;
                case "tablets": _tablets = value is "1" or "true" or "on" or "yes" or "да"; break;
                case "tabletTab": _tabletTab = value.Trim(); break;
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
        string radiusText, keyText, hotkey, tab, tabletTab;
        int tier;
        bool tablets;
        lock (_gate)
        {
            radiusText = _radiusText;
            keyText = _keyText;
            hotkey = _hotkey;
            tab = _tab;
            tabletTab = _tabletTab;
            tier = ParseTier(_tier);
            tablets = _tablets;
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
            if (_phase == Idle) Begin(tablets, tabletTab);
            else Stop("Остановлено");
        }
        if (_startReq && _phase == Idle && _enabled && frame.InputEnabled && frame.Focused && frame.InGame)
            Begin(tablets, tabletTab);

        if (!_enabled) { Stop("Выключен"); return; }
        if (_phase == Idle)
        {
            lock (_gate) if (_status is "Выключен" or "Остановлено") _status = hotkey + " — взять карту тира " + tier + " из Guild Stash";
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
            ApproachSign(live, frame, radiusText, moveVk, "Guild Stash", SignHover, 0, Set);
            return;
        }
        if (_phase is SignHover or SignDown) { ClickSign(live, frame, true, Set); return; }
        if (_phase == WaitWindow) { WaitForWindow(live, frame, tab, Set); return; }
        if (_phase is TabHover or TabDown) { ClickNamed(live, frame, tab, 0, 0, TabHover, TabDown, WaitTier, "Жду кнопки тира", Set); return; }
        if (_phase == WaitTier) { WaitTierButton(live, frame, tab, tier, Set); return; }
        if (_phase is TierHover or TierDown) { ClickNamed(live, frame, tab, tier, 1, TierHover, TierDown, Scan, "Ищу карту", Set); return; }
        if (_phase == Scan) { ScanMaps(live, frame, tab, tier, Set); return; }
        if (_phase is PageHover or PageDown) { ClickPage(live, frame, tab, tier, Set); return; }
        if (_phase is TakeHover or TakeDown or TakeCheck) { Take(live, frame, Set); return; }
        if (_phase is TabletHover or TabletDown) { ClickNamed(live, frame, tabletTab, 0, 0, TabletHover, TabletDown, TabletScan, "Ищу таблички", Set); return; }
        if (_phase == TabletScan) { ScanTablets(live, frame, tabletTab, Set); return; }
        if (_phase == WaitClosed) { WaitUntilClosed(live, frame, tab, Set); return; }
        if (_phase == Device)
        {
            if (!TryKey(keyText, out var moveVk)) { Stop("Клавиша бега — одна буква или цифра"); return; }
            ApproachSign(live, frame, radiusText, moveVk, "Map Device", DeviceHover, _stageAt + 8000, Set);
            return;
        }
        if (_phase is DeviceHover or DeviceDown) { ClickSign(live, frame, false, Set); return; }
        CloseWindow(live, frame, tab, Set);
    }

    private void Begin(bool tablets, string tabletTab)
    {
        Stop("");
        _startReq = false;
        StepOk = false;
        _phase = Approach;
        _el = 0;
        _sign = "";
        _page = 1;
        _tries = 0;
        _before = 0;
        _tabletsGot = 0;
        _gotMap = false;
        _forTablets = false;
        _missingTab = tablets && tabletTab.Length == 0;
        _item = 0;
        _skip = 0;
        _haveUi = false;
        _windowAt = 0;
        _hasAnchor = false;
        lock (_gate) _status = "Ищу табличку Guild Stash";
    }

    private void ApproachSign(Poe2LiveReader live, PluginFrame frame, string radiusText, ushort moveVk, string label, int hoverPhase, long giveUpAt, Action<string> set)
    {
        if (!RefreshSign(live, frame, label, out var sx, out var sy, out var gx, out var gy, out var onScreen, out var grounded))
        {
            ReleaseMove();
            _shown = null;
            _chase.SetTarget(false, 0, 0);
            if (giveUpAt > 0 && Environment.TickCount64 > giveUpAt) Stop(DoneText() + ". " + label + " не виден");
            else set(!_haveScan ? "Ищу надписи…" : "Таблички " + label + " рядом нет");
            return;
        }
        _stageAt = Environment.TickCount64;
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
            _phase = hoverPhase;
            _phaseAt = Environment.TickCount64;
            OwnClick(true);
            GameInput.MoveMouse(frame.OriginX + (int)sx, frame.OriginY + (int)sy);
            set("Рядом с «" + label + "» — открываю");
            return;
        }
        _chase.SetTarget(true, gx, gy);
        var pts = _chase.Points;
        _shown = pts.Length > 1 ? pts : null;
        var aim = new NumVec2(gx, gy);
        if (pts.Length > 1) AimAlong(player, TravelHeading(player), pts, out aim);
        Place(frame, aim, player);
        HoldMove(moveVk);
        set($"Бегу к {label} — {dist:0} клеток");
    }

    private void ClickSign(Poe2LiveReader live, PluginFrame frame, bool stash, Action<string> set)
    {
        if (_el != 0 && live.TryUiElementRect(_el, frame.Width, frame.Height, out var x, out var y, out var w, out var h, _sign))
            GameInput.MoveMouse(frame.OriginX + (int)(x + w / 2f), frame.OriginY + (int)(y + h / 2f));
        var now = Environment.TickCount64;
        var hover = stash ? SignHover : DeviceHover;
        var down = stash ? SignDown : DeviceDown;
        if (_phase == hover)
        {
            if (now - _phaseAt < 60) return;
            GameInput.LeftDown();
            _mouseDown = true;
            _phase = down;
            _phaseAt = now;
            return;
        }
        if (now - _phaseAt < 70) return;
        GameInput.LeftUp();
        _mouseDown = false;
        OwnClick(false);
        if (!stash) { Stop(DoneText() + ". Открыл Map Device", ok: true); return; }
        _phase = WaitWindow;
        _stageAt = now;
        _windowAt = 0;
        _haveUi = false;
        set("Жду окно Guild Stash");
    }

    private void WaitForWindow(Poe2LiveReader live, PluginFrame frame, string tab, Action<string> set)
    {
        var now = Environment.TickCount64;
        if (now - _stageAt > 4000) { Stop("Окно Guild Stash не открылось"); return; }
        if (!Poll(live, frame, tab, 0, 0, now)) return;
        if (!_ui.WindowOpen) { set("Жду окно Guild Stash"); return; }
        if (_windowAt == 0) _windowAt = now;
        if (tab.Length == 0) { Stop("Укажи вкладку с картами"); return; }
        if (!_ui.HasTab)
        {
            set($"Окно открыто, ищу вкладку «{tab}»");
            if (now - _windowAt > 2000) Stop($"Вкладки «{tab}» в окне нет");
            return;
        }
        Aim(_ui.TabX, _ui.TabY, _ui.TabW, _ui.TabH, frame);
        _phase = TabHover;
        _phaseAt = now;
        set($"Открываю вкладку «{tab}»");
    }

    private void WaitTierButton(Poe2LiveReader live, PluginFrame frame, string tab, int tier, Action<string> set)
    {
        var now = Environment.TickCount64;
        if (now - _phaseAt < 200) return;
        if (now - _phaseAt > 4000) { Stop("Кнопка тира " + tier + " не видна"); return; }
        if (!Poll(live, frame, tab, tier, 1, now)) return;
        if (!_ui.WindowOpen) { Stop("Окно Guild Stash закрылось"); return; }
        if (!_ui.HasTier) { set("Ищу тир " + tier); return; }
        Aim(_ui.TierX, _ui.TierY, _ui.TierW, _ui.TierH, frame);
        _phase = TierHover;
        _phaseAt = now;
        set("Открываю тир " + tier);
    }

    /// <summary>Left-click a rect the last poll already found: a stash tab, a tier button, or the tablet tab.</summary>
    private void ClickNamed(Poe2LiveReader live, PluginFrame frame, string tab, int tier, int page, int hover, int down, int next, string nextStatus, Action<string> set)
    {
        var now = Environment.TickCount64;
        var aimed = false;
        if (Poll(live, frame, tab, tier, page, now))
        {
            if (_phase is TabHover or TabDown && _ui.HasTab) { Aim(_ui.TabX, _ui.TabY, _ui.TabW, _ui.TabH, frame); aimed = true; }
            else if (_phase is TierHover or TierDown && _ui.HasTier) { Aim(_ui.TierX, _ui.TierY, _ui.TierW, _ui.TierH, frame); aimed = true; }
            else if (_phase is TabletHover or TabletDown && _ui.HasTab) { Aim(_ui.TabX, _ui.TabY, _ui.TabW, _ui.TabH, frame); aimed = true; }
        }
        if (!aimed && !_mouseDown)
        {
            if (now - _phaseAt < 2000) return;
            if (_phase is TabletHover or TabletDown) { Close(now, set); return; }
            Stop(_phase is TierHover or TierDown ? "Кнопка тира пропала" : "Вкладка пропала");
            return;
        }
        if (_phase == hover)
        {
            if (now - _phaseAt < 60) return;
            GameInput.LeftDown();
            _mouseDown = true;
            _phase = down;
            _phaseAt = now;
            return;
        }
        if (now - _phaseAt < 70) return;
        GameInput.LeftUp();
        _mouseDown = false;
        OwnClick(false);
        _phase = next;
        _phaseAt = now;
        _stageAt = now;
        _page = 1;
        _skip = 0;
        _haveUi = false;
        set(nextStatus);
    }

    private void ScanMaps(Poe2LiveReader live, PluginFrame frame, string tab, int tier, Action<string> set)
    {
        var now = Environment.TickCount64;
        if (now - _stageAt < 280) return;
        if (now - _stageAt > 5000) { AfterMaps(now, set); return; }
        if (!Poll(live, frame, tab, tier, _page, now)) return;
        if (!_ui.WindowOpen) { Stop("Окно Guild Stash закрылось"); return; }
        if (_ui.HasItem)
        {
            BeginTake(live, frame, now, tablets: false);
            set("Беру карту тира " + tier);
            return;
        }
        if (!_ui.HasPlate) { set("Жду сетку тира " + tier); return; }
        if (now - _stageAt < 700) return;
        if (_page >= 6) { AfterMaps(now, set); return; }
        _page++;
        _phase = PageHover;
        _phaseAt = now;
        _haveUi = false;
        set("Сетка " + (_page - 1) + " пустая, открываю " + _page);
    }

    private void ClickPage(Poe2LiveReader live, PluginFrame frame, string tab, int tier, Action<string> set)
    {
        var now = Environment.TickCount64;
        if (!Poll(live, frame, tab, tier, _page, now)) return;
        if (!_ui.WindowOpen) { Stop("Окно Guild Stash закрылось"); return; }
        if (!_ui.HasPage)
        {
            if (now - _phaseAt < 400) return;
            if (_page >= 6) { AfterMaps(now, set); return; }
            _page++;
            _phaseAt = now;
            _haveUi = false;
            set("Ищу сетку " + _page);
            return;
        }
        Aim(_ui.PageX, _ui.PageY, _ui.PageW, _ui.PageH, frame);
        if (_phase == PageHover)
        {
            if (now - _phaseAt < 60) return;
            GameInput.LeftDown();
            _mouseDown = true;
            _phase = PageDown;
            _phaseAt = now;
            return;
        }
        if (now - _phaseAt < 70) return;
        GameInput.LeftUp();
        _mouseDown = false;
        OwnClick(false);
        _phase = Scan;
        _stageAt = now;
        _skip = 0;
        _haveUi = false;
        set("Смотрю сетку " + _page);
    }

    private void BeginTake(Poe2LiveReader live, PluginFrame frame, long now, bool tablets)
    {
        _forTablets = tablets;
        _item = _ui.Item;
        _aimX = _ui.ItemX + _ui.ItemW / 2f;
        _aimY = _ui.ItemY + _ui.ItemH / 2f;
        _tries = 0;
        _before = Count(live, frame, tablets);
        _phase = TakeHover;
        _phaseAt = now;
        PressCtrl();
        OwnClick(true);
        GameInput.MoveMouse(frame.OriginX + (int)_aimX, frame.OriginY + (int)_aimY);
    }

    private void Take(Poe2LiveReader live, PluginFrame frame, Action<string> set)
    {
        var now = Environment.TickCount64;
        PressCtrl();
        GameInput.MoveMouse(frame.OriginX + (int)_aimX, frame.OriginY + (int)_aimY);
        if (_phase == TakeHover)
        {
            if (now - _phaseAt < 70) return;
            GameInput.LeftDown();
            _mouseDown = true;
            _phase = TakeDown;
            _phaseAt = now;
            return;
        }
        if (_phase == TakeDown)
        {
            if (now - _phaseAt < 60) return;
            GameInput.LeftUp();
            _mouseDown = false;
            _phase = TakeCheck;
            _phaseAt = now;
            return;
        }
        if (now - _phaseAt < 200) return;
        var grew = Count(live, frame, _forTablets) > _before;
        if (!Still(live, frame) || grew)
        {
            ReleaseCtrl();
            OwnClick(false);
            _skip = 0;
            if (_forTablets)
            {
                _tabletsGot++;
                if (_tabletsGot >= 4) { Close(now, set); return; }
                _phase = TabletScan;
                _stageAt = now;
                _haveUi = false;
                set("Беру табличку " + _tabletsGot);
                return;
            }
            _gotMap = true;
            AfterMaps(now, set);
            return;
        }
        if (_tries < 2)
        {
            _tries++;
            _phase = TakeHover;
            _phaseAt = now;
            return;
        }
        ReleaseCtrl();
        OwnClick(false);
        _skip = _item;
        _haveUi = false;
        _stageAt = now;
        if (_forTablets) { _phase = TabletScan; set("Эта табличка не берётся, ищу другую"); return; }
        _phase = Scan;
        set("Эта карта не берётся, ищу другую");
    }

    private void ScanTablets(Poe2LiveReader live, PluginFrame frame, string tabletTab, Action<string> set)
    {
        var now = Environment.TickCount64;
        if (now - _stageAt < 280) return;
        if (now - _stageAt > 4000) { Close(now, set); return; }
        if (!Poll(live, frame, tabletTab, 0, 0, now)) return;
        if (!_ui.WindowOpen) { Stop("Окно Guild Stash закрылось"); return; }
        if (_ui.HasItem)
        {
            BeginTake(live, frame, now, tablets: true);
            set(_tabletsGot == 0 ? "Беру табличку" : "Беру табличку " + (_tabletsGot + 1));
            return;
        }
        if (!_ui.HasPlate) { set("Жду сетку вкладки «" + tabletTab + "»"); return; }
        if (now - _stageAt < 700) return;
        Close(now, set);
    }

    private void AfterMaps(long now, Action<string> set)
    {
        ReleaseCtrl();
        OwnClick(false);
        _skip = 0;
        string tabletTab;
        bool tablets;
        lock (_gate) { tablets = _tablets; tabletTab = _tabletTab; }
        if (tablets && tabletTab.Length > 0)
        {
            _phase = TabletHover;
            _phaseAt = now;
            _haveUi = false;
            set("Открываю вкладку «" + tabletTab + "»");
            return;
        }
        Close(now, set);
    }

    private void Close(long now, Action<string> set)
    {
        ReleaseCtrl();
        _phase = CloseHover;
        _phaseAt = now;
        _haveUi = false;
        set("Закрываю Guild Stash");
    }

    private void CloseWindow(Poe2LiveReader live, PluginFrame frame, string tab, Action<string> set)
    {
        var now = Environment.TickCount64;
        if (now - _phaseAt > 2500) { Stop("Крестик Guild Stash не найден"); return; }
        if (!Poll(live, frame, tab, 0, 0, now)) return;
        if (!_ui.WindowOpen) { GoDevice(now, set); return; }
        if (!_ui.HasClose) { set("Ищу кнопку закрытия"); return; }
        Aim(_ui.CloseX, _ui.CloseY, _ui.CloseW, _ui.CloseH, frame);
        if (_phase == CloseHover)
        {
            if (now - _phaseAt < 60) return;
            GameInput.LeftDown();
            _mouseDown = true;
            _phase = CloseDown;
            _phaseAt = now;
            return;
        }
        if (now - _phaseAt < 70) return;
        GameInput.LeftUp();
        _mouseDown = false;
        OwnClick(false);
        _phase = WaitClosed;
        _phaseAt = now;
        _haveUi = false;
        set("Жду, пока окно закроется");
    }

    private void WaitUntilClosed(Poe2LiveReader live, PluginFrame frame, string tab, Action<string> set)
    {
        var now = Environment.TickCount64;
        OwnClick(false);
        if (!Poll(live, frame, tab, 0, 0, now)) return;
        if (!_ui.WindowOpen) { GoDevice(now, set); return; }
        if (now - _phaseAt > 1500) { Stop("Окно Guild Stash не закрылось"); return; }
        set("Жду, пока окно закроется");
    }

    private void GoDevice(long now, Action<string> set)
    {
        OwnClick(false);
        ReleaseCtrl();
        _el = 0;
        _sign = "";
        _shown = null;
        _chase.SetTarget(false, 0, 0);
        _hasAnchor = false;
        _phase = Device;
        _phaseAt = now;
        _stageAt = now;
        set("Ищу табличку Map Device");
    }

    private string DoneText()
    {
        if (_missingTab) return _gotMap ? "Карта взята. Укажи вкладку табличек" : "Карт этого тира нет. Укажи вкладку табличек";
        if (_gotMap && _tabletsGot > 0) return "Карта и таблички взяты";
        if (_gotMap && _tablets) return "Карта взята, табличек нет";
        if (_gotMap) return "Карта взята";
        if (_tabletsGot > 0) return "Карт этого тира нет, таблички взяты";
        if (_tablets) return "Карт этого тира нет, табличек нет";
        return "В этом тире карт нет";
    }

    private bool Poll(Poe2LiveReader live, PluginFrame frame, string tab, int tier, int page, long now)
    {
        if (_haveUi && now - _uiAt < 180) return true;
        _uiAt = now;
        _haveUi = frame.InGameState != 0
            && live.TryGuildMapUi(frame.InGameState, frame.Width, frame.Height, tab, tier, page, _skip, out _ui);
        return _haveUi;
    }

    private void Aim(float x, float y, float w, float h, PluginFrame frame)
    {
        OwnClick(true);
        GameInput.MoveMouse(frame.OriginX + (int)(x + w / 2f), frame.OriginY + (int)(y + h / 2f));
    }

    private bool Still(Poe2LiveReader live, PluginFrame frame)
    {
        if (_item == 0 || !live.TryLiveUiRect(_item, frame.Width, frame.Height, out var x, out var y, out var w, out var h)) return false;
        return MathF.Abs(x + w / 2f - _aimX) < 40f && MathF.Abs(y + h / 2f - _aimY) < 40f;
    }

    private static int Count(Poe2LiveReader live, PluginFrame frame, bool tablets)
    {
        if (!live.TryReadMainBag(frame.AreaInstance, out var bag)) return 0;
        var n = 0;
        foreach (var it in bag.Items)
            if (tablets ? IsTablet(it) : IsWaystone(it)) n++;
        return n;
    }

    private static bool IsWaystone(Poe2Live.BagItem it)
        => !IsTablet(it) && (Has(it.Path, "Waystone") || Has(it.Name, "Waystone"));

    private static bool IsTablet(Poe2Live.BagItem it)
        => Has(it.Path, "Tablet") || Has(it.Name, "Tablet");

    private static bool Has(string value, string token)
        => token.Length >= 4 && value.Length > 0 && value.Contains(token, StringComparison.OrdinalIgnoreCase);

    private bool RefreshSign(Poe2LiveReader live, PluginFrame frame, string label, out float sx, out float sy, out int gx, out int gy, out bool onScreen, out bool grounded)
    {
        sx = sy = 0f;
        gx = gy = 0;
        onScreen = false;
        grounded = false;
        List<Poe2Live.GroundLabel> labels;
        lock (_gate) labels = _labels;
        if (_el != 0 && _sign.Contains(label, StringComparison.OrdinalIgnoreCase)
            && live.TryUiElementRect(_el, frame.Width, frame.Height, out var x, out var y, out var w, out var h, _sign)
            && PlaceOf(frame, x, y, w, h, out sx, out sy, out gx, out gy, out onScreen, out grounded))
            return true;
        _el = 0;
        (nint el, string text, float rank) best = default;
        var any = false;
        foreach (var labelRow in labels)
        {
            if (labelRow.Item != 0) continue;
            if (!labelRow.Text.Contains(label, StringComparison.OrdinalIgnoreCase)) continue;
            if (!live.TryUiElementRect(labelRow.El, frame.Width, frame.Height, out var lx, out var ly, out var lw, out var lh, null)) continue;
            if (lw > 500f || lh > 200f) continue;
            if (!PlaceOf(frame, lx, ly, lw, lh, out _, out _, out var lgx, out var lgy, out var labelOnScreen, out var labelGrounded)) continue;
            if (!labelGrounded && !labelOnScreen) continue;
            var rank = MathF.Abs(lgx - frame.PlayerGrid.X) + MathF.Abs(lgy - frame.PlayerGrid.Y);
            if (!labelGrounded) rank += 100000f;
            if (any && rank >= best.rank) continue;
            any = true;
            best = (labelRow.El, labelRow.Text, rank);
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
        if (_phase is not (Approach or Device)) return;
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

    private static int ParseTier(string text)
        => int.TryParse((text ?? "").Trim(), out var n) ? Math.Clamp(n, 1, 16) : 1;

    private static string TierOptions()
    {
        var parts = new string[16];
        for (var i = 1; i <= 16; i++) parts[i - 1] = i + "=Tier " + i;
        return string.Join('|', parts);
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
