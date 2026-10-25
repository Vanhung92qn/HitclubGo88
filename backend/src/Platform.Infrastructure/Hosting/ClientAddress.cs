using System.Net;
using System.Net.Sockets;
using Microsoft.AspNetCore.Http;

namespace Platform.Infrastructure.Hosting;

/// <summary>Who a request comes from, for limits per client address (after UsePlatformForwardedHeaders).</summary>
public static class ClientAddress
{
    /// <summary>
    /// The partition of a per-address limit: an IPv4 address, or the /64 an IPv6 address belongs to — a subscriber gets
    /// a whole /64, so a limit per IPv6 address is a limit per device at best (review round 2: 300 addresses of one /64
    /// passed 300 times a limit of 120).
    /// </summary>
    public static string PartitionOf(HttpContext http)
    {
        ArgumentNullException.ThrowIfNull(http);
        return PartitionOf(http.Connection.RemoteIpAddress);
    }

    public static string PartitionOf(IPAddress? address)
    {
        if (address is null)
        {
            return "unknown";
        }

        if (address.IsIPv4MappedToIPv6)
        {
            address = address.MapToIPv4();
        }

        if (address.AddressFamily != AddressFamily.InterNetworkV6)
        {
            return address.ToString();
        }

        Span<byte> bytes = stackalloc byte[16];
        address.TryWriteBytes(bytes, out _);
        bytes[8..].Clear();
        return new IPAddress(bytes).ToString() + "/64";
    }
}
