using System.Globalization;
using Games.XiDach;
using Platform.Core.Ledger;
using Platform.Infrastructure.Games.XiDach;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.TaiXiu;
using static Platform.Ledger.Tests.XiDach.XiDachWorld;
using XocDiaWorld = Platform.Ledger.Tests.XocDia.XocDiaWorld;

namespace Platform.Ledger.Tests.XiDach;

/// <summary>
/// Xì Dách's money on real PostgreSQL, through the runtime role (docs/THIET-KE-XI-HOANG-GIA.md §6, §11): bets as totals taken once,
/// the double-loss reserve, the deal, the draws, the dealer's plan, ONE settlement transaction worked out by hand from the rules page,
/// a double loss collected as far as the wallet holds, a void only before the deal, the lease, the escrow's brake, bets at once.
/// Cards: rank A 2…9 M(10) J Q K, suit C ♥ · R ♦ · H ♣ · B ♠.
/// </summary>
public sealed class XiDachRoundStoreTests(PostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_store_is_never_made_for_an_id_that_names_no_version_of_the_game()
    {
        // The store's values (chống non's highest, the phases) are its version's: an id XiDachVariants does not know is refused before
        // anything is read or written — the client's gid 7994 too.
        await using var db = await fixture.CreateDatabaseAsync();
        foreach (var id in new short[] { 7994, 422, 400, 0 })
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => new XiDachRoundStore(db.App, db.Ledger, id));
        }

        Assert.Same(XiDachVariants.AutoDrawTo21, new XiDachRoundStore(db.App, db.Ledger, GameId).Variant);
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // Bets
    // ---------------------------------------------------------------------------------------------------------------------

    [Fact]
    public async Task A_main_bet_takes_what_its_total_adds_and_the_same_command_again_is_applied_once()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var table = await world.PublicTableAsync(cancellationToken: Ct);
        var player = await world.SeatedAsync(table, 100_000, Ct);
        var round = await world.BettingAsync(lease, table, Ct);

        Assert.Equal(XiDachAnswer.Done, await world.BetAsync(round, table, player, "c1", MainBet(5_000)));
        Assert.Equal(95_000, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(5_000, await world.EscrowAsync(round, Ct));

        // The client resends a command it got no answer to, under its id: applied once.
        Assert.Equal(XiDachAnswer.Done, await world.BetAsync(round, table, player, "c1", MainBet(5_000)));
        Assert.Equal(95_000, await world.BalanceAsync(player.Main, Ct));

        // A higher total takes the difference; a lower one, arriving late, changes nothing.
        Assert.Equal(XiDachAnswer.Done, await world.BetAsync(round, table, player, "c2", MainBet(8_000)));
        Assert.Equal(XiDachAnswer.NothingNew, await world.BetAsync(round, table, player, "c3", MainBet(6_000)));
        Assert.Equal(92_000, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(8_000, await world.EscrowAsync(round, Ct));
        Assert.Equal(2, await world.TransactionsAsync(round, TransactionKind.Bet));
        Assert.Equal("5000/5000,8000/3000", await db.ScalarAsync<string>($"SELECT string_agg(total || '/' || amount, ',' ORDER BY id) FROM game.xidach_bet WHERE round_id = {round}"));
        Assert.Equal(8_000, await db.ScalarAsync<long>($"SELECT stake FROM game.xidach_round_player WHERE round_id = {round}"));

        // One id for two different requests is a bug to shout about, never a bet swallowed (CLAUDE.md rule 3).
        await Assert.ThrowsAsync<IdempotencyConflictException>(() => world.BetAsync(round, table, player, "c2", MainBet(9_000)));
        Assert.Equal(92_000, await world.BalanceAsync(player.Main, Ct));
    }

    [Fact]
    public async Task A_bet_keeps_what_a_double_loss_would_ask_and_a_refused_request_writes_nothing()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var table = await world.PublicTableAsync(cancellationToken: Ct);
        var player = await world.SeatedAsync(table, 3_000, Ct);
        var round = await world.BettingAsync(lease, table, Ct);

        // 3,000 − 2,000 leaves 1,000: not the 2,000 a dealer's Xì Bàng would ask on top.
        Assert.Equal(XiDachAnswer.RefusedBy(BetRefusal.KeepForDoubleLoss), await world.BetAsync(round, table, player, "c1", MainBet(2_000)));
        Assert.Equal(0L, await db.ScalarAsync<long>($"SELECT count(*) FROM game.xidach_round_player WHERE round_id = {round}"));
        Assert.Equal(XiDachAnswer.Done, await world.BetAsync(round, table, player, "c2", MainBet(1_500)));

        // A pair bet must leave the main stakes in the wallet too; a request is taken whole or not at all.
        Assert.Equal(XiDachAnswer.RefusedBy(BetRefusal.KeepForDoubleLoss), await world.BetAsync(round, table, player, "c3", DealerPair(1_000)));
        Assert.Equal(XiDachAnswer.RefusedBy(BetRefusal.KeepForDoubleLoss), await world.BetAsync(round, table, player, "c4", MainBet(1_500), PlayerPair(1_000)));
        Assert.Equal(1_500, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(1_500, await world.EscrowAsync(round, Ct));
        Assert.Equal(1L, await db.ScalarAsync<long>($"SELECT count(*) FROM game.xidach_bet WHERE round_id = {round}"));
    }

    [Fact]
    public async Task Side_and_cross_bets_ride_on_a_main_bet_within_the_table_limits()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var table = await world.PublicTableAsync(cancellationToken: Ct);
        var a = await world.SeatedAsync(table, 100_000, Ct);
        var b = await world.SeatedAsync(table, 100_000, Ct);
        var round = await world.BettingAsync(lease, table, Ct);

        Assert.Equal(XiDachAnswer.RefusedBy(BetRefusal.NeedsMainBet), await world.BetAsync(round, table, b, "b1", PlayerPair(1_000)));
        Assert.Equal(XiDachAnswer.RefusedBy(BetRefusal.NeedsMainBet), await world.BetAsync(round, table, b, "b2", DealerPair(1_000)));
        Assert.Equal(XiDachAnswer.RefusedBy(BetRefusal.TargetHasNoMainBet), await world.BetAsync(round, table, a, "a1", Cross(b, 1_000)));

        Assert.Equal(XiDachAnswer.Done, await world.BetAsync(round, table, b, "b3", MainBet(10_000)));

        // Q16: the one who crosses needs no main bet of its own — the one crossed does.
        Assert.Equal(XiDachAnswer.Done, await world.BetAsync(round, table, a, "a2", Cross(b, 1_000)));
        Assert.Equal(XiDachAnswer.RefusedBy(BetRefusal.OwnHand), await world.BetAsync(round, table, b, "b4", Cross(b, 1_000)));
        Assert.Equal(XiDachAnswer.RefusedBy(BetRefusal.TooLarge), await world.BetAsync(round, table, a, "a3", Cross(b, 25_000)));
        Assert.Equal(XiDachAnswer.RefusedBy(BetRefusal.TooSmall), await world.BetAsync(round, table, a, "a4", MainBet(500)));
        Assert.Equal(XiDachAnswer.RefusedBy(BetRefusal.TooLarge), await world.BetAsync(round, table, a, "a5", MainBet(300_000)));

        // Not requests the client sends.
        Assert.Equal(XiDachAnswer.Refused(XiDachRefusal.BadRequest), await world.BetAsync(round, table, a, "a6", MainBet(5_000), MainBet(6_000)));
        Assert.Equal(XiDachAnswer.Refused(XiDachRefusal.BadRequest), await world.BetAsync(round, table, a, "a 7", MainBet(5_000)));
        Assert.Equal(XiDachAnswer.Refused(XiDachRefusal.BadRequest), await world.BetAsync(round, table, a, "a8"));
        Assert.Equal(99_000, await world.BalanceAsync(a.Main, Ct));
    }

    [Fact]
    public async Task A_bet_after_betting_or_from_no_seat_is_refused_and_writes_nothing()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var table = await world.PublicTableAsync(cancellationToken: Ct);
        var seated = await world.SeatedAsync(table, 100_000, Ct);
        var standing = await world.Players.PlayerAsync(100_000, Ct);
        var round = await world.BettingAsync(lease, table, Ct);

        Assert.Equal(XiDachAnswer.Refused(XiDachRefusal.NotSeated), await world.BetAsync(round, table, standing, "s1", MainBet(5_000)));
        Assert.Equal(XiDachAnswer.Done, await world.BetAsync(round, table, seated, "c1", MainBet(5_000)));

        // Past its close and not dealt yet: the deal may run any moment, the bet is too late.
        await world.ShiftAsync(round, TimeSpan.FromSeconds(20), Ct);
        Assert.Equal(XiDachAnswer.Refused(XiDachRefusal.WrongPhase), await world.BetAsync(round, table, seated, "c2", MainBet(8_000)));

        Assert.Equal(XiDachDealOutcome.Dealt, await world.Store.DealAsync(lease, round, new ScriptedDeck("9C", "9B", "7R", "6R"), Ct));
        Assert.Equal(XiDachAnswer.Refused(XiDachRefusal.WrongPhase), await world.BetAsync(round, table, seated, "c3", MainBet(8_000)));
        Assert.Equal(95_000, await world.BalanceAsync(seated.Main, Ct));
        Assert.Equal(100_000, await world.BalanceAsync(standing.Main, Ct));
        Assert.Equal(1L, await db.ScalarAsync<long>($"SELECT count(*) FROM game.xidach_bet WHERE round_id = {round}"));
    }

    [Fact]
    public async Task Bets_of_several_players_at_once_all_land_in_the_escrow()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var table = await world.PublicTableAsync(cancellationToken: Ct);
        var players = new List<TestPlayer>();
        for (var i = 0; i < 4; i++)
        {
            players.Add(await world.SeatedAsync(table, 100_000, Ct));
        }

        var round = await world.BettingAsync(lease, table, Ct);
        var answers = await Task.WhenAll(players.Select((p, i) => world.BetAsync(round, table, p, $"c{i}", MainBet(1_000 * (i + 1)), DealerPair(1_000))));

        Assert.All(answers, answer => Assert.Equal(XiDachAnswer.Done, answer));
        Assert.Equal(14_000, await world.EscrowAsync(round, Ct));
        Assert.Equal(14_000, await db.ScalarAsync<long>($"SELECT sum(stake)::bigint FROM game.xidach_round_player WHERE round_id = {round}"));
    }

    /// <summary>
    /// One player's bet commands at once, each a higher main total: whatever order the table's lock puts them in, the player stakes its
    /// highest total once — one position, each bet row taking what its total adds over the row before, one hand at the deal (a player's
    /// stakes and hand are keyed by its id alone, cleanup 2D-solo).
    /// </summary>
    [Fact]
    public async Task One_players_bets_at_once_add_up_to_its_highest_total_on_one_position_and_one_hand()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var table = await world.PublicTableAsync(cancellationToken: Ct);
        var player = await world.SeatedAsync(table, 100_000, Ct);
        var round = await world.BettingAsync(lease, table, Ct);

        var answers = await Task.WhenAll(Enumerable.Range(1, 8).Select(i => world.BetAsync(round, table, player, $"c{i}", MainBet(1_000 * i))));

        Assert.All(answers, answer => Assert.True(answer.IsDone, $"{answer}"));
        Assert.Equal(92_000, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(8_000, await world.EscrowAsync(round, Ct));
        Assert.Equal("1/8000", await db.ScalarAsync<string>($"SELECT count(*) || '/' || sum(stake) FROM game.xidach_round_player WHERE round_id = {round}"));
        var rows = (await db.ScalarAsync<string>($"SELECT string_agg(total || '/' || amount, ',' ORDER BY id) FROM game.xidach_bet WHERE round_id = {round}")).Split(',');
        long before = 0;
        foreach (var row in rows)
        {
            var (total, amount) = (long.Parse(row.Split('/')[0], CultureInfo.InvariantCulture), long.Parse(row.Split('/')[1], CultureInfo.InvariantCulture));
            Assert.True(total > before, $"the totals climb: {string.Join(',', rows)}");
            Assert.Equal(total - before, amount);
            before = total;
        }

        Assert.Equal(8_000, before);
        Assert.Equal(rows.Length, await world.TransactionsAsync(round, TransactionKind.Bet));
        Assert.Equal(8_000, (await world.RoundAsync(round, Ct)).StakesOf(player.Id).Main);

        Assert.Equal(XiDachDealOutcome.Dealt, await world.DealAsync(lease, round, new ScriptedDeck("9C", "9B", "7R", "6R"), Ct));
        var dealt = await world.RoundAsync(round, Ct);
        Assert.Equal(player.Id, Assert.Single(dealt.Hands).PlayerId);
        Assert.Equal(8_000, dealt.MainOn(player.Id));
        Assert.Equal(1L, await db.ScalarAsync<long>($"SELECT count(*) FROM game.xidach_hand WHERE round_id = {round}"));
    }

    /// <summary>
    /// A bet's ledger intent names hand 0 in every ask, as it did while a solo table's hands were numbered (gate.hand.target.total): a bet
    /// command posted before cleanup 2D-solo and sent again after it (the gen-B client resends one up to 99 times) states the same intent,
    /// so the ledger answers it as applied — another text would be its key reused for other content (<see cref="IdempotencyConflictException"/>).
    /// </summary>
    [Fact]
    public async Task A_bets_ledger_intent_names_hand_0_as_before_so_a_command_sent_across_cleanup_2D_solo_is_applied_once()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var table = await world.PublicTableAsync(cancellationToken: Ct);
        var player = await world.SeatedAsync(table, 100_000, Ct);
        var round = await world.BettingAsync(lease, table, Ct);

        Assert.Equal(XiDachAnswer.Done, await world.BetAsync(round, table, player, "c1", PlayerPair(1_000), MainBet(10_000), DealerPair(1_000)));

        var stated = $"xidach bet round {round} player {player.Id} table {table} asks 1.0.0.10000;2.0.0.1000;3.0.0.1000";
        var intent = IntentHash.OfWithinLocked(TransactionKind.Bet, new LedgerReference(LedgerReferenceKind.XiDachRound, round), stated);
        Assert.Equal(
            Convert.ToHexString(intent),
            await db.ScalarAsync<string>($"SELECT upper(encode(intent_hash, 'hex')) FROM ledger.transaction WHERE idempotency_key = 'xd:bet:{round}:{player.Id}:c1'"));
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // The deal and the draws
    // ---------------------------------------------------------------------------------------------------------------------

    [Fact]
    public async Task The_deal_gives_two_cards_to_each_main_and_to_the_dealer_and_fixes_the_naturals()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var table = await world.PublicTableAsync(cancellationToken: Ct);
        var a = await world.SeatedAsync(table, 100_000, Ct);
        var b = await world.SeatedAsync(table, 100_000, Ct);
        var idle = await world.SeatedAsync(table, 100_000, Ct);
        var round = await world.BettingAsync(lease, table, Ct);
        await world.BetAsync(round, table, a, "a", MainBet(10_000));
        await world.BetAsync(round, table, b, "b", MainBet(5_000));

        // A: A♠ K♥ (Xì Dách) · B: 9♥ 7♦ · dealer 9♠ 6♦ — dealt a card each, the dealer last, twice.
        Assert.Equal(XiDachDealOutcome.Dealt, await world.DealAsync(lease, round, new ScriptedDeck("AB", "9C", "9B", "KC", "7R", "6R"), Ct));

        var dealt = await world.RoundAsync(round, Ct);
        Assert.Equal(XiDachRoundStatus.Drawing, dealt.Status);
        Assert.Equal(["9B", "6R"], dealt.DealerCards.Select(c => c.Code));
        Assert.Equal(["AB", "KC"], dealt.Hands.Single(h => h.PlayerId == a.Id).Cards.Select(c => c.Code));
        Assert.Equal(2, dealt.Hands.Single(h => h.PlayerId == a.Id).DealerCount);
        Assert.Null(dealt.Hands.Single(h => h.PlayerId == b.Id).DealerCount);
        Assert.Equal(dealt.DealtAt + XiDachTimings.AutoDrawTo21.Deal(3), dealt.DrawAt);
        Assert.Equal(dealt.DrawAt + XiDachTimings.AutoDrawTo21.Draw, dealt.HostAt);
        Assert.Equal(dealt.HostAt - XiDachTimings.AutoDrawTo21.AutoDrawLead, dealt.AutoDrawAt);
        Assert.Equal(
            $"{a.Id}:0,{b.Id}:0,{idle.Id}:1",
            await db.ScalarAsync<string>($"SELECT string_agg(player_id || ':' || idle_rounds, ',' ORDER BY player_id) FROM game.xidach_seat WHERE table_id = {table}"));
    }

    [Fact]
    public async Task A_round_nobody_stakes_on_ends_with_no_card_and_five_in_a_row_send_the_seat_away()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var table = await world.PublicTableAsync(cancellationToken: Ct);
        var player = await world.SeatedAsync(table, 100_000, Ct);

        for (var count = 1; count <= XiDachRoundStore.IdleRoundsKept; count++)
        {
            var round = await world.BettingAsync(lease, table, Ct);
            Assert.Equal(XiDachDealOutcome.Empty, await world.DealAsync(lease, round, new ScriptedDeck(), Ct));
            Assert.Equal(XiDachRoundStatus.Empty, (await world.RoundAsync(round, Ct)).Status);
            Assert.Null(await world.EscrowAsync(round, Ct));
            await world.ShiftAsync(round, TimeSpan.FromMinutes(1), Ct);
        }

        Assert.Null(await world.Store.ReadSeatTableAsync(player.Id, Ct));
        Assert.Equal((short)XiDachRoundStore.IdleRoundsKept, await db.ScalarAsync<short>($"SELECT idle_rounds FROM game.xidach_seat WHERE player_id = {player.Id}"));
        Assert.Null(await world.Store.OpenAsync(lease, table, Ct));
        Assert.Equal(0L, await db.ScalarAsync<long>($"SELECT count(*) FROM ledger.transaction WHERE reference_kind = {LedgerReferenceKind.XiDachRound}"));
    }

    [Fact]
    public async Task The_draw_phase_ends_early_once_every_hand_is_done_but_never_before_its_earliest_end()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var table = await world.PublicTableAsync(cancellationToken: Ct);
        var player = await world.SeatedAsync(table, 100_000, Ct);
        var round = await world.BettingAsync(lease, table, Ct);
        await world.BetAsync(round, table, player, "c1", MainBet(5_000));
        await world.DealAsync(lease, round, new ScriptedDeck("9C", "9B", "7R", "6R"), Ct);

        // Not in phase 7 yet: the cards are still flying.
        Assert.Equal(XiDachAnswer.Refused(XiDachRefusal.WrongPhase), await world.Store.StandAsync(round, player.Id, Command(), Ct));

        await world.DrawingAsync(round, Ct);
        var before = new DateTimeOffset(await db.ScalarAsync<DateTime>("SELECT clock_timestamp()"));
        Assert.Equal(XiDachAnswer.Done, await world.Store.StandAsync(round, player.Id, Command(), Ct));
        var after = new DateTimeOffset(await db.ScalarAsync<DateTime>("SELECT clock_timestamp()"));
        Assert.Equal(XiDachAnswer.Refused(XiDachRefusal.HandDone), await world.Store.StandAsync(round, player.Id, Command(), Ct));

        // The last hand done: the phase ends its quiet after that stand, and not before its earliest end — which AutoDrawTo21's lengths, the
        // same, keep behind the quiet once the phase has begun.
        var stood = await world.RoundAsync(round, Ct);
        var timings = XiDachTimings.AutoDrawTo21;
        Assert.InRange(stood.HostAt!.Value, before + timings.DrawQuiet, after + timings.DrawQuiet);
        Assert.True(stood.HostAt >= stood.DrawAt + timings.DrawEarliestEnd);
        Assert.True(stood.HostAt < stood.DrawAt + timings.Draw);
    }

    [Fact]
    public async Task A_draw_or_a_stand_sent_again_under_its_id_is_applied_once()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var table = await world.PublicTableAsync(cancellationToken: Ct);
        var player = await world.SeatedAsync(table, 100_000, Ct);
        var round = await world.BettingAsync(lease, table, Ct);
        await world.BetAsync(round, table, player, "c1", MainBet(5_000));

        // 2♥ 3♦, then a 4♠ for the draw; a second card would have to come from a script that has none.
        var deck = new ScriptedDeck("2C", "9B", "3R", "6R", "4B");
        await world.DealAsync(lease, round, deck, Ct);
        await world.DrawingAsync(round, Ct);

        // The client resends a public draw up to 100 times under one id while it hears nothing (GameState3966.ts:718-732).
        var draw = Command();
        Assert.Equal(XiDachAnswer.Done, await world.Store.DrawAsync(round, player.Id, draw, deck, Ct));
        Assert.Equal(XiDachAnswer.Done, await world.Store.DrawAsync(round, player.Id, draw, deck, Ct));
        Assert.Equal(["2C", "3R", "4B"], (await world.RoundAsync(round, Ct)).Hands.Single().Cards.Select(c => c.Code));

        var stand = Command();
        Assert.Equal(XiDachAnswer.Done, await world.Store.StandAsync(round, player.Id, stand, Ct));
        Assert.Equal(XiDachAnswer.Done, await world.Store.StandAsync(round, player.Id, stand, Ct));
        Assert.Equal(XiDachAnswer.Refused(XiDachRefusal.HandDone), await world.Store.StandAsync(round, player.Id, Command(), Ct));
        Assert.Equal(XiDachAnswer.Refused(XiDachRefusal.BadRequest), await world.Store.DrawAsync(round, player.Id, "no such id", deck, Ct));
        Assert.Equal(2L, await db.ScalarAsync<long>($"SELECT count(*) FROM game.xidach_move WHERE round_id = {round}"));
    }

    [Fact]
    public async Task Chong_non_draws_the_hands_that_asked_for_it_and_they_draw_no_more_by_hand()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var table = await world.PublicTableAsync(cancellationToken: Ct);
        var a = await world.SeatedAsync(table, 100_000, Ct);
        var b = await world.SeatedAsync(table, 100_000, Ct);
        Assert.Equal(XiDachAnswer.Done, await world.Store.SetAutoDrawAsync(a.Id, enabled: true, 16, Ct));
        Assert.Equal(XiDachAnswer.Refused(XiDachRefusal.BadRequest), await world.Store.SetAutoDrawAsync(b.Id, enabled: true, 22, Ct));
        var round = await world.BettingAsync(lease, table, Ct);
        await world.BetAsync(round, table, a, "a", MainBet(5_000));
        await world.BetAsync(round, table, b, "b", MainBet(5_000));

        // A: 2♥ 4♣ (6) · B: 3♦ 5♠ (8) · dealer 9♠ 6♦; then 10♣ for A's "chống non", 2♠ for B by hand.
        var deck = new ScriptedDeck("2C", "3R", "9B", "4H", "5B", "6R", "MH", "2B");
        await world.DealAsync(lease, round, deck, Ct);
        await world.DrawingAsync(round, Ct);
        Assert.Equal(0, await world.Store.AutoDrawAsync(lease, round, deck, Ct));

        // About 16 s into the draw phase: past "chống non"'s 14 s, before its 20 s end.
        await world.ShiftAsync(round, TimeSpan.FromSeconds(12), Ct);
        Assert.Equal(1, await world.Store.AutoDrawAsync(lease, round, deck, Ct));
        var drawn = (await world.RoundAsync(round, Ct)).Hands.Single(h => h.PlayerId == a.Id);
        Assert.Equal(["2C", "4H", "MH"], drawn.Cards.Select(c => c.Code));
        Assert.True(drawn.AutoDrawn);

        // The rules image: once the system draws, the player draws no more (the client's 0039) — it may still stand.
        Assert.Equal(XiDachAnswer.Refused(XiDachRefusal.AutoDrawn), await world.Store.DrawAsync(round, a.Id, Command(), deck, Ct));
        Assert.Equal(XiDachAnswer.Done, await world.Store.DrawAsync(round, b.Id, Command(), deck, Ct));
        Assert.Equal(XiDachAnswer.Done, await world.Store.StandAsync(round, a.Id, Command(), Ct));
        Assert.Equal(0, await world.Store.AutoDrawAsync(lease, round, deck, Ct));
        Assert.Equal(0, deck.Left);
    }

    /// <summary>
    /// The dealer checks each hand of three cards or more alone, in the order of the players' ids: the order the store hands the plan its
    /// hands in (a player's one hand, keyed by its id — cleanup 2D-solo), and so the order the table shows the checks in.
    /// </summary>
    [Fact]
    public async Task The_dealer_checks_the_long_hands_one_at_a_time_in_the_order_of_the_players_ids()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var table = await world.PublicTableAsync(cancellationToken: Ct);
        var a = await world.SeatedAsync(table, 100_000, Ct);
        var b = await world.SeatedAsync(table, 100_000, Ct);
        Assert.True(a.Id < b.Id);
        var round = await world.BettingAsync(lease, table, Ct);
        Assert.Equal(XiDachAnswer.Done, await world.BetAsync(round, table, a, "a", MainBet(5_000)));
        Assert.Equal(XiDachAnswer.Done, await world.BetAsync(round, table, b, "b", MainBet(5_000)));

        // A: 2♥ 3♥, then 4♥ · B: 2♦ 3♦, then 4♦ · the dealer: 9♠ 6♣ (15), who draws no more and checks each hand of three cards alone.
        var deck = new ScriptedDeck("2C", "2R", "9B", "3C", "3R", "6H", "4C", "4R");
        await world.DealAsync(lease, round, deck, Ct);
        await world.DrawingAsync(round, Ct);
        Assert.Equal(XiDachAnswer.Done, await world.Store.DrawAsync(round, a.Id, Command(), deck, Ct));
        Assert.Equal(XiDachAnswer.Done, await world.Store.DrawAsync(round, b.Id, Command(), deck, Ct));
        await world.PlanAsync(lease, round, deck, Ct);

        var plan = (await world.RoundAsync(round, Ct)).Plan();
        Assert.NotNull(plan);
        Assert.Equal([DealerStepKind.Reveal, DealerStepKind.Check, DealerStepKind.Check], plan.Steps.Select(step => step.Kind));
        Assert.Equal([a.Id, b.Id], plan.Steps.Where(step => step.Kind == DealerStepKind.Check).Select(step => Assert.Single(step.Players)));
        Assert.Equal(0, deck.Left);
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // Whole rounds, paid
    // ---------------------------------------------------------------------------------------------------------------------

    [Fact]
    public async Task A_public_round_is_paid_by_the_rules_in_one_transaction()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var table = await world.PublicTableAsync(cancellationToken: Ct);
        var a = await world.SeatedAsync(table, 100_000, Ct);
        var b = await world.SeatedAsync(table, 100_000, Ct);
        var c = await world.SeatedAsync(table, 100_000, Ct);
        var house = await world.HouseCapitalAsync();
        var round = await world.BettingAsync(lease, table, Ct);
        Assert.Equal(XiDachAnswer.Done, await world.BetAsync(round, table, a, "a", MainBet(10_000), PlayerPair(1_000), DealerPair(1_000)));
        Assert.Equal(XiDachAnswer.Done, await world.BetAsync(round, table, b, "b", MainBet(20_000)));
        Assert.Equal(XiDachAnswer.Done, await world.BetAsync(round, table, c, "c", MainBet(5_000), Cross(a, 2_000)));

        // A: 8♠ 8♥ (16, a pair) · B: 10♣ 7♦ (17) · C: 9♥ 5♣ (14) · dealer 9♠ 6♦ (15, no pair).
        // C draws a 2♥ (16); the dealer checks C alone at 15, draws a 4♣ (19), checks the rest.
        var deck = new ScriptedDeck("8B", "MH", "9C", "9B", "8C", "7R", "5H", "6R", "2C", "4H");
        await world.DealAsync(lease, round, deck, Ct);
        await world.DrawingAsync(round, Ct);
        Assert.Equal(XiDachAnswer.Done, await world.Store.DrawAsync(round, c.Id, Command(), deck, Ct));
        foreach (var player in new[] { a, b, c })
        {
            Assert.Equal(XiDachAnswer.Done, await world.Store.StandAsync(round, player.Id, Command(), Ct));
        }

        await world.PlanAsync(lease, round, deck, Ct);
        var planned = await world.RoundAsync(round, Ct);
        Assert.Equal(["9B", "6R", "4H"], planned.DealerCards.Select(card => card.Code));
        Assert.Equal($"{a.Id}:3,{b.Id}:3,{c.Id}:2", string.Join(',', planned.Hands.Select(h => $"{h.PlayerId}:{h.DealerCount}")));
        Assert.NotNull(planned.Plan());

        await world.SettleAsync(lease, round, Ct);

        // C 16 beats the dealer's 15 (10,000 back) and its cross on A's pair pays 16 × 2,000. A loses its main, its pair pays 16 × 1,000,
        // its dealer pair is lost; B loses. The house gives 58,000 for 39,000 staked.
        Assert.Equal(104_000, await world.BalanceAsync(a.Main, Ct));
        Assert.Equal(80_000, await world.BalanceAsync(b.Main, Ct));
        Assert.Equal(135_000, await world.BalanceAsync(c.Main, Ct));
        Assert.Equal(house - 19_000, await world.HouseCapitalAsync());
        Assert.Equal(0, await world.EscrowAsync(round, Ct));
        Assert.Equal(1, await world.TransactionsAsync(round, TransactionKind.Settle));
        Assert.Equal(3, await world.TransactionsAsync(round, TransactionKind.Bet));
        Assert.Equal(
            $"{a.Id}:12000/16000/0/0,{b.Id}:20000/0/0/0,{c.Id}:7000/42000/0/0",
            await db.ScalarAsync<string>($"SELECT string_agg(player_id || ':' || concat_ws('/', stake, returned, extra_due, extra_paid), ',' ORDER BY player_id) FROM game.xidach_round_player WHERE round_id = {round}"));
        Assert.Equal(XiDachRoundStatus.Settled, (await world.RoundAsync(round, Ct)).Status);
    }

    [Fact]
    public async Task A_double_loss_takes_the_stake_again_as_far_as_the_wallet_holds_and_never_below_zero()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var table = await world.PublicTableAsync(cancellationToken: Ct);
        var short_ = await world.SeatedAsync(table, 25_000, Ct);
        var rich = await world.SeatedAsync(table, 100_000, Ct);
        var elsewhere = await world.Players.PlayerAsync(1, Ct);
        var house = await world.HouseCapitalAsync();
        var round = await world.BettingAsync(lease, table, Ct);
        Assert.Equal(XiDachAnswer.Done, await world.BetAsync(round, table, short_, "s", MainBet(10_000)));
        Assert.Equal(XiDachAnswer.Done, await world.BetAsync(round, table, rich, "r", MainBet(10_000)));

        // The reserve held at the bet; the money goes elsewhere before the settlement (another game, a transfer).
        await db.Ledger.PostAsync(
            LedgerCommand.Create(IdempotencyKey.From("test:xidach:spend"), TransactionKind.Transfer, [new Posting(short_.Main, -12_000), new Posting(elsewhere.Main, 12_000)]),
            Ct);

        // The dealer's Xì Bàng (A♠ A♦) at the deal: 9♥ 7♦ and 10♣ 8♦ lose twice.
        var deck = new ScriptedDeck("9C", "MH", "AB", "7R", "8R", "AR");
        await world.DealAsync(lease, round, deck, Ct);
        await world.PlanAsync(lease, round, deck, Ct);

        // The end lasts longer when someone loses twice; the dealer's natural leaves its turn no step.
        var laid = await world.RoundAsync(round, Ct);
        Assert.Equal(XiDachTimings.AutoDrawTo21.Host(null), laid.ResultAt - laid.HostAt);
        Assert.Equal(XiDachTimings.AutoDrawTo21.Finish(doubleLoss: true), laid.EndAt - laid.FinishAt);
        await world.SettleAsync(lease, round, Ct);

        Assert.Equal(0, await world.BalanceAsync(short_.Main, Ct));
        Assert.Equal(80_000, await world.BalanceAsync(rich.Main, Ct));
        Assert.Equal(house + 33_000, await world.HouseCapitalAsync());
        Assert.Equal(
            $"{short_.Id}:10000/0/10000/3000,{rich.Id}:10000/0/10000/10000",
            await db.ScalarAsync<string>($"SELECT string_agg(player_id || ':' || concat_ws('/', stake, returned, extra_due, extra_paid), ',' ORDER BY player_id) FROM game.xidach_round_player WHERE round_id = {round}"));
        Assert.Equal(1, await world.TransactionsAsync(round, TransactionKind.Settle));
    }

    [Fact]
    public async Task A_player_xi_bang_wins_twice_at_the_deal()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var table = await world.PublicTableAsync(cancellationToken: Ct);
        var lucky = await world.SeatedAsync(table, 100_000, Ct);
        var other = await world.SeatedAsync(table, 100_000, Ct);
        var round = await world.BettingAsync(lease, table, Ct);
        await world.BetAsync(round, table, lucky, "l", MainBet(10_000));
        await world.BetAsync(round, table, other, "o", MainBet(10_000));

        // A♠ A♥ against 9♠ 6♦; the other's 10♣ 8♦ times out, the dealer draws a 5♣ (20) and takes it.
        var deck = new ScriptedDeck("AB", "MH", "9B", "AC", "8R", "6R", "5H");
        await world.DealAsync(lease, round, deck, Ct);
        Assert.Equal(2, (await world.RoundAsync(round, Ct)).Hands.Single(h => h.PlayerId == lucky.Id).DealerCount);
        await world.PlanAsync(lease, round, deck, Ct);
        await world.SettleAsync(lease, round, Ct);

        Assert.Equal(120_000, await world.BalanceAsync(lucky.Main, Ct));
        Assert.Equal(90_000, await world.BalanceAsync(other.Main, Ct));
        Assert.True((await world.RoundAsync(round, Ct)).Hands.Single(h => h.PlayerId == other.Id).Stood);
    }

    /// <summary>
    /// 🔴 A driver late for "chống non" — its host lost around auto_draw_at, the next one here after host_at — still gives it when the dealer's turn is
    /// laid: the hand of a player whose setting was on when it was due draws to its score, and only that one; a setting turned on after its moment does
    /// not draw (review 2026-11-06, M3).
    /// </summary>
    [Fact]
    public async Task Chong_non_a_late_driver_missed_is_drawn_when_the_dealers_turn_is_laid()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var table = await world.PublicTableAsync(cancellationToken: Ct);
        var a = await world.SeatedAsync(table, 100_000, Ct);
        var b = await world.SeatedAsync(table, 100_000, Ct);
        Assert.Equal(XiDachAnswer.Done, await world.Store.SetAutoDrawAsync(a.Id, enabled: true, 16, Ct));
        // A's setting from long before the round: the test moves the round's times, not the setting's.
        await world.AsOwnerAsync($"UPDATE game.xidach_setting SET updated_at = updated_at - interval '1 hour' WHERE player_id = {a.Id}", Ct);
        var round = await world.BettingAsync(lease, table, Ct);
        await world.BetAsync(round, table, a, "a", MainBet(5_000));
        await world.BetAsync(round, table, b, "b", MainBet(5_000));

        // A: 2♥ 4♣ (6) · B: 3♦ 5♠ (8) · dealer 9♠ 6♦ (15); A's "chống non" a 10♣ (16) at the plan; then whatever the dealer draws.
        var deck = new ScriptedDeck("2C", "3R", "9B", "4H", "5B", "6R", "MH", "2B", "3B", "4B", "5H");
        await world.DealAsync(lease, round, deck, Ct);

        // No driver at auto_draw_at; B turns "chống non" on once its moment has passed.
        await world.ShiftAsync(round, TimeSpan.FromSeconds(30), Ct);
        Assert.Equal(XiDachAnswer.Done, await world.Store.SetAutoDrawAsync(b.Id, enabled: true, 16, Ct));
        await world.PlanAsync(lease, round, deck, Ct);

        var planned = await world.RoundAsync(round, Ct);
        var drawn = planned.Hands.Single(h => h.PlayerId == a.Id);
        Assert.Equal(["2C", "4H", "MH"], drawn.Cards.Select(c => c.Code));
        Assert.True(drawn is { AutoDrawn: true, Stood: true });
        var late = planned.Hands.Single(h => h.PlayerId == b.Id);
        Assert.Equal(["3R", "5B"], late.Cards.Select(c => c.Code));
        Assert.True(late is { AutoDrawn: false, Stood: true });
        Assert.DoesNotContain(planned.DealerCards, card => card.Code == "MH");
        await world.SettleAsync(lease, round, Ct);
    }

    /// <summary>
    /// 🔴 A dealer's natural ends every hand at the deal — nobody has a turn to draw (Q5) —, so the plan's "chống non" draws for none of them, not
    /// even a hand whose player turned it on: it keeps its two cards and loses to the dealer's Xì Dách. The script holds no card past the deal: one
    /// more asked would throw.
    /// </summary>
    [Fact]
    public async Task A_dealers_natural_leaves_every_hand_as_dealt_and_the_plan_draws_none()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);

        var table = await world.PublicTableAsync(cancellationToken: Ct);
        var a = await world.SeatedAsync(table, 100_000, Ct);
        Assert.Equal(XiDachAnswer.Done, await world.Store.SetAutoDrawAsync(a.Id, enabled: true, 18, Ct));
        await world.AsOwnerAsync($"UPDATE game.xidach_setting SET updated_at = updated_at - interval '1 hour' WHERE player_id = {a.Id}", Ct);
        var round = await world.BettingAsync(lease, table, Ct);
        Assert.Equal(XiDachAnswer.Done, await world.BetAsync(round, table, a, "a", MainBet(5_000)));

        // A: 2♥ 3♦ (5) · dealer A♠ K♣: a Xì Dách.
        var deck = new ScriptedDeck("2C", "AB", "3R", "KH");
        Assert.Equal(XiDachDealOutcome.Dealt, await world.DealAsync(lease, round, deck, Ct));
        await world.PlanAsync(lease, round, deck, Ct);
        var hand = (await world.RoundAsync(round, Ct)).Hands.Single();
        Assert.Equal(["2C", "3R"], hand.Cards.Select(c => c.Code));
        Assert.False(hand.AutoDrawn);
        await world.SettleAsync(lease, round, Ct);
        Assert.Equal(95_000, await world.BalanceAsync(a.Main, Ct));
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // Keys
    // ---------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// Round N of Xì Dách settles whatever Xóc Đĩa's round N did (B5, THIET-KE-P7B §3): two sequences hand out the same ids, and
    /// Xì Dách's settlement and void keys were once Xóc Đĩa's ("xd:settle:N") — the second round to settle met the first's key with
    /// another intent, a conflict, and could never settle. Xì Dách's are its own ("xidach:").
    /// </summary>
    [Fact]
    public async Task A_round_settles_whatever_Xoc_Dia_round_has_its_id()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var xocDia = await XocDiaWorld.CreateAsync(db, Ct);
        var xocDiaLease = await xocDia.LeaseAsync(cancellationToken: Ct);
        var other = await xocDia.Players.PlayerAsync(100_000, Ct);
        var world = await CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var table = await world.PublicTableAsync(cancellationToken: Ct);
        var player = await world.SeatedAsync(table, 100_000, Ct);

        // Four red: Chẵn (gate 2) wins 1.98x.
        var xocDiaRound = await xocDia.BettingAsync(xocDiaLease, XocDiaWorld.Table100, XocDiaWorld.Draw(XocDiaWorld.CoinsWithWhiteCount(0)), Ct);
        await xocDia.BetAsync(xocDiaRound.Id, Ct, XocDiaWorld.Request(other, (2, 10_000)));
        await xocDia.ShiftAsync(xocDiaRound.Id, TimeSpan.FromSeconds(25), Ct);
        Assert.True(await xocDia.Store.CloseAsync(xocDiaLease, xocDiaRound.Id, Ct));
        Assert.True(await xocDia.Store.SettleAsync(xocDiaLease, xocDiaRound.Id, Ct));

        // Xì Dách's next round takes the same id.
        await using (var restart = db.Admin.CreateCommand(string.Create(CultureInfo.InvariantCulture, $"ALTER TABLE game.xidach_round ALTER COLUMN id RESTART WITH {xocDiaRound.Id}")))
        {
            await restart.ExecuteNonQueryAsync(Ct);
        }

        var round = await world.BettingAsync(lease, table, Ct);
        Assert.Equal(xocDiaRound.Id, round);
        await world.BetAsync(round, table, player, "c", MainBet(10_000));
        var deck = new ScriptedDeck("9C", "9B", "7R", "6R", "2H");
        await world.DealAsync(lease, round, deck, Ct);
        await world.ShiftAsync(round, TimeSpan.FromMinutes(1), Ct);
        Assert.True(await world.Store.PlanAsync(lease, round, deck, Ct));
        await world.SettleAsync(lease, round, Ct);

        // 16 against the dealer's 9 6 2 (17): lost once; Xóc Đĩa's Chẵn paid 19,800 for 10,000.
        Assert.Equal(90_000, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(1, await world.TransactionsAsync(round, TransactionKind.Settle));
        Assert.Equal(100_000 - 10_000 + 19_800, await xocDia.BalanceAsync(other.Main, Ct));
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // The driver's guards
    // ---------------------------------------------------------------------------------------------------------------------

    [Fact]
    public async Task A_round_is_settled_once_and_only_once_its_results_are_shown()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var table = await world.PublicTableAsync(cancellationToken: Ct);
        var player = await world.SeatedAsync(table, 100_000, Ct);
        var round = await world.BettingAsync(lease, table, Ct);
        await world.BetAsync(round, table, player, "c", MainBet(10_000));
        var deck = new ScriptedDeck("9C", "9B", "7R", "6R", "2H");
        await world.DealAsync(lease, round, deck, Ct);

        Assert.False(await world.Store.SettleAsync(lease, round, Ct));
        Assert.True(await world.Store.PlanAsync(lease, round, deck, Ct) is false);

        await world.ShiftAsync(round, TimeSpan.FromMinutes(1), Ct);
        Assert.True(await world.Store.PlanAsync(lease, round, deck, Ct));
        Assert.False(await world.Store.SettleAsync(lease, round, Ct));

        // The same settlement again — a driver that did not hear back — is the key already applied: nothing moves.
        await world.SettleAsync(lease, round, Ct);
        Assert.True(await world.Store.SettleAsync(lease, round, Ct));
        Assert.Equal(1, await world.TransactionsAsync(round, TransactionKind.Settle));

        // 16 against the dealer's 9 6 2 (17): lost once.
        Assert.Equal(90_000, await world.BalanceAsync(player.Main, Ct));
    }

    [Fact]
    public async Task A_round_is_voided_only_before_its_deal_and_every_stake_comes_back()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var table = await world.PublicTableAsync(cancellationToken: Ct);
        var a = await world.SeatedAsync(table, 100_000, Ct);
        var b = await world.SeatedAsync(table, 100_000, Ct);

        var first = await world.BettingAsync(lease, table, Ct);
        await world.BetAsync(first, table, a, "a1", MainBet(5_000), DealerPair(1_000));
        await world.BetAsync(first, table, b, "b1", MainBet(7_000));
        Assert.True(await world.Store.VoidAsync(lease, first, Ct));
        Assert.Equal(100_000, await world.BalanceAsync(a.Main, Ct));
        Assert.Equal(100_000, await world.BalanceAsync(b.Main, Ct));
        Assert.Equal(0, await world.EscrowAsync(first, Ct));
        Assert.Equal(XiDachRoundStatus.Voided, (await world.RoundAsync(first, Ct)).Status);
        Assert.True(await world.Store.VoidAsync(lease, first, Ct));
        Assert.Equal(1, await world.TransactionsAsync(first, TransactionKind.VoidRefund));
        Assert.Equal(100_000, await world.BalanceAsync(a.Main, Ct));

        var second = await world.BettingAsync(lease, table, Ct);
        await world.BetAsync(second, table, a, "a2", MainBet(5_000));
        await world.DealAsync(lease, second, new ScriptedDeck("9C", "9B", "7R", "6R"), Ct);
        Assert.False(await world.Store.VoidAsync(lease, second, Ct));
        Assert.Equal(XiDachRoundStatus.Drawing, (await world.RoundAsync(second, Ct)).Status);
        Assert.Equal(95_000, await world.BalanceAsync(a.Main, Ct));
        Assert.Equal(0, await world.TransactionsAsync(second, TransactionKind.VoidRefund));
    }

    [Fact]
    public async Task A_driver_whose_lease_moved_on_neither_deals_nor_settles()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CreateAsync(db, Ct);
        var old = await world.LeaseAsync("host-a", Ct);
        var table = await world.PublicTableAsync(cancellationToken: Ct);
        var player = await world.SeatedAsync(table, 100_000, Ct);
        var round = await world.BettingAsync(old, table, Ct);
        await world.BetAsync(round, table, player, "c", MainBet(10_000));

        Assert.True(await world.Store.OfferLeaseAsync(old, Ct));
        var current = await world.LeaseAsync("host-b", Ct);

        var deck = new ScriptedDeck("9C", "9B", "7R", "6R", "2H");
        Assert.Equal(XiDachDealOutcome.NotDue, await world.DealAsync(old, round, deck, Ct));
        Assert.Equal(XiDachDealOutcome.Dealt, await world.Store.DealAsync(current, round, deck, Ct));
        await world.ShiftAsync(round, TimeSpan.FromMinutes(1), Ct);
        Assert.False(await world.Store.PlanAsync(old, round, deck, Ct));
        Assert.True(await world.Store.PlanAsync(current, round, deck, Ct));
        await world.ShiftAsync(round, TimeSpan.FromMinutes(1), Ct);
        Assert.False(await world.Store.SettleAsync(old, round, Ct));
        Assert.False(await world.Store.VoidAsync(old, round, Ct));
        Assert.True(await world.Store.SettleAsync(current, round, Ct));
        Assert.Null(await world.Store.OpenAsync(old, table, Ct));
    }

    [Fact]
    public async Task A_round_whose_escrow_does_not_hold_its_stakes_is_not_paid()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var table = await world.PublicTableAsync(cancellationToken: Ct);
        var player = await world.SeatedAsync(table, 100_000, Ct);
        var round = await world.BettingAsync(lease, table, Ct);
        await world.BetAsync(round, table, player, "c", MainBet(10_000));
        var deck = new ScriptedDeck("AB", "9B", "KC", "6R");
        await world.DealAsync(lease, round, deck, Ct);
        await world.PlanAsync(lease, round, deck, Ct);
        await world.AsOwnerAsync($"UPDATE ledger.account SET balance = balance + 1 WHERE kind = {(short)AccountKind.XiDachRoundEscrow} AND owner_id = {round}", Ct);
        await world.ShiftAsync(round, TimeSpan.FromMinutes(1), Ct);

        await Assert.ThrowsAsync<XiDachEscrowMismatchException>(() => world.Store.SettleAsync(lease, round, Ct));
        Assert.Equal(XiDachRoundStatus.Dealer, (await world.RoundAsync(round, Ct)).Status);
        Assert.Equal(90_000, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(0L, await db.ScalarAsync<long>($"SELECT count(*) FROM game.xidach_round_player WHERE round_id = {round} AND returned IS NOT NULL"));
        Assert.Equal(0, await world.TransactionsAsync(round, TransactionKind.Settle));
    }
}
