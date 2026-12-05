using POE2Radar.Input;

namespace POE2Radar.Overlay.Plugins;

/// <summary>
/// Invites each queued follower through chat: opens chat with the chosen key,
/// types /Invite Name, then presses Enter. One name at a time.
/// </summary>
internal sealed class InvitePartyPlugin : IRadarPlugin
{
    private readonly object _gate = new();
    private readonly Queue<string> _queue = new();
    private string _chat = "enter";
    private string _status = "Ждёт команду";
    private string _name = "";
    private bool _enabled;
    private int _phase;
    private long _phaseAt;

    public string Id => "invite";
    public string Title => "InviteParty";
    public string Summary => "По команде группы открывает чат выбранной клавишей, пишет /Invite и ник следователя и отправляет Enter. Так по очереди для каждого в группе.";
    public bool Enabled { get => _enabled; set => _enabled = value; }
    public string Status { get { lock (_gate) return _status; } }
    public bool Busy => _phase != 0 || Pending > 0;
    private int Pending { get { lock (_gate) return _queue.Count; } }

    public IReadOnlyList<PluginField> Fields
    {
        get
        {
            lock (_gate) return
            [
                new("chat", "Клавиша чата", "select", _chat, "enter=Enter|del=Del|pgup=PgUp|pgdn=PgDn"),
            ];
        }
    }

    public void SetField(string key, string value)
    {
        if (key != "chat") return;
        var text = (value ?? "").Trim().ToLowerInvariant();
        lock (_gate) _chat = text is "del" or "pgup" or "pgdn" ? text : "enter";
    }

    public bool Handles(int vk) => false;

    public void Request(IReadOnlyList<string> names)
    {
        lock (_gate)
        {
            _queue.Clear();
            foreach (var name in names)
            {
                var text = (name ?? "").Trim();
                if (text.Length > 0) _queue.Enqueue(text);
            }
            _phase = 0;
            _name = "";
            _status = _queue.Count == 0 ? "Список приглашений пуст" : "Приглашаю " + _queue.Count;
        }
    }

    public void CancelRun() => Stop("Стоп");

    public void Release() => Stop("Выключен");

    public void Tick(Poe2LiveReader live, IReadOnlyList<POE2Radar.Core.Game.Poe2Live.EntityDot> entities, PluginFrame frame)
    {
        if (_phase == 0 && Pending == 0) return;
        void Set(string status) { lock (_gate) _status = status; }

        if (!frame.InputEnabled) { Stop("Пауза (F8)"); return; }
        if (!frame.Focused) { Set("Жду фокус игры"); return; }
        if (!frame.InGame) { Set("Жду зону"); return; }

        string chat;
        lock (_gate) chat = _chat;
        if (_phase == 0)
        {
            lock (_gate)
            {
                if (_queue.Count == 0) return;
                _name = _queue.Dequeue();
            }
            _phase = 1;
            _phaseAt = Environment.TickCount64;
            Set("Открываю чат для " + _name);
        }

        var waited = Environment.TickCount64 - _phaseAt;
        switch (_phase)
        {
            case 1:
                if (waited < 80) return;
                Keyboard.Tap(ChatVk(chat));
                _phase = 2;
                _phaseAt = Environment.TickCount64;
                return;
            case 2:
                if (waited < 180) return;
                Keyboard.TypeText("/Invite " + _name);
                _phase = 3;
                _phaseAt = Environment.TickCount64;
                Set("Пишу /Invite " + _name);
                return;
            case 3:
                if (waited < 90) return;
                Keyboard.Tap(0x0D);
                _phase = 4;
                _phaseAt = Environment.TickCount64;
                Set("Отправил приглашение " + _name);
                return;
            default:
                if (waited < 400) return;
                _phase = 0;
                if (Pending == 0) Set("Приглашения отправлены");
                return;
        }
    }

    private static int ChatVk(string chat) => chat switch
    {
        "del" => 0x2E,
        "pgup" => 0x21,
        "pgdn" => 0x22,
        _ => 0x0D,
    };

    private void Stop(string status)
    {
        _phase = 0;
        lock (_gate)
        {
            _queue.Clear();
            _name = "";
            if (status.Length > 0) _status = status;
        }
    }
}
