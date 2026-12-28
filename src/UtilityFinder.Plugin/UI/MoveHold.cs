using System.Numerics;
using CounterStrikeSharp.API;
using CounterStrikeSharp.API.Core;
using CounterStrikeSharp.API.Modules.Utils;
using UtilityFinder.Util;

namespace UtilityFinder.UI;

/// <summary>
/// Keeps a player in place while W and S drive the menu, and lets them go the way they moved before: someone who
/// flies about in noclip is still in noclip after the menu.
/// </summary>
public sealed class MoveHold
{
    private MoveType_t _before, _named; // the game keeps two: noclip changes only the first
    private bool _noclip;
    private float _gravity;
    private Vector3 _at;

    private MoveHold() { }

    public static MoveHold Start(CCSPlayerController player, CCSPlayerPawn pawn)
    {
        var h = new MoveHold
        {
            _noclip = player.NoClipEnabled || pawn.ActualMoveType == MoveType_t.MOVETYPE_NOCLIP,
            _before = pawn.ActualMoveType, _named = pawn.MoveType, _gravity = pawn.ActualGravityScale, _at = pawn.AbsOrigin!.ToV3(),
        };
        h.Hold(player, pawn);
        return h;
    }

    /// <summary>
    /// Every tick. Without a move type the game still lets a player in the air fall and steer with W and S (measured
    /// with a bot, 2026-12-17, Dev/NoclipRun), so someone held in noclip also gets no gravity and is kept in place.
    /// </summary>
    public void Keep(CCSPlayerController player, CCSPlayerPawn pawn)
    {
        // "noclip" typed while the menu is open: on or off, as they want it afterwards
        if (pawn.ActualMoveType != MoveType_t.MOVETYPE_NONE) { _before = pawn.ActualMoveType; _named = MoveType_t.MOVETYPE_WALK; _noclip = _before == MoveType_t.MOVETYPE_NOCLIP; }
        Hold(player, pawn);
    }

    private void Hold(CCSPlayerController player, CCSPlayerPawn pawn)
    {
        if (pawn.ActualMoveType != MoveType_t.MOVETYPE_NONE || pawn.MoveType != MoveType_t.MOVETYPE_NONE) Set(pawn, MoveType_t.MOVETYPE_NONE, MoveType_t.MOVETYPE_NONE);
        if (player.NoClipEnabled) Enable(player, false);
        if (!_noclip) return;
        if (pawn.ActualGravityScale != 0) Gravity(pawn, 0);
        if (Vector3.DistanceSquared(pawn.AbsOrigin!.ToV3(), _at) > 0.0001f || pawn.AbsVelocity.ToV3() != Vector3.Zero)
            pawn.Teleport(_at.ToVector(), null, new Vector(0, 0, 0));
    }

    public void End(CCSPlayerController player, CCSPlayerPawn pawn)
    {
        if (_noclip) { Gravity(pawn, _gravity); Enable(player, true); }
        static MoveType_t Free(MoveType_t t) => t == MoveType_t.MOVETYPE_NONE ? MoveType_t.MOVETYPE_WALK : t;
        Set(pawn, _noclip ? MoveType_t.MOVETYPE_NOCLIP : Free(_before), Free(_named));
    }

    /// <summary>The player died: they come back on their feet at a spawn, nothing is held any more.</summary>
    public void Drop(CCSPlayerPawn? pawn)
    {
        if (_noclip && pawn is { IsValid: true }) Gravity(pawn, _gravity);
    }

    /// <summary>Out of noclip, back on their feet.</summary>
    public static void Land(CCSPlayerController player, CCSPlayerPawn pawn)
    {
        if (!player.NoClipEnabled && pawn.ActualMoveType != MoveType_t.MOVETYPE_NOCLIP) return;
        Enable(player, false);
        Set(pawn, MoveType_t.MOVETYPE_WALK, MoveType_t.MOVETYPE_WALK);
    }

    private static void Enable(CCSPlayerController player, bool on)
    {
        player.NoClipEnabled = on;
        Utilities.SetStateChanged(player, "CBasePlayerController", "m_bNoClipEnabled");
    }

    private static void Gravity(CCSPlayerPawn pawn, float scale)
    {
        pawn.GravityScale = scale;
        pawn.ActualGravityScale = scale;
        Utilities.SetStateChanged(pawn, "CBaseEntity", "m_flGravityScale");
    }

    private static void Set(CCSPlayerPawn pawn, MoveType_t type, MoveType_t named)
    {
        pawn.MoveType = named;
        pawn.ActualMoveType = type;
        Utilities.SetStateChanged(pawn, "CBaseEntity", "m_MoveType");
    }
}
