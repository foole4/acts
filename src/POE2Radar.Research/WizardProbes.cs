using POE2Radar.Core;
using POE2Radar.Core.Game;

namespace POE2Radar.Research;

/// <summary>
/// Screen-specific offset probes. Each one writes a field only when a single shape matches.
/// </summary>
internal static class WizardProbes
{
    public static List<OffsetSync.Field> Inventory(MemoryReader reader, nint area, List<string> log)
    {
        var found = new List<OffsetSync.Field>();
        nint server = 0;
        var serverOff = -1;
        for (var off = 0; off <= 0xA00; off += 8)
        {
            var sd = Ptr(reader, area + off);
            if (sd == 0) continue;
            if (FindServerStruct(reader, sd, out _)) { server = sd; serverOff = off; break; }
        }
        if (server == 0)
        {
            log.Add("Инвентарь не найден. Откройте его, чтобы в нём были предметы, и прочитайте снова.");
            return found;
        }
        log.Add($"ServerData +0x{serverOff:X}");
        if (!FindServerStruct(reader, server, out var structOff)) return found;
        found.Add(new("ServerData", "PlayerServerDataVec", structOff, "vector whose first entry owns the inventories"));

        if (!reader.TryReadStruct<StdVector>(server + structOff, out var players)) return found;
        var sdStruct = Ptr(reader, players.First);
        var (invOff, invVec, invCount) = FindInventories(reader, sdStruct);
        if (invOff < 0)
        {
            log.Add("Список инвентарей не совпал с известной формой.");
            return found;
        }
        found.Add(new("ServerData", "PlayerInventoriesVec", invOff, $"{invCount} inventories"));
        found.Add(new("ServerData", "InvArrayStride", 0x18, "record stride used to recognise the list"));
        found.Add(new("ServerData", "InvArrayId", 0x00, "inventory id"));
        found.Add(new("ServerData", "InvArrayPtr", 0x08, "inventory pointer"));
        log.Add($"Инвентарей: {invCount}, вектор +0x{invOff:X}");

        var itemOffs = new Dictionary<int, int>();
        var boxOffs = new Dictionary<int, int>();
        for (var i = 0; i < invCount; i++)
        {
            var rec = invVec.First + i * 0x18;
            var inv = Ptr(reader, rec + 0x08);
            if (inv == 0) continue;
            if (!TryItems(reader, inv, out var listOff, out var slots, out var itemHits)) continue;
            if (itemHits <= 0) continue;
            itemOffs[listOff] = itemOffs.GetValueOrDefault(listOff) + 1;
            if (TryBoxes(reader, inv, slots, out var boxOff))
                boxOffs[boxOff] = boxOffs.GetValueOrDefault(boxOff) + 1;
        }
        if (itemOffs.Count == 1)
        {
            var off = itemOffs.Keys.First();
            found.Add(new("Inventory", "ItemListVec", off, "vector of item slots"));
            found.Add(new("InventoryItem", "Item", 0x00, "slot points at Metadata/Items"));
            log.Add($"Список предметов +0x{off:X}");
        }
        else log.Add(itemOffs.Count == 0
            ? "В открытых сумках нет предметов — положите что-нибудь в инвентарь."
            : "Смещение списка предметов неоднозначно, не записано.");
        DescribeBags(reader, invVec, invCount, itemOffs.Count == 1 ? itemOffs.Keys.First() : Poe2.Inventory.ItemListVec, log, found);
        if (boxOffs.Count == 1)
        {
            var off = boxOffs.Keys.First();
            found.Add(new("Inventory", "TotalBoxesX", off, "columns"));
            found.Add(new("Inventory", "TotalBoxesY", off + 4, "rows"));
            log.Add($"Размер сетки +0x{off:X}");
        }
        return found;
    }

    public static List<OffsetSync.Field> Map(MemoryReader reader, nint igs, List<string> log)
    {
        var found = new List<OffsetSync.Field>();
        var root = UiRoot(reader, igs, log);
        if (root == 0) return found;
        var hits = new Dictionary<int, int>();
        foreach (var el in Walk(reader, root, 20000))
        {
            var buf = new byte[0x480];
            if (reader.TryReadBytes(el, buf) < 0x400) continue;
            for (var off = 0x200; off + 0x3C <= buf.Length; off += 4)
            {
                var x = BitConverter.ToSingle(buf, off);
                var y = BitConverter.ToSingle(buf, off + 4);
                if (x != 0f || Math.Abs(y + 20f) > 0.01f) continue;
                var zoom = BitConverter.ToSingle(buf, off + 0x38);
                if (zoom is < 0.2f or > 2.5f) continue;
                hits[off] = hits.GetValueOrDefault(off) + 1;
            }
        }
        var good = hits.Where(kv => kv.Value >= 2).OrderByDescending(kv => kv.Value).ToList();
        if (good.Count == 0)
        {
            log.Add("Карта не найдена. Откройте внутриигровую карту (не атлас) и прочитайте снова.");
            return found;
        }
        if (good.Count > 1 && good[0].Value == good[1].Value && good[0].Key != Poe2.MapUiElement.DefaultShift)
        {
            log.Add("Несколько похожих смещений карты, ни одно не записано.");
            return found;
        }
        var def = good[0].Key;
        if (good.Any(g => g.Key == Poe2.MapUiElement.DefaultShift)) def = Poe2.MapUiElement.DefaultShift;
        found.Add(new("MapUiElement", "DefaultShift", def, "(0,-20)"));
        found.Add(new("MapUiElement", "Shift", def - 8, "8 bytes before DefaultShift"));
        found.Add(new("MapUiElement", "Zoom", def + 0x38, "zoom float"));
        log.Add($"Карта: DefaultShift +0x{def:X}, совпадений {hits[def]}");
        return found;
    }

    public static List<OffsetSync.Field> Atlas(MemoryReader reader, nint igs, List<string> log)
    {
        var found = new List<OffsetSync.Field>();
        var ui = Ptr(reader, igs + Poe2.InGameState.UiRoot);
        if (ui == 0 || Ptr(reader, ui + Poe2.UiElement.Self) != ui)
            ui = UiRoot(reader, igs, log);
        if (ui == 0) return found;
        var scanRoot = Ptr(reader, ui + Poe2.UiElement.Parent);
        if (scanRoot == 0) scanRoot = ui;

        var byVt = new Dictionary<nint, List<nint>>();
        foreach (var el in Walk(reader, scanRoot, 200000))
        {
            var vt = Ptr(reader, el);
            if (vt == 0) continue;
            if (!byVt.TryGetValue(vt, out var list)) byVt[vt] = list = new List<nint>();
            list.Add(el);
        }

        (int distinct, int inRange) Score(IReadOnlyList<nint> bases, int off)
        {
            var coords = new HashSet<(int, int)>();
            var inRange = 0;
            foreach (var el in bases)
            {
                if (!reader.TryReadStruct<int>(el + off, out var x) || !reader.TryReadStruct<int>(el + off + 4, out var y)) continue;
                if (x is < -64 or > 64 || y is < 0 or > 192) continue;
                inRange++;
                coords.Add((x, y));
            }
            return (coords.Count, inRange);
        }

        var bestVt = (nint)0;
        var bestOff = -1;
        var bestHop = 0;
        var bestDistinct = 0;
        var bestCount = 0;

        // A real node has its own coordinate. Score a spread of the whole class and reject a class
        // whose pairs repeat: 2363 widgets with only ~286 different coordinates is not the atlas.
        void Consider(nint vt, int classCount, IReadOnlyList<nint> scored, int off, int hop)
        {
            var (distinct, inRange) = Score(scored, off);
            if (scored.Count == 0 || inRange < scored.Count * 0.5 || distinct < 200 || distinct * 4 < inRange * 3) return;
            var scaled = (int)(distinct * (long)classCount / scored.Count);
            if (scaled * 10 < classCount * 7 || distinct <= bestDistinct) return;
            bestDistinct = distinct;
            bestOff = off;
            bestHop = hop;
            bestVt = vt;
            bestCount = classCount;
        }

        static List<nint> Spread(List<nint> list)
        {
            var step = Math.Max(1, list.Count / 800);
            var sample = new List<nint>(Math.Min(list.Count, 800));
            for (var i = 0; i < list.Count && sample.Count < 800; i += step) sample.Add(list[i]);
            return sample;
        }

        foreach (var (vt, list) in byVt)
        {
            if (list.Count is < 200 or > 4000) continue;
            Consider(vt, list.Count, Spread(list), Poe2.AtlasNode.GridPos, 0);
        }

        if (bestOff < 0)
        {
            foreach (var (vt, list) in byVt)
            {
                if (list.Count is < 200 or > 4000) continue;
                var sample = Spread(list);
                for (var off = 0x100; off <= 0x480; off += 4)
                    Consider(vt, list.Count, sample, off, 0);
                foreach (var hop in new[] { 0x10, 0x18, 0x20, 0x28, 0x30 })
                {
                    var bases = new List<nint>(sample.Count);
                    foreach (var el in sample)
                    {
                        var p = Ptr(reader, el + hop);
                        if (p != 0) bases.Add(p);
                    }
                    if (bases.Count < sample.Count * 0.8) continue;
                    for (var off = 0x100; off <= 0x480; off += 4)
                        Consider(vt, list.Count, bases, off, hop);
                }
            }
        }

        if (bestOff < 0 || bestVt == 0)
        {
            log.Add("Координаты узлов не прочитались. Откройте атлас и нажмите «Прочитать» ещё раз. Смещение сетки не записано.");
            return [];
        }

        var parents = new Dictionary<nint, int>();
        foreach (var el in byVt[bestVt])
        {
            var p = Ptr(reader, el + Poe2.UiElement.Parent);
            if (p != 0) parents[p] = parents.GetValueOrDefault(p) + 1;
        }
        var canvas = parents.Count == 0 ? 0 : parents.OrderByDescending(kv => kv.Value).First().Key;
        var index = PanelIndex(reader, ui, canvas);
        var panel = index >= 0 ? ChildAt(reader, ui, index) : 0;
        var kids = panel != 0 ? ChildCount(reader, panel) : 0;
        var panelVisible = panel != 0 && FlagVisible(reader, panel);
        if (panelVisible)
        {
            found.Add(new("AtlasPanel", "UiRootChildIndex", index, "visible UiRoot child that owns the node canvas"));
            if (kids is > 0 and < 256)
                found.Add(new("AtlasPanel", "ExpectedChildCount", kids, "child count of that panel"));
        }
        var hopNote = "";
        if (bestHop == 0)
            found.Add(new("AtlasNode", "GridPos", bestOff, $"{bestDistinct} distinct coords, class size {bestCount}"));
        else
            hopNote = $", координаты лежат через +0x{bestHop:X} и в файл не пишутся: чтение находит их само";
        var panelNote = panelVisible ? $"панель child[{index}] ({kids} детей)"
            : index >= 0 ? $"child[{index}] сейчас скрыт, индекс не записан" : "панель среди детей корня не найдена, индекс не записан";
        log.Add($"Атлас: {panelNote}, сетка +0x{bestOff:X}{hopNote}, разных координат {bestDistinct} из класса {bestCount}.");
        return found;
    }

    private static nint ChildAt(MemoryReader reader, nint parent, int index)
    {
        var first = Ptr(reader, parent + Poe2.UiElement.Children);
        return first == 0 ? 0 : Ptr(reader, first + index * 8);
    }

    private static int PanelIndex(MemoryReader reader, nint uiRoot, nint node)
    {
        var cur = node;
        for (var hop = 0; hop < 48 && cur != 0; hop++)
        {
            var parent = Ptr(reader, cur + Poe2.UiElement.Parent);
            if (parent == uiRoot)
            {
                var n = ChildCount(reader, uiRoot);
                for (var i = 0; i < n; i++)
                    if (ChildAt(reader, uiRoot, i) == cur) return i;
                return -1;
            }
            if (parent == cur) break;
            cur = parent;
        }
        return -1;
    }

    public static List<OffsetSync.Field> Life(MemoryReader reader, nint player, int hp, int? mana, List<string> log)
    {
        var found = new List<OffsetSync.Field>();
        if (!reader.TryReadStruct<StdVector>(player + Poe2.Entity.ComponentList, out var vec))
        {
            log.Add("Список компонентов персонажа не прочитан.");
            return found;
        }
        var count = (int)((vec.Last - vec.First) / 8);
        if (count is <= 0 or > 256) { log.Add($"Список компонентов не похож на настоящий (count={count})."); return found; }

        nint life = 0;
        var healthOff = -1;
        for (var i = 0; i < count; i++)
        {
            var comp = Ptr(reader, vec.First + i * 8);
            if (comp == 0) continue;
            for (var off = 0x40; off <= 0x500; off += 4)
            {
                if (!reader.TryReadStruct<VitalStruct>(comp + off, out var vital)) continue;
                if (!vital.LooksValid() || vital.Current != hp) continue;
                life = comp;
                healthOff = off;
                break;
            }
            if (healthOff >= 0) break;
        }
        if (healthOff < 0)
        {
            log.Add("HP не найдено в компонентах персонажа. Проверьте число и что персонаж в зоне.");
            return found;
        }
        found.Add(new("Life", "Health", healthOff, $"current {hp}"));
        var delta = healthOff - Poe2.Life.Health;
        var manaOff = Poe2.Life.Mana + delta;
        var esOff = Poe2.Life.EnergyShield + delta;
        if (reader.TryReadStruct<VitalStruct>(life + manaOff, out var manaVital) && manaVital.LooksValid()
            && (mana is null || manaVital.Current == mana))
        {
            found.Add(new("Life", "Mana", manaOff, "moved with Health"));
            found.Add(new("Life", "EnergyShield", esOff, "moved with Health"));
            log.Add($"Жизнь +0x{healthOff:X}, мана +0x{manaOff:X}, щит +0x{esOff:X}");
        }
        else log.Add($"Жизнь +0x{healthOff:X}. Мана и щит на том же сдвиге не сошлись и не записаны.");
        found.Add(new("Vital", "Max", Poe2.Vital.Max, "VitalStruct layout matched the HP value"));
        found.Add(new("Vital", "Current", Poe2.Vital.Current, "VitalStruct layout matched the HP value"));
        return found;
    }

    private static void DescribeBags(MemoryReader reader, StdVector invVec, int invCount, int listOff, List<string> log, List<OffsetSync.Field> found)
    {
        var rarityOk = 0;
        var rarityBad = 0;
        var modIds = 0;
        var arts = 0;
        var names = 0;
        var shown = 0;
        for (var i = 0; i < invCount && shown < 24; i++)
        {
            var rec = invVec.First + i * Poe2.ServerData.InvArrayStride;
            if (!reader.TryReadStruct<int>(rec, out var id)) continue;
            var grid = Ptr(reader, rec + Poe2.ServerData.InvArrayPtr);
            if (grid == 0) continue;
            reader.TryReadStruct<int>(grid + Poe2.Inventory.TotalBoxesX, out var cols);
            reader.TryReadStruct<int>(grid + Poe2.Inventory.TotalBoxesY, out var rows);
            if (!reader.TryReadStruct<StdVector>(grid + listOff, out var slots)) continue;
            var n = (int)(((long)slots.Last - (long)slots.First) / 8);
            if (slots.First == 0 || n is <= 0 or > 2000) continue;
            var seen = new HashSet<nint>();
            var items = 0;
            for (var s = 0; s < n; s++)
            {
                var slot = Ptr(reader, slots.First + s * 8);
                var item = slot == 0 ? 0 : Ptr(reader, slot + Poe2.InventoryItem.Item);
                if (item == 0 || !seen.Add(item)) continue;
                if (!ReadMeta(reader, item).StartsWith("Metadata/Items", StringComparison.Ordinal)) continue;
                items++;
                if (rarityOk + rarityBad >= 12) continue;
                var mods = Comp(reader, item, "Mods");
                if (mods != 0 && reader.TryReadStruct<int>(mods + Poe2.ModsComponent.Rarity, out var rarity))
                {
                    if (rarity is >= 0 and <= 3) rarityOk++;
                    else rarityBad++;
                    if (modIds < 4 && ModIdReads(reader, mods)) modIds++;
                }
                var render = Comp(reader, item, "RenderItem");
                if (render != 0)
                {
                    var pathPtr = Ptr(reader, render + Poe2.RenderItemComponent.ResourcePath);
                    var path = pathPtr == 0 ? "" : reader.ReadStringUtf16(pathPtr, 80);
                    if (path.Contains(".dds", StringComparison.OrdinalIgnoreCase)) arts++;
                }
                var baseComp = Comp(reader, item, "Base");
                if (baseComp != 0)
                {
                    var row = Ptr(reader, baseComp + Poe2.BaseComponent.NameRow);
                    var namePtr = row == 0 ? 0 : Ptr(reader, row + Poe2.BaseComponent.RowDisplayName);
                    var name = namePtr == 0 ? "" : reader.ReadStringUtf16(namePtr, 48);
                    if (name.Length >= 3 && name.All(c => c is >= ' ' and <= '~')) names++;
                }
            }
            if (items == 0) continue;
            shown++;
            log.Add($"[{id}] {BagName(id)} {cols}x{rows}, предметов {items}");
        }
        if (rarityOk >= 2 && rarityBad == 0)
        {
            found.Add(new("ModsComponent", "Rarity", Poe2.ModsComponent.Rarity, $"{rarityOk} items read a rarity 0..3"));
            found.Add(new("ModsComponent", "Identified", Poe2.ModsComponent.Identified, "read beside rarity"));
            log.Add($"Моды: редкость +0x{Poe2.ModsComponent.Rarity:X} совпала на {rarityOk} предметах.");
        }
        else if (rarityBad > 0)
            log.Add("Редкость предмета на сохранённом смещении не сошлась и не записана.");
        if (modIds > 0)
        {
            found.Add(new("ModsComponent", "ExplicitMods", Poe2.ModsComponent.ExplicitMods, "a mod id string read"));
            found.Add(new("ModsComponent", "ModArrayStride", Poe2.ModsComponent.ModArrayStride, "record stride"));
            found.Add(new("ModsComponent", "ModRecordPtr", Poe2.ModsComponent.ModRecordPtr, "mods.dat row"));
            found.Add(new("ModsComponent", "ModRecordIdPtr", Poe2.ModsComponent.ModRecordIdPtr, "utf-16 mod id"));
            log.Add($"Явные моды читаются, примеров {modIds}.");
        }
        if (arts > 0)
        {
            found.Add(new("RenderItemComponent", "ResourcePath", Poe2.RenderItemComponent.ResourcePath, $"{arts} items had a .dds art path"));
            log.Add($"Картинка предмета читается ({arts}). Цена ищется по имени и картинке, отдельного смещения цены в памяти нет.");
        }
        if (names > 0)
        {
            found.Add(new("BaseComponent", "NameRow", Poe2.BaseComponent.NameRow, "row that carries the display name"));
            found.Add(new("BaseComponent", "RowDisplayName", Poe2.BaseComponent.RowDisplayName, "utf-16 base name"));
        }
    }

    private static string BagName(int id) => id switch
    {
        1 => "Main", 2 => "Body", 3 => "Weapon1", 4 => "Offhand1", 5 => "Helm",
        6 => "Amulet", 7 => "Ring1", 8 => "Ring2", 9 => "Gloves", 10 => "Boots", 11 => "Belt",
        12 => "Flask", 13 => "Cursor", 14 => "Map", 15 => "Weapon2", 16 => "Offhand2",
        64 => "Currency", 128 => "Ring3", _ => "Inv" + id,
    };

    private static bool ModIdReads(MemoryReader reader, nint mods)
    {
        if (!reader.TryReadStruct<StdVector>(mods + Poe2.ModsComponent.ExplicitMods, out var vec)) return false;
        var n = (int)(((long)vec.Last - (long)vec.First) / Poe2.ModsComponent.ModArrayStride);
        if (vec.First == 0 || n is <= 0 or > 32) return false;
        var row = Ptr(reader, vec.First + Poe2.ModsComponent.ModRecordPtr);
        var id = row == 0 ? 0 : Ptr(reader, row + Poe2.ModsComponent.ModRecordIdPtr);
        if (id == 0) return false;
        var text = reader.ReadStringUtf16(id, 48);
        if (text.Length is < 3 or > 47) return false;
        var letter = false;
        foreach (var c in text)
        {
            if (c is (>= 'A' and <= 'Z') or (>= 'a' and <= 'z')) { letter = true; continue; }
            if (c is (>= '0' and <= '9') or '_') continue;
            return false;
        }
        return letter;
    }

    private static nint Comp(MemoryReader reader, nint entity, string name)
    {
        var details = Ptr(reader, entity + Poe2.Entity.EntityDetailsPtr);
        if (details == 0) return 0;
        var lookup = Ptr(reader, details + Poe2.EntityDetails.ComponentLookUpPtr);
        if (lookup == 0 || !reader.TryReadStruct<StdVector>(entity + Poe2.Entity.ComponentList, out var list)) return 0;
        var compCount = (int)((list.Last - list.First) / 8);
        if (compCount is <= 0 or > 256) return 0;
        var first = Ptr(reader, lookup + Poe2.ComponentLookUp.NameAndIndexBucket);
        if (!reader.TryReadStruct<nint>(lookup + Poe2.ComponentLookUp.NameAndIndexBucket + 8, out var last)) return 0;
        var entries = (int)((last - first) / Poe2.ComponentLookUp.EntryStride);
        if (first == 0 || entries is <= 0 or > 256) return 0;
        for (var i = 0; i < entries; i++)
        {
            var entry = first + i * Poe2.ComponentLookUp.EntryStride;
            if (!reader.TryReadStruct<int>(entry + 8, out var index) || index < 0 || index >= compCount) continue;
            if (reader.ReadStringUtf8(Ptr(reader, entry), 32) != name) continue;
            return Ptr(reader, list.First + index * 8);
        }
        return 0;
    }

    private static bool FindServerStruct(MemoryReader reader, nint server, out int off)
    {
        off = -1;
        if (ScoreStruct(reader, server, Poe2.ServerData.PlayerServerDataVec)) { off = Poe2.ServerData.PlayerServerDataVec; return true; }
        for (var o = 0x10; o <= 0x200; o += 8)
            if (ScoreStruct(reader, server, o)) { off = o; return true; }
        return false;
    }

    private static bool ScoreStruct(MemoryReader reader, nint server, int off)
    {
        if (!reader.TryReadStruct<StdVector>(server + off, out var v)) return false;
        var span = (long)v.Last - (long)v.First;
        if (v.First == 0 || span < 8 || span > 0x4000) return false;
        var first = Ptr(reader, v.First);
        return first != 0 && FindInventories(reader, first).off >= 0;
    }

    private static (int off, StdVector vec, int count) FindInventories(MemoryReader reader, nint sdStruct)
    {
        (int good, StdVector vec, int count) Score(int off)
        {
            if (!reader.TryReadStruct<StdVector>(sdStruct + off, out var v)) return (0, default, 0);
            var span = (long)v.Last - (long)v.First;
            if (v.First == 0 || span <= 0 || span % 0x18 != 0) return (0, default, 0);
            var count = (int)(span / 0x18);
            if (count is <= 0 or > 400) return (0, default, 0);
            var good = 0;
            for (var i = 0; i < Math.Min(count, 32); i++)
            {
                var rec = v.First + i * 0x18;
                if (!reader.TryReadStruct<int>(rec, out var id) || id is < 1 or > 200) continue;
                var p0 = Ptr(reader, rec + 0x08);
                var p1 = Ptr(reader, rec + 0x10);
                if (p0 != 0 && p1 == p0 - 0x10) good++;
            }
            return (good, v, count);
        }
        var pref = Score(Poe2.ServerData.PlayerInventoriesVec);
        if (pref.good >= 1) return (Poe2.ServerData.PlayerInventoriesVec, pref.vec, pref.count);
        var bestOff = -1;
        var best = (good: 0, vec: default(StdVector), count: 0);
        for (var off = 0x100; off <= 0x800; off += 8)
        {
            var s = Score(off);
            if (s.good > best.good) { best = s; bestOff = off; }
        }
        return best.good >= 2 ? (bestOff, best.vec, best.count) : (-1, default, 0);
    }

    private static bool TryItems(MemoryReader reader, nint inv, out int listOff, out int slots, out int hits)
    {
        listOff = -1;
        slots = hits = 0;
        var bestHits = 0;
        var bestOff = -1;
        var bestSlots = 0;
        for (var off = 0x100; off <= 0x300; off += 8)
        {
            if (!reader.TryReadStruct<StdVector>(inv + off, out var v)) continue;
            var span = (long)v.Last - (long)v.First;
            if (v.First == 0 || span <= 0 || span % 8 != 0 || span > 0x8000) continue;
            var n = (int)(span / 8);
            var seen = 0;
            var good = 0;
            for (var i = 0; i < Math.Min(n, 40) && seen < 12; i++)
            {
                var slot = Ptr(reader, v.First + i * 8);
                if (slot == 0) continue;
                seen++;
                var item = Ptr(reader, slot);
                if (item != 0 && ReadMeta(reader, item).StartsWith("Metadata/Items", StringComparison.Ordinal)) good++;
            }
            if (good > bestHits) { bestHits = good; bestOff = off; bestSlots = n; }
        }
        if (bestHits < 1) return false;
        listOff = bestOff;
        slots = bestSlots;
        hits = bestHits;
        return true;
    }

    private static bool TryBoxes(MemoryReader reader, nint inv, int slots, out int off)
    {
        off = -1;
        var hits = new List<int>();
        for (var o = 0x80; o <= 0x220; o += 4)
        {
            if (!reader.TryReadStruct<int>(inv + o, out var x) || !reader.TryReadStruct<int>(inv + o + 4, out var y)) continue;
            if (x is < 1 or > 24 || y is < 1 or > 24) continue;
            if (x * y == slots) hits.Add(o);
        }
        if (hits.Contains(Poe2.Inventory.TotalBoxesX)) { off = Poe2.Inventory.TotalBoxesX; return true; }
        if (hits.Count != 1) return false;
        off = hits[0];
        return true;
    }

    private static nint UiRoot(MemoryReader reader, nint igs, List<string> log)
    {
        nint root = 0;
        var children = -1;
        for (var off = 0x100; off <= 0x600; off += 8)
        {
            var ui = Ptr(reader, igs + off);
            if (ui == 0 || Ptr(reader, ui + Poe2.UiElement.Self) != ui) continue;
            var n = ChildCount(reader, ui);
            if (n > children) { children = n; root = ui; }
        }
        if (root == 0) { log.Add("Корень интерфейса не найден. Сначала выполните шаг зоны."); return 0; }
        var parent = Ptr(reader, root + Poe2.UiElement.Parent);
        return parent != 0 ? parent : root;
    }

    private static bool FlagVisible(MemoryReader reader, nint el)
        => reader.TryReadStruct<uint>(el + Poe2.UiElement.Flags, out var fl)
           && ((fl >> Poe2.UiElement.FlagVisibleBit) & 1) != 0;

    private static int ChildCount(MemoryReader reader, nint el)
    {
        var begin = Ptr(reader, el + Poe2.UiElement.Children);
        var end = Ptr(reader, el + Poe2.UiElement.ChildrenEnd);
        if (begin == 0 || end <= begin) return 0;
        var n = (int)((end - begin) / 8);
        return n is < 0 or > 16384 ? 0 : n;
    }

    private static IEnumerable<nint> Walk(MemoryReader reader, nint root, int cap)
    {
        var queue = new Queue<nint>();
        var seen = new HashSet<nint>();
        queue.Enqueue(root);
        while (queue.Count > 0 && seen.Count < cap)
        {
            var el = queue.Dequeue();
            if (el == 0 || !seen.Add(el)) continue;
            if (Ptr(reader, el + Poe2.UiElement.Self) != el) continue;
            yield return el;
            var begin = Ptr(reader, el + Poe2.UiElement.Children);
            var end = Ptr(reader, el + Poe2.UiElement.ChildrenEnd);
            if (begin == 0 || end <= begin) continue;
            var n = (int)((end - begin) / 8);
            if (n is < 0 or > 16384) continue;
            for (var i = 0; i < n; i++) queue.Enqueue(Ptr(reader, begin + i * 8));
        }
    }

    private static string ReadMeta(MemoryReader reader, nint entity)
    {
        var details = Ptr(reader, entity + Poe2.Entity.EntityDetailsPtr);
        if (details == 0) return "";
        if (!reader.TryReadStruct<int>(details + Poe2.EntityDetails.Name + 0x10, out var len) || len <= 0 || len > 1024) return "";
        if (len < 8) return reader.ReadStringUtf16(details + Poe2.EntityDetails.Name, len);
        var p = Ptr(reader, details + Poe2.EntityDetails.Name);
        return p == 0 ? "" : reader.ReadStringUtf16(p, len);
    }

    private static bool Plausible(nint p) => p >= 0x10000 && p < 0x7FFFFFFFFFFF;
    private static nint Ptr(MemoryReader reader, nint addr)
        => reader.TryReadStruct<nint>(addr, out var p) && Plausible(p) ? p : 0;
}
