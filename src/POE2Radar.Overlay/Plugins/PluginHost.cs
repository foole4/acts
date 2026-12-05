using System.Text.Json;
using POE2Radar.Overlay.Navigation;

namespace POE2Radar.Overlay.Plugins;

/// <summary>Loads the built-in plugins, keeps their settings, and lets the dashboard read and change them.</summary>
internal sealed class PluginHost
{
    private readonly string _path;
    private readonly object _gate = new();
    private readonly FollowChase _chase = new();
    private readonly FollowChase _signChase = new("signs");
    private readonly FollowChase _lootChase = new("loot");
    private readonly FollowChase _cleanChase = new("clean");
    private readonly FollowChase _mapChase = new("maps");
    private readonly FollowChase _autoChase = new("auto");
    private readonly FollowChase _exitChase = new("exit");
    private readonly FollowerPlugin _follower;
    private readonly SignsPlugin _signs;
    private readonly AutoLootPlugin _loot;
    private readonly InventoryCleanerPlugin _clean;
    private readonly MapStarterPlugin _maps;
    private readonly AtlasPlugin _atlas = new();
    private readonly PartyTeleportPlugin _teleport = new();
    private readonly ReAgentPlugin _reagent = new();
    private readonly ResurrectPlugin _resurrect = new();
    private readonly RadarRoutePlugin _route = new();
    private readonly BossFightPlugin _boss;
    private readonly ExitMapPlugin _exit;
    private readonly AutoMapPlugin _auto;
    private readonly InvitePartyPlugin _invite = new();
    private readonly AcceptPartyPlugin _accept = new();
    private readonly AutoFollowerPlugin _party;
    private readonly List<IRadarPlugin> _plugins;

    public PluginHost(string path)
    {
        _follower = new FollowerPlugin(_chase);
        _signs = new SignsPlugin(_signChase);
        _loot = new AutoLootPlugin(_lootChase);
        _clean = new InventoryCleanerPlugin(_cleanChase);
        _maps = new MapStarterPlugin(_mapChase);
        _boss = new BossFightPlugin(_reagent);
        _exit = new ExitMapPlugin(_exitChase);
        _auto = new AutoMapPlugin(_maps, _atlas, _route, _loot, _reagent, _boss, _exit, _clean, _autoChase);
        _party = new AutoFollowerPlugin(_follower, _teleport, _resurrect, _loot, _signs, _clean, _reagent, _invite, _accept);
        _plugins = [_party, _auto, _boss, _exit, _reagent, _follower, _teleport, _resurrect, _loot, _route, _signs, _clean, _invite, _accept, _atlas, _maps];
        _path = path;
        Load();
    }

    public void Tick(POE2Radar.Core.Game.Poe2Live live, IReadOnlyList<POE2Radar.Core.Game.Poe2Live.EntityDot> entities, PluginFrame frame)
    {
        var reader = new Poe2LiveReader(live);
        frame = frame with { LeaderName = _follower.TargetName };
        foreach (var plugin in _plugins)
        {
            if (ReferenceEquals(plugin, _teleport))
                frame = frame with { LeaderName = _follower.TargetName };
            try { plugin.Tick(reader, entities, frame); }
            catch (Exception ex)
            {
                POE2Radar.Input.TraceLog.Write($"plugin {plugin.Id} " + ex);
                Console.Error.WriteLine($"Plugin {plugin.Id}: {ex.Message}");
                plugin.Release();
            }
            if (ReferenceEquals(plugin, _loot))
                _route.YieldMove = _auto.PauseRoute && _loot.Driving;
        }
    }

    /// <summary>True when an enabled plugin is using this virtual key, so the overlay must not treat it as Quit.</summary>
    public bool HotkeyTaken(int vk) => _teleport.Handles(vk) || _resurrect.Handles(vk) || _route.Handles(vk) || _signs.Handles(vk) || _loot.Handles(vk) || _clean.Handles(vk) || _atlas.Handles(vk) || _maps.Handles(vk) || _auto.Handles(vk) || _boss.Handles(vk) || _exit.Handles(vk) || _party.Handles(vk);

    /// <summary>AutoMap calls this to select the Boss landmark. Set by the overlay after construction.</summary>
    public Action<string>? SelectTarget { get => _auto.SelectTarget; set => _auto.SelectTarget = value; }

    /// <summary>The route-follow plugin. The legend's run button calls <see cref="RadarRoutePlugin.Start"/>.</summary>
    public RadarRoutePlugin Route => _route;

    /// <summary>Route from this character to the followed leader. Planned on the world thread.</summary>
    public FollowChase Chase => _chase;

    /// <summary>Route toward a ground label. Planned on the world thread, separate from the follower.</summary>
    public FollowChase SignChase => _signChase;

    /// <summary>Route toward a dropped item. Separate from the follower and from signs.</summary>
    public FollowChase LootChase => _lootChase;

    /// <summary>Route toward the Guild Stash sign. Separate from the follower, signs, and loot.</summary>
    public FollowChase CleanChase => _cleanChase;

    /// <summary>Route toward the Guild Stash sign for taking a waystone.</summary>
    public FollowChase MapChase => _mapChase;

    public FollowChase AutoChase => _autoChase;

    public FollowChase ExitChase => _exitChase;

    public (int x, int y)[]? LootLine => _loot.ShownRoute;

    /// <summary>Line the stash cleaner is running toward the Guild Stash sign.</summary>
    public (int x, int y)[]? CleanLine => _clean.ShownRoute;

    /// <summary>Line MapStarter is running toward the Guild Stash sign.</summary>
    public (int x, int y)[]? MapLine => _maps.ShownRoute;

    public (int x, int y)[]? AutoLine => _auto.ShownRoute;

    public (int x, int y)[]? ExitLine => _exit.ShownRoute;

    /// <summary>Line the label plugin is running this frame.</summary>
    public (int x, int y)[]? SignLine => _signs.ShownRoute;

    /// <summary>Line the follower is running this frame. Null when it is not route-following.</summary>
    public (int x, int y)[]? FollowerLine => _follower.ShownRoute;

    /// <summary>World thread. One label scan, then each label is marked as loot or as a sign.</summary>
    public void CollectGround(POE2Radar.Core.Game.Poe2Live live, nint inGameState, IReadOnlyList<POE2Radar.Core.Game.Poe2Live.EntityDot> entities)
    {
        if (!_signs.Enabled && !_loot.Enabled && !_clean.Enabled && !_atlas.Enabled && !_maps.Enabled && !_exit.Enabled) return;
        var reader = new Poe2LiveReader(live);
        var linked = live.LinkGroundLabels(reader.ScanLootLabels(inGameState), entities);
        _signs.Ingest(linked);
        _loot.Ingest(linked);
        _clean.Ingest(linked);
        _atlas.Ingest(linked);
        _maps.Ingest(linked);
        _exit.Ingest(linked);
    }

    /// <summary>Hand this frame's routes and ground to the route-follow plugin. Call on the render thread before <see cref="Tick"/>.</summary>
    public void PrepareRoute(IReadOnlyList<POE2Radar.Overlay.SelectedPath> paths, POE2Radar.Core.Game.Poe2Live.TerrainData? terrain, POE2Radar.Core.Game.Vector3? playerWorld)
    {
        _route.Prepare(paths, terrain, playerWorld);
        _follower.Prepare(terrain, playerWorld);
        _signs.Prepare(terrain, playerWorld);
        _loot.Prepare(terrain, playerWorld);
        _clean.Prepare(terrain, playerWorld);
        _maps.Prepare(terrain, playerWorld);
        _exit.Prepare(terrain, playerWorld);
        _boss.Prepare(terrain, playerWorld);
        _auto.Prepare(terrain, playerWorld);
    }

    public void Release()
    {
        foreach (var plugin in _plugins)
            plugin.Release();
    }

    public object Snapshot()
    {
        lock (_gate)
        {
            return new
            {
                plugins = _plugins.Select(p => new
                {
                    id = p.Id,
                    title = p.Title,
                    summary = p.Summary,
                    enabled = p.Enabled,
                    status = p.Status,
                    fields = p.Fields.Select(f => new { key = f.Key, label = f.Label, type = f.Type, value = f.Value, options = f.Options }),
                    editor = p is IEditorPlugin ed ? ed.Editor : "",
                    panel = p is IEditorPlugin panel ? panel.Panel() : null,
                }),
                party = _party.View(),
            };
        }
    }

    public void Apply(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        var id = root.TryGetProperty("id", out var idEl) ? idEl.GetString() : null;
        if (string.IsNullOrEmpty(id)) return;
        lock (_gate)
        {
            var plugin = _plugins.FirstOrDefault(p => p.Id == id);
            if (plugin == null) return;
            if (plugin is AutoMapPlugin auto && root.TryGetProperty("action", out var act) && act.ValueKind == JsonValueKind.String)
            {
                var action = act.GetString();
                if (action == "skip") auto.Skip();
                else if (action == "start") auto.Enabled = true;
                else if (action == "stop") auto.Enabled = false;
            }
            else if (plugin is AutoFollowerPlugin party && root.TryGetProperty("action", out var partyAct) && partyAct.ValueKind == JsonValueKind.String)
            {
                var action = partyAct.GetString();
                if (action == "groups" && root.TryGetProperty("groups", out var groups))
                    party.SubmitGroups(groups, root.TryGetProperty("clear", out var clear) && clear.ValueKind == JsonValueKind.True);
                else if (action == "invite") party.SubmitInvite(root.TryGetProperty("group", out var group) ? group.GetString() ?? "" : "");
                else if (action == "run" && root.TryGetProperty("on", out var on) && on.ValueKind is JsonValueKind.True or JsonValueKind.False)
                    party.SubmitRun(on.GetBoolean());
            }
            else if (root.TryGetProperty("enabled", out var en) && en.ValueKind is JsonValueKind.True or JsonValueKind.False)
                plugin.Enabled = en.GetBoolean();
            if (root.TryGetProperty("fields", out var fields) && fields.ValueKind == JsonValueKind.Object)
            {
                foreach (var field in fields.EnumerateObject())
                    plugin.SetField(field.Name, field.Value.GetString() ?? "");
            }
            if (plugin is IEditorPlugin editor && root.TryGetProperty("panel", out var panel))
                editor.ApplyPanel(panel);
            if (root.TryGetProperty("debug", out var debug) && debug.ValueKind == JsonValueKind.True && plugin is ReAgentPlugin reagent)
                reagent.RequestDump();
            Save();
        }
    }

    private void Load()
    {
        try
        {
            _auto.SuppressSession = true;
            _party.SuppressSession = true;
            try
            {
                if (File.Exists(_path))
                {
                    using var doc = JsonDocument.Parse(File.ReadAllText(_path));
                    foreach (var plugin in _plugins)
                    {
                        if (!doc.RootElement.TryGetProperty(plugin.Id, out var node)) continue;
                        if (node.TryGetProperty("enabled", out var en) && en.ValueKind is JsonValueKind.True or JsonValueKind.False)
                            plugin.Enabled = en.GetBoolean();
                        if (!node.TryGetProperty("fields", out var fields)) continue;
                        foreach (var field in fields.EnumerateObject())
                            plugin.SetField(field.Name, field.Value.GetString() ?? "");
                    }
                }
            }
            finally { _auto.SuppressSession = false; _party.SuppressSession = false; }
            if (_auto.Enabled) _auto.Engage();
            if (_party.Enabled) _party.Engage();
            var dir = Path.GetDirectoryName(_path);
            if (!string.IsNullOrEmpty(dir))
                foreach (var plugin in _plugins)
                    if (plugin is IEditorPlugin editor) editor.LoadStore(dir);
        }
        catch { /* a broken settings file leaves the plugins at their defaults */ }
    }

    private void Save()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        var root = new Dictionary<string, object>();
        foreach (var plugin in _plugins)
        {
            var fields = new Dictionary<string, string>();
            foreach (var field in plugin.Fields)
                if (field.Type != "readonly") fields[field.Key] = field.Value;
            var enabled = _auto.SavedEnabled(plugin.Id) ?? _party.SavedEnabled(plugin.Id) ?? plugin.Enabled;
            root[plugin.Id] = new { enabled, fields };
        }
        File.WriteAllText(_path, JsonSerializer.Serialize(root, new JsonSerializerOptions { WriteIndented = true }));
        var dir = Path.GetDirectoryName(_path);
        if (!string.IsNullOrEmpty(dir))
            foreach (var plugin in _plugins)
                if (plugin is IEditorPlugin editor) editor.SaveStore(dir);
    }
}
