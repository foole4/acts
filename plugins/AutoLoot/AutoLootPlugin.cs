using System.Text.Json;
using POE2Radar.Core.Game;
using POE2Radar.Core.Pathfinding;
using POE2Radar.Overlay.Input;
using POE2Radar.Overlay.Navigation;
using IOPath = System.IO.Path;
using NumVec2 = System.Numerics.Vector2;

namespace POE2Radar.Overlay.Plugins;

/// <summary>
/// Picks up dropped items by clicking their ground labels. Signs (portals and other non-item text)
/// are left to the Signs plugin. Auto mode clicks only inside the radius. The force hotkey walks
/// to anything farther, then clicks once it is inside the radius. A picked-up item disappears from
/// the entity list and the next target is taken on the following frame.
/// </summary>
internal sealed class AutoLootPlugin : IRadarPlugin, IEditorPlugin
{
    private sealed record Rule(string Kind, string Text, string Match);

    private readonly FollowChase _chase;
    private readonly object _gate = new();
    private readonly List<Rule> _rules = [];
    private readonly Dictionary<nint, int> _stacks = new();
    private readonly Dictionary<nint, long> _skipUntil = new();
    private readonly Dictionary<nint, int> _tries = new();

    private string _radiusText = "20";
    private string _keyText = "Q";
    private string _hotText = "Z";
    private string _mode = "game";
    private string _filterName = "";
    private bool _auto = true;
    private bool _enabled;
    private string _status = "Выключен";
    private string? _storeDir;
    private DateTime _storeStamp;
    private long _storeCheck;

    private List<Poe2Live.GroundLabel> _labels = [];
    private bool _force;
    private bool _hotDown;
    private nint _target;
    private nint _clickEl;
    private string _targetName = "";
    private int _phase;
    private long _phaseAt;
    private int _clicks;
    private bool _held;
    private ushort _heldVk;
    private bool _ownClick;
    private long _area;
    private Poe2Live.TerrainData? _terrain;
    private bool _hasWorld;
    private Vector3 _world;
    private NumVec2 _headingAnchor;
    private bool _hasAnchor;
    private (int x, int y)[]? _shown;
    private LootFilter? _parsed;
    private string _parsedName = "";
    private DateTime _parsedStamp;

    public AutoLootPlugin(FollowChase chase) => _chase = chase;

    public string Id => "loot";
    public string Title => "Автолут";
    public string Editor => "loot";
    public string Summary => "Подбирает только лут. В радиусе кликает сам. Хоткей заставляет добежать до остального лута и поднять его. Надписи вроде порталов не трогает.";
    public bool Enabled { get => _enabled; set => _enabled = value; }
    public string Status { get { lock (_gate) return _status; } }
    public (int x, int y)[]? ShownRoute => _shown;

    public IReadOnlyList<PluginField> Fields
    {
        get
        {
            lock (_gate) return
            [
                new("radius", "Радиус подбора (клетки, 0 = как только на экране)", "text", _radiusText),
                new("key", "Клавиша бега", "text", _keyText),
                new("hot", "Хоткей: собрать всё", "text", _hotText),
                new("auto", "Авто в радиусе (1 или 0)", "text", _auto ? "1" : "0"),
                new("mode", "Режим: game, custom или file", "text", _mode),
                new("filter", "Имя файла фильтра", "text", _filterName),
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
                case "hot": _hotText = value.Trim(); break;
                case "auto": _auto = value.Trim() is "1" or "true" or "on"; break;
                case "mode": _mode = value.Trim().Length == 0 ? "game" : value.Trim(); break;
                case "filter": _filterName = value.Trim(); break;
            }
        }
    }

    public object Panel()
    {
        lock (_gate)
        {
            var dir = _storeDir ?? "";
            var files = Array.Empty<string>();
            if (dir.Length > 0 && Directory.Exists(dir))
                files = Directory.GetFiles(dir, "*.filter").Select(IOPath.GetFileName).Where(n => n != null).Cast<string>().OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToArray()!;
            return new
            {
                radius = _radiusText,
                key = _keyText,
                hot = _hotText,
                auto = _auto,
                mode = _mode,
                filter = _filterName,
                folder = dir,
                files,
                rules = _rules.Select(r => new { kind = r.Kind, text = r.Text, match = r.Match }).ToArray(),
            };
        }
    }

    public void ApplyPanel(JsonElement panel)
    {
        lock (_gate)
        {
            if (panel.TryGetProperty("radius", out var radius)) _radiusText = radius.GetString()?.Trim() ?? _radiusText;
            if (panel.TryGetProperty("key", out var key)) _keyText = key.GetString()?.Trim() ?? _keyText;
            if (panel.TryGetProperty("hot", out var hot)) _hotText = hot.GetString()?.Trim() ?? _hotText;
            if (panel.TryGetProperty("auto", out var auto) && auto.ValueKind is JsonValueKind.True or JsonValueKind.False)
                _auto = auto.GetBoolean();
            if (panel.TryGetProperty("mode", out var mode)) _mode = mode.GetString()?.Trim() is { Length: > 0 } m ? m : _mode;
            if (panel.TryGetProperty("filter", out var filter)) _filterName = filter.GetString()?.Trim() ?? _filterName;
            if (panel.TryGetProperty("rules", out var rules) && rules.ValueKind == JsonValueKind.Array)
            {
                _rules.Clear();
                foreach (var el in rules.EnumerateArray())
                {
                    var text = el.TryGetProperty("text", out var t) ? t.GetString()?.Trim() ?? "" : "";
                    if (text.Length == 0) continue;
                    var kind = el.TryGetProperty("kind", out var k) ? k.GetString()?.Trim() ?? "other" : "other";
                    var match = el.TryGetProperty("match", out var mm) ? mm.GetString()?.Trim() ?? "name" : "name";
                    _rules.Add(new Rule(kind, text, match));
                }
            }
        }
    }

    public void LoadStore(string directory)
    {
        try
        {
            _storeDir = StoreDir(directory);
            Directory.CreateDirectory(_storeDir);
            var path = IOPath.Combine(_storeDir, "POE2Radar.autoloot.json");
            if (!File.Exists(path)) { SaveStore(directory); return; }
            using var doc = JsonDocument.Parse(File.ReadAllText(path));
            ApplyPanel(doc.RootElement);
            _storeStamp = File.GetLastWriteTimeUtc(path);
        }
        catch { /* keep defaults */ }
    }

    public void SaveStore(string directory)
    {
        try
        {
            var dir = _storeDir ?? StoreDir(directory);
            Directory.CreateDirectory(dir);
            _storeDir = dir;
            List<Rule> rules;
            string radius, key, hot, mode, filter;
            bool auto;
            lock (_gate)
            {
                rules = _rules.ToList();
                radius = _radiusText; key = _keyText; hot = _hotText; mode = _mode; filter = _filterName; auto = _auto;
            }
            var path = IOPath.Combine(dir, "POE2Radar.autoloot.json");
            var json = JsonSerializer.Serialize(new
            {
                radius, key, hot, auto, mode, filter,
                rules = rules.Select(r => new { kind = r.Kind, text = r.Text, match = r.Match }).ToArray(),
            }, new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(path, json);
            _storeStamp = File.GetLastWriteTimeUtc(path);
            WriteGeneratedFilter(dir, rules);
        }
        catch { /* the dashboard can save again */ }
    }

    public void Ingest(List<Poe2Live.GroundLabel> labels)
    {
        ReloadIfChanged();
        _labels = labels;
    }

    public bool Handles(int vk)
    {
        string hot;
        lock (_gate) hot = _hotText;
        return _enabled && TryHotkey(hot, out var a) && a == vk;
    }

    public void Prepare(Poe2Live.TerrainData? terrain, Vector3? playerWorld)
    {
        _terrain = terrain;
        _hasWorld = playerWorld is { } w && float.IsFinite(w.X) && float.IsFinite(w.Y) && float.IsFinite(w.Z);
        _world = playerWorld ?? default;
    }

    public void Release() => Stop("Выключен");

    public bool Driving => _force && (_target != 0 || _phase > 0);

    /// <summary>True while a click or a walk toward loot is in progress. AutoFollower yields the follow cursor for that time.</summary>
    public bool HandsBusy => _phase > 0 || _target != 0;

    public bool RadiusOn { get { lock (_gate) return _auto; } }

    public void SetRadius(bool on) { lock (_gate) _auto = on; }

    public void ArmForce()
    {
        Enabled = true;
        _force = true;
    }

    public void DisarmForce()
    {
        if (_force || _target != 0 || _phase > 0) Stop("");
    }

    public void Tick(Poe2LiveReader live, IReadOnlyList<Poe2Live.EntityDot> entities, PluginFrame frame)
    {
        string radiusText, keyText, hotText, mode, filterName;
        bool auto;
        List<Rule> rules;
        lock (_gate)
        {
            radiusText = _radiusText; keyText = _keyText; hotText = _hotText;
            mode = _mode; filterName = _filterName; auto = _auto;
            rules = _rules.ToList();
        }
        void Set(string status) { lock (_gate) _status = status; }

        if (frame.AreaHash != _area)
        {
            _area = frame.AreaHash;
            _stacks.Clear();
            _skipUntil.Clear();
            _tries.Clear();
            _target = 0;
            if (_force) Stop("Смена зоны");
        }

        var edge = Edge(hotText, ref _hotDown) && !AutoMapPlugin.Taken(hotText) && !AutoFollowerPlugin.Taken(hotText);
        if (_enabled && frame.InputEnabled && frame.Focused && frame.InGame && edge)
        {
            if (_force) Stop("Остановлено");
            else { _force = true; Set("Собираю весь лут"); }
        }

        if (!_enabled) { Stop("Выключен"); return; }
        var want = _force || auto;
        if (!want) { Stop(""); lock (_gate) if (_status is "Выключен" or "") _status = "Авто выключено. Z — собрать всё"; return; }
        if (!frame.InputEnabled) { Lift(); OwnClick(false); Set("Пауза (F8)"); return; }
        if (!frame.InGame || !frame.UiReady) { Lift(); OwnClick(false); Set("Не в зоне"); return; }
        if (!frame.Focused) { Lift(); OwnClick(false); Set("Окно игры не в фокусе"); return; }
        var canMove = TryKey(keyText, out var moveVk);
        if (_force && !canMove) { Stop("Клавиша бега — одна буква или цифра"); return; }

        if (frame.LocalPlayer != 0 && live.PlayerVitals(frame.LocalPlayer) is { HpCur: <= 0 })
        { Lift(); OwnClick(false); Set("Персонаж мёртв — пауза"); return; }

        if (_target != 0 && !Alive(entities, _target))
        {
            if (_phase > 0) { GameInput.LeftUp(); OwnClick(false); _phase = 0; }
            _tries.Remove(_target);
            _target = 0;
            _clickEl = 0;
        }

        if (_phase > 0 && _target != 0)
        {
            Click(frame, live);
            return;
        }

        var radius = ParseRadius(radiusText);
        var filter = mode == "file" ? Compiled(filterName) : null;
        if (!Choose(live, entities, frame, rules, mode, filter, radius, _force, out var goal, out var el, out var name, out var dist, out var onScreen))
        {
            Lift();
            _shown = null;
            _chase.SetTarget(false, 0, 0);
            _target = 0;
            Set(_force ? "Лут по фильтру не найден" : "В радиусе лута нет");
            return;
        }

        _target = goal;
        _clickEl = el;
        _targetName = name;
        var arrived = radius <= 0f ? onScreen : dist <= radius;
        if (arrived)
        {
            Lift();
            _shown = null;
            _chase.SetTarget(false, 0, 0);
            BeginClick(frame, live);
            Set($"Подбираю {_targetName}");
            return;
        }

        if (!_force)
        {
            Lift();
            _shown = null;
            _chase.SetTarget(false, 0, 0);
            _target = 0;
            Set("В радиусе лута нет");
            return;
        }

        var item = Find(entities, goal);
        _chase.SetTarget(true, (int)item.Grid.X, (int)item.Grid.Y);
        var pts = _chase.Points;
        _shown = pts.Length > 1 ? pts : null;
        var aim = item.Grid;
        if (pts.Length > 1) AimAlong(frame.PlayerGrid, TravelHeading(frame.PlayerGrid), pts, out aim);
        Place(frame, aim, frame.PlayerGrid);
        Hold(moveVk);
        Set($"Бегу к {_targetName} — {dist:0} клеток");
    }

    private void BeginClick(PluginFrame frame, Poe2LiveReader live)
    {
        _phase = 1;
        _phaseAt = Environment.TickCount64;
        _clicks++;
        OwnClick(true);
        if (_clickEl != 0 && live.TryUiElementRect(_clickEl, frame.Width, frame.Height, out var x, out var y, out var w, out var h, null))
            GameInput.MoveMouse(frame.OriginX + (int)(x + w / 2f), frame.OriginY + (int)(y + h / 2f));
    }

    private void Click(PluginFrame frame, Poe2LiveReader live)
    {
        if (_clickEl != 0 && live.TryUiElementRect(_clickEl, frame.Width, frame.Height, out var x, out var y, out var w, out var h, null))
            GameInput.MoveMouse(frame.OriginX + (int)(x + w / 2f), frame.OriginY + (int)(y + h / 2f));
        var now = Environment.TickCount64;
        if (_phase == 1)
        {
            if (now - _phaseAt < 35) return;
            GameInput.LeftDown();
            _phase = 2;
            _phaseAt = now;
            return;
        }
        if (now - _phaseAt < 45) return;
        GameInput.LeftUp();
        OwnClick(false);
        _phase = 0;
        if (_clicks >= 4)
        {
            _skipUntil[_target] = now + 1500;
            _tries.Remove(_target);
            _target = 0;
            _clickEl = 0;
        }
    }

    private bool Choose(Poe2LiveReader live, IReadOnlyList<Poe2Live.EntityDot> entities, PluginFrame frame,
        List<Rule> rules, string mode, LootFilter? filter, float radius, bool force,
        out nint goal, out nint el, out string name, out float dist, out bool onScreen)
    {
        goal = el = 0;
        name = "";
        dist = 0;
        onScreen = false;
        var now = Environment.TickCount64;
        var best = float.MaxValue;
        var any = false;
        foreach (var e in entities)
        {
            if (!e.Metadata.Contains("WorldItem", StringComparison.Ordinal)) continue;
            if (_skipUntil.TryGetValue(e.Address, out var until) && until > now) continue;
            if (!LabelFor(e.Address, out var labelEl, out var labelText)) continue;
            if (!Pass(live, e, labelText, rules, mode, filter)) continue;
            var d = MathF.Sqrt((e.Grid.X - frame.PlayerGrid.X) * (e.Grid.X - frame.PlayerGrid.X) + (e.Grid.Y - frame.PlayerGrid.Y) * (e.Grid.Y - frame.PlayerGrid.Y));
            if (!force && radius > 0f && d > radius) continue;
            // The screen rect is a chain of memory reads. Distance already decides a normal pickup,
            // so that walk happens once, for the item we are about to click — not for every drop.
            var screen = false;
            if (radius <= 0f)
            {
                screen = labelEl != 0 && live.TryUiElementRect(labelEl, frame.Width, frame.Height, out var sx, out var sy, out _, out _, null)
                    && sx >= 0 && sy >= 0 && sx < frame.Width && sy < frame.Height;
                if (!force && !screen) continue;
            }
            if (d >= best) continue;
            best = d;
            any = true;
            goal = e.Address;
            el = labelEl;
            name = labelText.Length > 0 ? labelText : e.ItemName ?? e.ItemArt ?? "предмет";
            dist = d;
            onScreen = screen;
        }
        if (_target != 0 && any && goal != _target)
        {
            // Stay on the current item until it is gone, so two close drops don't swap the cursor.
            foreach (var e in entities)
            {
                if (e.Address != _target) continue;
                if (!LabelFor(e.Address, out var labelEl, out var labelText)) break;
                goal = e.Address;
                el = labelEl;
                name = labelText.Length > 0 ? labelText : name;
                dist = MathF.Sqrt((e.Grid.X - frame.PlayerGrid.X) * (e.Grid.X - frame.PlayerGrid.X) + (e.Grid.Y - frame.PlayerGrid.Y) * (e.Grid.Y - frame.PlayerGrid.Y));
                onScreen = radius <= 0f && labelEl != 0 && live.TryUiElementRect(labelEl, frame.Width, frame.Height, out var sx, out var sy, out _, out _, null)
                    && sx >= 0 && sy >= 0 && sx < frame.Width && sy < frame.Height;
                return true;
            }
        }
        if (any && goal != _target) _clicks = 0;
        return any;
    }

    private bool Pass(Poe2LiveReader live, Poe2Live.EntityDot e, string label, List<Rule> rules, string mode, LootFilter? filter)
    {
        if (mode == "custom") return rules.Any(r => RuleHit(r, e, label));
        if (mode == "file")
        {
            if (filter == null) return false;
            var stack = StackOf(live, e.Address);
            return filter.Allows(new LootFilter.Query(e.ItemName ?? "", e.Metadata, e.ItemArt, label, e.Rarity, e.ItemIdentified, stack));
        }
        return true;
    }

    private static bool RuleHit(Rule r, Poe2Live.EntityDot e, string label)
    {
        var text = r.Text.Trim();
        if (text.Length < 2) return false;
        var art = e.ItemArt ?? "";
        var baseName = e.ItemName ?? "";
        return r.Match switch
        {
            "base" => baseName.Contains(text, StringComparison.OrdinalIgnoreCase),
            "art" => art.Length > 0 && (text.Contains(art, StringComparison.OrdinalIgnoreCase) || art.Contains(text, StringComparison.OrdinalIgnoreCase)),
            _ => label.Contains(text, StringComparison.OrdinalIgnoreCase) || baseName.Contains(text, StringComparison.OrdinalIgnoreCase),
        };
    }

    private bool LabelFor(nint entity, out nint el, out string text)
    {
        foreach (var l in _labels)
        {
            if (l.Item != entity) continue;
            el = l.El;
            text = l.Text;
            return true;
        }
        el = 0;
        text = "";
        return false;
    }

    private int StackOf(Poe2LiveReader live, nint entity)
    {
        if (_stacks.TryGetValue(entity, out var n)) return n;
        n = live.ItemStackCount(entity);
        _stacks[entity] = n;
        return n;
    }

    private LootFilter? Compiled(string name)
    {
        if (string.IsNullOrWhiteSpace(name) || _storeDir == null) return null;
        var path = IOPath.Combine(_storeDir, name);
        if (!File.Exists(path)) return null;
        var stamp = File.GetLastWriteTimeUtc(path);
        if (_parsed != null && _parsedName == name && _parsedStamp == stamp) return _parsed;
        try
        {
            _parsed = LootFilter.Parse(File.ReadAllText(path));
            _parsedName = name;
            _parsedStamp = stamp;
            return _parsed;
        }
        catch { return null; }
    }

    private static bool Alive(IReadOnlyList<Poe2Live.EntityDot> entities, nint address)
    {
        foreach (var e in entities)
            if (e.Address == address) return true;
        return false;
    }

    private static Poe2Live.EntityDot Find(IReadOnlyList<Poe2Live.EntityDot> entities, nint address)
    {
        foreach (var e in entities)
            if (e.Address == address) return e;
        return default;
    }

    private void ReloadIfChanged()
    {
        if (_storeDir == null) return;
        var now = Environment.TickCount64;
        if (now - _storeCheck < 1000) return;
        _storeCheck = now;
        var path = IOPath.Combine(_storeDir, "POE2Radar.autoloot.json");
        try
        {
            var stamp = File.GetLastWriteTimeUtc(path);
            if (stamp == _storeStamp || !File.Exists(path)) return;
            using var doc = JsonDocument.Parse(File.ReadAllText(path));
            ApplyPanel(doc.RootElement);
            _storeStamp = stamp;
        }
        catch { /* keep the list in memory */ }
    }

    private static void WriteGeneratedFilter(string dir, List<Rule> rules)
    {
        var lines = new List<string> { "# POE2Radar custom loot. Generated from POE2Radar.autoloot.json.", "" };
        foreach (var group in new[] { "currency", "unique", "base", "other" })
        {
            var rows = rules.Where(r => r.Kind == group).ToList();
            if (rows.Count == 0) continue;
            lines.Add($"# {group}");
            foreach (var r in rows)
            {
                lines.Add("Show");
                if (r.Match == "art") lines.Add($"\t# art {r.Text}");
                lines.Add($"\tBaseType == \"{r.Text.Replace("\"", "")}\"");
                lines.Add("");
            }
        }
        File.WriteAllText(IOPath.Combine(dir, "POE2Radar.autoloot.filter"), string.Join("\n", lines));
    }

    private static string StoreDir(string fallback)
    {
        var docs = IOPath.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "My Games", "Path of Exile 2");
        return Directory.Exists(docs) ? docs : fallback;
    }

    private static float ParseRadius(string text)
    {
        if (!float.TryParse(text.Trim().Replace(',', '.'), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var n))
            n = 20f;
        return Math.Clamp(n, 0f, 200f);
    }

    private void Stop(string status)
    {
        Lift();
        OwnClick(false);
        if (_phase > 0) GameInput.LeftUp();
        _shown = null;
        _chase.SetTarget(false, 0, 0);
        _force = false;
        _phase = 0;
        _target = 0;
        _clickEl = 0;
        _hasAnchor = false;
        if (status.Length > 0) lock (_gate) _status = status;
    }

    private void Lift()
    {
        if (!_held) return;
        GameInput.KeyUp(_heldVk);
        _held = false;
    }

    private void Hold(ushort vk)
    {
        if (_phase > 0) return;
        if (!_held || _heldVk != vk) { if (_held) Lift(); GameInput.KeyDown(vk); _held = true; _heldVk = vk; }
    }

    private void OwnClick(bool on)
    {
        if (on) { GameInput.HoldClickThrough = true; _ownClick = true; }
        else if (_ownClick) { GameInput.HoldClickThrough = false; _ownClick = false; }
    }

    private static bool Edge(string name, ref bool down)
    {
        var pressed = TryHotkey(name, out var vk) && GameInput.IsDown(vk);
        var edge = pressed && !down;
        down = pressed;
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
        text = text.Trim();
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

    private NumVec2 TravelHeading(NumVec2 player)
    {
        if (!_hasAnchor) { _headingAnchor = player; _hasAnchor = true; return NumVec2.Zero; }
        var heading = player - _headingAnchor;
        if (heading.LengthSquared() > 16f) _headingAnchor = player - NumVec2.Normalize(heading) * 2f;
        return heading;
    }

    private static bool AimAlong(NumVec2 player, NumVec2 heading, (int x, int y)[] pts, out NumVec2 aim)
    {
        const float radius = 20f;
        aim = player;
        if (pts.Length == 0) return false;
        var last = new NumVec2(pts[^1].x, pts[^1].y);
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

    private void Place(PluginFrame frame, NumVec2 aimGrid, NumVec2 playerGrid)
    {
        var playerZ = _hasWorld ? _world.Z : 0f;
        var wx = aimGrid.X * GridConstants.GridToWorld;
        var wy = aimGrid.Y * GridConstants.GridToWorld;
        var z = _terrain is null ? playerZ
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
            else { sx = frame.Width / 2f + md.X / len * reach; sy = frame.Height / 2f + md.Y / len * reach; }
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
}
