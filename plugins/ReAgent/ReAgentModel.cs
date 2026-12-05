namespace POE2Radar.Overlay.Plugins;

/// <summary>Saved ReAgent document. Edited on the dashboard and evaluated every frame.</summary>
internal sealed class RgConfig
{
    public int CooldownMs { get; set; } = 50;
    public int MaxRange { get; set; } = 200;
    public bool IgnoreGrace { get; set; }
    public string Current { get; set; } = "Default";
    public List<RgProfile> Profiles { get; set; } = new();
    public List<RgRule> Rules { get; set; } = new();

    public static RgConfig CreateDefault()
    {
        var cfg = new RgConfig();
        cfg.Rules.Add(new RgRule
        {
            Id = "spear",
            Enabled = true,
            Key = "E",
            Mode = "press",
            MinInterval = 0.3,
            Expr = "MonsterCount(10) >= 1 && (HasSkill(\"PlayerDefaultSpearThrow\") || !HasBuff(\"WarBanner\"))",
        });
        return cfg;
    }

    public RgProfile? Active()
        => Profiles.FirstOrDefault(p => p.Name == Current) ?? Profiles.FirstOrDefault();
}

internal sealed class RgProfile
{
    public string Name { get; set; } = "Default";
    public List<RgGroup> Groups { get; set; } = new();
}

internal sealed class RgGroup
{
    public string Name { get; set; } = "Combat";
    public bool Enabled { get; set; } = true;
    public bool Town { get; set; }
    public bool Hideout { get; set; }
    public bool Maps { get; set; } = true;
    public bool Peaceful { get; set; }
    public List<RgRule> Rules { get; set; } = new();
}

internal sealed class RgRule
{
    public string Id { get; set; } = "";
    public bool Enabled { get; set; } = true;
    /// <summary>press = tap on the interval while the expression is true. hold = keep the key down until it is false.</summary>
    public string Mode { get; set; } = "press";
    public string Key { get; set; } = "E";
    public string Expr { get; set; } = "";
    public double MinInterval { get; set; } = 0.3;
    public List<RgClause> When { get; set; } = new();
    public List<RgAction> Actions { get; set; } = new();
}

internal sealed class RgClause
{
    public string Kind { get; set; } = "hp";
    public string Op { get; set; } = "<";
    public double Value { get; set; }
    public string Text { get; set; } = "";
    public int Range { get; set; } = 40;
}

internal sealed class RgAction
{
    public string Kind { get; set; } = "tap";
    public string Key { get; set; } = "Q";
    public string Text { get; set; } = "";
    public double Value { get; set; }
}
