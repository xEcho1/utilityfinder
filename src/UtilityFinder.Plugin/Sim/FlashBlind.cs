using System.Numerics;
using UtilityFinder.Model;
using UtilityFinder.Util;

namespace UtilityFinder.Sim;

/// <summary>
/// How long a flash blinds, by distance and by how far off the crosshair it pops.
///
/// Total: 86 real flashes around a bot (Dev/FlashRun, 2026-12-17), each within 0.001 s of
/// 3 × (1 − distance / 3000) × k / 1.4, with k = 2.5 up to 53.1° off the crosshair (the game compares the cosine: 0.6),
/// 1.75 up to 72.5° (0.3), 1 up to 101.5° (−0.2), 0.5 behind. Inside such a step the angle makes no difference.
/// Fully white: while more than 3 s of that are left; then the white fades with (time left / 3)² (the game client's own
/// code, read from client.dll the same day). So a flash farther than 1320 u never makes the screen fully white.
/// </summary>
public readonly record struct FlashBlind(float Total)
{
    public const float Radius = 3000f, FadeSeconds = 3f;
    private const float Strength = 3f;

    /// <summary>Seconds of a fully white screen.</summary>
    public float White => MathF.Max(0f, Total - FadeSeconds);
    /// <summary>For comparing: a white second counts full, a fading one a quarter.</summary>
    public float Worth => White + 0.25f * (Total - White);

    public static FlashBlind At(float distance, float offAngle)
    {
        float dot = MathF.Cos(offAngle * MathUtil.Deg);
        float k = dot >= 0.6f ? 2.5f : dot >= 0.3f ? 1.75f : dot >= -0.2f ? 1f : 0.5f;
        return new(Strength * MathF.Max(0f, 1f - distance / Radius) * k / 1.4f);
    }

    /// <summary>What someone at this viewpoint gets from a flash there; nothing when something is in between.</summary>
    /// <param name="sees">Is there a free line between two points? (null: no map data, everything is in view)</param>
    public static FlashBlind For(Viewpoint v, Vector3 flash, Func<Vector3, Vector3, bool>? sees)
    {
        var eye = v.Eye.V3();
        if (sees?.Invoke(eye, flash) == false) return default;
        return At(Vector3.Distance(eye, flash), MathUtil.AngleBetween(MathUtil.Forward(v.Pitch, v.Yaw), flash - eye));
    }
}
