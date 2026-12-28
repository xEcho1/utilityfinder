using CounterStrikeSharp.API.Core;

namespace UtilityFinder;

/// <summary>
/// The game gives every player five pings; each is back after player_ping_token_cooldown seconds. Setting the five
/// times back to 0 makes all of them free again.
/// </summary>
internal readonly struct PingTokens(CCSPlayerPawn pawn)
{
    private Span<float> Times => pawn.PingServices is { } s && s.Handle != 0 ? new CCSPlayer_PingServices(s.Handle).PlayerPingTokens : default;
    public float[] All => Times.ToArray();
    public void Free() => Times.Clear();
}
