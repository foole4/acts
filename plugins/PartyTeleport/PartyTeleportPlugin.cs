using POE2Radar.Overlay.Input;

namespace POE2Radar.Overlay.Plugins;

/// <summary>
/// Teleports to the character named in <see cref="FollowerPlugin"/>.
/// The click sequence is the Quest plugin's party teleport: aim at that row's teleport button,
/// click it, then click the confirm button. The party list has to be visible.
/// </summary>
internal sealed class PartyTeleportPlugin : IRadarPlugin
{
    private readonly object _gate = new();
    private string _hotkey = "F9";
    private string _status = "Off";
    private string _shownLeader = "—";
    private string _shownArea = "Set the name in Follower";
    private DateTime _nextWatch = DateTime.MinValue;
    private bool _hotDown;
    private bool _active;
    private bool _leftDown;
    private int _stage;
    private int _clicks;
    private long _area;
    private DateTime _stageAt = DateTime.MinValue;
    private DateTime _nextScan = DateTime.MinValue;
    private bool _haveTarget;
    private float _tx, _ty, _tw, _th;

    public string Id => "teleport";
    public string Title => "Teleport";
    public string Summary => "Press the hotkey to teleport to the character named in Follower. The party list must be visible. Runs only while PoE2 is focused and F8 input is on.";
    public bool Enabled { get; set; }
    public string Status { get { lock (_gate) return _status; } }

    public IReadOnlyList<PluginField> Fields
    {
        get
        {
            lock (_gate) return
            [
                new("leader", "Target", "readonly", _shownLeader),
                new("area", "Location", "readonly", _shownArea),
                new("hotkey", "Teleport hotkey", "text", _hotkey),
            ];
        }
    }

    public void SetField(string key, string value)
    {
        if (key == "hotkey")
        {
            lock (_gate) _hotkey = value.Trim();
        }
    }

    public bool Busy => _active;
    private bool _goReq;

    public void RequestStart() => _goReq = true;

    public void CancelRun()
    {
        Lift();
        Cancel();
        Note("Стоп");
    }

    public bool Handles(int vk)
    {
        string hotkey;
        lock (_gate) hotkey = _hotkey;
        return Enabled && TryHotkey(hotkey, out var key) && key == vk;
    }

    public void Release()
    {
        Lift();
        _active = false;
        GameInput.HoldClickThrough = false;
    }

    public void Tick(Poe2LiveReader live, IReadOnlyList<POE2Radar.Core.Game.Poe2Live.EntityDot> entities, PluginFrame frame)
    {
        string hotkey;
        lock (_gate) hotkey = _hotkey;
        var leader = (frame.LeaderName ?? "").Trim();
        lock (_gate) _shownLeader = leader.Length == 0 ? "—" : leader;
        if (!_active) Watch(live, frame, leader);

        if (!Enabled)
        {
            Lift();
            Cancel();
            Note("Off");
            Arm(hotkey);
            return;
        }
        if (!frame.InputEnabled)
        {
            Lift();
            Cancel();
            Note("Paused (F8)");
            Arm(hotkey);
            return;
        }
        if (!frame.Focused)
        {
            Lift();
            Cancel();
            Note("Paused (PoE2 not focused)");
            Arm(hotkey);
            return;
        }
        if (_goReq && !_active)
        {
            _goReq = false;
            Begin(frame, leader);
        }

        var pressed = false;
        if (TryHotkey(hotkey, out var vk))
        {
            var down = GameInput.IsDown(vk);
            pressed = down && !_hotDown && !AutoFollowerPlugin.Taken(hotkey);
            _hotDown = down;
        }
        else if (!_active)
        {
            Lift();
            Note("Hotkey must be F1–F12 or one letter");
            _hotDown = false;
            return;
        }

        if (_active && _stage >= 2 && frame.UiReady && frame.AreaHash != 0 && frame.AreaHash != _area)
        {
            Lift();
            Cancel();
            Note($"Teleported to {leader}");
            return;
        }

        if (pressed && !_active && !Begin(frame, leader))
            return;

        if (!_active)
        {
            Note(ReadyText(leader, frame.SelfName, hotkey));
            return;
        }

        if (!frame.UiReady)
        {
            if (_stage >= 2 && Elapsed() < 4000)
            {
                Note("Zone loading");
                return;
            }
            Lift();
            Cancel();
            Note("Not in a zone");
            return;
        }

        var waited = Elapsed();
        switch (_stage)
        {
            case 0:
                if (!RefreshParty(live, frame, leader))
                {
                    if (waited > 2500) Fail("Teleport button not found — open the party list");
                    else Note($"Looking for {leader}'s teleport button");
                    return;
                }
                POE2Radar.Input.TraceLog.Write($"aim {leader} at {_tx:0},{_ty:0} {_tw:0}x{_th:0}");
                Aim(frame);
                _stage = 1;
                _stageAt = DateTime.UtcNow;
                Note($"Aiming at {leader}");
                return;
            case 1:
                if (waited < 100) return;
                if (RefreshParty(live, frame, leader)) Aim(frame);
                POE2Radar.Input.TraceLog.Write("left down");
                GameInput.LeftDown();
                _leftDown = true;
                _stage = 2;
                _stageAt = DateTime.UtcNow;
                Note($"Clicking {leader}");
                return;
            case 2:
                if (waited < 80) return;
                if (_haveTarget) Aim(frame);
                Lift();
                _clicks++;
                _haveTarget = false;
                _nextScan = DateTime.MinValue;
                _stage = 3;
                _stageAt = DateTime.UtcNow;
                Note($"Clicked teleport ({_clicks})");
                return;
            case 3:
                if (!RefreshConfirm(live, frame))
                {
                    if (waited > 5000)
                    {
                        if (_clicks < 2) Retry();
                        else Fail("Confirm button did not appear");
                    }
                    else Note("Waiting for OK");
                    return;
                }
                Aim(frame);
                _stage = 4;
                _stageAt = DateTime.UtcNow;
                return;
            case 4:
                if (waited < 80) return;
                if (!RefreshConfirm(live, frame))
                {
                    _stage = 3;
                    _stageAt = DateTime.UtcNow;
                    return;
                }
                Aim(frame);
                GameInput.LeftDown();
                _leftDown = true;
                _stage = 5;
                _stageAt = DateTime.UtcNow;
                return;
            case 5:
                if (waited < 80) return;
                if (_haveTarget) Aim(frame);
                Lift();
                _stage = 6;
                _stageAt = DateTime.UtcNow;
                Note("Clicked OK — waiting for the zone");
                return;
            case 6:
                if (waited > 4000)
                {
                    if (_clicks < 2) Retry();
                    else Fail("Still in the same zone");
                }
                return;
            default:
                Fail("Teleport stopped");
                return;
        }
    }

    private bool Begin(PluginFrame frame, string leader)
    {
        if (leader.Length == 0)
        {
            Note("Type the character name in Follower");
            return false;
        }
        if (leader.Equals((frame.SelfName ?? "").Trim(), StringComparison.OrdinalIgnoreCase))
        {
            Note("That name is this character");
            return false;
        }
        if (!frame.UiReady)
        {
            Note("Not in a zone");
            return false;
        }
        _active = true;
        GameInput.HoldClickThrough = true;
        _stage = 0;
        _clicks = 0;
        _area = frame.AreaHash;
        _stageAt = DateTime.UtcNow;
        _nextScan = DateTime.MinValue;
        _haveTarget = false;
        Note($"Teleporting to {leader}");
        return true;
    }

    private bool RefreshParty(Poe2LiveReader live, PluginFrame frame, string leader)
    {
        if (DateTime.UtcNow < _nextScan) return _haveTarget;
        _nextScan = DateTime.UtcNow.AddMilliseconds(120);
        _haveTarget = live.TryPartyTeleportButton(frame.InGameState, leader, frame.Width, frame.Height, out _tx, out _ty, out _tw, out _th, out var zone);
        Remember(zone, _haveTarget);
        return _haveTarget;
    }

    private void Watch(Poe2LiveReader live, PluginFrame frame, string leader)
    {
        if (leader.Length == 0)
        {
            lock (_gate) _shownArea = "Set the name in Follower";
            return;
        }
        if (!frame.UiReady)
        {
            lock (_gate) _shownArea = "Not in a zone";
            return;
        }
        if (DateTime.UtcNow < _nextWatch) return;
        _nextWatch = DateTime.UtcNow.AddMilliseconds(500);
        var button = live.TryPartyTeleportButton(frame.InGameState, leader, frame.Width, frame.Height,
            out _, out _, out _, out _, out var zone);
        Remember(zone, button);
    }

    private void Remember(string zone, bool button)
    {
        lock (_gate)
        {
            if (zone.Length > 0) _shownArea = zone;
            else if (button) _shownArea = "In this zone";
            else _shownArea = "Not on the party list";
        }
    }

    private bool RefreshConfirm(Poe2LiveReader live, PluginFrame frame)
    {
        if (DateTime.UtcNow < _nextScan) return _haveTarget;
        _nextScan = DateTime.UtcNow.AddMilliseconds(120);
        _haveTarget = live.TryTeleportConfirmButton(frame.InGameState, frame.Width, frame.Height, out _tx, out _ty, out _tw, out _th);
        if (_haveTarget)
            POE2Radar.Input.TraceLog.Write($"confirm OK at {_tx:0},{_ty:0} {_tw:0}x{_th:0}");
        return _haveTarget;
    }

    private void Aim(PluginFrame frame)
    {
        var sx = Math.Clamp(_tx + _tw / 2f, 8f, Math.Max(8f, frame.Width - 8f));
        var sy = Math.Clamp(_ty + _th / 2f, 8f, Math.Max(8f, frame.Height - 8f));
        GameInput.MoveMouse(frame.OriginX + (int)sx, frame.OriginY + (int)sy);
    }

    private void Retry()
    {
        Lift();
        _haveTarget = false;
        _nextScan = DateTime.MinValue;
        _stage = 0;
        _stageAt = DateTime.UtcNow;
    }

    private void Fail(string reason)
    {
        Lift();
        Cancel();
        Note(reason);
    }

    private void Cancel()
    {
        _active = false;
        _stage = 0;
        _haveTarget = false;
        GameInput.HoldClickThrough = false;
    }

    private void Lift()
    {
        if (!_leftDown) return;
        GameInput.LeftUp();
        _leftDown = false;
    }

    private double Elapsed() => (DateTime.UtcNow - _stageAt).TotalMilliseconds;

    private void Note(string status) { lock (_gate) _status = status; }

    private void Arm(string hotkey) => _hotDown = TryHotkey(hotkey, out var vk) && GameInput.IsDown(vk);

    private static string ReadyText(string leader, string self, string hotkey)
    {
        if (leader.Length == 0) return "Type the character name in Follower";
        if (leader.Equals((self ?? "").Trim(), StringComparison.OrdinalIgnoreCase)) return "That name is this character";
        return $"Ready — {hotkey} teleports to {leader}";
    }

    private static bool TryHotkey(string text, out int vk)
    {
        vk = 0;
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
