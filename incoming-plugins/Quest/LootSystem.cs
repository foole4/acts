using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using ExileCore;
using ExileCore.PoEMemory.MemoryObjects;

namespace Quest;

public class LootCandidate
{
    public required Entity Entity { get; init; }
    public string ItemName { get; init; } = "";
    public float Distance { get; init; }
    public bool IsQuestItem { get; init; }
}

public class LootSystem
{
    private readonly List<LootCandidate> _candidates = new();
    public IReadOnlyList<LootCandidate> Candidates => _candidates;
    public bool HasLootNearby => _candidates.Count > 0;

    private readonly Dictionary<long, DateTime> _failedEntities = new();
    private const double FailedCooldownSeconds = 1.8;

    public void Scan(GameController gc, bool onlyQuestItems)
    {
        _candidates.Clear();
        try
        {
            var labels = gc.IngameState.IngameUi.ItemsOnGroundLabelElement.VisibleGroundItemLabels;
            if (labels == null) return;

            var now = DateTime.Now;
            var player = gc.Player;
            if (player == null) return;

            var win = gc.Window.GetWindowRectangle();
            float minX = 8f, minY = 8f;
            float maxX = win.Width - 8f, maxY = win.Height - 8f;

            foreach (var label in labels)
            {
                if (label.Label == null || !label.Label.IsVisible) continue;
                if (label.Entity == null || !label.Entity.IsValid) continue;

                var worldItemEntity = label.Entity;
                if (_failedEntities.TryGetValue(worldItemEntity.Id, out var until) && now < until)
                    continue;

                var itemName = label.Label.Text ?? "?";

                if (itemName.EndsWith(" Gold", StringComparison.OrdinalIgnoreCase)) continue;
                if (itemName.Contains("Contract", StringComparison.OrdinalIgnoreCase)) continue;
                if (itemName.Contains("Blueprint", StringComparison.OrdinalIgnoreCase)) continue;

                try
                {
                    var r = label.Label.GetClientRect();
                    float cx = r.X + r.Width * 0.5f;
                    float cy = r.Y + r.Height * 0.5f;
                    if (cx < minX || cy < minY || cx > maxX || cy > maxY) continue;
                }
                catch { continue; }

                bool isQuest = IsQuestItem(worldItemEntity, itemName);
                if (onlyQuestItems && !isQuest) continue;

                float dist;
                try { dist = worldItemEntity.DistancePlayer; }
                catch
                {
                    var pg = player.GridPosNum;
                    var eg = worldItemEntity.GridPosNum;
                    var dx = pg.X - eg.X;
                    var dy = pg.Y - eg.Y;
                    dist = (float)Math.Sqrt(dx * dx + dy * dy);
                }

                _candidates.Add(new LootCandidate
                {
                    Entity = worldItemEntity,
                    ItemName = itemName,
                    Distance = dist,
                    IsQuestItem = isQuest
                });
            }

            _candidates.Sort((a, b) =>
            {
                if (a.IsQuestItem != b.IsQuestItem)
                    return a.IsQuestItem ? -1 : 1;
                return a.Distance.CompareTo(b.Distance);
            });
        }
        catch { }
    }

    private static bool IsQuestItem(Entity worldItem, string labelText)
    {
        try
        {
            var path = worldItem.Path ?? "";
            if (path.Contains("QuestItem", StringComparison.OrdinalIgnoreCase) ||
                path.Contains("/QuestItems/", StringComparison.OrdinalIgnoreCase))
                return true;

            var wi = worldItem.GetComponent<ExileCore.PoEMemory.Components.WorldItem>();
            if (wi?.ItemEntity != null)
            {
                var itemPath = wi.ItemEntity.Path ?? "";
                if (itemPath.Contains("QuestItem", StringComparison.OrdinalIgnoreCase) ||
                    itemPath.Contains("/QuestItems/", StringComparison.OrdinalIgnoreCase))
                    return true;
            }

            if (labelText.Contains("Quest", StringComparison.OrdinalIgnoreCase) ||
                labelText.Contains("Trophy", StringComparison.OrdinalIgnoreCase) ||
                labelText.Contains("Allflame", StringComparison.OrdinalIgnoreCase) ||
                labelText.Contains("Bust", StringComparison.OrdinalIgnoreCase) ||
                labelText.Contains("Decanter", StringComparison.OrdinalIgnoreCase) ||
                labelText.Contains("Medicine", StringComparison.OrdinalIgnoreCase))
                return true;
        }
        catch { }
        return false;
    }

    public LootCandidate? GetBestCandidate() =>
        _candidates.Count > 0 ? _candidates[0] : null;

    public (bool clicked, LootCandidate? candidate) TryPickup(GameController gc, float clickRadius = 11f)
    {
        var best = GetBestCandidate();
        if (best == null) return (false, null);
        if (best.Distance > clickRadius) return (false, best);

        var labelCenter = GetLabelScreenCenter(gc, best.Entity.Id);
        if (!labelCenter.HasValue)
        {
            MarkFailed(best.Entity.Id);
            return (false, best);
        }

        var wr = gc.Window.GetWindowRectangle();
        var absPos = new Vector2(wr.X + labelCenter.Value.X, wr.Y + labelCenter.Value.Y);

        Mouse.MoveMouse(absPos);
        System.Threading.Thread.Sleep(22);
        Mouse.LeftDown();
        System.Threading.Thread.Sleep(48);
        Mouse.LeftUp();

        MarkFailed(best.Entity.Id);
        return (true, best);
    }

    public void MarkFailed(long entityId)
    {
        _failedEntities[entityId] = DateTime.Now.AddSeconds(FailedCooldownSeconds);
    }

    public void ClearFailed() => _failedEntities.Clear();

    private static Vector2? GetLabelScreenCenter(GameController gc, long entityId)
    {
        try
        {
            var visible = gc.IngameState.IngameUi.ItemsOnGroundLabelElement.VisibleGroundItemLabels;
            if (visible != null)
            {
                foreach (var l in visible)
                {
                    if (l?.Entity?.Id == entityId && l.Label?.IsVisible == true)
                    {
                        var r = l.Label.GetClientRect();
                        return new Vector2(r.X + r.Width / 2f, r.Y + r.Height / 2f);
                    }
                }
            }

            foreach (var l in gc.IngameState.IngameUi.ItemsOnGroundLabelElement.LabelsOnGround)
            {
                if (l?.ItemOnGround?.Id == entityId && l.Label?.IsVisible == true)
                {
                    var r = l.Label.GetClientRect();
                    return new Vector2(r.X + r.Width / 2f, r.Y + r.Height / 2f);
                }
            }
        }
        catch { }
        return null;
    }
}
