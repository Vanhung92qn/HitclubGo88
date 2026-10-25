using System.Net;
using Platform.Infrastructure.Hosting;

namespace Platform.GameHost.Tests;

/// <summary>The partition of every per-address limit (/id and /ws): an IPv4 address, or an IPv6 /64.</summary>
public sealed class ClientAddressTests
{
    [Theory]
    [InlineData("203.0.113.7", "203.0.113.7")]
    [InlineData("::ffff:203.0.113.7", "203.0.113.7")]
    [InlineData("2001:db8:1:2:aaaa:bbbb:cccc:dddd", "2001:db8:1:2::/64")]
    [InlineData("2001:db8:1:2::1", "2001:db8:1:2::/64")]
    public void A_client_address_is_partitioned_by_ipv4_address_or_ipv6_64(string address, string partition)
    {
        Assert.Equal(partition, ClientAddress.PartitionOf(IPAddress.Parse(address)));
    }

    [Fact]
    public void Two_addresses_of_one_ipv6_64_share_a_partition_and_another_64_does_not()
    {
        // Round 1 keyed on the whole address: 300 addresses of one /64 passed a limit of 120 300 times (review round 2).
        Assert.Equal(ClientAddress.PartitionOf(IPAddress.Parse("2001:db8:1:2::1")), ClientAddress.PartitionOf(IPAddress.Parse("2001:db8:1:2::ffff")));
        Assert.NotEqual(ClientAddress.PartitionOf(IPAddress.Parse("2001:db8:1:2::1")), ClientAddress.PartitionOf(IPAddress.Parse("2001:db8:1:3::1")));
    }

    [Fact]
    public void No_address_is_one_partition_of_its_own()
    {
        Assert.Equal("unknown", ClientAddress.PartitionOf((IPAddress?)null));
    }
}
