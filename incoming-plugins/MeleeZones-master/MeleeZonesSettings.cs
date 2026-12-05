using System.Drawing;
using ExileCore2.Shared.Attributes;
using ExileCore2.Shared.Interfaces;
using ExileCore2.Shared.Nodes;

namespace MeleeZones;

public class MeleeZonesSettings : ISettings
{
    public ToggleNode Enable { get; set; } = new ToggleNode(false);
    public ToggleNode Debugging { get; set; } = new ToggleNode(false);
    public EntitySettings NormalMonsters { get; set; } = new EntitySettings()
    {
        Show = { Value = false },
    };
    public EntitySettings MagicMonsters { get; set; } = new EntitySettings()
    {
        Show = { Value = false },
    };
    public EntitySettings RareMonsters { get; set; } = new EntitySettings() { };
    public EntitySettings UniqueMonsters { get; set; } = new EntitySettings() { };

    public EntitySettings FriendlyMonsters { get; set; } = new EntitySettings()
    {
        Show = { Value = false },
        AnimationEventColor = { Value = Color.Green },
        MeleeDamageZoneColor = { Value = Color.Green },
    };

    public EntitySettings Player { get; set; } = new EntitySettings()
    {
        AnimationEventColor = { Value = Color.Purple },
        MeleeDamageZoneColor = { Value = Color.Purple },
    };

    public ContentNode<CustomEntitySettings> CustomSettings { get; set; } = new ContentNode<CustomEntitySettings>
    {
        EnableControls = true,
        EnableItemCollapsing = true,
        ItemFactory = () => new CustomEntitySettings()
        {
            NormalMonsters = { Value = true },
            MagicMonsters = { Value = true },
            RareMonsters = { Value = true },
            UniqueMonsters = { Value = true },
            EntityMetadataRegex = { Value = "^$" },
        },
    };
}

[Submenu]
public class EntitySettings
{
    public ToggleNode Show { get; set; } = new ToggleNode(true);
    public ToggleNode ShowAnimationEvents { get; set; } = new ToggleNode(true);
    public ColorNode AnimationEventColor { get; set; } = new ColorNode(Color.Red);
    public RangeNode<float> AnimationEventLineThickness { get; set; } = new RangeNode<float>(20, 0, 100);
    public ToggleNode ShowMeleeDamageZones { get; set; } = new ToggleNode(true);
    public ColorNode MeleeDamageZoneColor { get; set; } = new ColorNode(Color.Red);
    public RangeNode<float> FillOpacity { get; set; } = new RangeNode<float>(0.4f, 0, 1);
    public RangeNode<float> EdgeThickness { get; set; } = new RangeNode<float>(2f, 0f, 10f);
}

[Submenu]
public class CustomEntitySettings
{
    public TextNode EntityMetadataRegex { get; set; } = new TextNode("");
    public TextNode SkillNameRegex { get; set; } = new TextNode("");
    public ToggleNode NormalMonsters { get; set; } = new ToggleNode(false);
    public ToggleNode MagicMonsters { get; set; } = new ToggleNode(false);
    public ToggleNode RareMonsters { get; set; } = new ToggleNode(false);
    public ToggleNode UniqueMonsters { get; set; } = new ToggleNode(false);
    public ToggleNode FriendlyMonsters { get; set; } = new ToggleNode(false);
    public ToggleNode Player { get; set; } = new ToggleNode(false);
    public EntitySettings Display { get; set; } = new EntitySettings();
}