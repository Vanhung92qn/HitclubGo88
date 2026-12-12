using Microsoft.Extensions.Configuration;
using Platform.Infrastructure.Hosting;

namespace Platform.Ledger.Tests.Operations;

/// <summary>
/// Which wire each portal's hosts speak (docs/cong/KE-HOACH-HITCLUB-GO88.md §5 step 1.3): read once from the portal, and a portal in no row of
/// the table stops the host instead of speaking a dialect its client was never measured against.
/// </summary>
public sealed class WireDialectTests
{
    [Theory]
    [InlineData(null, WireDialect.Sunwin)]
    [InlineData("sunwin", WireDialect.Sunwin)]
    [InlineData("hitclub", WireDialect.SimmsJson)]
    [InlineData("go88", WireDialect.SimmsJson)]
    public void Each_portal_speaks_its_clients_dialect(string? portal, WireDialect expected)
    {
        Assert.Equal(expected, WireDialects.From(Configuration(portal)));
    }

    [Fact]
    public void A_portal_of_no_known_wire_stops_the_host()
    {
        var refused = Assert.Throws<InvalidOperationException>(() => WireDialects.From(Configuration("rikvip")));

        Assert.Contains("'rikvip' speaks no known wire", refused.Message, StringComparison.Ordinal);
    }

    private static IConfiguration Configuration(string? portal) =>
        new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { [Portal.ConfigurationKey] = portal }).Build();
}
