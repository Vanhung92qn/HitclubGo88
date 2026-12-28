using Games.Slots.Cc30;
using Platform.GameHost.Games.Slots.Cc30;
using Platform.Infrastructure.Games.Slots.Cc30;

namespace Platform.GameHost.Tests.Slots;

/// <summary>
/// What the generation-B lobby is told of the cc30 slots' jackpots: every version has its tile, and each key is spelled as the client's own
/// captured lobby spells it (Client/go88 and Client/hitclub, capturedLobby.json and jackpotConfig.json — the lines are in Cc30LobbyTiles).
/// A key spelled otherwise is a label left at the prefab's number, and nothing says so.
/// </summary>
public sealed class Cc30LobbyTilesTests
{
    /// <summary>
    /// The table is what pumps a pool's number onto a lobby tile, so it holds a line for exactly the versions that HAVE a pool:
    /// one each for those, and none at all for a version that runs no jackpot (Khủng Long 633, whose tile's jackPotType is empty
    /// and whose client reads no key). Both ways round, so neither a line for a version with a jackpot can be forgotten nor a
    /// line be left for one without.
    /// </summary>
    [Fact]
    public void A_version_has_a_tile_when_it_has_a_pool_to_show_there_and_only_then()
    {
        Assert.Equal(
            Cc30Slots.All.Where(slot => slot.Jackpots.Tiers.Count > 0).Select(slot => slot.GameId).Order(),
            Cc30LobbyTiles.All.Select(tile => tile.GameId).Order());
        Assert.Equal(Cc30LobbyTiles.All.Count, Cc30LobbyTiles.All.Select(tile => tile.TileId).Distinct().Count());
        Assert.All(Cc30LobbyTiles.All, tile => Assert.Equal($"kts_{Cc30Slots.Of(tile.GameId)!.ServiceId}", tile.TileId));
    }

    [Theory]
    [InlineData(620, "TWITCHER_JP_GRAND")]
    [InlineData(621, "9831_1_GRAND,9831_2_GRAND,9831_3_GRAND,9831_4_GRAND,9831_5_GRAND,9831_6_GRAND,9831_7_GRAND,9831_8_GRAND,9831_9_GRAND,9831_a_GRAND,9831_b_GRAND")]
    [InlineData(622, "9906_1_GRAND,9906_2_GRAND,9906_3_GRAND,9906_4_GRAND,9906_5_GRAND,9906_6_GRAND,9906_7_GRAND")]
    [InlineData(623, "9848_7_GRAND,9848_8_GRAND,9848_9_GRAND,9848_a_GRAND")]
    [InlineData(624, "AKTV_JP_4_GRAND,AKTV_JP_20_GRAND,AKTV_JP_400_GRAND")]
    [InlineData(625, "STTT_JACKPOT_25,STTT_JACKPOT_50,STTT_JACKPOT_250,STTT_JACKPOT_500,STTT_JACKPOT_2500,STTT_JACKPOT_25000")]
    [InlineData(627, "FDRAGON_JP_3_GRAND,FDRAGON_JP_4_GRAND,FDRAGON_JP_5_GRAND")]
    [InlineData(628, "TL_JP_1_GRAND,TL_JP_2_GRAND,TL_JP_3_GRAND,TL_JP_5_GRAND,TL_JP_6_GRAND")]
    [InlineData(629, "FTGONG_JP_3_GRAND,FTGONG_JP_4_GRAND,FTGONG_JP_5_GRAND,FTGONG_JP_6_GRAND")]
    [InlineData(630, "AICAP_JP_1_GRAND,AICAP_JP_2_GRAND,AICAP_JP_3_GRAND,AICAP_JP_4_GRAND,AICAP_JP_5_GRAND")]
    [InlineData(631, "9710_4_GRAND,9710_6_GRAND,9710_7_GRAND,9710_8_GRAND,9710_9_GRAND,9710_a_GRAND")]
    [InlineData(632, "9697_1_GRAND,9697_3_GRAND,9697_5_GRAND,9697_a_GRAND")]
    [InlineData(634, "9775_a_GRAND,9775_b_GRAND,9775_c_GRAND,9775_d_GRAND")]
    public void A_tile_is_told_the_pools_its_client_reads_under_the_clients_own_keys(short gameId, string keys)
    {
        var slot = Cc30Slots.Of(gameId)!;

        // Every pool the version keeps, as the reader gives them: an open game's GRAND, by the level its bets play for.
        var pools = slot.Bets.All
            .Select(bet => slot.PoolBet(bet).BetLevel)
            .Distinct()
            .Order()
            .Select(level => new Cc30SlotIconPool(gameId, level, 1_000 + level))
            .ToList();

        var rows = Cc30LobbyTiles.Rows(pools).ToList();

        Assert.Equal(keys, string.Join(',', rows.Select(row => row.Key)));
        Assert.All(rows, row => Assert.Equal($"kts_{slot.ServiceId}", row.TileId));
        Assert.Equal(rows.Count, rows.Select(row => row.Jackpot).Distinct().Count());
        Assert.Empty(Cc30LobbyTiles.Rows([]));
    }
}
