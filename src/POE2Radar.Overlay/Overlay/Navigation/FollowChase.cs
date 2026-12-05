using POE2Radar.Core.Game;
using NumVec2 = System.Numerics.Vector2;

namespace POE2Radar.Overlay.Navigation;

/// <summary>
/// Background route from the local player to the followed character. The render thread says where
/// the leader is; the world thread plans on the shared replanner (never on the frame that draws).
/// The grid it plans on is the door-opened copy, the same one the overlay routes use.
/// </summary>
internal sealed class FollowChase
{
    public const string TargetId = "follower";

    /// <summary>Replanner id. One chase per follower, another per the label plugin, so their paths do not overwrite each other.</summary>
    public string Id { get; }

    public FollowChase(string id = TargetId) => Id = id;

    private readonly object _gate = new();
    private bool _want;
    private int _gx, _gy;
    private (int x, int y)[] _points = [];
    private int _plannedGx, _plannedGy;
    private NumVec2 _plannedFrom;
    private bool _inflight;
    private bool _haveResult;
    private long _lastRequestTicks;

    /// <summary>Render thread. <paramref name="want"/> is false while the leader is on screen or route-follow is off.</summary>
    public void SetTarget(bool want, int gx, int gy)
    {
        lock (_gate)
        {
            _want = want;
            _gx = gx;
            _gy = gy;
            if (!want)
            {
                _points = [];
                _haveResult = false;
            }
        }
    }

    /// <summary>The latest planned waypoints. The array is replaced, never edited.</summary>
    public (int x, int y)[] Points
    {
        get { lock (_gate) return _points; }
    }

    /// <summary>World thread, from the replanner drain.</summary>
    public void Accept(BackgroundReplanner.Result result)
    {
        lock (_gate)
        {
            _inflight = false;
            _haveResult = true;
            if (!_want) { _points = []; return; }
            if (MathF.Abs(result.Goal.x - _gx) > 14f || MathF.Abs(result.Goal.y - _gy) > 14f) return;
            _points = result.Waypoints.Count == 0 ? [] : result.Waypoints.ToArray();
            _plannedGx = (int)MathF.Round(result.Goal.x);
            _plannedGy = (int)MathF.Round(result.Goal.y);
        }
    }

    /// <summary>World thread. Enqueues one plan when the leader has moved, the player has left the line, or the path is stale.</summary>
    public void Maintain(BackgroundReplanner replanner, Poe2Live.TerrainData? terrain, NumVec2 player)
    {
        bool want, inflight, have;
        int gx, gy, pgx, pgy;
        (int x, int y)[] pts;
        NumVec2 from;
        long last;
        lock (_gate)
        {
            want = _want;
            inflight = _inflight;
            have = _haveResult;
            gx = _gx; gy = _gy;
            pgx = _plannedGx; pgy = _plannedGy;
            pts = _points;
            from = _plannedFrom;
            last = _lastRequestTicks;
        }
        if (!want || terrain is null || inflight) return;

        var since = last == 0 ? 99d : (DateTime.UtcNow.Ticks - last) / (double)TimeSpan.TicksPerSecond;
        if (since < 0.40) return;

        var drift = MathF.Max(MathF.Abs(gx - pgx), MathF.Abs(gy - pgy));
        var need = !have
                   || (pts.Length == 0 && since > 1.5)
                   || drift > 8f
                   || NumVec2.Distance(player, from) > 16f
                   || OffPath(player, pts) > 18f
                   || since > 2.0;
        if (!need) return;

        lock (_gate)
        {
            if (_inflight || !_want) return;
            _inflight = true;
            _lastRequestTicks = DateTime.UtcNow.Ticks;
            _plannedFrom = player;
        }
        replanner.Enqueue(new BackgroundReplanner.Request(
            Id, terrain, ((int)player.X, (int)player.Y), (gx, gy)));
    }

    private static float OffPath(NumVec2 p, (int x, int y)[] pts)
    {
        if (pts.Length == 0) return float.MaxValue;
        if (pts.Length == 1) return NumVec2.Distance(p, new NumVec2(pts[0].x, pts[0].y));
        var best = float.MaxValue;
        for (var i = 0; i < pts.Length - 1; i++)
        {
            var a = new NumVec2(pts[i].x, pts[i].y);
            var b = new NumVec2(pts[i + 1].x, pts[i + 1].y);
            var ab = b - a;
            var lenSq = ab.LengthSquared();
            var dist = lenSq < 1e-4f
                ? NumVec2.Distance(p, a)
                : NumVec2.Distance(p, a + ab * Math.Clamp(NumVec2.Dot(p - a, ab) / lenSq, 0f, 1f));
            if (dist < best) best = dist;
        }
        return best;
    }
}
