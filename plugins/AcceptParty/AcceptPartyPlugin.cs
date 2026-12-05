using POE2Radar.Overlay.Input;

namespace POE2Radar.Overlay.Plugins;

/// <summary>Clicks the party Accept button once when it appears on screen.</summary>
internal sealed class AcceptPartyPlugin : IRadarPlugin
{
    private readonly object _gate = new();
    private string _status = "Выключен";
    private bool _enabled;
    private bool _leftDown;
    private bool _ownClick;
    private int _phase;
    private long _phaseAt;
    private long _nextScan;
    private long _quietUntil;
    private bool _have;
    private float _x, _y, _w, _h;

    public string Id => "accept";
    public string Title => "AcceptParty";
    public string Summary => "Когда на экране появляется кнопка Accept, наводит курсор и нажимает её. Нужны фокус игры и F8.";
    public bool Enabled { get => _enabled; set => _enabled = value; }
    public string Status { get { lock (_gate) return _status; } }
    public bool Busy => _phase != 0;

    /// <summary>AutoFollower sets this while another plugin owns the cursor.</summary>
    public bool Paused { get; set; }

    public IReadOnlyList<PluginField> Fields => [];
    public void SetField(string key, string value) { }
    public bool Handles(int vk) => false;

    public void Release() => Stop("Выключен");

    public void Tick(Poe2LiveReader live, IReadOnlyList<POE2Radar.Core.Game.Poe2Live.EntityDot> entities, PluginFrame frame)
    {
        void Set(string status) { lock (_gate) _status = status; }
        if (!_enabled) { Stop("Выключен"); return; }
        if (Paused) { Stop("Пауза"); return; }
        if (!frame.InputEnabled) { Stop("Пауза (F8)"); return; }
        if (!frame.Focused) { Stop("Окно игры не в фокусе"); return; }
        if (!frame.UiReady) { Stop("Не в зоне"); return; }

        var now = Environment.TickCount64;
        if (_phase == 0)
        {
            if (now < _quietUntil) { Set("Жду кнопку Accept"); return; }
            if (now < _nextScan) return;
            _nextScan = now + 200;
            _have = live.TryAcceptButton(frame.InGameState, frame.Width, frame.Height, out _x, out _y, out _w, out _h);
            if (!_have) { Set("Жду кнопку Accept"); return; }
            Aim(frame);
            _phase = 1;
            _phaseAt = now;
            Set("Жму Accept");
            return;
        }

        var waited = now - _phaseAt;
        if (_phase == 1)
        {
            if (waited < 60) return;
            if (live.TryAcceptButton(frame.InGameState, frame.Width, frame.Height, out _x, out _y, out _w, out _h))
                Aim(frame);
            Own(true);
            GameInput.LeftDown();
            _leftDown = true;
            _phase = 2;
            _phaseAt = now;
            return;
        }
        if (waited < 70) return;
        Lift();
        Own(false);
        _phase = 0;
        _quietUntil = now + 1500;
        Set("Нажал Accept");
    }

    private void Aim(PluginFrame frame)
    {
        var sx = Math.Clamp(_x + _w / 2f, 8f, Math.Max(8f, frame.Width - 8f));
        var sy = Math.Clamp(_y + _h / 2f, 8f, Math.Max(8f, frame.Height - 8f));
        GameInput.MoveMouse(frame.OriginX + (int)sx, frame.OriginY + (int)sy);
    }

    private void Stop(string status)
    {
        Lift();
        Own(false);
        _phase = 0;
        _have = false;
        lock (_gate) _status = status;
    }

    private void Lift()
    {
        if (!_leftDown) return;
        GameInput.LeftUp();
        _leftDown = false;
    }

    private void Own(bool on)
    {
        if (on) { GameInput.HoldClickThrough = true; _ownClick = true; }
        else if (_ownClick) { GameInput.HoldClickThrough = false; _ownClick = false; }
    }
}
