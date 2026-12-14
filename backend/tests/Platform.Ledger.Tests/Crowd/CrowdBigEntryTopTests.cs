using Games.TaiXiu;
using Platform.Infrastructure.Games.Crowd;
using Platform.Infrastructure.Games.TaiXiu;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.TaiXiu;
using Platform.Infrastructure.Games.TaiXiu.Classic;

namespace Platform.Ledger.Tests.Crowd;

/// <summary>
/// The day's top with the big names (P7d; owner, 2026-10-16: the real players and the virtual big names ranked together by
/// money; docs/THIET-KE-BOT-CHUNG.md §3.2), read from the database as the api reads it: a big name's net is what the rows its
/// big entries show in the rounds' session details (1007) won or lost — to the coin — and nothing else of the crowd counts:
/// not a round still unsettled, not a chunk whose bet never landed or is not its bet, not an ordinary chunk's names.
/// </summary>
public sealed class CrowdBigEntryTopTests(PostgresFixture fixture)
{
    private const long Cap = 1_000_000_000;

    private static readonly Dice Thirteen = new(2, 5, 6);
    private static readonly Dice Six = new(1, 2, 3);
    private static readonly DateTimeOffset Now = new(2026, 10, 16, 1, 0, 0, TimeSpan.Zero);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_big_names_net_on_the_top_is_the_sum_of_its_session_detail_rows_to_the_coin_and_nothing_else_of_the_crowd_counts()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = new TaiXiuWorld(db);
        var pools = await PoolsAsync(world, db);
        await NamesAsync(db, "crowdname", 801, 802, 803);
        await NamesAsync(db, "bigname", 901, 902, 903, 904, 905);
        var store = new TaiXiuClassicCrowdStore(db.App);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var a = await world.PlayerAsync(2_000_000, Ct);
        var b = await world.PlayerAsync(2_000_000, Ct);
        var c = await world.PlayerAsync(2_000_000, Ct);
        var d = await world.PlayerAsync(2_000_000, Ct);

        // Tài wins. Tài 493,457 against Xỉu 550,001: 56,544 back from Xỉu's last bet, 902's entry — matched 93,457, lost.
        // 901's 123,457 won: 2,469 rake (2,469.14 rounded down, on the share alone), +120,988. The ordinary names won too.
        var first = await world.OpenAsync(lease, Ct);
        await BetAsync(world, first.Id, a, Side.Tai, 300_000);
        await BetAsync(world, first.Id, b, Side.Xiu, 400_000);
        await EntryAsync(world, store, pools, first.Id, Side.Tai, Shares((801, 50_000), (802, 20_000)));
        await EntryAsync(world, store, pools, first.Id, Side.Tai, Big(901, 123_457));
        await EntryAsync(world, store, pools, first.Id, Side.Xiu, Big(902, 150_001));
        // Written, never placed: shown nowhere — 904 has no other entry.
        Assert.NotNull(await store.WriteChunkAsync(first.Id, pools, Side.Tai, Cap, _ => Big(904, 500_000), Now, Ct));
        await SettleAsync(world, lease, first.Id, Thirteen);

        // Xỉu wins. Tài 1,250,000 against Xỉu 107,777: 1,142,223 back from Tài's last bets — 903's whole entry (net 0), then
        // 892,223 of c's. 901's 77,777 won: 1,555 rake (1,555.54), +76,222.
        var second = await world.OpenAsync(lease, Ct);
        await BetAsync(world, second.Id, c, Side.Tai, 1_000_000);
        await EntryAsync(world, store, pools, second.Id, Side.Xiu, Big(901, 77_777));
        await EntryAsync(world, store, pools, second.Id, Side.Xiu, Shares((803, 30_000)));
        await EntryAsync(world, store, pools, second.Id, Side.Tai, Big(903, 250_000));
        await SettleAsync(world, lease, second.Id, Six);

        // Tài wins, under a rake of 300 basis points. 49,999 back from 902's entry: matched 250,001, 7,500 rake (7,500.03),
        // +242,501.
        await world.MakePaidAsync(Ct);
        var third = await world.Store.OpenAsync(lease, new RoundParameters(TimeSpan.FromSeconds(50), TimeSpan.FromSeconds(15), 300, 1_000), Ct)
            ?? throw new InvalidOperationException("The round did not open.");
        await BetAsync(world, third.Id, d, Side.Xiu, 250_001);
        await EntryAsync(world, store, pools, third.Id, Side.Tai, Big(902, 300_000));
        await SettleAsync(world, lease, third.Id, Thirteen);

        // Closed with its dice — 901 wins 39,200 here — and not settled yet: not counted.
        var fourth = await world.OpenAsync(lease, Ct);
        await EntryAsync(world, store, pools, fourth.Id, Side.Tai, Big(901, 40_000));
        await BetAsync(world, fourth.Id, a, Side.Xiu, 40_000);
        await world.MakeDueAsync(fourth.Id, Ct);
        Assert.True(await world.Store.CloseAsync(lease, fourth.Id, Thirteen, Ct));

        var ranking = new TaiXiuRankingStore(db.App);
        var now = DateTimeOffset.UtcNow;
        Task<RankingDelta> ReadAsync(long afterSid, int maxRounds) => ranking.ReadNetWinningsAsync(now.AddHours(-1), now.AddHours(1), afterSid, maxRounds, Ct);
        var bigNames = new HashSet<string>(["bigname901", "bigname902", "bigname903", "bigname904", "bigname905"]);

        var day = await ReadAsync(0, 10);
        Assert.Equal((third.Sid, 3), (day.LastSid, day.Rounds));
        // The players as before, and the big names among them: 904 (its entry never landed) and 905 (no entry) nowhere, nor
        // an ordinary name, nor a pool.
        Assert.Equal(
            ById(Net(a, 294_000), Net(b, -400_000), Net(c, -107_777), Net(d, -250_001), BigNet(901, "bigname901", 197_210), BigNet(902, "bigname902", 149_044), BigNet(903, "bigname903", 0)),
            ById([.. day.Players]));
        // The lead's test: each big name's net is the sum of what its rows of the session details won or lost, to the coin.
        Assert.Equal(
            await DetailNetsAsync(world, [first, second, third], bigNames),
            day.Players.Where(player => bigNames.Contains(player.DisplayName)).ToDictionary(player => player.DisplayName, player => player.Net));

        // A round at a time, as a day behind is caught up: each read adds its own rounds' entries, and they add up to the day's.
        var steps = new List<RankingDelta>();
        for (var afterSid = 0L; steps.Count == 0 || steps[^1].Rounds == 1; afterSid = steps[^1].LastSid)
        {
            steps.Add(await ReadAsync(afterSid, 1));
        }

        Assert.Equal(4, steps.Count);
        Assert.Equal(ById(Net(a, 294_000), Net(b, -400_000), BigNet(901, "bigname901", 120_988), BigNet(902, "bigname902", -93_457)), ById([.. steps[0].Players]));
        Assert.Equal(ById(Net(c, -107_777), BigNet(901, "bigname901", 76_222), BigNet(903, "bigname903", 0)), ById([.. steps[1].Players]));
        Assert.Equal(ById(Net(d, -250_001), BigNet(902, "bigname902", 242_501)), ById([.. steps[2].Players]));
        Assert.Equal((third.Sid, 0), (steps[3].LastSid, steps[3].Rounds));
        Assert.Equal(
            ById([.. day.Players]),
            ById([.. steps.SelectMany(step => step.Players)
                .GroupBy(player => player.PlayerId)
                .Select(player => new PlayerNet(player.Key, player.First().DisplayName, player.Sum(round => round.Net)))]));

        // Settled, the fourth round is read above the third — its entry with it — and the day still adds up to its rows.
        Assert.True(await world.Store.SettleAsync(lease, fourth.Id, Ct));
        var later = await ReadAsync(third.Sid, 10);
        Assert.Equal((fourth.Sid, 1), (later.LastSid, later.Rounds));
        Assert.Equal(ById(Net(a, -40_000), BigNet(901, "bigname901", 39_200)), ById([.. later.Players]));
        var whole = await ReadAsync(0, 10);
        Assert.Equal(
            await DetailNetsAsync(world, [first, second, third, fourth], bigNames),
            whole.Players.Where(player => bigNames.Contains(player.DisplayName)).ToDictionary(player => player.DisplayName, player => player.Net));
        Assert.Equal(236_410, whole.Players.Single(player => player.PlayerId == 901).Net);
    }

    /// <summary>
    /// A landed chunk that is not its bet — what a bug in the director would make, and the reconciler reports
    /// (CrowdShownAsItBet): the session detail does not show it, and the top does not count it.
    /// </summary>
    [Fact]
    public async Task A_big_entry_whose_bet_is_of_another_amount_or_in_another_round_counts_for_nobody()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = new TaiXiuWorld(db);
        var pools = await PoolsAsync(world, db);
        await NamesAsync(db, "bigname", 906, 907);
        var store = new TaiXiuClassicCrowdStore(db.App);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var person = await world.PlayerAsync(2_000_000, Ct);

        // 906's entry of 100,000, and a bet of 60,000 under its request id: the round's session detail is not shown.
        var first = await world.OpenAsync(lease, Ct);
        var wrong = await store.WriteChunkAsync(first.Id, pools, Side.Tai, Cap, _ => Big(906, 100_000), Now, Ct);
        await PlaceAsync(world, first.Id, pools, Side.Tai, wrong!.RequestId, 60_000);
        await BetAsync(world, first.Id, person, Side.Xiu, 60_000);
        await SettleAsync(world, lease, first.Id, Thirteen);
        await Assert.ThrowsAsync<CrowdDisplayException>(() => world.Store.ReadSessionDetailAsync(first.Sid, 20_000, Ct));

        // 907's entry written in a round that settles without its bet, which lands in the next round.
        var second = await world.OpenAsync(lease, Ct);
        var early = await store.WriteChunkAsync(second.Id, pools, Side.Tai, Cap, _ => Big(907, 50_000), Now, Ct);
        await SettleAsync(world, lease, second.Id, Thirteen);
        var third = await world.OpenAsync(lease, Ct);
        await PlaceAsync(world, third.Id, pools, Side.Tai, early!.RequestId, 50_000);
        await BetAsync(world, third.Id, person, Side.Xiu, 50_000);
        await SettleAsync(world, lease, third.Id, Thirteen);

        var now = DateTimeOffset.UtcNow;
        var day = await new TaiXiuRankingStore(db.App).ReadNetWinningsAsync(now.AddHours(-1), now.AddHours(1), 0, 10, Ct);

        Assert.Equal((third.Sid, 3), (day.LastSid, day.Rounds));
        Assert.Equal(ById(Net(person, -110_000)), ById([.. day.Players]));
    }

    private static CrowdShares Shares(params (long Identity, long Amount)[] shares) =>
        new([.. shares.Select(s => s.Identity)], [.. shares.Select(s => s.Amount)]);

    private static CrowdShares Big(long identity, long amount) => new([identity], [amount]) { Big = true };

    private static PlayerNet BigNet(long identity, string displayName, long net) => new(identity, displayName, net);

    private static PlayerNet Net(TestPlayer player, long net) => new(player.Id, $"name{player.Id}", net);

    private static PlayerNet[] ById(params PlayerNet[] players) => [.. players.OrderBy(player => player.PlayerId)];

    /// <summary>
    /// What the rows of <paramref name="names"/> in the rounds' session details (1007) won or lost, by name: each row's amount
    /// and refund as the client is shown them, its side against the round's dice, under the round's rake.
    /// </summary>
    private static async Task<Dictionary<string, long>> DetailNetsAsync(TaiXiuWorld world, IReadOnlyList<RoundRecord> rounds, HashSet<string> names)
    {
        var nets = new Dictionary<string, long>();
        foreach (var round in rounds)
        {
            var detail = (await world.Store.ReadSessionDetailAsync(round.Sid, 20_000, Ct))!;
            Assert.Equal(round.Sid, detail.Round.Sid);
            foreach (var row in detail.Bets.Where(row => names.Contains(row.DisplayName)))
            {
                var won = row.Side == detail.Round.Dice!.Value.Winner;
                nets[row.DisplayName] = nets.GetValueOrDefault(row.DisplayName)
                    + CrowdDisplay.ShareNet(row.Amount, row.Refund, won, detail.Round.Parameters.RakeBasisPoints);
            }
        }

        return nets;
    }

    // A chunk written before its bet, then its bet placed by its side's pool — as the crowd's director does.
    private static async Task EntryAsync(TaiXiuWorld world, TaiXiuClassicCrowdStore store, CrowdPools pools, long roundId, Side side, CrowdShares shares)
    {
        var chunk = await store.WriteChunkAsync(roundId, pools, side, Cap, _ => shares, Now, Ct);
        await PlaceAsync(world, roundId, pools, side, chunk!.RequestId, chunk.Amount);
    }

    private static async Task PlaceAsync(TaiXiuWorld world, long roundId, CrowdPools pools, Side side, Guid requestId, long amount)
    {
        var pool = pools.Of(side);
        Assert.Empty((await world.Store.PostBetBatchAsync(
            TaiXiuWorld.Batch(roundId, new BetRequest(requestId, pool.LoginId, pool.PlayerId, side, amount)), Ct)).Refused);
    }

    private static async Task BetAsync(TaiXiuWorld world, long roundId, TestPlayer player, Side side, long amount) =>
        Assert.Empty((await world.Store.PostBetBatchAsync(TaiXiuWorld.Batch(roundId, TaiXiuWorld.Bet(player, side, amount)), Ct)).Refused);

    private static async Task SettleAsync(TaiXiuWorld world, TaiXiuLease lease, long roundId, Dice dice)
    {
        await world.MakeDueAsync(roundId, Ct);
        Assert.True(await world.Store.CloseAsync(lease, roundId, dice, Ct));
        Assert.True(await world.Store.SettleAsync(lease, roundId, Ct));
    }

    // The game's two pools: funded players made crowd players (kind 3) as the owner, each a side's pool.
    private static async Task<CrowdPools> PoolsAsync(TaiXiuWorld world, TestDatabase db)
    {
        var tai = await world.PlayerAsync(10_000_000, Ct);
        var xiu = await world.PlayerAsync(10_000_000, Ct);
        await ExecuteAsync(db, $"UPDATE identity.player SET kind = 3 WHERE id IN ({tai.Id}, {xiu.Id})");
        await ExecuteAsync(db, $"INSERT INTO game.crowd_pool (game_id, side, player_id) VALUES (100, 1, {tai.Id}), (100, 2, {xiu.Id})");
        return new CrowdPools(new CrowdPool(tai.Id, tai.LoginId), new CrowdPool(xiu.Id, xiu.LoginId));
    }

    // Crowd identities: a player row (kind 3) and nothing else — no login, no wallet.
    private static async Task NamesAsync(TestDatabase db, string prefix, params long[] identities)
    {
        foreach (var identity in identities)
        {
            await ExecuteAsync(db,
                $"INSERT INTO identity.player (id, kind, username, display_name, password_hash, invite_code, referral_path) VALUES ({identity}, 3, 'crowd{identity}', '{prefix}{identity}', repeat('h', 20), '{InviteCode(identity)}', '{identity}')");
        }
    }

    private static async Task ExecuteAsync(TestDatabase db, string sql)
    {
        await using var command = db.Admin.CreateCommand(sql);
        Assert.True(await command.ExecuteNonQueryAsync(Ct) > 0);
    }

    // An invite code of the allowed alphabet (no 0 or 1), unique per id.
    private static string InviteCode(long id) => "zz" + string.Concat(id.ToString("D3", System.Globalization.CultureInfo.InvariantCulture).Select(d => "abcdefghjk"[d - '0'])) + "mmm";
}
