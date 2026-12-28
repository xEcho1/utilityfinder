using System.Numerics;
using System.Text.Json;
using UtilityFinder.Model;
using UtilityFinder.Util;

namespace UtilityFinder.Sim;

/// <summary>
/// Turns a ThrowSpec into the projectile's start position and velocity: CS2's launch formula, hard-coded.
///
/// Pinned on 2026-12-13 from 39 recorded real throws (de_mirage; standing, moving, jump, running and walking
/// jumpthrows, all three clicks). Every throw is reproduced to 0.01 u/s and 0.01 u:
///   start    = eye + (0, 0, 12·strength − 12) + forward · 16
///   velocity = forward · 675 · (0.7·strength + 0.3) + playerVelocity · 1.25
///   forward uses the Source pitch remap (AdjustPitch); strength is 1 (left), 0.5 (both), 0 (right).
/// The one CS2-specific rule, the jumpthrow latch: 0.1 s after a jump the game caches the player's eye position and
/// velocity (upward speed 298.868 − 80 = 218.868 u/s; +3.125 crouched). A grenade built while that snapshot is at most
/// 0.2 s old uses it instead of the live state, so a jumpthrow lands the same whenever in the window it is released.
/// Our throws agree to 0.01 u/s (rewound 0.190 s after the latch, not 0.238 s). Source for the window and constants:
/// memorin.app/mechanics/jump-throw (reverse-engineered from CS2 server build 1.41.6.8, demo-verified, July 2026).
/// Note the grenade is built 0.1 s (7 ticks) after the release.
/// </summary>
public sealed class ThrowModel
{
    public const float Gravity = 800f;
    /// <summary>Jump takeoff speed (effective, after the first half-step of gravity).</summary>
    public const float JumpSpeed = 298.86838f;
    /// <summary>The latch is taken this long after the jump.</summary>
    public const float JumpThrowLatch = 0.1f;
    public const float JumpThrowVz = JumpSpeed - Gravity * JumpThrowLatch;     // 218.868
    public const float JumpThrowVzDucking = JumpThrowVz + 3.125f;              // measured, cause unknown
    /// <summary>The latched state is used while it is at most this old when the grenade is built.</summary>
    public const float JumpThrowWindow = 0.2f;

    public const float StandEyeHeight = 64f;
    public const float CrouchEyeHeight = 46f;                                  // recorded crouched throws
    public float EyeHeight { get; init; } = StandEyeHeight;
    public float BaseSpeed { get; init; } = 675f;          // 750 * 0.9
    public float PlayerVelFactor { get; init; } = 1.25f;
    public float ForwardOffset { get; init; } = 16f;
    /// <summary>Upward speed the launch uses for a jumpthrow (see the rule above).</summary>
    public float JumpVz { get; init; } = JumpThrowVz;
    /// <summary>Eye rise at the latch: 298.868·0.1 − 400·0.1² = 25.887 (our 30 jumpthrows: median 25.96).</summary>
    public float JumpEyeOffset { get; init; } = JumpSpeed * JumpThrowLatch - 0.5f * Gravity * JumpThrowLatch * JumpThrowLatch;
    /// <summary>A crouched jump passes the latch 3.125 u/s faster, 0.31 u higher (recorded 2026-12-17).</summary>
    public float CrouchJumpEyeOffset => JumpEyeOffset + (JumpThrowVzDucking - JumpThrowVz) * JumpThrowLatch;
    /// <summary>Max speed holding a grenade, and its shift-walk speed (×0.52).</summary>
    public float RunSpeed { get; init; } = 245f;
    public float WalkSpeed { get; init; } = 127.4f;

    /// <summary>Source pitch remap: looking straight ahead throws 10° up.</summary>
    public static float AdjustPitch(float pitch)
        => pitch < 0 ? -10f + pitch * (80f / 90f) : -10f + pitch * (100f / 90f);

    public float Speed(float strength) => BaseSpeed * (0.7f * strength + 0.3f);

    public Vector3 PlayerVelocity(Technique tech, float yaw, float? speed = null)
    {
        var fwd = MathUtil.Forward(0, yaw);
        return tech switch
        {
            Technique.Stand => Vector3.Zero,
            Technique.JumpThrow => new Vector3(0, 0, JumpVz),
            Technique.CrouchJumpThrow => new Vector3(0, 0, JumpVz + JumpThrowVzDucking - JumpThrowVz),
            Technique.RunJumpThrow => fwd * (speed ?? RunSpeed) + new Vector3(0, 0, JumpVz),
            Technique.WalkJumpThrow => fwd * (speed ?? WalkSpeed) + new Vector3(0, 0, JumpVz),
            Technique.RunThrow or Technique.WalkThrow => fwd * (speed ?? MoveSpeed(tech)),
            _ => Vector3.Zero,
        };
    }

    // Ground movement from standing still (Source rules, 64 tick): friction (5.2, stop speed 80), then acceleration
    // 5.5 × max(250, goal) × (weapon speed / 250); shift-walk eases into its goal speed over the last 5 u/s.
    // Walking: 21, 36, 50, 65, 79, 94, 107, 120, 127.4 u/s on ticks 1–9, full speed after ~11 u.
    public const float SvAccelerate = 5.5f, SvFriction = 5.2f, SvStopSpeed = 80f, TickRate = 64f;

    /// <summary>Ground speed after moving <paramref name="dist"/> units straight ahead from standing still.</summary>
    public float TakeoffSpeed(Technique tech, float dist) => OnTheWay(tech, dist, 0).speed;

    /// <summary>The grenade is made this many ticks after the button is let go.</summary>
    public const int ReleaseTicks = 7;

    /// <summary>
    /// A moving throw begun (jump, or button let go) after <paramref name="dist"/> units: the speed the grenade gets and how far
    /// along the player is by then. A jump freezes the speed at the takeoff; without one the player runs on, still
    /// speeding up, until the grenade is made.
    /// </summary>
    public (float speed, float along) Release(Technique tech, float dist)
        => tech.Jumps() ? TakeoffSpeed(tech, dist) is var v ? (v, dist + LatchTravel(v)) : default : OnTheWay(tech, dist, ReleaseTicks);

    /// <summary>Speed and place so many ticks after passing a point of the run.</summary>
    private (float speed, float along) OnTheWay(Technique tech, float dist, float ticks)
    {
        float goal = MoveSpeed(tech);
        if (goal <= 0) return (0, dist);
        float v = 0, x = 0, dt = 1f / TickRate, left = -1f; // left: ticks still to go, once the point is passed
        for (int i = 0; i < 400; i++)
        {
            if (v > 0) v = MathF.Max(0, v - MathF.Max(v, SvStopSpeed) * SvFriction * dt);
            float add = goal - v;
            if (add > 0)
            {
                float acc = SvAccelerate * dt * MathF.Max(250f, goal) * (RunSpeed / 250f);
                if (tech.Walks() && v > goal - 5f) acc *= MathF.Max(0, (goal - v) / 5f);
                v += MathF.Min(acc, add);
            }
            float step = v * dt;
            if (left >= 0)
            {
                if (left <= 1f) return (v, x + step * left);
                left -= 1f;
            }
            else if (x + step >= dist)
            {
                if (ticks <= 0) return (v, dist);
                left = ticks - (1f - (dist - x) / step);
            }
            x += step;
        }
        return (goal, dist + goal * ticks * dt);
    }

    /// <summary>A jumpthrow uses the state 0.1 s after the jump: this far further along at the takeoff speed.</summary>
    public float LatchTravel(float speed) => speed * JumpThrowLatch;

    /// <summary>
    /// The server's clock is a float: the longer the map has been running, the coarser its steps (0.12 ms after 20 minutes,
    /// 0.24 ms after 35, 0.98 ms after 2 1/4 hours). The moment a jumpthrow takes the player's state from is off by about
    /// that much, differently each time: from the same spot with the same aim the launch is up to 1.4 u/s faster or slower
    /// after four hours (recorded 2026-12-17), next to nothing on a fresh server.
    /// </summary>
    public static float ClockStep(float serverTime) => MathF.BitIncrement(MathF.Max(serverTime, 1f)) - MathF.Max(serverTime, 1f);

    /// <summary>The share of a clock step to try for the k-th of several varied throws.</summary>
    public static float Jitter(int k) => (k & 3) switch { 0 => 1f, 1 => -1f, 2 => 0.5f, _ => -0.5f };

    /// <param name="early">Jumpthrows: the state is taken this many seconds earlier than usual.</param>
    public (Vector3 pos, Vector3 vel) Launch(ThrowSpec s, float early = 0)
    {
        float str = s.Click.Strength();
        var eye = s.Feet + new Vector3(0, 0, s.Tech switch
        {
            Technique.CrouchThrow => CrouchEyeHeight - s.Lowered,
            _ when !s.Tech.Jumps() => EyeHeight - s.Lowered,
            Technique.CrouchJumpThrow => CrouchEyeHeight + CrouchJumpEyeOffset,
            _ => EyeHeight + JumpEyeOffset,
        });
        var moving = PlayerVelocity(s.Tech, s.Yaw, s.Speed);
        if (early != 0 && s.Tech.Jumps())
        {
            eye -= moving * early;
            moving.Z += Gravity * early;
        }
        return FromState(eye, s.Pitch, s.Yaw, str, moving);
    }

    /// <summary>
    /// Launch from the exact player state at release, as the game computes it (used to check the formula against
    /// every real throw). Applies the jump rule: rising in the air within the window → the state at the jumpthrow
    /// point. That state comes from the player's recorded movement (history: oldest first, one entry per tick) when
    /// available, which also covers steering in the air; otherwise the arc is rewound with the current velocity.
    /// </summary>
    public (Vector3 pos, Vector3 vel) Predict(Vector3 eye, float pitch, float yaw, float strength, Vector3 playerVel,
        bool onGround = true, bool ducking = false, IReadOnlyList<(Vector3 Eye, Vector3 Vel)>? history = null)
    {
        float vzThrow = ducking ? JumpThrowVzDucking : JumpThrowVz;
        if (!onGround && playerVel.Z > 0 && playerVel.Z < vzThrow)
        {
            float back = (vzThrow - playerVel.Z) / Gravity; // seconds since the player passed that point
            if (back <= JumpThrowWindow)
            {
                if (history is not null && PointInHistory(history, vzThrow) is { } h) (eye, playerVel) = h;
                else
                {
                    eye -= new Vector3(playerVel.X * back, playerVel.Y * back, playerVel.Z * back + 0.5f * Gravity * back * back);
                    playerVel = playerVel with { Z = vzThrow };
                }
            }
        }
        return FromState(eye, pitch, yaw, strength, playerVel);
    }

    /// <summary>Eye and velocity where the upward speed crossed vz, interpolated between the two ticks around it.</summary>
    private static (Vector3 eye, Vector3 vel)? PointInHistory(IReadOnlyList<(Vector3 Eye, Vector3 Vel)> h, float vz)
    {
        for (int i = h.Count - 1; i > 0; i--)
        {
            var (a, b) = (h[i - 1], h[i]);
            if (a.Vel.Z >= vz && b.Vel.Z < vz && a.Vel.Z - b.Vel.Z < 50) // a falling-speed step, not the jump itself
            {
                float f = (a.Vel.Z - vz) / (a.Vel.Z - b.Vel.Z);
                return (Vector3.Lerp(a.Eye, b.Eye, f), Vector3.Lerp(a.Vel, b.Vel, f) with { Z = vz });
            }
            if (b.Vel.Z <= 0) break; // reached the ground before the crossing
        }
        return null;
    }

    private (Vector3 pos, Vector3 vel) FromState(Vector3 eye, float pitch, float yaw, float strength, Vector3 playerVel)
    {
        var fwd = MathUtil.Forward(AdjustPitch(pitch), yaw);
        var pos = eye + new Vector3(0, 0, strength * 12f - 12f) + fwd * ForwardOffset;
        var vel = fwd * Speed(strength) + playerVel * PlayerVelFactor;
        return (pos, vel);
    }

    /// <summary>Speed at which the run-up has to start (for running/walking throws).</summary>
    public float MoveSpeed(Technique t) => t switch
    {
        _ when t.Runs() => RunSpeed,
        _ when t.Walks() => WalkSpeed,
        _ => 0,
    };
}
