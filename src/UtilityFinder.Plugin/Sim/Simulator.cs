using System.Numerics;
using CounterStrikeSharp.API;
using CounterStrikeSharp.API.Core;
using CounterStrikeSharp.API.Modules.Memory;
using CounterStrikeSharp.API.Modules.Utils;
using UtilityFinder.Model;
using UtilityFinder.Util;

namespace UtilityFinder.Sim;

/// <param name="Flames">Molotovs asked for their fire: where its flames burned once it had spread (empty: no fire came up).</param>
public sealed record SimResult(bool Detonated, Vector3 Position, float Flight, IReadOnlyList<Vector3>? Path, string? Physics = null,
    IReadOnlyList<Vector3>? Vels = null, IReadOnlyList<Vector3>? Flames = null);

/// <summary>
/// Throws real grenade projectiles in the engine and reports where/when they "detonate".
/// Grenades in flight don't collide with each other, so many fly at once. Detonated effects
/// (smoke volume, fire) would affect later throws, so they're removed immediately:
///  - smoke: detected when it comes to rest (that's when CS2 pops it) and removed before it pops;
///  - HE / flash: the engine removes the projectile at the fuse; its last position is the detonation;
///  - molotov: removed by the engine on ground burst; any inferno spawned during a search is deleted, unless the throw
///    asked for its fire: then it burns until it has spread (players don't see it, it hurts nobody) and its flames are reported.
/// All callbacks run on the game thread (OnTick), so awaiting these tasks stays on the game thread.
/// </summary>
public sealed class Simulator(UtilityFinderPlugin plugin)
{
    private sealed class Pending
    {
        public required NadeType Nade;
        public required Vector3 Pos;
        public required Vector3 Vel;
        public bool KeepPath;
        public bool Fire, Incendiary;
        public CCSPlayerPawn? Owner;
        public required TaskCompletionSource<SimResult> Tcs;
    }

    private sealed class Active
    {
        public required Pending Req;
        public required CBaseCSGrenadeProjectile Proj;
        public float Start;
        public Vector3 LastPos;
        public int StillTicks;
        public bool Moved;
        public bool PhysicsFixed;
        public List<Vector3>? Path;
        public List<Vector3>? Vels;
        public string? Physics;
        /// <summary>Fire wanted: the burst, then its fire.</summary>
        public float BurstAt = -1;
        public Vector3 BurstPos;
        public CInferno? Inferno;
        public float FireAt;
    }

    /// <summary>Fires of simulated molotovs: nobody sees them, and they hurt nobody.</summary>
    private readonly Dictionary<uint, CInferno> _fires = [];
    /// <summary>Fires that came up during a search, not yet given to a throw.</summary>
    private readonly List<(CInferno Fire, int Tick)> _newFires = [];

    private readonly Queue<Pending> _queue = new();
    private readonly List<Active> _active = [];

    /// <summary>The pawn used as "thrower" of simulated grenades (needed for some engine logic).</summary>
    public CCSPlayerPawn? ThrowerPawn { get; set; }

    public bool Busy => _queue.Count > 0 || _active.Count > 0;
    /// <summary>True while this class is creating a projectile (so spawn listeners can ignore it).</summary>
    public bool Spawning { get; private set; }
    public int Queued => _queue.Count;
    public int InFlight => _active.Count;
    public long Completed { get; private set; }

    /// <param name="owner">
    /// Who the grenade counts as thrown by. The engine never lets a grenade hit its own thrower, so a simulated
    /// throw started at a player's hand must be owned by that player or it bounces off their body.
    /// </param>
    public Task<SimResult> Run(NadeType nade, Vector3 pos, Vector3 vel, bool keepPath = false, CCSPlayerPawn? owner = null)
    {
        var tcs = new TaskCompletionSource<SimResult>(); // continuations run inline on the game thread
        _queue.Enqueue(new Pending { Nade = nade, Pos = pos, Vel = vel, KeepPath = keepPath, Owner = owner, Tcs = tcs });
        return tcs.Task;
    }

    /// <summary>A molotov (incendiary: the CT one) whose fire is let spread; the result has its flames.</summary>
    public Task<SimResult> RunFire(Vector3 pos, Vector3 vel, bool incendiary)
    {
        var tcs = new TaskCompletionSource<SimResult>();
        _queue.Enqueue(new Pending { Nade = NadeType.Molly, Pos = pos, Vel = vel, Fire = true, Incendiary = incendiary, Tcs = tcs });
        return tcs.Task;
    }

    public Task<SimResult> Run(NadeType nade, ThrowModel model, ThrowSpec spec, bool keepPath = false)
    {
        var (pos, vel) = model.Launch(spec);
        return Run(nade, pos, vel, keepPath);
    }

    public void CancelAll()
    {
        _needThrowPhysics.Clear();
        while (_queue.Count > 0) _queue.Dequeue().Tcs.TrySetCanceled();
        foreach (var a in _active)
        {
            if (a.Proj.IsValid) a.Proj.Remove();
            a.Req.Tcs.TrySetCanceled();
        }
        _active.Clear();
        PutOutFires();
    }

    private readonly List<(CBaseCSGrenadeProjectile Proj, Vector3 Start)> _needThrowPhysics = [];

    /// <summary>
    /// Gives a projectile spawned outside a search (test detonations) a thrown grenade's physics. Created
    /// projectiles start at gravity/friction/elasticity 1, so a test smoke keeps bouncing and never comes to rest
    /// (smokes only pop at rest). As in the search, the values can only be written once it has moved.
    /// </summary>
    public void UseThrowPhysics(CBaseCSGrenadeProjectile proj, Vector3 start) => _needThrowPhysics.Add((proj, start));

    public void OnTick()
    {
        for (int i = _needThrowPhysics.Count - 1; i >= 0; i--)
        {
            var (p, start) = _needThrowPhysics[i];
            if (!p.IsValid) { _needThrowPhysics.RemoveAt(i); continue; }
            if (Vector3.DistanceSquared(p.AbsOrigin!.ToV3(), start) > 0.25f)
            {
                ApplyThrowPhysics(p);
                _needThrowPhysics.RemoveAt(i);
            }
        }

        // 1) Spawn new projectiles up to the concurrency limit.
        int max = Math.Max(1, plugin.Config.MaxConcurrentProjectiles);
        while (_active.Count < max && _queue.Count > 0)
        {
            var req = _queue.Dequeue();
            try
            {
                var proj = Spawn(req.Nade, req.Pos, req.Vel, req.Owner, req.Incendiary);
                if (proj is null)
                {
                    req.Tcs.TrySetResult(new SimResult(false, req.Pos, 0, null));
                    continue;
                }
                _active.Add(new Active
                {
                    Req = req, Proj = proj, Start = Server.CurrentTime, LastPos = req.Pos,
                    Path = req.KeepPath ? [req.Pos] : null,
                    Vels = req.KeepPath ? [req.Vel] : null,
                });
            }
            catch (Exception ex)
            {
                req.Tcs.TrySetException(ex);
            }
        }

        // 2) Track the ones in flight.
        float now = Server.CurrentTime;
        for (int i = _active.Count - 1; i >= 0; i--)
        {
            if (i >= _active.Count) continue; // whoever waited for the last one has cancelled the rest
            var a = _active[i];
            float t = now - a.Start;
            if (a.BurstAt >= 0)
            {
                Burn(i, a, now);
                continue;
            }
            if (!a.Proj.IsValid)
            {
                if (!a.Moved && a.Req.Nade == NadeType.Smoke)
                {
                    // Vanished before it ever flew: report as a failure, never as a landing.
                    a.Physics += $" | entity vanished after {a.Path?.Count ?? 0} tick(s) without moving";
                    Finish(i, a, false, a.LastPos, t);
                    continue;
                }
                Finish(i, a, true, a.LastPos, t);
                continue;
            }
            var pos = a.Proj.AbsOrigin!.ToV3();
            if (a.Req.Nade != NadeType.Smoke && (a.Proj.DetonationRecorded || a.Proj.ExplodeEffectTickBegin > 0))
            {
                // Exploded but the entity is still around for a moment.
                a.Proj.Remove();
                Finish(i, a, true, pos, t);
                continue;
            }
            var vel = a.Proj.AbsVelocity.ToV3();
            if (!a.PhysicsFixed && Vector3.DistanceSquared(pos, a.Req.Pos) > 0.25f)
            {
                // Created grenades start with gravity/friction/bounce 1/1/1; real throws use 0.4/0.2/0.45. Set them once
                // it flies, then put it exactly where a real throw would be by now (same formula the engine uses).
                a.PhysicsFixed = true;
                // Flight time so far, from how far it got (the spawn tick itself does not move it).
                var hv = new Vector2(a.Req.Vel.X, a.Req.Vel.Y);
                var hd = new Vector2(pos.X - a.Req.Pos.X, pos.Y - a.Req.Pos.Y);
                float dt = hv.Length() > 1f ? hd.Length() / hv.Length() : 1f / 64f;
                var g = new Vector3(0, 0, -800f * ThrowGravity);
                var fixedPos = a.Req.Pos + a.Req.Vel * dt + 0.5f * g * dt * dt;
                var fixedVel = a.Req.Vel + g * dt;
                ApplyThrowPhysics(a.Proj);
                a.Proj.Teleport(fixedPos.ToVector(), new QAngle(0, 0, 0), fixedVel.ToVector());
                pos = fixedPos;
                vel = fixedVel;
            }
            if (a.PhysicsFixed) a.Physics ??= PhysicsInfo(a.Proj);
            a.LastPos = pos;
            a.Path?.Add(pos);
            a.Vels?.Add(vel);

            if (a.Req.Nade == NadeType.Smoke)
            {
                // A fresh projectile waits a tick or two before physics moves it: only count rest once it has flown.
                if (Vector3.DistanceSquared(pos, a.Req.Pos) > 4f * 4f) a.Moved = true;
                a.StillTicks = a.Moved && vel.Length() < 0.5f ? a.StillTicks + 1 : 0;
                if (a.StillTicks >= 3)
                {
                    a.Proj.Remove();
                    Finish(i, a, true, pos, t);
                    continue;
                }
            }
            if (t > plugin.Config.SimTimeout)
            {
                a.Proj.Remove();
                Finish(i, a, false, pos, t);
            }
        }
        DropUnclaimedFires();
    }

    private void Finish(int index, Active a, bool detonated, Vector3 pos, float t)
    {
        if (detonated && a.Req.Fire && a.BurstAt < 0)
        {
            // its fire comes up now or in a moment: wait for it
            a.BurstAt = Server.CurrentTime;
            a.BurstPos = pos;
            a.Physics = FormattableString.Invariant($"{t}");
            return;
        }
        _active.RemoveAt(index);
        Completed++;
        a.Req.Tcs.TrySetResult(new SimResult(detonated, pos, t, a.Path, a.Physics, a.Vels));
    }

    /// <summary>
    /// The fire of a molotov thrown for its fire: found by where it burst, then left until it has spread. In the open a molotov
    /// fire grows for up to about 1.9 s, an incendiary's about 0.6 s; at walls a molotov's can pause 3 s and grow for 4.8 s,
    /// an incendiary's 1.7 s (de_nuke, de_dust2, 2026-12-21; 16 flames at most).
    /// </summary>
    private void Burn(int index, Active a, float now)
    {
        float flight = float.Parse(a.Physics!, System.Globalization.CultureInfo.InvariantCulture);
        if (a.Inferno is null)
        {
            // after a burst in the air it starts on what is below
            var start = plugin.MapStore.Bvh is { } solid && Model.Fire.Start(a.BurstPos, solid) is { } below ? below : a.BurstPos;
            int best = -1; float bestD = 64f;
            for (int k = 0; k < _newFires.Count; k++)
            {
                var f = _newFires[k].Fire;
                if (!f.IsValid) continue;
                float d = Vector3.Distance(f.AbsOrigin!.ToV3(), start);
                if (d < bestD) (best, bestD) = (k, d);
            }
            if (best >= 0)
            {
                a.Inferno = _newFires[best].Fire;
                _newFires.RemoveAt(best);
                a.FireAt = now;
            }
            else if (now - a.BurstAt > 0.25f)
            {
                // none came up (it burst too high, on a slope, in water or in a smoke)
                _active.RemoveAt(index);
                Completed++;
                a.Req.Tcs.TrySetResult(new SimResult(true, a.BurstPos, flight, a.Path, null, a.Vels, []));
                return;
            }
            if (a.Inferno is null) return;
        }
        var fire = a.Inferno;
        if (fire.IsValid) Quiet(fire, now);
        bool grown = fire.IsValid && (fire.FireCount >= fire.MaxFlames || now - a.FireAt >= (a.Req.Incendiary ? 2f : 5f));
        if (fire.IsValid && !grown) return;
        var flames = fire.IsValid ? Flames(fire) : [];
        if (fire.IsValid) { _fires.Remove(fire.Index); fire.Remove(); }
        _active.RemoveAt(index);
        Completed++;
        a.Req.Tcs.TrySetResult(new SimResult(true, a.BurstPos, flight, a.Path, null, a.Vels, flames));
    }

    /// <summary>Where the flames of a fire are now.</summary>
    public static List<Vector3> Flames(CInferno fire)
    {
        int n = Math.Clamp(fire.FireCount, 0, 64);
        var list = new List<Vector3>(n);
        int at = Schema.GetSchemaOffset("CInferno", "m_firePositions");
        var xyz = new float[3];
        for (int k = 0; k < n; k++)
        {
            System.Runtime.InteropServices.Marshal.Copy(fire.Handle + at + 12 * k, xyz, 0, 3);
            list.Add(new Vector3(xyz[0], xyz[1], xyz[2]));
        }
        return list;
    }

    /// <summary>Its damage is always still to come.</summary>
    private static void Quiet(CInferno fire, float now)
    {
        fire.DamageTimer.Timestamp = now + 5f;
        fire.DamageRampTimer.Timestamp = now + 5f;
    }

    private void PutOutFires()
    {
        foreach (var f in _fires.Values) if (f.IsValid) f.Remove();
        _fires.Clear();
        foreach (var (f, _) in _newFires) if (f.IsValid) f.Remove();
        _newFires.Clear();
    }

    /// <summary>Players never get the fires of simulated molotovs.</summary>
    public void HideFires(CCheckTransmitInfoList list)
    {
        if (_fires.Count == 0) return;
        foreach (var (info, _) in list)
            foreach (uint index in _fires.Keys) info.TransmitEntities.Remove(index);
    }

    /// <summary>
    /// Fire during a search: kept, hidden and harmless for a moment if a throw waits for its fire, else deleted so it
    /// can't interact with later throws.
    /// </summary>
    public void OnEntitySpawned(CEntityInstance entity)
    {
        if (!Busy) return;
        if (entity.DesignerName is "inferno")
        {
            var handle = entity.Handle;
            bool wanted = _active.Any(a => a.Req.Fire);
            if (wanted)
            {
                var fire = new CInferno(handle);
                _fires[fire.Index] = fire;
                _newFires.Add((fire, Server.TickCount));
            }
            Server.NextFrame(() =>
            {
                var e = new CInferno(handle);
                if (!e.IsValid) return;
                if (wanted) { Quiet(e, Server.CurrentTime); return; }
                e.Remove();
            });
        }
    }

    /// <summary>Fires nobody claimed (a player's, or a burst missed): out after a few ticks, as before.</summary>
    private void DropUnclaimedFires()
    {
        for (int k = _newFires.Count - 1; k >= 0; k--)
        {
            var (f, tick) = _newFires[k];
            if (f.IsValid && Server.TickCount - tick < 16) continue;
            _newFires.RemoveAt(k);
            if (f.IsValid) { _fires.Remove(f.Index); f.Remove(); }
        }
    }

    private CBaseCSGrenadeProjectile? Spawn(NadeType nade, Vector3 pos, Vector3 vel, CCSPlayerPawn? owner, bool incendiary = false)
    {
        Spawning = true;
        try { return SpawnProjectile(nade, pos, vel, OwnerFor(owner), "utilityfinder_sim", incendiary); }
        finally { Spawning = false; }
    }

    // Values the game's own throw code gives every grenade (read from real throws: grav 0.4, fric 0.2, elast 0.45).
    // A projectile created directly starts at 1/1/1 and would fall 2.5x too fast.
    public const float ThrowGravity = 0.4f, ThrowFriction = 0.2f, ThrowElasticity = 0.45f;

    private static void ApplyThrowPhysics(CBaseCSGrenadeProjectile p)
    {
        p.GravityScale = ThrowGravity;
        p.ActualGravityScale = ThrowGravity; // the value the engine actually uses
        p.Friction = ThrowFriction;
        p.Elasticity = ThrowElasticity;
    }

    /// <summary>Physics settings of a grenade, for comparing simulated and real ones.</summary>
    public static string PhysicsInfo(CBaseCSGrenadeProjectile p) => FormattableString.Invariant(
        $"grav {p.GravityScale:0.###}/{p.ActualGravityScale:0.###} fric {p.Friction:0.###} elast {p.Elasticity:0.###}");

    /// <summary>The requested owner, else the search player, else any human on the server: never none.</summary>
    private CCSPlayerPawn? OwnerFor(CCSPlayerPawn? owner)
    {
        if (owner is { IsValid: true }) return owner;
        if (ThrowerPawn is { IsValid: true }) return ThrowerPawn;
        return Utilities.GetPlayers().Where(p => p is { IsValid: true, IsBot: false })
            .Select(p => p.PlayerPawn.Value).FirstOrDefault(p => p is { IsValid: true });
    }

    /// <summary>Create a live grenade projectile with an exact start state. Also used for test detonations.</summary>
    public static CBaseCSGrenadeProjectile? SpawnProjectile(NadeType nade, Vector3 pos, Vector3 vel, CCSPlayerPawn? pawn, string tag, bool incendiary = false)
    {
        // HE and molotov: the game's own factory, or they never go off (the plain entity below is the fallback)
        if (nade is NadeType.HE or NadeType.Molly && NativeGrenades.Create(nade, pos, vel, pawn, incendiary) is { } made)
        {
            made.Globalname = tag;
            if (nade == NadeType.HE && tag == "utilityfinder_sim") { made.Damage = 0; made.DmgRadius = 0; }
            return made;
        }
        CBaseCSGrenadeProjectile? proj = nade switch
        {
            NadeType.HE => Utilities.CreateEntityByName<CHEGrenadeProjectile>(nade.ProjectileName()),
            NadeType.Flash => Utilities.CreateEntityByName<CFlashbangProjectile>(nade.ProjectileName()),
            NadeType.Molly => Utilities.CreateEntityByName<CMolotovProjectile>(nade.ProjectileName()),
            _ => Utilities.CreateEntityByName<CSmokeGrenadeProjectile>(nade.ProjectileName()),
        };
        if (proj is null) return null;

        proj.Teleport(pos.ToVector(), new QAngle(0, 0, 0), vel.ToVector());
        proj.DispatchSpawn();
        proj.InitialPosition.X = pos.X; proj.InitialPosition.Y = pos.Y; proj.InitialPosition.Z = pos.Z;
        proj.InitialVelocity.X = vel.X; proj.InitialVelocity.Y = vel.Y; proj.InitialVelocity.Z = vel.Z;
        proj.Globalname = tag;

        if (pawn is { IsValid: true })
        {
            proj.Thrower.Raw = pawn.EntityHandle.Raw;
            proj.OriginalThrower.Raw = pawn.EntityHandle.Raw;
            proj.OwnerEntity.Raw = pawn.EntityHandle.Raw;
            proj.TeamNum = pawn.TeamNum;
        }
        if (nade == NadeType.HE && tag == "utilityfinder_sim")
        {
            proj.Damage = 0;
            proj.DmgRadius = 0;
        }
        proj.AcceptInput("InitializeSpawnFromWorld", pawn, pawn, "");
        return proj;
    }
}
