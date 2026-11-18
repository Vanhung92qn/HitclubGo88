using Games.XocDia;
using Microsoft.Extensions.Configuration;
using Npgsql;
using Platform.Infrastructure.Games.XocDia;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Infrastructure.Games.Crowd;

namespace Platform.Ledger.Tests.XocDia;

/// <summary>
/// Xóc Đĩa's rounds in the database (docs/THIET-KE-XOC-DIA.md §4.3–4.6): the four-coin result at the open and the
/// database's own check of its MD5, increments taken and charged as-is, the close, a settlement against the house to the
/// coin, voids, the escrow brake, and one live round per room; on real PostgreSQL, through the runtime role, every money
/// result read back from the ledger. Expected amounts are worked out by hand from the 1%-edge table, never by the code.
/// </summary>
public sealed class XocDiaRoundStoreTests(PostgresFixture fixture)
{
    private const int FourRed = 0;
    private const int ThreeRed = 1;
    private const int Even = 2;
    private const int ThreeWhite = 3;
    private const int FourWhite = 4;
    private const int Odd = 5;
    private const int DoublePair = 6;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // ---- Admin result control (set-cầu / auto-thua): V090 relaxes the result-immutability trigger for the close only ----

    [Fact]
    public async Task The_result_may_change_only_in_the_close_and_is_blocked_once_the_round_is_closed()
    {
        // V090 relaxes game.xocdia_round_assert_transition so the game host can force a round's result at the close
        // (admin set-cầu / auto-thua): the four coins may change in the 1 -> 2 close, with their key and md5 kept
        // consistent (ck_xocdia_round_commitment still holds), and never once the round is closed.
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await XocDiaWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);

        // (a) Allowed: a round opened all-red (rt 0) has its coins rewritten all-white (rt 4) in the 1 -> 2 close.
        var closing = await world.OpenAsync(lease, XocDiaWorld.HoangKimLong, XocDiaWorld.Draw(XocDiaWorld.CoinsWithWhiteCount(0)), Ct);
        await using (var force = db.Admin.CreateCommand(
            $"UPDATE game.xocdia_round SET coin1 = 1, coin2 = 1, coin3 = 1, coin4 = 1, md5 = md5('1-1-1-1|' || result_key), "
            + $"status = 2, closed_at = clock_timestamp() WHERE id = {closing.Id}"))
        {
            Assert.Equal(1, await force.ExecuteNonQueryAsync(Ct));
        }

        // (b) Blocked: once a round is closed, rewriting its coins in the 2 -> 3 settle is refused (GAM02).
        var closed = await world.OpenAsync(lease, XocDiaWorld.HoaChuTuoc, XocDiaWorld.Draw(XocDiaWorld.CoinsWithWhiteCount(0)), Ct);
        await world.ShiftAsync(closed.Id, TimeSpan.FromMinutes(5), Ct);
        Assert.True(await world.Store.CloseAsync(lease, closed.Id, Ct));
        await using var rewrite = db.Admin.CreateCommand(
            $"UPDATE game.xocdia_round SET coin1 = 1, coin2 = 1, coin3 = 1, coin4 = 1, md5 = md5('1-1-1-1|' || result_key), "
            + $"status = 3, settled_at = clock_timestamp() WHERE id = {closed.Id}");
        var blocked = await Assert.ThrowsAsync<PostgresException>(() => rewrite.ExecuteNonQueryAsync(Ct));
        Assert.Equal("GAM02", blocked.SqlState);
    }

    [Fact]
    public async Task A_pending_set_cau_override_forces_the_coins_at_the_close_in_a_room()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await XocDiaWorld.CreateAsync(db, Ct);
        var store = new XocDiaRoundStore(db.App, db.Ledger, TimeProvider.System, XocDiaWorld.GameId, XocDiaWorld.Rooms, LabClosed);
        var lease = await store.TryAcquireLeaseAsync("host-a", Guid.NewGuid(), TimeSpan.FromMinutes(5), Ct) ?? throw new InvalidOperationException("The lease is held elsewhere.");

        // Opened all-red (rt 0) in a non-jackpot room (the plain close path); the admin forces all-white (rt 4).
        var round = await store.OpenAsync(lease, XocDiaWorld.HoaChuTuoc, RoundSchedule.Default, XocDiaWorld.MinimumStake, XocDiaWorld.Draw(XocDiaWorld.CoinsWithWhiteCount(0)), Ct)
            ?? throw new InvalidOperationException("The round did not open.");
        await SetOverrideAsync(db, XocDiaWorld.HoaChuTuoc, 1, 1, 1, 1);
        await world.ShiftAsync(round.Id, TimeSpan.FromMinutes(5), Ct);

        Assert.True(await store.CloseAsync(lease, round.Id, Ct));

        Assert.Equal(4, await db.ScalarAsync<int>($"SELECT (coin1 + coin2 + coin3 + coin4)::int FROM game.xocdia_round WHERE id = {round.Id}"));
        // The md5 was rewritten to match the forced coins, so ck_xocdia_round_commitment still holds.
        Assert.Equal(
            await db.ScalarAsync<string>($"SELECT md5('1-1-1-1|' || result_key) FROM game.xocdia_round WHERE id = {round.Id}"),
            await db.ScalarAsync<string>($"SELECT md5 FROM game.xocdia_round WHERE id = {round.Id}"));
        Assert.Equal(1, await db.ScalarAsync<int>(
            $"SELECT count(*)::int FROM game.xocdia_result_override WHERE game_id = {XocDiaWorld.GameId} AND room = {XocDiaWorld.HoaChuTuoc} AND status = 2 AND applied_round_id = {round.Id} AND applied_at IS NOT NULL"));
    }

    [Fact]
    public async Task Auto_thua_forces_the_house_least_loss_coins_when_a_wallet_bets()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await XocDiaWorld.CreateAsync(db, Ct);
        var store = new XocDiaRoundStore(db.App, db.Ledger, TimeProvider.System, XocDiaWorld.GameId, XocDiaWorld.Rooms, LabClosed);
        var lease = await store.TryAcquireLeaseAsync("host-a", Guid.NewGuid(), TimeSpan.FromMinutes(5), Ct) ?? throw new InvalidOperationException("The lease is held elsewhere.");
        await ArmAutoLoseAsync(db, 100);
        var player = await world.Players.PlayerAsync(100_000_000, Ct);

        var round = await store.OpenAsync(lease, XocDiaWorld.HoaChuTuoc, RoundSchedule.Default, XocDiaWorld.MinimumStake, XocDiaWorld.Draw(XocDiaWorld.CoinsWithWhiteCount(0)), Ct)
            ?? throw new InvalidOperationException("The round did not open.");
        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(6), Ct);
        await world.BetAsync(round.Id, Ct, XocDiaWorld.Request(player, (Even, 5_000_000L)));
        await world.ShiftAsync(round.Id, TimeSpan.FromMinutes(5), Ct);

        Assert.True(await store.CloseAsync(lease, round.Id, Ct));

        // Even (rt 0/2/4) was backed heavily, so auto-thua forces an ODD count — Even loses, the house keeps the stake.
        Assert.Equal(1, await db.ScalarAsync<int>($"SELECT (coin1 + coin2 + coin3 + coin4) % 2 FROM game.xocdia_round WHERE id = {round.Id}"));
    }

    [Fact]
    public async Task Set_cau_takes_precedence_over_auto_thua()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await XocDiaWorld.CreateAsync(db, Ct);
        var store = new XocDiaRoundStore(db.App, db.Ledger, TimeProvider.System, XocDiaWorld.GameId, XocDiaWorld.Rooms, LabClosed);
        var lease = await store.TryAcquireLeaseAsync("host-a", Guid.NewGuid(), TimeSpan.FromMinutes(5), Ct) ?? throw new InvalidOperationException("The lease is held elsewhere.");
        await ArmAutoLoseAsync(db, 100);
        var player = await world.Players.PlayerAsync(100_000_000, Ct);

        var round = await store.OpenAsync(lease, XocDiaWorld.HoaChuTuoc, RoundSchedule.Default, XocDiaWorld.MinimumStake, XocDiaWorld.Draw(XocDiaWorld.CoinsWithWhiteCount(0)), Ct)
            ?? throw new InvalidOperationException("The round did not open.");
        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(6), Ct);
        await world.BetAsync(round.Id, Ct, XocDiaWorld.Request(player, (Even, 5_000_000L)));
        await world.ShiftAsync(round.Id, TimeSpan.FromMinutes(5), Ct);
        // Auto-thua would force an ODD count (Even loses); set-cầu forces rt 4 (EVEN) and must win.
        await SetOverrideAsync(db, XocDiaWorld.HoaChuTuoc, 1, 1, 1, 1);

        Assert.True(await store.CloseAsync(lease, round.Id, Ct));

        Assert.Equal(4, await db.ScalarAsync<int>($"SELECT (coin1 + coin2 + coin3 + coin4)::int FROM game.xocdia_round WHERE id = {round.Id}"));
    }

    private static readonly IConfiguration LabClosed = new ConfigurationBuilder()
        .AddInMemoryCollection(new Dictionary<string, string?> { ["Identity:RegistrationOpen"] = "false" })
        .Build();

    /// <summary>A pending set-cầu override for a Xóc Đĩa room, written as the OWNER (the admin service's write path has its own tests).</summary>
    private static async Task SetOverrideAsync(TestDatabase db, short room, int coin1, int coin2, int coin3, int coin4)
    {
        await using var insert = db.Admin.CreateCommand(
            $"INSERT INTO game.xocdia_result_override (game_id, room, coin1, coin2, coin3, coin4, created_by) VALUES ({XocDiaWorld.GameId}, {room}, {coin1}, {coin2}, {coin3}, {coin4}, 'admin:tester')");
        await insert.ExecuteNonQueryAsync(Ct);
    }

    /// <summary>Arms auto-thua for the version at <paramref name="percent"/>%, written as the OWNER.</summary>
    private static async Task ArmAutoLoseAsync(TestDatabase db, int percent)
    {
        await using var insert = db.Admin.CreateCommand(
            $"INSERT INTO game.result_control (game_id, auto_lose, auto_lose_percent, updated_by, updated_at) VALUES ({XocDiaWorld.GameId}, {(percent > 0 ? "true" : "false")}, {percent}, 'admin:tester', now())");
        await insert.ExecuteNonQueryAsync(Ct);
    }

    // ---- Opening ----

    [Fact]
    public async Task A_round_opens_with_its_result_md5_and_schedule_and_no_second_opens_in_its_room()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await XocDiaWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var coins = XocDiaWorld.CoinsWithWhiteCount(0);
        var draw = XocDiaWorld.Draw(coins);

        var round = await world.OpenAsync(lease, XocDiaWorld.HoangKimLong, draw, Ct);

        Assert.Equal(1, round.Gn);
        Assert.Equal(XocDiaWorld.HoangKimLong, round.Room);
        Assert.Equal(XocDiaRoundStatus.Open, round.Status);
        Assert.Equal(coins, round.Draw.Coins);
        Assert.Equal(draw.Md5, await db.ScalarAsync<string>($"SELECT md5 FROM game.xocdia_round WHERE id = {round.Id}"));
        Assert.Equal(TimeSpan.FromSeconds(33), round.Times.Ends - round.Times.Opens);
        Assert.Equal(TimeSpan.FromSeconds(3), round.Times.BettingStarts - round.Times.Opens);

        // No second live round in the same room; a different room opens its own round #1.
        Assert.Null(await world.Store.OpenAsync(lease, XocDiaWorld.HoangKimLong, RoundSchedule.Default, XocDiaWorld.MinimumStake, draw, Ct));
        var other = await world.OpenAsync(lease, XocDiaWorld.HoaChuTuoc, draw, Ct);
        Assert.Equal(1, other.Gn);
        Assert.Equal(XocDiaWorld.HoaChuTuoc, other.Room);
    }

    [Fact]
    public async Task No_round_opens_while_the_switch_is_closed_or_without_the_lease()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var store = new XocDiaRoundStore(db.App, db.Ledger, TimeProvider.System, XocDiaWorld.GameId, XocDiaWorld.Rooms);
        var lease = await store.TryAcquireLeaseAsync("host-a", Guid.NewGuid(), TimeSpan.FromMinutes(5), Ct);
        Assert.NotNull(lease);

        // V023 brings the game in closed.
        Assert.Null(await store.OpenAsync(lease, XocDiaWorld.HoangKimLong, RoundSchedule.Default, XocDiaWorld.MinimumStake, XocDiaWorld.Draw(XocDiaWorld.CoinsWithWhiteCount(2)), Ct));

        var world = await XocDiaWorld.CreateAsync(db, Ct);
        var stranger = new XocDiaLease("host-b", Guid.NewGuid(), lease.Epoch);
        Assert.Null(await world.Store.OpenAsync(stranger, XocDiaWorld.HoangKimLong, RoundSchedule.Default, XocDiaWorld.MinimumStake, XocDiaWorld.Draw(XocDiaWorld.CoinsWithWhiteCount(2)), Ct));
        Assert.NotNull(await world.Store.OpenAsync(lease, XocDiaWorld.HoangKimLong, RoundSchedule.Default, XocDiaWorld.MinimumStake, XocDiaWorld.Draw(XocDiaWorld.CoinsWithWhiteCount(2)), Ct));
    }

    // ---- Betting ----

    [Fact]
    public async Task A_taken_bet_moves_from_the_main_to_the_escrow_and_writes_the_position_and_gate_totals()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await XocDiaWorld.CreateAsync(db, Ct);
        var player = await world.Players.PlayerAsync(1_000_000, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, XocDiaWorld.HoangKimLong, XocDiaWorld.Draw(XocDiaWorld.CoinsWithWhiteCount(0)), Ct);

        var outcome = await world.BetAsync(round.Id, Ct, XocDiaWorld.Request(player, (Even, 10_000), (Odd, 5_000)));

        var answer = Assert.Single(outcome.Answers).Value;
        Assert.Equal(XocDiaBetFate.Taken, answer.Fate);
        Assert.Equal(985_000, answer.Balance); // 1_000_000 − 10_000 − 5_000
        Assert.Equal(new Dictionary<int, long> { [Even] = 10_000, [Odd] = 5_000 }, answer.GateTotals);
        Assert.Equal(985_000, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(15_000, await world.EscrowAsync(round.Id, Ct));
        Assert.Equal(15_000L, await db.ScalarAsync<long>($"SELECT stake FROM game.xocdia_round_player WHERE round_id = {round.Id} AND player_id = {player.Id}"));
        Assert.Equal(10_000L, await db.ScalarAsync<long>($"SELECT stake FROM game.xocdia_round_gate WHERE round_id = {round.Id} AND gate = {Even}"));
    }

    [Fact]
    public async Task A_bet_below_the_minimum_or_over_the_balance_is_refused_and_takes_nothing()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await XocDiaWorld.CreateAsync(db, Ct);
        var poor = await world.Players.PlayerAsync(500, Ct);
        var player = await world.Players.PlayerAsync(1_000_000, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, XocDiaWorld.HoangKimLong, XocDiaWorld.Draw(XocDiaWorld.CoinsWithWhiteCount(0)), Ct);

        var small = await world.BetAsync(round.Id, Ct, XocDiaWorld.Request(player, (Even, 999)));
        Assert.Equal(BetRefusal.BelowMinimum, small.Answers.Single().Value.Refusal);

        var broke = await world.BetAsync(round.Id, Ct, XocDiaWorld.Request(poor, (Even, 1_000)));
        Assert.Equal(BetRefusal.InsufficientFunds, broke.Answers.Single().Value.Refusal);

        // Nothing was taken: both balances stand. (The escrow account is opened empty — it is locked before a batch is
        // decided — but it holds nothing, which is what the settlement's escrow check reads.)
        Assert.Equal(500, await world.BalanceAsync(poor.Main, Ct));
        Assert.Equal(1_000_000, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(0L, (await world.EscrowAsync(round.Id, Ct)) ?? -1);
    }

    // ---- Settlement to the coin ----

    [Fact]
    public async Task Settlement_pays_the_winners_floored_and_the_house_the_rest_to_the_coin()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await XocDiaWorld.CreateAsync(db, Ct);
        var a = await world.Players.PlayerAsync(1_000_000, Ct);
        var b = await world.Players.PlayerAsync(1_000_000, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        // rt = 0 (four red): 4 Đỏ and Chẵn win; everything else loses.
        var round = await world.BettingAsync(lease, XocDiaWorld.HoangKimLong, XocDiaWorld.Draw(XocDiaWorld.CoinsWithWhiteCount(0)), Ct);

        await world.BetAsync(round.Id, Ct, XocDiaWorld.Request(a, (FourRed, 10_000), (Even, 10_000), (Odd, 10_000)));
        await world.BetAsync(round.Id, Ct, XocDiaWorld.Request(b, (Odd, 20_000), (FourWhite, 5_000)));

        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(25), Ct);
        Assert.True(await world.Store.CloseAsync(lease, round.Id, Ct));
        Assert.True(await world.Store.SettleAsync(lease, round.Id, Ct));

        // 4 Đỏ: 10_000 × 15.84 = 158_400. Chẵn: 10_000 × 1.98 = 19_800. Lẻ loses. A: stake 30_000, returned 178_200.
        Assert.Equal(1_000_000 - 30_000 + 178_200, await world.BalanceAsync(a.Main, Ct));
        // B loses both. stake 25_000, returned 0.
        Assert.Equal(1_000_000 - 25_000, await world.BalanceAsync(b.Main, Ct));
        Assert.Equal(0, await world.EscrowAsync(round.Id, Ct));
        // HouseNet = Σ stake − Σ returned = 55_000 − 178_200 = −123_200 (the house pays; house_capital may go negative).
        Assert.Equal(-123_200, await world.HouseCapitalAsync());
        Assert.Equal(178_200L, await db.ScalarAsync<long>($"SELECT returned FROM game.xocdia_round_player WHERE round_id = {round.Id} AND player_id = {a.Id}"));
        Assert.Equal(0L, await db.ScalarAsync<long>($"SELECT returned FROM game.xocdia_round_player WHERE round_id = {round.Id} AND player_id = {b.Id}"));
        Assert.Equal(XocDiaRoundStatus.Settled, (await world.Store.ReadRoundAsync(round.Id, Ct))!.Status);
    }

    [Fact]
    public async Task Two_increments_on_one_gate_settle_as_one_position_floored_once()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await XocDiaWorld.CreateAsync(db, Ct);
        var player = await world.Players.PlayerAsync(1_000_000, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, XocDiaWorld.HoangKimLong, XocDiaWorld.Draw(XocDiaWorld.CoinsWithWhiteCount(0)), Ct);

        // Two 1_001 chips on Chẵn, which wins at rt = 0. The position is 2_002: 2_002 × 1.98 = 3_963.96 → 3_963.
        // Flooring each 1_001 (1_981.98 → 1_981) would pay 3_962 and quietly keep a coin from the player.
        await world.BetAsync(round.Id, Ct, XocDiaWorld.Request(player, (Even, 1_001)));
        await world.BetAsync(round.Id, Ct, XocDiaWorld.Request(player, (Even, 1_001)));

        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(25), Ct);
        Assert.True(await world.Store.CloseAsync(lease, round.Id, Ct));
        Assert.True(await world.Store.SettleAsync(lease, round.Id, Ct));

        Assert.Equal(3_963L, await db.ScalarAsync<long>($"SELECT returned FROM game.xocdia_round_player WHERE round_id = {round.Id} AND player_id = {player.Id}"));
        Assert.Equal(1_000_000 - 2_002 + 3_963, await world.BalanceAsync(player.Main, Ct));
    }

    // ---- History and ranking ----

    /// <summary>
    /// A player's history in a room: its rounds there newest first, a page at a time, each with its stake on each gate — and
    /// the result ONLY once the round is settled: never of a round in play (its coins are a secret until the plate opens),
    /// nor of one refunded.
    /// </summary>
    [Fact]
    public async Task A_players_history_is_its_rounds_in_the_room_newest_first_the_result_only_once_settled()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await XocDiaWorld.CreateAsync(db, Ct);
        var player = await world.Players.PlayerAsync(1_000_000, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);

        var settled = await world.BettingAsync(lease, XocDiaWorld.HoangKimLong, XocDiaWorld.Draw(XocDiaWorld.CoinsWithWhiteCount(3)), Ct);
        await world.BetAsync(settled.Id, Ct, XocDiaWorld.Request(player, (Odd, 10_000)));
        await world.ShiftAsync(settled.Id, TimeSpan.FromSeconds(25), Ct);
        Assert.True(await world.Store.CloseAsync(lease, settled.Id, Ct));
        Assert.True(await world.Store.SettleAsync(lease, settled.Id, Ct));
        await world.ShiftAsync(settled.Id, TimeSpan.FromSeconds(5), Ct);
        var refunded = await world.BettingAsync(lease, XocDiaWorld.HoangKimLong, XocDiaWorld.Draw(XocDiaWorld.CoinsWithWhiteCount(0)), Ct);
        await world.BetAsync(refunded.Id, Ct, XocDiaWorld.Request(player, (Even, 5_000)));
        Assert.True(await world.Store.FreezeForVoidAsync(lease, refunded.Id, Ct));
        Assert.True(await world.Store.VoidAsync(lease, refunded.Id, Ct));
        var open = await world.BettingAsync(lease, XocDiaWorld.HoangKimLong, XocDiaWorld.Draw(XocDiaWorld.CoinsWithWhiteCount(4)), Ct);
        await world.BetAsync(open.Id, Ct, XocDiaWorld.Request(player, (FourWhite, 1_000), (Even, 2_000)));
        var elsewhere = await world.BettingAsync(lease, XocDiaWorld.HoaChuTuoc, XocDiaWorld.Draw(XocDiaWorld.CoinsWithWhiteCount(1)), Ct);
        await world.BetAsync(elsewhere.Id, Ct, XocDiaWorld.Request(player, (Even, 1_000)));

        var first = await world.Store.ReadPlayerHistoryAsync(XocDiaWorld.HoangKimLong, player.Id, limit: 2, skip: 0, Ct);
        var second = await world.Store.ReadPlayerHistoryAsync(XocDiaWorld.HoangKimLong, player.Id, limit: 2, skip: 2, Ct);

        Assert.Equal([open.Gn, refunded.Gn], first.Select(round => round.Gn));
        Assert.Equal((XocDiaRoundStatus.Open, 3_000L, (int?)null), (first[0].Status, first[0].Stake, first[0].WhiteCount));
        Assert.Equal(new Dictionary<int, long> { [FourWhite] = 1_000, [Even] = 2_000 }, first[0].Gates);
        Assert.Equal((XocDiaRoundStatus.Voided, 5_000L, (int?)null), (first[1].Status, first[1].Stake, first[1].WhiteCount));
        var only = Assert.Single(second);
        // Three white: Lẻ pays 10,000 × 1.98.
        Assert.Equal((settled.Gn, XocDiaRoundStatus.Settled, 10_000L, (long?)19_800, (int?)3), (only.Gn, only.Status, only.Stake, only.Returned, only.WhiteCount));
        Assert.Equal(new Dictionary<int, long> { [Odd] = 10_000 }, only.Gates);
    }

    /// <summary>A room's ranking: its players by what they staked in the window, most first — refunded rounds, other rooms and test accounts left out.</summary>
    [Fact]
    public async Task The_rooms_ranking_is_what_its_players_staked_in_the_window_most_first()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await XocDiaWorld.CreateAsync(db, Ct);
        var small = await world.Players.PlayerAsync(10_000_000, Ct);
        var big = await world.Players.PlayerAsync(10_000_000, Ct);
        var tester = await world.Players.PlayerAsync(10_000_000, Ct);
        // A test account is a harness player's (ck_player_test_account_is_harness: username e2e + 9 digits), as the e2e marks one.
        await using (var mark = db.Admin.CreateCommand($"UPDATE identity.player SET username = 'e2e000000071', is_test_account = true WHERE id = {tester.Id}"))
        {
            Assert.Equal(1, await mark.ExecuteNonQueryAsync(Ct));
        }

        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, XocDiaWorld.HoangKimLong, XocDiaWorld.Draw(XocDiaWorld.CoinsWithWhiteCount(2)), Ct);
        await world.BetAsync(
            round.Id, Ct,
            XocDiaWorld.Request(small, (Even, 10_000)), XocDiaWorld.Request(big, (Odd, 20_000), (FourRed, 10_000)), XocDiaWorld.Request(tester, (Even, 500_000)));
        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(25), Ct);
        Assert.True(await world.Store.CloseAsync(lease, round.Id, Ct));
        Assert.True(await world.Store.SettleAsync(lease, round.Id, Ct));
        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(5), Ct);
        var refunded = await world.BettingAsync(lease, XocDiaWorld.HoangKimLong, XocDiaWorld.Draw(XocDiaWorld.CoinsWithWhiteCount(0)), Ct);
        await world.BetAsync(refunded.Id, Ct, XocDiaWorld.Request(small, (Even, 1_000_000)));
        Assert.True(await world.Store.FreezeForVoidAsync(lease, refunded.Id, Ct));
        Assert.True(await world.Store.VoidAsync(lease, refunded.Id, Ct));
        var elsewhere = await world.BettingAsync(lease, XocDiaWorld.HoaChuTuoc, XocDiaWorld.Draw(XocDiaWorld.CoinsWithWhiteCount(1)), Ct);
        await world.BetAsync(elsewhere.Id, Ct, XocDiaWorld.Request(small, (Even, 2_000_000)));
        var now = DateTimeOffset.UtcNow;

        var today = await world.Store.ReadTopBettorsAsync(XocDiaWorld.HoangKimLong, now.AddHours(-1), now.AddHours(1), 10, Ct);
        var later = await world.Store.ReadTopBettorsAsync(XocDiaWorld.HoangKimLong, now.AddHours(1), now.AddHours(2), 10, Ct);

        Assert.Equal([(big.Id, 30_000L), (small.Id, 10_000L)], today.Select(bettor => (bettor.PlayerId, bettor.Total)));
        Assert.Equal(await db.ScalarAsync<string>($"SELECT display_name FROM identity.player WHERE id = {big.Id}"), today[0].DisplayName);
        Assert.Empty(later);
    }

    // ---- The narrator's reads ----

    /// <summary>One statement for the four rooms: each room's newest round — none for a room that has none — and the database's clock.</summary>
    [Fact]
    public async Task The_four_rooms_newest_rounds_are_read_together_each_its_own()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await XocDiaWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var long1 = await world.OpenAsync(lease, XocDiaWorld.HoangKimLong, XocDiaWorld.Draw(XocDiaWorld.CoinsWithWhiteCount(0)), Ct);
        var hoA = await world.OpenAsync(lease, XocDiaWorld.PhongBachHo, XocDiaWorld.Draw(XocDiaWorld.CoinsWithWhiteCount(3)), Ct);
        var before = await db.ScalarAsync<DateTime>("SELECT clock_timestamp()");

        var seen = await world.Store.ReadLatestRoundsSeenAsync(Ct);

        Assert.Equal([XocDiaWorld.HoangKimLong, XocDiaWorld.HoaChuTuoc, XocDiaWorld.HaiHuyenVu, XocDiaWorld.PhongBachHo], seen.Rounds.Keys.Order());
        Assert.Equal(long1.Id, seen.Rounds[XocDiaWorld.HoangKimLong]!.Id);
        Assert.Null(seen.Rounds[XocDiaWorld.HoaChuTuoc]);
        Assert.Null(seen.Rounds[XocDiaWorld.HaiHuyenVu]);
        Assert.Equal((hoA.Id, 3), (seen.Rounds[XocDiaWorld.PhongBachHo]!.Id, seen.Rounds[XocDiaWorld.PhongBachHo]!.Draw.Coins.WhiteCount));
        Assert.True(seen.Clock.UtcDateTime >= before, "the clock is the database's, read with the rounds");
    }

    /// <summary>What the narrator tells: each new bet as a chip under its player's display name, and each position — what it staked, and once settled what it got back.</summary>
    [Fact]
    public async Task The_narrators_reads_name_each_bet_and_each_position_with_what_it_staked_and_got_back()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await XocDiaWorld.CreateAsync(db, Ct);
        var a = await world.Players.PlayerAsync(1_000_000, Ct);
        var b = await world.Players.PlayerAsync(1_000_000, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, XocDiaWorld.HoaChuTuoc, XocDiaWorld.Draw(XocDiaWorld.CoinsWithWhiteCount(0)), Ct);
        await world.BetAsync(round.Id, Ct, XocDiaWorld.Request(a, (Even, 10_000)));
        await world.BetAsync(round.Id, Ct, XocDiaWorld.Request(b, (Odd, 5_000), (FourWhite, 1_000)));
        var nameOfA = await db.ScalarAsync<string>($"SELECT display_name FROM identity.player WHERE id = {a.Id}");
        var nameOfB = await db.ScalarAsync<string>($"SELECT display_name FROM identity.player WHERE id = {b.Id}");

        var all = await world.Store.ReadNamedBetsAfterAsync(round.Id, 0, Ct);
        var after = await world.Store.ReadNamedBetsAfterAsync(round.Id, all[0].BetId, Ct);
        var open = await world.Store.ReadRoundPlayersAsync(round.Id, Ct);

        Assert.Equal(
            new (long, string, int, long)[] { (a.Id, nameOfA, Even, 10_000), (b.Id, nameOfB, Odd, 5_000), (b.Id, nameOfB, FourWhite, 1_000) },
            all.Select(bet => (bet.PlayerId, bet.DisplayName, bet.Gate, bet.Amount)));
        Assert.Equal(all.Skip(1).Select(bet => bet.BetId), after.Select(bet => bet.BetId));
        Assert.Equal(
            new (long, string, long, long?)[] { (a.Id, nameOfA, 10_000, null), (b.Id, nameOfB, 6_000, null) },
            open.Select(position => (position.PlayerId, position.DisplayName, position.Stake, position.Returned)));

        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(25), Ct);
        Assert.True(await world.Store.CloseAsync(lease, round.Id, Ct));
        Assert.True(await world.Store.SettleAsync(lease, round.Id, Ct));
        var settled = await world.Store.ReadRoundPlayersAsync(round.Id, Ct);

        // Four red: Chẵn pays 10,000 × 1.98; Lẻ and 4 Trắng lose.
        Assert.Equal(
            new (long, long, long?)[] { (a.Id, 10_000, 19_800), (b.Id, 6_000, 0) },
            settled.Select(position => (position.PlayerId, position.Stake, position.Returned)));
    }

    // ---- Void ----

    [Fact]
    public async Task A_void_refunds_every_stake_and_empties_the_escrow()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await XocDiaWorld.CreateAsync(db, Ct);
        var player = await world.Players.PlayerAsync(1_000_000, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, XocDiaWorld.HoangKimLong, XocDiaWorld.Draw(XocDiaWorld.CoinsWithWhiteCount(0)), Ct);
        await world.BetAsync(round.Id, Ct, XocDiaWorld.Request(player, (FourRed, 10_000), (Even, 5_000)));

        // Freeze the open round to void it (the game stops with nobody to hand it to), then void.
        Assert.True(await world.Store.FreezeForVoidAsync(lease, round.Id, Ct));
        Assert.True(await world.Store.VoidAsync(lease, round.Id, Ct));

        Assert.Equal(1_000_000, await world.BalanceAsync(player.Main, Ct)); // every stake back
        Assert.Equal(0, await world.EscrowAsync(round.Id, Ct));
        Assert.Equal(0, await world.HouseCapitalAsync()); // a void touches no house money
        Assert.Equal(XocDiaRoundStatus.Voided, (await world.Store.ReadRoundAsync(round.Id, Ct))!.Status);
    }

    /// <summary>
    /// The virtual table's names (docs/THIET-KE-BOT-CHUNG.md §2.1): the crowd's identities — kind 3 — with the names they show,
    /// never one of Tài Xỉu's two pools (kind 3 too, with money and a login: CrowdNames knows no pool, its caller leaves them
    /// out), a bot (kind 2) or a person.
    /// </summary>
    [Fact]
    public async Task The_crowds_names_are_its_identities_and_never_a_pool_a_bot_or_a_person()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await XocDiaWorld.CreateAsync(db, Ct);
        var person = await world.Players.PlayerAsync(1_000, Ct);
        var bot = await world.Players.PlayerAsync(1_000, Ct);
        var identity = await world.Players.PlayerAsync(1_000, Ct);
        var pool = await world.Players.PlayerAsync(1_000, Ct);
        foreach (var (id, kind) in new[] { (bot.Id, 2), (identity.Id, 3), (pool.Id, 3) })
        {
            await using var kinded = db.Admin.CreateCommand($"UPDATE identity.player SET kind = {kind}, display_name = 'shown{id}' WHERE id = {id}");
            Assert.Equal(1, await kinded.ExecuteNonQueryAsync(Ct));
        }

        await using (var pooled = db.App.CreateCommand($"INSERT INTO game.crowd_pool (game_id, side, player_id) VALUES (100, 1, {pool.Id})"))
        {
            Assert.Equal(1, await pooled.ExecuteNonQueryAsync(Ct));
        }

        var names = await world.Store.ReadCrowdNamesAsync(Ct);

        Assert.Equal([(identity.Id, $"shown{identity.Id}")], names.Select(name => (name.Id, name.DisplayName)));
        Assert.DoesNotContain(names, name => name.Id == person.Id);
    }
}
