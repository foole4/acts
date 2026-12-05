using POE2Radar.Core.Game;

namespace POE2Radar.Core.Pathfinding;

/// <summary>
/// Single entry point for draw-only path planning on the radar overlay. Given the live
/// terrain grid and a start/goal in grid coordinates, returns a short list of smoothed
/// grid waypoints (the guidance line to draw), or an empty list if no path exists.
///
/// <para>The path is a guidance line. The grid stores the raw floor value 1–5 (0 = blocked),
/// so A* runs with <c>flatCost: false</c>: stepping onto a cell costs <c>(6 − value)</c> times
/// the step length, and better floor is preferred. The smoother still treats every value ≥ 1
/// as walkable.</para>
///
/// <para>Owns and reuses a single <see cref="AStar"/> instance sized to the grid; it is
/// rebuilt only when the grid dimensions change (i.e. on a zone with a different-sized map).
/// Not thread-safe — call from a single tick loop.</para>
/// </summary>
public sealed class PathPlanner
{
    private AStar? _astar;
    private int _gridWidth;
    private int _gridHeight;

    /// <summary>
    /// Plan a smoothed, draw-only path from <paramref name="start"/> to <paramref name="goal"/>
    /// (both in grid cells) over <paramref name="terrain"/>. Returns an empty list when no path
    /// is found.
    /// </summary>
    public IReadOnlyList<(int x, int y)> Plan(
        Poe2Live.TerrainData terrain, (int x, int y) start, (int x, int y) goal,
        int maxNodes = 1_000_000)
    {
        if (terrain.Width <= 0 || terrain.Height <= 0) return Array.Empty<(int, int)>();
        Prepare(terrain);
        if (_astar is not { } astar) return Array.Empty<(int, int)>();

        var reader = new TerrainCellReader(terrain);
        var path = astar.FindPath(
            reader,
            new PathCell(start.x, start.y),
            new PathCell(goal.x, goal.y),
            maxNodes,
            flatCost: false,
            heuristicWeight: 1.45f);

        if (!path.Found || path.Cells.Count == 0) return Array.Empty<(int, int)>();

        var smoothed = PathSmoother.Smooth(reader, path.Cells, minWalkable: 1);

        var result = new (int x, int y)[smoothed.Count];
        for (var i = 0; i < smoothed.Count; i++)
            result[i] = (smoothed[i].X, smoothed[i].Y);
        return result;
    }

    /// <summary>Allocate the A* buffers for this grid size without searching. The first search in a
    /// zone used to pause on that allocation; doing it when the map loads keeps the first route instant.</summary>
    public void Prepare(Poe2Live.TerrainData terrain)
    {
        if (terrain.Width <= 0 || terrain.Height <= 0) return;
        if (_astar is not null && _gridWidth == terrain.Width && _gridHeight == terrain.Height) return;
        _astar = new AStar(terrain.Width, terrain.Height);
        _gridWidth = terrain.Width;
        _gridHeight = terrain.Height;
    }
}
