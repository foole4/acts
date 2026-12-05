using System.Collections.Concurrent;
using POE2Radar.Core.Game;
using POE2Radar.Core.Pathfinding;

namespace POE2Radar.Overlay.Navigation;

/// <summary>
/// Off-thread A* path replanner for the navigation overlay. ONE shared instance owns a SINGLE reused
/// <see cref="PathPlanner"/> (which allocates width*height buffers — tens of MB on a large grid — and is
/// NOT thread-safe) and a single worker thread that processes replan requests SERIALLY. Because exactly
/// one thread ever calls <see cref="PathPlanner.Plan"/>, the planner's internal A* buffers are never used
/// concurrently.
///
/// <para>The tick thread hands work in via <see cref="Enqueue"/> and collects finished routes via
/// <see cref="TryDrainResults"/>; the tick/render thread NEVER calls A* itself. Requests are coalesced to
/// the LATEST per target id so a fast-moving player can't back up a queue of stale plans. Terrain.Walkable
/// is immutable per area, so the worker reading the snapshotted <see cref="Poe2Live.TerrainData"/> reference
/// off-thread is safe.</para>
/// </summary>
public sealed class BackgroundReplanner : IDisposable
{
    /// <summary>A replan request: plan a route for <paramref name="TargetId"/> from start to goal on a
    /// snapshotted (immutable) terrain grid.</summary>
    public readonly record struct Request(
        string TargetId, Poe2Live.TerrainData Terrain, (int x, int y) Start, (int x, int y) Goal, long AreaGeneration = 0);

    /// <summary>A finished route: the smoothed waypoints for <paramref name="TargetId"/> toward
    /// <paramref name="Goal"/>.</summary>
    public readonly record struct Result(
        string TargetId, (float x, float y) Goal, IReadOnlyList<(int x, int y)> Waypoints, long AreaGeneration = 0);

    // Only the worker thread ever touches this planner → its A* buffers are never used concurrently.
    private readonly PathPlanner _planner = new();

    // Pending requests, coalesced to the LATEST per target id. Guarded by _gate; _signal wakes the worker.
    private readonly Dictionary<string, Request> _pending = new();
    private readonly object _gate = new();
    private readonly SemaphoreSlim _signal = new(0);

    // Finished routes for the tick thread to drain.
    private readonly ConcurrentQueue<Result> _results = new();
    private readonly List<Request> _batch = new();

    private readonly Thread _worker;
    private volatile bool _stop;

    public BackgroundReplanner()
    {
        _worker = new Thread(WorkerLoop)
        {
            IsBackground = true,
            Name = "POE2Radar.BackgroundReplanner",
        };
        _worker.Start();
    }

    /// <summary>Tick thread → worker: queue a replan, replacing any pending request for the same target.</summary>
    public void Enqueue(Request request)
    {
        bool wasEmpty;
        lock (_gate)
        {
            wasEmpty = _pending.Count == 0;
            _pending[request.TargetId] = request; // coalesce to the latest per id
        }
        // Release once per "there is at least one item now"; the worker drains all pending per wake.
        if (wasEmpty) _signal.Release();
        else _signal.Release(); // harmless extra permit; worker tolerates spurious wakes
    }

    /// <summary>Worker → tick thread: drain all finished routes. Cheap; never blocks on A*.</summary>
    public bool TryDrainResults(out List<Result> results)
    {
        results = new List<Result>();
        while (_results.TryDequeue(out var r)) results.Add(r);
        return results.Count > 0;
    }

    private void WorkerLoop()
    {
        while (!_stop)
        {
            _signal.Wait();
            if (_stop) return;

            // Drain everything currently pending (coalesced), planning each serially on the one planner.
            // A label or follower chase goes first, so it is not stuck behind a pile of map routes.
            while (true)
            {
                lock (_gate)
                {
                    if (_pending.Count == 0) break;
                    _batch.Clear();
                    foreach (var req in _pending.Values) _batch.Add(req);
                    _pending.Clear();
                }
                _batch.Sort(static (a, b) => PlanRank(a.TargetId) - PlanRank(b.TargetId));

                foreach (var req in _batch)
                {
                    try
                    {
                        // Size the A* buffers when the map loads, without searching and without a result.
                        if (req.TargetId.Length > 0 && req.TargetId[0] == '\0')
                        {
                            _planner.Prepare(req.Terrain);
                            continue;
                        }
                        var waypoints = _planner.Plan(req.Terrain, req.Start, req.Goal);
                        _results.Enqueue(new Result(req.TargetId, (req.Goal.x, req.Goal.y), waypoints, req.AreaGeneration));
                    }
                    catch (Exception ex)
                    {
                        // Never let a planning failure kill the worker; surface an empty route so the
                        // tracker clears its in-flight flag.
                        Console.Error.WriteLine($"Replan failed for {req.TargetId}: {ex.Message}");
                        _results.Enqueue(new Result(req.TargetId, (req.Goal.x, req.Goal.y),
                            Array.Empty<(int, int)>(), req.AreaGeneration));
                    }
                }
            }
        }
    }

    /// <summary>Allocate the planner for this grid on the worker, ahead of the first real route.</summary>
    public void Warm(Poe2Live.TerrainData terrain)
        => Enqueue(new Request("\0warm", terrain, default, default));

    /// <summary>Lower runs first. A warmup never jumps ahead of a route the player is waiting on.</summary>
    private static int PlanRank(string id)
        => id.Length > 0 && id[0] == '\0' ? 9 : id is "signs" or "loot" or "clean" or "maps" or "auto" or "exit" ? 0 : id is "follower" ? 1 : 2;

    public void Dispose()
    {
        _stop = true;
        _signal.Release();           // wake the worker so it can observe _stop
        _worker.Join(1000);
        _signal.Dispose();
    }
}
