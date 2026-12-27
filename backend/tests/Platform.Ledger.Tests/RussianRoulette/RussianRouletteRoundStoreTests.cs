using System.Collections.Concurrent;
using Games.RussianRoulette;
using Microsoft.Extensions.Logging;
using Npgsql;
using Platform.Core.Ledger;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.Jackpot;
using Platform.Infrastructure.Games.RussianRoulette;
using Platform.Infrastructure.Ledger;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.Outbox;
using Platform.Ledger.Tests.TaiXiu;

namespace Platform.Ledger.Tests.RussianRoulette;

/// <summary>
/// Russian Roulette's rounds in the database (docs/cong/go88/HOP-DONG-CO-QUAY-NGA.md §5, §7, §8): a round committed at its open, a request taken or
/// refused whole and never twice, the close that lays the outcome shown — the set result, the jackpot and auto-lose in it, in that order,
/// each marked with where it came from, else the draw of the open —, a settlement against the house to the coin, voids, the escrow brake, a
/// close racing requests; on real PostgreSQL, through the runtime role, every money result read back from the ledger. Expected amounts are
/// worked out by hand from the contract (a stake on the gunman left standing × 2, one on the live chamber × 6, the others nothing), never
/// by the code under test.
/// </summary>
public sealed class RussianRouletteRoundStoreTests(PostgresFixture fixture)
{
    private const long Funds = 100_000;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>
    /// The open commits the round: an outcome drawn, a key, and the hash 8005 publishes — SHA-256 of the result's string (contract §7).
    /// Its end is not written yet: the show's length is the live chamber's, which the round does not show before its close.
    /// </summary>
    [Fact]
    public async Task A_round_opens_committed_to_its_draw_on_the_games_schedule_and_no_second_opens_beside_it()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await RussianRouletteWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);

        var round = await world.OpenAsync(lease, Ct);
        var (drawn, key) = await world.CommitmentAsync(round.Id);

        Assert.Equal(1, round.Counter);
        Assert.Equal(RussianRouletteRoundStatus.Open, round.Status);
        Assert.Null(round.Reveal);
        Assert.Null(round.EndsAt);
        Assert.Contains(drawn, Outcome.All);
        Assert.True(Commitment.IsKey(key), key);
        Assert.Equal(Commitment.Of(1, drawn, key), round.Md5);
        Assert.Matches("^[0-9a-f]{64}$", round.Md5);
        Assert.Equal(TimeSpan.FromSeconds(17), round.ClosesAt - round.OpensAt);
        Assert.Equal(TimeSpan.FromSeconds(20), round.SettlesAt - round.OpensAt);
        Assert.Null(await world.Store.OpenAsync(lease, Ct));
        Assert.Equal(round, await world.Store.ReadLatestRoundAsync(Ct));
    }

    [Fact]
    public async Task A_closed_switch_or_a_lease_not_held_opens_no_round()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await RussianRouletteWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        await new GameSwitchStore(db.App).SetAsync(RussianRouletteWorld.GameId, open: false, "the tests", "closed", Ct);

        Assert.Null(await world.Store.OpenAsync(lease, Ct));

        await new GameSwitchStore(db.App).SetAsync(RussianRouletteWorld.GameId, open: true, "the tests", "open", Ct);
        Assert.Null(await world.Store.OpenAsync(lease with { Epoch = lease.Epoch + 1 }, Ct));
        Assert.NotNull(await world.Store.OpenAsync(lease, Ct));
        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM game.russianroulette_round WHERE counter > 1"));
    }

    /// <summary>The next sid is the last + 1 (the client's "Đặt lại" needs it), and only once the last round is done and its end has come.</summary>
    [Fact]
    public async Task The_next_round_is_numbered_one_more_and_opens_only_once_the_last_is_settled_and_its_end_has_come()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await RussianRouletteWorld.CreateAsync(db, Ct);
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
    /// 🔴 The outcome, its source, the reels and the key are handed over by no read before the round is SETTLED — not while it takes bets,
    /// not once it is closed with its outcome written (the three seconds before 8006 tells it), not refunded; the draw never (contract §7).
    /// Settled, the reveal is what the row holds, and a round of the draw hashes back to what 8005 published.
    /// </summary>
    [Fact]
    public async Task No_read_hands_over_a_rounds_result_or_key_before_it_is_settled()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await RussianRouletteWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, Ct);
        await world.TakeAsync(round.Id, await world.Players.PlayerAsync(Funds, Ct), Ct, (Entries.Red, 1_000));

        async Task<IReadOnlyList<RussianRouletteRoundRecord?>> EveryReadAsync() =>
        [
            await world.Store.ReadRoundAsync(round.Id, Ct),
            await world.Store.ReadLatestRoundAsync(Ct),
            (await world.Store.ReadLatestRoundSeenAsync(Ct)).Round,
            (await world.Store.ReadStandingAsync(Ct)).Latest,
        ];

        Assert.All(await EveryReadAsync(), read => Assert.Null(read!.Reveal));
        var close = await world.CloseAsync(lease, round.Id, Ct);
        Assert.Equal(RussianRouletteRoundStatus.Closed, (await world.Store.ReadRoundAsync(round.Id, Ct))!.Status);
        Assert.All(await EveryReadAsync(), read => Assert.Null(read!.Reveal));
        Assert.Empty(await world.Store.ReadPaidRoundsAsync(10, Ct));

        await world.SettleAsync(lease, round.Id, Ct);
        var (drawn, key) = await world.CommitmentAsync(round.Id);
        var reads = await EveryReadAsync();

        Assert.All(reads, read => Assert.Equal(new RussianRouletteReveal(drawn, ResultSource.Drawn, close.Reels!, key), read!.Reveal));
        Assert.Equal(round.Md5, Commitment.HashOf(reads[0]!.Reveal!.ResultText(round.Counter)));
        var paid = Assert.Single(await world.Store.ReadPaidRoundsAsync(10, Ct));
        Assert.Equal((round.Id, round.Counter, drawn), (paid.Id, paid.Counter, paid.Outcome));
    }

    /// <summary>
    /// Without a lever the close shows the draw of the open and marks it so, writes the end the live chamber's show reaches, and spins three
    /// reels that never all agree (8006 jpr shows the pattern only on a pop — docs/THIET-KE-HU.md §2). Eight rounds: a close that drew the
    /// outcome again would miss the draw in 1 − (1/12)^8 of runs.
    /// </summary>
    [Fact]
    public async Task A_close_without_a_lever_shows_the_draw_marked_drawn_and_reels_that_never_agree()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await RussianRouletteWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);

        for (var i = 0; i < 8; i++)
        {
            var round = await world.OpenAsync(lease, Ct);
            Assert.False((await world.Store.CloseAsync(lease, round.Id, JackpotClose.Nothing, Ct)).Closed);
            var close = await world.CloseAsync(lease, round.Id, Ct);
            var (drawn, _) = await world.CommitmentAsync(round.Id);

            Assert.Equal((drawn, ResultSource.Drawn), (close.Outcome!, close.Source!.Value));
            Assert.False(close.Reels!.AllAgree);
            Assert.Null(close.Jackpot);
            Assert.Equal(
                $"{drawn.Starter}/{drawn.Winner}/{drawn.Chamber}/1/{{{string.Join(',', close.Reels.Values)}}}",
                await db.ScalarAsync<string>(
                    $"SELECT starter || '/' || winner || '/' || chamber || '/' || result_source || '/' || reels::text FROM game.russianroulette_round WHERE id = {round.Id}"));
            var closed = (await world.Store.ReadRoundAsync(round.Id, Ct))!;
            Assert.Equal(RoundSchedule.ShowsFor(drawn.Chamber, jackpot: false), closed.EndsAt!.Value - closed.SettlesAt);
            Assert.False((await world.Store.CloseAsync(lease, round.Id, JackpotClose.Nothing, Ct)).Closed);
            await world.SettleAsync(lease, round.Id, Ct);
            await world.PastEndAsync(round.Id, Ct);
        }
    }

    /// <summary>
    /// Red fires first and chamber 3 is live, so green is left standing. A: 10,000 on green → 20,000, and 5,000 on red → 0. B: 3,000 on
    /// chamber 3 → 18,000. C: 7,000 on chamber 5 → 0. Staked 25,000, paid 38,000: the house pays 13,000.
    /// </summary>
    [Fact]
    public async Task A_bet_on_the_gunman_left_standing_doubles_and_one_on_the_live_chamber_sextuples_and_the_round_balances()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await RussianRouletteWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, Ct);
        var a = await world.Players.PlayerAsync(Funds, Ct);
        var b = await world.Players.PlayerAsync(Funds, Ct);
        var c = await world.Players.PlayerAsync(Funds, Ct);
        await world.TakeAsync(round.Id, a, Ct, (Entries.Green, 10_000), (Entries.Red, 5_000));
        await world.TakeAsync(round.Id, b, Ct, (3, 3_000));
        await world.TakeAsync(round.Id, c, Ct, (5, 7_000));
        var house = await world.HouseCapitalAsync();

        await world.CloseAndSettleOnAsync(lease, round.Id, Entries.Red, 3, Ct);

        Assert.Equal(Funds - 15_000 + 20_000, await world.BalanceAsync(a.Main, Ct));
        Assert.Equal(Funds - 3_000 + 18_000, await world.BalanceAsync(b.Main, Ct));
        Assert.Equal(Funds - 7_000, await world.BalanceAsync(c.Main, Ct));
        Assert.Equal(house - 13_000, await world.HouseCapitalAsync());
        Assert.Equal(0, await world.EscrowAsync(round.Id, Ct));
        Assert.Equal((20_000L, 18_000L, 0L), (await world.ReturnedAsync(round.Id, a), await world.ReturnedAsync(round.Id, b), await world.ReturnedAsync(round.Id, c)));
        Assert.Equal(RussianRouletteRoundStatus.Settled, (await world.Store.ReadRoundAsync(round.Id, Ct))!.Status);
        var returns = await world.Store.ReadReturnsAsync(round.Id, Ct);
        Assert.Equal(new RussianRoulettePlayerReturn(20_000, 0), returns[a.Id]);
        Assert.Equal(new RussianRoulettePlayerReturn(18_000, 0), returns[b.Id]);
        Assert.Equal(new RussianRoulettePlayerReturn(0, 0), returns[c.Id]);
    }

    [Fact]
    public async Task A_losing_round_gives_every_stake_to_the_house_and_is_settled_once()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await RussianRouletteWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        await world.TakeAsync(round.Id, player, Ct, (3, 2_000));
        var house = await world.HouseCapitalAsync();

        // Green fires first and chamber 2 is live: green is left standing, and nobody is on green or on chamber 2.
        await world.CloseAndSettleOnAsync(lease, round.Id, Entries.Green, 2, Ct);

        // Sent again, the settlement meets its own key: "already applied", and nothing moves. A void of a settled round is no transition.
        Assert.True(await world.Store.SettleAsync(lease, round.Id, Ct));
        Assert.False(await world.Store.VoidAsync(lease, round.Id, Ct));
        Assert.Equal(Funds - 2_000, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(house + 2_000, await world.HouseCapitalAsync());
        Assert.Equal(0L, await world.ReturnedAsync(round.Id, player));
        Assert.Equal(1L, await db.ScalarAsync<long>(
            $"SELECT count(*) FROM ledger.transaction WHERE reference_kind = {LedgerReferenceKind.RussianRouletteRound} AND reference_id = {round.Id} AND kind = {(short)TransactionKind.Settle}"));
    }

    /// <summary>
    /// A request is taken or refused whole (contract §5): an 8002 whose one gate would pass its limit takes none of its gates; what a player
    /// holds on a gate across requests stays within 100,000,000; the answer says what the player holds on each of the eight gates after,
    /// green first, and what the whole table holds there.
    /// </summary>
    [Fact]
    public async Task A_request_is_taken_whole_or_refused_whole_and_a_gate_holds_at_most_its_limit()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await RussianRouletteWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, Ct);
        var player = await world.Players.PlayerAsync(300_000_000, Ct);
        var other = await world.Players.PlayerAsync(Funds, Ct);

        var first = await world.TakeAsync(round.Id, player, Ct, (Entries.Red, 99_000_000));
        var over = await world.Store.PlaceBetAsync(RussianRouletteWorld.Request(round.Id, player, (Entries.Red, 2_000_000), (3, 1_000)), Ct);
        var fits = await world.TakeAsync(round.Id, player, Ct, (3, 1_000), (Entries.Red, 1_000_000));
        await world.TakeAsync(round.Id, other, Ct, (3, 4_000));

        Assert.Equal([0, 99_000_000L, 0, 0, 0, 0, 0, 0], first.Holding!.Own);
        Assert.Equal((RussianRouletteBetVerdict.Refused, BetRefusal.OverLimit), (over.Verdict, over.Refusal!.Value));
        Assert.Equal([0, 100_000_000L, 0, 0, 1_000, 0, 0, 0], fits.Holding!.Own);
        Assert.Equal([0, 100_000_000L, 0, 0, 1_000, 0, 0, 0], fits.Holding.Table);
        Assert.Equal([0, 1, 0, 0, 1, 0, 0, 0], fits.Holding.Bettors);
        Assert.Equal([Entries.Red, 3], fits.Bets.Select(bet => bet.Entry));
        Assert.Equal(300_000_000 - 100_001_000, fits.Balance);
        Assert.Equal(300_000_000 - 100_001_000, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(100_005_000, await world.EscrowAsync(round.Id, Ct));
        Assert.Equal(100_001_000, await world.PositionAsync(round.Id, player));
        Assert.Equal([0, 100_000_000L, 0, 0, 1_000, 0, 0, 0], (await world.Store.ReadHoldingAsync(round.Id, player.Id, Ct)).Own);
        var table = await world.Store.ReadTableAsync(round.Id, Ct);
        Assert.Equal([0, 100_000_000L, 0, 0, 5_000, 0, 0, 0], table.Stakes);
        Assert.Equal([0, 1, 0, 0, 2, 0, 0, 0], table.PlayersOn);
        Assert.Equal(2, table.Players);
        Assert.Equal(100_005_000, table.Staked);
    }

    [Theory]
    [InlineData(499, -1, BetRefusal.BelowMinimum)]
    [InlineData(750, -1, BetRefusal.Malformed)]
    [InlineData(100_001_000, -1, BetRefusal.Malformed)]
    [InlineData(1_000, Entries.Green, BetRefusal.Malformed)]
    [InlineData(1_000, 0, BetRefusal.Malformed)]
    [InlineData(1_000, 7, BetRefusal.Malformed)]
    [InlineData(1_000, 12, BetRefusal.Malformed)]
    public async Task A_request_out_of_shape_is_refused_before_anything_is_read(long amount, int secondGate, BetRefusal refusal)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await RussianRouletteWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, Ct);
        var player = await world.Players.PlayerAsync(300_000_000, Ct);
        (int, long)[] stakes = secondGate < 0 ? [(Entries.Green, amount)] : [(Entries.Green, amount), (secondGate, 1_000)];

        var outcome = await world.Store.PlaceBetAsync(RussianRouletteWorld.Request(round.Id, player, stakes), Ct);

        Assert.Equal((RussianRouletteBetVerdict.Refused, refusal), (outcome.Verdict, outcome.Refusal!.Value));
        Assert.Null(await world.EscrowAsync(round.Id, Ct));
        Assert.Equal(300_000_000, await world.BalanceAsync(player.Main, Ct));
    }

    [Fact]
    public async Task A_request_is_taken_once_under_its_id_and_a_resend_moves_nothing()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await RussianRouletteWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        var request = RussianRouletteWorld.Request(round.Id, player, (3, 7_000), (Entries.Green, 2_000));

        var first = await world.Store.PlaceBetAsync(request, Ct);
        var again = await world.Store.PlaceBetAsync(request, Ct);

        Assert.Equal(RussianRouletteBetVerdict.Taken, first.Verdict);
        Assert.Equal(RussianRouletteBetVerdict.AlreadyTaken, again.Verdict);
        Assert.Equal([Entries.Green, 3], first.Bets.Select(bet => bet.Entry));
        Assert.Equal(first.Bets, again.Bets);
        Assert.Equal(Funds - 9_000, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(9_000, await world.EscrowAsync(round.Id, Ct));
        Assert.Equal(9_000, await world.PositionAsync(round.Id, player));

        // The same request id for other stakes: one key for two requests swallows one of them — refused loudly.
        await Assert.ThrowsAsync<IdempotencyConflictException>(
            () => world.Store.PlaceBetAsync(request with { Stakes = [new BetStake(3, 8_000), new BetStake(Entries.Green, 2_000)] }, Ct));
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
        var world = await RussianRouletteWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        var request = RussianRouletteWorld.Request(round.Id, player, (Entries.Red, 3_000));
        var first = await world.Store.PlaceBetAsync(request, Ct);
        await world.CloseAsync(lease, round.Id, Ct);

        var again = await world.Store.PlaceBetAgainAsync(request, Ct);
        var untaken = await world.Store.PlaceBetAgainAsync(request with { RequestId = Guid.NewGuid() }, Ct);
        var fresh = await world.Store.PlaceBetAsync(request with { RequestId = Guid.NewGuid() }, Ct);

        Assert.Equal((RussianRouletteBetVerdict.AlreadyTaken, first.Bets[0].Id), (again.Verdict, again.Bets[0].Id));
        Assert.Equal((RussianRouletteBetVerdict.Refused, BetRefusal.BettingClosed), (untaken.Verdict, untaken.Refusal!.Value));
        Assert.Equal((RussianRouletteBetVerdict.Refused, BetRefusal.BettingClosed), (fresh.Verdict, fresh.Refusal!.Value));
        Assert.Equal(Funds - 3_000, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(3_000, await world.EscrowAsync(round.Id, Ct));
        Assert.Equal(1L, await db.ScalarAsync<long>($"SELECT count(*) FROM game.russianroulette_bet WHERE round_id = {round.Id}"));
    }

    [Fact]
    public async Task A_request_the_balance_does_not_cover_or_from_a_login_not_the_players_is_refused_and_moves_nothing()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await RussianRouletteWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        var other = await world.Players.PlayerAsync(Funds, Ct);

        var poor = await world.Store.PlaceBetAsync(RussianRouletteWorld.Request(round.Id, player, (Entries.Green, 60_000), (Entries.Red, 50_000)), Ct);
        var stranger = await world.Store.PlaceBetAsync(RussianRouletteWorld.Request(round.Id, player, (Entries.Green, 1_000)) with { LoginId = other.LoginId }, Ct);

        Assert.Equal((RussianRouletteBetVerdict.Refused, BetRefusal.InsufficientFunds, Funds), (poor.Verdict, poor.Refusal!.Value, poor.Balance!.Value));
        Assert.Equal((RussianRouletteBetVerdict.Refused, BetRefusal.SessionEnded), (stranger.Verdict, stranger.Refusal!.Value));
        Assert.Equal(Funds, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(0, await world.EscrowAsync(round.Id, Ct));
        Assert.Equal(0L, await db.ScalarAsync<long>($"SELECT count(*) FROM game.russianroulette_bet WHERE round_id = {round.Id}"));
    }

    [Fact]
    public async Task A_frozen_round_refunds_every_stake_and_never_shows_a_result()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await RussianRouletteWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, Ct);
        var a = await world.Players.PlayerAsync(Funds, Ct);
        var b = await world.Players.PlayerAsync(Funds, Ct);
        await world.TakeAsync(round.Id, a, Ct, (Entries.Green, 4_000), (3, 1_000));
        await world.TakeAsync(round.Id, b, Ct, (Entries.Red, 2_000));

        Assert.True(await world.Store.FreezeForVoidAsync(lease, round.Id, Ct));
        var refused = await world.Store.PlaceBetAsync(RussianRouletteWorld.Request(round.Id, a, (Entries.Red, 1_000)), Ct);
        Assert.True(await world.Store.VoidAsync(lease, round.Id, Ct));
        Assert.True(await world.Store.VoidAsync(lease, round.Id, Ct));
        Assert.False(await world.Store.SettleAsync(lease, round.Id, Ct));

        Assert.Equal(BetRefusal.BettingClosed, refused.Refusal);
        Assert.Equal(Funds, await world.BalanceAsync(a.Main, Ct));
        Assert.Equal(Funds, await world.BalanceAsync(b.Main, Ct));
        Assert.Equal(0, await world.EscrowAsync(round.Id, Ct));
        Assert.Equal(1L, await db.ScalarAsync<long>(
            $"SELECT count(*) FROM ledger.transaction WHERE reference_kind = {LedgerReferenceKind.RussianRouletteRound} AND reference_id = {round.Id} AND kind = {(short)TransactionKind.VoidRefund}"));
        var voided = (await world.Store.ReadRoundAsync(round.Id, Ct))!;
        Assert.Equal(RussianRouletteRoundStatus.Voided, voided.Status);
        Assert.Null(voided.Reveal);
    }

    [Fact]
    public async Task A_round_whose_close_was_missed_is_refunded_never_closed_late()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await RussianRouletteWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        await world.TakeAsync(round.Id, player, Ct, (Entries.Red, 6_000));
        // The close time passes with nobody there; the next host takes the lease after it.
        await world.ShiftAsync(round.Id, RussianRouletteWorld.PastClose, Ct);
        await world.ExpireLeaseAsync(Ct);
        var next = await world.Store.TryAcquireLeaseAsync("host-b", Guid.NewGuid(), TimeSpan.FromMinutes(5), Ct);
        Assert.NotNull(next);

        Assert.False((await world.Store.CloseAsync(next, round.Id, JackpotClose.Nothing, Ct)).Closed);
        Assert.True(await world.Store.FreezeMissedCloseAsync(next, round.Id, Ct));
        Assert.True(await world.Store.VoidAsync(next, round.Id, Ct));

        Assert.Equal(Funds, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(RussianRouletteRoundStatus.Voided, (await world.Store.ReadRoundAsync(round.Id, Ct))!.Status);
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
        var world = await RussianRouletteWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        await world.TakeAsync(round.Id, player, Ct, (Entries.Green, 10_000));
        await world.CloseAsync(lease, round.Id, Ct);
        await world.LayAsync(round.Id, Entries.Green, 2, Ct);
        await world.ShiftAsync(round.Id, RussianRouletteWorld.PastSettle, Ct);

        await using (var connection = await db.Admin.OpenConnectionAsync(Ct))
        {
            await using var transaction = await connection.BeginTransactionAsync(Ct);
            await using (var replica = new NpgsqlCommand("SET LOCAL session_replication_role = replica", connection, transaction))
            {
                await replica.ExecuteNonQueryAsync(Ct);
            }

            await using (var bet = new NpgsqlCommand(
                $"""
                INSERT INTO game.russianroulette_bet (request_id, round_id, player_id, login_id, entry, amount)
                VALUES (gen_random_uuid(), {round.Id}, {player.Id}, {player.LoginId}, 3, 1000)
                """,
                connection,
                transaction))
            {
                Assert.Equal(1, await bet.ExecuteNonQueryAsync(Ct));
            }

            if (positionCountsIt)
            {
                await using var bump = new NpgsqlCommand($"UPDATE game.russianroulette_round_player SET stake = stake + 1000 WHERE round_id = {round.Id}", connection, transaction);
                Assert.Equal(1, await bump.ExecuteNonQueryAsync(Ct));
            }

            await transaction.CommitAsync(Ct);
        }

        await Assert.ThrowsAsync<RussianRouletteEscrowMismatchException>(() => world.Store.SettleAsync(lease, round.Id, Ct));
        Assert.Equal(90_000, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(10_000, await world.EscrowAsync(round.Id, Ct));
        Assert.Equal(RussianRouletteRoundStatus.Closed, (await world.Store.ReadRoundAsync(round.Id, Ct))!.Status);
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
        var world = await RussianRouletteWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, Ct);
        var players = new List<TestPlayer>();
        for (var i = 0; i < 3; i++)
        {
            players.Add(await world.Players.PlayerAsync(Funds * 10, Ct));
        }

        var left = await db.ScalarAsync<double>(
            $"SELECT extract(epoch FROM closes_at - clock_timestamp())::float8 FROM game.russianroulette_round WHERE id = {round.Id}");
        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(left) - TimeSpan.FromSeconds(1), Ct);

        var outcomes = new ConcurrentBag<(TestPlayer Player, RussianRouletteBetOutcome Outcome)>();
        var closed = false;
        async Task BetAsync(TestPlayer player)
        {
            var gate = Entries.All[players.IndexOf(player)];
            while (!Volatile.Read(ref closed))
            {
                outcomes.Add((player, await world.Store.PlaceBetAsync(RussianRouletteWorld.Request(round.Id, player, (gate, 1_000)), Ct)));
            }

            // One more once the close is in: it can only be refused.
            outcomes.Add((player, await world.Store.PlaceBetAsync(RussianRouletteWorld.Request(round.Id, player, (gate, 1_000)), Ct)));
        }

        async Task CloseAsync()
        {
            // Whatever the close does, the bettors are told to stop: a close that threw would otherwise leave them betting for ever.
            try
            {
                while (!(await world.Store.CloseAsync(lease, round.Id, JackpotClose.Nothing, Ct)).Closed)
                {
                    await Task.Delay(10, Ct);
                }
            }
            finally
            {
                Volatile.Write(ref closed, true);
            }
        }

        await Task.WhenAll(players.Select(BetAsync).Append(CloseAsync()).ToList());

        var taken = outcomes.Where(o => o.Outcome.Verdict == RussianRouletteBetVerdict.Taken).ToList();
        var refused = outcomes.Where(o => o.Outcome.Verdict == RussianRouletteBetVerdict.Refused).ToList();
        Assert.NotEmpty(taken);
        Assert.NotEmpty(refused);
        Assert.Equal(outcomes.Count, taken.Count + refused.Count);
        Assert.All(refused, o => Assert.Equal(BetRefusal.BettingClosed, o.Outcome.Refusal));
        Assert.Equal(taken.Count * 1_000L, await world.EscrowAsync(round.Id, Ct));
        Assert.Equal(0L, await db.ScalarAsync<long>(
            $"SELECT count(*) FROM game.russianroulette_bet AS b JOIN game.russianroulette_round AS r ON r.id = b.round_id WHERE r.id = {round.Id} AND b.placed_at > r.closed_at"));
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
    // The levers (docs/THIET-KE-ADMIN-CAN-THIEP.md; contract §7, §8.3): each marks the round with where its outcome came from
    // ---------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// The set result lays its outcome over the draw, marks the round "admin set", is paid on and is used once. Set to a chamber other than
    /// the draw's, the round's string no longer hashes to what 8005 published — which is why it is marked. 1,000 on the set chamber, 2,000
    /// on the draw's chamber and 4,000 on the gunman the set outcome drops: the settlement pays the outcome shown, 6,000, and no more.
    /// </summary>
    [Fact]
    public async Task A_set_result_lays_its_outcome_over_the_draw_marks_the_round_is_paid_on_and_is_used_once()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await RussianRouletteWorld.CreateAsync(db, Ct, RussianRouletteWorld.SignUpClosed);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, Ct);
        var (drawn, _) = await world.CommitmentAsync(round.Id);
        var set = Outcome.Of(drawn.Starter, (drawn.Chamber % Entries.Chambers) + 1);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        await world.TakeAsync(round.Id, player, Ct, (set.Chamber, 1_000), (drawn.Chamber, 2_000), (set.Loser, 4_000));
        var pending = await world.SetResultAsync(set.Starter, set.Chamber);

        var close = await world.CloseAsync(lease, round.Id, Ct);

        Assert.Equal((set, ResultSource.AdminSet), (close.Outcome!, close.Source!.Value));
        Assert.False(close.Reels!.AllAgree);
        Assert.Equal($"2/{round.Id}", await db.ScalarAsync<string>($"SELECT status || '/' || applied_round_id FROM game.russianroulette_result_override WHERE id = {pending}"));
        await world.SettleAsync(lease, round.Id, Ct);
        Assert.Equal(Funds - 7_000 + 6_000, await world.BalanceAsync(player.Main, Ct));
        var reveal = (await world.Store.ReadRoundAsync(round.Id, Ct))!.Reveal!;
        Assert.Equal((set, ResultSource.AdminSet), (reveal.Outcome, reveal.Source));
        Assert.NotEqual(round.Md5, Commitment.HashOf(reveal.ResultText(round.Counter)));

        await world.PastEndAsync(round.Id, Ct);
        var next = await world.OpenAsync(lease, Ct);
        Assert.Equal(ResultSource.Drawn, (await world.CloseAsync(lease, next.Id, Ct)).Source);
    }

    [Fact]
    public async Task A_set_result_waits_while_public_sign_up_is_open()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await RussianRouletteWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var set = await world.SetResultAsync(Entries.Red, 2);
        var round = await world.OpenAsync(lease, Ct);

        var close = await world.CloseAsync(lease, round.Id, Ct);

        Assert.Equal(ResultSource.Drawn, close.Source);
        Assert.Equal(1, await db.ScalarAsync<short>($"SELECT status FROM game.russianroulette_result_override WHERE id = {set}"));
    }

    /// <summary>
    /// Auto-lose at full strength lays an outcome the house keeps the most on, marked so. On the table: 1,000 on green, 100,000 on red, and
    /// 6,000 · 5,000 · 4,000 · 3,000 · 2,000 · 1,000 on the chambers 1..6. Green left standing costs 2,000 and red 200,000; the live chamber
    /// costs six times its own stake, least on chamber 6 (6,000). So green stands and chamber 6 is live — 8,000, and green fires first,
    /// since an even chamber leaves the starter standing — worked out here by hand, with no other outcome as cheap. A fair close would miss
    /// it in 11/12 of rounds; four rounds.
    /// </summary>
    [Fact]
    public async Task Auto_lose_at_full_strength_lays_the_outcome_the_house_keeps_the_most_on_and_marks_it()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await RussianRouletteWorld.CreateAsync(db, Ct, RussianRouletteWorld.SignUpClosed);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        await world.ArmAutoLoseAsync(100, Ct);
        var player = await world.Players.PlayerAsync(10_000_000, Ct);

        for (var i = 0; i < 4; i++)
        {
            var round = await world.OpenAsync(lease, Ct);
            await world.TakeAsync(
                round.Id,
                player,
                Ct,
                (Entries.Green, 1_000),
                (Entries.Red, 100_000),
                (1, 6_000),
                (2, 5_000),
                (3, 4_000),
                (4, 3_000),
                (5, 2_000),
                (6, 1_000));

            var close = await world.CloseAsync(lease, round.Id, Ct);

            Assert.Equal((Outcome.Of(Entries.Green, 6), ResultSource.AutoLose), (close.Outcome!, close.Source!.Value));
            Assert.False(close.Reels!.AllAgree);
            var balance = await world.BalanceAsync(player.Main, Ct);
            await world.SettleAsync(lease, round.Id, Ct);
            Assert.Equal(balance + 8_000, await world.BalanceAsync(player.Main, Ct));
            await world.PastEndAsync(round.Id, Ct);
        }
    }

    [Fact]
    public async Task Auto_lose_off_or_with_no_bet_keeps_the_draw()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await RussianRouletteWorld.CreateAsync(db, Ct, RussianRouletteWorld.SignUpClosed);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        await world.ArmAutoLoseAsync(100, Ct);
        var empty = await world.OpenAsync(lease, Ct);
        var emptyClose = await world.CloseAsync(lease, empty.Id, Ct);
        Assert.Equal(((await world.CommitmentAsync(empty.Id)).Drawn, ResultSource.Drawn), (emptyClose.Outcome!, emptyClose.Source!.Value));
        await world.SettleAsync(lease, empty.Id, Ct);
        await world.PastEndAsync(empty.Id, Ct);

        await world.ArmAutoLoseAsync(0, Ct);
        var round = await world.OpenAsync(lease, Ct);
        await world.TakeAsync(round.Id, await world.Players.PlayerAsync(Funds, Ct), Ct, (Entries.Green, 1_000));

        var close = await world.CloseAsync(lease, round.Id, Ct);
        Assert.Equal(((await world.CommitmentAsync(round.Id)).Drawn, ResultSource.Drawn), (close.Outcome!, close.Source!.Value));
    }

    [Fact]
    public async Task Levers_that_cannot_be_read_close_the_round_on_its_draw_and_say_so()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await RussianRouletteWorld.CreateAsync(db, Ct, RussianRouletteWorld.SignUpClosed);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        await world.ArmAutoLoseAsync(100, Ct);
        var round = await world.OpenAsync(lease, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        await world.TakeAsync(round.Id, player, Ct, (Entries.Green, 10_000));
        await using (var revoke = db.Admin.CreateCommand("REVOKE SELECT ON game.result_control FROM platform_app"))
        {
            await revoke.ExecuteNonQueryAsync(Ct);
        }

        var logger = new RecordingLogger<RussianRouletteRoundStore>();
        var store = new RussianRouletteRoundStore(db.App, db.Ledger, TimeProvider.System, RussianRouletteWorld.SignUpClosed, logger);
        await world.ShiftAsync(round.Id, RussianRouletteWorld.PastClose, Ct);
        var close = await store.CloseAsync(lease, round.Id, JackpotClose.Nothing, Ct);

        Assert.True(close.Closed);
        Assert.Equal(((await world.CommitmentAsync(round.Id)).Drawn, ResultSource.Drawn), (close.Outcome!, close.Source!.Value));
        var line = Assert.Single(logger.Records);
        Assert.Equal(LogLevel.Warning, line.Level);
        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, Assert.IsType<PostgresException>(line.Exception).SqlState);
        Assert.Contains($"round {round.Id}: the database refused a lever ({PostgresErrorCodes.InsufficientPrivilege})", line.Message, StringComparison.Ordinal);
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // The jackpot (docs/THIET-KE-HU.md, model A version 2; contract §8.4) — with its switch ON, and never on its own
    // ---------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// A pops on chamber 3 over A (30,000) and B (10,000) there and C (20,000) on chamber 1. The pool at the close: 50,000,000 + 1 % of
    /// 60,000 = 50,000,600, shared 3 : 1 — 37,500,450 and 12,500,150 —, then back to its seed. Chamber 3 goes live, who fires first stays
    /// as drawn, the three reels show that outcome's own picture, and the round is marked popped; A gets back 30,000 × 6 = 180,000, B
    /// 60,000, C nothing, and the shares apart, in a transfer of their own paid before the settlement. The show is the popped chamber 3's,
    /// 43 s after the result (contract §4).
    /// </summary>
    [Fact]
    public async Task A_pop_lays_its_chamber_and_its_own_picture_shares_the_pool_by_the_stakes_there_and_pays_the_shares_before_the_settlement()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await RussianRouletteWorld.CreateAsync(db, Ct, RussianRouletteWorld.JackpotOn);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, Ct);
        var (drawn, _) = await world.CommitmentAsync(round.Id);
        var popped = Outcome.Of(drawn.Starter, 3);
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
        Assert.Equal((popped, ResultSource.Jackpot), (close.Outcome!, close.Source!.Value));
        Assert.Equal(JackpotReels.Pop(popped), close.Reels);
        Assert.Equal(50_000_600, close.Jackpot!.Amount);
        var closed = (await world.Store.ReadRoundAsync(round.Id, Ct))!;
        Assert.Equal(TimeSpan.FromSeconds(43), closed.EndsAt!.Value - closed.SettlesAt);
        Assert.Equal(50_000_000, await world.PoolAsync());
        Assert.Equal(
            $"{a.Id}:30000:37500450:true,{b.Id}:10000:12500150:true",
            await db.ScalarAsync<string>($"SELECT string_agg(player_id || ':' || stake || ':' || won || ':' || wallet, ',' ORDER BY won DESC) FROM game.jackpot_share WHERE pop_id = {close.Jackpot.Id}"));
        // 🔴 Its returns read before the settlement, the shares already written: every bettor, and nothing yet for any (contract §7).
        var early = await world.Store.ReadReturnsAsync(round.Id, Ct);
        Assert.Equal(new[] { a.Id, b.Id, c.Id }.Order(), early.Keys.Order());
        Assert.All(early.Values, nothing => Assert.Equal(new RussianRoulettePlayerReturn(0, 0), nothing));

        await world.SettleAsync(lease, round.Id, Ct);

        Assert.Equal(Funds - 30_000 + 180_000 + 37_500_450, await world.BalanceAsync(a.Main, Ct));
        Assert.Equal(Funds - 10_000 + 60_000 + 12_500_150, await world.BalanceAsync(b.Main, Ct));
        Assert.Equal(Funds - 20_000, await world.BalanceAsync(c.Main, Ct));
        var returns = await world.Store.ReadReturnsAsync(round.Id, Ct);
        Assert.Equal(new RussianRoulettePlayerReturn(180_000, 37_500_450), returns[a.Id]);
        Assert.Equal(new RussianRoulettePlayerReturn(60_000, 12_500_150), returns[b.Id]);
        Assert.Equal(new RussianRoulettePlayerReturn(0, 0), returns[c.Id]);
        var reveal = (await world.Store.ReadRoundAsync(round.Id, Ct))!.Reveal!;
        Assert.Equal((popped, ResultSource.Jackpot, JackpotReels.Pop(popped)), (reveal.Outcome, reveal.Source, reveal.Reels));
        Assert.Equal(1L, await db.ScalarAsync<long>(
            $"SELECT count(*) FROM ledger.transaction WHERE reference_kind = {LedgerReferenceKind.JackpotPop} AND reference_id = {close.Jackpot.Id}"));
        Assert.True(await db.ScalarAsync<bool>(
            $"""
            SELECT (SELECT t.id FROM ledger.transaction AS t WHERE t.reference_kind = {LedgerReferenceKind.JackpotPop} AND t.reference_id = {close.Jackpot.Id})
                 < (SELECT t.id FROM ledger.transaction AS t WHERE t.reference_kind = {LedgerReferenceKind.RussianRouletteRound} AND t.reference_id = {round.Id} AND t.kind = {(short)TransactionKind.Settle})
            """));
    }

    /// <summary>The set result comes first (contract §8.3): a pop asked of a round a result was then set for is cancelled at its close.</summary>
    [Fact]
    public async Task A_result_set_after_the_ask_wins_and_the_ask_is_cancelled_at_the_close()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await RussianRouletteWorld.CreateAsync(db, Ct, RussianRouletteWorld.JackpotOn);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        await world.TakeAsync(round.Id, player, Ct, (2, 10_000));
        Assert.True((await world.AskAsync(2, Ct)).Stands);
        await world.SetResultAsync(Entries.Red, 2);

        var close = await world.CloseAsync(lease, round.Id, Ct);

        Assert.Equal((Outcome.Of(Entries.Red, 2), ResultSource.AdminSet), (close.Outcome!, close.Source!.Value));
        Assert.False(close.Reels!.AllAgree);
        Assert.Equal(JackpotPopStatus.Cancelled, close.Jackpot!.Status);
        Assert.Equal(JackpotStore.Reasons.ForcedAtClose(round.Counter), close.Jackpot.Reason);
        Assert.Equal(50_000_100, await world.PoolAsync());

        // Asked while a set result waits, a pop is cancelled at once.
        await world.SettleAsync(lease, round.Id, Ct);
        await world.PastEndAsync(round.Id, Ct);
        await world.OpenAsync(lease, Ct);
        await world.SetResultAsync(Entries.Green, 1);
        var refused = await world.AskAsync(2, Ct);
        Assert.Equal(JackpotPopStatus.Cancelled, refused.Pop!.Status);
    }

    [Fact]
    public async Task A_pop_with_nobody_on_its_chamber_is_cancelled_and_the_round_shows_its_draw()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await RussianRouletteWorld.CreateAsync(db, Ct, RussianRouletteWorld.JackpotOn);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, Ct);
        await world.TakeAsync(round.Id, await world.Players.PlayerAsync(Funds, Ct), Ct, (1, 10_000));
        Assert.True((await world.AskAsync(3, Ct)).Stands);

        var close = await world.CloseAsync(lease, round.Id, Ct);

        Assert.False(close.Popped);
        Assert.Equal(JackpotStore.Reasons.NobodyOnTheGate(round.Counter), close.Jackpot!.Reason);
        Assert.Equal(((await world.CommitmentAsync(round.Id)).Drawn, ResultSource.Drawn), (close.Outcome!, close.Source!.Value));
        Assert.False(close.Reels!.AllAgree);
        Assert.Equal(50_000_100, await world.PoolAsync());
    }

    /// <summary>The jackpot off (its key unset — docs/THIET-KE-HU.md §11): no round feeds the pool, no close decides an ask.</summary>
    [Fact]
    public async Task With_the_jackpot_off_the_pool_never_grows_and_an_ask_waits()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await RussianRouletteWorld.CreateAsync(db, Ct, RussianRouletteWorld.SignUpClosed);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, Ct);
        await world.TakeAsync(round.Id, await world.Players.PlayerAsync(Funds, Ct), Ct, (2, 10_000));
        var ask = await world.AskAsync(2, Ct);

        var close = await world.CloseAsync(lease, round.Id, Ct);

        Assert.Null(close.Jackpot);
        Assert.False(close.Reels!.AllAgree);
        Assert.Equal(50_000_000, await world.PoolAsync());
        Assert.Equal(1, await db.ScalarAsync<short>($"SELECT status FROM game.jackpot_pop WHERE id = {ask.Pop!.Id}"));
    }

    /// <summary>
    /// A pop's gate is a CHAMBER, 1 to 6: 0, the two gunmen's gates and 7 are refused with the reason, as is a round no longer taking bets.
    /// </summary>
    [Fact]
    public async Task The_asker_takes_a_chamber_of_the_six_and_only_the_round_taking_bets()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await RussianRouletteWorld.CreateAsync(db, Ct, RussianRouletteWorld.JackpotOn);
        var lease = await world.LeaseAsync(cancellationToken: Ct);

        Assert.Null((await world.AskAsync(1, Ct)).Pop);
        var round = await world.OpenAsync(lease, Ct);
        Assert.Equal("Cò Quay Nga chỉ nổ hũ ở cửa viên đạn 1 đến 6.", (await world.AskAsync(0, Ct)).Refusal);
        Assert.Null((await world.AskAsync(Entries.Green, Ct)).Pop);
        Assert.Null((await world.AskAsync(Entries.Red, Ct)).Pop);
        Assert.Null((await world.AskAsync(7, Ct)).Pop);
        Assert.Null((await world.AskAsync(-1, Ct)).Pop);
        Assert.Equal(7, new RussianRouletteJackpotAsker(db.App).Gates(RussianRouletteWorld.GameId));
        Assert.Equal(0, new RussianRouletteJackpotAsker(db.App).Gates(601));
        Assert.True((await world.AskAsync(6, Ct)).Stands);
        Assert.False((await world.AskAsync(2, Ct)).Stands);
        await world.ShiftAsync(round.Id, RussianRouletteWorld.PastClose, Ct);
        Assert.Null((await world.AskAsync(1, Ct)).Pop);
    }
}
