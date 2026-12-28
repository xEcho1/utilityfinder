using System.Numerics;
using CounterStrikeSharp.API;
using CounterStrikeSharp.API.Core;
using UtilityFinder.Model;
using UtilityFinder.Util;

namespace UtilityFinder.Sim;

/// <summary>Snapshot of a player at the moment a grenade appeared.</summary>
public sealed record PlayerSnap(Vector3 Feet, Vector3 Eye, float Pitch, float Yaw, Vector3 Velocity, float Strength,
    bool OnGround = true, bool Ducking = false, IReadOnlyList<(Vector3 Eye, Vector3 Vel)>? History = null);

/// <summary>A grenade thrown by a real player, followed until it detonates.</summary>
public sealed class UserThrow
{
    public required CCSPlayerController Player;
    public required NadeType Nade;
    public required PlayerSnap Snap;
    /// <summary>An incendiary, not a molotov.</summary>
    public bool Incendiary;
    public Vector3 StartPos;
    public Vector3 StartVel;
    public float StartTime;
    public Vector3 LastPos;
    public int StillTicks;
    /// <summary>Position every tick from the first tracked tick (diagnostics).</summary>
    public readonly List<Vector3> Path = [];
    public string? Physics;
}

/// <summary>
/// Follows grenades thrown by players (not the simulator's): used for "throw to mark the target",
/// the background throw recording and the report after a throw at a shown lineup. Player state is captured on the tick the projectile spawns.
/// </summary>
public sealed class UserThrows(Func<bool> simSpawning)
{
    private readonly Dictionary<int, float> _strength = [];          // slot -> last held throw strength
    private readonly Dictionary<int, Queue<(Vector3 Eye, Vector3 Vel)>> _history = []; // slot -> last ticks of movement
    private const int HistoryTicks = 40;
    private readonly List<(CBaseCSGrenadeProjectile proj, UserThrow t)> _flying = [];

    /// <summary>Fires when a user grenade spawned (initial state known).</summary>
    public event Action<UserThrow>? Thrown;
    /// <summary>Fires when it detonated (or came to rest, for smokes).</summary>
    public event Action<UserThrow, Vector3>? Detonated;

    public void OnTick()
    {
        foreach (var p in Utilities.GetPlayers())
        {
            if (!p.IsValid || p.IsBot) continue;
            if (p.PlayerPawn.Value is { IsValid: true } hp && hp.AbsOrigin is { } o)
            {
                if (!_history.TryGetValue(p.Slot, out var q)) _history[p.Slot] = q = new Queue<(Vector3, Vector3)>();
                q.Enqueue((o.ToV3() + new Vector3(0, 0, hp.ViewOffset.Z), hp.AbsVelocity.ToV3()));
                while (q.Count > HistoryTicks) q.Dequeue();
            }
            var w = p.PlayerPawn.Value?.WeaponServices?.ActiveWeapon.Value;
            if (w is null || !w.IsValid) continue;
            if (w.DesignerName is "weapon_smokegrenade" or "weapon_flashbang" or "weapon_hegrenade" or "weapon_molotov" or "weapon_incgrenade")
                _strength[p.Slot] = new CBaseCSGrenade(w.Handle).ThrowStrength;
        }

        float now = Server.CurrentTime;
        for (int i = _flying.Count - 1; i >= 0; i--)
        {
            var (proj, t) = _flying[i];
            if (!proj.IsValid)
            {
                _flying.RemoveAt(i);
                Detonated?.Invoke(t, t.LastPos);
                continue;
            }
            var pos = proj.AbsOrigin!.ToV3();
            t.LastPos = pos;
            t.Path.Add(pos);
            t.Physics ??= Simulator.PhysicsInfo(proj);
            if (t.Nade == NadeType.Smoke)
            {
                bool moved = Vector3.DistanceSquared(pos, t.StartPos) > 4f * 4f;
                t.StillTicks = moved && proj.AbsVelocity.ToV3().Length() < 0.5f ? t.StillTicks + 1 : 0;
                if (t.StillTicks == 3)
                {
                    _flying.RemoveAt(i);
                    Detonated?.Invoke(t, pos);
                    continue;
                }
            }
            if (now - t.StartTime > 20f) _flying.RemoveAt(i);
        }
    }

    /// <summary>
    /// The pawn's ThrowStrength eases toward 0, 0.5 or 1 and can be read mid-way (0.46, 0.48); the throw itself uses
    /// the target value.
    /// </summary>
    private static float SnapStrength(float s)
    {
        foreach (var target in new[] { 0f, 0.5f, 1f })
            if (MathF.Abs(s - target) < 0.1f) return target;
        return s;
    }

    public void OnEntitySpawned(CEntityInstance entity)
    {
        if (simSpawning()) return;
        var nade = TypeText.FromProjectile(entity.DesignerName);
        if (nade is null) return;

        // Snapshot all human players now; the owner is only known once the entity is set up.
        var snaps = new Dictionary<int, PlayerSnap>();
        foreach (var p in Utilities.GetPlayers())
        {
            var pawn = p.PlayerPawn.Value;
            if (!p.IsValid || p.IsBot || pawn is null || !pawn.IsValid) continue;
            var feet = pawn.AbsOrigin!.ToV3();
            var eye = feet + new Vector3(0, 0, pawn.ViewOffset.Z);
            uint flags = pawn.Flags; // bit 0: on ground, bit 1: ducking
            snaps[p.Slot] = new PlayerSnap(feet, eye, pawn.EyeAngles.X, pawn.EyeAngles.Y, pawn.AbsVelocity.ToV3(),
                SnapStrength(_strength.GetValueOrDefault(p.Slot, 1f)), (flags & 1) != 0, (flags & 2) != 0,
                _history.TryGetValue(p.Slot, out var hist) ? [.. hist] : null);
        }

        var handle = entity.Handle;
        Server.NextFrame(() =>
        {
            var proj = new CBaseCSGrenadeProjectile(handle);
            if (!proj.IsValid || proj.Globalname == "utilityfinder_sim" || proj.Globalname == "utilityfinder_test") return;
            var ownerPawn = proj.Thrower.Value;
            if (ownerPawn is null || !ownerPawn.IsValid) return;
            var player = Utilities.GetPlayers().FirstOrDefault(p => p.PlayerPawn.Index == ownerPawn.Index);
            if (player is null || !snaps.TryGetValue(player.Slot, out var snap)) return;

            var t = new UserThrow
            {
                Player = player, Nade = nade.Value, Snap = snap,
                StartPos = proj.InitialPosition.ToV3(), StartVel = proj.InitialVelocity.ToV3(),
                Incendiary = nade == NadeType.Molly && new CMolotovProjectile(handle).IsIncGrenade,
                StartTime = Server.CurrentTime, LastPos = proj.AbsOrigin!.ToV3(),
            };
            if (t.StartVel.LengthSquared() < 1) t.StartVel = proj.AbsVelocity.ToV3();
            _flying.Add((proj, t));
            Thrown?.Invoke(t);
        });
    }

    public void Clear() { _flying.Clear(); _history.Clear(); }
}
