using System.Net;
using System.Net.Sockets;
using Microsoft.AspNetCore.Http;

namespace Docly.AspNetCore;

/// <summary>How often something may happen, for each reader. It counts in memory, from the first time in each period.</summary>
internal sealed class DoclyLimit(int most, TimeSpan period, TimeProvider clock)
{
    /// <summary>At most this many readers are remembered, so that a script with many addresses can't fill the memory.</summary>
    private const int Readers = 20_000;

    private readonly Dictionary<string, (int Count, DateTimeOffset Until)> _seen = [];

    /// <summary>The seconds until there is room again; 0 when there is some now.</summary>
    public int Wait(string who)
    {
        lock (_seen)
        {
            if (!_seen.TryGetValue(who, out var at) || at.Count < most) return 0;
            return Math.Max(0, (int)Math.Ceiling((at.Until - clock.GetUtcNow()).TotalSeconds));
        }
    }

    public void Count(string who)
    {
        lock (_seen)
        {
            var now = clock.GetUtcNow();
            if (_seen.TryGetValue(who, out var at) && at.Until > now)
            {
                _seen[who] = (at.Count + 1, at.Until);
                return;
            }
            if (_seen.Count >= Readers) Forget(now);
            _seen[who] = (1, now + period);
        }
    }

    private void Forget(DateTimeOffset now)
    {
        foreach (var who in _seen.Where(s => s.Value.Until <= now).Select(s => s.Key).ToList()) _seen.Remove(who);
        if (_seen.Count < Readers) return;
        // Many at once, as finding the oldest is work.
        foreach (var who in _seen.OrderBy(s => s.Value.Until).Take(Readers / 10).Select(s => s.Key).ToList()) _seen.Remove(who);
    }

    /// <summary>One reader's address. A home or office has a whole /64 of IPv6 addresses, so those count as one.</summary>
    public static string ReaderOf(HttpContext ctx) => ReaderOf(ctx.Connection.RemoteIpAddress);

    internal static string ReaderOf(IPAddress? address)
    {
        if (address is null) return "";
        if (address.IsIPv4MappedToIPv6) address = address.MapToIPv4();
        return address.AddressFamily == AddressFamily.InterNetworkV6 ? Convert.ToHexString(address.GetAddressBytes(), 0, 8) : address.ToString();
    }
}
