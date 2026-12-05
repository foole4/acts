using ExileCore.Shared.Attributes;
using ExileCore.Shared.Nodes;

namespace Quest;

public class SearchEntry
{
    [Menu("Enable")]
    public ToggleNode Enable { get; set; } = new(true);

    [Menu("Search Text")]
    public TextNode SearchText { get; set; } = new(string.Empty);

    public SearchEntry() { }

    public SearchEntry(string text, bool enabled = true)
    {
        SearchText.Value = text;
        Enable.Value = enabled;
    }
}
