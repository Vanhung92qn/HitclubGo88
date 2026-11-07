using Games.CoUp;
using Platform.Core.Ledger;
using Platform.Infrastructure.Games.CoUp;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.TaiXiu;

namespace Platform.Ledger.Tests.CoUp;

/// <summary>Cờ Úp's store on PostgreSQL: the money path (docs/THIET-KE-CO-UP.md §7) and the tables' phases (§8).</summary>
public sealed class CoUpStoreTests(PostgresFixture fixture)
{
    private const long Held = 10 * CoUpWorld.Stake;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Two_players_picking_a_group_sit_at_one_table_and_a_third_opens_another()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CoUpWorld.CreateAsync(db, Ct);
        var a = await world.Players.PlayerAsync(CoUpWorld.Funds, Ct);
        var b = await world.Players.PlayerAsync(CoUpWorld.Funds, Ct);
        var c = await world.Players.PlayerAsync(CoUpWorld.Funds, Ct);

        var first = await world.Store.SitInGroupAsync(a.Id, CoUpWorld.Group, Ct);
        Assert.Equal(1, (await world.Store.ReadGroupsAsync(Ct)).Single(g => g.Group == CoUpWorld.Group).Waiting);
        var second = await world.Store.SitInGroupAsync(b.Id, CoUpWorld.Group, Ct);
        var third = await world.Store.SitInGroupAsync(c.Id, CoUpWorld.Group, Ct);

        Assert.Equal(first.TableId, second.TableId);
        Assert.NotEqual(first.TableId, third.TableId);
        Assert.Equal(first.TableId, (await world.Store.SitInGroupAsync(a.Id, CoUpWorld.Group, Ct)).TableId);

        // Both auto-ready (the client's default): the pair confirms at once.
        Assert.Equal((short)CoUpPhase.Confirming, await world.PhaseAsync(first.TableId!.Value));
        var groups = (await world.Store.ReadGroupsAsync(Ct)).Single(g => g.Group == CoUpWorld.Group);
        Assert.Equal((1, 3), (groups.Waiting, groups.Players));
    }

    [Fact]
    public async Task A_wallet_short_of_ten_stakes_or_a_closed_switch_is_refused_and_nothing_is_written()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CoUpWorld.CreateAsync(db, Ct);
        var poor = await world.Players.PlayerAsync(Held - 1, Ct);
        Assert.Equal(CoUpRefusal.NoMoney, (await world.Store.SitInGroupAsync(poor.Id, CoUpWorld.Group, Ct)).Refusal);
        Assert.Equal(CoUpRefusal.NoMoney, (await world.Store.CreatePrivateAsync(poor.Id, CoUpWorld.Group, Ct)).Refusal);
        Assert.Equal(CoUpRefusal.BadRequest, (await world.Store.SitInGroupAsync(poor.Id, new CoUpGroup(3_000, 5), Ct)).Refusal);

        await new Platform.Infrastructure.Games.GameSwitchStore(db.App).SetAsync(CoUpWorld.GameId, open: false, "the tests", "closed", Ct);
        var rich = await world.Players.PlayerAsync(CoUpWorld.Funds, Ct);
        Assert.Equal(CoUpRefusal.SwitchClosed, (await world.Store.SitInGroupAsync(rich.Id, CoUpWorld.Group, Ct)).Refusal);
        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM game.coup_table"));
    }

    [Fact]
    public async Task Opening_a_round_holds_ten_stakes_of_each_in_its_escrow_in_one_transaction()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CoUpWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(Ct);
        var (table, first, second) = await world.PairedAsync(cancellationToken: Ct);

        Assert.Equal(CoUpStart.Started, await world.Store.StartRoundAsync(lease, table, Ct));
        Assert.Equal(CoUpStart.NotDue, await world.Store.StartRoundAsync(lease, table, Ct));

        var round = await db.ScalarAsync<long>($"SELECT id FROM game.coup_round WHERE table_id = {table}");
        Assert.Equal(2 * Held, await world.EscrowAsync(round, Ct));
        Assert.Equal(CoUpWorld.Funds - Held, await world.BalanceAsync(first, Ct));
        Assert.Equal(CoUpWorld.Funds - Held, await world.BalanceAsync(second, Ct));
        Assert.Equal((short)CoUpPhase.Preparing, await world.PhaseAsync(table));
        Assert.Equal(30, (await db.ScalarAsync<string>($"SELECT arrangement FROM game.coup_round WHERE id = {round}")).Length);
        Assert.Equal(1L, await db.ScalarAsync<long>($"SELECT count(*) FROM ledger.transaction WHERE idempotency_key = 'coup:start:{round}'"));

        // Moves wait for the preparing phase: the round's first turn starts after it.
        Assert.Equal(CoUpRefusal.WrongPhase, (await world.Store.PlayAsync(first.Id, CoUpWorld.M("h2", "e2"), CoUpWorld.Command(), Ct)).Refusal);
        await world.ShiftAsync(table, CoUpTiming.Prepare + TimeSpan.FromSeconds(1), Ct);
        Assert.True(await world.Store.AdvanceAsync(lease, table, Ct));
        Assert.Equal((short)CoUpPhase.Playing, await world.PhaseAsync(table));
    }

    [Fact]
    public async Task A_round_that_cannot_hold_both_wallets_takes_nothing_and_sends_the_short_player_away()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CoUpWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(Ct);
        var (table, first, second) = await world.PairedAsync(Held, Ct);

        // The second spends a coin elsewhere between sitting and the round.
        var house = await db.Ledger.EnsureAccountAsync(AccountKind.HouseCapital, null, Ct);
        await db.Ledger.PostAsync(
            LedgerCommand.Create(IdempotencyKey.From("test:spend"), TransactionKind.Transfer, [new Posting(second.Main, -1), new Posting(house, 1)]),
            Ct);

        Assert.Equal(CoUpStart.ShortOfMoney, await world.Store.StartRoundAsync(lease, table, Ct));
        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM game.coup_round"));
        Assert.Equal(Held, await world.BalanceAsync(first, Ct));
        Assert.Equal(Held - 1, await world.BalanceAsync(second, Ct));
        Assert.Equal(CoUpLeave.NoMoneyToStart, await world.LeftAsync(second));
        Assert.Equal((short)CoUpPhase.Waiting, await world.PhaseAsync(table));
        Assert.Null(await world.LeftAsync(first));
    }

    [Fact]
    public async Task A_recorded_checkmate_played_through_the_store_ends_and_pays_as_the_rules_say()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CoUpWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(Ct);
        var game = RecordedGame.Find(r => r.End!.Reason == EndReason.Checkmate);
        var (table, round, red, black) = await world.PlayingAsync(lease, cancellationToken: Ct);

        await world.PlayAsync(red, black, game.Moves, Ct);

        var expected = CoUpPayout.Of(CoUpWorld.Stake, game.End, game.Round.Captures, game.Round.Board);
        Assert.Equal((short)CoUpRoundStatus.Ended, await world.StatusAsync(round));
        Assert.Equal((short)EndReason.Checkmate, await db.ScalarAsync<short>($"SELECT reason FROM game.coup_round WHERE id = {round}"));
        Assert.Equal(expected.Amount, await db.ScalarAsync<long>($"SELECT amount FROM game.coup_round WHERE id = {round}"));
        Assert.Equal(expected.Check!.Describe(), await db.ScalarAsync<string>($"SELECT check_detail FROM game.coup_round WHERE id = {round}"));
        Assert.Equal(game.Moves.Count, await db.ScalarAsync<int>($"SELECT ply FROM game.coup_round WHERE id = {round}"));

        Assert.True(await world.Store.SettleAsync(lease, round, Ct));
        Assert.Equal(0L, await world.EscrowAsync(round, Ct));
        Assert.Equal(CoUpWorld.Funds + expected.Net(Side.Red), await world.BalanceAsync(red, Ct));
        Assert.Equal(CoUpWorld.Funds + expected.Net(Side.Black), await world.BalanceAsync(black, Ct));
        Assert.Equal(expected.Rake, await world.HouseRakeAsync());
        Assert.Equal((short)CoUpPhase.Result, await world.PhaseAsync(table));
        var loser = game.End.Winner == Side.Red ? black : red;
        Assert.Equal(loser.Id, await db.ScalarAsync<long>($"SELECT next_red FROM game.coup_table WHERE id = {table}"));
    }

    [Fact]
    public async Task A_recorded_sixty_move_draw_ends_drawn_and_moves_only_the_capture_money()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CoUpWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(Ct);
        var game = RecordedGame.Find(r => r.End!.Reason == EndReason.NoCaptureDraw && r.Captures.Count > 0, maxPlies: 300);
        var (_, round, red, black) = await world.PlayingAsync(lease, cancellationToken: Ct);

        await world.PlayAsync(red, black, game.Moves, Ct);
        Assert.Equal((short)EndReason.NoCaptureDraw, await db.ScalarAsync<short>($"SELECT reason FROM game.coup_round WHERE id = {round}"));
        Assert.True(await world.Store.SettleAsync(lease, round, Ct));

        var expected = CoUpPayout.Of(CoUpWorld.Stake, game.End, game.Round.Captures, game.Round.Board);
        Assert.Equal(CoUpWorld.Funds + expected.Net(Side.Red), await world.BalanceAsync(red, Ct));
        Assert.Equal(CoUpWorld.Funds + expected.Net(Side.Black), await world.BalanceAsync(black, Ct));
        Assert.InRange(expected.Amount, 0, 4 * CoUpWorld.Stake);
    }

    [Fact]
    public async Task Moves_out_of_turn_illegal_or_after_the_clock_ran_out_are_refused_and_a_resent_command_plays_once()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CoUpWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(Ct);
        var (table, round, red, black) = await world.PlayingAsync(lease, cancellationToken: Ct);

        Assert.Equal(CoUpRefusal.NotYourTurn, (await world.Store.PlayAsync(black.Id, CoUpWorld.M("h7", "e7"), CoUpWorld.Command(), Ct)).Refusal);
        Assert.Equal(CoUpRefusal.Illegal, (await world.Store.PlayAsync(red.Id, CoUpWorld.M("f0", "g1"), CoUpWorld.Command(), Ct)).Refusal);

        var command = CoUpWorld.Command();
        var played = await world.Store.PlayAsync(red.Id, CoUpWorld.M("h2", "e2"), command, Ct);
        var again = await world.Store.PlayAsync(red.Id, CoUpWorld.M("h2", "e2"), command, Ct);
        Assert.Equal(played.Move, again.Move);
        Assert.Equal(1, await db.ScalarAsync<int>($"SELECT ply FROM game.coup_round WHERE id = {round}"));
        Assert.Equal(PieceKind.Cannon, played.Move!.Kind);
        Assert.True(played.Move.Flipped);

        // Black's bank (300 s) runs out 165 s into its turn (30 s, then twice as fast).
        await world.ShiftAsync(table, TimeSpan.FromSeconds(166), Ct);
        Assert.Equal(CoUpRefusal.TimedOut, (await world.Store.PlayAsync(black.Id, CoUpWorld.M("h7", "e7"), CoUpWorld.Command(), Ct)).Refusal);
        Assert.Equal(1, await db.ScalarAsync<int>($"SELECT ply FROM game.coup_round WHERE id = {round}"));
    }

    /// <summary>
    /// The bank of the side to move runs from the round's first turn: past the preparing phase, the driver late to move the table on, a
    /// move plays and moves it on itself — refused meanwhile, a player would lose time it could not use (review 2026-11-07, L1).
    /// </summary>
    [Fact]
    public async Task A_move_after_the_preparing_phase_plays_even_when_the_driver_is_late()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CoUpWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(Ct);
        var (table, _, _) = await world.PairedAsync(cancellationToken: Ct);
        Assert.Equal(CoUpStart.Started, await world.Store.StartRoundAsync(lease, table, Ct));
        var red = await db.ScalarAsync<long>($"SELECT red_player FROM game.coup_round WHERE table_id = {table}");

        Assert.Equal(CoUpRefusal.WrongPhase, (await world.Store.PlayAsync(red, CoUpWorld.M("h2", "e2"), CoUpWorld.Command(), Ct)).Refusal);
        await world.ShiftAsync(table, CoUpTiming.Prepare + TimeSpan.FromSeconds(1), Ct);
        Assert.Equal((short)CoUpPhase.Preparing, await world.PhaseAsync(table));

        Assert.True((await world.Store.PlayAsync(red, CoUpWorld.M("h2", "e2"), CoUpWorld.Command(), Ct)).Done);
        Assert.Equal((short)CoUpPhase.Playing, await world.PhaseAsync(table));
        Assert.Equal(1, await db.ScalarAsync<int>($"SELECT ply FROM game.coup_round WHERE table_id = {table}"));
    }

    [Fact]
    public async Task The_driver_ends_a_round_whose_clock_ran_out_and_a_move_that_came_first_wins_the_race()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CoUpWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(Ct);
        var (table, round, red, black) = await world.PlayingAsync(lease, cancellationToken: Ct);

        // In time: the move wins, the timeout finds nothing to do.
        Assert.True((await world.Store.PlayAsync(red.Id, CoUpWorld.M("h2", "e2"), CoUpWorld.Command(), Ct)).Done);
        Assert.False(await world.Store.TimeOutAsync(lease, table, Ct));

        // Out of time: the timeout ends the round for Red, Black's bank emptied.
        await world.ShiftAsync(table, TimeSpan.FromSeconds(166), Ct);
        Assert.True(await world.Store.TimeOutAsync(lease, table, Ct));
        Assert.False(await world.Store.TimeOutAsync(lease, table, Ct));
        Assert.Equal((short)EndReason.Timeout, await db.ScalarAsync<short>($"SELECT reason FROM game.coup_round WHERE id = {round}"));
        Assert.Equal((short)Side.Red, await db.ScalarAsync<short>($"SELECT winner FROM game.coup_round WHERE id = {round}"));
        Assert.Equal(0L, await db.ScalarAsync<long>($"SELECT black_bank_ms FROM game.coup_round WHERE id = {round}"));
        Assert.Equal(10 * CoUpWorld.Stake, await db.ScalarAsync<long>($"SELECT amount FROM game.coup_round WHERE id = {round}"));
        Assert.Equal(CoUpRefusal.WrongPhase, (await world.Store.PlayAsync(black.Id, CoUpWorld.M("h7", "e7"), CoUpWorld.Command(), Ct)).Refusal);
    }

    [Fact]
    public async Task Resigning_pays_ten_stakes_less_the_rake_and_two_settlements_at_once_pay_once()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CoUpWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(Ct);
        var (_, round, red, black) = await world.PlayingAsync(lease, cancellationToken: Ct);

        // A round still played is not settled: nothing written, its key not used.
        Assert.False(await world.Store.SettleAsync(lease, round, Ct));
        Assert.Equal(2 * Held, await world.EscrowAsync(round, Ct));

        Assert.True((await world.Store.ResignAsync(red.Id, Ct)).Done);
        Assert.Equal(CoUpRefusal.WrongPhase, (await world.Store.ResignAsync(black.Id, Ct)).Refusal);

        // Two at once and one more after: the same key, one transaction; the ones that did not apply it are answered with it.
        await Task.WhenAll(world.Store.SettleAsync(lease, round, Ct), world.Store.SettleAsync(lease, round, Ct));
        await world.Store.SettleAsync(lease, round, Ct);

        Assert.Equal(CoUpWorld.Funds - Held, await world.BalanceAsync(red, Ct));
        Assert.Equal(CoUpWorld.Funds + Held - (Held * 2 / 100), await world.BalanceAsync(black, Ct));
        Assert.Equal(Held * 2 / 100, await world.HouseRakeAsync());
        Assert.Equal(0L, await world.EscrowAsync(round, Ct));
        Assert.Equal(1L, await db.ScalarAsync<long>($"SELECT count(*) FROM ledger.transaction WHERE idempotency_key = 'coup:settle:{round}'"));
    }

    [Fact]
    public async Task A_draw_offer_needs_five_losses_and_accepting_it_draws_the_round_on_the_capture_money()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CoUpWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(Ct);

        // A recorded game cut where Black has lost five pieces and it is Black's turn.
        var game = RecordedGame.Find(r => r.Lost(Side.Black) >= 5 && r.End!.Reason == EndReason.Checkmate);
        var replay = Round.Start();
        var prefix = new List<Move>();
        foreach (var move in game.Moves)
        {
            replay.Play(replay.ToMove, move, Arrangement.Standard());
            prefix.Add(move);
            if (replay.Lost(Side.Black) >= 5 && replay.ToMove == Side.Black && replay.End is null)
            {
                break;
            }
        }

        var (_, round, red, black) = await world.PlayingAsync(lease, cancellationToken: Ct);
        Assert.Equal(CoUpRefusal.NotAllowed, (await world.Store.OfferDrawAsync(black.Id, Ct)).Refusal);
        await world.PlayAsync(red, black, prefix, Ct);
        if (replay.Lost(Side.Red) < 5)
        {
            Assert.Equal(CoUpRefusal.NotAllowed, (await world.Store.OfferDrawAsync(red.Id, Ct)).Refusal);
        }

        Assert.True((await world.Store.OfferDrawAsync(black.Id, Ct)).Done);
        Assert.Equal(CoUpRefusal.NotAllowed, (await world.Store.OfferDrawAsync(black.Id, Ct)).Refusal);
        Assert.Equal(CoUpRefusal.NotAllowed, (await world.Store.AnswerDrawAsync(black.Id, true, Ct)).Refusal);
        Assert.True((await world.Store.AnswerDrawAsync(red.Id, true, Ct)).Done);

        Assert.Equal((short)EndReason.AgreedDraw, await db.ScalarAsync<short>($"SELECT reason FROM game.coup_round WHERE id = {round}"));
        Assert.True(await world.Store.SettleAsync(lease, round, Ct));
        var expected = CoUpPayout.Of(CoUpWorld.Stake, new RoundEnd(null, EndReason.AgreedDraw), replay.Captures, replay.Board);
        Assert.Equal(CoUpWorld.Funds + expected.Net(Side.Red), await world.BalanceAsync(red, Ct));
        Assert.Equal(CoUpWorld.Funds + expected.Net(Side.Black), await world.BalanceAsync(black, Ct));
    }

    [Fact]
    public async Task Leaving_the_match_loses_ten_stakes_and_a_void_gives_both_their_stakes_back()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CoUpWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(Ct);

        var (_, abandoned, red, _) = await world.PlayingAsync(lease, cancellationToken: Ct);
        Assert.True((await world.Store.AbandonAsync(red.Id, Ct)).Done);
        Assert.Equal((short)EndReason.Abandon, await db.ScalarAsync<short>($"SELECT reason FROM game.coup_round WHERE id = {abandoned}"));

        var (_, voided, red2, black2) = await world.PlayingAsync(lease, cancellationToken: Ct);
        Assert.True((await world.Store.PlayAsync(red2.Id, CoUpWorld.M("h2", "e2"), CoUpWorld.Command(), Ct)).Done);
        Assert.True(await world.Store.VoidAsync(voided, Ct));
        await world.Store.VoidAsync(voided, Ct);
        Assert.Equal(1L, await db.ScalarAsync<long>($"SELECT count(*) FROM ledger.transaction WHERE idempotency_key = 'coup:void:{voided}'"));
        Assert.Equal((short)CoUpRoundStatus.Voided, await world.StatusAsync(voided));
        Assert.Equal(0L, await world.EscrowAsync(voided, Ct));
        Assert.Equal(CoUpWorld.Funds, await world.BalanceAsync(red2, Ct));
        Assert.Equal(CoUpWorld.Funds, await world.BalanceAsync(black2, Ct));
    }

    [Fact]
    public async Task An_escrow_that_does_not_hold_twenty_stakes_is_not_paid()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CoUpWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(Ct);
        var (_, round, red, _) = await world.PlayingAsync(lease, cancellationToken: Ct);
        Assert.True((await world.Store.ResignAsync(red.Id, Ct)).Done);

        var escrow = await db.Ledger.EnsureAccountAsync(AccountKind.CoUpRoundEscrow, round, Ct);
        await db.Ledger.PostAsync(
            LedgerCommand.Create(IdempotencyKey.From("test:stray"), TransactionKind.Transfer, [new Posting(red.Main, -1), new Posting(escrow, 1)]),
            Ct);

        await Assert.ThrowsAsync<CoUpEscrowMismatchException>(() => world.Store.SettleAsync(lease, round, Ct));
        Assert.Equal((short)CoUpRoundStatus.Ended, await world.StatusAsync(round));
        Assert.Equal(2 * Held + 1, await world.EscrowAsync(round, Ct));
    }

    [Fact]
    public async Task Players_who_do_not_confirm_or_wait_too_long_are_sent_away_and_an_empty_table_closes()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CoUpWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(Ct);
        var first = await world.Players.PlayerAsync(CoUpWorld.Funds, Ct);
        var second = await world.Players.PlayerAsync(CoUpWorld.Funds, Ct);
        var table = (await world.Store.SitInGroupAsync(first.Id, CoUpWorld.Group, Ct)).TableId!.Value;
        Assert.Equal(table, (await world.Store.SitInGroupAsync(second.Id, CoUpWorld.Group, Ct)).TableId);
        Assert.True((await world.Store.ConfirmAsync(first.Id, Ct)).Done);

        await world.ShiftAsync(table, CoUpTiming.Confirm + TimeSpan.FromSeconds(1), Ct);
        Assert.True(await world.Store.AdvanceAsync(lease, table, Ct));
        Assert.Equal(CoUpLeave.NotConfirmed, await world.LeftAsync(second));
        Assert.Equal((short)CoUpPhase.Waiting, await world.PhaseAsync(table));

        Assert.False(await world.Store.AdvanceAsync(lease, table, Ct));
        await world.ShiftAsync(table, CoUpTiming.PublicWait + TimeSpan.FromSeconds(1), Ct);
        Assert.True(await world.Store.AdvanceAsync(lease, table, Ct));
        Assert.Equal(CoUpLeave.WaitedTooLong, await world.LeftAsync(first));
        Assert.True(await db.ScalarAsync<bool>($"SELECT closed_at IS NOT NULL FROM game.coup_table WHERE id = {table}"));
    }

    [Fact]
    public async Task Both_saying_yes_open_the_next_round_with_the_loser_first_and_a_no_sends_one_to_the_lobby()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CoUpWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(Ct);
        var (table, round, red, black) = await world.PlayingAsync(lease, cancellationToken: Ct);
        Assert.True((await world.Store.ResignAsync(black.Id, Ct)).Done);
        Assert.True(await world.Store.SettleAsync(lease, round, Ct));

        Assert.True((await world.Store.RematchAsync(red.Id, true, Ct)).Done);
        Assert.True((await world.Store.SetAutoRematchAsync(black.Id, true, Ct)).Done);
        Assert.True(await world.Store.AdvanceAsync(lease, table, Ct));
        Assert.Equal((short)CoUpPhase.Finished, await world.PhaseAsync(table));
        Assert.Equal(CoUpStart.Started, await world.Store.StartRoundAsync(lease, table, Ct));
        var next = await db.ScalarAsync<long>($"SELECT id FROM game.coup_round WHERE table_id = {table} AND status = 1");
        Assert.Equal(black.Id, await db.ScalarAsync<long>($"SELECT red_player FROM game.coup_round WHERE id = {next}"));

        // The next round ends; Red (now playing Black) says no and goes to the lobby; the other waits for someone else.
        await world.ShiftAsync(table, CoUpTiming.Prepare + TimeSpan.FromSeconds(1), Ct);
        Assert.True(await world.Store.AdvanceAsync(lease, table, Ct));
        Assert.True((await world.Store.ResignAsync(black.Id, Ct)).Done);
        Assert.True(await world.Store.SettleAsync(lease, next, Ct));
        Assert.True((await world.Store.RematchAsync(red.Id, false, Ct)).Done);
        Assert.Equal(CoUpLeave.Declined, await world.LeftAsync(red));
        Assert.Equal((short)CoUpPhase.Finished, await world.PhaseAsync(table));
        await world.ShiftAsync(table, CoUpTiming.Finish + TimeSpan.FromSeconds(1), Ct);
        Assert.True(await world.Store.AdvanceAsync(lease, table, Ct));
        Assert.Equal((short)CoUpPhase.Waiting, await world.PhaseAsync(table));
        Assert.Null(await world.LeftAsync(black));
    }

    /// <summary>
    /// "Chơi nhanh" (Q12, as the owner changed it on 2026-11-07): a waiting table of a stake the wallet covers, the lowest first; none, and it
    /// opens one at the LOWEST stake, five minutes — never at the highest the wallet covers, where one tap would hold ten times the biggest stake.
    /// </summary>
    [Fact]
    public async Task Quick_play_joins_the_lowest_waiting_table_or_opens_one_at_the_lowest_stake()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CoUpWorld.CreateAsync(db, Ct);
        var first = await world.Players.PlayerAsync(500_000_000, Ct);
        var second = await world.Players.PlayerAsync(500_000_000, Ct);
        var third = await world.Players.PlayerAsync(500_000_000, Ct);

        var opened = await world.Store.QuickSitAsync(first.Id, Ct);
        Assert.True(opened.Done, $"{opened.Refusal}");
        Assert.Equal("1000:5", await db.ScalarAsync<string>($"SELECT stake || ':' || minutes FROM game.coup_table WHERE id = {opened.TableId}"));

        // Somebody waits at 10K too: the next quick play takes the lowest waiting table, the 1K one.
        Assert.True((await world.Store.SitInGroupAsync(third.Id, new CoUpGroup(10_000, 5), Ct)).Done);
        Assert.Equal(opened.TableId, (await world.Store.QuickSitAsync(second.Id, Ct)).TableId);
    }

    [Fact]
    public async Task Private_tables_are_found_and_joined_by_their_code_only()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CoUpWorld.CreateAsync(db, Ct);
        var host = await world.Players.PlayerAsync(CoUpWorld.Funds, Ct);
        var guest = await world.Players.PlayerAsync(CoUpWorld.Funds, Ct);
        var stranger = await world.Players.PlayerAsync(CoUpWorld.Funds, Ct);

        var made = await world.Store.CreatePrivateAsync(host.Id, new CoUpGroup(CoUpWorld.Stake, 10), Ct);
        var code = await db.ScalarAsync<string>($"SELECT code FROM game.coup_table WHERE id = {made.TableId}");
        var found = await world.Store.FindPrivateAsync(code, Ct);
        Assert.Equal((made.TableId!.Value, host.Id, (short)10), (found!.TableId, found.HostId, found.Minutes));
        Assert.Null(await world.Store.FindPrivateAsync("9999", Ct));

        // A lobby group never pairs into a private table.
        Assert.NotEqual(made.TableId, (await world.Store.SitInGroupAsync(stranger.Id, new CoUpGroup(CoUpWorld.Stake, 10), Ct)).TableId);
        Assert.Equal(CoUpRefusal.NotFound, (await world.Store.SitPrivateAsync(guest.Id, "9999", Ct)).Refusal);
        Assert.Equal(made.TableId, (await world.Store.SitPrivateAsync(guest.Id, code, Ct)).TableId);
    }
}
