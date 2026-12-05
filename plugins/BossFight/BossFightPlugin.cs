using POE2Radar.Core.Game;
using POE2Radar.Overlay.Input;
using NumVec2 = System.Numerics.Vector2;

namespace POE2Radar.Overlay.Plugins;

/// <summary>
/// ReAgent keeps pressing the combat rules. This plugin only moves the cursor and the
/// character: away from a nearby danger, back off the boss, or onto the boss when it is safe.
/// While it is dodging it asks ReAgent to release its keys for that frame.
/// </summary>
internal sealed class BossFightPlugin : IRadarPlugin
{
    private readonly object _gate = new();
    private readonly ReAgentPlugin _reagent;
    private string _moveText = "Q";
    private string _keepText = "16";
    private string _dodgeText = "8";
    private string _status = "Выключен";
    private bool _enabled;
    private bool _startReq;
    private bool _active;
    private bool _stepOk;
    private bool _moveHeld;
    private ushort _moveVk;
    private bool _seen;
    private uint _bossId;
    private NumVec2 _death;
    private bool _hasDeath;
    private Poe2Live.TerrainData? _terrain;
    private bool _hasWorld;
    private Vector3 _world;

    public BossFightPlugin(ReAgentPlugin reagent) => _reagent = reagent;

    public string Id => "boss";
    public string Title => "BossFight";
    public string Summary => "Тот же бой, что у ReAgent, плюс шаг в сторону от способностей и от самого босса.";
    public bool Enabled { get => _enabled; set { _enabled = value; if (!value && _active) Stop("Выключен"); } }
    public string Status { get { lock (_gate) return _status; } }
    public bool Busy => _active || _startReq;
    public bool StepOk => _stepOk;
    public bool HasDeath => _hasDeath;
    public NumVec2 DeathGrid => _death;

    public IReadOnlyList<PluginField> Fields
    {
        get
        {
            lock (_gate)
                return
                [
                    new("move", "Клавиша бега", "text", _moveText),
                    new("keep", "Держаться от босса, клеток", "text", _keepText),
                    new("dodge", "Уклонение, клеток", "text", _dodgeText),
                ];
        }
    }

    public void SetField(string key, string value)
    {
        lock (_gate)
        {
            if (key == "move") _moveText = (value ?? "").Trim();
            else if (key == "keep") _keepText = (value ?? "").Trim();
            else if (key == "dodge") _dodgeText = (value ?? "").Trim();
        }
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
        _hasDeath = false;
        _startReq = true;
    }

    public void CancelStep()
    {
        _startReq = false;
        if (_active) Stop("Остановлено");
    }

    public void Release() => Stop("Выключен");

    public void Tick(Poe2LiveReader live, IReadOnlyList<Poe2Live.EntityDot> entities, PluginFrame frame)
    {
        string moveText, keepText, dodgeText;
        lock (_gate) { moveText = _moveText; keepText = _keepText; dodgeText = _dodgeText; }
        void Set(string status) { lock (_gate) _status = status; }

        if (_startReq && !_active && _enabled && frame.InputEnabled && frame.Focused && frame.InGame)
        {
            _startReq = false;
            Begin();
        }

        if (!_enabled) { Stop("Выключен"); return; }
        if (!_active)
        {
            lock (_gate) if (_status is "Выключен" or "Остановлено") _status = "Ждёт шаг боя";
            return;
        }
        if (!frame.InputEnabled) { Halt(); Set("Пауза (F8)"); return; }
        if (!frame.InGame) { Halt(); Set("Не в зоне"); return; }
        if (!frame.Focused) { Halt(); Set("Окно игры не в фокусе"); return; }
        if (frame.LocalPlayer != 0 && live.PlayerVitals(frame.LocalPlayer) is { HpCur: <= 0 })
        { Halt(); Set("Персонаж мёртв — пауза"); return; }
        if (!TryKey(moveText, out var moveVk)) { Stop("Клавиша бега — одна буква или цифра"); return; }

        var player = frame.PlayerGrid;
        var boss = FindBoss(entities, player, out var bossDist);
        if (_seen && boss.Id != _bossId)
        {
            _hasDeath = true;
            Stop("Босс мёртв", ok: true);
            return;
        }
        if (boss.Id == 0)
        {
            ReleaseMove();
            _reagent.Yield = false;
            Set("Жду уникального монстра");
            return;
        }
        _seen = true;
        _bossId = boss.Id;
        _death = boss.Grid;

        var dodge = Parse(dodgeText, 8f);
        var keep = Parse(keepText, 16f);
        var danger = FindDanger(entities, player, boss.Id, dodge, out var dangerDist);
        var z = _hasWorld ? _world.Z : 0f;
        if (danger.Id != 0 && dangerDist < dodge)
        {
            _reagent.Yield = true;
            StepAway(frame, player, danger.Grid, z, moveVk);
            Set($"Уклоняюсь — {dangerDist:0} клеток");
            return;
        }
        if (bossDist < keep)
        {
            _reagent.Yield = true;
            StepAway(frame, player, boss.Grid, z, moveVk);
            Set($"Отхожу от босса — {bossDist:0} клеток");
            return;
        }
        _reagent.Yield = false;
        MoveAim.Place(frame, boss.Grid, player, z, _terrain);
        if (bossDist > keep + 8f)
        {
            if (!_moveHeld || _moveVk != moveVk)
            {
                ReleaseMove();
                GameInput.KeyDown(moveVk);
                _moveHeld = true;
                _moveVk = moveVk;
            }
            Set($"Подхожу к боссу — {bossDist:0} клеток");
            return;
        }
        ReleaseMove();
        Set("Стою в безопасной зоне, ReAgent бьёт");
    }

    private void Begin()
    {
        _active = true;
        _seen = false;
        _bossId = 0;
        _stepOk = false;
        _hasDeath = false;
        lock (_gate) _status = "Ищу уникального босса";
    }

    private static Poe2Live.EntityDot FindBoss(IReadOnlyList<Poe2Live.EntityDot> entities, NumVec2 player, out float dist)
    {
        Poe2Live.EntityDot best = default;
        dist = float.MaxValue;
        foreach (var e in entities)
        {
            if (e.Category != Poe2Live.EntityCategory.Monster || e.Rarity != Poe2Live.Rarity.Unique) continue;
            if (e.IsFriendly || !e.HasLife || e.HpCur <= 0) continue;
            var d = NumVec2.Distance(player, e.Grid);
            if (d >= dist) continue;
            dist = d;
            best = e;
        }
        return best;
    }

    private static Poe2Live.EntityDot FindDanger(IReadOnlyList<Poe2Live.EntityDot> entities, NumVec2 player, uint bossId, float radius, out float dist)
    {
        Poe2Live.EntityDot best = default;
        dist = float.MaxValue;
        foreach (var e in entities)
        {
            if (e.Id == bossId || e.Id == 0) continue;
            var d = NumVec2.Distance(player, e.Grid);
            if (d >= radius || d >= dist) continue;
            var hostile = e.Category == Poe2Live.EntityCategory.Monster && !e.IsFriendly && e.HasLife && e.HpCur > 0;
            if (!hostile && !LooksLikeEffect(e.Metadata)) continue;
            dist = d;
            best = e;
        }
        return best;
    }

    private static bool LooksLikeEffect(string? metadata)
    {
        if (string.IsNullOrEmpty(metadata)) return false;
        return metadata.Contains("GroundEffect", StringComparison.OrdinalIgnoreCase)
            || metadata.Contains("MonsterMod", StringComparison.OrdinalIgnoreCase)
            || metadata.Contains("Daemon", StringComparison.OrdinalIgnoreCase)
            || metadata.Contains("Explosion", StringComparison.OrdinalIgnoreCase)
            || metadata.Contains("Nova", StringComparison.OrdinalIgnoreCase)
            || metadata.Contains("Shockwave", StringComparison.OrdinalIgnoreCase)
            || metadata.Contains("Hazard", StringComparison.OrdinalIgnoreCase)
            || metadata.Contains("Mortar", StringComparison.OrdinalIgnoreCase);
    }

    private void StepAway(PluginFrame frame, NumVec2 player, NumVec2 from, float z, ushort moveVk)
    {
        var away = player - from;
        if (away.LengthSquared() < 0.25f) away = new NumVec2(8f, 0f);
        else away = NumVec2.Normalize(away) * 14f;
        MoveAim.Place(frame, player + away, player, z, _terrain);
        if (!_moveHeld || _moveVk != moveVk)
        {
            ReleaseMove();
            GameInput.KeyDown(moveVk);
            _moveHeld = true;
            _moveVk = moveVk;
        }
    }

    private void Halt() => ReleaseMove();

    private void ReleaseMove()
    {
        if (!_moveHeld) return;
        GameInput.KeyUp(_moveVk);
        _moveHeld = false;
    }

    private void Stop(string status, bool ok = false)
    {
        Halt();
        _active = false;
        _reagent.Yield = false;
        if (status.Length > 0)
        {
            _stepOk = ok;
            lock (_gate) _status = status;
        }
    }

    private static float Parse(string text, float fallback)
        => float.TryParse(text, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var n)
            ? Math.Clamp(n, 2f, 80f) : fallback;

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
