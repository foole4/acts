using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using ExileCore;
using ExileCore.PoEMemory;
using ExileCore.Shared.Nodes;
using ExileCore.PoEMemory.Components;
using ExileCore.PoEMemory.MemoryObjects;
using ExileCore.PoEMemory.Elements;
using ExileCore.Shared.Enums;
using ExileCore.Shared.Helpers;
using GameOffsets.Native;
using ImGuiNET;
using Newtonsoft.Json.Linq;
using SharpDX;
using Vector2 = System.Numerics.Vector2;
using Vector3 = System.Numerics.Vector3;
using Vector4 = System.Numerics.Vector4;

namespace Quest;

public class Quest : BaseSettingsPlugin<QuestSettings>
{
    private const int TileToGridConversion = 23;
    private const int TileToWorldConversion = 250;
    public const float GridToWorldMultiplier = TileToWorldConversion / (float)TileToGridConversion;

    private readonly LootSystem _lootSystem = new();
    private Entity? _currentLootTarget;
    private DateTime _lastLootScan = DateTime.MinValue;

    private Entity? _targetPlayer;
    private bool _running;
    private bool _escort;
    private bool _tpAfterRevive;
    private volatile string _leaderArea = "";
    private DateTime _lastEscortTp = DateTime.MinValue;
    private DateTime _areaReadyAt = DateTime.MinValue;
    private DateTime _lastReviveClick = DateTime.MinValue;
    
    private bool _keyIsDown;
    private bool _rightClickHeld;
    private string _currentStateInfo = "ОЖИДАНИЕ";

    private List<Vector2i> _path = new();
    private int _pathIndex;
    private Vector2i _pathTargetGrid;
    private bool _hasPathTarget;
    private DateTime _lastPathBuild = DateTime.MinValue;
    private int[][]? _processedTerrainData;
    private float[][]? _heightData;

    // Телепорт: клик кнопки лидера в пати, затем OK в окне подтверждения
    private bool _isTeleporting = false;
    private int _tpStage = 0;
    private int _tpClicks;
    private string _tpArea = "";
    private Vector2 _tpClickPos;
    private DateTime _tpActionTime = DateTime.MinValue;

    // HTTP client to gmlvl.ru/api/quest
    private Thread _netThread;
    private volatile bool _netThreadRunning;
    private volatile string _localPlayerName = "";
    private volatile string _snapArea = "";
    private volatile string _snapState = "";
    private volatile string _snapTarget = "";
    private volatile bool _snapRunning;
    private volatile int _snapX;
    private volatile int _snapY;
    private volatile string _netStatus = "нет";
    private volatile string _lastNetCmd = "";
    private volatile bool _triggerNetworkTp = false;
    private volatile bool _triggerNetworkFollow = false;
    private volatile bool _triggerNetworkFollowLoot = false;
    private volatile bool _triggerNetworkPortal = false;
    private volatile bool _triggerNetworkStop = false;
    private volatile bool _triggerNetworkResurrect = false;
    private volatile string _networkSetTarget = null;
    private volatile string _networkClickLabel = null; // exact label from CMD:CLICK_LABEL:
    private volatile bool _isConnectedToServer = false;

    // Server portalTo by area (HTTP)
    private readonly object _portalListLock = new();
    private Dictionary<string, List<string>> _serverPortalByArea = new(StringComparer.OrdinalIgnoreCase);
    private int _serverPortalVersion = -1;
    private DateTime _lastPortalListPoll = DateTime.MinValue;
    private volatile bool _portalListPollInFlight = false;
    private static readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(6) };

    // Portal State
    private bool _portalPress;
    private readonly List<FoundPortalElement> _foundPortals = new();
    private Vector2 _screenCenter;

    // Staged portal/label click (move → wait → LMB down → wait → LMB up)
    private bool _isPortalClicking;
    private int _portalClickStage;
    private DateTime _portalClickTime = DateTime.MinValue;
    private Vector2 _portalClickPos;
    private string _portalClickText = "";

    // Staged Gem Level Up click (path 4→1→0→0→0 Text="all")
    private bool _isGemClicking;
    private int _gemClickStage;
    private DateTime _gemClickTime = DateTime.MinValue;
    private Vector2 _gemClickPos;
    private DateTime _lastGemClickFinish = DateTime.MinValue;

    // Периодический re-assert ForceMove / RMB (после патчей удержание иногда сбрасывается)
    private DateTime _lastForceMoveReassert = DateTime.MinValue;

    private class FoundPortalElement
    {
        public Vector2 Position { get; set; }
        public string Text { get; set; } = "";
        public float DistanceFromCenter { get; set; }
    }

    public override bool Initialise()
    {
        BindHotkey(Settings.ToggleHotkey);
        BindHotkey(Settings.TeleportHotkey);
        BindHotkey(Settings.PortalHotkey);
        BindHotkey(Settings.ResurrectHotkey);

        Input.RegisterKey(Settings.ForceMoveKey);
        Settings.ForceMoveKey.OnValueChanged += () => Input.RegisterKey(Settings.ForceMoveKey);

        _running = Settings.Enable.Value;

        if (Settings.SearchEntriesData == null || Settings.SearchEntriesData.Count == 0)
        {
            Settings.SearchEntriesData = new List<SearchEntry>
            {
                new SearchEntry("Portal to", true),
                new SearchEntry("Arena", false),
                new SearchEntry("Hideout", false),
                new SearchEntry("Town", false)
            };
        }

        UpdateScreenCenter();

        _netThreadRunning = true;
        _netThread = new Thread(NetworkLoop) { IsBackground = true };
        _netThread.Start();

        LogMessage("[Quest] Плагин загружен. Связь: " + SiteBase() + "/api/quest", 5);
        return true;
    }

    private string SiteBase()
    {
        var url = (Settings.SiteUrl.Value ?? "https://gmlvl.ru").Trim().TrimEnd('/');
        if (string.IsNullOrEmpty(url)) url = "https://gmlvl.ru";
        return url;
    }

    private void NetworkLoop()
    {
        while (_netThreadRunning)
        {
            var wait = 700;
            try
            {
                wait = Math.Max(300, Settings.StatusPollMs.Value);
                if (!Settings.Enable || string.IsNullOrEmpty(_localPlayerName))
                {
                    _isConnectedToServer = false;
                    _netStatus = string.IsNullOrEmpty(_localPlayerName) ? "жду имя" : "выкл";
                    Thread.Sleep(500);
                    continue;
                }

                PostStatusOnce();
            }
            catch (Exception ex)
            {
                _isConnectedToServer = false;
                _netStatus = ex.Message;
                wait = 2000;
            }

            var left = wait;
            while (_netThreadRunning && left > 0)
            {
                var step = Math.Min(200, left);
                Thread.Sleep(step);
                left -= step;
            }
        }
    }

    private void PostStatusOnce()
    {
        var payload = new JObject
        {
            ["plugin"] = "quest",
            ["character"] = _localPlayerName ?? "",
            ["user"] = _localPlayerName ?? "",
            ["area"] = _snapArea ?? "",
            ["state"] = _snapState ?? "",
            ["running"] = _snapRunning,
            ["target"] = _snapTarget ?? "",
            ["gridX"] = _snapX,
            ["gridY"] = _snapY
        };

        var url = SiteBase() + "/api/quest/status";
        using var content = new StringContent(payload.ToString(Newtonsoft.Json.Formatting.None), Encoding.UTF8, "application/json");
        using var resp = _http.PostAsync(url, content).GetAwaiter().GetResult();
        var body = resp.Content.ReadAsStringAsync().GetAwaiter().GetResult();
        if (!resp.IsSuccessStatusCode)
        {
            _isConnectedToServer = false;
            _netStatus = "HTTP " + (int)resp.StatusCode;
            return;
        }

        _isConnectedToServer = true;
        _netStatus = "ок";
        var obj = JObject.Parse(body);
        if (obj["ok"]?.Value<bool>() == false)
        {
            _netStatus = obj["error"]?.ToString() ?? "ошибка";
            return;
        }
        ReadLeaderArea();
        ApplyRemoteCommand(obj);
    }

    private void ReadLeaderArea()
    {
        var leader = (_snapTarget ?? "").Trim();
        if (leader.Length == 0)
        {
            _leaderArea = "";
            return;
        }

        try
        {
            using var resp = _http.GetAsync(SiteBase() + "/api/quest/bots").GetAwaiter().GetResult();
            if (!resp.IsSuccessStatusCode) return;
            var body = resp.Content.ReadAsStringAsync().GetAwaiter().GetResult();
            if (JObject.Parse(body)["bots"] is not JArray bots) return;
            foreach (var token in bots)
            {
                if (token is not JObject bot) continue;
                var character = (bot["character"]?.ToString() ?? bot["key"]?.ToString() ?? "").Trim();
                if (!string.Equals(character, leader, StringComparison.OrdinalIgnoreCase)) continue;
                var area = (bot["area"]?.ToString() ?? "").Trim();
                if (area.Length > 0) _leaderArea = area;
                return;
            }
        }
        catch { }
    }

    private void ClearPendingCommands()
    {
        _triggerNetworkTp = false;
        _triggerNetworkFollow = false;
        _triggerNetworkFollowLoot = false;
        _triggerNetworkPortal = false;
        _triggerNetworkStop = false;
        _triggerNetworkResurrect = false;
        _networkSetTarget = null;
        _networkClickLabel = null;
    }

    private void ApplyRemoteCommand(JObject obj)
    {
        var cmd = (obj["cmd"]?.ToString() ?? "").Trim();
        if (cmd.Length == 0 || cmd.Equals("none", StringComparison.OrdinalIgnoreCase)) return;
        if (cmd.StartsWith("CMD:", StringComparison.OrdinalIgnoreCase))
            cmd = cmd.Substring(4).Trim();
        cmd = cmd.ToLowerInvariant();

        var target = (obj["target"]?.ToString() ?? "").Trim();
        if (string.IsNullOrEmpty(target))
            target = (obj["leader"]?.ToString() ?? "").Trim();
        var label = (obj["label"]?.ToString() ?? "").Trim();

        ClearPendingCommands();
        _lastNetCmd = cmd + (string.IsNullOrEmpty(target) ? "" : " → " + target);

        var withTarget = cmd is "follow" or "follow_loot" or "tp" or "set_target";
        if (withTarget && !string.IsNullOrEmpty(target))
            _networkSetTarget = target;

        switch (cmd)
        {
            case "follow":
                _triggerNetworkFollow = true;
                break;
            case "follow_loot":
                _triggerNetworkFollowLoot = true;
                break;
            case "tp":
                _triggerNetworkTp = true;
                break;
            case "portal":
                _triggerNetworkPortal = true;
                break;
            case "stop":
                _triggerNetworkStop = true;
                break;
            case "resurrect":
                _triggerNetworkResurrect = true;
                break;
            case "click_label":
                if (!string.IsNullOrEmpty(label))
                    _networkClickLabel = label;
                break;
        }
    }

    public override void AreaChange(AreaInstance area)
    {
        ResetMovementState();
        _foundPortals.Clear();
        _currentStateInfo = "ОЖИДАНИЕ";

        try
        {
            if (GameController.Game.IsInGameState || GameController.Game.IsEscapeState)
            {
                _heightData = GameController.IngameState.Data.RawTerrainHeightData;
                _processedTerrainData = GameController.IngameState.Data.GetClearedPathfindingData();
            }
        }
        catch { }

        try
        {
            var a = GameController.Area?.CurrentArea;
            _areaReadyAt = DateTime.Now.AddMilliseconds(1200);
            if (a != null && (a.IsHideout || a.IsTown || a.IsPeaceful) && !_escort)
            {
                _running = false;
                LogMessage("[Quest] Мирная зона — плагин на паузе.", 3);
            }
        }
        catch { }
    }

    public override void Render()
    {
        if (!Settings.Enable) return;

        UpdateScreenCenter();

        if (string.IsNullOrEmpty(_localPlayerName))
        {
            try
            {
                var p = GameController?.Game?.IngameState?.Data?.LocalPlayer?.GetComponent<Player>();
                if (p != null && !string.IsNullOrEmpty(p.PlayerName))
                    _localPlayerName = p.PlayerName;
            }
            catch { }
        }

        _snapArea = GetCurrentAreaName();
        _snapState = _currentStateInfo ?? "";
        _snapRunning = _running;
        _snapTarget = Settings.TargetPlayerName.Value ?? "";
        var snapPos = GetPlayerPosition();
        _snapX = (int)snapPos.X;
        _snapY = (int)snapPos.Y;

        // Опрос меток порталов с сайта
        MaybePollPortalList();

        // Network SET_TARGET
        if (_networkSetTarget != null)
        {
            var name = _networkSetTarget;
            _networkSetTarget = null;
            Settings.TargetPlayerName.Value = name;
            LogMessage($"[Quest] Сеть: TargetPlayer = {name}", 3);
        }

        if (_triggerNetworkStop)
        {
            _triggerNetworkStop = false;
            StopAllLogic("Сеть: STOP — вся логика остановлена");
        }

        if (_triggerNetworkFollowLoot)
        {
            _triggerNetworkFollowLoot = false;
            EnterEscort("Сеть: следование, лут и телепорт к лидеру");
        }

        if (_triggerNetworkTp)
        {
            _triggerNetworkTp = false;
            // Не гасим _running насовсем — только паузим движение на время ТП
            ReleaseKeys();
            InitiateTeleport();
        }

        if (_triggerNetworkPortal)
        {
            _triggerNetworkPortal = false;
            ReleaseKeys();
            _isTeleporting = false;
            // Только метки текущей локации — ближайшая
            BeginPortalClick(forcedLabel: null);
            LogMessage("[Quest] Сеть: PORTAL — клик по метке текущей локации", 4);
        }

        if (_networkClickLabel != null)
        {
            var exact = _networkClickLabel;
            _networkClickLabel = null;
            ReleaseKeys();
            _isTeleporting = false;
            // Точечный клик по конкретному тексту Label (не «ближайший из списка»)
            BeginPortalClick(forcedLabel: exact);
            LogMessage($"[Quest] Сеть: CLICK_LABEL → '{exact}'", 4);
        }

        if (_triggerNetworkResurrect)
        {
            _triggerNetworkResurrect = false;
            ReleaseKeys();
            _isTeleporting = false;
            var btn = (Settings.ResurrectButtonText.Value ?? "Resurrect in Town").Trim();
            if (string.IsNullOrEmpty(btn)) btn = "Resurrect in Town";
            BeginPortalClick(forcedLabel: btn, allowLargeButtons: true);
            LogMessage($"[Quest] Сеть: RESURRECT → '{btn}'", 4);
        }

        if (_triggerNetworkFollow)
        {
            _triggerNetworkFollow = false;
            EnterEscort("Сеть: полное следование за лидером");
        }

        if (Settings.ToggleHotkey.PressedOnce())
        {
            if (_running)
                StopAllLogic("ОСТАНОВЛЕН");
            else
                EnterEscort("Полное следование за лидером");
        }

        if (Settings.TeleportHotkey.PressedOnce())
            InitiateTeleport();

        if (Settings.ResurrectHotkey.PressedOnce())
        {
            var btn = (Settings.ResurrectButtonText.Value ?? "Resurrect in Town").Trim();
            if (string.IsNullOrEmpty(btn)) btn = "Resurrect in Town";
            BeginPortalClick(forcedLabel: btn, allowLargeButtons: true);
        }

        bool portalKey = Settings.PortalHotkey.IsPressed();
        if (portalKey && !_portalPress)
            BeginPortalClick(forcedLabel: null);
        _portalPress = portalKey;

        if (Settings.ShowPortalOverlay)
            DrawPortalOverlay();

        if (_escort && _running)
        {
            MaintainEscort();
            if (IsDead())
            {
                if (_isPortalClicking)
                    ProcessPortalClickRoutine();
                if (Settings.ShowHud) DrawHud();
                return;
            }
        }

        if (_isTeleporting)
        {
            _isGemClicking = false;
            _gemClickStage = 0;
            try { Input.LeftUp(); } catch { }
            ProcessTeleportRoutine();
            if (Settings.ShowHud) DrawHud();
            return;
        }

        // ========== HIGH PRIORITY: Auto Gem Level Up ==========
        // Работает в любое время (даже при _running=false / idle), прерывает любое действие.
        // Ищет внутри GemLvlUpPanel (Children[4]) любой видимый элемент с Text == "all".
        if (Settings.AutoGemLevelUp.Value && !_isPortalClicking)
        {
            if (_isGemClicking)
            {
                ProcessGemClickRoutine();
                if (Settings.ShowHud) DrawHud();
                return;
            }

            // Не спамим клики чаще ~280 мс после предыдущего
            if ((DateTime.Now - _lastGemClickFinish).TotalMilliseconds >= 280)
            {
                var gemBtn = GetGemAllButton();
                if (gemBtn != null)
                {
                    try
                    {
                        var rect = gemBtn.GetClientRect();
                        if (rect.Width >= 6 && rect.Height >= 4)
                        {
                            ReleaseKeys();
                            _isPortalClicking = false;
                            _portalClickStage = 0;

                            var wr = GameController.Window.GetWindowRectangle();
                            _gemClickPos = new Vector2(
                                wr.X + rect.X + rect.Width / 2f,
                                wr.Y + rect.Y + rect.Height / 2f);

                            _isGemClicking = true;
                            _gemClickStage = 0;
                            _gemClickTime = DateTime.Now;
                            _currentStateInfo = "ПРОКАЧКА ГЕМОВ → all";
                            LogMessage("[Quest] GemLvlUpPanel: клик по 'all'", 3);

                            ProcessGemClickRoutine();
                            if (Settings.ShowHud) DrawHud();
                            return;
                        }
                    }
                    catch { }
                }
            }
        }

        // Staged LMB click on found label text — higher priority than follow/loot
        if (_isPortalClicking)
        {
            ProcessPortalClickRoutine();
            if (Settings.ShowHud) DrawHud();
            return;
        }

        if (!_running) 
        {
            _currentStateInfo = "ОСТАНОВЛЕН";
            if (Settings.ShowHud) DrawHud();
            return;
        }

        try
        {
            var ui = GameController.IngameState.IngameUi;
            if (ui.FullscreenPanels.Any(x => x.IsVisible) || ui.LargePanels.Any(x => x.IsVisible))
            {
                ReleaseKeys();
                _currentStateInfo = "ОЖИДАНИЕ (Открыта панель)";
                if (Settings.ShowHud) DrawHud();
                return;
            }
        }
        catch { }

        if (Settings.AutoLootEnabled && ProcessLootPhase()) 
        {
            if (Settings.ShowHud) DrawHud();
            return;
        }

        if (Settings.AutoFocusEnable && ProcessFollowPhase())
        {
            if (Settings.ShowHud) DrawHud();
            return;
        }

        ReleaseKeys();
        _currentStateInfo = "ОЖИДАНИЕ (Нет целей)";
        if (Settings.ShowHud) DrawHud();
    }

    private void UpdateScreenCenter()
    {
        try
        {
            var windowRect = GameController.Window.GetWindowRectangleTimeCache;
            _screenCenter = new Vector2(
                windowRect.Left + windowRect.Width / 2f,
                windowRect.Top + windowRect.Height / 2f
            );
        }
        catch { }
    }

    private string GetCurrentAreaName()
    {
        try
        {
            var a = GameController.Area?.CurrentArea;
            if (a == null) return "";
            if (!string.IsNullOrWhiteSpace(a.Name)) return a.Name.Trim();
            return "";
        }
        catch { return ""; }
    }

    /// <summary>
    /// Найти Label и запустить стадийный ЛКМ.
    /// forcedLabel != null → ищем ТОЛЬКО этот текст (точное совпадение предпочтительнее).
    /// forcedLabel == null → список меток текущей локации с сервера, клик по ближайшей.
    /// </summary>
    private void BeginPortalClick(string forcedLabel = null, bool allowLargeButtons = false)
    {
        try
        {
            ReleaseKeys();
            _isTeleporting = false;
            _isPortalClicking = false;
            _portalClickStage = 0;

            _foundPortals.Clear();
            List<string> activeSearchTexts;
            bool exactPreferred = false;

            if (!string.IsNullOrWhiteSpace(forcedLabel))
            {
                activeSearchTexts = new List<string> { forcedLabel.Trim() };
                exactPreferred = true;
            }
            else
            {
                activeSearchTexts = GetActivePortalSearchTexts();
            }

            if (!activeSearchTexts.Any())
            {
                var area = GetCurrentAreaName();
                LogMessage($"[Quest] Нет меток для локации '{area}' (portalTo / local)", 3);
                return;
            }

            // 1) UI labels (Children[6])
            try
            {
                var ingameUi = GameController.IngameState.IngameUi;
                if (ingameUi?.Children != null && ingameUi.Children.Count > 6)
                {
                    var level1 = ingameUi.Children[6];
                    var level2 = level1?.Children?.Count > 0 ? level1.Children[0] : null;
                    if (level2 != null)
                        FindAllPortalElements(level2, activeSearchTexts, 0, 18, allowLargeButtons);
                }
            }
            catch { }

            // 2) Full IngameUi
            if (_foundPortals.Count == 0)
            {
                try
                {
                    var root = GameController.IngameState.IngameUi;
                    if (root != null)
                        FindAllPortalElements(root, activeSearchTexts, 0, 14, allowLargeButtons);
                }
                catch { }
            }

            // 3) Ground labels
            if (_foundPortals.Count == 0)
            {
                try
                {
                    var labels = GameController.IngameState.IngameUi.ItemsOnGroundLabelElement?.VisibleGroundItemLabels;
                    if (labels != null)
                    {
                        var wr = GameController.Window.GetWindowRectangle();
                        foreach (var label in labels)
                        {
                            if (label?.Label == null || !label.Label.IsVisible) continue;
                            var text = label.Label.Text;
                            if (string.IsNullOrEmpty(text)) continue;
                            foreach (var search in activeSearchTexts)
                            {
                                if (!text.Contains(search, StringComparison.OrdinalIgnoreCase)) continue;
                                var rect = label.Label.GetClientRect();
                                var abs = new Vector2(wr.X + rect.X + rect.Width / 2f, wr.Y + rect.Y + rect.Height / 2f);
                                _foundPortals.Add(new FoundPortalElement
                                {
                                    Position = abs,
                                    Text = text,
                                    DistanceFromCenter = Vector2.Distance(abs, _screenCenter)
                                });
                                break;
                            }
                        }
                    }
                }
                catch { }
            }

            if (_foundPortals.Count == 0)
            {
                LogMessage("[Quest] Label не найден: " + string.Join(", ", activeSearchTexts), 3);
                return;
            }

            FoundPortalElement target;
            if (exactPreferred)
            {
                // Prefer exact text match, then shortest contains (most specific), then nearest
                target = _foundPortals
                    .OrderBy(e => e.Text.Equals(activeSearchTexts[0], StringComparison.OrdinalIgnoreCase) ? 0 : 1)
                    .ThenBy(e => e.Text.Length)
                    .ThenBy(e => e.DistanceFromCenter)
                    .First();
            }
            else
            {
                target = _foundPortals.OrderBy(e => e.DistanceFromCenter).First();
            }

            _portalClickPos = target.Position;
            _portalClickText = target.Text;
            _isPortalClicking = true;
            _portalClickStage = 0;
            _portalClickTime = DateTime.Now;
            _currentStateInfo = $"КЛИК LABEL -> {target.Text}";
            LogMessage($"[Quest] Найдено {_foundPortals.Count}, цель: '{target.Text}' @ ({target.Position.X:F0},{target.Position.Y:F0})", 3);
        }
        catch (Exception ex)
        {
            LogError($"[Quest] BeginPortalClick error: {ex.Message}");
            _isPortalClicking = false;
        }
    }

    /// <summary>
    /// Стадии клика: 0 move → 1 LMB down → 2 LMB up (с паузами, без Thread.Sleep).
    /// </summary>
    private void ProcessPortalClickRoutine()
    {
        var elapsed = (DateTime.Now - _portalClickTime).TotalMilliseconds;

        if (_portalClickStage == 0)
        {
            // Наводим курсор (SetCursorPos + SendInput absolute)
            Mouse.MoveMouseReliable(_portalClickPos);
            _portalClickStage = 1;
            _portalClickTime = DateTime.Now;
            return;
        }

        if (_portalClickStage == 1)
        {
            // Даём системе/игре принять позицию курсора
            if (elapsed < 40) return;
            // Повторно ставим курсор прямо перед кликом
            Mouse.MoveMouseReliable(_portalClickPos);
            Mouse.LeftDown();
            _portalClickStage = 2;
            _portalClickTime = DateTime.Now;
            return;
        }

        if (_portalClickStage == 2)
        {
            // Удерживаем ЛКМ минимум ~45 мс — иначе игра часто игнорирует «мгновенный» клик
            if (elapsed < 45) return;
            Mouse.LeftUp();
            _isPortalClicking = false;
            _portalClickStage = 0;
            LogMessage($"[Quest] ЛКМ по Label: '{_portalClickText}'", 3);
            _currentStateInfo = $"КЛИКНУЛИ -> {_portalClickText}";
            return;
        }

        // safety
        if (elapsed > 2000)
        {
            try { Mouse.LeftUp(); } catch { }
            _isPortalClicking = false;
            _portalClickStage = 0;
            LogMessage("[Quest] Portal click timeout", 3);
        }
    }

    /// <summary>
    /// Ищет кнопку "all" внутри GemLvlUpPanel (IngameUi.Children[4]).
    /// Рекурсивно обходит все Children панели, пока не найдёт видимый элемент
    /// с точным Text == "all" (без учёта регистра). Возвращает лучший кликабельный
    /// элемент (сам текст или ближайший parent с нормальным hitbox).
    /// </summary>
    private Element GetGemAllButton()
    {
        try
        {
            var ui = GameController?.IngameState?.IngameUi;
            if (ui?.Children == null || ui.Children.Count <= 4)
                return null;

            var gemPanel = ui.Children[4]; // GemLvlUpPanel — кнопка всегда внутри неё
            if (gemPanel == null)
                return null;

            // Панель должна быть видимой, иначе кнопки нет
            if (!gemPanel.IsVisible)
                return null;

            Element foundTextEl = null;
            FindGemAllRecursive(gemPanel, 0, 12, ref foundTextEl);
            if (foundTextEl == null)
                return null;

            // Выбираем лучший элемент для клика: сам текст или parent с разумным размером
            Element clickEl = foundTextEl;
            try
            {
                Element cur = foundTextEl;
                float bestScore = -1f;
                for (int up = 0; up <= 3; up++)
                {
                    if (cur == null) break;
                    var r = cur.GetClientRect();
                    float w = r.Width, h = r.Height;
                    // Типичная кнопка "all" — не слишком маленькая и не гигантская
                    if (w >= 20 && h >= 10 && w <= 400 && h <= 120)
                    {
                        float score = 1f - (MathF.Abs(w - 80f) / 200f + MathF.Abs(h - 30f) / 60f);
                        score += MathF.Min(w * h / 8000f, 0.4f);
                        if (score > bestScore)
                        {
                            bestScore = score;
                            clickEl = cur;
                        }
                    }
                    try { cur = cur.Parent; } catch { break; }
                }
            }
            catch { }

            return clickEl;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// Рекурсивный поиск видимого элемента с точным Text "all" внутри корня (GemLvlUpPanel).
    /// </summary>
    private void FindGemAllRecursive(Element root, int depth, int maxDepth, ref Element found)
    {
        if (found != null || root == null || depth > maxDepth)
            return;

        try
        {
            if (root.IsVisible && !string.IsNullOrEmpty(root.Text))
            {
                if (root.Text.Trim().Equals("all", StringComparison.OrdinalIgnoreCase))
                {
                    found = root;
                    return;
                }
            }

            if (root.Children == null || root.Children.Count == 0)
                return;

            foreach (var child in root.Children)
            {
                FindGemAllRecursive(child, depth + 1, maxDepth, ref found);
                if (found != null)
                    return;
            }
        }
        catch { }
    }

    /// <summary>
    /// Стадии клика по кнопке прокачки гемов "all": 0 move → 1 LMB down → 2 LMB up.
    /// После завершения флаг сбрасывается; если кнопка всё ещё видна — на следующем кадре кликнем снова.
    /// </summary>
    private void ProcessGemClickRoutine()
    {
        var elapsed = (DateTime.Now - _gemClickTime).TotalMilliseconds;

        if (_gemClickStage == 0)
        {
            Mouse.MoveMouseReliable(_gemClickPos);
            _gemClickStage = 1;
            _gemClickTime = DateTime.Now;
            return;
        }

        if (_gemClickStage == 1)
        {
            if (elapsed < 40) return;
            Mouse.MoveMouseReliable(_gemClickPos);
            Mouse.LeftDown();
            _gemClickStage = 2;
            _gemClickTime = DateTime.Now;
            return;
        }

        if (_gemClickStage == 2)
        {
            if (elapsed < 45) return;
            Mouse.LeftUp();
            _isGemClicking = false;
            _gemClickStage = 0;
            _lastGemClickFinish = DateTime.Now;
            LogMessage("[Quest] ЛКМ по GemLvlUp 'all'", 3);
            _currentStateInfo = "ПРОКАЧКА ГЕМОВ → клик выполнен";
            return;
        }

        // safety timeout
        if (elapsed > 2000)
        {
            try { Mouse.LeftUp(); } catch { }
            _isGemClicking = false;
            _gemClickStage = 0;
            _lastGemClickFinish = DateTime.Now;
            LogMessage("[Quest] Gem click timeout", 3);
        }
    }

    private void FindAllPortalElements(Element root, List<string> searchTexts, int depth = 0, int maxDepth = 18, bool allowLargeButtons = false)
    {
        if (root == null || depth > maxDepth) return;

        try
        {
            if (!string.IsNullOrEmpty(root.Text) && root.IsVisible)
            {
                foreach (var searchText in searchTexts)
                {
                    if (root.Text.Contains(searchText, StringComparison.OrdinalIgnoreCase))
                    {
                        // For UI buttons (Resurrect) walk up to parent with button-like hitbox
                        Element clickEl = root;
                        if (allowLargeButtons)
                        {
                            try
                            {
                                Element cur = root;
                                float bestScore = -1f;
                                for (int up = 0; up <= 2; up++)
                                {
                                    if (cur == null) break;
                                    var r = cur.GetClientRect();
                                    float w = r.Width, h = r.Height;
                                    if (w >= 60 && h >= 16 && w <= 500 && h <= 120)
                                    {
                                        float score = 1f - (MathF.Abs(w - 200f) / 300f + MathF.Abs(h - 40f) / 80f);
                                        score += MathF.Min(w * h / 15000f, 0.3f);
                                        if (score > bestScore) { bestScore = score; clickEl = cur; }
                                    }
                                    try { cur = cur.Parent; } catch { break; }
                                }
                            }
                            catch { }
                        }

                        var rect = clickEl.GetClientRect();
                        float maxW = allowLargeButtons ? 500f : 900f;
                        float maxH = allowLargeButtons ? 120f : 200f;
                        if (rect.Width < 8 || rect.Height < 6 || rect.Width > maxW || rect.Height > maxH)
                            break;

                        var wr = GameController.Window.GetWindowRectangle();
                        var absCenter = new Vector2(wr.X + rect.X + rect.Width / 2f, wr.Y + rect.Y + rect.Height / 2f);
                        var distance = Vector2.Distance(absCenter, _screenCenter);

                        _foundPortals.Add(new FoundPortalElement
                        {
                            Position = absCenter,
                            Text = root.Text,
                            DistanceFromCenter = distance
                        });
                        break;
                    }
                }
            }

            if (root.Children != null && root.Children.Count > 0)
            {
                foreach (var child in root.Children)
                    FindAllPortalElements(child, searchTexts, depth + 1, maxDepth, allowLargeButtons);
            }
        }
        catch { }
    }

    private void DrawPortalOverlay()
    {
        if (_foundPortals.Count == 0) return;

        try
        {
            var dl = ImGui.GetForegroundDrawList();
            dl.AddCircle(_screenCenter, 5, 0xFFFFFF00, 12, 2);

            foreach (var element in _foundPortals)
            {
                var isClosest = element == _foundPortals.OrderBy(e => e.DistanceFromCenter).FirstOrDefault();
                uint color = isClosest ? 0xFF00FF00u : 0xFF0099FFu;
                float radius = isClosest ? 10f : 8f;

                dl.AddCircle(element.Position, radius, color, 12, 2);
                dl.AddCircleFilled(element.Position, 3, color);
                dl.AddLine(element.Position, _screenCenter, color, 1);
            }
        }
        catch { }
    }

    private static void BindHotkey(HotkeyNodeV2 node)
    {
        Input.RegisterKey(node.Value);
        node.OnValueChanged += () => Input.RegisterKey(node.Value);
    }

    private void InitiateTeleport()
    {
        var leader = (Settings.TargetPlayerName.Value ?? "").Trim();
        if (string.IsNullOrWhiteSpace(leader))
        {
            LogMessage("[Quest] Имя лидера для ТП пустое", 3);
            _currentStateInfo = "ТП: нет имени лидера";
            return;
        }

        if (!string.IsNullOrEmpty(_localPlayerName) &&
            string.Equals(leader, _localPlayerName, StringComparison.OrdinalIgnoreCase))
        {
            LogMessage("[Quest] ТП к себе пропущен", 3);
            return;
        }

        LogMessage("[Quest] ТП к лидеру " + leader, 3);
        _lastEscortTp = DateTime.Now;
        ReleaseKeys();
        _isPortalClicking = false;
        _portalClickStage = 0;
        _isTeleporting = true;
        _tpStage = 0;
        _tpClicks = 0;
        _tpArea = GetCurrentAreaName();
        _tpActionTime = DateTime.Now;
        _currentStateInfo = "ТЕЛЕПОРТ → " + leader;
    }

    /// <summary>
    /// Строка лидера в социальной пати (и в PartyElement, как у Radar),
    /// клик последней видимой кнопки строки, затем OK.
    /// </summary>
    private void ProcessTeleportRoutine()
    {
        var leader = (Settings.TargetPlayerName.Value ?? "").Trim();
        _currentStateInfo = "ТЕЛЕПОРТ → " + leader;
        var elapsed = (DateTime.Now - _tpActionTime).TotalMilliseconds;
        var areaNow = GetCurrentAreaName();
        if (!string.IsNullOrEmpty(areaNow) && !string.IsNullOrEmpty(_tpArea) &&
            !string.Equals(areaNow, _tpArea, StringComparison.OrdinalIgnoreCase))
        {
            FinishTeleport("зона сменилась");
            return;
        }

        try
        {
            if (_tpStage == 0)
            {
                var btn = FindPartyTpButton(leader);
                if (btn == null || !AimAt(btn))
                {
                    if (elapsed > 2500)
                        FinishTeleport("кнопка ТП не найдена (" + DescribeParty() + ")");
                    return;
                }
                _tpStage = 1;
                _tpActionTime = DateTime.Now;
            }
            else if (_tpStage == 1)
            {
                if (elapsed < 80) return;
                var btn = FindPartyTpButton(leader);
                if (btn != null) AimAt(btn);
                Input.LeftDown();
                _tpStage = 2;
                _tpActionTime = DateTime.Now;
            }
            else if (_tpStage == 2)
            {
                if (elapsed < 40) return;
                Input.LeftUp();
                _tpClicks++;
                _tpStage = 3;
                _tpActionTime = DateTime.Now;
                LogMessage($"[Quest] ТП клик {_tpClicks} по {leader}", 3);
            }
            else if (_tpStage == 3)
            {
                var ok = FindTeleportConfirmButton();
                if (ok != null && AimAt(ok))
                {
                    _tpStage = 4;
                    _tpActionTime = DateTime.Now;
                    return;
                }

                if (elapsed > 5000)
                {
                    if (_tpClicks < 2)
                    {
                        _tpStage = 0;
                        _tpActionTime = DateTime.Now;
                        return;
                    }
                    FinishTeleport("окно OK не появилось");
                }
            }
            else if (_tpStage == 4)
            {
                if (elapsed < 50) return;
                var ok = FindTeleportConfirmButton();
                if (ok == null || !AimAt(ok))
                {
                    _tpStage = 3;
                    return;
                }
                Input.LeftDown();
                _tpStage = 5;
                _tpActionTime = DateTime.Now;
            }
            else if (_tpStage == 5)
            {
                if (elapsed < 40) return;
                Input.LeftUp();
                _tpStage = 6;
                _tpActionTime = DateTime.Now;
                LogMessage("[Quest] ТП: клик OK", 3);
            }
            else if (_tpStage == 6)
            {
                if (elapsed > 4000)
                {
                    if (_tpClicks < 2)
                    {
                        _tpStage = 0;
                        _tpActionTime = DateTime.Now;
                        return;
                    }
                    FinishTeleport("остались в той же зоне");
                }
            }
            else
            {
                FinishTeleport("сбой стадии");
            }
        }
        catch (Exception ex)
        {
            LogError("[Quest] ТП: " + ex.Message);
            try { Input.LeftUp(); } catch { }
            _isTeleporting = false;
            _tpStage = 0;
        }
    }

    private void FinishTeleport(string reason)
    {
        try { Input.LeftUp(); } catch { }
        _isTeleporting = false;
        _tpStage = 0;
        _currentStateInfo = "ТП: " + reason;
        LogMessage("[Quest] ТП: " + reason, 3);
    }

    private bool AimAt(Element el)
    {
        if (el == null) return false;
        var rect = el.GetClientRect();
        if (rect.Width < 2 && el.Parent != null) rect = el.Parent.GetClientRect();
        if (rect.Width < 2 || rect.Height < 2) return false;
        var wr = GameController.Window.GetWindowRectangle();
        _tpClickPos = new Vector2(wr.X + rect.Center.X, wr.Y + rect.Center.Y);
        Input.SetCursorPos(_tpClickPos);
        return true;
    }

    /// <summary>
    /// Как tpLead: список в PartyElement → 0 → 0.
    /// Имя — текст ребёнка 0. Кнопка ТП — короткий видимый ребёнок, сначала индекс 2 или 3.
    /// PlayerName и TeleportButton в этой сборке не читаются.
    /// </summary>
    private Element FindPartyTpButton(string leader)
    {
        if (string.IsNullOrWhiteSpace(leader)) return null;
        var party = GameController.IngameState?.IngameUi?.PartyElement;
        if (party == null) return null;
        var root = SafeGetChild(SafeGetChild(party, 0), 0) ?? party;
        var kids = root.Children;
        if (kids == null) return null;

        Element found = null;
        var n = 0;
        foreach (var block in kids)
        {
            if (block == null || n >= 6) break;
            var name = PartyBlockName(block);
            if (string.IsNullOrWhiteSpace(name)) continue;
            n++;
            if (found != null) continue;
            if (name.IndexOf(leader, StringComparison.OrdinalIgnoreCase) >= 0
                || leader.IndexOf(name, StringComparison.OrdinalIgnoreCase) >= 0)
                found = PartyTpButton(block);
        }

        return found;
    }

    private static string PartyBlockName(Element block)
    {
        var named = block?.Children != null && block.Children.Count > 0 ? block.Children[0] : null;
        var text = named?.Text ?? "";
        if (!string.IsNullOrWhiteSpace(text)) return text.Trim();
        return (block?.Text ?? "").Trim();
    }

    private static Element PartyTpButton(Element block)
    {
        var kids = block?.Children;
        if (kids == null || kids.Count == 0) return null;
        Element fallback = null;
        for (int i = kids.Count - 1; i >= 1; i--)
        {
            var c = kids[i];
            if (c == null || !c.IsVisible) continue;
            var r = c.GetClientRect();
            if (r.Width < 8 || r.Height < 8) continue;
            var t = (c.Text ?? "").Trim();
            if (t.Length > 12) continue;
            fallback ??= c;
            if (i == 2 || i == 3) return c;
        }

        return fallback;
    }

    private Element FindSocialTpButton(IngameUIElements ui, string leader)
    {
        var tab = ui.SocialPanel?.PartyTab;
        if (tab == null) return null;

        Element Match(SocialPartyMember member)
        {
            if (member == null || !PartyNameMatches(member.Name, leader)) return null;
            return FindRowTpButton(member) ?? FindRowTpButton(member.Parent);
        }

        var fromLeader = Match(tab.PartyLeader);
        if (fromLeader != null) return fromLeader;
        if (tab.PartyMembers == null) return null;
        foreach (var member in tab.PartyMembers)
        {
            var btn = Match(member);
            if (btn != null) return btn;
        }
        return null;
    }

    private Element FindVisualTpButton(Element party, string leader)
    {
        if (party == null) return null;
        var root = party.Children?.FirstOrDefault()?.Children?.FirstOrDefault() ?? party;
        if (root.Children == null) return null;
        foreach (var block in root.Children)
        {
            if (block == null) continue;
            var nameEl = block.Children?.FirstOrDefault();
            var name = nameEl?.TextNoTags;
            if (string.IsNullOrWhiteSpace(name)) name = nameEl?.Text;
            if (string.IsNullOrWhiteSpace(name)) name = block.TextNoTags;
            if (string.IsNullOrWhiteSpace(name)) name = block.Text;
            if (!PartyNameMatches(name, leader) && !RowContainsName(block, leader, 0)) continue;
            var btn = FindRowTpButton(block);
            if (btn != null) return btn;
        }
        return null;
    }

    private bool RowContainsName(Element el, string leader, int depth)
    {
        if (el == null || depth > 4) return false;
        if (PartyNameMatches(el.TextNoTags, leader) || PartyNameMatches(el.Text, leader)) return true;
        if (el.Children == null) return false;
        foreach (var child in el.Children)
            if (RowContainsName(child, leader, depth + 1)) return true;
        return false;
    }

    // Как Radar: не первый ребёнок (это имя), а последняя видимая кнопка строки.
    private Element FindRowTpButton(Element row)
    {
        if (row?.Children == null || row.Children.Count < 2) return null;
        for (int i = row.Children.Count - 1; i >= 1; i--)
        {
            var child = row.Children[i];
            if (child == null || !child.IsVisible) continue;
            var rect = child.GetClientRect();
            if (rect.Width < 8 || rect.Height < 8) continue;
            return child;
        }
        return null;
    }

    private string DescribeParty()
    {
        try
        {
            var ui = GameController.IngameState?.IngameUi;
            var names = new List<string>();
            void Add(string raw)
            {
                var name = raw?.Trim();
                if (string.IsNullOrEmpty(name)) return;
                if (names.Exists(n => string.Equals(n, name, StringComparison.OrdinalIgnoreCase))) return;
                names.Add(name);
            }

            var party = ui?.PartyElement;
            var root = SafeGetChild(SafeGetChild(party, 0), 0) ?? party;
            if (root?.Children != null)
            {
                var n = 0;
                foreach (var block in root.Children)
                {
                    if (block == null || n >= 6) break;
                    var name = PartyBlockName(block);
                    if (string.IsNullOrWhiteSpace(name)) continue;
                    Add(name);
                    n++;
                }
            }

            if (names.Count == 0) return "в PartyElement имён нет";
            return string.Join(", ", names);
        }
        catch (Exception ex) { return ex.Message; }
    }

    private static bool PartyNameMatches(string raw, string leader)
    {
        if (string.IsNullOrWhiteSpace(raw) || string.IsNullOrWhiteSpace(leader)) return false;
        var name = raw.Trim().Split('\n', '\r')[0].Trim();
        return string.Equals(name, leader, StringComparison.OrdinalIgnoreCase)
            || name.StartsWith(leader, StringComparison.OrdinalIgnoreCase)
            || leader.StartsWith(name, StringComparison.OrdinalIgnoreCase);
    }

    private Element FindTeleportConfirmButton()
    {
        try
        {
            var ui = GameController.IngameState?.IngameUi;
            if (ui == null) return null;
            var win = (Element)ui.DestroyConfirmationWindow
                      ?? ui.PopUpWindow
                      ?? ui.GetType().GetProperty("MirageWishesPanel")?.GetValue(ui) as Element;
            if (win == null || !win.IsVisible) return null;
            return FindTpOkText(win, 0);
        }
        catch { return null; }
    }

    private Element FindTpOkText(Element el, int depth)
    {
        if (el == null || depth > 10) return null;
        var t = el.Text ?? "";
        if (t.Equals("ok", StringComparison.OrdinalIgnoreCase) && el.IsVisible) return el;
        if (t.IndexOf("ok", StringComparison.OrdinalIgnoreCase) >= 0 && el.IsVisible && t.Length <= 8) return el;
        foreach (var child in el.Children ?? Enumerable.Empty<Element>())
        {
            var hit = FindTpOkText(child, depth + 1);
            if (hit != null) return hit;
        }
        return null;
    }

    private Element FindVisibleText(Element el, string text, int depth)
    {
        if (el == null || depth > 8 || !el.IsVisible) return null;
        var value = el.TextNoTags;
        if (string.IsNullOrWhiteSpace(value)) value = el.Text;
        if (!string.IsNullOrWhiteSpace(value) &&
            value.IndexOf(text, StringComparison.OrdinalIgnoreCase) >= 0)
        {
            var rect = el.GetClientRect();
            if (rect.Width >= 8 && rect.Height >= 8) return el;
        }
        if (el.Children == null) return null;
        foreach (var child in el.Children)
        {
            var hit = FindVisibleText(child, text, depth + 1);
            if (hit != null) return hit;
        }
        return null;
    }

    private Element SafeGetChild(Element el, int index)
    {
        if (el == null || el.Children == null || index < 0 || index >= el.Children.Count) return null;
        return el.Children[index];
    }

    private bool ProcessLootPhase()
    {
        var player = GetPlayerPosition();
        var playerGrid = new Vector2i((int)player.X, (int)player.Y);

        if ((DateTime.Now - _lastLootScan).TotalMilliseconds > 160)
        {
            _lootSystem.Scan(GameController, Settings.OnlyQuestItems.Value);
            _lastLootScan = DateTime.Now;
        }

        var best = _lootSystem.GetBestCandidate();
        if (best == null)
        {
            _currentLootTarget = null;
            return false; 
        }

        var divert = Settings.MaxDivertDistance.Value;
        if (_escort && divert <= 0) divert = 55f;
        if (divert > 0 && best.Distance > divert)
        {
            _currentLootTarget = null;
            return false;
        }

        bool changed = _currentLootTarget == null || _currentLootTarget.Id != best.Entity.Id;
        _currentLootTarget = best.Entity;

        if (changed)
        {
            _path.Clear();
            _hasPathTarget = false;
            BuildPathToTarget(new Vector2i((int)best.Entity.GridPosNum.X, (int)best.Entity.GridPosNum.Y));
        }

        if (_currentLootTarget == null || !_currentLootTarget.IsValid)
        {
            _currentLootTarget = null;
            return false;
        }

        _currentStateInfo = $"ЛУТАЕМ -> {best.ItemName} ({best.Distance:F0} ед.)";
        float lootDist = Dist(playerGrid.X, playerGrid.Y, _currentLootTarget.GridPosNum.X, _currentLootTarget.GridPosNum.Y);
        var clickR = Settings.LootClickRadius.Value;

        if (_rightClickHeld) { Mouse.RightUp(); _rightClickHeld = false; }

        if (lootDist <= clickR)
        {
            ReleaseKeys();
            var (clicked, cand) = _lootSystem.TryPickup(GameController, clickR + 2f);
            if (clicked && cand != null)
            {
                Thread.Sleep(70);
                _lootSystem.Scan(GameController, Settings.OnlyQuestItems.Value);
                if (!_lootSystem.Candidates.Any(c => c.Entity.Id == cand.Entity.Id))
                    LogMessage($"[Quest] Подобрали '{cand.ItemName}'", 4);
                else
                    _lootSystem.MarkFailed(cand.Entity.Id);
            }

            _currentLootTarget = null;
            return true; 
        }

        var targetGrid = new Vector2i((int)_currentLootTarget.GridPosNum.X, (int)_currentLootTarget.GridPosNum.Y);
        
        if (Settings.AutoOpenDoors && TryOpenNearbyDoor(playerGrid))
            return true;

        FollowPathToward(playerGrid, targetGrid);
        return true; 
    }

    private bool ProcessFollowPhase()
    {
        if (string.IsNullOrWhiteSpace(Settings.TargetPlayerName.Value)) return false;

        _targetPlayer = null;
        var players = GameController.EntityListWrapper.ValidEntitiesByType[EntityType.Player];
        foreach (var e in players)
        {
            var pc = e.GetComponent<Player>();
            if (pc != null && pc.PlayerName.Equals(Settings.TargetPlayerName.Value, StringComparison.OrdinalIgnoreCase))
            {
                _targetPlayer = e;
                break;
            }
        }

        if (_targetPlayer == null || !_targetPlayer.IsValid) 
        {
            _currentStateInfo = "ОЖИДАНИЕ (Игрок не найден)";
            return false;
        }

        var myPos = GetPlayerPosition();
        var targetPos = new Vector2(_targetPlayer.GridPosNum.X, _targetPlayer.GridPosNum.Y);
        
        float dist = Dist(myPos.X, myPos.Y, targetPos.X, targetPos.Y);

        _currentStateInfo = $"СЛЕДУЕМ -> {Settings.TargetPlayerName.Value} ({dist:F0} ед.)";

        if (dist <= Settings.FollowStopDistance.Value)
        {
            ReleaseKeys();
            _currentStateInfo = $"РЯДОМ С ИГРОКОМ -> {Settings.TargetPlayerName.Value}";
            return true; 
        }

        // Наводим курсор на цель (надёжный move после патчей)
        try
        {
            var screenPos = GameController.IngameState.Data.GetGridScreenPosition(_targetPlayer.GridPosNum);
            var wr = GameController.Window.GetWindowRectangle();
            Mouse.MoveMouseReliable(new Vector2(wr.X + screenPos.X, wr.Y + screenPos.Y));
        }
        catch
        {
            try
            {
                var screenPos = GameController.IngameState.Data.GetGridScreenPosition(_targetPlayer.GridPosNum);
                var wr = GameController.Window.GetWindowRectangle();
                Mouse.MoveMouse(new Vector2(wr.X + screenPos.X, wr.Y + screenPos.Y));
            }
            catch { }
        }

        // Главное после патча: удерживаем Force Move (Q) — игра стабильнее принимает клавишу, чем «залипший» ПКМ
        EnsureMovementKeysHeld();

        return true;
    }

    /// <summary>
    /// Удерживает ForceMove + ПКМ. Раз в ~400 мс повторно посылает KeyDown/RightDown,
    /// чтобы игра не «теряла» удержание после патчей.
    /// </summary>
    private void EnsureMovementKeysHeld()
    {
        bool needReassert = (DateTime.Now - _lastForceMoveReassert).TotalMilliseconds >= 400;

        if (!_keyIsDown || needReassert)
        {
            Keyboard.KeyDown(Settings.ForceMoveKey.Value);
            _keyIsDown = true;
        }

        if (!_rightClickHeld || needReassert)
        {
            Mouse.RightDown();
            _rightClickHeld = true;
        }

        if (needReassert)
            _lastForceMoveReassert = DateTime.Now;
    }

    private void FollowPathToward(Vector2i playerGrid, Vector2i finalTarget)
    {
        if (!_hasPathTarget || _path.Count == 0 || Dist(_pathTargetGrid.X, _pathTargetGrid.Y, finalTarget.X, finalTarget.Y) > 6f)
            BuildPathToTarget(finalTarget);

        while (_pathIndex < _path.Count && Dist(playerGrid.X, playerGrid.Y, _path[_pathIndex].X, _path[_pathIndex].Y) <= 12f)
            _pathIndex++;

        var aimGrid = _pathIndex < _path.Count ? _path[_pathIndex] : finalTarget;
        SafeAimAtGrid(aimGrid, playerGrid);
        EnsureMovementKeysHeld();
    }

    private void BuildPathToTarget(Vector2i targetGrid)
    {
        var player = GetPlayerPosition();
        var start = new Vector2i((int)player.X, (int)player.Y);
        _pathTargetGrid = targetGrid;
        _hasPathTarget = true;

        if (_processedTerrainData != null)
        {
            try
            {
                var pf = new PathFinder(_processedTerrainData, new[] { 1, 2, 3, 4, 5 });
                var path = pf.FindPath(start, targetGrid);
                if (path is { Count: > 0 })
                {
                    _path = path;
                    _pathIndex = 0;
                    return;
                }
            }
            catch { }
        }
        
        _path = new List<Vector2i> { targetGrid };
        _pathIndex = 0;
    }

    private void SafeAimAtGrid(Vector2i targetGrid, Vector2i playerGrid)
    {
        try
        {
            var cam = GameController.IngameState.Camera;
            float hT = _heightData != null ? _heightData[targetGrid.Y][targetGrid.X] : 0;
            float hP = _heightData != null ? _heightData[playerGrid.Y][playerGrid.X] : 0;

            var worldT = new Vector3(targetGrid.X * GridToWorldMultiplier, targetGrid.Y * GridToWorldMultiplier, hT);
            var worldP = new Vector3(playerGrid.X * GridToWorldMultiplier, playerGrid.Y * GridToWorldMultiplier, hP);

            var screenT = cam.WorldToScreen(worldT);
            var screenP = cam.WorldToScreen(worldP);
            var dir = new Vector2(screenT.X - screenP.X, screenT.Y - screenP.Y);
            
            var len = dir.Length();
            var maxPx = Settings.MaxCursorScreenPx.Value;
            
            if (len > maxPx && len > 0.001f)
                dir = dir / len * maxPx;

            var win = GameController.Window.GetWindowRectangle();
            Mouse.MoveMouseReliable(new Vector2(win.X + screenP.X + dir.X, win.Y + screenP.Y + dir.Y));
        }
        catch { }
    }

    private bool TryOpenNearbyDoor(Vector2i playerGrid)
    {
        try
        {
            var door = GameController.EntityListWrapper.OnlyValidEntities
                .FirstOrDefault(e => e.HasComponent<TriggerableBlockage>() &&
                                     e.Path.Contains("door", StringComparison.OrdinalIgnoreCase) &&
                                     e.GetComponent<TriggerableBlockage>().IsClosed &&
                                     Dist(e.GridPosNum.X, e.GridPosNum.Y, playerGrid.X, playerGrid.Y) <= Settings.DoorOpenDistance.Value);

            if (door == null) return false;

            ReleaseKeys();
            SafeAimAtGrid(new Vector2i((int)door.GridPosNum.X, (int)door.GridPosNum.Y), playerGrid);
            Thread.Sleep(30); Mouse.LeftDown(); Thread.Sleep(40); Mouse.LeftUp(); Thread.Sleep(90);
            return true;
        }
        catch { return false; }
    }

    /// <summary>
    /// Всегда отпускаем клавиши (даже если флаги рассинхронизированы) —
    /// это чинит «стоит на месте после стоп/старт».
    /// </summary>
    private void ReleaseKeys()
    {
        try { Keyboard.KeyUp(Settings.ForceMoveKey.Value); } catch { }
        try { Mouse.RightUp(); } catch { }
        _keyIsDown = false;
        _rightClickHeld = false;
        _lastForceMoveReassert = DateTime.MinValue;
    }

    private void ResetMovementState()
    {
        ReleaseKeys();
        _path.Clear();
        _pathIndex = 0;
        _hasPathTarget = false;
        _currentLootTarget = null;
        _targetPlayer = null;
        _isTeleporting = false;
        _tpStage = 0;
        _tpClicks = 0;
        _isPortalClicking = false;
        _portalClickStage = 0;
        _isGemClicking = false;
        _gemClickStage = 0;
        try { Mouse.LeftUp(); } catch { }
        _lootSystem.ClearFailed();
    }

    private void EnterEscort(string reason)
    {
        if (IsSelf(Settings.TargetPlayerName.Value))
        {
            LogMessage("[Quest] Это окно лидера, следование не включаю", 3);
            return;
        }

        Settings.AutoFocusEnable.Value = true;
        Settings.AutoLootEnabled.Value = true;
        _escort = true;
        _tpAfterRevive = false;
        StartAllLogic(reason);
    }

    private void MaintainEscort()
    {
        if (IsSelf(Settings.TargetPlayerName.Value))
            return;

        if (IsDead())
        {
            _tpAfterRevive = true;
            if (_isTeleporting)
            {
                try { Input.LeftUp(); } catch { }
                _isTeleporting = false;
                _tpStage = 0;
            }

            ReleaseKeys();
            _currentStateInfo = "СМЕРТЬ → воскрешение, затем ТП к лидеру";
            if (!_isPortalClicking && (DateTime.Now - _lastReviveClick).TotalMilliseconds > 1600)
            {
                _lastReviveClick = DateTime.Now;
                var btn = (Settings.ResurrectButtonText.Value ?? "Resurrect in Town").Trim();
                if (string.IsNullOrEmpty(btn)) btn = "Resurrect in Town";
                BeginPortalClick(forcedLabel: btn, allowLargeButtons: true);
            }
            return;
        }

        if (_tpAfterRevive && !_isPortalClicking && CanEscortTeleport())
        {
            _tpAfterRevive = false;
            InitiateTeleport();
            return;
        }

        var mine = GetCurrentAreaName();
        var leaderArea = (_leaderArea ?? "").Trim();
        if (leaderArea.Length == 0 || mine.Length == 0) return;
        if (string.Equals(mine, leaderArea, StringComparison.OrdinalIgnoreCase)) return;
        if (DateTime.Now < _areaReadyAt || !CanEscortTeleport()) return;
        _currentStateInfo = "ЛИДЕР В " + leaderArea + " → телепорт";
        InitiateTeleport();
    }

    private bool CanEscortTeleport()
    {
        return !_isTeleporting && !_isPortalClicking && (DateTime.Now - _lastEscortTp).TotalMilliseconds > 5000;
    }

    private bool IsDead()
    {
        try
        {
            var player = GameController?.Player;
            if (player != null && player.TryGetComponent<Life>(out var life))
                return life.CurHP <= 0;
        }
        catch { }
        return false;
    }

    private bool IsSelf(string name)
    {
        name = (name ?? "").Trim();
        return name.Length > 0 && string.Equals(name, _localPlayerName, StringComparison.OrdinalIgnoreCase);
    }

    private void StartAllLogic(string reason)
    {
        ResetMovementState();
        _running = true;
        LogMessage("[Quest] " + reason, 4);
    }

    private void StopAllLogic(string reason)
    {
        _running = false;
        _escort = false;
        _tpAfterRevive = false;
        ResetMovementState();
        LogMessage("[Quest] " + reason, 4);
    }

    private List<string> GetActivePortalSearchTexts()
    {
        if (Settings.UseServerPortalList.Value)
        {
            var area = GetCurrentAreaName();
            lock (_portalListLock)
            {
                var result = new List<string>();
                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

                void AddRange(IEnumerable<string> src)
                {
                    if (src == null) return;
                    foreach (var s in src)
                    {
                        if (string.IsNullOrWhiteSpace(s)) continue;
                        if (seen.Add(s)) result.Add(s);
                    }
                }

                // Labels bound to current area only (prevents clicking exit from the other side)
                if (!string.IsNullOrEmpty(area) && _serverPortalByArea.TryGetValue(area, out var areaList))
                    AddRange(areaList);

                if (Settings.IncludeGlobalLabels.Value && _serverPortalByArea.TryGetValue("_global", out var glob))
                    AddRange(glob);

                if (result.Count > 0)
                    return result;
            }
        }

        return Settings.SearchEntriesData
            .Where(e => e.Enable.Value && !string.IsNullOrWhiteSpace(e.SearchText.Value))
            .Select(e => e.SearchText.Value)
            .ToList();
    }

    private void MaybePollPortalList()
    {
        if (!Settings.UseServerPortalList.Value) return;
        if (_portalListPollInFlight) return;

        var interval = Math.Max(500, Settings.PortalListPollMs.Value);
        if ((DateTime.Now - _lastPortalListPoll).TotalMilliseconds < interval) return;

        _lastPortalListPoll = DateTime.Now;
        _portalListPollInFlight = true;

        var url = SiteBase() + "/api/quest/portals";

        Task.Run(async () =>
        {
            try
            {
                var json = await _http.GetStringAsync(url).ConfigureAwait(false);
                var obj = JObject.Parse(json);
                var version = obj["version"]?.Value<int>() ?? 0;

                var newMap = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
                var areasTok = obj["areas"] as JObject;
                if (areasTok != null)
                {
                    foreach (var prop in areasTok.Properties())
                    {
                        var list = new List<string>();
                        if (prop.Value is JArray arr)
                        {
                            foreach (var t in arr)
                            {
                                var s = t?.ToString()?.Trim();
                                if (!string.IsNullOrEmpty(s)) list.Add(s);
                            }
                        }
                        if (list.Count > 0)
                            newMap[prop.Name] = list;
                    }
                }
                else
                {
                    // Old flat format fallback
                    var arr = obj["list"] as JArray;
                    if (arr != null)
                    {
                        var list = arr.Select(t => t?.ToString()?.Trim())
                                      .Where(s => !string.IsNullOrEmpty(s))
                                      .Cast<string>()
                                      .ToList();
                        if (list.Count > 0)
                            newMap["_global"] = list;
                    }
                }

                bool changed;
                lock (_portalListLock)
                {
                    changed = version != _serverPortalVersion ||
                              newMap.Count != _serverPortalByArea.Count ||
                              newMap.Any(kv =>
                                  !_serverPortalByArea.TryGetValue(kv.Key, out var old) ||
                                  !old.SequenceEqual(kv.Value, StringComparer.OrdinalIgnoreCase));
                    if (changed)
                    {
                        _serverPortalByArea = newMap;
                        _serverPortalVersion = version;
                    }
                }

                if (changed)
                {
                    var summary = string.Join("; ", newMap.Select(kv => $"{kv.Key}:[{string.Join(",", kv.Value)}]"));
                    LogMessage($"[Quest] portalTo v{version} areas={newMap.Count}: {summary}", 3);
                }
            }
            catch
            {
                // сервер недоступен — молча
            }
            finally
            {
                _portalListPollInFlight = false;
            }
        });
    }

    private Vector2 GetPlayerPosition()
    {
        try
        {
            var player = GameController.Game.IngameState.Data.LocalPlayer;
            var pos = player.GetComponent<Positioned>();
            return pos != null ? new Vector2(pos.GridX, pos.GridY) : Vector2.Zero;
        }
        catch { return Vector2.Zero; }
    }

    private static float Dist(float x1, float y1, float x2, float y2) => MathF.Sqrt((x1 - x2) * (x1 - x2) + (y1 - y2) * (y1 - y2));

    private void DrawHud()
    {
        try
        {
            var status = _running ? "ВКЛ" : "ВЫКЛ";
            var area = GetCurrentAreaName();
            int areaCount = 0;
            lock (_portalListLock)
            {
                if (!string.IsNullOrEmpty(area) && _serverPortalByArea.TryGetValue(area, out var al))
                    areaCount = al.Count;
            }
            var src = Settings.UseServerPortalList.Value ? $"srv:{areaCount}@{area}" : "local";
            var escort = _escort ? "СЛЕДОВАНИЕ" : status;
            var leaderWhere = string.IsNullOrWhiteSpace(_leaderArea) ? "—" : _leaderArea;
            var text = $"[Quest] {escort} | сайт: {(_isConnectedToServer ? "ОК" : _netStatus)} | лидер: {leaderWhere} | portalTo:{src}";
            text += $"\nСостояние: {_currentStateInfo}";
            if (!string.IsNullOrEmpty(_lastNetCmd))
                text += "\nКоманда: " + _lastNetCmd;
            Graphics.DrawText(text, new Vector2(20, 140), _running ? Color.LimeGreen : Color.OrangeRed);
        }
        catch { }
    }

    public override void DrawSettings()
    {
        base.DrawSettings();

        ImGui.Separator();
        ImGui.TextColored(new Vector4(0.4f, 1f, 0.6f, 1f), "Server portalTo.json (по локациям)");
        ImGui.TextWrapped("Метки привязаны к Area. Активны только метки текущей локации (+ optional _global).");
        var curArea = GetCurrentAreaName();
        ImGui.Text($"Текущая локация: {curArea}");
        lock (_portalListLock)
        {
            ImGui.Text($"Сервер v{_serverPortalVersion}, areas={_serverPortalByArea.Count}");
            if (_serverPortalByArea.Count == 0)
                ImGui.TextDisabled("(ещё не загружен — проверьте Site URL и список меток на /quest)");
            else
            {
                foreach (var kv in _serverPortalByArea.OrderBy(k => k.Key))
                {
                    var mark = string.Equals(kv.Key, curArea, StringComparison.OrdinalIgnoreCase) ? "► " : "  ";
                    ImGui.TextColored(
                        string.Equals(kv.Key, curArea, StringComparison.OrdinalIgnoreCase)
                            ? new Vector4(0.5f, 1f, 0.5f, 1f)
                            : new Vector4(0.7f, 0.9f, 1f, 1f),
                        $"{mark}{kv.Key}: {string.Join(" | ", kv.Value)}");
                }
            }
        }
        if (ImGui.Button("Poll portalTo now"))
        {
            _lastPortalListPoll = DateTime.MinValue;
            MaybePollPortalList();
        }

        ImGui.Separator();
        ImGui.TextColored(new Vector4(1, 1, 0, 1), "Local Portal Search Entries");
        ImGui.Text("Используются если Use Server Portal List ВЫКЛ, или сервер недоступен.");
        ImGui.Spacing();

        for (int i = 0; i < Settings.SearchEntriesData.Count; i++)
        {
            var entry = Settings.SearchEntriesData[i];
            ImGui.PushID(i);
            ImGui.BeginGroup();

            var enabled = entry.Enable.Value;
            if (ImGui.Checkbox("##enable", ref enabled))
                entry.Enable.Value = enabled;

            ImGui.SameLine();

            var searchText = entry.SearchText.Value ?? string.Empty;
            ImGui.SetNextItemWidth(300);
            if (ImGui.InputText("##search", ref searchText, 100))
                entry.SearchText.Value = searchText;

            ImGui.SameLine();

            if (ImGui.Button("Delete"))
            {
                Settings.SearchEntriesData.RemoveAt(i);
                ImGui.EndGroup();
                ImGui.PopID();
                break;
            }

            ImGui.EndGroup();
            ImGui.PopID();
        }

        ImGui.Spacing();

        if (ImGui.Button("Add New Search Entry"))
            Settings.SearchEntriesData.Add(new SearchEntry("New Entry", true));

        ImGui.SameLine();

        if (ImGui.Button("Add Template"))
            ImGui.OpenPopup("template_popup");

        if (ImGui.BeginPopup("template_popup"))
        {
            if (ImGui.MenuItem("Portal to"))
                Settings.SearchEntriesData.Add(new SearchEntry("Portal to", true));
            if (ImGui.MenuItem("Arena"))
                Settings.SearchEntriesData.Add(new SearchEntry("Arena", true));
            if (ImGui.MenuItem("Hideout"))
                Settings.SearchEntriesData.Add(new SearchEntry("Hideout", true));
            if (ImGui.MenuItem("Town"))
                Settings.SearchEntriesData.Add(new SearchEntry("Town", true));
            ImGui.EndPopup();
        }

        ImGui.Spacing();
        ImGui.Separator();
        var active = GetActivePortalSearchTexts();
        ImGui.TextColored(new Vector4(0, 1, 1, 1), $"Active search texts now: {active.Count}");
        if (active.Count > 0)
            ImGui.TextColored(new Vector4(1, 1, 1, 0.7f), string.Join(" | ", active));
    }

    public override void OnClose()
    {
        _netThreadRunning = false;
        ReleaseKeys();
        base.OnClose();
    }
}
