using POE2Radar.Overlay.Input;

namespace POE2Radar.Overlay.Plugins;

/// <summary>
/// Clicks the death-screen button the way Quest resurrected: Checkpoint while attempts remain,
/// Hideout when the line says 0. Either as soon as life hits zero, or when the hotkey is pressed.
/// </summary>
internal sealed class ResurrectPlugin : IRadarPlugin
{
    private readonly object _gate = new();
    private string _mode = "auto";
    private string _hotkey = "F5";
    private string _status = "Off";
    private bool _enabled;
    private bool _hotDown;
    private bool _active;
    private bool _leftDown;
    private bool _mouse;
    private int _stage;
    private int _clicks;
    private DateTime _stageAt = DateTime.MinValue;
    private DateTime _nextScan = DateTime.MinValue;
    private DateTime _nextTry = DateTime.MinValue;
    private bool _have;
    private int _attempts = -1;
    private string _action = "";
    private float _x, _y, _w, _h;

    public string Id => "resurrect";
    public string Title => "Воскрешение";
    public string Summary => "При смерти жмёт Resurrect at Checkpoint, пока попытки есть. На нуле попыток кнопка становится Resurrect in Hideout — жмётся она. Автоматически, когда жизнь кончилась, или только по хоткею. Нужны фокус игры и F8.";
    public bool Enabled { get => _enabled; set => _enabled = value; }
    public string Status { get { lock (_gate) return _status; } }

    public IReadOnlyList<PluginField> Fields
    {
        get
        {
            lock (_gate) return
            [
                new("mode", "Когда жать", "select", _mode, "auto=Автоматически|hotkey=По хоткею"),
                new("hotkey", "Хоткей", "text", _hotkey),
            ];
        }
    }

    public void SetField(string key, string value)
    {
        lock (_gate)
        {
            if (key == "mode") _mode = value.Equals("hotkey", StringComparison.OrdinalIgnoreCase) ? "hotkey" : "auto";
            else if (key == "hotkey") _hotkey = value.Trim();
        }
    }

    public bool Busy => _active;
    private bool _pressReq;

    public void RequestPress() => _pressReq = true;

    public bool Handles(int vk)
    {
        string mode, hotkey;
        lock (_gate) { mode = _mode; hotkey = _hotkey; }
        return _enabled && mode == "hotkey" && TryHotkey(hotkey, out var key) && key == vk;
    }

    public void Release() => Stop(lift: true);

    public void Tick(Poe2LiveReader live, IReadOnlyList<POE2Radar.Core.Game.Poe2Live.EntityDot> entities, PluginFrame frame)
    {
        string mode, hotkey;
        lock (_gate) { mode = _mode; hotkey = _hotkey; }
        var auto = mode != "hotkey";
        var dead = false;
        if (frame.LocalPlayer != 0)
        {
            var life = live.PlayerVitals(frame.LocalPlayer);
            dead = life is { } v && v.HpCur <= 0;
        }

        if (!_enabled)
        {
            Stop(lift: true);
            Note("Выключен");
            Arm(hotkey);
            return;
        }
        if (!frame.InputEnabled)
        {
            Stop(lift: true);
            Note(dead ? "Смерть, но F8 выключен" : "Пауза (F8)");
            Arm(hotkey);
            return;
        }
        if (!frame.Focused)
        {
            Stop(lift: true);
            Note(dead ? "Смерть. Кликни в окно игры — тогда нажму кнопку" : "Пауза (игра не в фокусе)");
            Arm(hotkey);
            return;
        }

        if (_pressReq && !_active)
        {
            _pressReq = false;
            if (_enabled && frame.InputEnabled && frame.Focused)
            {
                Begin();
                return;
            }
        }

        var pressed = false;
        if (!auto)
        {
            if (!TryHotkey(hotkey, out var vk))
            {
                Stop(lift: true);
                Note("Хоткей: F1–F12 или одна буква");
                _hotDown = false;
                return;
            }
            var down = GameInput.IsDown(vk);
            pressed = down && !_hotDown && !AutoFollowerPlugin.Taken(hotkey);
            _hotDown = down;
        }
        else Arm(hotkey);

        if (_active)
        {
            Advance(live, frame, dead, auto);
            return;
        }

        if (auto && dead && DateTime.UtcNow >= _nextTry)
        {
            Begin();
            return;
        }
        if (!auto && pressed)
        {
            Begin();
            return;
        }

        if (!dead)
        {
            _clicks = 0;
            Note(auto ? "Жив. При смерти нажму сам" : $"Жив. {hotkey} — воскресить");
        }
        else Note("Смерть. Жду паузу перед следующим кликом");
    }

    private void Advance(Poe2LiveReader live, PluginFrame frame, bool dead, bool auto)
    {
        var waited = (DateTime.UtcNow - _stageAt).TotalMilliseconds;
        switch (_stage)
        {
            case 0:
                if (!Refresh(live, frame))
                {
                    if (waited > 2500) Finish(dead ? "Окно смерти не найдено" : "Окна смерти нет", retry: dead && auto);
                    else Note("Ищу кнопку воскрешения");
                    return;
                }
                Aim(frame);
                _stage = 1;
                _stageAt = DateTime.UtcNow;
                Note(ClickText());
                return;
            case 1:
                if (waited < 60) return;
                if (Refresh(live, frame)) Aim(frame);
                GameInput.LeftDown();
                _leftDown = true;
                _stage = 2;
                _stageAt = DateTime.UtcNow;
                return;
            case 2:
                if (waited < 70) return;
                if (_have) Aim(frame);
                Lift();
                _clicks++;
                _stage = 3;
                _stageAt = DateTime.UtcNow;
                POE2Radar.Input.TraceLog.Write($"resurrect {_action} attempts={_attempts} at {_x:0},{_y:0}");
                Note("Кликнул. " + ClickText());
                return;
            default:
                if (waited < 700) return;
                Stop(lift: true);
                if (auto && dead && _clicks < 4)
                {
                    _nextTry = DateTime.UtcNow.AddMilliseconds(900);
                    Note("Всё ещё смерть. Повторю клик");
                }
                else
                {
                    _nextTry = DateTime.UtcNow.AddMilliseconds(1600);
                    Note(dead ? "Клики кончились, окно ещё на экране" : "Готово");
                }
                return;
        }
    }

    private bool Refresh(Poe2LiveReader live, PluginFrame frame)
    {
        if (DateTime.UtcNow < _nextScan) return _have && _action.Length > 0;
        _nextScan = DateTime.UtcNow.AddMilliseconds(140);
        var screen = default(POE2Radar.Core.Game.Poe2Live.DeathScreen);
        _have = frame.UiReady && live.TryDeathResurrect(frame.InGameState, frame.Width, frame.Height, out screen);
        if (!_have) return false;
        _attempts = screen.Attempts;
        _action = screen.Action ?? "";
        _x = screen.X;
        _y = screen.Y;
        _w = screen.W;
        _h = screen.H;
        return _action.Length > 0 && _w >= 8f && _h >= 8f;
    }

    private void Begin()
    {
        _active = true;
        _mouse = true;
        GameInput.HoldClickThrough = true;
        _stage = 0;
        _have = false;
        _action = "";
        _nextScan = DateTime.MinValue;
        _stageAt = DateTime.UtcNow;
        Note("Смерть. Ищу окно");
    }

    private void Finish(string status, bool retry)
    {
        Stop(lift: true);
        _nextTry = DateTime.UtcNow.AddMilliseconds(retry ? 900 : 1600);
        Note(status);
    }

    private void Stop(bool lift)
    {
        if (lift) Lift();
        _active = false;
        _stage = 0;
        _have = false;
        if (_mouse)
        {
            _mouse = false;
            GameInput.HoldClickThrough = false;
        }
    }

    private void Aim(PluginFrame frame)
    {
        var sx = Math.Clamp(_x + _w / 2f, 8f, Math.Max(8f, frame.Width - 8f));
        var sy = Math.Clamp(_y + _h / 2f, 8f, Math.Max(8f, frame.Height - 8f));
        GameInput.MoveMouse(frame.OriginX + (int)sx, frame.OriginY + (int)sy);
    }

    private void Lift()
    {
        if (!_leftDown) return;
        GameInput.LeftUp();
        _leftDown = false;
    }

    private string ClickText()
    {
        var tries = _attempts < 0 ? "попытки не прочитаны" : _attempts == 0 ? "0 попыток" : $"{_attempts} попыток";
        var button = _action switch
        {
            "checkpoint" => "Resurrect at Checkpoint",
            "hideout" => "Resurrect in Hideout",
            "town" => "Resurrect in Town",
            "resurrect" => "кнопку воскрешения",
            _ => "кнопку",
        };
        return $"{tries}. {button}";
    }

    private void Note(string status) { lock (_gate) _status = status; }

    private void Arm(string hotkey) => _hotDown = TryHotkey(hotkey, out var vk) && GameInput.IsDown(vk);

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
}
