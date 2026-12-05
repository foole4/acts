using System.Globalization;
using System.IO.Compression;
using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace POE2Radar.Overlay.Campaign;

internal sealed record BuildNode(int Id, string Name, string Description, double X, double Y, int[] Links);
internal sealed record BuildSpec(string Title, string Version, int[] Allocated);
internal sealed record BuildPlan(string ClassName, string Source, int ActiveSpec, BuildSpec[] Specs,
    Dictionary<string, BuildNode[]> Trees)
{
    private const int Limit = 5 * 1024 * 1024;
    private const string TreeBase = "https://raw.githubusercontent.com/PathOfBuildingCommunity/PathOfBuilding-PoE2/"
        + "97b8e1d340ec2a498ac15818885033a1c6370236/src/TreeData/";
    private static readonly HttpClient Client = new(new HttpClientHandler { AllowAutoRedirect = false })
    {
        Timeout = TimeSpan.FromSeconds(10)
    };

    public static BuildPlan Import(string input)
    {
        var export = input.Trim();
        var source = "";
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(16));
        if (Uri.TryCreate(export, UriKind.Absolute, out var uri))
        {
            var id = uri.AbsolutePath.Trim('/');
            if (uri.Scheme != "https" || uri.Host != "pobb.in" || !uri.IsDefaultPort || uri.UserInfo.Length != 0
                || !Regex.IsMatch(id, @"\A[A-Za-z0-9_-]{1,80}\z", RegexOptions.CultureInvariant))
                throw new ArgumentException("Use a https://pobb.in/<id> link or a PoB2 export code.");
            source = "https://pobb.in/" + id;
            using var downloaded = Download("https://pobb.in/pob/" + id, deadline.Token);
            using var reader = new StreamReader(downloaded);
            export = reader.ReadToEnd().Trim();
        }

        using var xmlStream = Decode(export);
        using var xmlReader = XmlReader.Create(xmlStream, new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = Limit
        });
        var root = XDocument.Load(xmlReader).Root;
        if (root?.Name != "PathOfBuilding2" || root.Element("Tree") is not { } tree)
            throw new ArgumentException("Expected a Path of Building 2 character build.");
        var specs = tree.Elements("Spec").Take(24).Select((s, index) => new BuildSpec(
            (string?)s.Attribute("title") ?? $"Tree {index + 1}",
            (string?)s.Attribute("treeVersion") ?? "",
            ((string?)s.Attribute("nodes") ?? "").Split(',')
                .Select(id => int.TryParse(id, NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? n : 0)
                .Where(id => id > 0).Distinct().Take(512).ToArray())).ToArray();
        if (specs.Length == 0) throw new ArgumentException("The export contains no passive tree.");

        var graphs = new Dictionary<string, BuildNode[]>();
        foreach (var group in specs.GroupBy(s => s.Version))
        {
            if (group.Key is not ("0_1" or "0_2" or "0_3" or "0_4" or "0_5")) continue;
            using var data = Download(TreeBase + group.Key + "/tree.json", deadline.Token);
            using var doc = JsonDocument.Parse(data);
            graphs[group.Key] = ProjectNodes(doc.RootElement, group.SelectMany(s => s.Allocated).ToHashSet());
        }
        var active = Math.Clamp(((int?)tree.Attribute("activeSpec") ?? 1) - 1, 0, specs.Length - 1);
        return new BuildPlan((string?)root.Element("Build")?.Attribute("className") ?? "PoE 2",
            source, active, specs, graphs);
    }

    private static MemoryStream Decode(string export)
    {
        if (export.Length > Limit) throw new ArgumentException("The export is too large.");
        if (export.StartsWith('<')) return new MemoryStream(System.Text.Encoding.UTF8.GetBytes(export));
        var base64 = export.Replace('-', '+').Replace('_', '/');
        using var compressed = new MemoryStream(Convert.FromBase64String(base64.PadRight((base64.Length + 3) / 4 * 4, '=')));
        using var zlib = new ZLibStream(compressed, CompressionMode.Decompress);
        return CopyLimited(zlib, CancellationToken.None);
    }

    private static MemoryStream Download(string url, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        using var response = Client.Send(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        if (response.StatusCode != HttpStatusCode.OK)
            throw new ArgumentException($"Build data unavailable (HTTP {(int)response.StatusCode}).");
        using var stream = response.Content.ReadAsStream(cancellationToken);
        return CopyLimited(stream, cancellationToken);
    }

    private static MemoryStream CopyLimited(Stream source, CancellationToken cancellationToken)
    {
        var result = new MemoryStream();
        var buffer = new byte[16384];
        int read;
        while ((read = source.ReadAsync(buffer.AsMemory(), cancellationToken).AsTask().GetAwaiter().GetResult()) != 0)
        {
            if (result.Length + read > Limit) throw new ArgumentException("The build data is too large.");
            result.Write(buffer, 0, read);
        }
        result.Position = 0;
        return result;
    }

    private static BuildNode[] ProjectNodes(JsonElement tree, HashSet<int> wanted)
    {
        var nodes = tree.GetProperty("nodes");
        var groups = tree.GetProperty("groups");
        var constants = tree.GetProperty("constants");
        var radii = constants.GetProperty("orbitRadii");
        var angles = constants.GetProperty("orbitAnglesByOrbit");
        List<BuildNode> result = [];
        foreach (var id in wanted)
        {
            if (!nodes.TryGetProperty(id.ToString(CultureInfo.InvariantCulture), out var p)
                || !p.TryGetProperty("group", out var groupId) || !groupId.TryGetInt32(out var groupNumber)) continue;
            // PoB exports 1-based group IDs and 0-based orbit and position indices.
            JsonElement group;
            if (groups.ValueKind == JsonValueKind.Array)
            {
                if (groupNumber < 1 || groupNumber > groups.GetArrayLength()) continue;
                group = groups[groupNumber - 1];
            }
            else if (!groups.TryGetProperty(groupNumber.ToString(CultureInfo.InvariantCulture), out group)) continue;
            var x = group.GetProperty("x").GetDouble();
            var y = group.GetProperty("y").GetDouble();
            if (p.TryGetProperty("orbit", out var orbitProp) && p.TryGetProperty("orbitIndex", out var indexProp)
                && orbitProp.TryGetInt32(out var orbit) && indexProp.TryGetInt32(out var index)
                && orbit >= 0 && orbit < radii.GetArrayLength() && orbit < angles.GetArrayLength()
                && angles[orbit].ValueKind == JsonValueKind.Array && index >= 0 && index < angles[orbit].GetArrayLength())
            {
                var theta = angles[orbit][index].GetDouble();
                x += radii[orbit].GetDouble() * Math.Sin(theta);
                y -= radii[orbit].GetDouble() * Math.Cos(theta);
            }
            var links = p.TryGetProperty("connections", out var connections)
                ? connections.EnumerateArray().Select(c => c.GetProperty("id").GetInt32()).Where(wanted.Contains).ToArray() : [];
            var description = p.TryGetProperty("stats", out var stats)
                ? string.Join("\n", stats.EnumerateArray().Select(s => s.GetString())) : "";
            result.Add(new BuildNode(id, p.GetProperty("name").GetString() ?? id.ToString(CultureInfo.InvariantCulture),
                description, x, y, links));
        }
        return result.ToArray();
    }
}
