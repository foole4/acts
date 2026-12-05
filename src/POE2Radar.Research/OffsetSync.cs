using System.Text.RegularExpressions;
using POE2Radar.Core;
using POE2Radar.Core.Game;

namespace POE2Radar.Research;

/// <summary>
/// Re-pins every <c>Poe2Offsets.cs</c> field that has a unique live shape while the character is
/// simply standing in a zone, then writes those values back. Fields that need another screen
/// (atlas, inventory, map toggle, a known HP value) are left untouched.
/// Exit 0 = file updated, 2 = already current, 1 = chain not found or the file could not be written.
/// </summary>
internal static class OffsetSync
{
    private static readonly byte?[] CmpRipRbp = [0x48, 0x39, 0x2D, null, null, null, null];

    public readonly record struct Field(string ClassName, string Name, int Value, string Note);

    public static nint LocatedInGameState { get; private set; }
    public static nint LocatedAreaInstance { get; private set; }
    public static nint LocatedLocalPlayer { get; private set; }

    public static int Run(ProcessHandle process, MemoryReader reader, string? offsetsFile)
    {
        var path = offsetsFile ?? Path.Combine("src", "POE2Radar.Core", "Game", "Poe2Offsets.cs");
        if (!File.Exists(path))
        {
            Console.Error.WriteLine($"Offsets file not found: {path}");
            return 1;
        }

        Console.WriteLine("\n=== OFFSET SYNC ===");
        Console.WriteLine("Standing in a zone is required. Only fields with one live match are written.\n");

        if (!TryFindChain(process, reader, out var igs, out var ai, out var lp, out var aiOff, out var lpOff))
        {
            Console.WriteLine("No player chain. Enter a zone (not login / character select) and run again.");
            return 1;
        }
        LocatedInGameState = igs;
        LocatedAreaInstance = ai;
        LocatedLocalPlayer = lp;

        Console.WriteLine($"Chain  InGameState 0x{igs:X}  AreaInstance 0x{ai:X}  LocalPlayer 0x{lp:X}");
        Console.WriteLine($"       AreaInstanceData 0x{aiOff:X}   LocalPlayer 0x{lpOff:X}   {ReadMeta(reader, lp)}");

        var found = new List<Field>
        {
            new("InGameState", "AreaInstanceData", aiOff, "player chain"),
            new("AreaInstance", "LocalPlayer", lpOff, "Metadata/Characters"),
        };

        int? areaInfoOff = null;
        if (TryAreaInfo(reader, ai, out var infoOff, out var code, out var name))
        {
            areaInfoOff = infoOff;
            found.Add(new("AreaInstance", "AreaInfoPtr", infoOff, $"code '{code}'"));
            Console.WriteLine($"Area    +0x{infoOff:X} -> {code} / {name}");
            if (TryInnerString(reader, Ptr(reader, ai + infoOff), Poe2.AreaInfo.Code, code))
                found.Add(new("AreaInfo", "Code", Poe2.AreaInfo.Code, "row still starts with the code"));
            if (TryInnerString(reader, Ptr(reader, ai + infoOff), Poe2.AreaInfo.Name, name))
                found.Add(new("AreaInfo", "Name", Poe2.AreaInfo.Name, "display name"));
        }
        else Console.WriteLine("Area    code not uniquely found — AreaInfoPtr left unchanged");

        if (TryServerData(reader, ai, lp, lpOff, out var sdOff))
        {
            found.Add(new("AreaInstance", "ServerDataPtr", sdOff, "*(ServerData+0x20) == player, or same block gap"));
            Console.WriteLine($"Server  +0x{sdOff:X}");
        }
        else Console.WriteLine("Server  not uniquely found — ServerDataPtr left unchanged");

        var maps = FindEntityMaps(reader, ai, lp);
        var awake = maps.Where(m => m.HasPlayer).OrderByDescending(m => m.Size).ToList();
        var other = maps.Where(m => !m.HasPlayer).OrderByDescending(m => m.Size).ToList();
        if (awake.Count > 0)
        {
            found.Add(new("AreaInstance", "AwakeEntities", awake[0].Offset, $"size {awake[0].Size}, holds the player"));
            Console.WriteLine($"Awake   +0x{awake[0].Offset:X}  size={awake[0].Size}");
        }
        else Console.WriteLine("Awake   no entity map contains the player — left unchanged");
        if (other.Count > 0)
        {
            found.Add(new("AreaInstance", "SleepingEntities", other[0].Offset, $"size {other[0].Size}"));
            Console.WriteLine($"Sleep   +0x{other[0].Offset:X}  size={other[0].Size}");
        }
        else Console.WriteLine("Sleep   no second entity map — left unchanged");

        if (TryTerrain(reader, ai, out var terrainOff, out var tiles))
        {
            found.Add(new("AreaInstance", "TerrainMetadata", terrainOff, tiles));
            Console.WriteLine($"Terrain +0x{terrainOff:X}  {tiles}");
        }
        else Console.WriteLine("Terrain no consistent grid — TerrainMetadata left unchanged");

        ConsiderShiftedScalar(reader, ai, "CurrentAreaLevel", Poe2.AreaInstance.CurrentAreaLevel,
            areaInfoOff, found, static v => v is >= 1 and <= 100, out var levelNote);
        Console.WriteLine("Level   " + levelNote);
        ConsiderShiftedScalar(reader, ai, "CurrentAreaHash", Poe2.AreaInstance.CurrentAreaHash,
            areaInfoOff, found, static v => v is not 0 and not -1, out var hashNote);
        Console.WriteLine("Hash    " + hashNote);

        if (TryUniquePointer(reader, igs, 0x100, 0x600, Poe2.InGameState.UiRoot, out var uiOff, IsUiRoot))
        {
            found.Add(new("InGameState", "UiRoot", uiOff, "UiElement self-pointer"));
            Console.WriteLine($"UiRoot  +0x{uiOff:X}");
        }
        else Console.WriteLine("UiRoot  not unique — left unchanged");

        if (TryUniquePointer(reader, igs, 0x100, 0x600, Poe2.InGameState.Camera, out var camOff, IsCamera))
        {
            found.Add(new("InGameState", "Camera", camOff, "zoom 1.0"));
            Console.WriteLine($"Camera  +0x{camOff:X}");
        }
        else Console.WriteLine("Camera  not unique — left unchanged");

        // These two are the shape the chain search itself required. A hit means they still match.
        found.Add(new("Entity", "EntityDetailsPtr", Poe2.Entity.EntityDetailsPtr, "required to read the player path"));
        found.Add(new("Entity", "ComponentList", Poe2.Entity.ComponentList, "required to recognise the player entity"));
        if (StructurallyGameState(process, reader))
        {
            found.Add(new("GameState", "States", Poe2.GameState.States, "slot array still looks like game states"));
            found.Add(new("GameState", "StateSlotStride", Poe2.GameState.StateSlotStride, "slot array still looks like game states"));
            found.Add(new("GameState", "StateSlotCount", Poe2.GameState.StateSlotCount, "slot array still looks like game states"));
            found.Add(new("GameState", "CurrentStatePtr", Poe2.GameState.CurrentStatePtr, "used by the chain walk"));
        }

        var writeCode = Write(path, found, out var report);
        Console.WriteLine(report);
        if (writeCode == 0)
        {
            var src = File.ReadAllText(path);
            var touched = found.Select(f => f.ClassName + "." + f.Name).ToHashSet(StringComparer.Ordinal);
            Console.WriteLine("--- left unchanged (not visible from a zone scan alone) ---");
            foreach (var group in ListConsts(src).Where(c => !touched.Contains(c.ClassName + "." + c.Name)).GroupBy(c => c.ClassName))
                Console.WriteLine($"  {group.Key}: {group.Count()}  ({string.Join(", ", group.Select(c => c.Name))})");
            Console.WriteLine();
        }
        return writeCode;
    }

    public static bool Locate(ProcessHandle process, MemoryReader reader)
    {
        if (!TryFindChain(process, reader, out var igs, out var ai, out var lp, out _, out _)) return false;
        LocatedInGameState = igs;
        LocatedAreaInstance = ai;
        LocatedLocalPlayer = lp;
        return true;
    }

    /// <summary>Writes discovered fields. 0 = file changed, 2 = nothing to change, 1 = error.</summary>
    public static int Write(string path, IReadOnlyList<Field> found, out string report)
    {
        report = "";
        if (!File.Exists(path)) { report = "Offsets file not found: " + path; return 1; }
        var src = File.ReadAllText(path);
        var changes = new List<string>();
        var same = new List<string>();
        foreach (var field in found.DistinctBy(f => f.ClassName + "." + f.Name))
        {
            if (!TryReadConst(src, field.ClassName, field.Name, out var oldHex, out var old))
            {
                changes.Add($"  missing {field.ClassName}.{field.Name}");
                continue;
            }
            if (old == field.Value)
            {
                same.Add($"  {field.ClassName}.{field.Name} = {oldHex}  ({field.Note})");
                continue;
            }
            if (!TryReplaceConst(ref src, field.ClassName, field.Name, field.Value, oldHex.Length))
            {
                report = $"Could not rewrite {field.ClassName}.{field.Name}.";
                return 1;
            }
            changes.Add($"  {field.ClassName}.{field.Name}  {oldHex} -> 0x{field.Value:X}  ({field.Note})");
        }
        var real = changes.Where(c => c.Contains("->", StringComparison.Ordinal)).ToList();
        var sb = new System.Text.StringBuilder();
        sb.AppendLine(real.Count == 0 ? "Записано: без изменений, значения уже совпали." : "Записано:");
        foreach (var line in real) sb.AppendLine(line);
        sb.AppendLine(same.Count == 0 ? "Уже совпадали: нет" : "Уже совпадали:");
        foreach (var line in same) sb.AppendLine(line);
        report = sb.ToString().TrimEnd();
        if (real.Count == 0) return 2;
        File.WriteAllText(path, src);
        return 0;
    }

    private static void ConsiderShiftedScalar(MemoryReader reader, nint ai, string name, int committed,
        int? areaInfoOff, List<Field> found, Func<int, bool> plausible, out string note)
    {
        if (!reader.TryReadStruct<int>(ai + committed, out var atOld)) atOld = 0;
        var delta = areaInfoOff is int info ? info - Poe2.AreaInstance.AreaInfoPtr : 0;
        var shifted = committed + delta;
        reader.TryReadStruct<int>(ai + shifted, out var atNew);
        if (delta == 0 && plausible(atOld))
        {
            found.Add(new("AreaInstance", name, committed, "still plausible at the saved offset"));
            note = $"+0x{committed:X} still plausible";
            return;
        }
        if (delta != 0 && shifted is >= 0 and <= 0x400 && plausible(atNew) && !plausible(atOld))
        {
            found.Add(new("AreaInstance", name, shifted, $"moved with AreaInfo by {(delta >= 0 ? "+" : "-")}0x{Math.Abs(delta):X}"));
            note = $"+0x{committed:X} no longer fits; +0x{shifted:X} does";
            return;
        }
        note = $"not unique (saved +0x{committed:X}={(uint)atOld}, shifted +0x{shifted:X}={(uint)atNew}) — left unchanged";
    }

    private static bool TryFindChain(ProcessHandle process, MemoryReader reader,
        out nint igs, out nint ai, out nint lp, out int aiOff, out int lpOff)
    {
        igs = ai = lp = 0;
        aiOff = lpOff = 0;
        var bestScore = -1;
        foreach (var root in GameStateRoots(process, reader))
        {
            foreach (var state in StatePointers(reader, root))
            {
                var igsBlock = new byte[0x800];
                if (reader.TryReadBytes(state, igsBlock) <= 0) continue;
                for (var aOff = 0; aOff + 8 <= igsBlock.Length; aOff += 8)
                {
                    var area = (nint)BitConverter.ToInt64(igsBlock, aOff);
                    if (!Plausible(area)) continue;
                    var aiBlock = new byte[0xA00];
                    if (reader.TryReadBytes(area, aiBlock) <= 0) continue;
                    for (var pOff = 0; pOff + 8 <= aiBlock.Length; pOff += 8)
                    {
                        var player = (nint)BitConverter.ToInt64(aiBlock, pOff);
                        if (!Plausible(player)) continue;
                        if (!Plausible(Ptr(reader, player + Poe2.Entity.EntityDetailsPtr))) continue;
                        if (!Plausible(Ptr(reader, player + Poe2.Entity.ComponentList))) continue;
                        var meta = ReadMeta(reader, player);
                        if (!meta.StartsWith("Metadata/Characters/", StringComparison.Ordinal)) continue;

                        var score = 1000 - Math.Abs(pOff - Poe2.AreaInstance.LocalPlayer);
                        if (TryAreaInfo(reader, area, out _, out _, out _)) score += 10000;
                        if (score <= bestScore) continue;
                        bestScore = score;
                        igs = state;
                        ai = area;
                        lp = player;
                        aiOff = aOff;
                        lpOff = pOff;
                    }
                }
            }
        }
        return lp != 0;
    }

    private static bool TryAreaInfo(MemoryReader reader, nint ai, out int off, out string code, out string name)
    {
        off = 0;
        code = name = "";
        var hits = new List<(int Off, string Code, string Name)>();
        for (var o = 0; o <= 0x200; o += 8)
        {
            var info = Ptr(reader, ai + o);
            if (info == 0) continue;
            var str = Ptr(reader, info + Poe2.AreaInfo.Code);
            if (str == 0) continue;
            var c = reader.ReadStringUtf16(str, 40);
            if (!AsciiToken(c)) continue;
            var n = "";
            var namePtr = Ptr(reader, info + Poe2.AreaInfo.Name);
            if (namePtr != 0)
            {
                var candidate = reader.ReadStringUtf16(namePtr, 60);
                if (Printable(candidate)) n = candidate;
            }
            hits.Add((o, c, n));
        }
        var named = hits.Where(h => h.Name.Length > 0).ToList();
        var pool = named.Count > 0 ? named : hits;
        if (pool.Count == 0) return false;
        var pick = pool.FirstOrDefault(h => h.Off == Poe2.AreaInstance.AreaInfoPtr);
        if (pick.Code is null)
            pick = pool.Count == 1 ? pool[0] : default;
        if (string.IsNullOrEmpty(pick.Code)) return false;
        off = pick.Off;
        code = pick.Code;
        name = pick.Name;
        return true;
    }

    private static bool TryServerData(MemoryReader reader, nint ai, nint lp, int lpOff, out int off)
    {
        off = 0;
        // *(object+0x20) == player also matches a neighbour of ServerData. Require the inventory list.
        var hits = new List<int>();
        for (var o = 0; o + 8 <= 0xA00; o += 8)
        {
            var sd = Ptr(reader, ai + o);
            if (sd == 0 || sd == lp) continue;
            if (OwnsInventories(reader, sd)) hits.Add(o);
        }
        if (hits.Contains(Poe2.AreaInstance.ServerDataPtr)) { off = Poe2.AreaInstance.ServerDataPtr; return true; }
        var gap = lpOff - 0x20;
        if (hits.Contains(gap)) { off = gap; return true; }
        if (hits.Count == 1) { off = hits[0]; return true; }
        return false;
    }

    private static bool OwnsInventories(MemoryReader reader, nint server)
    {
        if (!reader.TryReadStruct<StdVector>(server + Poe2.ServerData.PlayerServerDataVec, out var players)) return false;
        var span = (long)players.Last - (long)players.First;
        if (players.First == 0 || span < 8 || span > 0x4000) return false;
        var sd = Ptr(reader, players.First);
        if (sd == 0 || !reader.TryReadStruct<StdVector>(sd + Poe2.ServerData.PlayerInventoriesVec, out var inv)) return false;
        var bytes = (long)inv.Last - (long)inv.First;
        if (inv.First == 0 || bytes <= 0 || bytes % 0x18 != 0) return false;
        var count = (int)(bytes / 0x18);
        if (count is < 2 or > 400) return false;
        var good = 0;
        for (var i = 0; i < Math.Min(count, 8); i++)
        {
            var rec = inv.First + i * 0x18;
            var p0 = Ptr(reader, rec + 0x08);
            var p1 = Ptr(reader, rec + 0x10);
            if (p0 != 0 && p1 == p0 - 0x10) good++;
        }
        return good >= 1;
    }

    private readonly record struct MapHit(int Offset, int Size, bool HasPlayer);

    private static List<MapHit> FindEntityMaps(MemoryReader reader, nint ai, nint player)
    {
        var hits = new List<MapHit>();
        for (var off = 0x400; off <= 0xC00; off += 8)
        {
            var head = Ptr(reader, ai + off);
            if (head == 0) continue;
            if (!reader.TryReadStruct<int>(ai + off + 8, out var size) || size is < 1 or > 100000) continue;
            var (sample, hasPlayer) = WalkMap(reader, head, player);
            if (sample.Length == 0 && !hasPlayer) continue;
            hits.Add(new MapHit(off, size, hasPlayer));
        }
        return hits;
    }

    private static (string Sample, bool HasPlayer) WalkMap(MemoryReader reader, nint head, nint player)
    {
        var sample = "";
        var hasPlayer = false;
        var node = Ptr(reader, head + Poe2.StdMapNode.Parent);
        var seen = new HashSet<nint>();
        var stack = new Stack<nint>();
        if (node != 0) stack.Push(node);
        while (stack.Count > 0 && seen.Count < 4000)
        {
            node = stack.Pop();
            if (!seen.Add(node)) continue;
            var ent = Ptr(reader, node + Poe2.StdMapNode.ValueEntityPtr);
            if (ent == player) hasPlayer = true;
            if (sample.Length == 0 && ent != 0)
            {
                var meta = ReadMeta(reader, ent);
                if (meta.StartsWith("Metadata/", StringComparison.Ordinal)) sample = meta;
            }
            var left = Ptr(reader, node + Poe2.StdMapNode.Left);
            var right = Ptr(reader, node + Poe2.StdMapNode.Right);
            if (left != 0) stack.Push(left);
            if (right != 0) stack.Push(right);
        }
        return (sample, hasPlayer);
    }

    private static bool TryTerrain(MemoryReader reader, nint ai, out int off, out string detail)
    {
        off = 0;
        detail = "";
        var hits = new List<(int Off, string Detail)>();
        for (var o = 0x400; o <= 0x1200; o += 8)
        {
            if (!TerrainConsistent(reader, ai + o, out var text)) continue;
            hits.Add((o, text));
        }
        if (hits.Count == 0) return false;
        var keep = hits.FirstOrDefault(h => h.Off == Poe2.AreaInstance.TerrainMetadata);
        if (keep.Detail is null)
            keep = hits.Count == 1 ? hits[0] : default;
        if (keep.Detail is null) return false;
        off = keep.Off;
        detail = keep.Detail;
        return true;
    }

    private static bool TerrainConsistent(MemoryReader reader, nint b, out string detail)
    {
        detail = "";
        if (!reader.TryReadStruct<long>(b + Poe2.Terrain.TotalTiles, out var tilesX)) return false;
        if (!reader.TryReadStruct<long>(b + Poe2.Terrain.TotalTiles + 8, out var tilesY)) return false;
        if (tilesX is < 1 or > 4096 || tilesY is < 1 or > 4096) return false;
        var vecStart = Ptr(reader, b + Poe2.Terrain.GridWalkableData);
        var vecEnd = Ptr(reader, b + Poe2.Terrain.GridWalkableData + 8);
        if (vecStart == 0 || vecEnd <= vecStart) return false;
        var bytes = (long)(vecEnd - vecStart);
        if (bytes is < 0x400 or > 0x4000000) return false;
        if (!reader.TryReadStruct<int>(b + Poe2.Terrain.BytesPerRow, out var bpr) || bpr is < 4 or > 8192) return false;
        var cellsPerRow = bpr * 2L;
        var expected = tilesX * Poe2.Terrain.TileGridCells;
        if (Math.Abs(cellsPerRow - expected) > 1 || bytes % bpr != 0) return false;
        if (bytes / bpr != tilesY * Poe2.Terrain.TileGridCells) return false;
        detail = $"tiles {tilesX}x{tilesY}, bytesPerRow {bpr}";
        return true;
    }

    private static bool TryUniquePointer(MemoryReader reader, nint baseAddr, int lo, int hi, int committed,
        out int off, Func<MemoryReader, nint, bool> shape)
    {
        off = 0;
        var hits = new List<int>();
        for (var o = lo; o <= hi; o += 8)
        {
            var p = Ptr(reader, baseAddr + o);
            if (p != 0 && shape(reader, p)) hits.Add(o);
        }
        if (hits.Contains(committed)) { off = committed; return true; }
        if (hits.Count != 1) return false;
        off = hits[0];
        return true;
    }

    private static bool IsUiRoot(MemoryReader reader, nint ui) => Ptr(reader, ui + Poe2.UiElement.Self) == ui;

    private static bool IsCamera(MemoryReader reader, nint cam)
        => reader.TryReadStruct<float>(cam + Poe2.Camera.Zoom, out var z) && Math.Abs(z - 1f) < 0.001f;

    private static bool TryInnerString(MemoryReader reader, nint info, int off, string expected)
    {
        if (info == 0 || expected.Length == 0) return false;
        var p = Ptr(reader, info + off);
        return p != 0 && reader.ReadStringUtf16(p, 60) == expected;
    }

    private static IEnumerable<(string ClassName, string Name)> ListConsts(string src)
    {
        var className = "(file)";
        var depth = 0;
        var lineComment = false;
        var blockComment = false;
        var classRx = new Regex(@"static class (\w+)");
        var constRx = new Regex(@"public const int (\w+)\s*=");
        var i = 0;
        while (i < src.Length)
        {
            var c = src[i];
            var n = i + 1 < src.Length ? src[i + 1] : '\0';
            if (lineComment) { if (c == '\n') lineComment = false; i++; continue; }
            if (blockComment) { if (c == '*' && n == '/') { blockComment = false; i += 2; continue; } i++; continue; }
            if (c == '/' && n == '/') { lineComment = true; i += 2; continue; }
            if (c == '/' && n == '*') { blockComment = true; i += 2; continue; }
            if (c == '{') { depth++; i++; continue; }
            if (c == '}')
            {
                depth--;
                if (depth <= 1) className = "(file)";
                i++;
                continue;
            }
            var rest = src[i..];
            var cls = classRx.Match(rest);
            if (cls.Success && cls.Index == 0) { className = cls.Groups[1].Value; i += cls.Length; continue; }
            var con = constRx.Match(rest);
            if (con.Success && con.Index == 0)
            {
                yield return (className, con.Groups[1].Value);
                i += con.Length;
                continue;
            }
            i++;
        }
    }

    private static bool TryReadConst(string src, string className, string field, out string hex, out int value)
    {
        hex = "";
        value = 0;
        var body = SliceClass(src, className);
        if (body.Length == 0) return false;
        var m = Regex.Match(body, $@"public const int {field}\s*=\s*(0x[0-9A-Fa-f]+|\d+)");
        if (!m.Success) return false;
        hex = m.Groups[1].Value;
        if (hex.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
            return int.TryParse(hex[2..], System.Globalization.NumberStyles.HexNumber, null, out value);
        return int.TryParse(hex, out value);
    }

    private static bool TryReplaceConst(ref string src, string className, string field, int value, int hexWidth)
    {
        var bodyStart = ClassBodyStart(src, className);
        if (bodyStart < 0) return false;
        var body = SliceClass(src, className);
        var m = Regex.Match(body, $@"(public const int {field}\s*=\s*)(0x[0-9A-Fa-f]+|\d+)");
        if (!m.Success) return false;
        var oldTok = m.Groups[2].Value;
        string text;
        if (oldTok.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
        {
            var width = Math.Max(1, hexWidth >= 2 ? hexWidth - 2 : 1);
            text = "0x" + value.ToString("X").PadLeft(width, '0');
        }
        else text = value.ToString();
        var abs = bodyStart + m.Index + m.Groups[1].Length;
        src = src[..abs] + text + src[(abs + (m.Length - m.Groups[1].Length))..];
        return true;
    }

    private static int ClassBodyStart(string src, string className)
    {
        var marker = $"static class {className}";
        var at = src.IndexOf(marker, StringComparison.Ordinal);
        if (at < 0) return -1;
        return src.IndexOf('{', at);
    }

    private static string SliceClass(string src, string className)
    {
        var i = ClassBodyStart(src, className);
        if (i < 0) return "";
        var depth = 0;
        var lineComment = false;
        var blockComment = false;
        for (var p = i; p < src.Length; p++)
        {
            var c = src[p];
            var n = p + 1 < src.Length ? src[p + 1] : '\0';
            if (lineComment) { if (c == '\n') lineComment = false; continue; }
            if (blockComment) { if (c == '*' && n == '/') { blockComment = false; p++; } continue; }
            if (c == '/' && n == '/') { lineComment = true; p++; continue; }
            if (c == '/' && n == '*') { blockComment = true; p++; continue; }
            if (c == '{') depth++;
            else if (c == '}')
            {
                depth--;
                if (depth == 0) return src[i..(p + 1)];
            }
        }
        return "";
    }

    private static bool StructurallyGameState(ProcessHandle process, MemoryReader reader)
        => GameStateRoots(process, reader).Count > 0;

    private static List<nint> GameStateRoots(ProcessHandle process, MemoryReader reader)
    {
        var slots = new List<nint>();
        foreach (var (secBase, bytes) in AobScanner.ReadExecutableSections(process, reader))
            foreach (var off in AobScanner.FindPattern(bytes, CmpRipRbp))
            {
                var slot = AobScanner.ResolveRipRelative(secBase, off, 3, 7, bytes);
                if (Plausible(slot)) slots.Add(slot);
            }
        var roots = new List<nint>();
        foreach (var slot in slots.Distinct())
        {
            var gs = Ptr(reader, slot);
            if (gs == 0) continue;
            var seen = new HashSet<nint>();
            for (var i = 0; i < Poe2.GameState.StateSlotCount; i++)
            {
                var p = Ptr(reader, gs + Poe2.GameState.States + i * Poe2.GameState.StateSlotStride);
                if (p != 0) seen.Add(p);
            }
            if (seen.Count >= 6) roots.Add(gs);
        }
        return roots;
    }

    private static IEnumerable<nint> StatePointers(MemoryReader reader, nint gs)
    {
        var seen = new HashSet<nint>();
        var vec = Ptr(reader, gs + Poe2.GameState.CurrentStatePtr);
        if (vec != 0 && Ptr(reader, vec) is var first && first != 0) seen.Add(first);
        for (var i = 0; i < Poe2.GameState.StateSlotCount; i++)
        {
            var p = Ptr(reader, gs + Poe2.GameState.States + i * Poe2.GameState.StateSlotStride);
            if (p != 0) seen.Add(p);
        }
        return seen;
    }

    private static string ReadMeta(MemoryReader reader, nint entity)
    {
        var details = Ptr(reader, entity + Poe2.Entity.EntityDetailsPtr);
        if (details == 0) return "";
        return ReadStdWString(reader, details + Poe2.EntityDetails.Name);
    }

    private static string ReadStdWString(MemoryReader reader, nint addr)
    {
        if (!reader.TryReadStruct<int>(addr + 0x10, out var len) || len <= 0 || len > 1024) return "";
        if (len < 8) return reader.ReadStringUtf16(addr, len);
        var ptr = Ptr(reader, addr);
        return ptr == 0 ? "" : reader.ReadStringUtf16(ptr, len);
    }

    private static bool AsciiToken(string s)
        => s.Length is >= 3 and <= 40 && s.All(c => c is (>= '0' and <= '9') or (>= 'A' and <= 'Z') or (>= 'a' and <= 'z') or '_' or '-');

    private static bool Printable(string s)
        => s.Length is >= 3 and <= 48 && s.All(c => c is >= ' ' and <= '~');

    private static bool Plausible(nint p) => p >= 0x10000 && p < 0x7FFFFFFFFFFF;

    private static nint Ptr(MemoryReader reader, nint addr)
        => reader.TryReadStruct<nint>(addr, out var p) && Plausible(p) ? p : 0;
}
