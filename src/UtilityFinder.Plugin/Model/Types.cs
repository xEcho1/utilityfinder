using System.Numerics;
using System.Text.Json.Serialization;

namespace UtilityFinder.Model;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum NadeType { Smoke, Flash, HE, Molly }

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum Side { T, CT }

/// <summary>Complexity tiers, simplest first (value = tier number).</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum Technique { Stand = 1, JumpThrow = 2, RunJumpThrow = 3, WalkJumpThrow = 4, CrouchJumpThrow = 5, CrouchThrow = 6, WalkThrow = 7, RunThrow = 8 }

/// <summary>Mouse button(s) used for the throw. Value = throw strength (0..1) * 2.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum Click { Left = 2, Both = 1, Right = 0 }

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum FlashHitMode { Effect, Radius }

public static class TypeText
{
    public static float Strength(this Click c) => (int)c / 2f;

    public static string Label(this Technique t) => t switch
    {
        Technique.Stand => "Throw",
        Technique.JumpThrow => "Jumpthrow",
        Technique.RunJumpThrow => "Running jumpthrow",
        Technique.WalkJumpThrow => "Walking jumpthrow",
        Technique.CrouchJumpThrow => "Crouched jumpthrow",
        Technique.CrouchThrow => "Crouched throw",
        Technique.WalkThrow => "Walking throw",
        Technique.RunThrow => "Running throw",
        _ => t.ToString(),
    };

    /// <summary>The player is crouched from aiming until the grenade is gone.</summary>
    public static bool Crouched(this Technique t) => t is Technique.CrouchJumpThrow or Technique.CrouchThrow;
    public static bool Jumps(this Technique t) => t is Technique.JumpThrow or Technique.RunJumpThrow or Technique.WalkJumpThrow or Technique.CrouchJumpThrow;
    public static bool Runs(this Technique t) => t is Technique.RunJumpThrow or Technique.RunThrow;
    public static bool Moves(this Technique t) => t.Runs() || t.Walks();
    public static bool Walks(this Technique t) => t is Technique.WalkJumpThrow or Technique.WalkThrow;

    public static string Label(this Click c) => c switch
    {
        Click.Left => "left click",
        Click.Right => "right click",
        Click.Both => "left+right click",
        _ => c.ToString(),
    };

    public static string Short(this Click c) => c switch { Click.Left => "L", Click.Right => "R", _ => "L+R" };

    public static string Label(this NadeType n) => n switch
    {
        NadeType.Smoke => "Smoke",
        NadeType.Flash => "Flash",
        NadeType.HE => "HE",
        NadeType.Molly => "Molotov",
        _ => n.ToString(),
    };

    public static string WeaponName(this NadeType n, Side side) => n switch
    {
        NadeType.Smoke => "weapon_smokegrenade",
        NadeType.Flash => "weapon_flashbang",
        NadeType.HE => "weapon_hegrenade",
        NadeType.Molly => side == Side.T ? "weapon_molotov" : "weapon_incgrenade",
        _ => "weapon_smokegrenade",
    };

    public static string ProjectileName(this NadeType n) => n switch
    {
        NadeType.Smoke => "smokegrenade_projectile",
        NadeType.Flash => "flashbang_projectile",
        NadeType.HE => "hegrenade_projectile",
        NadeType.Molly => "molotov_projectile",
        _ => "smokegrenade_projectile",
    };

    /// <summary>Grenade type name used in Valve's annotation files.</summary>
    public static string AnnotationName(this NadeType n) => n switch
    {
        NadeType.Smoke => "smoke",
        NadeType.Flash => "flash",
        NadeType.HE => "he",
        NadeType.Molly => "molotov",
        _ => "smoke",
    };

    public static NadeType? FromProjectile(string designer) => designer switch
    {
        "smokegrenade_projectile" => NadeType.Smoke,
        "flashbang_projectile" => NadeType.Flash,
        "hegrenade_projectile" => NadeType.HE,
        "molotov_projectile" => NadeType.Molly,
        _ => null,
    };
}

/// <summary>Serializable vector (System.Numerics.Vector3 does not round-trip through System.Text.Json).</summary>
public struct V
{
    public float X { get; set; }
    public float Y { get; set; }
    public float Z { get; set; }
    public V(float x, float y, float z) { X = x; Y = y; Z = z; }
    public static implicit operator Vector3(V v) => new(v.X, v.Y, v.Z);
    public static implicit operator V(Vector3 v) => new(v.X, v.Y, v.Z);
    public override readonly string ToString() => $"{X:0.##} {Y:0.##} {Z:0.##}";
}

/// <summary>One concrete throw: where the player stands, where they aim, how they throw.</summary>
public sealed record ThrowSpec(
    Vector3 Feet,          // player origin (feet) at release
    float Pitch,           // Source convention: negative = looking up
    float Yaw,
    Technique Tech,
    Click Click)
{
    /// <summary>Moving throws: ground speed at the jump (still speeding up for an early release). Null = full speed.</summary>
    public float? Speed { get; init; }
    /// <summary>Throws from the ground: how far the eye is lowered on uneven ground (<see cref="UtilityFinder.Sim.Camera"/>).</summary>
    public float Lowered { get; init; }
    public ThrowSpec WithAngles(float pitch, float yaw) => this with { Pitch = pitch, Yaw = yaw };
    public ThrowSpec WithFeet(Vector3 feet) => this with { Feet = feet };
}
