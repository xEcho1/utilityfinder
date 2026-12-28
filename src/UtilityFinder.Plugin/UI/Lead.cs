using System.Net;
using System.Net.NetworkInformation;

namespace UtilityFinder.UI;

/// <summary>
/// Who may change what everyone shares: target, throw areas, searches, map, settings, guides. One player at a time: the
/// one the host chose, or the host (whoever plays on the PC the server runs on) while nobody is chosen or the chosen one
/// isn't here.
/// </summary>
public static class Lead
{
    /// <summary>The one who leads, or null if neither the host nor a chosen player is on the server.</summary>
    public static T? Of<T>(IEnumerable<T> here, Func<T, string> key, Func<T, bool> host, string? chosen) where T : class
    {
        T? first = null;
        foreach (var p in here)
        {
            if (chosen is not null && key(p) == chosen) return p;
            if (first is null && host(p)) first = p;
        }
        return first;
    }

    /// <summary>What to know a player by, also after a map change. (In LAN mode the Steam id can be missing.)</summary>
    public static string Key(ulong steamId, string? address, string name) => steamId != 0 ? $"steam {steamId}" : $"{AddressOf(address)} {name}";

    /// <summary>Is this player on the PC the server runs on?</summary>
    public static bool IsThisPc(string? address)
    {
        if (AddressOf(address) is not { } ip) return false;
        if (IPAddress.IsLoopback(ip)) return true;
        try
        {
            return NetworkInterface.GetAllNetworkInterfaces().SelectMany(n => n.GetIPProperties().UnicastAddresses).Any(a => a.Address.Equals(ip));
        }
        catch (NetworkInformationException) { return false; }
    }

    /// <summary>The address in "192.168.1.20:27005".</summary>
    public static IPAddress? AddressOf(string? playerAddress)
    {
        if (playerAddress is null) return null;
        int colon = playerAddress.LastIndexOf(':');
        var host = colon > 0 ? playerAddress[..colon] : playerAddress;
        return host == "loopback" ? IPAddress.Loopback : IPAddress.TryParse(host, out var ip) ? ip : null;
    }
}
