using POE2Radar.Core.Game;

namespace POE2Radar.Core.Pathfinding;

/// <summary>
/// <see cref="ICellReader"/> adapter over the walkable grid
/// (<see cref="Poe2Live.TerrainData"/>: <c>byte[] Walkable</c>, 0 = blocked / 1–5 = floor,
/// indexed <c>Walkable[y * Width + x]</c>).
///
/// <para>Values 1–5 are the raw path nibbles. Pathfinding over this reader should pass
/// <c>flatCost: false</c> so a step costs <c>(6 − value)</c> times its length.
/// <see cref="Read"/> returns the raw cell value and 0 for out-of-bounds.</para>
/// </summary>
public sealed class TerrainCellReader : ICellReader
{
    private readonly byte[] _walkable;

    public int Width  { get; }
    public int Height { get; }

    public TerrainCellReader(Poe2Live.TerrainData terrain)
    {
        _walkable = terrain.Walkable;
        Width  = terrain.Width;
        Height = terrain.Height;
    }

    public int Read(int x, int y)
    {
        if ((uint)x >= (uint)Width || (uint)y >= (uint)Height) return 0;
        return _walkable[y * Width + x];
    }
}
