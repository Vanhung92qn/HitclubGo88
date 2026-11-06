using System.Text.Json;
using Games.Slots.NaTra;
using Platform.Infrastructure.Games;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Identity.Tests;

/// <summary>
/// The cc30 slot family in the lobby's public jackpot list (docs/THIET-KE-SLOT-CC30.md §8): once Na Tra opens, the GRAND of each of its
/// bet levels, smallest bet first — the client sorts a game's entries by <c>betting</c> and the icon's one label shows the first
/// (BEConfigLoaderView.ts:462-519; FullScreenGameItemView.ts:174-186). A closed game shows none.
/// </summary>
public sealed class Cc30SlotEndpointContractTests(PostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_public_list_shows_na_tras_grand_of_every_bet_level_once_it_opens()
    {
        await using var api = new ApiOverDatabase(await fixture.CreateDatabaseAsync(), null);
        var client = api.CreateClient();
        Assert.DoesNotContain(await PublicRowsAsync(client), row => row.Game == NaTraGame.Gid);

        await new GameSwitchStore(api.Db.App).SetAsync(NaTraGame.Gid, open: true, "the tests", null, Ct);

        // 200,000 coins of each bet level's coin (NaTraGame.Pools), before its first spin: the seeds.
        Assert.Equal(
            [(421, 1L, 5_000_000L), (421, 2L, 25_000_000L), (421, 3L, 50_000_000L), (421, 4L, 250_000_000L), (421, 5L, 500_000_000L), (421, 6L, 2_500_000_000L), (421, 7L, 5_000_000_000L)],
            (await PublicRowsAsync(client)).Where(row => row.Game == NaTraGame.Gid));
    }

    private static async Task<(int Game, long Betting, long Balance)[]> PublicRowsAsync(HttpClient client)
    {
        using var response = await client.GetAsync(new Uri("/api100/gameapi/public/jackpot/all", UriKind.Relative), Ct);
        response.EnsureSuccessStatusCode();
        using var list = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct));
        Assert.Equal(0, list.RootElement.GetProperty("code").GetInt32());
        return [.. list.RootElement.GetProperty("data").GetProperty("jackpots").EnumerateArray()
            .Select(row => (row.GetProperty("gameId").GetInt32(), row.GetProperty("betting").GetInt64(), row.GetProperty("balance").GetInt64()))];
    }
}
