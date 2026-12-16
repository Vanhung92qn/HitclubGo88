using System.Globalization;
using System.Text.Json;
using Games.BauCua;
using Games.BauCua.Bonus;
using Microsoft.Extensions.DependencyInjection;
using Platform.Core.Ledger;
using Platform.Infrastructure.Games.BauCua;
using Platform.Infrastructure.Hosting;
using Platform.Infrastructure.Identity;
using Platform.Ledger.Tests.BauCua;
using Platform.Ledger.Tests.TaiXiu;

namespace Platform.Identity.Tests;

/// <summary>
/// Bầu Cua Bonus's history and ranking (<c>vgmn_97</c>; docs/cong/go88/HOP-DONG-BAU-CUA-BONUS.md §10) through the real API of a hitclub
/// portal, its rounds played through the real store of 3012 — cells drawn at the close, the settlement and the refund the ledger's: a row a
/// round the player bet in, settled with its dice and cells or refunded whole, none still being played; its <c>game_your_bet</c> the JSON
/// string the cell parses (BU:146-217), every animal the client's eid.
/// </summary>
public sealed partial class GenBBetHistoryTests
{
    private const short BauCuaBonusGameId = 3012;

    /// <summary>Two cells a round; a roll of 0, 1 or 2 on the line picks 1 die x5, 2 dice x10 or 3 dice x100.</summary>
    private static readonly BonusSetting TwoCells = new(new BonusTable(2, [new BonusRow(1, 5, 1), new BonusRow(2, 10, 1), new BonusRow(3, 100, 1)]));

    [Fact]
    public async Task Bau_cua_bonus_s_history_is_a_row_a_round_settled_with_its_dice_and_cells_or_refunded_and_its_ranking_the_real_winners()
    {
        await using var api = await BonusApiAsync();
        var client = api.CreateClient();
        var me = await SignUpAsync(api, "histbcb01", "histshowbc1");
        var other = await SignUpAsync(api, "histbcb02", "histshowbc2");
        var mine = await BettorAsync(api, me.PlayerId);
        var theirs = await BettorAsync(api, other.PlayerId);
        // The close draws: Crab (index 4 of six), line 1 -> 2 dice x10; Deer (index 0 of the five left), line 1 -> 2 dice x10.
        var world = await BauCuaWorld.CreateAsync(
            api.Db,
            BauCuaBonusGameId,
            db => new BauCuaRoundStore(db.App, db.Ledger, TimeProvider.System, BauCuaBonusGameId, bonus: TwoCells, draws: new ScriptedDraws(4, 1, 0, 1)),
            Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);

        // A, settled: Crab, Crab, Deer. Mine: Crab 10,000 (Crab on exactly its cell's 2 dice: 10,000 x 11 = 110,000) and Fish 2,000 (lost).
        // Theirs: Gourd 1,000, lost.
        var settled = await world.BettingAsync(lease, new Dice(Animal.Crab, Animal.Crab, Animal.Deer), Ct);
        await TakenAsync(world, settled.Id, BauCuaWorld.Request(mine, 1, ((int)Animal.Crab, 10_000), ((int)Animal.Fish, 2_000)), BauCuaWorld.Request(theirs, 1, ((int)Animal.Gourd, 1_000)));
        await world.ShiftAsync(settled.Id, TimeSpan.FromSeconds(22), Ct);
        Assert.True(await world.Store.CloseAsync(lease, settled.Id, Ct));
        await world.ShiftAsync(settled.Id, TimeSpan.FromSeconds(10), Ct);
        Assert.True(await world.Store.SettleAsync(lease, settled.Id, Ct));

        // B, refunded whole while taking bets: Shrimp 3,000 and Gourd 2,000 back.
        var refunded = await world.BettingAsync(lease, new Dice(Animal.Shrimp, Animal.Shrimp, Animal.Shrimp), Ct);
        await TakenAsync(world, refunded.Id, BauCuaWorld.Request(mine, 2, ((int)Animal.Shrimp, 3_000), ((int)Animal.Gourd, 2_000)));
        Assert.True(await world.Store.FreezeForVoidAsync(lease, refunded.Id, Ct));
        Assert.True(await world.Store.VoidAsync(lease, refunded.Id, Ct));

        // C, still taking bets: in no history yet.
        var live = await world.BettingAsync(lease, new Dice(Animal.Deer, Animal.Deer, Animal.Deer), Ct);
        await TakenAsync(world, live.Id, BauCuaWorld.Request(mine, 3, ((int)Animal.Deer, 1_000)));
        Assert.Equal(1_000_000 - 12_000 + 110_000 - 1_000, await world.BalanceAsync(mine.Main, Ct));

        using var page = await HistoryAsync(client, me.Session, from: 0, size: 5, "vgmn_97");
        var (rows, total) = AssertPage(page);
        Assert.Equal(2, total);
        Assert.Equal(2, rows.Count);
        // Newest first. Gourd is eid 0, Crab 1, Shrimp 2, Fish 3, Deer 5 (contract §3.1).
        await AssertBonusRowAsync(api, rows[0], refunded, me.PlayerId, 5_000, 0, "REFUND", $$"""{"sid":{{refunded.Gn}},"pBS":[{"eid":0,"b":2000},{"eid":2,"b":3000}]}""");
        await AssertBonusRowAsync(
            api,
            rows[1],
            settled,
            me.PlayerId,
            12_000,
            98_000,
            "Win",
            $$"""{"sid":{{settled.Gn}},"rs":{"d":[1,1,5]},"bse":[{"eid":1,"mc":2,"pm":10},{"eid":5,"mc":2,"pm":10}],"bs":[{"eid":1,"b":10000},{"eid":3,"b":2000}],"tW":110000}""");

        // A page of one, skipping one: the oldest, the same total.
        using var last = await HistoryAsync(client, me.Session, from: 1, size: 1, "vgmn_97");
        var (lastRows, lastTotal) = AssertPage(last);
        Assert.Equal(2, lastTotal);
        Assert.Equal(settled.Gn, Assert.Single(lastRows).GetProperty("_source").GetProperty("id").GetInt64());

        // The other player's own: its one loss.
        using var theirPage = await HistoryAsync(client, other.Session, from: 0, size: 5, "vgmn_97");
        var (theirRows, theirTotal) = AssertPage(theirPage);
        Assert.Equal(1, theirTotal);
        await AssertBonusRowAsync(
            api,
            Assert.Single(theirRows),
            settled,
            other.PlayerId,
            1_000,
            -1_000,
            "Lose",
            $$"""{"sid":{{settled.Gn}},"rs":{"d":[1,1,5]},"bse":[{"eid":1,"mc":2,"pm":10},{"eid":5,"mc":2,"pm":10}],"bs":[{"eid":0,"b":1000}],"tW":0}""");

        // The ranking of the day and of the week: the one real winner of 3012's settled rounds, by its display name; no jackpot board.
        foreach (var period in new[] { "daily", "weekly" })
        {
            using var wins = await BonusRankingAsync(client, me.Session, $"top/vgmn_97/{period}/win");
            var root = wins.RootElement;
            AssertKeys(root, "status", "code", "message", "data");
            var row = Assert.Single(root.GetProperty("data").EnumerateArray().ToList());
            AssertKeys(row, "uid", "username", "fullname", "game_winlost");
            Assert.Equal(
                (me.PlayerId.ToString(CultureInfo.InvariantCulture), "histshowbc1", "histshowbc1", 98_000L),
                (row.GetProperty("uid").GetString(), row.GetProperty("username").GetString(), row.GetProperty("fullname").GetString(),
                    row.GetProperty("game_winlost").GetInt64()));

            using var jackpots = await BonusRankingAsync(client, me.Session, $"top-jp/vgmn_97/{period}");
            Assert.Empty(jackpots.RootElement.GetProperty("data").EnumerateArray());
        }
    }

    /// <summary>A row of Bầu Cua Bonus: every key the cell reads and no other, the round's number, the first bet's instant, the amounts, the bet.</summary>
    private static async Task AssertBonusRowAsync(
        ApiOverDatabase api, JsonElement row, BauCuaRoundRecord round, long playerId, long stake, long net, string ticket, string yourBet)
    {
        AssertKeys(row, "_source");
        var source = row.GetProperty("_source");
        AssertKeys(source, "id", "created_time_ts", "game_stake", "game_winlost", "game_your_bet", "game_ticket_status");
        var firstBet = await api.Db.ScalarAsync<DateTime>($"SELECT first_bet_at FROM game.baucua_round_player WHERE round_id = {round.Id} AND player_id = {playerId}");
        Assert.Equal(round.Gn, source.GetProperty("id").GetInt64());
        Assert.Equal(new DateTimeOffset(firstBet, TimeSpan.Zero).ToUnixTimeMilliseconds(), source.GetProperty("created_time_ts").GetInt64());
        Assert.Equal((stake, net, ticket), (source.GetProperty("game_stake").GetInt64(), source.GetProperty("game_winlost").GetInt64(), source.GetProperty("game_ticket_status").GetString()));
        Assert.Equal(yourBet, source.GetProperty("game_your_bet").GetString());
    }

    private static async Task TakenAsync(BauCuaWorld world, long roundId, params BetRequest[] requests)
    {
        var outcome = await world.BetAsync(roundId, Ct, requests);
        Assert.All(requests, request => Assert.Equal(BauCuaBetFate.Taken, outcome.Answers[request.RequestId].Fate));
    }

    /// <summary>A signed-up player as the Bầu Cua world bets for it: its id, the live login of its session, its main account.</summary>
    private static async Task<TestPlayer> BettorAsync(ApiOverDatabase api, long playerId) => new(
        playerId,
        await api.Db.ScalarAsync<long>($"SELECT max(id) FROM identity.login WHERE player_id = {playerId}"),
        new AccountId(await api.Db.ScalarAsync<long>($"SELECT id FROM ledger.account WHERE kind = {(short)AccountKind.PlayerMain} AND owner_id = {playerId}")));

    private static async Task<JsonDocument> BonusRankingAsync(HttpClient client, string session, string tab)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri("/api/history/ranking/" + tab, UriKind.Relative));
        request.Headers.TryAddWithoutValidation("X-TOKEN", session);
        return await ReadAsync(await client.SendAsync(request, Ct));
    }

    /// <summary>A hitclub portal's API whose sign-up grants 1,000,000: the players bet with it.</summary>
    private async Task<ApiOverDatabase> BonusApiAsync() =>
        new(
            await fixture.CreateDatabaseAsync(),
            null,
            new Dictionary<string, string?>
            {
                [Portal.ConfigurationKey] = "hitclub",
                ["Identity:RegistrationOpen"] = "false",
                [IdentityOptions.SignupGrantKey] = "1000000",
            },
            s => s.AddSingleton<IPortalStampReader>(new HitclubStamp()));

    /// <summary>The draws the close takes, in order.</summary>
    private sealed class ScriptedDraws(params int[] numbers) : IRandomSource
    {
        private readonly Queue<int> _numbers = new(numbers);

        public int NextBelow(int exclusiveMax)
        {
            var next = _numbers.Count > 0 ? _numbers.Dequeue() : throw new InvalidOperationException("The script has run out of draws.");
            Assert.InRange(next, 0, exclusiveMax - 1);
            return next;
        }
    }
}
