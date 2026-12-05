using POE2Radar.Core.Game;
using POE2Radar.Overlay.Input;
using POE2Radar.Overlay.Navigation;
using NumVec2 = System.Numerics.Vector2;

namespace POE2Radar.Overlay.Plugins;

/// <summary>
/// One hotkey, one step. The press starts whichever step is current. A press while that step
/// is still running stops it and stays there. A press after the step has finished starts the next one.
/// </summary>
internal sealed class AutoMapPlugin : IRadarPlugin
{
    private const int Take = 0;
    private const int Atlas = 1;
    private const int Run = 2;
    private const int Wake = 3;
    private const int Fight = 4;
    private const int Loot = 5;
    private const int Exit = 6;
    private const int Clean = 7;

    private static readonly string[] Names =
    [
        "Взять карту",
        "Запустить атлас и войти в портал",
        "Бежать к Boss",
        "Подойти к уникальному монстру",
        "Бой с боссом",
        "Подобрать лут",
        "Выход в Hideout",
        "Очистить сумку",
    ];

    private readonly object _gate = new();
    private readonly MapStarterPlugin _maps;
    private readonly AtlasPlugin _atlas;
    private readonly RadarRoutePlugin _route;
    private readonly AutoLootPlugin _loot;
    private readonly ReAgentPlugin _reagent;
    private readonly BossFightPlugin _boss;
    private readonly ExitMapPlugin _exit;
    private readonly InventoryCleanerPlugin _clean;
    private readonly FollowChase _chase;

    private string _hotkey = "F11";
    private bool _suppress;
    private bool _haveSnap;
    private bool _snapMaps, _snapAtlas, _snapRoute, _snapLoot, _snapReagent, _snapBoss, _snapExit, _snapClean;
    private string _bossName = "Boss";
    private string _wakeText = "14";
    private string _lootText = "4";
    private string _moveText = "Q";
    private string _status = "Выключен";
    private string _stepText = "0";
    private bool _enabled;
    private bool _hotDown;
    private bool _run;
    private bool _ready;
    private bool _sawBusy;
    private bool _routeStarted;
    private bool _toggled;
    private bool _lootArmed;
    private bool _reagentOwned;
    private bool _reagentPrev;
    private bool _moveHeld;
    private ushort _moveVk;
    private int _step;
    private long _startAt;
    private long _lootGrace;
    private long _area;
    private (int x, int y)[]? _shown;
    private Poe2Live.TerrainData? _terrain;
    private bool _hasWorld;
    private Vector3 _world;
    private NumVec2 _headingAnchor;
    private bool _hasAnchor;

    public AutoMapPlugin(
        MapStarterPlugin maps, AtlasPlugin atlas, RadarRoutePlugin route, AutoLootPlugin loot,
        ReAgentPlugin reagent, BossFightPlugin boss, ExitMapPlugin exit, InventoryCleanerPlugin clean,
        FollowChase chase)
    {
        _maps = maps;
        _atlas = atlas;
        _route = route;
        _loot = loot;
        _reagent = reagent;
        _boss = boss;
        _exit = exit;
        _clean = clean;
        _chase = chase;
    }

    public string Id => "automap";
    public string Title => "AutoMap";
    public string Summary => "Один хоткей на текущий шаг. Следующий шаг начинается только следующим нажатием.";
    public bool Enabled
    {
        get => _enabled;
        set
        {
            if (_suppress) { _enabled = value; return; }
            if (value) Engage();
            else Disengage();
        }
    }

    /// <summary>Load() sets the saved flag without turning the other plugins on. Engage runs after every plugin has its own saved flag.</summary>
    public bool SuppressSession { get => _suppress; set => _suppress = value; }

    public static int ClaimedVk { get; private set; }

    /// <summary>True when this text is the AutoMap hotkey, so another plugin must not start on it.</summary>
    public static bool Taken(string text) => ClaimedVk != 0 && TryHotkey(text, out var vk) && vk == ClaimedVk;

    /// <summary>Enabled flag to store while a session is on. Null means "write the plugin's current flag".</summary>
    public bool? SavedEnabled(string id)
    {
        if (!_haveSnap) return null;
        return id switch
        {
            "maps" => _snapMaps,
            "atlas" => _snapAtlas,
            "radar" => _snapRoute,
            "loot" => _snapLoot,
            "reagent" => _snapReagent,
            "boss" => _snapBoss,
            "exit" => _snapExit,
            "clean" => _snapClean,
            _ => null,
        };
    }

    public void Engage()
    {
        if (!_haveSnap)
        {
            _snapMaps = _maps.Enabled;
            _snapAtlas = _atlas.Enabled;
            _snapRoute = _route.Enabled;
            _snapLoot = _loot.Enabled;
            _snapReagent = _reagent.Enabled;
            _snapBoss = _boss.Enabled;
            _snapExit = _exit.Enabled;
            _snapClean = _clean.Enabled;
            _haveSnap = true;
        }
        _maps.Enabled = true;
        _atlas.Enabled = true;
        _route.Enabled = true;
        _loot.Enabled = true;
        _reagent.Enabled = true;
        _boss.Enabled = true;
        _exit.Enabled = true;
        _clean.Enabled = true;
        _reagent.Yield = true;
        _enabled = true;
    }

    public void Disengage()
    {
        if (_run) Cancel();
        _reagent.Yield = false;
        if (_haveSnap)
        {
            _maps.Enabled = _snapMaps;
            _atlas.Enabled = _snapAtlas;
            _route.Enabled = _snapRoute;
            _loot.Enabled = _snapLoot;
            _reagent.Enabled = _snapReagent;
            _boss.Enabled = _snapBoss;
            _exit.Enabled = _snapExit;
            _clean.Enabled = _snapClean;
            _haveSnap = false;
        }
        _enabled = false;
        lock (_gate) _status = "Выключен. Старт в боковом меню, затем " + _hotkey;
    }
    public string Status { get { lock (_gate) return _status; } }
    public Action<string>? SelectTarget { get; set; }
    public bool PauseRoute => _run && _step is Run or Loot;
    public (int x, int y)[]? ShownRoute => _shown is { Length: > 1 } pts ? pts : null;

    public IReadOnlyList<PluginField> Fields
    {
        get
        {
            lock (_gate)
                return
                [
                    new("hotkey", "Хоткей", "text", _hotkey),
                    new("boss", "Имя ориентира", "text", _bossName),
                    new("wake", "Подойти к боссу, клеток", "text", _wakeText),
                    new("lootwait", "Ждать лут, секунд", "text", _lootText),
                    new("move", "Клавиша бега", "text", _moveText),
                    new("step", "Текущий шаг", "readonly", _stepText),
                ];
        }
    }

    public void SetField(string key, string value)
    {
        lock (_gate)
        {
            if (key == "hotkey") _hotkey = (value ?? "").Trim();
            else if (key == "boss") _bossName = (value ?? "").Trim();
            else if (key == "wake") _wakeText = (value ?? "").Trim();
            else if (key == "lootwait") _lootText = (value ?? "").Trim();
            else if (key == "move") _moveText = (value ?? "").Trim();
        }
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

    public void Release() => Cancel();

    /// <summary>Leave the current step unfinished and move the hotkey on to the next one.</summary>
    public void Skip()
    {
        if (_run) Cancel();
        _ready = false;
        _step = (_step + 1) % Names.Length;
        lock (_gate) _status = "Шаг пропущен. Сейчас " + (_step + 1) + ". " + Names[_step];
    }

    public void Tick(Poe2LiveReader live, IReadOnlyList<Poe2Live.EntityDot> entities, PluginFrame frame)
    {
        string hotkey, bossName, wakeText, lootText, moveText;
        lock (_gate)
        {
            hotkey = _hotkey;
            bossName = _bossName;
            wakeText = _wakeText;
            lootText = _lootText;
            moveText = _moveText;
            _stepText = (_step + 1) + ". " + Names[_step];
        }
        ClaimedVk = _enabled && TryHotkey(hotkey, out var claimed) ? claimed : 0;
        void Set(string status) { lock (_gate) _status = status; }

        if (frame.AreaHash != _area)
        {
            var changed = _area != 0;
            _area = frame.AreaHash;
            if (changed && _run && _step is Run or Wake or Fight or Loot)
            {
                Cancel();
                Set("Смена зоны. " + hotkey + " повторит этот шаг");
                return;
            }
        }

        if (!_enabled)
        {
            Set("Выключен. Старт в боковом меню, затем " + hotkey);
            return;
        }

        var edge = frame.InputEnabled && frame.Focused && frame.InGame && Edge(hotkey, ref _hotDown);
        if (edge)
        {
            if (_run) { Cancel(); Set("Шаг остановлен. " + hotkey + " запустит его снова"); return; }
            if (_ready) { _step = (_step + 1) % Names.Length; _ready = false; }
            Start();
        }

        if (!_run)
        {
            _reagent.Yield = true;
            if (!_ready) Set((_step + 1) + ". " + Names[_step] + " — " + hotkey);
            return;
        }
        if (!frame.InputEnabled) { Set("Пауза (F8)"); return; }
        if (!frame.InGame || !frame.Focused)
        {
            Set(frame.Focused ? "Не в зоне" : "Окно игры не в фокусе");
            return;
        }

        var now = Environment.TickCount64;
        switch (_step)
        {
            case Take: Watch(_maps.Busy, _maps.StepOk, now); break;
            case Atlas: Watch(_atlas.Busy, _atlas.StepOk, now); break;
            case Run: WatchRun(frame, bossName, now); break;
            case Wake: WatchWake(live, entities, frame, wakeText, moveText, now); break;
            case Fight: Watch(_boss.Busy, _boss.StepOk, now); break;
            case Loot: WatchLoot(live, frame, lootText, moveText, now); break;
            case Exit: Watch(_exit.Busy, _exit.StepOk, now); break;
            default: Watch(_clean.Busy, _clean.StepOk, now); break;
        }
    }

    private void Start()
    {
        _run = true;
        _sawBusy = false;
        _routeStarted = false;
        _toggled = false;
        _lootGrace = 0;
        _startAt = Environment.TickCount64;
        _shown = null;
        lock (_gate) _status = "Шаг " + (_step + 1) + ": " + Names[_step];
        switch (_step)
        {
            case Take:
                _reagent.Yield = true;
                _maps.RequestStart();
                break;
            case Atlas:
                _reagent.Yield = true;
                _atlas.RequestStart();
                break;
            case Run:
                _reagent.Yield = false;
                UseReagent(true);
                break;
            case Wake:
                _reagent.Yield = true;
                break;
            case Fight:
                _reagent.Yield = false;
                UseReagent(true);
                _boss.RequestStart();
                break;
            case Loot:
                _reagent.Yield = true;
                ArmLoot();
                break;
            case Exit:
                _reagent.Yield = true;
                _exit.RequestStart();
                break;
            default:
                _reagent.Yield = true;
                _clean.RequestStart();
                break;
        }
    }

    private void Watch(bool busy, bool ok, long now)
    {
        if (busy) _sawBusy = true;
        else if (_sawBusy || now - _startAt > 2500) Finish(ok);
    }

    private void WatchRun(PluginFrame frame, string bossName, long now)
    {
        if (!_routeStarted)
        {
            var pick = FindBoss(frame, bossName);
            if (pick is null)
            {
                if (now - _startAt > 4000) Finish(false);
                else lock (_gate) _status = "Ищу ориентир «" + bossName + "»";
                return;
            }
            if (!pick.Value.Selected)
            {
                if (!_toggled) { SelectTarget?.Invoke(pick.Value.Id); _toggled = true; }
                lock (_gate) _status = "Отмечаю «" + pick.Value.Name + "»";
                return;
            }
            _route.RequestStart(pick.Value.Id);
            _routeStarted = true;
            ArmLoot();
            _sawBusy = true;
        }
        _sawBusy = true;
        if (_route.Running) { lock (_gate) _status = "Бегу к цели. ReAgent жмёт умения, лут по пути забирается"; return; }
        if (_route.Arrived)
        {
            if (_loot.Driving) { lock (_gate) _status = "Подбираю лут у конца маршрута"; return; }
            if (_lootGrace == 0) _lootGrace = now;
            if (now - _lootGrace < 700) return;
            Finish(true);
            return;
        }
        if (now - _startAt > 3000) Finish(false);
    }

    private void WatchWake(Poe2LiveReader live, IReadOnlyList<Poe2Live.EntityDot> entities, PluginFrame frame, string wakeText, string moveText, long now)
    {
        _sawBusy = true;
        var player = frame.PlayerGrid;
        if (!TryUnique(entities, player, out var grid, out var dist))
        {
            ReleaseMove();
            _chase.SetTarget(false, 0, 0);
            _shown = null;
            if (now - _startAt > 12000) Finish(false);
            else lock (_gate) _status = "Жду уникального монстра";
            return;
        }
        var radius = Parse(wakeText, 14f);
        if (dist <= radius)
        {
            ReleaseMove();
            _chase.SetTarget(false, 0, 0);
            _shown = null;
            Finish(true);
            return;
        }
        if (!TryKey(moveText, out var moveVk)) { Finish(false); return; }
        _chase.SetTarget(true, (int)grid.X, (int)grid.Y);
        var pts = _chase.Points;
        _shown = pts.Length > 1 ? pts : null;
        var aim = grid;
        if (pts.Length > 1 && MoveAim.AimAlong(player, TravelHeading(player), pts, out var along)) aim = along;
        var z = PlayerZ(live, frame);
        MoveAim.Place(frame, aim, player, z, _terrain);
        HoldMove(moveVk);
        lock (_gate) _status = $"Подхожу к уникальному — {dist:0} клеток";
    }

    private void WatchLoot(Poe2LiveReader live, PluginFrame frame, string lootText, string moveText, long now)
    {
        _sawBusy = true;
        var waitMs = (long)(Parse(lootText, 4f) * 1000f);
        var player = frame.PlayerGrid;
        if (_loot.Driving)
        {
            ReleaseMove();
            _chase.SetTarget(false, 0, 0);
            _shown = null;
            lock (_gate) _status = "Подбираю лут";
            return;
        }
        if (_boss.HasDeath)
        {
            var spot = _boss.DeathGrid + new NumVec2(8f, 0f);
            var dist = NumVec2.Distance(player, spot);
            if (dist > 12f && TryKey(moveText, out var moveVk))
            {
                _chase.SetTarget(true, (int)spot.X, (int)spot.Y);
                var pts = _chase.Points;
                _shown = pts.Length > 1 ? pts : null;
                var aim = spot;
                if (pts.Length > 1 && MoveAim.AimAlong(player, TravelHeading(player), pts, out var along)) aim = along;
                MoveAim.Place(frame, aim, player, PlayerZ(live, frame), _terrain);
                HoldMove(moveVk);
                lock (_gate) _status = $"Иду к месту смерти — {dist:0} клеток";
                return;
            }
        }
        ReleaseMove();
        _chase.SetTarget(false, 0, 0);
        _shown = null;
        if (_lootGrace == 0) _lootGrace = now;
        if (now - _lootGrace < waitMs) { lock (_gate) _status = "Жду, появится ли лут"; return; }
        Finish(true);
    }

    private void Finish(bool ok)
    {
        var name = Names[_step];
        _run = false;
        _sawBusy = false;
        ReleaseMove();
        _shown = null;
        _chase.SetTarget(false, 0, 0);
        _route.YieldMove = false;
        if (_lootArmed) { _loot.DisarmForce(); _lootArmed = false; }
        if (_reagentOwned) { _reagent.Enabled = _reagentPrev; _reagentOwned = false; }
        _reagent.Yield = _enabled;
        _ready = ok;
        lock (_gate) _status = ok
            ? "Готово: " + name + ". Хоткей — следующий шаг"
            : name + " не завершился. Хоткей повторит этот шаг";
    }

    private void Cancel()
    {
        _maps.CancelStep();
        _atlas.CancelStep();
        _boss.CancelStep();
        _exit.CancelStep();
        _clean.CancelStep();
        if (_route.Running) _route.CancelRun();
        _run = false;
        _ready = false;
        _sawBusy = false;
        ReleaseMove();
        _shown = null;
        _chase.SetTarget(false, 0, 0);
        _route.YieldMove = false;
        if (_lootArmed) { _loot.DisarmForce(); _lootArmed = false; }
        if (_reagentOwned) { _reagent.Enabled = _reagentPrev; _reagentOwned = false; }
        _reagent.Yield = false;
    }

    private void UseReagent(bool on)
    {
        if (on && !_reagentOwned)
        {
            _reagentPrev = _reagent.Enabled;
            _reagent.Enabled = true;
            _reagentOwned = true;
        }
    }

    private void ArmLoot()
    {
        if (_lootArmed) return;
        _loot.ArmForce();
        _lootArmed = true;
    }

    private static NavPick? FindBoss(PluginFrame frame, string names)
    {
        if (string.IsNullOrWhiteSpace(names) || frame.Nav is not { Count: > 0 } nav) return null;
        var tokens = names.Split([',', ';', '|'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (tokens.Length == 0) return null;
        NavPick? best = null;
        var bestD = float.MaxValue;
        var player = frame.PlayerGrid;
        foreach (var pick in nav)
        {
            var match = false;
            foreach (var token in tokens)
            {
                if (string.Equals(pick.Name, token, StringComparison.OrdinalIgnoreCase)
                    || (token.Length >= 4 && pick.Name.Contains(token, StringComparison.OrdinalIgnoreCase)))
                { match = true; break; }
            }
            if (!match) continue;
            var dx = pick.X - player.X;
            var dy = pick.Y - player.Y;
            var d = dx * dx + dy * dy;
            if (d >= bestD) continue;
            bestD = d;
            best = pick;
        }
        return best;
    }

    private static bool TryUnique(IReadOnlyList<Poe2Live.EntityDot> entities, NumVec2 player, out NumVec2 grid, out float dist)
    {
        grid = default;
        dist = float.MaxValue;
        var any = false;
        foreach (var e in entities)
        {
            if (e.Category != Poe2Live.EntityCategory.Monster || e.Rarity != Poe2Live.Rarity.Unique) continue;
            if (e.IsFriendly || !e.HasLife || e.HpCur <= 0) continue;
            var d = NumVec2.Distance(player, e.Grid);
            if (d >= dist) continue;
            dist = d;
            grid = e.Grid;
            any = true;
        }
        return any;
    }

    private float PlayerZ(Poe2LiveReader live, PluginFrame frame)
    {
        if (frame.LocalPlayer != 0 && live.TryWorld(frame.LocalPlayer, out var world) && float.IsFinite(world.Z)) return world.Z;
        return _hasWorld ? _world.Z : 0f;
    }

    private NumVec2 TravelHeading(NumVec2 player)
    {
        if (!_hasAnchor) { _headingAnchor = player; _hasAnchor = true; return NumVec2.Zero; }
        var heading = player - _headingAnchor;
        if (heading.LengthSquared() > 16f)
            _headingAnchor = player - NumVec2.Normalize(heading) * 2f;
        return heading;
    }

    private void HoldMove(ushort vk)
    {
        if (!_moveHeld || _moveVk != vk) { ReleaseMove(); GameInput.KeyDown(vk); _moveHeld = true; _moveVk = vk; }
    }

    private void ReleaseMove()
    {
        if (!_moveHeld) return;
        GameInput.KeyUp(_moveVk);
        _moveHeld = false;
    }

    private static float Parse(string text, float fallback)
        => float.TryParse((text ?? "").Trim().Replace(',', '.'), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var n)
            ? Math.Clamp(n, 1f, 60f) : fallback;

    private static bool Edge(string hotkey, ref bool wasDown)
    {
        var down = TryHotkey(hotkey, out var vk) && GameInput.IsDown(vk);
        var edge = down && !wasDown;
        wasDown = down;
        return edge;
    }

    private static bool TryKey(string text, out ushort vk)
    {
        vk = 0;
        if (text.Length != 1) return false;
        var c = char.ToUpperInvariant(text[0]);
        if (c is >= 'A' and <= 'Z' or >= '0' and <= '9') { vk = c; return true; }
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
        { vk = 0x70 + n - 1; return true; }
        return false;
    }
}
