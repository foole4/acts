using POE2Radar.Core.Game;
using POE2Radar.Overlay.Input;
using POE2Radar.Overlay.Navigation;
using NumVec2 = System.Numerics.Vector2;

namespace POE2Radar.Overlay.Plugins;

/// <summary>
/// Presses the portal key, then clicks the ground label whose text contains "Hideout".
/// AutoMap starts it as one step. A second press of its own hotkey stops it.
/// </summary>
internal sealed class ExitMapPlugin : IRadarPlugin
{
    private const int Idle = 0;
    private const int TapDown = 1;
    private const int WaitLabel = 2;
    private const int Run = 3;
    private const int Hover = 4;
    private const int Down = 5;

    private readonly object _gate = new();
    private readonly FollowChase _chase;
    private string _keyText = "8";
    private string _moveText = "Q";
    private string _radiusText = "20";
    private string _status = "Выключен";
    private List<Poe2Live.GroundLabel> _labels = [];
    private bool _haveScan;
    private bool _enabled;
    private bool _startReq;
    private bool _stepOk;
    private int _phase;
    private long _phaseAt;
    private long _area;
    private nint _el;
    private string _sign = "";
    private bool _mouseDown;
    private bool _ownClick;
    private bool _moveHeld;
    private ushort _moveVk;
    private bool _keyHeld;
    private ushort _keyVk;
    private (int x, int y)[]? _shown;
    private Poe2Live.TerrainData? _terrain;
    private bool _hasWorld;
    private Vector3 _world;
    private NumVec2 _headingAnchor;
    private bool _hasAnchor;

    public ExitMapPlugin(FollowChase chase) => _chase = chase;

    public string Id => "exit";
    public string Title => "ExitMap";
    public string Summary => "Жмёт клавишу портала и кликает надпись Hideout, чтобы вернуться в убежище.";
    public bool Enabled { get => _enabled; set { _enabled = value; if (!value && _phase != Idle) Stop("Выключен"); } }
    public string Status { get { lock (_gate) return _status; } }
    public bool Busy => _phase != Idle || _startReq;
    public bool StepOk => _stepOk;
    public (int x, int y)[]? ShownRoute => _shown is { Length: > 1 } pts ? pts : null;

    public IReadOnlyList<PluginField> Fields
    {
        get
        {
            lock (_gate)
                return
                [
                    new("key", "Клавиша портала", "text", _keyText),
                    new("move", "Клавиша бега", "text", _moveText),
                    new("radius", "Подойти, клеток", "text", _radiusText),
                ];
        }
    }

    public void SetField(string key, string value)
    {
        lock (_gate)
        {
            if (key == "key") _keyText = (value ?? "").Trim();
            else if (key == "move") _moveText = (value ?? "").Trim();
            else if (key == "radius") _radiusText = (value ?? "").Trim();
        }
    }

    public void Ingest(List<Poe2Live.GroundLabel> labels)
    {
        lock (_gate) { _labels = labels; _haveScan = true; }
    }

    public void Prepare(Poe2Live.TerrainData? terrain, Vector3? playerWorld)
    {
        _terrain = terrain;
        _hasWorld = playerWorld is { } w && float.IsFinite(w.X) && float.IsFinite(w.Y) && float.IsFinite(w.Z);
        _world = playerWorld ?? default;
    }

    public bool Handles(int vk) => false;

    public void RequestStart()
    {
        _enabled = true;
        _stepOk = false;
        _startReq = true;
    }

    public void CancelStep()
    {
        _startReq = false;
        if (_phase != Idle) Stop("Остановлено");
    }

    public void Release() => Stop("Выключен");

    public void Tick(Poe2LiveReader live, IReadOnlyList<Poe2Live.EntityDot> entities, PluginFrame frame)
    {
        string keyText, moveText, radiusText;
        lock (_gate) { keyText = _keyText; moveText = _moveText; radiusText = _radiusText; }
        void Set(string status) { lock (_gate) _status = status; }

        if (frame.AreaHash != _area)
        {
            _area = frame.AreaHash;
            lock (_gate) { _labels = []; _haveScan = false; }
            if (_phase != Idle) Stop("Смена зоны");
        }

        if (_startReq && _phase == Idle && _enabled && frame.InputEnabled && frame.Focused && frame.InGame)
        {
            _startReq = false;
            Begin();
        }

        if (!_enabled) { Stop("Выключен"); return; }
        if (_phase == Idle)
        {
            lock (_gate) if (_status is "Выключен" or "Остановлено") _status = "Клавиша " + keyText + " — портал в Hideout";
            return;
        }
        if (!frame.InputEnabled) { Halt(); Set("Пауза (F8)"); return; }
        if (!frame.InGame || !frame.UiReady) { Halt(); Set("Не в зоне"); return; }
        if (!frame.Focused) { Halt(); Set("Окно игры не в фокусе"); return; }
        if (frame.LocalPlayer != 0 && live.PlayerVitals(frame.LocalPlayer) is { HpCur: <= 0 })
        { Halt(); Set("Персонаж мёртв — пауза"); return; }

        var now = Environment.TickCount64;
        if (_phase == TapDown)
        {
            if (!TryKey(keyText, out var vk)) { Stop("Клавиша портала — одна буква или цифра"); return; }
            if (!_keyHeld) { GameInput.KeyDown(vk); _keyHeld = true; _keyVk = vk; _phaseAt = now; }
            if (now - _phaseAt < 80) return;
            GameInput.KeyUp(vk);
            _keyHeld = false;
            _phase = WaitLabel;
            _phaseAt = now;
            Set("Жду надпись Hideout");
            return;
        }
        if (_phase == WaitLabel)
        {
            if (Refresh(live, frame, out _, out _, out _, out _, out _, out _))
            {
                _phase = Run;
                _phaseAt = now;
                return;
            }
            if (now - _phaseAt > 8000) Stop(_haveScan ? "Надпись Hideout не появилась" : "Ищу надписи… время вышло");
            else Set(_haveScan ? "Жду надпись Hideout" : "Ищу надписи…");
            return;
        }
        if (_phase == Run)
        {
            if (!TryKey(moveText, out var moveVk)) { Stop("Клавиша бега — одна буква или цифра"); return; }
            RunTo(live, frame, radiusText, moveVk, Set);
            return;
        }
        Click(live, frame, Set);
    }

    private void Begin()
    {
        Halt();
        _phase = TapDown;
        _phaseAt = 0;
        _el = 0;
        _sign = "";
        _stepOk = false;
        lock (_gate) _status = "Жму клавишу портала";
    }

    private void RunTo(Poe2LiveReader live, PluginFrame frame, string radiusText, ushort moveVk, Action<string> set)
    {
        if (!Refresh(live, frame, out var sx, out var sy, out var gx, out var gy, out var onScreen, out var grounded))
        {
            ReleaseMove();
            _shown = null;
            _chase.SetTarget(false, 0, 0);
            set("Надпись Hideout пропала");
            return;
        }
        var radius = ParseRadius(radiusText);
        var player = frame.PlayerGrid;
        var dist = MathF.Sqrt((gx - player.X) * (gx - player.X) + (gy - player.Y) * (gy - player.Y));
        var arrived = radius <= 0f ? onScreen : grounded && dist <= radius;
        if (arrived)
        {
            ReleaseMove();
            _shown = null;
            _chase.SetTarget(false, 0, 0);
            _phase = Hover;
            _phaseAt = Environment.TickCount64;
            OwnClick(true);
            GameInput.MoveMouse(frame.OriginX + (int)sx, frame.OriginY + (int)sy);
            set("Рядом с Hideout — открываю");
            return;
        }
        _chase.SetTarget(true, gx, gy);
        var pts = _chase.Points;
        _shown = pts.Length > 1 ? pts : null;
        var aim = new NumVec2(gx, gy);
        if (pts.Length > 1)
        {
            var heading = TravelHeading(player);
            if (MoveAim.AimAlong(player, heading, pts, out var along)) aim = along;
        }
        var z = _hasWorld ? _world.Z : 0f;
        MoveAim.Place(frame, aim, player, z, _terrain);
        HoldMove(moveVk);
        set($"Бегу к Hideout — {dist:0} клеток");
    }

    private void Click(Poe2LiveReader live, PluginFrame frame, Action<string> set)
    {
        if (_el != 0 && live.TryUiElementRect(_el, frame.Width, frame.Height, out var x, out var y, out var w, out var h, _sign))
            GameInput.MoveMouse(frame.OriginX + (int)(x + w / 2f), frame.OriginY + (int)(y + h / 2f));
        var now = Environment.TickCount64;
        if (_phase == Hover)
        {
            if (now - _phaseAt < 60) return;
            GameInput.LeftDown();
            _mouseDown = true;
            _phase = Down;
            _phaseAt = now;
            return;
        }
        if (now - _phaseAt < 70) return;
        GameInput.LeftUp();
        _mouseDown = false;
        OwnClick(false);
        Stop("Кликнул портал в Hideout", ok: true);
    }

    private bool Refresh(Poe2LiveReader live, PluginFrame frame, out float sx, out float sy, out int gx, out int gy, out bool onScreen, out bool grounded)
    {
        sx = sy = 0f;
        gx = gy = 0;
        onScreen = grounded = false;
        List<Poe2Live.GroundLabel> labels;
        lock (_gate) labels = _labels;
        var z = _hasWorld ? _world.Z : 0f;
        if (_el != 0 && _sign.Contains("Hideout", StringComparison.OrdinalIgnoreCase)
            && live.TryUiElementRect(_el, frame.Width, frame.Height, out var x, out var y, out var w, out var h, _sign))
        {
            sx = x + w / 2f;
            sy = y + h / 2f;
            onScreen = sx >= 0f && sy >= 0f && sx < frame.Width && sy < frame.Height;
            grounded = MoveAim.ScreenToGrid(frame, sx, sy, z, out gx, out gy);
            return true;
        }
        _el = 0;
        (nint el, string text, float rank) best = default;
        var any = false;
        foreach (var row in labels)
        {
            if (row.Item != 0) continue;
            if (!row.Text.Contains("Hideout", StringComparison.OrdinalIgnoreCase)) continue;
            if (!live.TryUiElementRect(row.El, frame.Width, frame.Height, out var lx, out var ly, out var lw, out var lh, null)) continue;
            if (lw > 500f || lh > 200f) continue;
            var cx = lx + lw / 2f;
            var cy = ly + lh / 2f;
            var labelOn = cx >= 0f && cy >= 0f && cx < frame.Width && cy < frame.Height;
            var labelGround = MoveAim.ScreenToGrid(frame, cx, cy, z, out var lgx, out var lgy);
            if (!labelGround && !labelOn) continue;
            var rank = MathF.Abs(lgx - frame.PlayerGrid.X) + MathF.Abs(lgy - frame.PlayerGrid.Y);
            if (!labelGround) rank += 100000f;
            if (any && rank >= best.rank) continue;
            any = true;
            best = (row.El, row.Text, rank);
        }
        if (!any) return false;
        _el = best.el;
        _sign = best.text ?? "";
        if (!live.TryUiElementRect(_el, frame.Width, frame.Height, out var fx, out var fy, out var fw, out var fh, _sign)) return false;
        sx = fx + fw / 2f;
        sy = fy + fh / 2f;
        onScreen = sx >= 0f && sy >= 0f && sx < frame.Width && sy < frame.Height;
        grounded = MoveAim.ScreenToGrid(frame, sx, sy, z, out gx, out gy);
        return true;
    }

    private NumVec2 TravelHeading(NumVec2 player)
    {
        if (!_hasAnchor) { _headingAnchor = player; _hasAnchor = true; return NumVec2.Zero; }
        var heading = player - _headingAnchor;
        if (heading.LengthSquared() > 16f)
            _headingAnchor = player - NumVec2.Normalize(heading) * 2f;
        return heading;
    }

    private void HoldMove(ushort vk)
    {
        if (!_moveHeld || _moveVk != vk)
        {
            ReleaseMove();
            GameInput.KeyDown(vk);
            _moveHeld = true;
            _moveVk = vk;
        }
    }

    private void ReleaseMove()
    {
        if (!_moveHeld) return;
        GameInput.KeyUp(_moveVk);
        _moveHeld = false;
    }

    private void Halt()
    {
        ReleaseMove();
        if (_keyHeld) { GameInput.KeyUp(_keyVk); _keyHeld = false; }
        if (_mouseDown) { GameInput.LeftUp(); _mouseDown = false; }
        OwnClick(false);
        _shown = null;
        _chase.SetTarget(false, 0, 0);
        _hasAnchor = false;
    }

    private void Stop(string status, bool ok = false)
    {
        Halt();
        _phase = Idle;
        _el = 0;
        if (status.Length > 0)
        {
            _stepOk = ok;
            lock (_gate) _status = status;
        }
    }

    private void OwnClick(bool on)
    {
        if (on) { GameInput.HoldClickThrough = true; _ownClick = true; }
        else if (_ownClick) { GameInput.HoldClickThrough = false; _ownClick = false; }
    }

    private static float ParseRadius(string text)
        => float.TryParse(text, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var n)
            ? Math.Clamp(n, 0f, 200f) : 20f;

    private static bool Edge(string hotkey, ref bool wasDown)
    {
        var down = TryHotkey(hotkey, out var vk) && GameInput.IsDown(vk);
        var edge = down && !wasDown;
        wasDown = down;
        return edge;
    }

    private static bool TryKey(string text, out ushort vk)
    {
        vk = 0;
        if (text.Length != 1) return false;
        var c = char.ToUpperInvariant(text[0]);
        if (c is >= 'A' and <= 'Z' or >= '0' and <= '9') { vk = c; return true; }
        return false;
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
        { vk = 0x70 + n - 1; return true; }
        return false;
    }
}
