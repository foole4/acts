using System.Text;
using System.Text.RegularExpressions;

namespace POE2Radar.Overlay.Campaign;

internal sealed partial class CampaignLog
{
    internal sealed record Entry(string Area, string Character, string Message);
    private string _path = "";
    private long _offset;
    private DateTime _creation;
    private DateTime _nextRead;
    private bool _skipPartial;
    public string Area { get; private set; } = "";
    public string Status { get; private set; } = "Waiting for Client.txt";

    public void Reset()
    {
        _path = "";
        _nextRead = default;
        _skipPartial = false;
        Area = "";
        Status = "Waiting for Client.txt";
    }

    public IReadOnlyList<Entry> Poll(string path)
    {
        if (DateTime.UtcNow < _nextRead) return [];
        _nextRead = DateTime.UtcNow.AddSeconds(1);
        try
        {
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var creation = OperatingSystem.IsWindows() ? File.GetCreationTimeUtc(path) : default;
            if (!path.Equals(_path, StringComparison.OrdinalIgnoreCase) || file.Length < _offset || _creation != creation)
            {
                // Start at the live tail. Old lines could belong to another character.
                _path = path;
                _creation = creation;
                _offset = file.Length;
                _skipPartial = false;
                Area = "";
            }

            file.Position = _offset;
            var bytes = new byte[(int)Math.Min(65536, file.Length - _offset)];
            if (bytes.Length == 0) { Status = "Reading Client.txt"; return []; }
            var count = file.Read(bytes);
            // Decode only through the last complete line so UTF-8 split across reads is preserved.
            if (count == 0) return [];
            var end = Array.LastIndexOf(bytes, (byte)'\n', count - 1, count);
            if (end < 0)
            {
                if (count == bytes.Length && count == 65536) { _offset += count; _skipPartial = true; }
                return [];
            }
            _offset += end + 1;
            var start = !_skipPartial ? 0 : Array.IndexOf(bytes, (byte)'\n', 0, end + 1) + 1;
            _skipPartial = false;
            List<Entry> entries = [];
            foreach (var line in Encoding.UTF8.GetString(bytes, start, end + 1 - start).Split('\n'))
            {
                if (!ClientLine().IsMatch(line)) continue;
                var transition = AreaLine().Match(line);
                if (transition.Success) { Area = transition.Groups[1].Value; continue; }
                var reward = RewardLine().Match(line);
                if (reward.Success && Area.Length > 0)
                    entries.Add(new Entry(Area, reward.Groups[1].Value.Trim(), reward.Groups[2].Value.Trim()));
            }
            Status = "Reading Client.txt";
            return entries;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            Status = ex is FileNotFoundException or DirectoryNotFoundException ? "Client.txt not found" : "Cannot read Client.txt";
            return [];
        }
    }

    [GeneratedRegex(@"^\d{4}/\d{2}/\d{2} .*\[(?:INFO|DEBUG) Client \d+\]", RegexOptions.CultureInvariant)]
    private static partial Regex ClientLine();

    [GeneratedRegex("Generating level \\d+ area \"([^\"]+)\"", RegexOptions.CultureInvariant)]
    private static partial Regex AreaLine();

    [GeneratedRegex(@"\[INFO Client \d+\]\s*:\s*([^:\r\n]+?)\s+(has received .*|получил[аи]? .*)$",
        RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex RewardLine();
}
