using System.Text.Json;
using Games.Slots.Witcher;
using Platform.Infrastructure.Games;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Identity.Tests;

/// <summary>
/// The cc30 slot family in the lobby's public jackpot list (docs/cong/go88/THIET-KE-SLOT-WITCHER.md §7): once the Witcher opens, the
/// GRAND of each of its bet levels, smallest bet first — the client sorts a game's entries by <c>betting</c> (the bet level) and the icon's one label
/// shows the first (BEConfigLoaderView.ts:462-519; FullScreenGameItemView.ts:174-186). A closed game shows none.
/// </summary>
public sealed class Cc30SlotEndpointContractTests(PostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_public_list_shows_the_witchers_grand_of_every_bet_level_once_it_opens()
    {
        await using var api = new ApiOverDatabase(await fixture.CreateDatabaseAsync(), null);
        var client = api.CreateClient();
        Assert.DoesNotContain(await PublicRowsAsync(client), row => row.Game == WitcherGame.Gid);

        await new GameSwitchStore(api.Db.App).SetAsync(WitcherGame.Gid, open: true, "the tests", null, Ct);

        // 10,000 coins of each bet level's coin (WitcherGame.Pools; a coin is a twentieth of the level's bet), before its first spin:
        // the seeds. The fifth level's is the 50,000,000 the client's own DEFAULT_TRIAL_JACKPOT shows (Config9985.js).
        Assert.Equal(
            [(620, 1L, 500_000L), (620, 2L, 2_500_000L), (620, 3L, 5_000_000L), (620, 4L, 15_000_000L), (620, 5L, 50_000_000L)],
            (await PublicRowsAsync(client)).Where(row => row.Game == WitcherGame.Gid));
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
