using System.Collections.Concurrent;
using Games.TamHoa;
using Microsoft.Extensions.Logging;
using Npgsql;
using Platform.Core.Ledger;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.Jackpot;
using Platform.Infrastructure.Games.TamHoa;
using Platform.Infrastructure.Ledger;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.Outbox;
using Platform.Ledger.Tests.TaiXiu;

namespace Platform.Ledger.Tests.TamHoa;

/// <summary>
/// Tam Hoa's rounds in the database (docs/cong/go88/HOP-DONG-TAM-HOA.md §5, §7, §8): a round committed at its open, a request taken or
/// refused whole and never twice, the close that lays the result shown — the set result, the jackpot and auto-lose in it, in that order,
/// each marked with where it came from, else the draw of the open —, a settlement against the house to the coin, voids, the escrow brake, a
/// close racing requests; on real PostgreSQL, through the runtime role, every money result read back from the ledger. Expected amounts are
/// worked out by hand from the contract (a winning stake × 2.94, the others nothing), never by the code under test.
/// </summary>
public sealed class TamHoaRoundStoreTests(PostgresFixture fixture)
{
    private const long Funds = 100_000;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>The open commits the round: a draw, a key, and the hash 11005 publishes — SHA-256 of '#counter{drawn}key' (contract §7).</summary>
    [Fact]
    public async Task A_round_opens_committed_to_its_draw_on_the_games_schedule_and_no_second_opens_beside_it()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await TamHoaWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);

        var round = await world.OpenAsync(lease, Ct);
        var (drawn, key) = await world.CommitmentAsync(round.Id);

        Assert.Equal(1, round.Counter);
        Assert.Equal(TamHoaRoundStatus.Open, round.Status);
        Assert.Null(round.Reveal);
        Assert.InRange(drawn, 1, 3);
        Assert.True(Commitment.IsKey(key), key);
        Assert.Equal(Commitment.Of(1, drawn, key), round.Md5);
        Assert.Matches("^[0-9a-f]{64}$", round.Md5);
        Assert.Equal(TimeSpan.FromSeconds(10), round.ClosesAt - round.OpensAt);
        Assert.Equal(TimeSpan.FromSeconds(15), round.SettlesAt - round.OpensAt);
        Assert.Equal(TimeSpan.FromSeconds(43), round.EndsAt - round.OpensAt);
        Assert.Null(await world.Store.OpenAsync(lease, Ct));
        Assert.Equal(round, await world.Store.ReadLatestRoundAsync(Ct));
    }

    [Fact]
    public async Task A_closed_switch_or_a_lease_not_held_opens_no_round()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await TamHoaWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        await new GameSwitchStore(db.App).SetAsync(TamHoaWorld.GameId, open: false, "the tests", "closed", Ct);

        Assert.Null(await world.Store.OpenAsync(lease, Ct));

        await new GameSwitchStore(db.App).SetAsync(TamHoaWorld.GameId, open: true, "the tests", "open", Ct);
        Assert.Null(await world.Store.OpenAsync(lease with { Epoch = lease.Epoch + 1 }, Ct));
        Assert.NotNull(await world.Store.OpenAsync(lease, Ct));
        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM game.tamhoa_round WHERE counter > 1"));
    }

    /// <summary>The next sid is the last + 1 (the client's "Đặt lại" needs it), and only once the last round is done and its end has come.</summary>
    [Fact]
    public async Task The_next_round_is_numbered_one_more_and_opens_only_once_the_last_is_settled_and_its_end_has_come()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await TamHoaWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var first = await world.OpenAsync(lease, Ct);
        await world.CloseAsync(lease, first.Id, Ct);
        Assert.Null(await world.Store.OpenAsync(lease, Ct));
        await world.SettleAsync(lease, first.Id, Ct);
        Assert.Null(await world.Store.OpenAsync(lease, Ct));

        await world.PastEndAsync(first.Id, Ct);
        var second = await world.OpenAsync(lease, Ct);
        var (drawn, key) = await world.CommitmentAsync(second.Id);

        Assert.Equal(first.Counter + 1, second.Counter);
        Assert.Equal(Commitment.Of(2, drawn, key), second.Md5);
        Assert.NotEqual(first.Md5, second.Md5);
    }

    /// <summary>
    /// 🔴 The result, its source, the reels and the key are handed over by no read before the round is SETTLED — not while it takes bets, not
    /// once it is closed with its result written (the five seconds before 11006 tells it), not refunded; the draw never (contract §7). Settled,
    /// the reveal is what the row holds, and a round of the draw hashes back to what 11005 published.
    /// </summary>
    [Fact]
    public async Task No_read_hands_over_a_rounds_result_or_key_before_it_is_settled()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await TamHoaWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, Ct);
        await world.TakeAsync(round.Id, await world.Players.PlayerAsync(Funds, Ct), Ct, (2, 1_000));

        async Task<IReadOnlyList<TamHoaRoundRecord?>> EveryReadAsync() =>
        [
            await world.Store.ReadRoundAsync(round.Id, Ct),
            await world.Store.ReadLatestRoundAsync(Ct),
            (await world.Store.ReadLatestRoundSeenAsync(Ct)).Round,
            (await world.Store.ReadStandingAsync(Ct)).Latest,
        ];

        Assert.All(await EveryReadAsync(), read => Assert.Null(read!.Reveal));
        var close = await world.CloseAsync(lease, round.Id, Ct);
        Assert.Equal(TamHoaRoundStatus.Closed, (await world.Store.ReadRoundAsync(round.Id, Ct))!.Status);
        Assert.All(await EveryReadAsync(), read => Assert.Null(read!.Reveal));
        Assert.Empty(await world.Store.ReadPaidRoundsAsync(10, Ct));

        await world.SettleAsync(lease, round.Id, Ct);
        var (drawn, key) = await world.CommitmentAsync(round.Id);
        var reads = await EveryReadAsync();

        Assert.All(reads, read => Assert.Equal(new TamHoaReveal(drawn, ResultSource.Drawn, close.Reels!, key), read!.Reveal));
        Assert.Equal(round.Md5, Commitment.HashOf(reads[0]!.Reveal!.ResultText(round.Counter)));
        var paid = Assert.Single(await world.Store.ReadPaidRoundsAsync(10, Ct));
        Assert.Equal((round.Id, round.Counter, drawn), (paid.Id, paid.Counter, paid.Result));
    }

    /// <summary>
    /// Without a lever the close shows the draw of the open and marks it so; the reels are drawn at the close and never all four alike (11006
    /// jpR shows the pattern only on a pop: the lead, 2026-12-17, question 6). Eight rounds: a close that drew the result again would miss the
    /// draw in 1 − (1/3)^8 of runs.
    /// </summary>
    [Fact]
    public async Task A_close_without_a_lever_shows_the_draw_marked_drawn_and_reels_that_never_agree()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await TamHoaWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);

        for (var i = 0; i < 8; i++)
        {
            var round = await world.OpenAsync(lease, Ct);
            Assert.False((await world.Store.CloseAsync(lease, round.Id, JackpotClose.Nothing, Ct)).Closed);
            var close = await world.CloseAsync(lease, round.Id, Ct);
            var (drawn, _) = await world.CommitmentAsync(round.Id);

            Assert.Equal((drawn, ResultSource.Drawn), (close.Result!.Value, close.Source!.Value));
            Assert.False(close.Reels!.AllAgree);
            Assert.Null(close.Jackpot);
            Assert.Equal(
                $"{drawn}/1/{{{string.Join(',', close.Reels.Symbols)}}}",
                await db.ScalarAsync<string>($"SELECT result || '/' || result_source || '/' || reels::text FROM game.tamhoa_round WHERE id = {round.Id}"));
            var closed = (await world.Store.ReadRoundAsync(round.Id, Ct))!;
            Assert.Equal(TimeSpan.FromSeconds(43), closed.EndsAt - closed.OpensAt);
            Assert.False((await world.Store.CloseAsync(lease, round.Id, JackpotClose.Nothing, Ct)).Closed);
            await world.SettleAsync(lease, round.Id, Ct);
            await world.PastEndAsync(round.Id, Ct);
        }
    }

    /// <summary>
    /// The wheel stops on 1. A: 10,000 on 1 → 29,400, and 5,000 on 2 → 0. B: 3,000 on 1 → 8,820. C: 7,000 on 3 → 0. Staked 25,000, paid
    /// 38,220: the house pays 13,220.
    /// </summary>
    [Fact]
    public async Task A_bet_on_the_gate_shown_returns_294_hundredths_of_its_stake_to_the_coin_and_the_round_balances()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await TamHoaWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, Ct);
        var a = await world.Players.PlayerAsync(Funds, Ct);
        var b = await world.Players.PlayerAsync(Funds, Ct);
        var c = await world.Players.PlayerAsync(Funds, Ct);
        await world.TakeAsync(round.Id, a, Ct, (1, 10_000), (2, 5_000));
        await world.TakeAsync(round.Id, b, Ct, (1, 3_000));
        await world.TakeAsync(round.Id, c, Ct, (3, 7_000));
        var house = await world.HouseCapitalAsync();

        await world.CloseAndSettleOnAsync(lease, round.Id, 1, Ct);

        Assert.Equal(Funds - 15_000 + 29_400, await world.BalanceAsync(a.Main, Ct));
        Assert.Equal(Funds - 3_000 + 8_820, await world.BalanceAsync(b.Main, Ct));
        Assert.Equal(Funds - 7_000, await world.BalanceAsync(c.Main, Ct));
        Assert.Equal(house - 13_220, await world.HouseCapitalAsync());
        Assert.Equal(0, await world.EscrowAsync(round.Id, Ct));
        Assert.Equal((29_400L, 8_820L, 0L), (await world.ReturnedAsync(round.Id, a), await world.ReturnedAsync(round.Id, b), await world.ReturnedAsync(round.Id, c)));
        Assert.Equal(TamHoaRoundStatus.Settled, (await world.Store.ReadRoundAsync(round.Id, Ct))!.Status);
        var returns = await world.Store.ReadReturnsAsync(round.Id, Ct);
        Assert.Equal(new TamHoaPlayerReturn(29_400, 0), returns[a.Id]);
        Assert.Equal(new TamHoaPlayerReturn(8_820, 0), returns[b.Id]);
        Assert.Equal(new TamHoaPlayerReturn(0, 0), returns[c.Id]);
    }

    [Fact]
    public async Task A_losing_round_gives_every_stake_to_the_house_and_is_settled_once()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await TamHoaWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        await world.TakeAsync(round.Id, player, Ct, (3, 2_000));
        var house = await world.HouseCapitalAsync();

        await world.CloseAndSettleOnAsync(lease, round.Id, 2, Ct);

        // Sent again, the settlement meets its own key: "already applied", and nothing moves. A void of a settled round is no transition.
        Assert.True(await world.Store.SettleAsync(lease, round.Id, Ct));
        Assert.False(await world.Store.VoidAsync(lease, round.Id, Ct));
        Assert.Equal(Funds - 2_000, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(house + 2_000, await world.HouseCapitalAsync());
        Assert.Equal(0L, await world.ReturnedAsync(round.Id, player));
        Assert.Equal(1L, await db.ScalarAsync<long>(
            $"SELECT count(*) FROM ledger.transaction WHERE reference_kind = {LedgerReferenceKind.TamHoaRound} AND reference_id = {round.Id} AND kind = {(short)TransactionKind.Settle}"));
    }

    /// <summary>
    /// A request is taken or refused whole (contract §5): an 11010 whose one gate would pass its limit takes none of its gates; what a player
    /// holds on a gate across requests stays within 100,000,000; the answer says what the player holds on each gate after, gate 1 first.
    /// </summary>
    [Fact]
    public async Task A_request_is_taken_whole_or_refused_whole_and_a_gate_holds_at_most_its_limit()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await TamHoaWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, Ct);
        var player = await world.Players.PlayerAsync(300_000_000, Ct);
        var other = await world.Players.PlayerAsync(Funds, Ct);

        var first = await world.TakeAsync(round.Id, player, Ct, (2, 99_000_000));
        var over = await world.Store.PlaceBetAsync(TamHoaWorld.Request(round.Id, player, (2, 2_000_000), (3, 1_000)), Ct);
        var fits = await world.TakeAsync(round.Id, player, Ct, (3, 1_000), (2, 1_000_000));
        await world.TakeAsync(round.Id, other, Ct, (3, 4_000));

        Assert.Equal([0, 99_000_000L, 0], first.Holding);
        Assert.Equal((TamHoaBetVerdict.Refused, BetRefusal.OverLimit), (over.Verdict, over.Refusal!.Value));
        Assert.Equal([0, 100_000_000L, 1_000], fits.Holding);
        Assert.Equal([2, 3], fits.Bets.Select(bet => bet.Gate));
        Assert.Equal(300_000_000 - 100_001_000, fits.Balance);
        Assert.Equal(300_000_000 - 100_001_000, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(100_005_000, await world.EscrowAsync(round.Id, Ct));
        Assert.Equal(100_001_000, await world.PositionAsync(round.Id, player));
        Assert.Equal([0, 100_000_000L, 1_000], await world.Store.ReadHoldingAsync(round.Id, player.Id, Ct));
        var table = await world.Store.ReadTableAsync(round.Id, Ct);
        Assert.Equal([0, 100_000_000L, 5_000], table.Stakes);
        Assert.Equal([0, 1, 2], table.PlayersOn);
        Assert.Equal(2, table.Players);
        Assert.Equal(100_005_000, table.Staked);
    }

    [Theory]
    [InlineData(999, -1, BetRefusal.BelowMinimum)]
    [InlineData(1_500, -1, BetRefusal.Malformed)]
    [InlineData(100_001_000, -1, BetRefusal.Malformed)]
    [InlineData(1_000, 1, BetRefusal.Malformed)]
    [InlineData(1_000, 0, BetRefusal.Malformed)]
    [InlineData(1_000, 4, BetRefusal.Malformed)]
    public async Task A_request_out_of_shape_is_refused_before_anything_is_read(long amount, int secondGate, BetRefusal refusal)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await TamHoaWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, Ct);
        var player = await world.Players.PlayerAsync(300_000_000, Ct);
        (int, long)[] stakes = secondGate < 0 ? [(1, amount)] : [(1, amount), (secondGate, 1_000)];

        var outcome = await world.Store.PlaceBetAsync(TamHoaWorld.Request(round.Id, player, stakes), Ct);

        Assert.Equal((TamHoaBetVerdict.Refused, refusal), (outcome.Verdict, outcome.Refusal!.Value));
        Assert.Null(await world.EscrowAsync(round.Id, Ct));
        Assert.Equal(300_000_000, await world.BalanceAsync(player.Main, Ct));
    }

    [Fact]
    public async Task A_request_is_taken_once_under_its_id_and_a_resend_moves_nothing()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await TamHoaWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        var request = TamHoaWorld.Request(round.Id, player, (3, 7_000), (1, 2_000));

        var first = await world.Store.PlaceBetAsync(request, Ct);
        var again = await world.Store.PlaceBetAsync(request, Ct);

        Assert.Equal(TamHoaBetVerdict.Taken, first.Verdict);
        Assert.Equal(TamHoaBetVerdict.AlreadyTaken, again.Verdict);
        Assert.Equal(first.Bets, again.Bets);
        Assert.Equal(Funds - 9_000, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(9_000, await world.EscrowAsync(round.Id, Ct));
        Assert.Equal(9_000, await world.PositionAsync(round.Id, player));

        // The same request id for other stakes: one key for two requests swallows one of them — refused loudly.
        await Assert.ThrowsAsync<IdempotencyConflictException>(
            () => world.Store.PlaceBetAsync(request with { Stakes = [new BetStake(3, 8_000), new BetStake(1, 2_000)] }, Ct));
        Assert.Equal(Funds - 9_000, await world.BalanceAsync(player.Main, Ct));
    }

    /// <summary>
    /// Resent after its round closed (CLAUDE.md rule 10), a request an earlier attempt took is those bets — never "refused" while its coins
    /// sit in the escrow; one no attempt took is refused by the ledger's own look, under the round's lock.
    /// </summary>
    [Fact]
    public async Task A_request_resent_after_its_round_closed_is_the_bets_its_first_attempt_took()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await TamHoaWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        var request = TamHoaWorld.Request(round.Id, player, (2, 3_000));
        var first = await world.Store.PlaceBetAsync(request, Ct);
        await world.CloseAsync(lease, round.Id, Ct);

        var again = await world.Store.PlaceBetAgainAsync(request, Ct);
        var untaken = await world.Store.PlaceBetAgainAsync(request with { RequestId = Guid.NewGuid() }, Ct);
        var fresh = await world.Store.PlaceBetAsync(request with { RequestId = Guid.NewGuid() }, Ct);

        Assert.Equal((TamHoaBetVerdict.AlreadyTaken, first.Bets[0].Id), (again.Verdict, again.Bets[0].Id));
        Assert.Equal((TamHoaBetVerdict.Refused, BetRefusal.BettingClosed), (untaken.Verdict, untaken.Refusal!.Value));
        Assert.Equal((TamHoaBetVerdict.Refused, BetRefusal.BettingClosed), (fresh.Verdict, fresh.Refusal!.Value));
        Assert.Equal(Funds - 3_000, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(3_000, await world.EscrowAsync(round.Id, Ct));
        Assert.Equal(1L, await db.ScalarAsync<long>($"SELECT count(*) FROM game.tamhoa_bet WHERE round_id = {round.Id}"));
    }

    [Fact]
    public async Task A_request_the_balance_does_not_cover_or_from_a_login_not_the_players_is_refused_and_moves_nothing()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await TamHoaWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        var other = await world.Players.PlayerAsync(Funds, Ct);

        var poor = await world.Store.PlaceBetAsync(TamHoaWorld.Request(round.Id, player, (1, 60_000), (2, 50_000)), Ct);
        var stranger = await world.Store.PlaceBetAsync(TamHoaWorld.Request(round.Id, player, (1, 1_000)) with { LoginId = other.LoginId }, Ct);

        Assert.Equal((TamHoaBetVerdict.Refused, BetRefusal.InsufficientFunds, Funds), (poor.Verdict, poor.Refusal!.Value, poor.Balance!.Value));
        Assert.Equal((TamHoaBetVerdict.Refused, BetRefusal.SessionEnded), (stranger.Verdict, stranger.Refusal!.Value));
        Assert.Equal(Funds, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(0, await world.EscrowAsync(round.Id, Ct));
        Assert.Equal(0L, await db.ScalarAsync<long>($"SELECT count(*) FROM game.tamhoa_bet WHERE round_id = {round.Id}"));
    }

    [Fact]
    public async Task A_frozen_round_refunds_every_stake_and_never_shows_a_result()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await TamHoaWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, Ct);
        var a = await world.Players.PlayerAsync(Funds, Ct);
        var b = await world.Players.PlayerAsync(Funds, Ct);
        await world.TakeAsync(round.Id, a, Ct, (1, 4_000), (3, 1_000));
        await world.TakeAsync(round.Id, b, Ct, (2, 2_000));

        Assert.True(await world.Store.FreezeForVoidAsync(lease, round.Id, Ct));
        var refused = await world.Store.PlaceBetAsync(TamHoaWorld.Request(round.Id, a, (2, 1_000)), Ct);
        Assert.True(await world.Store.VoidAsync(lease, round.Id, Ct));
        Assert.True(await world.Store.VoidAsync(lease, round.Id, Ct));
        Assert.False(await world.Store.SettleAsync(lease, round.Id, Ct));

        Assert.Equal(BetRefusal.BettingClosed, refused.Refusal);
        Assert.Equal(Funds, await world.BalanceAsync(a.Main, Ct));
        Assert.Equal(Funds, await world.BalanceAsync(b.Main, Ct));
        Assert.Equal(0, await world.EscrowAsync(round.Id, Ct));
        Assert.Equal(1L, await db.ScalarAsync<long>(
            $"SELECT count(*) FROM ledger.transaction WHERE reference_kind = {LedgerReferenceKind.TamHoaRound} AND reference_id = {round.Id} AND kind = {(short)TransactionKind.VoidRefund}"));
        var voided = (await world.Store.ReadRoundAsync(round.Id, Ct))!;
        Assert.Equal(TamHoaRoundStatus.Voided, voided.Status);
        Assert.Null(voided.Reveal);
    }

    [Fact]
    public async Task A_round_whose_close_was_missed_is_refunded_never_closed_late()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await TamHoaWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        await world.TakeAsync(round.Id, player, Ct, (2, 6_000));
        // The close time passes with nobody there; the next host takes the lease after it.
        await world.ShiftAsync(round.Id, TamHoaWorld.PastClose, Ct);
        await world.ExpireLeaseAsync(Ct);
        var next = await world.Store.TryAcquireLeaseAsync("host-b", Guid.NewGuid(), TimeSpan.FromMinutes(5), Ct);
        Assert.NotNull(next);

        Assert.False((await world.Store.CloseAsync(next, round.Id, JackpotClose.Nothing, Ct)).Closed);
        Assert.True(await world.Store.FreezeMissedCloseAsync(next, round.Id, Ct));
        Assert.True(await world.Store.VoidAsync(next, round.Id, Ct));

        Assert.Equal(Funds, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(TamHoaRoundStatus.Voided, (await world.Store.ReadRoundAsync(round.Id, Ct))!.Status);
    }

    /// <summary>
    /// The two brakes of a settlement, each alone: a bet the escrow never received (the bets and the positions agree on it), and a bet the
    /// positions do not count (the escrow holds what the positions say). Either stops the settlement before a coin moves.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task An_escrow_or_positions_that_do_not_hold_the_bets_stop_the_settlement_and_nothing_is_paid(bool positionCountsIt)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await TamHoaWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        await world.TakeAsync(round.Id, player, Ct, (1, 10_000));
        await world.CloseAsync(lease, round.Id, Ct);
        await world.LayAsync(round.Id, 1, Ct);
        await world.ShiftAsync(round.Id, TamHoaWorld.PastSettle, Ct);

        await using (var connection = await db.Admin.OpenConnectionAsync(Ct))
        {
            await using var transaction = await connection.BeginTransactionAsync(Ct);
            await using (var replica = new NpgsqlCommand("SET LOCAL session_replication_role = replica", connection, transaction))
            {
                await replica.ExecuteNonQueryAsync(Ct);
            }

            await using (var bet = new NpgsqlCommand(
                $"""
                INSERT INTO game.tamhoa_bet (request_id, round_id, player_id, login_id, gate, amount)
                VALUES (gen_random_uuid(), {round.Id}, {player.Id}, {player.LoginId}, 2, 1000)
                """,
                connection,
                transaction))
            {
                Assert.Equal(1, await bet.ExecuteNonQueryAsync(Ct));
            }

            if (positionCountsIt)
            {
                await using var bump = new NpgsqlCommand($"UPDATE game.tamhoa_round_player SET stake = stake + 1000 WHERE round_id = {round.Id}", connection, transaction);
                Assert.Equal(1, await bump.ExecuteNonQueryAsync(Ct));
            }

            await transaction.CommitAsync(Ct);
        }

        await Assert.ThrowsAsync<TamHoaEscrowMismatchException>(() => world.Store.SettleAsync(lease, round.Id, Ct));
        Assert.Equal(90_000, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(10_000, await world.EscrowAsync(round.Id, Ct));
        Assert.Equal(TamHoaRoundStatus.Closed, (await world.Store.ReadRoundAsync(round.Id, Ct))!.Status);
    }

    /// <summary>
    /// Requests racing the close: three players bet 1,000 again and again while the close time comes (a second away) and the close runs.
    /// Whatever wins each race, a request is either in the round and the escrow — placed before the round froze — or refused with nothing
    /// moved; the race must have been run (requests taken AND refused).
    /// </summary>
    [Fact]
    public async Task Requests_racing_the_close_are_in_the_round_or_moved_nothing()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await TamHoaWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, Ct);
        var players = new List<TestPlayer>();
        for (var i = 0; i < 3; i++)
        {
            players.Add(await world.Players.PlayerAsync(Funds * 10, Ct));
        }

        var left = await db.ScalarAsync<double>(
            $"SELECT extract(epoch FROM closes_at - clock_timestamp())::float8 FROM game.tamhoa_round WHERE id = {round.Id}");
        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(left) - TimeSpan.FromSeconds(1), Ct);

        var outcomes = new ConcurrentBag<(TestPlayer Player, TamHoaBetOutcome Outcome)>();
        var closed = false;
        async Task BetAsync(TestPlayer player)
        {
            var gate = players.IndexOf(player) + 1;
            while (!Volatile.Read(ref closed))
            {
                outcomes.Add((player, await world.Store.PlaceBetAsync(TamHoaWorld.Request(round.Id, player, (gate, 1_000)), Ct)));
            }

            // One more once the close is in: it can only be refused.
            outcomes.Add((player, await world.Store.PlaceBetAsync(TamHoaWorld.Request(round.Id, player, (gate, 1_000)), Ct)));
        }

        async Task CloseAsync()
        {
            while (!(await world.Store.CloseAsync(lease, round.Id, JackpotClose.Nothing, Ct)).Closed)
            {
                await Task.Delay(10, Ct);
            }

            Volatile.Write(ref closed, true);
        }

        await Task.WhenAll(players.Select(BetAsync).Append(CloseAsync()).ToList());

        var taken = outcomes.Where(o => o.Outcome.Verdict == TamHoaBetVerdict.Taken).ToList();
        var refused = outcomes.Where(o => o.Outcome.Verdict == TamHoaBetVerdict.Refused).ToList();
        Assert.NotEmpty(taken);
        Assert.NotEmpty(refused);
        Assert.Equal(outcomes.Count, taken.Count + refused.Count);
        Assert.All(refused, o => Assert.Equal(BetRefusal.BettingClosed, o.Outcome.Refusal));
        Assert.Equal(taken.Count * 1_000L, await world.EscrowAsync(round.Id, Ct));
        Assert.Equal(0L, await db.ScalarAsync<long>(
            $"SELECT count(*) FROM game.tamhoa_bet AS b JOIN game.tamhoa_round AS r ON r.id = b.round_id WHERE r.id = {round.Id} AND b.placed_at > r.closed_at"));
        foreach (var player in players)
        {
            var count = taken.Count(o => o.Player == player);
            Assert.Equal(Funds * 10 - count * 1_000L, await world.BalanceAsync(player.Main, Ct));
            Assert.Equal(count * 1_000L, await world.PositionAsync(round.Id, player));
        }

        await world.SettleAsync(lease, round.Id, Ct);
        Assert.Equal(0, await world.EscrowAsync(round.Id, Ct));
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // The levers (docs/THIET-KE-ADMIN-CAN-THIEP.md; contract §7, §8.3): each marks the round with where its result came from
    // ---------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// The set result lays its gate over the draw, marks the round "admin set", is paid on and is used once. Set to a gate other than the
    /// draw, the round's string no longer hashes to what 11005 published — which is why it is marked (the lead, 2026-12-17). 1,000 on the set
    /// gate, 2,000 on the draw, 4,000 on the third: the settlement pays the gate shown, 2,940, never the draw's 5,880.
    /// </summary>
    [Fact]
    public async Task A_set_result_lays_its_gate_over_the_draw_marks_the_round_is_paid_on_and_is_used_once()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await TamHoaWorld.CreateAsync(db, Ct, TamHoaWorld.SignUpClosed);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, Ct);
        var (drawn, _) = await world.CommitmentAsync(round.Id);
        var gate = drawn % 3 + 1;
        var player = await world.Players.PlayerAsync(Funds, Ct);
        await world.TakeAsync(round.Id, player, Ct, (gate, 1_000), (drawn, 2_000), (6 - gate - drawn, 4_000));
        var set = await world.SetResultAsync(gate);

        var close = await world.CloseAsync(lease, round.Id, Ct);

        Assert.Equal((gate, ResultSource.AdminSet), (close.Result!.Value, close.Source!.Value));
        Assert.False(close.Reels!.AllAgree);
        Assert.Equal($"2/{round.Id}", await db.ScalarAsync<string>($"SELECT status || '/' || applied_round_id FROM game.tamhoa_result_override WHERE id = {set}"));
        await world.SettleAsync(lease, round.Id, Ct);
        Assert.Equal(Funds - 7_000 + 2_940, await world.BalanceAsync(player.Main, Ct));
        var reveal = (await world.Store.ReadRoundAsync(round.Id, Ct))!.Reveal!;
        Assert.Equal((gate, ResultSource.AdminSet), (reveal.Result, reveal.Source));
        Assert.NotEqual(round.Md5, Commitment.HashOf(reveal.ResultText(round.Counter)));

        await world.PastEndAsync(round.Id, Ct);
        var next = await world.OpenAsync(lease, Ct);
        Assert.Equal(ResultSource.Drawn, (await world.CloseAsync(lease, next.Id, Ct)).Source);
    }

    [Fact]
    public async Task A_set_result_waits_while_public_sign_up_is_open()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await TamHoaWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var set = await world.SetResultAsync(2);
        var round = await world.OpenAsync(lease, Ct);

        var close = await world.CloseAsync(lease, round.Id, Ct);

        Assert.Equal(ResultSource.Drawn, close.Source);
        Assert.Equal(1, await db.ScalarAsync<short>($"SELECT status FROM game.tamhoa_result_override WHERE id = {set}"));
    }

    /// <summary>
    /// Auto-lose at full strength lays a result the house keeps the most on, marked so: 1,000 on gate 1, 100,000 on gate 2, 50,000 on gate 3 —
    /// stopped on 1 the round pays 2,940, on 2 294,000, on 3 147,000 —, so gate 1, worked out here by hand. A fair close would miss it in 2/3
    /// of rounds; four rounds.
    /// </summary>
    [Fact]
    public async Task Auto_lose_at_full_strength_lays_the_result_the_house_keeps_the_most_on_and_marks_it()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await TamHoaWorld.CreateAsync(db, Ct, TamHoaWorld.SignUpClosed);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        await world.ArmAutoLoseAsync(100, Ct);
        var player = await world.Players.PlayerAsync(10_000_000, Ct);

        for (var i = 0; i < 4; i++)
        {
            var round = await world.OpenAsync(lease, Ct);
            await world.TakeAsync(round.Id, player, Ct, (1, 1_000), (2, 100_000), (3, 50_000));

            var close = await world.CloseAsync(lease, round.Id, Ct);

            Assert.Equal((1, ResultSource.AutoLose), (close.Result!.Value, close.Source!.Value));
            Assert.False(close.Reels!.AllAgree);
            var balance = await world.BalanceAsync(player.Main, Ct);
            await world.SettleAsync(lease, round.Id, Ct);
            Assert.Equal(balance + 2_940, await world.BalanceAsync(player.Main, Ct));
            await world.PastEndAsync(round.Id, Ct);
        }
    }

    [Fact]
    public async Task Auto_lose_off_or_with_no_bet_keeps_the_draw()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await TamHoaWorld.CreateAsync(db, Ct, TamHoaWorld.SignUpClosed);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        await world.ArmAutoLoseAsync(100, Ct);
        var empty = await world.OpenAsync(lease, Ct);
        var emptyClose = await world.CloseAsync(lease, empty.Id, Ct);
        Assert.Equal(((await world.CommitmentAsync(empty.Id)).Drawn, ResultSource.Drawn), (emptyClose.Result!.Value, emptyClose.Source!.Value));
        await world.SettleAsync(lease, empty.Id, Ct);
        await world.PastEndAsync(empty.Id, Ct);

        await world.ArmAutoLoseAsync(0, Ct);
        var round = await world.OpenAsync(lease, Ct);
        await world.TakeAsync(round.Id, await world.Players.PlayerAsync(Funds, Ct), Ct, (1, 1_000));

        var close = await world.CloseAsync(lease, round.Id, Ct);
        Assert.Equal(((await world.CommitmentAsync(round.Id)).Drawn, ResultSource.Drawn), (close.Result!.Value, close.Source!.Value));
    }

    [Fact]
    public async Task Levers_that_cannot_be_read_close_the_round_on_its_draw_and_say_so()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await TamHoaWorld.CreateAsync(db, Ct, TamHoaWorld.SignUpClosed);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        await world.ArmAutoLoseAsync(100, Ct);
        var round = await world.OpenAsync(lease, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        await world.TakeAsync(round.Id, player, Ct, (1, 10_000));
        await using (var revoke = db.Admin.CreateCommand("REVOKE SELECT ON game.result_control FROM platform_app"))
        {
            await revoke.ExecuteNonQueryAsync(Ct);
        }

        var logger = new RecordingLogger<TamHoaRoundStore>();
        var store = new TamHoaRoundStore(db.App, db.Ledger, TimeProvider.System, TamHoaWorld.SignUpClosed, logger);
        await world.ShiftAsync(round.Id, TamHoaWorld.PastClose, Ct);
        var close = await store.CloseAsync(lease, round.Id, JackpotClose.Nothing, Ct);

        Assert.True(close.Closed);
        Assert.Equal(((await world.CommitmentAsync(round.Id)).Drawn, ResultSource.Drawn), (close.Result!.Value, close.Source!.Value));
        var line = Assert.Single(logger.Records);
        Assert.Equal(LogLevel.Warning, line.Level);
        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, Assert.IsType<PostgresException>(line.Exception).SqlState);
        Assert.Contains($"round {round.Id}: the database refused a lever ({PostgresErrorCodes.InsufficientPrivilege})", line.Message, StringComparison.Ordinal);
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // The jackpot (docs/THIET-KE-HU.md, model A version 2; contract §8.4) — with its switch ON (the lead, 2026-12-17, question 6)
    // ---------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// A pops on gate 3 over A (30,000) and B (10,000) there and C (20,000) on gate 1. The pool at the close: 5,000,000 + 1 % of 60,000 =
    /// 5,000,600, shared 3 : 1 — 3,750,450 and 1,250,150 —, then back to its seed. The wheel stops on 3, the reels on four blue coins, the
    /// round marked popped; A gets back 30,000 × 2.94 = 88,200, B 29,400, C nothing, and the shares apart, in a transfer of their own paid
    /// before the settlement. The round's end does not move: the show fits in tFP (contract §4).
    /// </summary>
    [Fact]
    public async Task A_pop_lays_its_gate_and_four_coins_shares_the_pool_by_the_stakes_there_and_pays_the_shares_before_the_settlement()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await TamHoaWorld.CreateAsync(db, Ct, TamHoaWorld.JackpotOn);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, Ct);
        var a = await world.Players.PlayerAsync(Funds, Ct);
        var b = await world.Players.PlayerAsync(Funds, Ct);
        var c = await world.Players.PlayerAsync(Funds, Ct);
        await world.TakeAsync(round.Id, a, Ct, (3, 30_000));
        await world.TakeAsync(round.Id, b, Ct, (3, 10_000));
        await world.TakeAsync(round.Id, c, Ct, (1, 20_000));
        var ask = await world.AskAsync(3, Ct);
        Assert.True(ask.Stands, ask.Refusal);

        var close = await world.CloseAsync(lease, round.Id, Ct);

        Assert.True(close.Popped);
        Assert.Equal((3, ResultSource.Jackpot), (close.Result!.Value, close.Source!.Value));
        Assert.Equal(JackpotReels.Of([3, 3, 3, 3]), close.Reels);
        Assert.Equal(5_000_600, close.Jackpot!.Amount);
        var closed = (await world.Store.ReadRoundAsync(round.Id, Ct))!;
        Assert.Equal(TimeSpan.FromSeconds(43), closed.EndsAt - closed.OpensAt);
        Assert.Equal(5_000_000, await world.PoolAsync());
        Assert.Equal(
            $"{a.Id}:30000:3750450:true,{b.Id}:10000:1250150:true",
            await db.ScalarAsync<string>($"SELECT string_agg(player_id || ':' || stake || ':' || won || ':' || wallet, ',' ORDER BY won DESC) FROM game.jackpot_share WHERE pop_id = {close.Jackpot.Id}"));
        // 🔴 Its returns read before the settlement, the shares already written: every bettor, and nothing yet for any (contract §7).
        var early = await world.Store.ReadReturnsAsync(round.Id, Ct);
        Assert.Equal(new[] { a.Id, b.Id, c.Id }.Order(), early.Keys.Order());
        Assert.All(early.Values, nothing => Assert.Equal(new TamHoaPlayerReturn(0, 0), nothing));

        await world.SettleAsync(lease, round.Id, Ct);

        Assert.Equal(Funds - 30_000 + 88_200 + 3_750_450, await world.BalanceAsync(a.Main, Ct));
        Assert.Equal(Funds - 10_000 + 29_400 + 1_250_150, await world.BalanceAsync(b.Main, Ct));
        Assert.Equal(Funds - 20_000, await world.BalanceAsync(c.Main, Ct));
        var returns = await world.Store.ReadReturnsAsync(round.Id, Ct);
        Assert.Equal(new TamHoaPlayerReturn(88_200, 3_750_450), returns[a.Id]);
        Assert.Equal(new TamHoaPlayerReturn(29_400, 1_250_150), returns[b.Id]);
        Assert.Equal(new TamHoaPlayerReturn(0, 0), returns[c.Id]);
        var reveal = (await world.Store.ReadRoundAsync(round.Id, Ct))!.Reveal!;
        Assert.Equal((3, ResultSource.Jackpot, JackpotReels.Of([3, 3, 3, 3])), (reveal.Result, reveal.Source, reveal.Reels));
        Assert.Equal(1L, await db.ScalarAsync<long>(
            $"SELECT count(*) FROM ledger.transaction WHERE reference_kind = {LedgerReferenceKind.JackpotPop} AND reference_id = {close.Jackpot.Id}"));
        Assert.True(await db.ScalarAsync<bool>(
            $"""
            SELECT (SELECT t.id FROM ledger.transaction AS t WHERE t.reference_kind = {LedgerReferenceKind.JackpotPop} AND t.reference_id = {close.Jackpot.Id})
                 < (SELECT t.id FROM ledger.transaction AS t WHERE t.reference_kind = {LedgerReferenceKind.TamHoaRound} AND t.reference_id = {round.Id} AND t.kind = {(short)TransactionKind.Settle})
            """));
    }

    /// <summary>
    /// What the virtual table showed goes into the pool and its names share a pop — shown, never paid (contract §8.5; docs/THIET-KE-HU.md model A).
    /// A wallet stakes 30,000 on gate 3 where two names show 60,000 and 10,000, and a name shows 900,000 on gate 1: the pool pops at 5,000,000 +
    /// 1 % of 1,000,000 = 5,010,000, by 30 : 60 : 10 — 1,503,000 to the player, 3,006,000 and 501,000 to the names. The ledger moves for the
    /// player alone, once although the settlement is asked twice; the names have no account, no bet, no position.
    /// </summary>
    [Fact]
    public async Task Names_the_virtual_table_showed_grow_the_pool_and_share_a_pop_and_the_ledger_pays_the_player_alone()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await TamHoaWorld.CreateAsync(db, Ct, TamHoaWorld.JackpotOn);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        await world.TakeAsync(round.Id, player, Ct, (3, 30_000));
        Assert.True((await world.AskAsync(3, Ct)).Stands);
        const long first = 9_000_001, second = 9_000_002;
        var shown = new JackpotClose(970_000, new Dictionary<int, IReadOnlyList<JackpotStake>>
        {
            [3] = [new JackpotStake(first, "guest one", 60_000), new JackpotStake(second, "guest two", 10_000)],
            [1] = [new JackpotStake(first, "guest one", 900_000)],
        });

        var close = await world.CloseAsync(lease, round.Id, shown, Ct);

        Assert.True(close.Popped);
        Assert.Equal(5_010_000, close.Jackpot!.Amount);
        Assert.Equal(5_000_000, await world.PoolAsync());
        Assert.Equal(
            $"{first}:60000:3006000:false,{player.Id}:30000:1503000:true,{second}:10000:501000:false",
            await db.ScalarAsync<string>($"SELECT string_agg(player_id || ':' || stake || ':' || won || ':' || wallet, ',' ORDER BY won DESC) FROM game.jackpot_share WHERE pop_id = {close.Jackpot.Id}"));

        await world.SettleAsync(lease, round.Id, Ct);
        // Sent again it meets its own keys: "already applied", and nothing moves (the balances below).
        Assert.True(await world.Store.SettleAsync(lease, round.Id, Ct));

        // 30,000 on the gate the pop laid: 88,200 back.
        Assert.Equal(Funds - 30_000 + 88_200 + 1_503_000, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(1_503_000L, await db.ScalarAsync<long>(
            $"SELECT sum(e.amount)::bigint FROM ledger.transaction AS t JOIN ledger.entry AS e ON e.transaction_id = t.id WHERE t.reference_kind = {LedgerReferenceKind.JackpotPop} AND t.reference_id = {close.Jackpot.Id} AND e.amount > 0"));
        Assert.Equal(0L, await db.ScalarAsync<long>(
            $"SELECT count(*) FROM ledger.account WHERE owner_id IN ({first}, {second}) AND kind IN ({(short)AccountKind.PlayerMain}, {(short)AccountKind.PlayerSafe}, {(short)AccountKind.PlayerTableStack})"));
        Assert.Equal(1L, await db.ScalarAsync<long>($"SELECT count(*) FROM game.tamhoa_round_player WHERE round_id = {round.Id}"));
        // The player's own return names its share alone, and the history every winner, the names among them.
        Assert.Equal(new TamHoaPlayerReturn(88_200, 1_503_000), Assert.Single(await world.Store.ReadReturnsAsync(round.Id, Ct)).Value);
        Assert.Equal(3, Assert.Single(await world.Store.ReadJackpotHistoryAsync(10, 10, Ct)).Winners.Count);
    }

    /// <summary>
    /// A host that cannot say who the virtual table showed (its first seconds) decides no ask: shared then, the whole pool would be the wallets'.
    /// The round closes on its draw, the pool stands, and the next close cancels the ask.
    /// </summary>
    [Fact]
    public async Task A_close_that_cannot_say_who_was_shown_pops_nothing_and_the_next_one_cancels_the_ask()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await TamHoaWorld.CreateAsync(db, Ct, TamHoaWorld.JackpotOn);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        await world.TakeAsync(round.Id, player, Ct, (3, 30_000));
        Assert.True((await world.AskAsync(3, Ct)).Stands);

        var close = await world.CloseAsync(lease, round.Id, shown: null, Ct);

        Assert.Null(close.Jackpot);
        Assert.False(close.Popped);
        Assert.Equal(((await world.CommitmentAsync(round.Id)).Drawn, ResultSource.Drawn), (close.Result!.Value, close.Source!.Value));
        Assert.Equal(5_000_000, await world.PoolAsync());
        await world.SettleAsync(lease, round.Id, Ct);
        Assert.Equal(0L, await db.ScalarAsync<long>($"SELECT count(*) FROM ledger.transaction WHERE reference_kind = {LedgerReferenceKind.JackpotPop}"));

        await world.PastEndAsync(round.Id, Ct);
        var next = await world.OpenAsync(lease, Ct);
        await world.CloseAsync(lease, next.Id, Ct);
        Assert.Equal((short)JackpotPopStatus.Cancelled, await db.ScalarAsync<short>($"SELECT status FROM game.jackpot_pop WHERE round_id = {round.Id}"));
    }

    /// <summary>The set result comes first (contract §8.3): a pop asked of a round a result was then set for is cancelled at its close.</summary>
    [Fact]
    public async Task A_result_set_after_the_ask_wins_and_the_ask_is_cancelled_at_the_close()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await TamHoaWorld.CreateAsync(db, Ct, TamHoaWorld.JackpotOn);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        await world.TakeAsync(round.Id, player, Ct, (2, 10_000));
        Assert.True((await world.AskAsync(2, Ct)).Stands);
        await world.SetResultAsync(2);

        var close = await world.CloseAsync(lease, round.Id, Ct);

        Assert.Equal((2, ResultSource.AdminSet), (close.Result!.Value, close.Source!.Value));
        Assert.False(close.Reels!.AllAgree);
        Assert.Equal(JackpotPopStatus.Cancelled, close.Jackpot!.Status);
        Assert.Equal(JackpotStore.Reasons.ForcedAtClose(round.Counter), close.Jackpot.Reason);
        Assert.Equal(5_000_100, await world.PoolAsync());

        // Asked while a set result waits, a pop is cancelled at once.
        await world.SettleAsync(lease, round.Id, Ct);
        await world.PastEndAsync(round.Id, Ct);
        await world.OpenAsync(lease, Ct);
        await world.SetResultAsync(1);
        var refused = await world.AskAsync(2, Ct);
        Assert.Equal(JackpotPopStatus.Cancelled, refused.Pop!.Status);
    }

    [Fact]
    public async Task A_pop_with_nobody_on_its_gate_is_cancelled_and_the_round_shows_its_draw()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await TamHoaWorld.CreateAsync(db, Ct, TamHoaWorld.JackpotOn);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, Ct);
        await world.TakeAsync(round.Id, await world.Players.PlayerAsync(Funds, Ct), Ct, (1, 10_000));
        Assert.True((await world.AskAsync(3, Ct)).Stands);

        var close = await world.CloseAsync(lease, round.Id, Ct);

        Assert.False(close.Popped);
        Assert.Equal(JackpotStore.Reasons.NobodyOnTheGate(round.Counter), close.Jackpot!.Reason);
        Assert.Equal(((await world.CommitmentAsync(round.Id)).Drawn, ResultSource.Drawn), (close.Result!.Value, close.Source!.Value));
        Assert.False(close.Reels!.AllAgree);
        Assert.Equal(5_000_100, await world.PoolAsync());
    }

    /// <summary>The jackpot off (its key unset — docs/THIET-KE-HU.md §11): no round feeds the pool, no close decides an ask.</summary>
    [Fact]
    public async Task With_the_jackpot_off_the_pool_never_grows_and_an_ask_waits()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await TamHoaWorld.CreateAsync(db, Ct, TamHoaWorld.SignUpClosed);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, Ct);
        await world.TakeAsync(round.Id, await world.Players.PlayerAsync(Funds, Ct), Ct, (2, 10_000));
        var ask = await world.AskAsync(2, Ct);

        var close = await world.CloseAsync(lease, round.Id, Ct);

        Assert.Null(close.Jackpot);
        Assert.False(close.Reels!.AllAgree);
        Assert.Equal(5_000_000, await world.PoolAsync());
        Assert.Equal(1, await db.ScalarAsync<short>($"SELECT status FROM game.jackpot_pop WHERE id = {ask.Pop!.Id}"));
    }

    /// <summary>A gate is the client's eid, 1 to 3: 0 and 4 are refused with the reason, as is a round no longer taking bets.</summary>
    [Fact]
    public async Task The_asker_takes_a_gate_of_the_three_and_only_the_round_taking_bets()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await TamHoaWorld.CreateAsync(db, Ct, TamHoaWorld.JackpotOn);
        var lease = await world.LeaseAsync(cancellationToken: Ct);

        Assert.Null((await world.AskAsync(1, Ct)).Pop);
        var round = await world.OpenAsync(lease, Ct);
        Assert.Equal("Tam Hoa chỉ nổ hũ ở cửa 1 đến cửa 3.", (await world.AskAsync(0, Ct)).Refusal);
        Assert.Null((await world.AskAsync(4, Ct)).Pop);
        Assert.Null((await world.AskAsync(-1, Ct)).Pop);
        Assert.Equal(4, new TamHoaJackpotAsker(db.App).Gates(TamHoaWorld.GameId));
        Assert.Equal(0, new TamHoaJackpotAsker(db.App).Gates(601));
        Assert.True((await world.AskAsync(3, Ct)).Stands);
        Assert.False((await world.AskAsync(2, Ct)).Stands);
        await world.ShiftAsync(round.Id, TamHoaWorld.PastClose, Ct);
        Assert.Null((await world.AskAsync(1, Ct)).Pop);
    }
}
