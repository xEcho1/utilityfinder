using System.Numerics;
using System.Runtime.InteropServices;
using System.Text.Json;
using CounterStrikeSharp.API;
using CounterStrikeSharp.API.Core;
using CounterStrikeSharp.API.Modules.Memory;
using CounterStrikeSharp.API.Modules.Utils;
using Microsoft.Extensions.Logging;
using UtilityFinder.Model;
using UtilityFinder.Sim;
using UtilityFinder.Util;

namespace UtilityFinder.Dev;

/// <summary>
/// Developer oracle for HE grenades and fire: a separate server started with "-uf_fire &lt;file.json&gt;" adds bots, sets off real
/// grenades and writes what the game did to &lt;file&gt;.out.json. Never active on a normal server.
/// <code>
/// { "Trials": [ { "Kind": "molly" | "inc" | "he" | "hefuse" | "mollyair",
///                 "At": [x, y, z], "Vel": [x, y, z], "Victims": [[x, y, z], ...], "Armor": 0, "N": 10, "Seconds": 8 } ] }
/// </code>
/// Fire: every flame (place, parent) when the fire is at its largest, how the flame count grows, and the damage each victim takes.
/// HE: the health and armor each victim loses. Fuse kinds: when the grenade goes off after it is thrown (with and without a thrower).
/// </summary>
public static class FireRun
{
    public static string? RequestedFile()
    {
        var a = Environment.GetCommandLineArgs();
        int i = Array.IndexOf(a, "-uf_fire");
        return i >= 0 && i + 1 < a.Length ? a[i + 1] : null;
    }

    private sealed record Trial(string Kind, float[] At, float[]? Vel, float[][]? Victims, int Armor = 0, int N = 1, float Seconds = 8f, bool NoOwner = false, int Dummies = 0, float[][]? Extra = null);
    private sealed record Job(Trial[] Trials, float Timescale = 4f);

    /// <summary>One element of a Vector array of the entity (the API's spans of Vector can't be read).</summary>
    private static float[] Vec(CInferno inf, string field, int k)
    {
        var at = new float[3];
        Marshal.Copy(inf.Handle + Schema.GetSchemaOffset("CInferno", field) + 12 * k, at, 0, 3);
        return at;
    }

    private static Vector3 V(float[] a) => new(a[0], a[1], a[2]);

    public static void Start(UtilityFinderPlugin plugin, string file)
    {
        var job = JsonSerializer.Deserialize<Job>(File.ReadAllText(file))!;
        int victims = job.Trials.Max(t => t.Victims?.Length ?? 0);
        Server.ExecuteCommand("sv_cheats 1; bot_quota_mode normal; bot_join_after_player 0; mp_autoteambalance 0; mp_limitteams 0; bot_stop 1; bot_dont_shoot 1; " +
                              "mp_warmup_end; mp_roundtime 60; mp_freezetime 0; mp_ignore_round_win_conditions 1; mp_friendlyfire 0; mp_respawn_on_death_ct 1; mp_respawn_on_death_t 1; " +
                              $"bot_quota {victims + 1}; bot_add_t");
        for (int i = 0; i < victims; i++) Server.ExecuteCommand("bot_add_ct");
        var found = new List<object>();
        var steps = job.Trials.SelectMany(t => Enumerable.Repeat(t, t.N)).ToList();
        int at = -1, tick = 0, wait = 0, trialNo = 0;
        bool timeSet = false;
        CBaseCSGrenadeProjectile? proj = null;
        float started = 0, gone = -1;
        Vector3 last = default;
        int[] health = [], armor = [];
        int[] firstHurt = [];
        int most = 0, mostTick = 0;
        object? biggest = null;
        var growth = new List<int>();
        string? fireInfo = null;
        var dummies = new List<CPointWorldText>();
        var extra = new List<CBaseCSGrenadeProjectile>();
        var all = new Dictionary<uint, float[][]>();
        float[][]? simFlames = null;
        var ever = new List<float[]>();

        plugin.RegisterListener<Listeners.OnTick>(() =>
        {
            if (at >= steps.Count) return;
            var bots = Utilities.GetPlayers().Where(p => p is { IsValid: true, IsBot: true, IsHLTV: false }).ToList();
            var thrower = bots.FirstOrDefault(p => p.TeamNum == (int)CsTeam.Terrorist && p.PawnIsAlive);
            var cts = bots.Where(p => p.TeamNum == (int)CsTeam.CounterTerrorist).ToList();
            if (thrower?.PlayerPawn.Value is not { IsValid: true } tp || cts.Count < victims || cts.Any(p => !p.PawnIsAlive))
            {
                if (++wait % 64 == 0) foreach (var b in cts.Where(p => !p.PawnIsAlive)) b.Respawn();
                if (wait % 256 == 0 && thrower is null) Server.ExecuteCommand("bot_add_t");
                if (wait > 64 * 60) { plugin.Logger.LogError("[UF fire] bots missing: {T} T, {C} CT", thrower is null ? 0 : 1, cts.Count); at = steps.Count; Server.ExecuteCommand("quit"); }
                return;
            }
            if (!timeSet) { timeSet = true; Server.ExecuteCommand($"host_timescale {job.Timescale}"); }
            if (at < 0) { at = 0; tick = 0; }
            var t = steps[at];
            tp.Teleport(new Vector(V(t.At).X, V(t.At).Y + 3000, V(t.At).Z + 3000), new QAngle(0, 0, 0), new Vector(0, 0, 0)); // the thrower out of the way, in the air
            var vs = t.Victims ?? [];
            for (int i = 0; i < cts.Count; i++)
            {
                var pawn = cts[i].PlayerPawn.Value!;
                var place = i < vs.Length ? V(vs[i]) : V(t.At) + new Vector3(0, -2500 - 64 * i, 2500);
                pawn.Teleport(place.ToVector(), new QAngle(0, 0, 0), new Vector(0, 0, 0));
            }
            if (tick == 2)
            {
                health = new int[vs.Length]; armor = new int[vs.Length]; firstHurt = Enumerable.Repeat(-1, vs.Length).ToArray();
                for (int i = 0; i < vs.Length; i++)
                {
                    var pawn = cts[i].PlayerPawn.Value!;
                    pawn.Health = 100; Utilities.SetStateChanged(pawn, "CBaseEntity", "m_iHealth");
                    pawn.ArmorValue = t.Armor; Utilities.SetStateChanged(pawn, "CCSPlayerPawn", "m_ArmorValue");
                }
            }
            if (tick == 5)
                for (int k = 0; k < t.Dummies; k++)
                    if (Utilities.CreateEntityByName<CPointWorldText>("point_worldtext") is { } d) { d.DispatchSpawn(); dummies.Add(d); }
            if (tick == 6 && t.Kind is "sim" or "siminc")
            {
                // through the search's simulator: the fire it reports, and whether it hurt anyone
                simFlames = null;
                plugin.Simulator.RunFire(V(t.At), V(t.Vel!), t.Kind == "siminc").ContinueWith(r => simFlames = r.Result.Flames?.Select(f => new[] { f.X, f.Y, f.Z }).ToArray(), TaskContinuationOptions.ExecuteSynchronously);
                started = Server.CurrentTime; gone = -1; most = 0; mostTick = 0; biggest = null; growth.Clear(); fireInfo = null; proj = null;
            }
            else if (tick == 6)
            {
                var nade = t.Kind is "he" or "hefuse" ? NadeType.HE : NadeType.Molly;
                proj = Simulator.SpawnProjectile(nade, V(t.At), t.Vel is null ? default : V(t.Vel), t.NoOwner ? null : tp, "utilityfinder_test", t.Kind == "inc");
                foreach (var e in t.Extra ?? []) // more of the same throw at the same moment, moved by these offsets
                    if (Simulator.SpawnProjectile(nade, V(t.At) + V(e), t.Vel is null ? default : V(t.Vel), t.NoOwner ? null : tp, "utilityfinder_test", t.Kind == "inc") is { } x) extra.Add(x);
                if (proj is not null && t.Kind == "he") proj.DetonateTime = Server.CurrentTime + 0.02f;
                plugin.Logger.LogInformation("[UF fire] made {P} {N}: grav {G} item {I}", proj?.DesignerName, proj is CMolotovProjectile mm ? (mm.IsIncGrenade ? "inc" : "molly") : "", proj?.ActualGravityScale, proj is null ? -1 : 0);
                started = Server.CurrentTime; gone = -1; most = 0; mostTick = 0; biggest = null; growth.Clear(); fireInfo = null;
            }
            if (tick > 6)
            {
                if (gone < 0 && t.Kind is not ("sim" or "siminc"))
                {
                    if (proj is { IsValid: true, AbsOrigin: { } o }) last = o.ToV3();
                    if (proj is null || !proj.IsValid || proj.DetonationRecorded || proj.ExplodeEffectTickBegin > 0) gone = Server.CurrentTime - started;
                }
                for (int i = 0; i < vs.Length; i++)
                    if (firstHurt[i] < 0 && cts[i].PlayerPawn.Value!.Health < 100) firstHurt[i] = tick - 6;
                // every place a flame ever stood, and when it first did (flames can go out and others come up)
                foreach (var inf in Utilities.FindAllEntitiesByDesignerName<CInferno>("inferno"))
                    for (int k = 0; k < inf.FireCount; k++)
                    {
                        var at = Vec(inf, "m_firePositions", k);
                        if (!ever.Any(e => MathF.Abs(e[0] - at[0]) + MathF.Abs(e[1] - at[1]) + MathF.Abs(e[2] - at[2]) < 0.5f)) ever.Add([at[0], at[1], at[2], tick - 6]);
                    }
                foreach (var inf in Utilities.FindAllEntitiesByDesignerName<CInferno>("inferno"))
                    if (all.GetValueOrDefault(inf.Index)?.Length is not { } had || inf.FireCount > had)
                        all[inf.Index] = Enumerable.Range(0, inf.FireCount).Select(k => Vec(inf, "m_firePositions", k)).ToArray();
                foreach (var inf in Utilities.FindAllEntitiesByDesignerName<CInferno>("inferno").Take(1))
                {
                    int n = inf.FireCount;
                    growth.Add(n);
                    fireInfo ??= FormattableString.Invariant($"index {inf.Index} proj {proj?.Index} tick {Server.TickCount} type {inf.InfernoType} max {inf.MaxFlames} item {inf.SourceItemDefIndex} lifetime {inf.FireLifetime}");
                    if (n > most || biggest is null)
                    {
                        most = n; mostTick = tick - 6;
                        biggest = new
                        {
                            Flames = Enumerable.Range(0, n).Select(k => Vec(inf, "m_firePositions", k)).ToArray(),
                            Parents = Enumerable.Range(0, n).Select(k => Vec(inf, "m_fireParentPositions", k)).ToArray(),
                            Burning = Enumerable.Range(0, n).Select(k => Marshal.ReadByte(inf.Handle + Schema.GetSchemaOffset("CInferno", "m_bFireIsBurning") + k) != 0).ToArray(),
                            Normals = Enumerable.Range(0, n).Select(k => Vec(inf, "m_BurnNormal", k)).ToArray(),
                            Spread = inf.SpreadCount,
                        };
                    }
                }
            }
            if (++tick > 6 + (int)(t.Seconds * 64))
            {
                found.Add(new
                {
                    Trial = trialNo, t.Kind, t.At, t.Vel, t.Armor, t.NoOwner, WentOffAfter = gone, At2 = new[] { last.X, last.Y, last.Z },
                    Lost = Enumerable.Range(0, vs.Length).Select(i => new[] { 100 - cts[i].PlayerPawn.Value!.Health, t.Armor - cts[i].PlayerPawn.Value!.ArmorValue, firstHurt[i] }).ToArray(),
                    Victims = vs, Fire = fireInfo, Ever = ever.ToArray(), SimFlames = simFlames, Hidden = plugin.Simulator.Busy, All = all.Values.ToArray(), MostFlames = most, MostAtTick = mostTick, Growth = growth.Count > 0 ? growth.Where((_, k) => k % 8 == 0).ToArray() : [], Biggest = biggest,
                });
                foreach (var inf in Utilities.FindAllEntitiesByDesignerName<CInferno>("inferno")) inf.Remove();
                if (proj is { IsValid: true }) proj.Remove();
                foreach (var d in dummies) if (d.IsValid) d.Remove();
                foreach (var x in extra) if (x.IsValid) x.Remove();
                extra.Clear(); all = new(); ever = new();
                dummies.Clear();
                plugin.Logger.LogInformation("[UF fire] {N}/{M} {K}: went off after {G:0.000} s, {F} flames, lost {L}", at + 1, steps.Count, t.Kind, gone, most,
                    string.Join(" ", Enumerable.Range(0, vs.Length).Select(i => 100 - cts[i].PlayerPawn.Value!.Health)));
                at++; trialNo++; tick = 0;
                File.WriteAllText(file + ".out.json", JsonSerializer.Serialize(found));
                if (at >= steps.Count) { plugin.Logger.LogInformation("[UF fire] wrote {N} trials", found.Count); Server.ExecuteCommand("quit"); }
            }
        });
    }
}
