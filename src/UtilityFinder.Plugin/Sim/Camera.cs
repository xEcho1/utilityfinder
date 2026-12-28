using System.Numerics;
using UtilityFinder.MapData;

namespace UtilityFinder.Sim;

/// <summary>
/// How far the game lowers a standing player's eye on uneven ground (slopes, steps, tires, rubble).
///
/// Measured on 2026-12-17 with a bot on 126 places of de_dust2 (Dev/StandRun), 93% within 0.03 u: the ground is split into
/// squares of 8 x 8 u fixed to the map. Each square under the player's box counts with its highest point and the area the
/// box covers of it; squares where the ground is out of reach (a ledge) or well above the feet (a wall) don't count. The
/// eye is lowered by the average height the feet are above that: 4.4 u on the slope by Dust2's T ramp fence, 11 u on the
/// edge of a 16 u step. Crouched the same; which way the player looks doesn't matter. In the air it is back to zero within
/// a few ticks: a jumpthrow starts from the full eye height, a throw from the ground from the lowered eye.
/// </summary>
public static class Camera
{
    private const float Cell = 8f, Half = 16f, Up = 4f, Deepest = 24f, Highest = 2.8f;

    public static float Lowered(Bvh player, Vector3 feet)
    {
        float sum = 0, area = 0;
        for (int cx = (int)MathF.Floor((feet.X - Half) / Cell); cx * Cell < feet.X + Half; cx++)
            for (int cy = (int)MathF.Floor((feet.Y - Half) / Cell); cy * Cell < feet.Y + Half; cy++)
            {
                float w = (MathF.Min(cx * Cell + Cell, feet.X + Half) - MathF.Max(cx * Cell, feet.X - Half))
                        * (MathF.Min(cy * Cell + Cell, feet.Y + Half) - MathF.Max(cy * Cell, feet.Y - Half));
                if (w <= 0) continue;
                var from = new Vector3(cx * Cell + Cell / 2, cy * Cell + Cell / 2, feet.Z + Up + 0.05f);
                if (!player.SweepBox(from, new Vector3(Cell / 2, Cell / 2, 0.05f), -Vector3.UnitZ, Up + Deepest, out float d, out _)) continue;
                d -= Up;
                if (d <= 0.001f - Up || d < -Highest) continue;
                sum += w * d;
                area += w;
            }
        return area > 0 ? MathF.Max(0, sum / area) : 0;
    }
}
