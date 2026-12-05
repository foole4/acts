using System.Collections.Concurrent;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using POE2Radar.Overlay.Input;

namespace POE2Radar.Overlay.Plugins;

/// <summary>
/// Keeps one connection to the party server. A leader's hotkeys become commands for that
/// leader's followers. A follower runs the command with the existing plugins. The leader
/// does not run those commands locally.
/// </summary>
internal sealed class AutoFollowerPlugin : IRadarPlugin
{
    private const string DefaultToken = "aldur-party-47231";
    private static readonly JsonSerializerOptions Json = new() { PropertyNameCaseInsensitive = true };
    private static readonly JsonSerializerOptions Out = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
    private static int[] _keys = [];

    private readonly object _gate = new();
    private readonly FollowerPlugin _follower;
    private readonly PartyTeleportPlugin _teleport;
    private readonly ResurrectPlugin _resurrect;
    private readonly AutoLootPlugin _loot;
    private readonly SignsPlugin _signs;
    private readonly InventoryCleanerPlugin _clean;
    private readonly ReAgentPlugin _reagent;
    private readonly InvitePartyPlugin _invite;
    private readonly AcceptPartyPlugin _accept;
    private readonly PartyLink _link = new();
    private readonly ConcurrentQueue<InMsg> _inbox = new();

    private string _host = "95.131.147.28";
    private string _portText = "47231";
    private string _token = DefaultToken;
    private string _role = "follower";
    private string _adminText = "0";
    private string _hkFollow = "F1";
    private string _hkTp = "F2";
    private string _hkSign = "F3";
    private string _hkLoot = "F4";
    private string _hkLife = "F5";
    private string _hkClean = "F6";
    private string _hkStop = "F7";
    private string _status = "Выключен. Старт в боковом меню";
    private string _linkText = "Нет связи";
    private string _self = "";
    private string _followName = "";
    private string _mode = "follow";
    private string[] _members = [];
    private bool _enabled;
    private bool _suppress;
    private bool _haveSnap;
    private bool _snapFollower, _snapTeleport, _snapResurrect, _snapLoot, _snapSigns, _snapClean, _snapReagent, _snapAccept;
    private bool _lootAuto = true;
    private bool _actLeader;
    private bool _actFollower;
    private bool _halt;
    private bool _lootArmed;
    private bool _freshSettings;
    private bool _heldFollow;
    private bool _toolsOn;
    private bool _leaderStopped;
    private bool? _remote;
    private long _tpNext;
    private bool _downFollow, _downTp, _downSign, _downLoot, _downLife, _downClean, _downStop;
    private List<PlayerRow> _players = [];
    private List<GroupRow> _groups = [];

    public AutoFollowerPlugin(
        FollowerPlugin follower, PartyTeleportPlugin teleport, ResurrectPlugin resurrect,
        AutoLootPlugin loot, SignsPlugin signs, InventoryCleanerPlugin clean,
        ReAgentPlugin reagent, InvitePartyPlugin invite, AcceptPartyPlugin accept)
    {
        _follower = follower;
        _teleport = teleport;
        _resurrect = resurrect;
        _loot = loot;
        _signs = signs;
        _clean = clean;
        _reagent = reagent;
        _invite = invite;
        _accept = accept;
        _link.Start(_inbox);
    }

    public string Id => "autofollow";
    public string Title => "AutoFollower";
    public string Summary => "Ведущий шлёт команды своей группе. Следователи выполняют их: бегут за ведущим, подбирают, телепортируются. Ведущий сам эти команды не выполняет.";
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

    public bool SuppressSession { get => _suppress; set => _suppress = value; }
    public string Status { get { lock (_gate) return _status; } }

    public static bool Taken(string text) => TryHotkey(text, out var vk) && Claims(vk);

    public static bool Claims(int vk)
    {
        var keys = _keys;
        for (var i = 0; i < keys.Length; i++)
            if (keys[i] == vk) return true;
        return false;
    }

    public bool? SavedEnabled(string id)
    {
        if (!_haveSnap) return null;
        return id switch
        {
            "follower" => _snapFollower,
            "teleport" => _snapTeleport,
            "resurrect" => _snapResurrect,
            "loot" => _snapLoot,
            "signs" => _snapSigns,
            "clean" => _snapClean,
            "reagent" => _snapReagent,
            "accept" => _snapAccept,
            _ => null,
        };
    }

    public IReadOnlyList<PluginField> Fields
    {
        get
        {
            lock (_gate) return
            [
                new("host", "Сервер", "text", _host),
                new("port", "Порт", "text", _portText),
                new("token", "Ключ", "text", _token),
                new("role", "Роль", "select", _role, "leader=Ведущий|follower=Следователь"),
                new("admin", "Администратор", "select", _adminText, "0=Нет|1=Да"),
                new("hkFollow", "Follower", "text", _hkFollow),
                new("hkTp", "Teleport", "text", _hkTp),
                new("hkSign", "Надписи", "text", _hkSign),
                new("hkLoot", "Автолут", "text", _hkLoot),
                new("hkLife", "Воскрешение", "text", _hkLife),
                new("hkClean", "Очистка сумки", "text", _hkClean),
                new("hkStop", "Стоп", "text", _hkStop),
            ];
        }
    }

    public void SetField(string key, string value)
    {
        var text = (value ?? "").Trim();
        lock (_gate)
        {
            switch (key)
            {
                case "host": _host = text.Length == 0 ? "95.131.147.28" : text; break;
                case "port": _portText = text; break;
                case "token": _token = text.Length == 0 ? DefaultToken : text; break;
                case "role": _role = text.Equals("leader", StringComparison.OrdinalIgnoreCase) ? "leader" : "follower"; break;
                case "admin": _adminText = text is "1" or "true" or "on" ? "1" : "0"; break;
                case "hkFollow": _hkFollow = text; break;
                case "hkTp": _hkTp = text; break;
                case "hkSign": _hkSign = text; break;
                case "hkLoot": _hkLoot = text; break;
                case "hkClean": _hkClean = text; break;
                case "hkLife": _hkLife = text; break;
                case "hkStop": _hkStop = text; break;
            }
        }
    }

    public void SubmitGroups(JsonElement groups, bool clear)
    {
        bool admin;
        lock (_gate) admin = _adminText == "1";
        if (!admin)
        {
            Note("Группы сохраняет администратор");
            return;
        }
        var rows = groups.ValueKind == JsonValueKind.Array
            ? JsonSerializer.Deserialize<List<GroupRow>>(groups.GetRawText(), Json) ?? []
            : [];
        _link.Send(new { op = "groups", groups = rows, clear });
    }

    public void SubmitInvite(string group)
    {
        bool admin;
        lock (_gate) admin = _adminText == "1";
        if (!admin) { Note("Приглашения шлёт администратор"); return; }
        _link.Send(new { op = "invite", group });
    }

    public void SubmitRun(bool on)
    {
        bool admin;
        lock (_gate) admin = _adminText == "1";
        if (!admin) { Note("Удалённый старт доступен администратору"); return; }
        _link.Send(new { op = "run", on });
    }

    public object View()
    {
        lock (_gate) return new
        {
            link = _linkText,
            enabled = _enabled,
            admin = _adminText == "1",
            acting = _actLeader ? "leader" : _actFollower ? "follower" : "",
            follow = _followName,
            members = _members,
            mode = _mode,
            self = _self,
            players = _players.Select(p => new { name = p.Name, role = p.Role, duty = p.Duty, admin = p.Admin, area = p.Area, hash = p.Hash, group = p.Group, leader = p.Leader, members = p.Members, mode = p.Mode }).ToArray(),
            groups = _groups.Select(g => new { id = g.Id, leader = g.Leader, members = g.Members, mode = g.Mode }).ToArray(),
        };
    }

    public bool Handles(int vk) => Claims(vk);

    public void Release() => Disengage();

    public void Tick(Poe2LiveReader live, IReadOnlyList<POE2Radar.Core.Game.Poe2Live.EntityDot> entities, PluginFrame frame)
    {
        var invite = Drain(out var cmds);
        if (_remote is bool remote)
        {
            _remote = null;
            Enabled = remote;
        }

        string host, portText, token, role, adminText;
        string hkFollow, hkTp, hkSign, hkLoot, hkLife, hkClean, hkStop;
        lock (_gate)
        {
            host = _host; portText = _portText; token = _token; role = _role; adminText = _adminText;
            hkFollow = _hkFollow; hkTp = _hkTp; hkSign = _hkSign; hkLoot = _hkLoot;
            hkLife = _hkLife; hkClean = _hkClean; hkStop = _hkStop;
        }
        var port = int.TryParse(portText, out var parsed) ? parsed : 47231;
        var self = (frame.SelfName ?? "").Trim();
        lock (_gate) _self = self;
        var area = frame.AreaInstance != 0 ? live.AreaName(frame.AreaInstance) : "";
        _link.Configure(host, port, token, self, role, adminText == "1", area, frame.AreaHash);

        ResolveRole(self);
        if (_freshSettings)
        {
            _freshSettings = false;
            _halt = false;
        }
        if (invite != null && _actLeader) _invite.Request(invite.Names);
        if (_enabled && _actFollower && !_actLeader)
            foreach (var cmd in cmds) ApplyCmd(cmd.Cmd, cmd.Mode);
        var leaderKeys = _enabled && _actLeader ? Keys(hkFollow, hkTp, hkSign, hkLoot, hkLife, hkClean, hkStop) : [];
        _keys = leaderKeys;

        if (!_enabled)
        {
            _follower.Yield = false;
            Note(self.Length == 0 ? "Жду имя персонажа" : _linkText + ". Выключен. Старт в боковом меню");
            return;
        }

        _reagent.Enabled = true;
        _reagent.Yield = false;
        _accept.Paused = _invite.Busy;
        if (_actFollower && !_toolsOn)
        {
            _teleport.Enabled = true;
            _resurrect.Enabled = true;
            _loot.Enabled = true;
            _signs.Enabled = true;
            _clean.Enabled = true;
            _accept.Enabled = true;
            _toolsOn = true;
        }
        if (_actLeader && !_leaderStopped)
        {
            if (_follower.Enabled) { _follower.Release(); _follower.Enabled = false; }
            _loot.DisarmForce();
            if (_signs.Running) _signs.CancelRun();
            if (_teleport.Busy) _teleport.CancelRun();
            if (_clean.Busy) _clean.CancelStep();
            _leaderStopped = true;
        }
        if (!_actLeader) _leaderStopped = false;

        if (_actLeader && frame.InputEnabled && frame.Focused && frame.InGame)
        {
            if (Edge(hkFollow, ref _downFollow)) _link.Send(new { op = "cmd", cmd = "follow" });
            else if (Edge(hkTp, ref _downTp)) _link.Send(new { op = "cmd", cmd = "teleport" });
            else if (Edge(hkSign, ref _downSign)) _link.Send(new { op = "cmd", cmd = "sign" });
            else if (Edge(hkLoot, ref _downLoot)) _link.Send(new { op = "cmd", cmd = "loot" });
            else if (Edge(hkLife, ref _downLife)) _link.Send(new { op = "cmd", cmd = "resurrect" });
            else if (Edge(hkClean, ref _downClean)) _link.Send(new { op = "cmd", cmd = "clean" });
            else if (Edge(hkStop, ref _downStop)) _link.Send(new { op = "cmd", cmd = "stop" });
        }

        var wantFollow = _actFollower && !_actLeader && !_halt && _followName.Length > 0;
        if (wantFollow)
        {
            _follower.Enabled = true;
            _follower.SetField("name", _followName);
            if (!_heldFollow) _follower.SetField("far", "route");
            _follower.Yield = _loot.HandsBusy || _signs.Running || _clean.Busy || _teleport.Busy || _invite.Busy || _accept.Busy;
            _heldFollow = true;
            if (_mode == "full")
            {
                _loot.Enabled = true;
                _loot.SetRadius(true);
            }
            else if (_mode == "follow_loot" && !_lootArmed)
            {
                _loot.ArmForce();
                _lootArmed = true;
            }
            var leaderHash = HashOf(_followName);
            var now = Environment.TickCount64;
            if (leaderHash != 0 && frame.AreaHash != 0 && leaderHash != frame.AreaHash
                && !_teleport.Busy && now >= _tpNext && frame.InputEnabled && frame.Focused && frame.InGame)
            {
                _teleport.Enabled = true;
                _teleport.RequestStart();
                _tpNext = now + 12000;
            }
        }
        else if (_heldFollow)
        {
            _follower.Yield = false;
            _follower.Release();
            _follower.Enabled = false;
            _heldFollow = false;
        }
        else _follower.Yield = false;

        var line = Line(self);
        if (wantFollow)
        {
            if (!frame.Focused) line += ". Окно PoE2 не в фокусе";
            else if (!frame.InputEnabled) line += ". F8 выключен";
            else
            {
                var tp = _teleport.Status;
                if (tp.Length > 0 && tp != "Off" && !tp.StartsWith("Ready", StringComparison.Ordinal))
                    line += ". " + tp;
            }
        }
        Note(line);
    }

    private InInvite? Drain(out List<InCmd> cmds)
    {
        InInvite? invite = null;
        cmds = [];
        while (_inbox.TryDequeue(out var msg))
        {
            switch (msg)
            {
                case InLink link:
                    lock (_gate) _linkText = link.Text;
                    break;
                case InRoster roster:
                    lock (_gate) _players = roster.Players;
                    break;
                case InGroups groups:
                    lock (_gate) _groups = groups.Groups;
                    _freshSettings = true;
                    break;
                case InRun run:
                    _remote = run.On;
                    break;
                case InInvite next:
                    invite = next;
                    break;
                case InCmd cmd:
                    cmds.Add(cmd);
                    break;
                case InErr err:
                    Note(err.Text switch
                    {
                        "token" => "Неверный ключ сервера",
                        "groups empty" => "Группа не сохранилась: выбери ведущего и хотя бы одного следователя",
                        "admin" => "Это может только администратор",
                        _ => err.Text,
                    });
                    break;
            }
        }
        return invite;
    }

    private void ApplyCmd(string cmd, string mode)
    {
        if (cmd == "stop")
        {
            _halt = true;
            _lootArmed = false;
            _follower.Yield = false;
            _follower.Release();
            _follower.Enabled = false;
            _heldFollow = false;
            _loot.DisarmForce();
            _loot.SetRadius(_lootAuto);
            if (_signs.Running) _signs.CancelRun();
            if (_teleport.Busy) _teleport.CancelRun();
            if (_clean.Busy) _clean.CancelStep();
            Note("Стоп");
            return;
        }
        if (cmd == "follow")
        {
            _halt = false;
            if (mode == "follow_loot") _loot.ArmForce();
            Note(mode == "full" ? "Полный авто" : mode == "follow_loot" ? "Бегу и собираю лут" : "Бегу за ведущим");
            return;
        }
        if (cmd == "loot") { _loot.ArmForce(); Note("Собираю лут"); return; }
        if (cmd == "teleport")
        {
            if (_followName.Length > 0) _follower.SetField("name", _followName);
            _teleport.Enabled = true;
            _teleport.RequestStart();
            Note("Телепорт к " + _followName);
            return;
        }
        if (cmd == "resurrect") { _resurrect.Enabled = true; _resurrect.RequestPress(); Note("Воскрешение"); return; }
        if (cmd == "clean") { _clean.RequestStart(); Note("Очистка сумки"); return; }
        if (cmd == "sign") { _signs.Enabled = true; _signs.RequestPick(); Note("Надпись"); }
    }

    private void ResolveRole(string self)
    {
        List<GroupRow> groups;
        lock (_gate) groups = _groups.ToList();
        _actLeader = false;
        _actFollower = false;
        _followName = "";
        _members = [];
        _mode = "follow";
        if (self.Length == 0) return;
        foreach (var group in groups)
        {
            if (ApplyGroup(self, group.Leader, group.Members, group.Mode)) return;
        }
        List<PlayerRow> players;
        lock (_gate) players = _players.ToList();
        foreach (var player in players)
        {
            if (!NameEq(player.Name, self)) continue;
            if (ApplyGroup(self, player.Leader, player.Members, player.Mode)) return;
        }
    }

    private bool ApplyGroup(string self, string? leader, string[]? members, string? mode)
    {
        leader = (leader ?? "").Trim();
        members ??= [];
        if (leader.Length == 0) return false;
        var inGroup = NameEq(leader, self) || members.Any(member => NameEq(member, self));
        if (!inGroup) return false;
        _followName = leader;
        _members = members;
        _mode = Norm(mode);
        if (NameEq(leader, self)) _actLeader = true;
        else _actFollower = true;
        return true;
    }

    private long HashOf(string name)
    {
        List<PlayerRow> players;
        lock (_gate) players = _players.ToList();
        foreach (var player in players)
            if (NameEq(player.Name, name)) return player.Hash;
        return 0;
    }

    private string Line(string self)
    {
        if (self.Length == 0) return "Жду имя персонажа";
        var party = _followName.Length == 0 ? "" : _followName + (_members.Length == 0 ? "" : ", " + string.Join(", ", _members));
        if (_actLeader)
            return _linkText + ". Ведущий. Группа: " + (party.Length == 0 ? "пуста" : party) + ". Команды только отправляю";
        if (_actFollower)
        {
            var how = _mode == "full" ? "Полный авто" : _mode == "follow_loot" ? "Follower + лут" : "Follower";
            var wait = _halt ? "Стоп" : "бегу за " + _followName;
            return _linkText + ". Следователь. Группа: " + party + ". " + how + ". " + wait;
        }
        return _linkText + ". " + self + " без группы";
    }

    public void Engage()
    {
        if (!_haveSnap)
        {
            _snapFollower = _follower.Enabled;
            _snapTeleport = _teleport.Enabled;
            _snapResurrect = _resurrect.Enabled;
            _snapLoot = _loot.Enabled;
            _snapSigns = _signs.Enabled;
            _snapClean = _clean.Enabled;
            _snapReagent = _reagent.Enabled;
            _snapAccept = _accept.Enabled;
            _lootAuto = _loot.RadiusOn;
            _haveSnap = true;
        }
        _halt = false;
        _reagent.Enabled = true;
        _reagent.Yield = false;
        _enabled = true;
    }

    private void Disengage()
    {
        _halt = true;
        _lootArmed = false;
        _toolsOn = false;
        _leaderStopped = false;
        _heldFollow = false;
        _follower.Yield = false;
        _loot.DisarmForce();
        if (_signs.Running) _signs.CancelRun();
        if (_teleport.Busy) _teleport.CancelRun();
        if (_clean.Busy) _clean.CancelStep();
        if (_invite.Busy) _invite.CancelRun();
        if (_haveSnap)
        {
            _follower.Enabled = _snapFollower;
            _teleport.Enabled = _snapTeleport;
            _resurrect.Enabled = _snapResurrect;
            _loot.Enabled = _snapLoot;
            _loot.SetRadius(_lootAuto);
            _signs.Enabled = _snapSigns;
        _clean.Enabled = _snapClean;
        _reagent.Enabled = _snapReagent;
        _accept.Enabled = _snapAccept;
        _accept.Paused = false;
            _haveSnap = false;
        }
        _enabled = false;
        _keys = [];
        Note("Выключен. Старт в боковом меню");
    }

    private void Note(string status) { lock (_gate) _status = status; }

    private static string Norm(string? mode) => mode is "follow_loot" or "full" ? mode : "follow";

    private static bool NameEq(string? a, string? b) =>
        string.Equals((a ?? "").Trim(), (b ?? "").Trim(), StringComparison.OrdinalIgnoreCase);

    private static int[] Keys(params string[] names)
    {
        var list = new List<int>();
        foreach (var name in names)
            if (TryHotkey(name, out var vk) && !list.Contains(vk)) list.Add(vk);
        return list.ToArray();
    }

    private static bool Edge(string hotkey, ref bool wasDown)
    {
        var down = TryHotkey(hotkey, out var vk) && GameInput.IsDown(vk);
        var edge = down && !wasDown;
        wasDown = down;
        return edge;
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

    private abstract record InMsg;
    private sealed record InLink(string Text) : InMsg;
    private sealed record InRoster(List<PlayerRow> Players) : InMsg;
    private sealed record InGroups(List<GroupRow> Groups) : InMsg;
    private sealed record InCmd(string Cmd, string Mode) : InMsg;
    private sealed record InInvite(List<string> Names) : InMsg;
    private sealed record InRun(bool On) : InMsg;
    private sealed record InErr(string Text) : InMsg;

    private sealed class PlayerRow
    {
        public string Name { get; set; } = "";
        public string Role { get; set; } = "";
        public string Duty { get; set; } = "";
        public string Leader { get; set; } = "";
        public string[] Members { get; set; } = [];
        public string Mode { get; set; } = "";
        public bool Admin { get; set; }
        public string Area { get; set; } = "";
        public long Hash { get; set; }
        public string Group { get; set; } = "";
    }

    private sealed class GroupRow
    {
        public string Id { get; set; } = "";
        public string Leader { get; set; } = "";
        public string[] Members { get; set; } = [];
        public string Mode { get; set; } = "follow";
    }

    private sealed class PartyLink
    {
        private readonly object _write = new();
        private volatile bool _stop;
        private Thread? _thread;
        private string _host = "";
        private int _port;
        private string _token = "";
        private string _name = "";
        private string _role = "follower";
        private bool _admin;
        private string _area = "";
        private long _hash;
        private int _epoch;
        private ConcurrentQueue<string>? _out;
        private ConcurrentQueue<InMsg>? _inbox;

        public void Start(ConcurrentQueue<InMsg> inbox)
        {
            _inbox = inbox;
            _out = new ConcurrentQueue<string>();
            _thread = new Thread(Loop) { IsBackground = true, Name = "AutoFollower" };
            _thread.Start();
        }

        public void Stop() => _stop = true;

        public void Configure(string host, int port, string token, string name, string role, bool admin, string area, long hash)
        {
            var previous = _host;
            var changed = !string.Equals(_host, host, StringComparison.Ordinal) || _port != port || !string.Equals(_token, token, StringComparison.Ordinal);
            _host = host;
            _port = port;
            _token = token;
            _name = name;
            _role = role;
            _admin = admin;
            _area = area ?? "";
            _hash = hash;
            if (previous.Length > 0 && changed) Interlocked.Increment(ref _epoch);
        }

        public void Send(object payload)
        {
            _out?.Enqueue(JsonSerializer.Serialize(payload, Out));
        }

        private void Loop()
        {
            var backoff = 1000;
            var buf = new byte[8192];
            while (!_stop)
            {
                var host = _host;
                var port = _port;
                var name = _name;
                if (name.Length == 0 || host.Length == 0 || port is < 1 or > 65535)
                {
                    Post(new InLink(name.Length == 0 ? "Жду имя персонажа" : "Нет адреса сервера"));
                    Thread.Sleep(400);
                    continue;
                }
                TcpClient? tcp = null;
                try
                {
                    tcp = new TcpClient { NoDelay = true };
                    var connecting = tcp.ConnectAsync(host, port);
                    if (!connecting.Wait(4000))
                    {
                        tcp.Close();
                        try { connecting.Wait(1000); } catch { /* closed while connecting */ }
                        Post(new InLink("Сервер не отвечает"));
                        Sleep(ref backoff);
                        continue;
                    }
                    tcp.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.KeepAlive, true);
                    using var stream = tcp.GetStream();
                    stream.ReadTimeout = 400;
                    backoff = 1000;
                    var epoch = Volatile.Read(ref _epoch);
                    Write(stream, JsonSerializer.Serialize(new { op = "hello", token = _token, name, role = _role, admin = _admin, area = _area, hash = _hash }, Out));
                    Post(new InLink("Подключено"));
                    var acc = new List<byte>(256);
                    var lastRx = Environment.TickCount64;
                    var lastBeat = lastRx;
                    while (!_stop && tcp.Connected && Volatile.Read(ref _epoch) == epoch)
                    {
                        while (_out != null && _out.TryDequeue(out var line))
                            Write(stream, line);
                        var now = Environment.TickCount64;
                        if (now - lastBeat >= 2000)
                        {
                            lastBeat = now;
                            var beatName = _name;
                            if (beatName.Length > 0)
                                Write(stream, JsonSerializer.Serialize(new
                                {
                                    op = "beat",
                                    name = beatName,
                                    role = _role,
                                    admin = _admin,
                                    area = _area,
                                    hash = _hash,
                                }, Out));
                        }
                        int read;
                        try { read = stream.Read(buf, 0, buf.Length); }
                        catch (IOException ex) when (IsTimeout(ex)) { read = -1; }
                        if (read == 0) break;
                        if (read > 0)
                        {
                            lastRx = Environment.TickCount64;
                            for (var i = 0; i < read; i++)
                            {
                                if (buf[i] == (byte)'\n')
                                {
                                    if (acc.Count > 0) Parse(Encoding.UTF8.GetString(acc.ToArray()));
                                    acc.Clear();
                                }
                                else if (buf[i] != (byte)'\r')
                                {
                                    acc.Add(buf[i]);
                                    if (acc.Count > 65536) acc.Clear();
                                }
                            }
                        }
                        if (Environment.TickCount64 - lastRx > 30000) break;
                    }
                }
                catch (Exception ex)
                {
                    Post(new InLink("Связь прервана"));
                    POE2Radar.Input.TraceLog.Write("party " + ex.Message);
                }
                finally
                {
                    try { tcp?.Close(); } catch { /* already closed */ }
                }
                if (!_stop)
                {
                    Post(new InLink("Переподключение"));
                    Sleep(ref backoff);
                }
            }
        }

        private void Parse(string line)
        {
            try
            {
                using var doc = JsonDocument.Parse(line);
                var root = doc.RootElement;
                var op = root.TryGetProperty("op", out var opEl) ? opEl.GetString() : "";
                switch (op)
                {
                    case "roster":
                        var players = root.TryGetProperty("players", out var rows)
                            ? JsonSerializer.Deserialize<List<PlayerRow>>(rows.GetRawText(), Json) ?? []
                            : [];
                        Post(new InRoster(players));
                        break;
                    case "groups":
                        var groups = root.TryGetProperty("groups", out var raw)
                            ? JsonSerializer.Deserialize<List<GroupRow>>(raw.GetRawText(), Json) ?? []
                            : [];
                        Post(new InGroups(groups));
                        break;
                    case "cmd":
                        Post(new InCmd(
                            root.TryGetProperty("cmd", out var cmd) ? cmd.GetString() ?? "" : "",
                            root.TryGetProperty("mode", out var mode) ? mode.GetString() ?? "" : ""));
                        break;
                    case "invite":
                        var names = new List<string>();
                        if (root.TryGetProperty("names", out var list) && list.ValueKind == JsonValueKind.Array)
                            foreach (var item in list.EnumerateArray())
                                if (item.GetString() is { Length: > 0 } text) names.Add(text);
                        Post(new InInvite(names));
                        break;
                    case "run":
                        if (root.TryGetProperty("on", out var on) && on.ValueKind is JsonValueKind.True or JsonValueKind.False)
                            Post(new InRun(on.GetBoolean()));
                        break;
                    case "err":
                        Post(new InErr(root.TryGetProperty("text", out var textEl) ? textEl.GetString() ?? "" : ""));
                        break;
                }
            }
            catch (Exception ex)
            {
                POE2Radar.Input.TraceLog.Write("party json " + ex.Message);
            }
        }

        private void Post(InMsg msg) => _inbox?.Enqueue(msg);

        private void Write(NetworkStream stream, string line)
        {
            var bytes = Encoding.UTF8.GetBytes(line + "\n");
            lock (_write) stream.Write(bytes, 0, bytes.Length);
        }

        private static bool IsTimeout(IOException ex) =>
            ex.InnerException is SocketException socket && socket.SocketErrorCode == SocketError.TimedOut;

        private void Sleep(ref int backoff)
        {
            var wait = backoff;
            var until = Environment.TickCount64 + wait;
            while (!_stop && Environment.TickCount64 < until) Thread.Sleep(50);
            backoff = Math.Min(backoff * 2, 8000);
        }
    }
}
