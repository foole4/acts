namespace POE2Radar.Core.Game;

public sealed partial class Poe2Live
{
    /// <summary>One status effect on the local player. <see cref="SecondsLeft"/> is negative when the timer was not found.</summary>
    public readonly record struct BuffView(string Name, float SecondsLeft, int Charges);

    /// <summary>A skill currently on the actor. The name is the internal id (for example DetonateDead).</summary>
    public readonly record struct SkillView(string Name);

    /// <summary>Player buffs and skills. Field offsets inside Buffs/Actor drift, so the vector is located by shape and kept once a real name is read.</summary>
    public sealed class CombatRead
    {
        public List<BuffView> Buffs { get; } = new();
        public List<SkillView> Skills { get; } = new();
        public bool BuffsReady { get; set; }
        public string Note { get; set; } = "";
    }

    private nint _combatPlayer = -1;
    private nint _buffComp, _actorComp;
    private Layout _buffLayout, _skillLayout;
    private Layout _buffBest, _skillBest;
    private int _buffBestScore, _skillBestScore;
    private int _buffCursor = 0x20, _skillCursor = 0x20;
    private long _buffScanAt, _skillScanAt;
    private int _buffMiss, _skillMiss;
    private readonly byte[] _combatBuf = new byte[0x600];

    private struct Layout
    {
        public bool Locked;
        public int Offset;
        public int Stride;
        public bool Indirect;
        public int Mode;
    }

    public CombatRead ReadCombat(nint localPlayer)
    {
        var read = new CombatRead();
        if (localPlayer == 0) { read.Note = "No player"; return read; }
        if (localPlayer != _combatPlayer)
        {
            _combatPlayer = localPlayer;
            _buffComp = _actorComp = 0;
            _buffLayout = _skillLayout = _buffBest = _skillBest = default;
            _buffBestScore = _skillBestScore = 0;
            _buffCursor = _skillCursor = 0x20;
            _buffMiss = _skillMiss = 0;
        }

        if (_buffComp == 0) _buffComp = ResolveComponent(localPlayer, "Buffs");
        if (_actorComp == 0) _actorComp = ResolveComponent(localPlayer, "Actor");

        var now = Environment.TickCount64;
        if (_buffComp == 0) read.Note = "Buffs component not found";
        else FillBuffs(read, now);
        if (_actorComp == 0) read.Note = string.IsNullOrEmpty(read.Note) ? "Actor component not found" : read.Note + "; no Actor";
        else FillSkills(read, now);
        if (string.IsNullOrEmpty(read.Note)) read.Note = "ok";
        return read;
    }

    private void FillBuffs(CombatRead read, long now)
    {
        if (!_buffLayout.Locked && now - _buffScanAt > 200)
        {
            _buffScanAt = now;
            if (StepLock(_buffComp, 0x280, skill: false, ref _buffCursor, ref _buffBest, ref _buffBestScore))
                _buffLayout = _buffBest;
        }
        if (!_buffLayout.Locked)
        {
            if (string.IsNullOrEmpty(read.Note)) read.Note = "Buff layout not found yet";
            return;
        }
        var n = ReadNamed(_buffComp, _buffLayout, skill: false, out var names);
        if (n < 0) return;
        if (n > 0 && names.Count == 0)
        {
            if (++_buffMiss >= 3) { _buffLayout = _buffBest = default; _buffBestScore = 0; _buffCursor = 0x20; _buffMiss = 0; }
            return;
        }
        _buffMiss = 0;
        foreach (var (name, obj) in names)
        {
            var (left, charges) = BuffTiming(obj);
            read.Buffs.Add(new BuffView(name, left, charges));
        }
        read.Buffs.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
        read.BuffsReady = true;
    }

    private void FillSkills(CombatRead read, long now)
    {
        if (!_skillLayout.Locked && now - _skillScanAt > 200)
        {
            _skillScanAt = now;
            if (StepLock(_actorComp, 0x600, skill: true, ref _skillCursor, ref _skillBest, ref _skillBestScore))
                _skillLayout = _skillBest;
        }
        if (!_skillLayout.Locked)
        {
            read.Note = string.IsNullOrEmpty(read.Note) ? "Skill layout not found yet" : read.Note + "; skills not found yet";
            return;
        }
        var n = ReadNamed(_actorComp, _skillLayout, skill: true, out var names);
        if (n > 0 && names.Count == 0)
        {
            if (++_skillMiss >= 3) { _skillLayout = _skillBest = default; _skillBestScore = 0; _skillCursor = 0x20; _skillMiss = 0; }
            return;
        }
        _skillMiss = 0;
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (name, _) in names)
            if (seen.Add(name)) read.Skills.Add(new SkillView(name));
        read.Skills.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Score a few vector slots per call so the render thread is not stalled by a full component walk. Locks after one complete pass if any slot yielded a real name.</summary>
    private bool StepLock(nint comp, int window, bool skill, ref int cursor, ref Layout best, ref int bestScore)
    {
        var span = Math.Min(window, _combatBuf.Length);
        var got = _reader.TryReadBytes(comp, _combatBuf.AsSpan(0, span));
        if (got < 0x40) return false;
        if (cursor < 0x20 || cursor + 24 > got) cursor = 0x20;
        var steps = 0;
        var wrapped = false;
        while (steps < 4 && !wrapped)
        {
            var off = cursor;
            cursor += 8;
            steps++;
            if (cursor + 24 > got) { cursor = 0x20; wrapped = true; }
            if (off + 24 > got) break;
            var first = User(BitConverter.ToUInt64(_combatBuf, off));
            var last = User(BitConverter.ToUInt64(_combatBuf, off + 8));
            var end = User(BitConverter.ToUInt64(_combatBuf, off + 16));
            if (first == 0 || last == 0 || end == 0 || (ulong)last < (ulong)first || (ulong)end < (ulong)last) continue;
            var bytes = (long)last - first;
            if (bytes <= 0 || bytes > 0x2000) continue;
            Consider(first, bytes, off, stride: 8, indirect: true, skill, ref bestScore, ref best);
            if (!skill)
            {
                Consider(first, bytes, off, 0x38, false, skill, ref bestScore, ref best);
                Consider(first, bytes, off, 0x48, false, skill, ref bestScore, ref best);
                Consider(first, bytes, off, 0x50, false, skill, ref bestScore, ref best);
            }
        }
        if (!wrapped || bestScore <= 0) return false;
        best.Locked = true;
        return true;
    }

    private void Consider(nint first, long bytes, int off, int stride, bool indirect, bool skill, ref int bestScore, ref Layout best)
    {
        if (stride <= 0 || bytes % stride != 0) return;
        var count = (int)(bytes / stride);
        if (count is < 1 or > 40) return;
        var score = Score(first, count, stride, indirect, skill, out var mode);
        if (score > bestScore)
        {
            bestScore = score;
            best = new Layout { Offset = off, Stride = stride, Indirect = indirect, Mode = mode };
        }
    }

    private int Score(nint first, int count, int stride, bool indirect, bool skill, out int mode)
    {
        mode = 0;
        var sample = Math.Min(count, 12);
        var best = 0;
        var modes = skill ? SkillModes : BuffModes;
        for (var m = 0; m < modes; m++)
        {
            var hits = 0;
            for (var i = 0; i < sample; i++)
            {
                var obj = Element(first, stride, indirect, i);
                if (obj == 0) continue;
                if (GoodName(NameAt(obj, m, skill), skill)) hits++;
            }
            if (hits > best) { best = hits; mode = m; }
        }
        if (best == 0) return 0;
        if (sample >= 3 && best * 2 < sample) return 0;
        return best * 100 - (skill ? 0 : stride);
    }

    private int ReadNamed(nint comp, Layout lay, bool skill, out List<(string Name, nint Obj)> names)
    {
        names = new List<(string, nint)>();
        var first = Ptr(comp + lay.Offset);
        var last = Ptr(comp + lay.Offset + 8);
        if (first == 0 || last == 0 || (ulong)last < (ulong)first) return 0;
        var bytes = (long)last - first;
        if (lay.Stride <= 0 || bytes % lay.Stride != 0) return 0;
        var count = (int)(bytes / lay.Stride);
        if (count is < 0 or > 40) return -1;
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < count; i++)
        {
            var obj = Element(first, lay.Stride, lay.Indirect, i);
            if (obj == 0) continue;
            var name = NameAt(obj, lay.Mode, skill);
            if (!GoodName(name, skill) || !seen.Add(name)) continue;
            names.Add((name, obj));
        }
        return count;
    }

    private nint Element(nint first, int stride, bool indirect, int index)
    {
        var slot = first + (nint)(index * stride);
        return indirect ? Ptr(slot) : slot;
    }

    private string NameAt(nint obj, int mode, bool skill)
    {
        if (obj == 0 || mode < 0) return "";
        var specs = skill ? SkillNameSpecs : BuffNameSpecs;
        if (mode >= specs.Length) return "";
        var spec = specs[mode];
        var cur = obj;
        if (spec.OffA >= 0)
        {
            cur = Ptr(cur + spec.OffA);
            if (cur == 0) return "";
        }
        if (spec.OffB >= 0)
        {
            cur = Ptr(cur + spec.OffB);
            if (cur == 0) return "";
        }
        if (spec.Std)
        {
            var w = ReadStdWString(cur);
            if (IsIdent(w) && !Denied.Contains(w)) return w;
        }
        var u16 = _reader.ReadStringUtf16(cur, 64);
        if (IsIdent(u16)) return u16;
        var u8 = _reader.ReadStringUtf8(cur, 64);
        return IsIdent(u8) ? u8 : "";
    }

    private (float Left, int Charges) BuffTiming(nint obj)
    {
        if (_reader.TryReadBytes(obj, _combatBuf.AsSpan(0, 0x60)) < 0x60) return (-1f, 0);
        float left = -1f;
        for (var i = 0; i + 8 <= 0x60; i += 4)
        {
            var a = BitConverter.ToSingle(_combatBuf, i);
            var b = BitConverter.ToSingle(_combatBuf, i + 4);
            if (a is >= 0f and <= 600f && b is > 0f and <= 600f && a <= b + 0.05f) { left = a; break; }
            if (b is >= 0f and <= 600f && a is > 0f and <= 600f && b <= a + 0.05f) { left = b; break; }
        }
        var charges = 0;
        for (var i = 0; i + 4 <= 0x60; i += 4)
        {
            var n = BitConverter.ToInt32(_combatBuf, i);
            if (n is >= 1 and <= 50) { charges = n; break; }
        }
        return (left, charges);
    }

    private static bool GoodName(string name, bool skill)
    {
        if (!IsIdent(name)) return false;
        if (Denied.Contains(name)) return false;
        if (!skill && name.Contains("Player", StringComparison.Ordinal)) return false;
        return true;
    }

    private static bool IsIdent(string s)
    {
        if (string.IsNullOrEmpty(s) || s.Length is < 3 or > 48) return false;
        if (s[0] is < 'A' or > 'Z' and < 'a' or > 'z') return false;
        foreach (var c in s)
            if (c is not ((>= 'A' and <= 'Z') or (>= 'a' and <= 'z') or (>= '0' and <= '9') or '_')) return false;
        return true;
    }

    private static nint User(ulong u) => u is < 0x10000 or > 0x7FFFFFFFFFFF ? 0 : (nint)u;

    private readonly record struct NameSpec(int OffA, int OffB, bool Std);

    // OffA/OffB < 0 means "do not dereference". Std also tries a std::wstring at the final address.
    private static readonly NameSpec[] BuffNameSpecs =
    [
        new(-1, -1, true),
        new(0, -1, true), new(8, -1, true), new(0x10, -1, true), new(0x18, -1, false),
        new(0, 0, true), new(8, 0, true), new(0x10, 0, true), new(0x08, 0x08, false),
    ];

    private static readonly NameSpec[] SkillNameSpecs =
    [
        new(0x10, 0, true), new(0x10, 8, true), new(0x18, 0, true), new(0x20, 0, true),
        new(0x28, 0, true), new(0x08, 0, true), new(0, 0, true), new(0x14, 0, false),
        new(0x10, 0x10, true), new(0x18, 8, true), new(0x20, 8, false), new(8, -1, true),
        new(0x10, -1, true), new(-1, -1, true),
    ];

    private static int BuffModes => BuffNameSpecs.Length;
    private static int SkillModes => SkillNameSpecs.Length;

    private static readonly HashSet<string> Denied = new(StringComparer.OrdinalIgnoreCase)
    {
        "Life", "Actor", "Render", "Positioned", "Buffs", "Stats", "Player", "Monster",
        "Targetable", "Animated", "Base", "Mods", "ObjectMagicProperties", "Pathfinding",
        "MinimapIcon", "StateMachine", "Chest", "WorldItem", "BaseEvents", "Functions",
        "DiesAfterTime", "NPC", "Transitionable", "AreaTransition", "Inventories",
    };
}
