using System.Numerics;

namespace UtilityFinder.Util;

/// <summary>
/// How far the crosshair is from the marked aim, as the player sees it from where they stand. A few tenths of a unit
/// beside the spot turn the direction to a near aim point (a lamp 37 u away) by half a degree, so the angle is taken from
/// the player's eye, not from the ideal one.
/// </summary>
public static class AimCheck
{
    /// <returns>Angle between the crosshair and the marked point, in degrees on screen.</returns>
    public static float Off(Vector3 eye, float pitch, float yaw, Vector3 aim)
    {
        var (p, y) = MathUtil.Angles(aim - eye);
        // degrees of yaw are narrower looking up or down
        return new Vector2(MathUtil.NormalizeYaw(y - yaw) * MathF.Cos(pitch * MathF.PI / 180f), p - pitch).Length();
    }
}
