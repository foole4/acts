using POE2Radar.Core.Game;

namespace POE2Radar.Core.Pathfinding;

/// <summary>
/// Picks a world-Z for a grid cell so a ground line can follow the slope. The height layers in
/// memory are not a confirmed offset, so a layer is used only when it agrees with the player's
/// feet (or is a smooth field that can be shifted onto them). Otherwise every cell returns the
/// player's own Z and the line stays on the plane it used before.
/// Render thread only — the calibration cache is not locked.
/// </summary>
public static class GroundHeight
{
    private const float FeetTolerance = 120f;
    private const float SmoothSpan = 80f;

    private static Poe2Live.TerrainData? _terrain;
    private static int _mode = -1;          // -1 player Z, 0..3 cell, 4..7 tile
    private static float _origin;
    private static float _lockedPlayerZ;

    /// <summary>World Z at grid cell (gx, gy). Falls back to <paramref name="playerZ"/>.</summary>
    public static float At(Poe2Live.TerrainData? terrain, int gx, int gy, float playerGx, float playerGy, float playerZ)
    {
        if (terrain is null || !float.IsFinite(playerZ)) return playerZ;
        // Re-fit when the zone changes, when the last attempt found nothing, or when the player
        // has climbed far enough that a feet-relative field would have drifted off their boots.
        if (!ReferenceEquals(terrain, _terrain) || _mode < 0 || MathF.Abs(playerZ - _lockedPlayerZ) > FeetTolerance)
        {
            _terrain = terrain;
            _mode = Calibrate(terrain, (int)MathF.Round(playerGx), (int)MathF.Round(playerGy), playerZ, out _origin);
            _lockedPlayerZ = playerZ;
        }
        return Sample(_mode, terrain, gx, gy, playerZ);
    }

    private static float Sample(int mode, Poe2Live.TerrainData terrain, int gx, int gy, float playerZ)
    {
        if (mode < 0) return playerZ;
        var tile = mode >= 4;
        var kind = tile ? mode - 4 : mode;
        if (!TryRaw(terrain, gx, gy, tile, out var raw)) return playerZ;
        var scale = kind is 1 or 3 ? GridConstants.GridToWorld : 1f;
        var shifted = kind is 2 or 3;
        var z = (raw - (shifted ? _origin : 0f)) * scale;
        if (shifted) z += _lockedPlayerZ;
        return float.IsFinite(z) ? z : playerZ;
    }

    private static int Calibrate(Poe2Live.TerrainData terrain, int px, int py, float playerZ, out float origin)
    {
        origin = 0f;
        if (terrain.CellHeight is not null
            && TryFit(terrain, px, py, tile: false, playerZ, out var cellMode, out origin))
            return cellMode;
        if (terrain.TileHeight is not null && terrain.TilesX > 0
            && TryFit(terrain, px, py, tile: true, playerZ, out var tileMode, out origin))
            return tileMode + 4;
        origin = 0f;
        return -1;
    }

    /// <summary>
    /// 0 = raw is already world Z, 1 = raw × grid-to-world, 2 = offset onto the player's feet,
    /// 3 = offset after scaling. -1 when nothing near the player looks like ground.
    /// </summary>
    private static bool TryFit(Poe2Live.TerrainData terrain, int px, int py, bool tile, float playerZ, out int mode, out float origin)
    {
        mode = -1;
        origin = 0f;
        if (!TryRaw(terrain, px, py, tile, out var here) || !float.IsFinite(here)) return false;

        var span = NeighborSpan(terrain, px, py, tile, here);
        if (span < 0f) return false;

        if (MathF.Abs(here - playerZ) < FeetTolerance && span < 400f)
        {
            mode = 0;
            return true;
        }
        if (MathF.Abs(here * GridConstants.GridToWorld - playerZ) < FeetTolerance && span * GridConstants.GridToWorld < 400f)
        {
            mode = 1;
            return true;
        }
        // A smooth field whose zero is not the world origin: shift it so the player's cell matches their feet.
        if (span < SmoothSpan)
        {
            origin = here;
            mode = 2;
            return true;
        }
        if (span < 8f && span * GridConstants.GridToWorld < SmoothSpan)
        {
            origin = here;
            mode = 3;
            return true;
        }
        return false;
    }

    /// <summary>Largest absolute difference between the player's sample and nearby samples. Negative when the samples are not finite.</summary>
    private static float NeighborSpan(Poe2Live.TerrainData terrain, int px, int py, bool tile, float here)
    {
        var radius = tile ? Poe2.Terrain.TileGridCells : 4;
        var max = 0f;
        var n = 0;
        for (var dy = -radius; dy <= radius; dy += tile ? Poe2.Terrain.TileGridCells : 1)
        {
            for (var dx = -radius; dx <= radius; dx += tile ? Poe2.Terrain.TileGridCells : 1)
            {
                if (dx == 0 && dy == 0) continue;
                if (!TryRaw(terrain, px + dx, py + dy, tile, out var v)) continue;
                if (!float.IsFinite(v)) return -1f;
                var d = MathF.Abs(v - here);
                if (d > max) max = d;
                n++;
            }
        }
        return n == 0 ? -1f : max;
    }

    private static bool TryRaw(Poe2Live.TerrainData terrain, int gx, int gy, bool tile, out float value)
    {
        value = 0f;
        if (!tile)
        {
            var h = terrain.CellHeight;
            if (h is null || (uint)gx >= (uint)terrain.Width || (uint)gy >= (uint)terrain.Height) return false;
            var i = gy * terrain.Width + gx;
            if ((uint)i >= (uint)h.Length) return false;
            value = h[i];
            return true;
        }

        var tiles = terrain.TileHeight;
        var tilesX = terrain.TilesX;
        if (tiles is null || tilesX <= 0) return false;
        var cell = Poe2.Terrain.TileGridCells;
        if (gx < 0 || gy < 0) return false;
        var tx = gx / cell;
        var ty = gy / cell;
        var tilesY = tiles.Length / tilesX;
        if ((uint)tx >= (uint)tilesX || (uint)ty >= (uint)tilesY) return false;
        var iTile = ty * tilesX + tx;
        if ((uint)iTile >= (uint)tiles.Length) return false;
        value = tiles[iTile];
        return true;
    }
}
