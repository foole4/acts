using POE2Radar.Core.Game;

namespace POE2Radar.Overlay.Plugins;

/// <summary>
/// A practical slice of a Path of Exile 2 <c>.filter</c>. Show/Hide blocks are walked in order and the
/// first match wins. Conditions we can read from a dropped item — base name, class (from the metadata
/// path), rarity, identified, stack size — are enforced. Conditions the memory read does not carry
/// (sockets, explicit mods, item level, …) are ignored, so a block still matches on the parts we know.
/// A block that had only those unread conditions is skipped, so it does not become "match everything".
/// </summary>
internal sealed class LootFilter
{
    public readonly record struct Query(string BaseName, string Metadata, string? Art, string Label,
        Poe2Live.Rarity Rarity, bool Identified, int Stack);

    private sealed class Block
    {
        public bool Show;
        public bool OnlyUnknown;
        public List<Cond> Conds = [];
    }

    private readonly record struct Cond(string Key, string Op, string[] Args);

    private readonly List<Block> _blocks;

    private LootFilter(List<Block> blocks) => _blocks = blocks;

    public static LootFilter Parse(string text)
    {
        var blocks = new List<Block>();
        Block? cur = null;
        var unknown = false;
        foreach (var raw in text.Split('\n'))
        {
            var line = StripComment(raw).Trim();
            if (line.Length == 0) continue;
            var head = FirstWord(line);
            if (head.Equals("Show", StringComparison.OrdinalIgnoreCase)
                || head.Equals("Hide", StringComparison.OrdinalIgnoreCase)
                || head.Equals("Continue", StringComparison.OrdinalIgnoreCase))
            {
                Push(blocks, cur, unknown);
                cur = head.Equals("Continue", StringComparison.OrdinalIgnoreCase) ? null
                    : new Block { Show = head.Equals("Show", StringComparison.OrdinalIgnoreCase) };
                unknown = false;
                continue;
            }
            if (cur == null || IsVisual(head)) continue;
            if (!IsKnown(head)) { unknown = true; continue; }
            var (op, args) = ParseArgs(line[head.Length..]);
            cur.Conds.Add(new Cond(head, op, args));
        }
        Push(blocks, cur, unknown);
        return new LootFilter(blocks);
    }

    public bool Allows(Query q)
    {
        foreach (var b in _blocks)
        {
            if (b.OnlyUnknown) continue;
            if (!Matches(b, q)) continue;
            return b.Show;
        }
        return false;
    }

    private static void Push(List<Block> blocks, Block? cur, bool unknown)
    {
        if (cur == null) return;
        cur.OnlyUnknown = unknown && cur.Conds.Count == 0;
        blocks.Add(cur);
    }

    private static bool Matches(Block b, Query q)
    {
        foreach (var c in b.Conds)
            if (!CondOk(c, q)) return false;
        return true;
    }

    private static bool CondOk(Cond c, Query q)
    {
        switch (c.Key.ToLowerInvariant())
        {
            case "basetype":
                return c.Args.Any(a => EqualsAny(a, q.BaseName) || EqualsAny(a, q.Label) || EqualsAny(a, q.Art));
            case "class":
                return c.Args.Any(a => ClassIs(q.Metadata, q.BaseName, a));
            case "rarity":
                var name = q.Rarity switch
                {
                    Poe2Live.Rarity.Normal => "Normal",
                    Poe2Live.Rarity.Magic => "Magic",
                    Poe2Live.Rarity.Rare => "Rare",
                    Poe2Live.Rarity.Unique => "Unique",
                    _ => "",
                };
                return name.Length > 0 && c.Args.Any(a => a.Equals(name, StringComparison.OrdinalIgnoreCase));
            case "identified":
                var want = c.Args.Length > 0 && c.Args[0].Equals("True", StringComparison.OrdinalIgnoreCase);
                return q.Identified == want;
            case "stacksize":
                return Cmp(q.Stack, c.Op, c.Args.Length > 0 && int.TryParse(c.Args[0], out var n) ? n : 0);
            default:
                return true;
        }
    }

    private static bool Cmp(int value, string op, int rhs) => op switch
    {
        ">" => value > rhs,
        ">=" => value >= rhs,
        "<" => value < rhs,
        "<=" => value <= rhs,
        _ => value == rhs,
    };

    private static bool EqualsAny(string rule, string? have)
        => have != null && (have.Equals(rule, StringComparison.OrdinalIgnoreCase)
            || have.Contains(rule, StringComparison.OrdinalIgnoreCase)
            || rule.Contains(have, StringComparison.OrdinalIgnoreCase));

    private static bool ClassIs(string metadata, string? baseName, string wanted)
    {
        if (metadata.Contains(wanted.Replace(" ", ""), StringComparison.OrdinalIgnoreCase)) return true;
        foreach (var c in ClassesOf(metadata, baseName))
            if (c.Equals(wanted, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    private static IEnumerable<string> ClassesOf(string metadata, string? baseName)
    {
        var p = metadata.Replace('\\', '/');
        if (p.Contains("/Currency/", StringComparison.Ordinal)) { yield return "Stackable Currency"; yield return "Currency"; }
        if (p.Contains("/Amulets/", StringComparison.Ordinal)) yield return "Amulets";
        if (p.Contains("/Rings/", StringComparison.Ordinal)) yield return "Rings";
        if (p.Contains("/Belts/", StringComparison.Ordinal)) yield return "Belts";
        if (p.Contains("/Jewels/", StringComparison.Ordinal)) yield return "Jewels";
        if (p.Contains("/Gems/", StringComparison.Ordinal)) yield return "Skill Gems";
        if (p.Contains("/Flasks/", StringComparison.Ordinal) || (baseName?.Contains("Flask", StringComparison.OrdinalIgnoreCase) ?? false))
        {
            if (baseName?.Contains("Mana", StringComparison.OrdinalIgnoreCase) == true) yield return "Mana Flasks";
            else yield return "Life Flasks";
        }
        if (p.Contains("Waystone", StringComparison.Ordinal) || p.Contains("/Maps/", StringComparison.Ordinal)) yield return "Waystones";
        if (p.Contains("/BodyArmours/", StringComparison.Ordinal)) yield return "Body Armours";
        if (p.Contains("/Helmets/", StringComparison.Ordinal)) yield return "Helmets";
        if (p.Contains("/Gloves/", StringComparison.Ordinal)) yield return "Gloves";
        if (p.Contains("/Boots/", StringComparison.Ordinal)) yield return "Boots";
        if (p.Contains("/Quivers/", StringComparison.Ordinal)) yield return "Quivers";
        if (p.Contains("/Shields/", StringComparison.Ordinal)) yield return "Shields";
        if (p.Contains("/Foci/", StringComparison.Ordinal) || p.Contains("/Focus/", StringComparison.Ordinal)) yield return "Foci";
        if (p.Contains("/Bows/", StringComparison.Ordinal)) yield return "Bows";
        if (p.Contains("/Staves/", StringComparison.Ordinal)) yield return "Staves";
        if (p.Contains("/Wands/", StringComparison.Ordinal)) yield return "Wands";
        if (p.Contains("/Sceptres/", StringComparison.Ordinal)) yield return "Sceptres";
        if (p.Contains("/Quarterstaves/", StringComparison.Ordinal)) yield return "Quarterstaves";
        if (p.Contains("/Crossbows/", StringComparison.Ordinal)) yield return "Crossbows";
        if (p.Contains("/OneHandSwords/", StringComparison.Ordinal)) yield return "One Hand Swords";
        if (p.Contains("/TwoHandSwords/", StringComparison.Ordinal)) yield return "Two Hand Swords";
        if (p.Contains("/OneHandMaces/", StringComparison.Ordinal)) yield return "One Hand Maces";
        if (p.Contains("/TwoHandMaces/", StringComparison.Ordinal)) yield return "Two Hand Maces";
        if (p.Contains("/Spears/", StringComparison.Ordinal)) yield return "Spears";
        if (p.Contains("/Daggers/", StringComparison.Ordinal)) yield return "Daggers";
        if (p.Contains("/Claws/", StringComparison.Ordinal)) yield return "Claws";
        if (p.Contains("/Axes/", StringComparison.Ordinal)) yield return "One Hand Axes";
    }

    private static bool IsKnown(string head) => head.Equals("BaseType", StringComparison.OrdinalIgnoreCase)
        || head.Equals("Class", StringComparison.OrdinalIgnoreCase)
        || head.Equals("Rarity", StringComparison.OrdinalIgnoreCase)
        || head.Equals("Identified", StringComparison.OrdinalIgnoreCase)
        || head.Equals("StackSize", StringComparison.OrdinalIgnoreCase);

    private static bool IsVisual(string head) => head.StartsWith("Set", StringComparison.OrdinalIgnoreCase)
        || head.StartsWith("Play", StringComparison.OrdinalIgnoreCase)
        || head.StartsWith("Minimap", StringComparison.OrdinalIgnoreCase)
        || head.StartsWith("Custom", StringComparison.OrdinalIgnoreCase)
        || head.StartsWith("Disable", StringComparison.OrdinalIgnoreCase)
        || head.StartsWith("Enable", StringComparison.OrdinalIgnoreCase);

    private static (string Op, string[] Args) ParseArgs(string rest)
    {
        rest = rest.Trim();
        var op = "==";
        if (rest.StartsWith(">=")) { op = ">="; rest = rest[2..].Trim(); }
        else if (rest.StartsWith("<=")) { op = "<="; rest = rest[2..].Trim(); }
        else if (rest.StartsWith("==")) { op = "=="; rest = rest[2..].Trim(); }
        else if (rest.StartsWith('>')) { op = ">"; rest = rest[1..].Trim(); }
        else if (rest.StartsWith('<')) { op = "<"; rest = rest[1..].Trim(); }
        else if (rest.StartsWith('=')) { op = "=="; rest = rest[1..].Trim(); }
        var args = new List<string>();
        var i = 0;
        while (i < rest.Length)
        {
            while (i < rest.Length && char.IsWhiteSpace(rest[i])) i++;
            if (i >= rest.Length) break;
            if (rest[i] == '"')
            {
                var j = rest.IndexOf('"', i + 1);
                if (j < 0) j = rest.Length;
                args.Add(rest[(i + 1)..j]);
                i = j + 1;
            }
            else
            {
                var j = i;
                while (j < rest.Length && !char.IsWhiteSpace(rest[j])) j++;
                args.Add(rest[i..j]);
                i = j;
            }
        }
        return (op, args.ToArray());
    }

    private static string StripComment(string line)
    {
        var inQ = false;
        for (var i = 0; i < line.Length; i++)
        {
            if (line[i] == '"') inQ = !inQ;
            else if (line[i] == '#' && !inQ) return line[..i];
        }
        return line;
    }

    private static string FirstWord(string line)
    {
        var i = 0;
        while (i < line.Length && !char.IsWhiteSpace(line[i])) i++;
        return line[..i];
    }
}
