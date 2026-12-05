using POE2Radar.Core.Game;

namespace POE2Radar.Core.Pathfinding;

/// <summary>
/// Opens closed doors on a COPY of the walkable grid used for routing. The bitmap the map draws
/// keeps the original grid, so a door still looks like a wall until the character opens it.
/// The guidance line is allowed to pass through it.
/// </summary>
public static class DoorGrid
{
    /// <summary>How many cells around a door entity may be opened. Only cells that are currently walls are written.</summary>
    public const int Radius = 2;

    /// <summary>Floor value written into an opened door cell. Mid cost, so an already-open path is still preferred.</summary>
    public const byte OpenedValue = 3;

    /// <summary>
    /// True for a door / barricade / triggerable blockage metadata path. "Indoor" is not a door:
    /// the word has to start at a path separator.
    /// </summary>
    public static bool IsDoor(string? metadata)
    {
        if (string.IsNullOrEmpty(metadata)) return false;
        if (metadata.Contains("Blockage", StringComparison.OrdinalIgnoreCase)) return true;
        if (metadata.Contains("Barricade", StringComparison.OrdinalIgnoreCase)) return true;

        var i = 0;
        while ((i = metadata.IndexOf("door", i, StringComparison.OrdinalIgnoreCase)) >= 0)
        {
            var before = i == 0 ? '\0' : metadata[i - 1];
            if (before is '/' or '_' or '.' or ' ' or '\0') return true;
            i += 4;
        }
        return false;
    }

    /// <summary>
    /// Returns <paramref name="terrain"/> unchanged when no door cell was a wall. Otherwise a copy
    /// whose door cells (Chebyshev <see cref="Radius"/>) that were blocked are set to <see cref="OpenedValue"/>.
    /// </summary>
    public static Poe2Live.TerrainData Open(Poe2Live.TerrainData terrain, IReadOnlyList<(int x, int y)> doors)
    {
        if (doors.Count == 0 || terrain.Width <= 0 || terrain.Height <= 0) return terrain;
        var walk = terrain.Walkable;
        if (walk.Length < terrain.Width * terrain.Height) return terrain;

        byte[]? copy = null;
        foreach (var (x, y) in doors)
        {
            for (var dy = -Radius; dy <= Radius; dy++)
            {
                var ny = y + dy;
                if ((uint)ny >= (uint)terrain.Height) continue;
                for (var dx = -Radius; dx <= Radius; dx++)
                {
                    var nx = x + dx;
                    if ((uint)nx >= (uint)terrain.Width) continue;
                    var i = ny * terrain.Width + nx;
                    if (walk[i] != 0) continue;
                    copy ??= (byte[])walk.Clone();
                    copy[i] = OpenedValue;
                }
            }
        }
        return copy is null ? terrain : terrain with { Walkable = copy };
    }
}
