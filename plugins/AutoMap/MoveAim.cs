using POE2Radar.Core.Game;
using POE2Radar.Core.Pathfinding;
using POE2Radar.Overlay.Input;
using NumVec2 = System.Numerics.Vector2;

namespace POE2Radar.Overlay.Plugins;

/// <summary>Puts the cursor on a grid cell. Shared by the step plugins that run or dodge.</summary>
internal static class MoveAim
{
    public static void Place(PluginFrame frame, NumVec2 aimGrid, NumVec2 playerGrid, float playerZ, Poe2Live.TerrainData? terrain)
    {
        var world = new Vector3
        {
            X = aimGrid.X * GridConstants.GridToWorld,
            Y = aimGrid.Y * GridConstants.GridToWorld,
            Z = terrain is null
                ? playerZ
                : GroundHeight.At(terrain, (int)MathF.Round(aimGrid.X), (int)MathF.Round(aimGrid.Y), playerGrid.X, playerGrid.Y, playerZ),
        };
        float sx, sy;
        if (!(frame.Camera is { Length: >= 16 } cam) || !Project(cam, world, frame.Width, frame.Height, out sx, out sy))
        {
            var dx = aimGrid.X - playerGrid.X;
            var dy = aimGrid.Y - playerGrid.Y;
            var md = MapProjection.GridDeltaToMapDelta(new Vector2 { X = dx, Y = dy }, 1f);
            var len = MathF.Sqrt(md.X * md.X + md.Y * md.Y);
            var reach = MathF.Min(frame.Width, frame.Height) * 0.42f;
            if (len < 0.001f || reach < 1f) { sx = frame.Width / 2f; sy = frame.Height / 2f; }
            else
            {
                sx = frame.Width / 2f + md.X / len * reach;
                sy = frame.Height / 2f + md.Y / len * reach;
            }
        }
        var margin = 12f;
        sx = Math.Clamp(sx, margin, MathF.Max(margin, frame.Width - margin));
        sy = Math.Clamp(sy, margin, MathF.Max(margin, frame.Height - margin));
        GameInput.MoveMouse(frame.OriginX + (int)sx, frame.OriginY + (int)sy);
    }

    public static bool ScreenToGrid(PluginFrame frame, float sx, float sy, float playerZ, out int gx, out int gy)
    {
        gx = (int)MathF.Round(frame.PlayerGrid.X);
        gy = (int)MathF.Round(frame.PlayerGrid.Y);
        if (frame.Camera is not { Length: >= 16 } m || !Unproject(m, sx, sy, playerZ, frame.Width, frame.Height, out var wx, out var wy))
            return false;
        var ratio = Poe2.WorldToGridRatio;
        if (ratio <= 0f) return false;
        var ngx = wx / ratio;
        var ngy = wy / ratio;
        if (!float.IsFinite(ngx) || !float.IsFinite(ngy)) return false;
        if (MathF.Abs(ngx - frame.PlayerGrid.X) > 1500f || MathF.Abs(ngy - frame.PlayerGrid.Y) > 1500f) return false;
        gx = (int)MathF.Round(ngx);
        gy = (int)MathF.Round(ngy);
        return true;
    }

    public static bool AimAlong(NumVec2 player, NumVec2 heading, (int x, int y)[] pts, out NumVec2 aim)
    {
        const float radius = 20f;
        aim = player;
        if (pts.Length == 0) return false;
        var last = new NumVec2(pts[^1].x, pts[^1].y);
        if (NumVec2.Distance(player, last) <= 3f) { aim = last; return true; }
        var i = 0;
        var moving = heading.LengthSquared() > 1f;
        while (i < pts.Length - 1)
        {
            var a = new NumVec2(pts[i].x, pts[i].y);
            var b = new NumVec2(pts[i + 1].x, pts[i + 1].y);
            var outgoing = b - a;
            var passedLeg = outgoing.LengthSquared() > 1e-3f && NumVec2.Dot(player - a, outgoing) > 0f;
            var passedMove = moving && NumVec2.Dot(player - a, heading) > 2f * heading.Length();
            if (passedLeg || passedMove) { i++; continue; }
            break;
        }
        var prev = player;
        var left = radius;
        for (; i < pts.Length; i++)
        {
            var next = new NumVec2(pts[i].x, pts[i].y);
            var seg = next - prev;
            var len = seg.Length();
            if (len < 0.05f) { prev = next; continue; }
            if (len >= left) { aim = prev + seg * (left / len); return true; }
            left -= len;
            prev = next;
        }
        aim = last;
        return true;
    }

    private static bool Project(float[] m, Vector3 w, int width, int height, out float sx, out float sy)
    {
        var cw = w.X * m[3] + w.Y * m[7] + w.Z * m[11] + m[15];
        if (cw <= 0.05f || width <= 0 || height <= 0) { sx = sy = 0; return false; }
        var cxp = w.X * m[0] + w.Y * m[4] + w.Z * m[8] + m[12];
        var cyp = w.X * m[1] + w.Y * m[5] + w.Z * m[9] + m[13];
        sx = (cxp / cw / 2f + 0.5f) * width;
        sy = (0.5f - cyp / cw / 2f) * height;
        return float.IsFinite(sx) && float.IsFinite(sy);
    }

    private static bool Unproject(float[] m, float sx, float sy, float z, int width, int height, out float wx, out float wy)
    {
        wx = wy = 0f;
        if (width <= 0 || height <= 0) return false;
        var ndcX = (sx / width - 0.5f) * 2f;
        var ndcY = (0.5f - sy / height) * 2f;
        var a00 = m[0] - ndcX * m[3];
        var a01 = m[4] - ndcX * m[7];
        var b0 = ndcX * (z * m[11] + m[15]) - (z * m[8] + m[12]);
        var a10 = m[1] - ndcY * m[3];
        var a11 = m[5] - ndcY * m[7];
        var b1 = ndcY * (z * m[11] + m[15]) - (z * m[9] + m[13]);
        var det = a00 * a11 - a01 * a10;
        if (MathF.Abs(det) < 1e-6f) return false;
        wx = (b0 * a11 - a01 * b1) / det;
        wy = (a00 * b1 - b0 * a10) / det;
        return float.IsFinite(wx) && float.IsFinite(wy);
    }
}
