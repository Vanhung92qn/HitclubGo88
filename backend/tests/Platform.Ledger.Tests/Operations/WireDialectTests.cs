using Microsoft.Extensions.Configuration;
using Platform.Core.Cluster;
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

    /// <summary>A mini slot's spin is pushed to the generation-B lobbies only (docs/cong/go88/HOP-DONG-MINI-SLOT.md §6).</summary>
    [Theory]
    [InlineData(null, false)]
    [InlineData("sunwin", false)]
    [InlineData("hitclub", true)]
    [InlineData("go88", true)]
    public void Each_portals_balance_publisher_tells_spins_only_to_a_client_that_keeps_them(string? portal, bool pushesSlotSpins)
    {
        Assert.Equal(new BalancePushPolicy(pushesSlotSpins), WireDialects.BalancePushOf(WireDialects.From(Configuration(portal))));
    }

    /// <summary>
    /// The games only some portals serve, from the one table the game host composes them from and the admin pages them from (PortalGames):
    /// Bát Môn (601), Tam Hoa (602), Tài Xỉu MD5 (2100), Lô Đề Siêu Tốc MD5 (2303), Keno 2415, Xì Dách AutoDrawTo21 (2422) and Bầu Cua Bonus
    /// (3012) on the generation-B portals alone.
    /// </summary>
    [Theory]
    [InlineData(null, new short[0])]
    [InlineData("sunwin", new short[0])]
    [InlineData("hitclub", new short[] { 601, 602, 2100, 2303, 2415, 2422, 3012 })]
    [InlineData("go88", new short[] { 601, 602, 2100, 2303, 2415, 2422, 3012 })]
    public void Each_portal_serves_its_own_games_and_no_other_portals(string? portal, short[] games)
    {
        Assert.Equal(games, WireDialects.GamesOf(WireDialects.From(Configuration(portal))).Ids);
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
