using System.Collections.Generic;
using System.Windows.Forms;
using ExileCore.Shared.Attributes;
using ExileCore.Shared.Interfaces;
using ExileCore.Shared.Nodes;

namespace Quest;

public class QuestSettings : ISettings
{
    public ToggleNode Enable { get; set; } = new ToggleNode(true);

    // ==================== NETWORK ====================
    [Menu("Site URL", "Сайт панели. Бот шлёт статус на /api/quest/status и берёт метки с /api/quest/portals")]
    public TextNode SiteUrl { get; set; } = new TextNode("https://gmlvl.ru");

    [Menu("Status Poll (ms)", "Как часто отправлять статус и забирать команду")]
    public RangeNode<int> StatusPollMs { get; set; } = new RangeNode<int>(700, 300, 5000);

    // ==================== HOTKEYS ====================
    [Menu("Master Toggle Hotkey", "Вкл/выкл работу всего плагина (лут + следование) локально")]
    public HotkeyNodeV2 ToggleHotkey { get; set; } = new HotkeyNodeV2(Keys.F8);

    [Menu("Teleport Hotkey", "Локальная кнопка для быстрого ТП к указанному игроку")]
    public HotkeyNodeV2 TeleportHotkey { get; set; } = new HotkeyNodeV2(Keys.F9);

    [Menu("Portal Hotkey", "Клик по метке из списка текущей локации (ближайшая)")]
    public HotkeyNodeV2 PortalHotkey { get; set; } = new HotkeyNodeV2(Keys.F7);

    [Menu("Resurrect Hotkey", "Локально: клик по кнопке Resurrect in Town")]
    public HotkeyNodeV2 ResurrectHotkey { get; set; } = new HotkeyNodeV2(Keys.F6);

    // ==================== FOLLOW ====================
    [Menu("Auto Follow", "Полное следование: бежать за лидером, телепорт при смене локации, воскрешение и лут по пути")]
    public ToggleNode AutoFocusEnable { get; set; } = new ToggleNode(true);
    
    [Menu("Target Player Name", "Имя игрока для следования и ТП")]
    public TextNode TargetPlayerName { get; set; } = new TextNode("");

    [Menu("Follow Distance", "Минимальная дистанция до игрока (остановка)")]
    public RangeNode<float> FollowStopDistance { get; set; } = new RangeNode<float>(15f, 5f, 50f);

    // ==================== TELEPORT ====================
    [Menu("TP Enter Delay (ms)", "Задержка перед Enter после клика по ТП на игрока в пати")]
    public RangeNode<int> TeleportEnterDelayMs { get; set; } = new RangeNode<int>(180, 50, 1500);

    // ==================== LOOT ====================
    [Menu("Auto Quest Loot", "Искать и поднимать квестовый лут в приоритете")]
    public ToggleNode AutoLootEnabled { get; set; } = new ToggleNode(true);

    [Menu("Force Move Key", "Клавиша удержания для бега (обычно Q)")]
    public HotkeyNode ForceMoveKey { get; set; } = new HotkeyNode(Keys.Q);

    [Menu("Loot Click Radius", "Радиус клика по лейблу лута (grid)")]
    public RangeNode<float> LootClickRadius { get; set; } = new RangeNode<float>(11f, 5f, 25f);

    [Menu("Max Divert Distance", "Макс. расстояние от игрока, на которое можно отвлечься за лутом (0 = без лимита)")]
    public RangeNode<float> MaxDivertDistance { get; set; } = new RangeNode<float>(0f, 0f, 800f);

    [Menu("Max Cursor Screen Px", "Макс. пикселей курсора от центра персонажа")]
    public RangeNode<float> MaxCursorScreenPx { get; set; } = new RangeNode<float>(160f, 60f, 350f);
    
    [Menu("Max Cursor Grid Radius")]
    public RangeNode<float> MaxCursorGridRadius { get; set; } = new RangeNode<float>(12f, 6f, 25f);

    [Menu("Auto Open Doors")]
    public ToggleNode AutoOpenDoors { get; set; } = new ToggleNode(true);
    
    [Menu("Door Open Distance", "Дистанция открытия дверей")]
    public RangeNode<int> DoorOpenDistance { get; set; } = new RangeNode<int>(8, 3, 15);

    [Menu("Only Quest Items", "Только предметы из QuestItems")]
    public ToggleNode OnlyQuestItems { get; set; } = new ToggleNode(true);

    // ==================== PORTAL / LABELS ====================
    [Menu("Show Portal Overlay", "Показывать визуальные индикаторы найденных порталов")]
    public ToggleNode ShowPortalOverlay { get; set; } = new ToggleNode(true);

    [Menu("Use Server Portal List", "Брать список меток с сайта (/api/quest/portals) по локациям")]
    public ToggleNode UseServerPortalList { get; set; } = new ToggleNode(true);

    [Menu("Include Global Labels", "Добавлять метки из _global к списку текущей локации")]
    public ToggleNode IncludeGlobalLabels { get; set; } = new ToggleNode(false);

    [Menu("Portal List Poll (ms)", "Как часто опрашивать сервер на обновление portalTo.json")]
    public RangeNode<int> PortalListPollMs { get; set; } = new RangeNode<int>(1500, 500, 10000);

    // Локальный список (fallback если сервер выкл)
    public List<SearchEntry> SearchEntriesData { get; set; } = new List<SearchEntry>();

    // ==================== RESURRECT ====================
    [Menu("Resurrect Button Text", "Текст кнопки возрождения (по умолчанию Resurrect in Town)")]
    public TextNode ResurrectButtonText { get; set; } = new TextNode("Resurrect in Town");

    // ==================== GEM LEVEL UP ====================
    [Menu("Auto Gem Level Up", "Автоматически кликать кнопку 'all' внутри GemLvlUpPanel (рекурсивный поиск по всем Children). Работает в любое время, прерывает текущее действие и возвращается к нему.")]
    public ToggleNode AutoGemLevelUp { get; set; } = new ToggleNode(true);

    // ==================== HUD ====================
    [Menu("Show HUD")]
    public ToggleNode ShowHud { get; set; } = new ToggleNode(true);
}
