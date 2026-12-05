using POE2Radar.Core.Game;

namespace POE2Radar.Overlay.Plugins;

/// <summary>What one frame knows. Built by the plugin, read by builder clauses and expressions.</summary>
internal sealed class RgWorld
{
    public float Hp, Mana, Es, HpCur, HpMax, ManaCur, ManaMax, EsCur, EsMax;
    public bool IsTown, IsHideout, IsMap, Grace, BuffsReady;
    public string AreaName = "", AreaCode = "";
    public int MaxRange = 200;
    public string RuleId = "";
    public List<(string Name, float Left, int Charges)> Buffs = new();
    public HashSet<string> Skills = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, bool> Flags = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, long> TimerStart = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, long> LastFire = new(StringComparer.Ordinal);
    public IReadOnlyList<Poe2Live.EntityDot> Entities = Array.Empty<Poe2Live.EntityDot>();
    public System.Numerics.Vector2 Player;
    public long Now;

    public int CountMonsters(int range, string rarity)
    {
        var n = 0;
        foreach (var e in Entities)
        {
            if (e.Category != Poe2Live.EntityCategory.Monster || e.IsFriendly || !e.IsAlive) continue;
            if (Distance(e) > range) continue;
            if (!RarityOk(e.Rarity, rarity)) continue;
            n++;
        }
        return n;
    }

    public int CountCorpses(int range)
    {
        var n = 0;
        foreach (var e in Entities)
        {
            if (e.Category != Poe2Live.EntityCategory.Monster || e.IsFriendly || !e.HasLife || e.IsAlive) continue;
            if (Distance(e) > range) continue;
            n++;
        }
        return n;
    }

    public bool KeyDown(string key) => ReAgentPlugin.KeyIsDown(key);

    private float Distance(Poe2Live.EntityDot e)
    {
        var dx = e.Grid.X - Player.X;
        var dy = e.Grid.Y - Player.Y;
        return MathF.Sqrt(dx * dx + dy * dy);
    }

    private static bool RarityOk(Poe2Live.Rarity rarity, string text)
    {
        var t = (text ?? "any").Trim().ToLowerInvariant();
        if (t is "" or "any") return true;
        return t switch
        {
            "normal" or "white" => rarity == Poe2Live.Rarity.Normal,
            "magic" => rarity == Poe2Live.Rarity.Magic,
            "rare" => rarity == Poe2Live.Rarity.Rare,
            "unique" => rarity == Poe2Live.Rarity.Unique,
            "magic+" or "atleastmagic" => rarity is Poe2Live.Rarity.Magic or Poe2Live.Rarity.Rare or Poe2Live.Rarity.Unique,
            "rare+" or "atleastrare" => rarity is Poe2Live.Rarity.Rare or Poe2Live.Rarity.Unique,
            _ => true,
        };
    }

    public bool HasBuff(string name)
    {
        if (!BuffsReady) throw new InvalidOperationException("Бафы ещё не прочитаны");
        return Buffs.Any(b => b.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
    }

    public float BuffLeft(string name)
        => Buffs.FirstOrDefault(b => b.Name.Equals(name, StringComparison.OrdinalIgnoreCase)).Left;

    public int BuffCharges(string name)
        => Buffs.FirstOrDefault(b => b.Name.Equals(name, StringComparison.OrdinalIgnoreCase)).Charges;

    public bool HasAilment(string name)
    {
        if (HasBuff(name)) return true;
        if (!Ailments.TryGetValue(name, out var ids))
        {
            foreach (var kv in Ailments)
                if (kv.Key.Equals(name, StringComparison.OrdinalIgnoreCase)) { ids = kv.Value; break; }
        }
        return ids != null && ids.Any(HasBuff);
    }

    public bool HasSkill(string name) => Skills.Contains(name);

    public double TimerSeconds(string name)
        => TimerStart.TryGetValue(name, out var t) && t > 0 ? (Now - t) / 1000d : 0;

    public bool Since(double seconds)
    {
        if (!LastFire.TryGetValue(RuleId, out var t) || t <= 0) return true;
        return Now - t >= seconds * 1000d;
    }

    public static readonly Dictionary<string, string[]> Ailments = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Bleeding"] = ["bleeding", "physical_damage_and_bleed", "puncture", "puncture_moving"],
        ["Bleeding Or Corruption"] = ["bleeding", "corrupted_blood", "corrupted_blood_rain", "physical_damage_and_bleed", "puncture", "puncture_moving"],
        ["Burning"] = ["demon_righteous_fire_aura", "fire_damage_and_ignite", "ground_fire_burn", "ignited", "righteous_fire_aura", "searing_bond_in_beam"],
        ["Chilled"] = ["chilled", "chilling_bond_in_beam", "ground_ice_chill", "yugul_pool_chilled"],
        ["Corruption"] = ["corrupted_blood", "corrupted_blood_rain"],
        ["Cursed"] = ["curse_assassins_mark", "curse_chaos_weakness", "curse_cold_weakness", "curse_elemental_weakness", "curse_enfeeble", "curse_fire_weakness", "curse_lightning_weakness", "curse_newpunishment", "curse_temporal_chains", "curse_vulnerability", "curse_warlords_mark"],
        ["Exposed"] = ["reduced_cold_resistance_from_skill", "reduced_fire_resistance_from_skill", "reduced_lightning_resistance_from_skill"],
        ["Frozen"] = ["cold_damage_and_freeze", "frozen"],
        ["Frozen Or Chilled"] = ["chilled", "chilling_bond_in_beam", "cold_damage_and_freeze", "frozen", "ground_ice_chill", "yugul_pool_chilled"],
        ["Poisoned"] = ["caustic_cloud", "chaos_bond_in_beam", "ground_desecration", "poison", "viper_strike_orb"],
        ["Shocked"] = ["ground_lightning_shock", "lightning_damage_and_shock", "seawitch_lightning_beam", "shocked"],
        ["Unable To Recover"] = ["atlas_orion_meteor_ground", "maven_rotating_beam_debuff", "maven_cutter_beam_debuff"],
    };
}

internal static class RgBuilder
{
    public static bool Matches(RgRule rule, RgWorld w, out string error)
    {
        error = "";
        try
        {
            if (rule.When.Count == 0) return false;
            foreach (var c in rule.When)
                if (!Clause(c, w)) return false;
            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }

    private static bool Clause(RgClause c, RgWorld w)
    {
        var kind = (c.Kind ?? "").ToLowerInvariant();
        var op = c.Op ?? "";
        var range = Math.Clamp(c.Range <= 0 ? 40 : c.Range, 1, Math.Max(1, w.MaxRange));
        switch (kind)
        {
            case "hp": return Cmp(w.Hp, op, c.Value);
            case "mana": return Cmp(w.Mana, op, c.Value);
            case "es": return Cmp(w.Es, op, c.Value);
            case "buff":
                if (string.IsNullOrWhiteSpace(c.Text)) return false;
                var has = w.HasBuff(c.Text.Trim());
                return op == "missing" ? !has : has;
            case "ailment":
                if (string.IsNullOrWhiteSpace(c.Text)) return false;
                var ail = w.HasAilment(c.Text.Trim());
                return op == "missing" ? !ail : ail;
            case "skill":
                if (string.IsNullOrWhiteSpace(c.Text)) return false;
                var sk = w.HasSkill(c.Text.Trim());
                return op == "missing" ? !sk : sk;
            case "monsters":
                return Cmp(w.CountMonsters(range, c.Text ?? "any"), op, c.Value);
            case "corpses":
                return Cmp(w.CountCorpses(range), op, c.Value);
            case "flag":
                w.Flags.TryGetValue(c.Text ?? "", out var flag);
                return op == "unset" ? !flag : flag;
            case "timer":
                return Cmp(w.TimerSeconds(c.Text ?? ""), op, c.Value);
            case "since":
                return Cmp(w.LastFire.TryGetValue(w.RuleId, out var t) && t > 0 ? (w.Now - t) / 1000d : 9999d, op, c.Value);
            default:
                throw new InvalidOperationException($"Unknown condition {c.Kind}");
        }
    }

    public static bool Cmp(double left, string op, double right) => op switch
    {
        "<" => left < right,
        "<=" => left <= right,
        ">" => left > right,
        ">=" => left >= right,
        "==" => Math.Abs(left - right) < 0.05,
        "!=" => Math.Abs(left - right) >= 0.05,
        _ => false,
    };
}

internal static class RgExpr
{
    public static bool TryCompile(string? source, out Func<RgWorld, object?> fn, out string error)
    {
        fn = _ => false;
        error = "";
        if (string.IsNullOrWhiteSpace(source)) { error = "Empty expression"; return false; }
        try
        {
            var p = new P(source);
            var body = p.ParseOr();
            p.Skip();
            if (p.I < p.S.Length) throw new InvalidOperationException($"Unexpected '{p.S[p.I]}'");
            fn = w => body(w);
            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }

    private delegate object? E(RgWorld w);

    private sealed class P
    {
        public readonly string S;
        public int I;
        public P(string s) { S = s; }

        public void Skip() { while (I < S.Length && char.IsWhiteSpace(S[I])) I++; }

        public E ParseOr()
        {
            var left = ParseAnd();
            while (Take("||"))
            {
                var right = ParseAnd();
                var l = left; var r = right;
                left = w => Truth(l(w)) || Truth(r(w));
            }
            return left;
        }

        public E ParseAnd()
        {
            var left = ParseCmp();
            while (Take("&&"))
            {
                var right = ParseCmp();
                var l = left; var r = right;
                left = w => Truth(l(w)) && Truth(r(w));
            }
            return left;
        }

        private E ParseCmp()
        {
            var left = ParseAdd();
            Skip();
            string? op = null;
            if (Take("==")) op = "==";
            else if (Take("!=")) op = "!=";
            else if (Take("<=")) op = "<=";
            else if (Take(">=")) op = ">=";
            else if (Take("<")) op = "<";
            else if (Take(">")) op = ">";
            if (op == null) return left;
            var right = ParseAdd();
            var l = left; var r = right; var o = op;
            return w => Compare(l(w), o, r(w));
        }

        private E ParseAdd()
        {
            var left = ParseUnary();
            while (true)
            {
                Skip();
                var plus = Take("+");
                var minus = !plus && Take("-");
                if (!plus && !minus) return left;
                var right = ParseUnary();
                var l = left; var r = right; var sub = minus;
                left = w =>
                {
                    if (!TryNum(l(w), out var a) || !TryNum(r(w), out var b))
                        throw new InvalidOperationException("Expected a number");
                    return sub ? a - b : a + b;
                };
            }
        }

        private E ParseUnary()
        {
            Skip();
            if (Take("!"))
            {
                var inner = ParseUnary();
                return w => !Truth(inner(w));
            }
            if (Take("-"))
            {
                var inner = ParseUnary();
                return w =>
                {
                    if (!TryNum(inner(w), out var n)) throw new InvalidOperationException("Expected a number");
                    return -n;
                };
            }
            return ParsePrimary();
        }

        private E ParsePrimary()
        {
            Skip();
            if (I >= S.Length) throw new InvalidOperationException("Expression ended early");
            if (S[I] == '(')
            {
                I++;
                var inner = ParseOr();
                if (!Take(")")) throw new InvalidOperationException("Missing )");
                return inner;
            }
            if (S[I] == '"')
            {
                var s = ParseString();
                return _ => s;
            }
            if (char.IsDigit(S[I]) || (S[I] == '.' && I + 1 < S.Length && char.IsDigit(S[I + 1])))
            {
                var n = ParseNumber();
                return _ => n;
            }
            var name = ParseIdent();
            if (name is "true") return _ => true;
            if (name is "false") return _ => false;
            E cur = Take("(")
                ? Call(w => w, name, ParseArgs())
                : Prop(w => w, name);
            while (Take("."))
            {
                var member = ParseIdent();
                if (Take("(")) cur = Call(cur, member, ParseArgs());
                else cur = Prop(cur, member);
            }
            return cur;
        }

        private List<E> ParseArgs()
        {
            var args = new List<E>();
            Skip();
            if (Take(")")) return args;
            args.Add(ParseOr());
            while (Take(",")) args.Add(ParseOr());
            if (!Take(")")) throw new InvalidOperationException("Missing )");
            return args;
        }

        private static E Prop(E cur, string name) => w =>
        {
            var v = cur(w);
            if (v is RgWorld world) return RootProp(world, name);
            if (v is VitalsMark && name.Equals("HP", StringComparison.OrdinalIgnoreCase)) return new VitalMark("HP");
            if (v is VitalsMark && name.Equals("Mana", StringComparison.OrdinalIgnoreCase)) return new VitalMark("Mana");
            if (v is VitalsMark && (name.Equals("ES", StringComparison.OrdinalIgnoreCase) || name.Equals("EnergyShield", StringComparison.OrdinalIgnoreCase)))
                return new VitalMark("ES");
            if (v is VitalMark vital)
            {
                var pct = name.Equals("Percent", StringComparison.OrdinalIgnoreCase);
                var current = name.Equals("Current", StringComparison.OrdinalIgnoreCase);
                var max = name.Equals("Max", StringComparison.OrdinalIgnoreCase);
                if (!pct && !current && !max) throw new InvalidOperationException($"Unknown vital field {name}");
                return vital.Name switch
                {
                    "Mana" => pct ? worldNum(w.Mana) : current ? w.ManaCur : w.ManaMax,
                    "ES" => pct ? worldNum(w.Es) : current ? w.EsCur : w.EsMax,
                    _ => pct ? worldNum(w.Hp) : current ? w.HpCur : w.HpMax,
                };
                static double worldNum(float x) => x;
            }
            throw new InvalidOperationException($"Unknown member {name}");
        };

        private static object RootProp(RgWorld w, string name) => name.ToLowerInvariant() switch
        {
            "hp" => w.Hp,
            "mana" => w.Mana,
            "es" => w.Es,
            "hpcur" => w.HpCur,
            "manacur" => w.ManaCur,
            "escur" => w.EsCur,
            "istown" => w.IsTown,
            "ishideout" => w.IsHideout,
            "ismap" => w.IsMap,
            "grace" => w.Grace,
            "areaname" => w.AreaName,
            "areacode" => w.AreaCode,
            "buffs" => BuffsMark.Instance,
            "skills" => SkillsMark.Instance,
            "vitals" => VitalsMark.Instance,
            "flasks" => throw new InvalidOperationException("Flasks stay on the overlay auto-flask"),
            _ => throw new InvalidOperationException($"Unknown name {name}"),
        };

        private static E Call(E cur, string name, List<E> args) => w =>
        {
            var target = cur(w);
            var argv = new object?[args.Count];
            for (var i = 0; i < args.Count; i++) argv[i] = args[i](w);
            return Invoke(w, target, name, argv);
        };

        private string ParseIdent()
        {
            Skip();
            if (I >= S.Length || !(char.IsLetter(S[I]) || S[I] == '_'))
                throw new InvalidOperationException("Expected a name");
            var start = I++;
            while (I < S.Length && (char.IsLetterOrDigit(S[I]) || S[I] == '_')) I++;
            return S[start..I];
        }

        private double ParseNumber()
        {
            Skip();
            var start = I;
            while (I < S.Length && (char.IsDigit(S[I]) || S[I] == '.')) I++;
            if (!double.TryParse(S[start..I], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var n))
                throw new InvalidOperationException("Bad number");
            return n;
        }

        private string ParseString()
        {
            I++;
            var start = I;
            while (I < S.Length && S[I] != '"') I++;
            if (I >= S.Length) throw new InvalidOperationException("String is not closed");
            var s = S[start..I];
            I++;
            return s;
        }

        private bool Take(string token)
        {
            Skip();
            if (!S.AsSpan(I).StartsWith(token)) return false;
            if (token is "&&" or "||" or "==" or "!=" or "<=" or ">=") { I += token.Length; return true; }
            if (token.Length == 1 && I + 1 < S.Length)
            {
                var n = S[I + 1];
                if (token is "<" or ">" or "!" && n == '=') return false;
                if (token == "&" && n == '&') return false;
                if (token == "|" && n == '|') return false;
            }
            I += token.Length;
            return true;
        }
    }

    private static object? Invoke(RgWorld w, object? target, string name, object?[] args)
    {
        var key = name.ToLowerInvariant();
        if (target is RgWorld)
        {
            return key switch
            {
                "monstercount" => MonsterCount(w, args),
                "corpsecount" => w.CountCorpses(Range(w, args, 0)),
                "hasbuff" => w.HasBuff(Str(args, 0)),
                "buffleft" => w.BuffLeft(Str(args, 0)),
                "buffcharges" => w.BuffCharges(Str(args, 0)),
                "hasailment" => w.HasAilment(Str(args, 0)),
                "hasskill" => w.HasSkill(Str(args, 0)),
                "flag" or "isflagset" => w.Flags.TryGetValue(Str(args, 0), out var f) && f,
                "timer" or "gettimervalue" => w.TimerSeconds(Str(args, 0)),
                "since" or "sincelastactivation" => w.Since(Num(args, 0)),
                "iskeypressed" => w.KeyDown(Str(args, 0)),
                "random" => Random.Shared.Next((int)Num(args, 0), (int)Num(args, 1)),
                _ => throw new InvalidOperationException($"Unknown call {name}"),
            };
        }
        if (target is BuffsMark)
        {
            return key switch
            {
                "has" => w.HasBuff(Str(args, 0)),
                "left" or "timeleft" => w.BuffLeft(Str(args, 0)),
                "charges" => w.BuffCharges(Str(args, 0)),
                _ => throw new InvalidOperationException($"Unknown buff call {name}"),
            };
        }
        if (target is SkillsMark)
        {
            return key switch
            {
                "has" or "canuse" => w.HasSkill(Str(args, 0)),
                _ => throw new InvalidOperationException($"Unknown skill call {name}. Cooldown is the rule interval; CanUse means the skill is on the bar."),
            };
        }
        throw new InvalidOperationException($"Cannot call {name} here");
    }

    private static int MonsterCount(RgWorld w, object?[] args)
    {
        var rarity = args.Length >= 2 ? Str(args, 1) : "any";
        return w.CountMonsters(Range(w, args, 0), rarity);
    }

    private static int Range(RgWorld w, object?[] args, int index)
    {
        var n = args.Length > index ? (int)Num(args, index) : w.MaxRange;
        return Math.Clamp(n, 1, Math.Max(1, w.MaxRange));
    }

    private static string Str(object?[] args, int index)
    {
        if (index >= args.Length || args[index] is not string s) throw new InvalidOperationException("Expected text");
        return s;
    }

    private static double Num(object?[] args, int index)
    {
        if (index >= args.Length || !TryNum(args[index], out var n)) throw new InvalidOperationException("Expected a number");
        return n;
    }

    private static bool Compare(object? left, string op, object? right)
    {
        if (left is string || right is string)
        {
            var a = left?.ToString() ?? "";
            var b = right?.ToString() ?? "";
            var eq = a.Equals(b, StringComparison.OrdinalIgnoreCase);
            return op switch
            {
                "==" => eq,
                "!=" => !eq,
                _ => throw new InvalidOperationException("Text only supports == and !="),
            };
        }
        if (!TryNum(left, out var l) || !TryNum(right, out var r))
            throw new InvalidOperationException("Cannot compare these values");
        return RgBuilder.Cmp(l, op, r);
    }

    public static bool Truth(object? v) => v switch
    {
        bool b => b,
        double d => d != 0,
        float f => f != 0,
        int i => i != 0,
        string s => s.Length > 0,
        _ => v != null,
    };

    private static bool TryNum(object? o, out double n)
    {
        switch (o)
        {
            case double d: n = d; return true;
            case float f: n = f; return true;
            case int i: n = i; return true;
            case long l: n = l; return true;
            case bool b: n = b ? 1 : 0; return true;
            default: n = 0; return false;
        }
    }

    private sealed class BuffsMark { public static readonly BuffsMark Instance = new(); }
    private sealed class SkillsMark { public static readonly SkillsMark Instance = new(); }
    private sealed class VitalsMark { public static readonly VitalsMark Instance = new(); }
    private sealed class VitalMark(string name) { public string Name { get; } = name; }
}
