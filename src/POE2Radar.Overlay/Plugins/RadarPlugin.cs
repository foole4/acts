namespace POE2Radar.Overlay.Plugins;

/// <summary>One setting row the dashboard draws for a plugin. Changes are pushed back immediately.</summary>
internal sealed record PluginField(string Key, string Label, string Type, string Value, string Options = "");

/// <summary>One navigation target the overlay can route to. AutoMap uses it to mark the Boss landmark.</summary>
internal readonly record struct NavPick(string Id, string Name, bool Selected, float X, float Y);

/// <summary>What a plugin can see and do on one render frame.</summary>
internal readonly struct PluginFrame
{
    public bool InGame { get; init; }
    /// <summary>PoE2 is the foreground window. Plugins must not send input when this is false.</summary>
    public bool Focused { get; init; }
    /// <summary>Master input switch (F8). False means release every held key.</summary>
    public bool InputEnabled { get; init; }
    public float[]? Camera { get; init; }
    public int Width { get; init; }
    public int Height { get; init; }
    public int OriginX { get; init; }
    public int OriginY { get; init; }
    public long AreaHash { get; init; }
    public nint AreaInstance { get; init; }
    public nint LocalPlayer { get; init; }
    public int GamePid { get; init; }
    public System.Numerics.Vector2 PlayerGrid { get; init; }
    /// <summary>The in-game chain resolved this frame, so UI elements can be read.</summary>
    public bool UiReady { get; init; }
    public nint InGameState { get; init; }
    /// <summary>Local character name. Empty when it has not been read yet.</summary>
    public string SelfName { get; init; }
    /// <summary>The live atlas graph. The Atlas plugin routes through it; other plugins leave it unused.</summary>
    public POE2Radar.Core.Game.Poe2Atlas? Atlas { get; init; }
    /// <summary>Character name from the Follower plugin. Empty until one is typed.</summary>
    public string LeaderName { get; init; }
    /// <summary>Landmarks and other nav targets this frame, with whether each is selected.</summary>
    public IReadOnlyList<NavPick> Nav { get; init; }
}

/// <summary>
/// A plugin hosted by the overlay. It may read the current entity list and, while
/// <see cref="PluginFrame.Focused"/> and <see cref="PluginFrame.InputEnabled"/> are both true,
/// move the mouse or hold a key through <see cref="Input.GameInput"/>.
/// </summary>
internal interface IRadarPlugin
{
    string Id { get; }
    string Title { get; }
    string Summary { get; }
    bool Enabled { get; set; }
    string Status { get; }
    IReadOnlyList<PluginField> Fields { get; }
    void SetField(string key, string value);
    void Tick(Poe2LiveReader live, IReadOnlyList<POE2Radar.Core.Game.Poe2Live.EntityDot> entities, PluginFrame frame);
    /// <summary>Drop any held key. Called on shutdown and whenever input is no longer allowed.</summary>
    void Release();
}

/// <summary>The slice of Poe2Live a plugin is allowed to use.</summary>
internal readonly struct Poe2LiveReader
{
    private readonly POE2Radar.Core.Game.Poe2Live _live;
    public Poe2LiveReader(POE2Radar.Core.Game.Poe2Live live) => _live = live;
    public string PlayerName(nint entity) => _live.EntityPlayerName(entity);
    public bool TryWorld(nint entity, out POE2Radar.Core.Game.Vector3 world) => _live.TryReadWorld(entity, out world);

    public bool TryPartyTeleportButton(nint inGameState, string leader, float winW, float winH,
        out float x, out float y, out float w, out float h, out string location)
        => _live.TryPartyTeleportButton(inGameState, leader, winW, winH, out x, out y, out w, out h, out location);

    public bool TryTeleportConfirmButton(nint inGameState, float winW, float winH,
        out float x, out float y, out float w, out float h)
        => _live.TryTeleportConfirmButton(inGameState, winW, winH, out x, out y, out w, out h);

    public bool TryAcceptButton(nint inGameState, float winW, float winH, out float x, out float y, out float w, out float h)
        => _live.TryAcceptButton(inGameState, winW, winH, out x, out y, out w, out h);

    public bool TryPartyInvite(nint inGameState, float winW, float winH,
        out float fieldX, out float fieldY, out float fieldW, out float fieldH,
        out float buttonX, out float buttonY, out float buttonW, out float buttonH)
        => _live.TryPartyInvite(inGameState, winW, winH, out fieldX, out fieldY, out fieldW, out fieldH, out buttonX, out buttonY, out buttonW, out buttonH);

    public bool TryDeathResurrect(nint inGameState, float winW, float winH, out POE2Radar.Core.Game.Poe2Live.DeathScreen screen)
        => _live.TryDeathResurrect(inGameState, winW, winH, out screen);

    public POE2Radar.Core.Game.Poe2Live.Vitals? PlayerVitals(nint localPlayer) => _live.PlayerVitals(localPlayer);
    public string AreaCode(nint areaInstance) => _live.AreaCode(areaInstance);
    public string AreaName(nint areaInstance) => _live.AreaName(areaInstance);
    public POE2Radar.Core.Game.Poe2Live.CombatRead ReadCombat(nint localPlayer) => _live.ReadCombat(localPlayer);
    public List<POE2Radar.Core.Game.Poe2Live.GroundLabel> ScanLootLabels(nint inGameState) => _live.ScanLootLabels(inGameState, 8000);
    public List<POE2Radar.Core.Game.Poe2Live.GroundLabel> LinkGroundLabels(IReadOnlyList<POE2Radar.Core.Game.Poe2Live.GroundLabel> labels, IReadOnlyList<POE2Radar.Core.Game.Poe2Live.EntityDot> entities)
        => _live.LinkGroundLabels(labels, entities);
    public int ItemStackCount(nint worldItem) => _live.ItemStackCount(worldItem);
    public bool TryUiElementRect(nint el, float winW, float winH, out float x, out float y, out float w, out float h, string? text)
        => _live.TryUiElementRect(el, winW, winH, out x, out y, out w, out h, text);
    public bool TryLiveUiRect(nint el, float winW, float winH, out float x, out float y, out float w, out float h)
        => _live.TryLiveUiRect(el, winW, winH, out x, out y, out w, out h);
    public bool TryStashDumpUi(nint inGameState, float winW, float winH, string tabName, out POE2Radar.Core.Game.Poe2Live.StashDumpUi ui)
        => _live.TryStashDumpUi(inGameState, winW, winH, tabName, out ui);
    public bool TryReadMainBag(nint areaInstance, out POE2Radar.Core.Game.Poe2Live.PlayerBag bag)
        => _live.TryReadMainBag(areaInstance, out bag);
    public bool TryAtlasPlayerButton(nint inGameState, float winW, float winH, out float x, out float y, out float w, out float h)
        => _live.TryAtlasPlayerButton(inGameState, winW, winH, out x, out y, out w, out h);
    public bool TryMapLaunchUi(nint inGameState, float winW, float winH, out POE2Radar.Core.Game.Poe2Live.MapLaunchUi ui)
        => _live.TryMapLaunchUi(inGameState, winW, winH, out ui);
    public bool TryGuildMapUi(nint inGameState, float winW, float winH, string tabName, int tier, int page, nint skipItem, out POE2Radar.Core.Game.Poe2Live.GuildMapUi ui)
        => _live.TryGuildMapUi(inGameState, winW, winH, tabName, tier, page, skipItem, out ui);
}

/// <summary>A plugin whose settings are a structured document, drawn by a custom dashboard editor.</summary>
internal interface IEditorPlugin : IRadarPlugin
{
    string Editor { get; }
    object Panel();
    void ApplyPanel(System.Text.Json.JsonElement panel);
    void LoadStore(string directory);
    void SaveStore(string directory);
}
