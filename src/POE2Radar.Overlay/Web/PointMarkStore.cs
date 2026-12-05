using System.Text.Json;
using System.Text.Json.Serialization;
using POE2Radar.Core.Game;

namespace POE2Radar.Overlay.Web;

/// <summary>
/// Named points dropped on a map from the landmark editor. A point belongs to one area code.
/// <see cref="Mark.Global"/> only means the name is offered as a boss alias on every map; the
/// coordinate itself is used when that area is loaded. Tile renames go through <see cref="LandmarkStore"/>.
/// </summary>
public sealed class PointMarkStore
{
    public readonly record struct Mark(string Area, string Name, int X, int Y, bool Global);

    private readonly string _filePath;
    private readonly object _gate = new();
    private List<Mark> _marks = [];
    private volatile Mark[] _snap = [];

    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = null,
        DefaultIgnoreCondition = JsonIgnoreCondition.Never,
    };

    public PointMarkStore(string filePath)
    {
        _filePath = filePath;
        Load();
    }

    public Mark[] Snapshot => _snap;

    public Mark[] For(string area)
    {
        if (string.IsNullOrWhiteSpace(area)) return [];
        var all = _snap;
        var list = new List<Mark>();
        foreach (var m in all)
            if (string.Equals(m.Area, area, StringComparison.OrdinalIgnoreCase)) list.Add(m);
        return list.ToArray();
    }

    public string[] Names()
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var m in _snap)
            if (!string.IsNullOrWhiteSpace(m.Name)) set.Add(m.Name.Trim());
        var names = set.ToArray();
        Array.Sort(names, StringComparer.OrdinalIgnoreCase);
        return names;
    }

    public void Add(string area, string name, int x, int y, bool global)
    {
        area = (area ?? "").Trim();
        name = (name ?? "").Trim();
        if (area.Length == 0 || name.Length == 0 || name.Length > 80) return;
        if (x is < 0 or > 20000 || y is < 0 or > 20000) return;
        lock (_gate)
        {
            _marks.RemoveAll(m => string.Equals(m.Area, area, StringComparison.OrdinalIgnoreCase)
                && string.Equals(m.Name, name, StringComparison.OrdinalIgnoreCase)
                && Math.Abs(m.X - x) <= 4 && Math.Abs(m.Y - y) <= 4);
            _marks.Add(new Mark(area, name, x, y, global));
            Publish();
            Save();
        }
    }

    public void Remove(string area, string name, int x, int y)
    {
        lock (_gate)
        {
            var n = _marks.RemoveAll(m => string.Equals(m.Area, area, StringComparison.OrdinalIgnoreCase)
                && string.Equals(m.Name, name, StringComparison.OrdinalIgnoreCase)
                && m.X == x && m.Y == y);
            if (n > 0) { Publish(); Save(); }
        }
    }

    private void Publish() => _snap = _marks.ToArray();

    private void Load()
    {
        try
        {
            if (!File.Exists(_filePath)) return;
            var data = JsonSerializer.Deserialize<List<Mark>>(File.ReadAllText(_filePath), Json);
            if (data != null) _marks = data;
        }
        catch (Exception ex) { Console.Error.WriteLine($"Point marks load failed: {ex.Message}"); }
        Publish();
    }

    private void Save()
    {
        try
        {
            var dir = Path.GetDirectoryName(_filePath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            File.WriteAllText(_filePath, JsonSerializer.Serialize(_marks, Json));
        }
        catch (Exception ex) { Console.Error.WriteLine($"Point marks save failed: {ex.Message}"); }
    }
}

/// <summary>Downsampled walkable grid for the landmark editor. Built once per area on the world thread.</summary>
public sealed class MapPicture
{
    public long Hash { get; init; }
    public string Area { get; init; } = "";
    public string Title { get; init; } = "";
    public int GridW { get; init; }
    public int GridH { get; init; }
    public int Step { get; init; }
    public int Pw { get; init; }
    public int Ph { get; init; }
    public string Bits { get; init; } = "";

    public static MapPicture? Build(Poe2Live.TerrainData? terrain, string area, string title, long hash)
    {
        if (terrain is not { Width: > 1, Height: > 1 }) return null;
        var step = Math.Max(1, (int)Math.Ceiling(Math.Max(terrain.Width, terrain.Height) / 360.0));
        var pw = Math.Max(1, (terrain.Width + step - 1) / step);
        var ph = Math.Max(1, (terrain.Height + step - 1) / step);
        var raw = new byte[pw * ph];
        var walk = terrain.Walkable;
        for (var py = 0; py < ph; py++)
        {
            var y0 = py * step;
            var y1 = Math.Min(terrain.Height, y0 + step);
            for (var px = 0; px < pw; px++)
            {
                var x0 = px * step;
                var x1 = Math.Min(terrain.Width, x0 + step);
                var on = false;
                for (var y = y0; y < y1 && !on; y++)
                {
                    var row = y * terrain.Width;
                    for (var x = x0; x < x1; x++)
                        if (row + x < walk.Length && walk[row + x] > 0) { on = true; break; }
                }
                if (on) raw[py * pw + px] = 1;
            }
        }
        return new MapPicture
        {
            Hash = hash,
            Area = area ?? "",
            Title = string.IsNullOrWhiteSpace(title) ? area ?? "" : title,
            GridW = terrain.Width,
            GridH = terrain.Height,
            Step = step,
            Pw = pw,
            Ph = ph,
            Bits = Convert.ToBase64String(raw),
        };
    }
}
