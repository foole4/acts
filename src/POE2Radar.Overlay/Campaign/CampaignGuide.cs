using System.Text.Json;
using System.Text.RegularExpressions;
using POE2Radar.Core.Game;

namespace POE2Radar.Overlay.Campaign;

internal sealed record CampaignStep(string Id, string[] Zones, string Kind, int Points, string Title,
    string En, string Ru, string[] Destination, string[] Targets, string[] Requires)
{
    public int Act => CampaignGuide.ActOf(Zones[0]);
    public string Instruction(bool russian) => russian ? Ru : En;
}

internal sealed record CampaignOptions(bool Enabled = false, bool Routes = true, bool Bonuses = true,
    bool SideQuests = false, bool Vendor = true, bool LevelAdvice = true, string Language = "ru",
    string LogPath = "");

internal sealed record CampaignOptionsUpdate(bool? Enabled, bool? Routes, bool? Bonuses, bool? SideQuests,
    bool? Vendor, bool? LevelAdvice, string? Language, string? LogPath);

internal sealed record CampaignView(uint AreaHash, int Act, string ZoneCode, string Zone, string Character, int Level, int AreaLevel,
    string[] Lines, string[] TargetIds, string[] ReadyIds, string LogStatus, string LogZone);

internal sealed class CampaignGuide
{
    public const string DataVersion = "0.5.5";
    internal static readonly CampaignStep[] Steps = LoadSteps();
    private static readonly Dictionary<string, CampaignStep[]> ByZone = Steps
        .SelectMany(step => step.Zones.Select(zone => (zone, step)))
        .GroupBy(pair => pair.zone, StringComparer.OrdinalIgnoreCase)
        .ToDictionary(group => group.Key, group => group.Select(pair => pair.step).ToArray(), StringComparer.OrdinalIgnoreCase);
    private static readonly HashSet<string> StepIds = Steps.Select(step => step.Id).ToHashSet(StringComparer.Ordinal);
    private static readonly string[] WaitingForAreaRu = ["КАМПАНИЯ", "Ожидаем данные текущей зоны…"];
    private static readonly string[] WaitingForAreaEn = ["CAMPAIGN", "Waiting for current area data…"];
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    private readonly object _sync = new();
    private readonly string _file;
    private readonly string _defaultLog;
    private readonly CampaignLog _log = new();
    private State _state;
    private string _character = "";
    private int _lastLevel;
    private DateTime _vendorUntil;
    private string _lastZone = "";
    private HashSet<string> _visited = new(StringComparer.OrdinalIgnoreCase);
    private CampaignView? _view;

    private sealed record State(CampaignOptions Options, Dictionary<string, HashSet<string>> Profiles,
        BuildPlan? Build = null, string AtlasNotes = "", string PinnedNode = "");

    public CampaignGuide(string configDir, string gameModule)
    {
        _file = Path.Combine(configDir, "campaign.json");
        _defaultLog = Path.Combine(Path.GetDirectoryName(gameModule) ?? "", "logs", "Client.txt");
        _state = new State(new(), new(StringComparer.OrdinalIgnoreCase));
        if (!File.Exists(_file)) return;
        try
        {
            var state = JsonSerializer.Deserialize<State>(File.ReadAllText(_file), Json);
            if (state is { Profiles: not null, Options: not null })
                _state = state with { Profiles = new(state.Profiles, StringComparer.OrdinalIgnoreCase) };
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException or ArgumentException)
        {
            Console.Error.WriteLine("Campaign settings: " + ex.Message);
        }
    }

    public void HideView() => Volatile.Write(ref _view, null);

    public CampaignOptions Options => Volatile.Read(ref _state).Options;
    public CampaignView? View => Volatile.Read(ref _view);

    public IReadOnlyList<string>? HudLines(uint areaHash, bool atlasOpen)
    {
        var state = Volatile.Read(ref _state);
        if (!state.Options.Enabled) return null;
        if (atlasOpen && state.AtlasNotes.Length > 0)
            return new[] { "ATLAS" }.Concat(state.AtlasNotes.Split('\n',
                StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Take(5)).ToArray();

        // Text is independent of the terrain/route snapshot. Check the live area before drawing it.
        if (View is { } view && view.AreaHash == areaHash && view.ZoneCode.Length != 0)
            return view.Lines;
        return state.Options.Language == "ru" ? WaitingForAreaRu : WaitingForAreaEn;
    }

    public static int ActOf(string code) => code switch
    {
        "Abyss_Hub" or "Abyss_Intro" => 2,
        "IncursionHub" => 3,
        _ when code.Length > 2 && code[0] == 'G' && code[1] is >= '1' and <= '4' && code[2] == '_' => code[1] - '0',
        _ => ZoneGuide.Shared.Area(code) is { Act: >= 1 and <= 4, Level: > 0 and <= 55 } area ? area.Act : 0
    };

    private static CampaignStep[] LoadSteps()
    {
        var assembly = typeof(CampaignGuide).Assembly;
        using var stream = assembly.GetManifestResourceStream("Campaign.acts.tsv")
            ?? throw new InvalidOperationException("Campaign catalog is missing.");
        using var reader = new StreamReader(stream);
        List<CampaignStep> steps = [];
        while (reader.ReadLine() is { } line)
        {
            if (line.Length == 0 || line.StartsWith('#')) continue;
            var f = line.Split('|');
            string[] Parts(int index) => f[index].Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            steps.Add(new CampaignStep(f[0], Parts(1), f[2], int.Parse(f[3], System.Globalization.CultureInfo.InvariantCulture),
                f[4], f[5], f[6], Parts(7), Parts(8), Parts(9)));
        }
        return steps.ToArray();
    }

    public void SetOptions(CampaignOptionsUpdate update)
    {
        lock (_sync)
        {
            var current = _state.Options;
            var language = update.Language ?? current.Language;
            if (language is not ("ru" or "en")) throw new ArgumentException("Select RU or EN.");
            var path = (update.LogPath ?? current.LogPath).Trim();
            if (path.Length != 0 && (!Path.IsPathFullyQualified(path) || path.StartsWith(@"\\", StringComparison.Ordinal)
                || Path.GetFileName(path) is not ("Client.txt" or "KakaoClient.txt")))
                throw new ArgumentException("Use the absolute local path to Client.txt.");
            var options = current with
            {
                Enabled = update.Enabled ?? current.Enabled,
                Routes = update.Routes ?? current.Routes,
                Bonuses = update.Bonuses ?? current.Bonuses,
                SideQuests = update.SideQuests ?? current.SideQuests,
                Vendor = update.Vendor ?? current.Vendor,
                LevelAdvice = update.LevelAdvice ?? current.LevelAdvice,
                Language = language,
                LogPath = path
            };
            if (options != current) Save(_state with { Options = options });
        }
    }

    public void SetCompleted(string character, string id, bool done)
    {
        lock (_sync)
        {
            if (_view is null || string.IsNullOrWhiteSpace(character) || !_character.Equals(character, StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("The active character has changed.");
            if (!StepIds.Contains(id)) throw new ArgumentException("Unknown campaign step.");
            SetCompleted([id], done);
        }
    }

    public void SaveBuild(BuildPlan? build)
    {
        lock (_sync) Save(_state with { Build = build, PinnedNode = "" });
    }

    public void SetBuildNotes(string? atlasNotes, string? pin)
    {
        lock (_sync)
        {
            var title = pin?.Trim() ?? "";
            if (title.Length > 100 || (atlasNotes?.Length ?? 0) > 3000)
                throw new ArgumentException("The build note is too long.");
            Save(_state with
            {
                AtlasNotes = atlasNotes?.Trim() ?? _state.AtlasNotes,
                PinnedNode = pin is null ? _state.PinnedNode : title
            });
        }
    }

    private HashSet<string> Completed() => _state.Profiles.TryGetValue(_character, out var completed) ? completed : [];

    private void SetCompleted(IEnumerable<string> ids, bool done)
    {
        if (_character.Length == 0) return;
        var completed = new HashSet<string>(Completed(), StringComparer.Ordinal);
        var changed = false;
        foreach (var id in ids) changed |= done ? completed.Add(id) : completed.Remove(id);
        if (!changed) return;
        var profiles = new Dictionary<string, HashSet<string>>(_state.Profiles, StringComparer.OrdinalIgnoreCase)
        {
            [_character] = completed
        };
        Save(_state with { Profiles = profiles });
    }

    private void Save(State next)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_file)!);
        var temp = _file + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(next, Json));
        File.Move(temp, _file, overwrite: true);
        Volatile.Write(ref _state, next);
    }

    public object Dashboard(bool catalog)
    {
        lock (_sync)
        {
            var view = _view;
            return new
            {
                version = DataVersion, options = _state.Options, defaultLog = _defaultLog, view,
                completed = Completed().ToArray(), build = catalog ? _state.Build : null, atlasNotes = catalog ? _state.AtlasNotes : null, pinnedNode = _state.PinnedNode,
                catalog = catalog ? Steps : null
            };
        }
    }

    public void Tick(uint hash, string zone, string character, int level, int areaLevel,
        IReadOnlyList<NavTarget> targets, int maxTargets)
    {
        lock (_sync)
        {
            if (!_state.Options.Enabled)
            {
                Volatile.Write(ref _view, null);
                _log.Reset();
                _lastZone = "";
                _lastLevel = 0;
                _vendorUntil = default;
                return;
            }

            if (!_character.Equals(character, StringComparison.OrdinalIgnoreCase))
            {
                _character = character;
                _lastZone = "";
                _lastLevel = 0;
                _vendorUntil = default;
                _visited = new(StringComparer.OrdinalIgnoreCase);
                _log.Reset();
            }

            var options = _state.Options;
            var russian = options.Language == "ru";
            string Text(string ru, string en) => russian ? ru : en;
            var logPath = options.LogPath.Length == 0 ? _defaultLog : options.LogPath;
            var events = _log.Poll(logPath);
            if (level > 0 && _lastLevel > 0 && level > _lastLevel && character.Length != 0)
                _vendorUntil = DateTime.UtcNow.AddSeconds(75);
            if (level > 0) _lastLevel = level;

            if (!zone.Equals(_lastZone, StringComparison.OrdinalIgnoreCase) && zone.Length != 0)
            {
                if (ByZone.TryGetValue(_lastZone, out var from))
                    TryComplete(from.Where(s => s.Destination.Contains(zone, StringComparer.OrdinalIgnoreCase)).Select(s => s.Id));
                _lastZone = zone;
                _visited.Add(zone);
            }

            var current = ByZone.GetValueOrDefault(zone) ?? [];
            foreach (var entry in events)
            {
                // A log line belongs to the game installation, which can host other clients.
                // Only consume a reward where identity AND active area agree.
                if (!entry.Character.Equals(character, StringComparison.OrdinalIgnoreCase)
                    || !entry.Area.Equals(zone, StringComparison.OrdinalIgnoreCase)) continue;
                if (RewardStep(zone, entry.Message) is { } id) TryComplete([id]);
            }

            var completed = Completed();
            var available = current.Where(step => !completed.Contains(step.Id)
                && (step.Kind == "story" || step.Kind == "bonus" && options.Bonuses || step.Kind == "side" && options.SideQuests))
                .ToArray();
            // Always reserve a row for story guidance. Prefer permanent rewards and steps that can be
            // completed here before detours. Manual prerequisites only order the recommendations.
            var story = available.FirstOrDefault(s => s.Kind == "story" && s.Requires.All(completed.Contains))
                ?? available.FirstOrDefault(s => s.Kind == "story");
            var localBonuses = available.Where(s => s.Kind == "bonus" && s.Destination.Length == 0)
                .OrderByDescending(s => s.Points).Take(2).ToArray();
            var nextLocal = story is { Destination.Length: 0 } && ZoneGuide.Shared.Area(zone)?.Town == false
                ? available.FirstOrDefault(s => s != story && s.Kind == "story" && s.Destination.Length > 0) : null;
            var storyRows = new[] { story, nextLocal }.OfType<CampaignStep>();
            var preferred = localBonuses.Concat(storyRows)
                .Concat(available.Where(s => s.Kind != "story").Except(localBonuses))
                .Take(4);
            var picked = new List<string>(maxTargets);
            List<string> rows = [];
            var act = ActOf(zone);
            var zoneName = ZoneGuide.Shared.FriendlyName(zone);
            foreach (var step in preferred)
            {
                var matches = ResolveTargets(step, targets);
                if (options.Routes)
                    foreach (var target in matches)
                        if (picked.Count < maxTargets && !picked.Contains(target.Id)) picked.Add(target.Id);
                var status = !options.Routes || (step.Destination.Length == 0 && step.Targets.Length == 0) ? ""
                    : matches.Count == 0 ? Text(" · нет метки", " · no marker") : Text(" · метка найдена", " · marker found");
                rows.Add((step.Points > 0 ? $"+{step.Points} SP  " : "•  ") + step.Instruction(russian) + status);
            }
            if (story is null && act != 0)
            {
                var outgoing = current.FirstOrDefault(s => s.Kind == "story" && s.Destination.Length > 0);
                if (outgoing is not null)
                {
                    var destination = ZoneGuide.Shared.FriendlyName(outgoing.Destination[0]);
                    rows.Add(Text("Продолжай в ", "Continue to ") + destination + ".");
                    if (options.Routes)
                        foreach (var target in ResolveTargets(outgoing, targets))
                            if (picked.Count < maxTargets && !picked.Contains(target.Id)) picked.Add(target.Id);
                }
                else if (rows.Count == 0)
                    rows.Add(Text("Цели в этой зоне отмечены. Вернись к сюжетному маршруту.",
                        "Objectives here are checked. Return to the story route."));
            }
            if (options.LevelAdvice && act != 0 && ZoneGuide.Shared.Area(zone)?.Town != true
                && LevelTip(level, areaLevel, russian) is { Length: > 0 } tip) rows.Add(tip);
            if (options.Vendor && DateTime.UtcNow < _vendorUntil)
                rows.Add(Text($"Уровень {level}: при следующей остановке проверь ассортимент обычных торговцев.",
                    $"Level {level}: check regular vendors for refreshed stock on your next stop."));
            if (options.Bonuses && act != 0 && ZoneGuide.Shared.Area(zone)?.Town == true)
            {
                var missing = Steps.Where(s => s.Act == act && s.Points > 0 && !completed.Contains(s.Id)
                    && s.Zones.Any(_visited.Contains)).FirstOrDefault();
                if (missing is not null)
                    rows.Add(Text("Проверь награду: ", "Check reward: ") + missing.Title + $" (+{missing.Points} SP)");
            }

            if (_state.PinnedNode.Length > 0 && act != 0) rows.Add(Text("Билд: ", "Build: ") + _state.PinnedNode);
            if (rows.Count > 0) rows.Insert(0, act > 0
                ? Text($"АКТ {act}  •  {zoneName}", $"ACT {act}  •  {zoneName}")
                : Text("КАМПАНИЯ", "CAMPAIGN"));
            Volatile.Write(ref _view, new CampaignView(hash, act, zone, zoneName, character, level, areaLevel,
                rows.ToArray(), picked.ToArray(), [], _log.Status, _log.Area));
        }
    }

    public void PublishRoutes(IReadOnlyList<SelectedPath> paths)
    {
        var view = _view;
        if (view is null) return;
        var ready = paths.Select(p => p.Id).ToArray();
        var lines = view.Lines;
        if (view.TargetIds.Length != 0)
        {
            var ru = Options.Language == "ru";
            var status = ru ? $"Линии маршрута: {ready.Length}/{view.TargetIds.Length}"
                : $"Routes ready: {ready.Length}/{view.TargetIds.Length}";
            lines = lines.Append(status).ToArray();
        }
        Volatile.Write(ref _view, view with { ReadyIds = ready, Lines = lines });
    }

    private void TryComplete(IEnumerable<string> ids)
    {
        try { SetCompleted(ids, true); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine("Campaign progress: " + ex.Message);
        }
    }

    internal static List<NavTarget> ResolveTargets(CampaignStep step, IReadOnlyList<NavTarget> targets)
    {
        List<NavTarget> matches = [];
        var labels = step.Destination.Select(ZoneGuide.Shared.FriendlyName)
            .Where(name => !step.Destination.Contains(name, StringComparer.OrdinalIgnoreCase));
        foreach (var term in step.Targets.Concat(labels))
        {
            var match = targets.FirstOrDefault(t => Matches(t, term));
            if (match.Id is not null)
            {
                matches.Add(match);
                break;
            }
        }
        return matches;
    }

    private static bool Matches(NavTarget target, string term)
    {
        var name = target.Name.Replace('’', '\'').Trim();
        term = term.Replace('’', '\'');
        if (name.Equals(term, StringComparison.OrdinalIgnoreCase)
            || name.StartsWith(term + " (", StringComparison.OrdinalIgnoreCase)) return true;
        if (term.Length < 5 || term.Contains(' ')) return false;
        return target.MatchKey.Split('/').Any(segment => segment.StartsWith(term, StringComparison.OrdinalIgnoreCase)
            || segment.Contains("_" + term, StringComparison.OrdinalIgnoreCase));
    }

    private static string? RewardStep(string area, string message)
    {
        if (!message.StartsWith("has received ", StringComparison.OrdinalIgnoreCase)
            && !Regex.IsMatch(message, @"^получил[аи]? ", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)) return null;
        bool Has(string value) => message.Contains(value, StringComparison.OrdinalIgnoreCase);
        return area switch
        {
            "G1_2" when Has("+10%") && (Has("Cold Resistance") || Has("сопротивлен") && Has("холоду")) => "beira",
            "G2_9_2" when Has("+10%") && (Has("Lightning Resistance") || Has("сопротивлен") && Has("молнии")) => "garukhan",
            "G1_12" when Has("+30") && (Has("Spirit") || Has("дух")) => "spirit1",
            "G1_15" when Has("+20") && (Has("maximum Life") || Has("максимум") && Has("здоров")) => "candlemass",
            "G3_7" when Has("+30") && (Has("Spirit") || Has("дух")) => "ignagduk",
            "G4_4_1" when Has("5%") && (Has("maximum Mana") || Has("максимум") && Has("ман")) => "navali",
            "G3_6_1" when Has("+10%") && (Has("Fire Resistance") || Has("сопротивлен") && Has("огню")) => "blackjaw",
            _ => null
        };
    }

    internal static string? LevelTip(int level, int areaLevel, bool russian)
    {
        if (level is < 1 or >= 100 || areaLevel is < 1 or > 64) return null;
        var delta = level - areaLevel;
        var effective = Math.Max(0, delta < 0 ? -delta - Math.Min(7, 3 + level / 16) : delta);
        var xp = Math.Max(.01, Math.Pow((level + 5d) / (level + 5d + Math.Pow(effective, 2.5)), 1.3));
        return delta >= 3 && xp < .82
            ? russian ? $"Ур. {level} / зона {areaLevel} · ≈{xp:P0} опыта по разнице уровней. Беги к цели, пропускай мелкие группы."
                      : $"Lv {level} / area {areaLevel} · ≈{xp:P0} level-adjusted XP. Push objectives and skip small packs."
            : delta <= -5 && xp < .85
                ? russian ? $"Ур. {level} / зона {areaLevel}. Если бои затянулись, добери уровень в предыдущей зоне."
                          : $"Lv {level} / area {areaLevel}. If fights are slow, gain a level in the previous area."
                : null;
    }
}
