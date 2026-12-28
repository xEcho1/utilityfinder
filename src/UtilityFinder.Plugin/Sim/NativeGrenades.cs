using System.Numerics;
using CounterStrikeSharp.API.Core;
using CounterStrikeSharp.API.Modules.Memory.DynamicFunctions;
using CounterStrikeSharp.API.Modules.Utils;
using UtilityFinder.Util;

namespace UtilityFinder.Sim;

/// <summary>
/// The game's own smoke factory (CSmokeGrenadeProjectile::Create). A smoke made with CreateEntityByName flies and
/// rests but never pops, so visible test smokes go through this. Signature from MatchZy's gamedata (Nov 2026),
/// checked to match exactly once in server.dll on 2026-12-13. If a CS2 update breaks it, Smoke() returns null and
/// the caller falls back to the plain entity.
/// HE grenades and molotovs made with CreateEntityByName never go off either (no fuse think, no weapon data: an HE gets its
/// damage and radius from the weapon's data by item number, a molotov or incendiary its fire). Their factories
/// (CHEGrenadeProjectile::Create, CMolotovProjectile::Create) take position, angles, velocity, spin, thrower and item number;
/// read from server.dll on 2026-12-21 (HE: fuse 1.5 s, gravity 0.4, friction 0.2, bounce 0.45 set there), each pattern
/// matching exactly once. Windows only; elsewhere null and the caller falls back.
/// </summary>
public static class NativeGrenades
{
    private const string SmokeCreateWindows =
        "48 89 5C 24 ? 48 89 6C 24 ? 48 89 74 24 ? 57 41 56 41 57 48 83 EC ? 48 8B B4 24 ? ? ? ?";
    private const string SmokeCreateLinux = "55 4C 89 C1 48 89 E5 41 57 41 56";
    private const int SmokeItemIndex = 45; // weapon_smokegrenade

    private static readonly Lazy<MemoryFunctionWithReturn<IntPtr, IntPtr, IntPtr, IntPtr, IntPtr, int, int, CSmokeGrenadeProjectile>?> SmokeCreate = new(() =>
    {
        try { return new(OperatingSystem.IsWindows() ? SmokeCreateWindows : SmokeCreateLinux); }
        catch { return null; }
    });

    private const string HeCreateWindows =
        "48 89 5C 24 ? 48 89 6C 24 ? 48 89 74 24 ? 57 48 83 EC ? 48 8B AC 24 ? ? ? ? 49 8B F8 4C 8B C2 0F 29 74 24 ? 48 8B D1 0F 29 7C 24 ? 48 8B D9 4C 8B CD 48 8D 0D ? ? ? ? E8 ? ? ? ? F3 0F 10 0D";
    private const string MolotovCreateWindows =
        "48 8B C4 48 89 58 ? 48 89 70 ? 48 89 78 ? 4C 89 40 ? 55 41 54 41 55 41 56 41 57 48 8D 6C 24 ? 48 81 EC ? ? ? ? 45 33 FF 0F 29 70 ? 4C 8B E1";
    public const int HeItemIndex = 44, MolotovItemIndex = 46, IncItemIndex = 48;

    private static Lazy<MemoryFunctionWithReturn<IntPtr, IntPtr, IntPtr, IntPtr, IntPtr, int, IntPtr>?> Factory(string windows) => new(() =>
    {
        if (!OperatingSystem.IsWindows()) return null;
        try { return new(windows); }
        catch { return null; }
    });
    private static readonly Lazy<MemoryFunctionWithReturn<IntPtr, IntPtr, IntPtr, IntPtr, IntPtr, int, IntPtr>?> HeCreate = Factory(HeCreateWindows);
    private static readonly Lazy<MemoryFunctionWithReturn<IntPtr, IntPtr, IntPtr, IntPtr, IntPtr, int, IntPtr>?> MolotovCreate = Factory(MolotovCreateWindows);

    /// <summary>
    /// A real HE grenade or molotov (<paramref name="incendiary"/>: the CT one, with its own fire) that goes off as thrown ones do.
    /// Null when the factory isn't found (CS2 update, Linux).
    /// </summary>
    public static CBaseCSGrenadeProjectile? Create(Model.NadeType nade, Vector3 pos, Vector3 vel, CCSPlayerPawn? pawn, bool incendiary = false)
    {
        var create = nade switch { Model.NadeType.HE => HeCreate.Value, Model.NadeType.Molly => MolotovCreate.Value, _ => null };
        if (create is null) return null;
        try
        {
            var p = new Vector(pos.X, pos.Y, pos.Z);
            var a = new QAngle(0, 0, 0);
            var v = new Vector(vel.X, vel.Y, vel.Z);
            var av = new Vector(0, 0, 0);
            int item = nade == Model.NadeType.HE ? HeItemIndex : incendiary ? IncItemIndex : MolotovItemIndex;
            var raw = create.Invoke(p.Handle, a.Handle, v.Handle, av.Handle, pawn is { IsValid: true } ? pawn.Handle : IntPtr.Zero, item);
            if (raw == IntPtr.Zero) return null;
            CBaseCSGrenadeProjectile proj = nade == Model.NadeType.HE ? new CHEGrenadeProjectile(raw) : new CMolotovProjectile(raw);
            if (!proj.IsValid) return null;
            proj.InitialPosition.X = pos.X; proj.InitialPosition.Y = pos.Y; proj.InitialPosition.Z = pos.Z;
            proj.InitialVelocity.X = vel.X; proj.InitialVelocity.Y = vel.Y; proj.InitialVelocity.Z = vel.Z;
            if (proj is CMolotovProjectile m) m.IsIncGrenade = incendiary;
            proj.Teleport(p, a, v);
            if (pawn is { IsValid: true })
            {
                proj.TeamNum = pawn.TeamNum;
                proj.Thrower.Raw = pawn.EntityHandle.Raw;
                proj.OriginalThrower.Raw = pawn.EntityHandle.Raw;
                proj.OwnerEntity.Raw = pawn.EntityHandle.Raw;
            }
            return proj;
        }
        catch { return null; }
    }

    public static CSmokeGrenadeProjectile? Smoke(Vector3 pos, Vector3 vel, CCSPlayerPawn? pawn)
    {
        var create = SmokeCreate.Value;
        if (create is null) return null;
        try
        {
            var p = new Vector(pos.X, pos.Y, pos.Z);
            var a = new QAngle(0, 0, 0);
            var v = new Vector(vel.X, vel.Y, vel.Z);
            var av = new Vector(0, 0, 0);
            var proj = create.Invoke(p.Handle, a.Handle, v.Handle, av.Handle, IntPtr.Zero, SmokeItemIndex, pawn?.TeamNum ?? 2);
            if (proj is null || !proj.IsValid) return null;
            // The factory does not launch the projectile on its own.
            proj.InitialPosition.X = pos.X; proj.InitialPosition.Y = pos.Y; proj.InitialPosition.Z = pos.Z;
            proj.InitialVelocity.X = vel.X; proj.InitialVelocity.Y = vel.Y; proj.InitialVelocity.Z = vel.Z;
            proj.Teleport(p, a, v);
            if (pawn is { IsValid: true })
            {
                proj.TeamNum = pawn.TeamNum;
                proj.Thrower.Raw = pawn.EntityHandle.Raw;
                proj.OriginalThrower.Raw = pawn.EntityHandle.Raw;
                proj.OwnerEntity.Raw = pawn.EntityHandle.Raw;
            }
            return proj;
        }
        catch { return null; }
    }
}
