using System.Text.Json;
using POE2Radar.Core.Game;
using POE2Radar.Overlay.Input;

namespace POE2Radar.Overlay.Plugins;

/// <summary>
/// Rule runner in the shape of ReAgent: conditions on life, buffs, skills, hostile counts and corpses,
/// then a key press, a hold, a flag or a timer. Flasks stay on the overlay's own auto-flask.
/// </summary>
internal sealed class ReAgentPlugin : IEditorPlugin
{
    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
    };

    private readonly object _gate = new();
    private readonly Dictionary<string, (string Src, Func<RgWorld, object?>? Fn, string Err)> _expr = new();
    private readonly Dictionary<string, long> _lastFire = new();
    private readonly HashSet<string> _held = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<RgHot> _hots = new();

    private RgConfig _cfg = RgConfig.CreateDefault();
    private string _dir = "";
    private string _status = "Off";
    private RgLive _live = new();
    private long _combatAt;
    private Poe2Live.CombatRead? _combat;
    private long _cooldownAt;
    private bool _mouseGate;
    private int _tapVk;
    private int _tapMouse;
    private long _tapUpAt;
    private bool _enabled;
    private long _logAt;
    private long _holdPulse;
    private string _logLine = "";
    private int _dump;

    public string Id => "reagent";
    public string Title => "ReAgent";
    public string Editor => "reagent";
    public string Summary => "Кнопка и строка условия. Нажатие жмёт клавишу с заданным интервалом. Зажатие держит клавишу, пока условие верно, и отпускает, когда оно пропадает. Только при фокусе PoE2 и включённом F8.";
    public bool Enabled { get => _enabled; set => _enabled = value; }
    public string Status => _status;
    public IReadOnlyList<PluginField> Fields => Array.Empty<PluginField>();
    public void SetField(string key, string value) { }

    public void LoadStore(string directory)
    {
        _dir = directory;
        try
        {
            var path = Path.Combine(directory, "reagent.json");
            if (!File.Exists(path)) return;
            var cfg = JsonSerializer.Deserialize<RgConfig>(File.ReadAllText(path), JsonOpts);
            if (cfg == null) return;
            Normalize(cfg, installSample: true);
            lock (_gate) _cfg = cfg;
        }
        catch { /* a broken file keeps the sample profile */ }
    }

    public void SaveStore(string directory)
    {
        try
        {
            Directory.CreateDirectory(directory);
            RgConfig cfg;
            lock (_gate) cfg = _cfg;
            File.WriteAllText(Path.Combine(directory, "reagent.json"), JsonSerializer.Serialize(cfg, JsonOpts));
        }
        catch { /* the dashboard will show the last status */ }
    }

    public object Panel()
    {
        lock (_gate)
        {
            return new
            {
                config = _cfg,
                live = _live,
                ailments = RgWorld.Ailments.Keys.OrderBy(k => k).ToArray(),
            };
        }
    }

    public void ApplyPanel(JsonElement panel)
    {
        if (!panel.TryGetProperty("config", out var node)) return;
        var cfg = JsonSerializer.Deserialize<RgConfig>(node.GetRawText(), JsonOpts);
        if (cfg == null) return;
        Normalize(cfg, installSample: false);
        lock (_gate)
        {
            _cfg = cfg;
            _expr.Clear();
        }
    }

    public void RequestDump() => Interlocked.Exchange(ref _dump, 1);

    public void Release() => DropInputs();

    /// <summary>BossFight sets this for a frame when the character must dodge instead of attacking.</summary>
    public bool Yield { get; set; }

    public void Tick(Poe2LiveReader live, IReadOnlyList<Poe2Live.EntityDot> entities, PluginFrame frame)
    {
        FinishTap();
        if (!_enabled)
        {
            DropInputs();
            SetStatus("Off");
            return;
        }
        if (Yield)
        {
            DropInputs();
            SetStatus("Пауза");
            return;
        }

        var now = Environment.TickCount64;
        if (frame.LocalPlayer != 0 && now - _combatAt > 200)
        {
            _combatAt = now;
            try { _combat = live.ReadCombat(frame.LocalPlayer); }
            catch (Exception ex)
            {
                _combat = new Poe2Live.CombatRead { Note = ex.Message };
            }
        }

        var vitals = frame.LocalPlayer != 0 ? live.PlayerVitals(frame.LocalPlayer) : null;
        var code = frame.AreaInstance != 0 ? live.AreaCode(frame.AreaInstance) : "";
        var area = frame.AreaInstance != 0 ? live.AreaName(frame.AreaInstance) : "";
        var kind = ZoneKind(code, area);
        var combat = _combat;
        var world = new RgWorld
        {
            Hp = vitals?.HpPct ?? 100,
            Mana = vitals?.ManaPct ?? 100,
            Es = vitals?.EsPct ?? 100,
            HpCur = vitals?.HpCur ?? 0,
            HpMax = vitals?.HpUnreserved ?? 0,
            ManaCur = vitals?.ManaCur ?? 0,
            ManaMax = vitals?.ManaUnreserved ?? 0,
            EsCur = vitals?.EsCur ?? 0,
            EsMax = vitals?.EsUnreserved ?? 0,
            IsTown = kind == "town",
            IsHideout = kind == "hideout",
            IsMap = kind == "map",
            AreaName = area,
            AreaCode = code,
            Entities = entities,
            Player = frame.PlayerGrid,
            Now = now,
        };
        if (combat != null)
        {
            foreach (var b in combat.Buffs) world.Buffs.Add((b.Name, b.SecondsLeft, b.Charges));
            foreach (var s in combat.Skills) world.Skills.Add(s.Name);
        }
        world.BuffsReady = combat?.BuffsReady == true;
        world.Grace = world.BuffsReady && world.Buffs.Any(b => b.Name.Equals("grace_period", StringComparison.OrdinalIgnoreCase));

        RgConfig cfg;
        lock (_gate) cfg = _cfg;
        world.MaxRange = Math.Clamp(cfg.MaxRange, 10, 500);
        var monsters = world.CountMonsters(world.MaxRange, "any");
        var corpses = world.CountCorpses(world.MaxRange);

        var canAct = frame.InGame && frame.Focused && frame.InputEnabled && vitals is { } life && life.HpCur > 0
            && (cfg.IgnoreGrace || !world.Grace);
        if (!canAct) DropInputs();

        var fired = "";
        _hots.Clear();
        var wantHold = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        world.LastFire = _lastFire;
        if (frame.InGame && vitals != null)
        {
            foreach (var rule in cfg.Rules)
            {
                if (!rule.Enabled || string.IsNullOrWhiteSpace(rule.Expr)) continue;
                world.RuleId = rule.Id;
                var hot = ExprHot(rule, world, out var err);
                _hots.Add(new RgHot { Id = rule.Id, Hot = hot, Error = err });
                if (!canAct || string.IsNullOrWhiteSpace(rule.Key)) continue;
                var key = rule.Key.Trim();
                if (rule.Mode == "hold")
                {
                    if (hot) wantHold.Add(key);
                    if (hot && string.IsNullOrEmpty(fired)) fired = "Зажата " + key;
                    continue;
                }
                if (!hot) continue;
                var interval = Math.Max(0.05, rule.MinInterval);
                if (_lastFire.TryGetValue(rule.Id, out var last) && now - last < interval * 1000d) continue;
                if (now < _cooldownAt || wantHold.Contains(key)) continue;
                if (!Tap(key, now)) { fired = "Непонятная кнопка " + key; continue; }
                _lastFire[rule.Id] = now;
                _cooldownAt = now + Math.Clamp(cfg.CooldownMs, 0, 2000);
                if (string.IsNullOrEmpty(fired)) fired = "Нажата " + key;
            }
        }
        if (canAct) SyncHolds(wantHold, now);
        else DropInputs();
        var mouseHeld = _tapMouse != 0 || _held.Any(k => k.Equals("LMB", StringComparison.OrdinalIgnoreCase) || k.Equals("RMB", StringComparison.OrdinalIgnoreCase) || k.Equals("MMB", StringComparison.OrdinalIgnoreCase));
        if (_mouseGate != mouseHeld) { _mouseGate = mouseHeld; GameInput.HoldClickThrough = mouseHeld; }

        var block = !frame.InGame ? "не в зоне"
            : vitals == null ? "жизнь не читается"
            : !frame.Focused ? "окно игры не в фокусе — кликни в Path of Exile 2"
            : !frame.InputEnabled ? "F8 выключен"
            : (vitals?.HpCur ?? 1) <= 0 ? "персонаж мёртв"
            : world.Grace && !cfg.IgnoreGrace ? "неуязвимость после входа"
            : "";
        var anyHot = _hots.Any(h => h.Hot);
        var status = block.Length > 0
            ? $"{monsters} врагов в радиусе {world.MaxRange}. " + (anyHot ? "Условие верно, кнопка не жмётся: " : "Кнопка не жмётся: ") + block
            : !string.IsNullOrEmpty(fired) ? $"{fired}. Врагов {monsters}"
            : anyHot ? "Условие верно, ждёт интервал"
            : $"Ждёт условие. Врагов в радиусе {world.MaxRange}: {monsters}";
        if (string.IsNullOrEmpty(fired))
        {
            var problem = errOf(_hots);
            if (problem.Length > 0) status = problem;
        }

        Trace(status, world, frame, canAct, monsters, corpses, Interlocked.Exchange(ref _dump, 0) == 1);

        lock (_gate)
        {
            _status = status;
            _live = new RgLive
            {
                Status = status,
                Note = combat?.Note ?? "",
                Area = string.IsNullOrEmpty(area) ? code : area,
                Kind = kind,
                Hp = world.Hp,
                Mana = world.Mana,
                Es = world.Es,
                Monsters = monsters,
                Corpses = corpses,
                Buffs = world.Buffs.Select(b => b.Left >= 0 ? $"{b.Name} {b.Left:0.0}s" : b.Name).ToList(),
                Skills = world.Skills.OrderBy(s => s).ToList(),
                Rules = _hots.ToList(),
            };
        }

        static string errOf(List<RgHot> hots)
        {
            foreach (var h in hots)
                if (!string.IsNullOrEmpty(h.Error)) return h.Error;
            return "";
        }
    }

    private void Trace(string status, RgWorld world, PluginFrame frame, bool canAct, int monsters, int corpses, bool dump)
    {
        var held = _held.Count == 0 ? "-" : string.Join(",", _held);
        var os = new List<string>();
        foreach (var key in _held)
            if (TryKey(key, out var vk, out var mouse) && mouse == 0)
                os.Add(key + (GameInput.IsDown(vk) ? "=down" : "=up"));
        var line = $"{status} | monsters={monsters} corpses={corpses} held={held} os={(os.Count == 0 ? "-" : string.Join(",", os))} can={(canAct ? "yes" : "no")} focus={(frame.Focused ? "yes" : "no")} f8={(frame.InputEnabled ? "yes" : "no")} hp={world.Hp:0} at={world.Player.X:0},{world.Player.Y:0}";
        var now = Environment.TickCount64;
        if (!dump && line == _logLine && now - _logAt < 1000) return;
        _logLine = line;
        _logAt = now;
        if (dump) line += Environment.NewLine + Nearby(world);
        WriteLog(line);
    }

    private static string Nearby(RgWorld world)
    {
        var rows = new List<(float D, string Text)>();
        foreach (var e in world.Entities)
        {
            if (e.Category != Poe2Live.EntityCategory.Monster) continue;
            var dx = e.Grid.X - world.Player.X;
            var dy = e.Grid.Y - world.Player.Y;
            var d = MathF.Sqrt(dx * dx + dy * dy);
            var meta = e.Metadata ?? "";
            var slash = meta.LastIndexOf('/');
            if (slash >= 0 && slash < meta.Length - 1) meta = meta[(slash + 1)..];
            rows.Add((d, $"  {d:0} {(e.IsFriendly ? "friend" : "foe")} {(e.IsAlive ? "alive" : "dead")} {e.HpCur}/{e.HpMax} {e.Rarity} {meta}"));
        }
        rows.Sort((a, b) => a.D.CompareTo(b.D));
        if (rows.Count == 0) return "  no monsters in the entity list";
        return string.Join(Environment.NewLine, rows.Take(12).Select(r => r.Text));
    }

    private static void WriteLog(string line)
    {
        try
        {
            var path = Path.Combine(AppContext.BaseDirectory, "reagent-debug.log");
            if (File.Exists(path) && new FileInfo(path).Length > 400_000) File.Delete(path);
            File.AppendAllText(path, DateTime.Now.ToString("HH:mm:ss.fff ") + line + Environment.NewLine);
        }
        catch { /* the log must never take the overlay down */ }
    }

    private bool Tap(string key, long now)
    {
        if (!TryKey(key, out var vk, out var mouse)) return false;
        if (mouse != 0)
        {
            MouseDown(mouse);
            _tapMouse = mouse;
            _tapVk = 0;
        }
        else
        {
            GameInput.KeyDown((ushort)vk);
            _tapVk = vk;
            _tapMouse = 0;
        }
        _tapUpAt = now + 50;
        return true;
    }

    private void FinishTap()
    {
        if (_tapUpAt == 0 || Environment.TickCount64 < _tapUpAt) return;
        _tapUpAt = 0;
        if (_tapVk != 0 && !_held.Contains(VkName(_tapVk))) GameInput.KeyUp((ushort)_tapVk);
        if (_tapMouse != 0 && !_held.Contains(MouseName(_tapMouse))) MouseUp(_tapMouse);
        _tapVk = 0;
        _tapMouse = 0;
    }

    private void SyncHolds(HashSet<string> want, long now)
    {
        foreach (var key in _held.ToArray())
            if (!want.Contains(key)) { ReleaseKey(key); _held.Remove(key); }
        foreach (var key in want)
        {
            if (!_held.Add(key)) continue;
            if (!Press(key)) _held.Remove(key);
        }
        if (now - _holdPulse < 150) return;
        _holdPulse = now;
        foreach (var key in _held)
            if (TryKey(key, out var vk, out var mouse) && mouse == 0 && !GameInput.IsDown(vk))
                GameInput.KeyDown((ushort)vk);
    }

    private static bool Press(string key)
    {
        if (!TryKey(key, out var vk, out var mouse)) return false;
        if (mouse != 0) MouseDown(mouse);
        else GameInput.KeyDown((ushort)vk);
        return true;
    }

    private void ReleaseKey(string key)
    {
        if (!TryKey(key, out var vk, out var mouse)) return;
        _held.Remove(key);
        if (mouse != 0) MouseUp(mouse);
        else GameInput.KeyUp((ushort)vk);
    }

    private void DropInputs()
    {
        foreach (var key in _held.ToArray()) ReleaseKey(key);
        _held.Clear();
        FinishTap();
        if (_tapVk != 0) GameInput.KeyUp((ushort)_tapVk);
        if (_tapMouse != 0) MouseUp(_tapMouse);
        _tapVk = 0;
        _tapMouse = 0;
        _tapUpAt = 0;
    }

    private bool ExprHot(RgRule rule, RgWorld world, out string error)
    {
        error = "";
        if (!_expr.TryGetValue(rule.Id, out var cached) || cached.Src != (rule.Expr ?? ""))
        {
            var ok = RgExpr.TryCompile(rule.Expr, out var fn, out error);
            cached = (rule.Expr ?? "", ok ? fn : null, error);
            _expr[rule.Id] = cached;
        }
        error = cached.Err;
        if (cached.Fn == null) return false;
        try { return RgExpr.Truth(cached.Fn(world)); }
        catch (Exception ex) { error = ex.Message; return false; }
    }

    private void SetStatus(string status)
    {
        lock (_gate) { _status = status; _live.Status = status; }
    }

    private static void Normalize(RgConfig cfg, bool installSample)
    {
        cfg.Rules ??= new();
        cfg.CooldownMs = Math.Clamp(cfg.CooldownMs, 0, 2000);
        cfg.MaxRange = Math.Clamp(cfg.MaxRange, 10, 500);
        if (installSample && (cfg.Rules.Count == 0 || cfg.Rules.All(r => string.IsNullOrWhiteSpace(r.Expr))))
            cfg.Rules = RgConfig.CreateDefault().Rules;
        foreach (var rule in cfg.Rules)
        {
            if (string.IsNullOrWhiteSpace(rule.Id)) rule.Id = Guid.NewGuid().ToString("N")[..8];
            rule.Mode = string.Equals(rule.Mode, "hold", StringComparison.OrdinalIgnoreCase) ? "hold" : "press";
            rule.Key = string.IsNullOrWhiteSpace(rule.Key) ? "E" : rule.Key.Trim();
            rule.Expr ??= "";
            rule.When ??= new();
            rule.Actions ??= new();
            if (rule.MinInterval < 0.05) rule.MinInterval = 0.3;
        }
    }

    public static string ZoneKind(string code, string name)
    {
        if (Has(code, "Hideout") || Has(name, "Hideout")) return "hideout";
        if (Has(code, "town") || Has(name, "Town") || Has(name, "Encampment") || Has(name, "Village")) return "town";
        if (Has(code, "Sanctum") || Has(name, "Sanctum")) return "peaceful";
        return "map";
        static bool Has(string s, string part) => s?.Contains(part, StringComparison.OrdinalIgnoreCase) == true;
    }

    public static bool KeyIsDown(string key)
        => TryKey(key, out var vk, out var mouse) && (mouse != 0 ? MouseIsDown(mouse) : GameInput.IsDown(vk));

    private static bool TryKey(string text, out int vk, out int mouse)
    {
        vk = 0;
        mouse = 0;
        var s = (text ?? "").Trim();
        if (s.Length == 0) return false;
        if (s.Equals("LMB", StringComparison.OrdinalIgnoreCase) || s.Equals("Mouse1", StringComparison.OrdinalIgnoreCase)) { mouse = 1; return true; }
        if (s.Equals("RMB", StringComparison.OrdinalIgnoreCase) || s.Equals("Mouse2", StringComparison.OrdinalIgnoreCase)) { mouse = 2; return true; }
        if (s.Equals("MMB", StringComparison.OrdinalIgnoreCase) || s.Equals("Mouse3", StringComparison.OrdinalIgnoreCase)) { mouse = 3; return true; }
        if (s.Length == 1 && char.IsLetter(s[0])) { vk = char.ToUpperInvariant(s[0]); return true; }
        if (s.Length == 1 && char.IsDigit(s[0])) { vk = s[0]; return true; }
        if ((s[0] is 'F' or 'f') && int.TryParse(s[1..], out var f) && f is >= 1 and <= 12) { vk = 0x70 + f - 1; return true; }
        vk = s.ToUpperInvariant() switch
        {
            "SPACE" => 0x20,
            "TAB" => 0x09,
            "SHIFT" => 0x10,
            "CTRL" or "CONTROL" => 0x11,
            "ALT" => 0x12,
            "ESC" or "ESCAPE" => 0x1B,
            _ => 0,
        };
        return vk != 0;
    }

    private static string VkName(int vk) => vk is >= 0x70 and <= 0x7B ? "F" + (vk - 0x70 + 1) : ((char)vk).ToString();
    private static string MouseName(int mouse) => mouse switch { 1 => "LMB", 2 => "RMB", _ => "MMB" };

    private static void MouseDown(int mouse)
    {
        if (mouse == 1) GameInput.LeftDown();
        else if (mouse == 2) GameInput.RightDown();
        else GameInput.MiddleDown();
    }

    private static void MouseUp(int mouse)
    {
        if (mouse == 1) GameInput.LeftUp();
        else if (mouse == 2) GameInput.RightUp();
        else GameInput.MiddleUp();
    }

    private static bool MouseIsDown(int mouse) => mouse switch
    {
        1 => GameInput.IsDown(0x01),
        2 => GameInput.IsDown(0x02),
        _ => GameInput.IsDown(0x04),
    };
}

internal sealed class RgLive
{
    public string Status { get; set; } = "";
    public string Note { get; set; } = "";
    public string Area { get; set; } = "";
    public string Kind { get; set; } = "";
    public float Hp { get; set; }
    public float Mana { get; set; }
    public float Es { get; set; }
    public int Monsters { get; set; }
    public int Corpses { get; set; }
    public List<string> Buffs { get; set; } = new();
    public List<string> Skills { get; set; } = new();
    public List<RgHot> Rules { get; set; } = new();
}

internal sealed class RgHot
{
    public string Id { get; set; } = "";
    public bool Hot { get; set; }
    public string Error { get; set; } = "";
}

