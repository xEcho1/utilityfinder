using System.Numerics;
using CounterStrikeSharp.API.Modules.Utils;

namespace UtilityFinder.Util;

public static class MathUtil
{
    public const float Deg = MathF.PI / 180f;

    public static Vector3 ToV3(this Vector v) => new(v.X, v.Y, v.Z);
    public static Vector ToVector(this Vector3 v) => new(v.X, v.Y, v.Z);
    public static QAngle ToQAngle(float pitch, float yaw) => new(pitch, yaw, 0);

    /// <summary>Source AngleVectors: pitch positive = down.</summary>
    public static Vector3 Forward(float pitch, float yaw)
    {
        float p = pitch * Deg, y = yaw * Deg;
        float cp = MathF.Cos(p);
        return new Vector3(cp * MathF.Cos(y), cp * MathF.Sin(y), -MathF.Sin(p));
    }

    /// <summary>Angles (pitch, yaw) that look along a direction.</summary>
    public static (float pitch, float yaw) Angles(Vector3 dir)
    {
        float yaw = MathF.Atan2(dir.Y, dir.X) / Deg;
        float hyp = MathF.Sqrt(dir.X * dir.X + dir.Y * dir.Y);
        float pitch = -MathF.Atan2(dir.Z, hyp) / Deg;
        return (pitch, yaw);
    }

    public static float NormalizeYaw(float yaw)
    {
        yaw %= 360f;
        if (yaw > 180f) yaw -= 360f;
        if (yaw < -180f) yaw += 360f;
        return yaw;
    }

    public static float AngleBetween(Vector3 a, Vector3 b)
    {
        float d = Vector3.Dot(Vector3.Normalize(a), Vector3.Normalize(b));
        return MathF.Acos(Math.Clamp(d, -1f, 1f)) / Deg;
    }

    public static float Horizontal(Vector3 v) => MathF.Sqrt(v.X * v.X + v.Y * v.Y);

    /// <summary>Ray casting point-in-polygon on the XY plane.</summary>
    public static bool PointInPolygon(Vector2 p, IReadOnlyList<Vector2> poly)
    {
        bool inside = false;
        for (int i = 0, j = poly.Count - 1; i < poly.Count; j = i++)
        {
            var a = poly[i];
            var b = poly[j];
            if ((a.Y > p.Y) != (b.Y > p.Y) &&
                p.X < (b.X - a.X) * (p.Y - a.Y) / (b.Y - a.Y) + a.X)
                inside = !inside;
        }
        return inside;
    }

    /// <summary>Pixels per degree at the screen centre for 1920 px width, 16:9, fov 90 (106.26° horizontal).</summary>
    public const float PixelsPerDegree1080p = 960f / 1.3333f * Deg; // ≈ 12.6

    public static string Fmt(Vector3 v) => $"{v.X:0.00} {v.Y:0.00} {v.Z:0.00}";
}
