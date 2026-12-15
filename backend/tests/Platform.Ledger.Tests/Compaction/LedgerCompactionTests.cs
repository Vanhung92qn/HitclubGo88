using System.Globalization;
using System.Text.Json.Nodes;
using Games.Slots.MiniPoker;
using Npgsql;
using NpgsqlTypes;
using Platform.Core.Ledger;
using Platform.Infrastructure.Games.Sicbo;
using Platform.Infrastructure.Games.Slots;
using Platform.Infrastructure.Games.TaiXiu;
using Platform.Infrastructure.Ledger.Compaction;
using Platform.Infrastructure.Reconciliation;
using Platform.Infrastructure.Tables;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.Outbox;
using Platform.Ledger.Tests.Sicbo;
using Platform.Ledger.Tests.Slots;
using Platform.Ledger.Tests.Tables;
using Platform.Ledger.Tests.TaiXiu;

namespace Platform.Ledger.Tests.Compaction;

/// <summary>
/// The ledger's compaction (docs/THIET-KE-P7B.md), on rounds of the three games played through their real stores and moved
/// back in time as the OWNER (<see cref="CompactionWorld.AgeAsync"/>). Each rule of V016 and of the compactor has its own
/// test here; the twelve mutations of the design go red in them (docs/NHAT-KY.md, 2026-10-13).
/// </summary>
public sealed class LedgerCompactionTests(PostgresFixture fixture)
{
    private static readonly TimeSpan Forty = TimeSpan.FromDays(40);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>
    /// The whole run: every day rolled up, every round over 30 days compacted but the newest of each game and the one still
    /// playing — and not one balance moved, not one player's history changed by a coin, the books reconcile before and
    /// after. A second run finds nothing to do.
    /// </summary>
    [Fact]
    public async Task A_compaction_keeps_every_balance_and_every_lifetime_and_the_books_reconcile()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CompactionWorld.PlayAsync(db);
        var balances = await world.BalancesAsync();
        var lifetimes = await world.LifetimesAsync();
        await world.AgeAsync(Forty);

        var summary = await world.Compactor().RunAsync("the tests", dryRun: false, Ct);

        Assert.True(summary.Verdict == CompactionVerdict.Done, Describe(summary));
        Assert.Equal(world.RoundsExpectedAfterCompaction(), await world.RoundsLeftAsync());
        Assert.Equal(balances, await world.BalancesAsync());
        Assert.Equal(lifetimes, await world.LifetimesAsync());
        // Tài Xỉu, Sicbo, card games, Bầu Cua, Xóc Đĩa, Rồng Hổ, Lô Đề, Baccarat (none of the last five played here;
        // BauCuaCompactionTests, XocDiaCompactionTests, RongHoCompactionTests, LoDeCompactionTests and BaccaratCompactionTests
        // play them).
        // Sun Rồng's kind sits after Aviator's (SunRongCompactionTests compacts its rounds); Keno's, Xèng's and X2's have tests of their own.
        // Kỳ Lân's kind, then Xì Dách's, then the cc30 slot family's, then Chắn's are the last (QilinCompactionTests, XiDachCompactionTests,
        // Cc30SlotCompactionTests and ChanCompactionTests compact their rounds).
        // Cờ Úp's kind follows them (CoUpCompactionTests compacts its rounds), then Bắn Cá's (BanCaCompactionTests compacts its
        // sessions), then the live games' (LiveCompactionTests compacts their rounds).
        Assert.Equal([2L, 2L, 3L, 0L, 0L, 0L, 0L, 0L, 0L, 0L, 0L, 0L, 0L, 0L, 0L, 0L, 0L, 0L, 0L, 0L, 0L, 0L, 0L, 0L], summary.Compacted.Select(c => c.Rounds));
        Assert.NotEmpty(summary.RolledUp);
        // The rounds were played within seconds: one business day holds them — two, should the test cross midnight in Vietnam.
        Assert.InRange(summary.RolledUp.Count(day => day.Rows > 0), 1, 2);

        // Of the ledger, what is not a compacted round's stays: the coin issues, the rake's collection, the kept rounds.
        Assert.Equal(0L, await db.ScalarAsync<long>(string.Create(CultureInfo.InvariantCulture, $"""
            SELECT count(*) FROM ledger.transaction
             WHERE (reference_kind = 2 AND reference_id <> {world.TaiXiuNewest})
                OR (reference_kind = 5 AND reference_id <> {world.SicboNewest})
                OR (reference_kind = 3 AND reference_id <> {world.CardPlaying})
            """)));
        Assert.Equal(1L, await db.ScalarAsync<long>($"SELECT count(*) FROM ledger.transaction WHERE reference_kind = {LedgerReferenceKind.CardRakeCollection}"));
        Assert.True(await db.ScalarAsync<long>($"SELECT count(*) FROM ledger.transaction WHERE kind = {(short)TransactionKind.CoinIssue}") > 0);
        // The escrows of the compacted rounds went with them; those of the kept rounds stay.
        Assert.Equal(
            string.Create(CultureInfo.InvariantCulture, $"20:{world.TaiXiuNewest} 21:{world.SicboNewest}"),
            await db.ScalarAsync<string>("SELECT string_agg(kind || ':' || owner_id, ' ' ORDER BY kind) FROM ledger.account WHERE kind IN (20, 21)"));
        // The hold answers of the compacted card rounds stay: the tombstones of their ids.
        Assert.Equal(4L, await db.ScalarAsync<long>("SELECT count(*) FROM game.card_hold_answer"));

        var report = await world.Reconciler().RunAsync(Ct);
        Assert.Empty(CompactionWorld.BooksViolations(report));

        var again = await world.Compactor().RunAsync("the tests", dryRun: false, Ct);
        Assert.True(again.Verdict == CompactionVerdict.Done, Describe(again));
        Assert.Null(again.RunId);
        Assert.Empty(again.RolledUp);
        Assert.Equal(world.RoundsExpectedAfterCompaction(), await world.RoundsLeftAsync());
    }

    /// <summary>
    /// Every request of a compacted round sent again — Tài Xỉu's and Sicbo's bets, settlement and void, the card table's
    /// hold, settlement and void: its key is forgotten with its round, and still no money moves (THIET-KE-P7B §3). What is left
    /// is the trace the reconciliation names: the empty escrow a bet batch opens before its transaction is refused.
    /// </summary>
    [Fact]
    public async Task A_request_sent_again_for_a_compacted_round_moves_no_money()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CompactionWorld.PlayAsync(db);
        await world.AgeAsync(Forty);
        Assert.Equal(CompactionVerdict.Done, (await world.Compactor().RunAsync("the tests", dryRun: false, Ct)).Verdict);
        var balances = await world.BalancesAsync();
        var transactions = await world.TransactionsAsync();

        var taiXiuBets = await OutcomeOf(() => world.TaiXiu.Store.PostBetBatchAsync(world.TaiXiuSettledBets, Ct));
        Assert.True(taiXiuBets is Exception || ((BetBatchOutcome)taiXiuBets!).Taken.Count == 0);
        Assert.False(await world.TaiXiu.Store.SettleAsync(world.TaiXiuLease, world.TaiXiuSettled, Ct));
        Assert.False(await world.TaiXiu.Store.VoidAsync(world.TaiXiuLease, world.TaiXiuVoided, Ct));

        await OutcomeOf(() => world.Sicbo.Store.PostBetBatchAsync(world.SicboSettledBets, Games.Sicbo.GateLimits.Measured, Ct));
        Assert.False(await world.Sicbo.Store.SettleAsync(world.SicboLease, world.SicboSettled, Ct));
        Assert.False(await world.Sicbo.Store.VoidAsync(world.SicboLease, world.SicboVoided, Ct));

        // The hold of a compacted round, sent again at its table — still open, its players still seated: refused by the
        // round id's answer, which compaction keeps.
        var hold = await OutcomeOf(() => world.Cards.Store.HoldAsync(
            world.Cards.HoldOf(world.CardSettledAgain, world.CardSettledAgainTable, world.CardPlayers[2], world.CardPlayers[3]), Ct));
        Assert.IsNotType<MoneyOutcome<HeldRound, HoldRefusal>.Applied>(hold);
        var settle = await OutcomeOf(() => world.Cards.Store.SettleAsync(world.Cards.SettlementOf(world.CardSettled, 7_000, 7_000, -7_000), Ct));
        Assert.IsNotType<MoneyOutcome<SettledRound, SettleRefusal>.Applied>(settle);
        // The void of a compacted round: the round is gone, so there is nothing to give back — refused before any account
        // is locked, its key never asked.
        var voided = await OutcomeOf(() => world.Cards.Store.VoidAsync(world.CardVoided, VoidReason.Stop, CardTableWorld.Refunded, Ct));
        Assert.Equal(VoidRefusal.NoSuchRound, Assert.IsType<MoneyOutcome<VoidedRound, VoidRefusal>.Refused>(voided).Why);

        Assert.Equal(transactions, await world.TransactionsAsync());
        Assert.Equal(balances, await world.BalancesAsync());
        // The only trace: the empty escrow each bet batch opened before its transaction was refused — told, not a fault of
        // the books (the next run sweeps it: CompactionGuardTests).
        var report = await world.Reconciler().RunAsync(Ct);
        Assert.Empty(CompactionWorld.BooksViolations(report));
        Assert.Equal(
            new[] { world.TaiXiuSettled, world.SicboSettled }.Order(),
            report.Notices.Where(n => n.Detail.Contains("was opened again by a request sent after it", StringComparison.Ordinal)).Select(n => n.Subject!.Value).Order());
    }

    /// <summary>
    /// Thirty days are the owner's: a cut-off younger is refused by the database whoever asks, and rounds that ended 29
    /// days ago stay — run after run, or asked for by id.
    /// </summary>
    [Fact]
    public async Task No_round_that_ended_less_than_thirty_days_ago_is_compacted()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CompactionWorld.PlayAsync(db);
        await world.AgeAsync(TimeSpan.FromDays(29));

        var refused = await Assert.ThrowsAsync<PostgresException>(
            () => ScalarAsync(db.App, "SELECT ledger.start_compaction('the tests', clock_timestamp() - interval '29 days 23 hours')"));
        Assert.Equal("LDG07", refused.SqlState);

        var summary = await world.Compactor().RunAsync("the tests", dryRun: false, Ct);
        Assert.True(summary.Verdict == CompactionVerdict.Done, Describe(summary));
        Assert.Null(summary.RunId);
        Assert.NotEmpty(summary.RolledUp);

        var run = (long)(await ScalarAsync(db.App, "SELECT ledger.start_compaction('the tests', clock_timestamp() - interval '31 days')"))!;
        var asked = await Assert.ThrowsAsync<PostgresException>(() => CompactAsync(db, run, LedgerReferenceKind.GameRound, world.TaiXiuSettled));
        Assert.Equal("LDG08", asked.SqlState);
        Assert.Contains(world.TaiXiuSettled.ToString(CultureInfo.InvariantCulture), await world.RoundsLeftAsync(), StringComparison.Ordinal);
    }

    /// <summary>
    /// A round that did not end — quarantined, or still playing — is never compacted, however old, even when it is not the
    /// newest of its game; and asked for by id, it is refused.
    /// </summary>
    [Fact]
    public async Task A_round_that_did_not_end_is_never_compacted()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CompactionWorld.PlayAsync(db);
        var more = new TestPlayer[6];
        for (var i = 0; i < more.Length; i++)
        {
            more[i] = await world.Cards.PlayerAsync();
        }

        var (_, quarantined) = await world.Cards.HeldAsync(more[0], more[1]);
        await world.AsOwnerAsync($"UPDATE game.card_round SET status = 4, quarantined_at = clock_timestamp() WHERE id = {quarantined}");
        var (_, playing) = await world.Cards.HeldAsync(more[2], more[3]);
        var (_, newest) = await world.Cards.HeldAsync(more[4], more[5]);
        Assert.IsType<MoneyOutcome<SettledRound, SettleRefusal>.Applied>(await world.Cards.Store.SettleAsync(world.Cards.SettlementOf(newest, 1_000, 1_000, -1_000), Ct));
        await world.AgeAsync(Forty);

        var summary = await world.Compactor().RunAsync("the tests", dryRun: false, Ct);

        Assert.True(summary.Verdict == CompactionVerdict.Done, Describe(summary));
        var left = await world.RoundsLeftAsync();
        Assert.EndsWith(
            string.Create(CultureInfo.InvariantCulture, $"cards {string.Join(',', new[] { world.CardPlaying, quarantined, playing, newest }.Order())}"),
            left,
            StringComparison.Ordinal);
        var run = (long)(await ScalarAsync(db.App, "SELECT ledger.start_compaction('the tests', clock_timestamp() - interval '31 days')"))!;
        Assert.Equal("LDG08", (await Assert.ThrowsAsync<PostgresException>(() => CompactAsync(db, run, LedgerReferenceKind.TableRound, quarantined))).SqlState);
        Assert.Equal("LDG08", (await Assert.ThrowsAsync<PostgresException>(() => CompactAsync(db, run, LedgerReferenceKind.TableRound, playing))).SqlState);
    }

    /// <summary>
    /// A round's escrow goes with it only if every entry it ever had is the round's own: one moved through it by a transfer
    /// that references nothing — back to zero, so no balance check sees it — stops the batch, named (LDG08), not a
    /// foreign key's error later. The Tài Xỉu rounds stop there, alone: the run ends partly, naming them (B3, V557).
    /// </summary>
    [Fact]
    public async Task An_escrow_with_an_entry_that_is_not_its_rounds_stops_the_batch()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CompactionWorld.PlayAsync(db);
        var escrow = await db.Ledger.EnsureAccountAsync(AccountKind.RoundEscrow, world.TaiXiuSettled, Ct);
        await db.Ledger.PostAsync(OutboxTestSupport.Transfer("compaction:through-escrow:in", world.Tai.Main, escrow, 100), Ct);
        await db.Ledger.PostAsync(OutboxTestSupport.Transfer("compaction:through-escrow:out", escrow, world.Tai.Main, 100), Ct);
        await world.AgeAsync(Forty);

        var summary = await world.Compactor().RunAsync("the tests", dryRun: false, Ct);

        Assert.True(summary.Verdict == CompactionVerdict.DonePartly, Describe(summary));
        var stopped = Assert.Single(summary.FailedKinds);
        Assert.Equal("taixiu", stopped.Game);
        Assert.StartsWith("LDG08 ", stopped.Failed, StringComparison.Ordinal);
        Assert.Contains(escrow.Value.ToString(CultureInfo.InvariantCulture), stopped.Failed, StringComparison.Ordinal);
        Assert.Contains(world.TaiXiuSettled.ToString(CultureInfo.InvariantCulture), await world.RoundsLeftAsync(), StringComparison.Ordinal);
    }

    /// <summary>Books that do not reconcile are not compacted: that would bury the evidence. Nothing is written at all.</summary>
    [Fact]
    public async Task Books_that_do_not_reconcile_are_not_compacted()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CompactionWorld.PlayAsync(db);
        await world.AgeAsync(Forty);
        await world.AsOwnerAsync(
            $"UPDATE game.round_player SET payout = payout + 1 WHERE round_id = {world.TaiXiuSettled} AND player_id = {world.Tai.Id}");

        var summary = await world.Compactor().RunAsync("the tests", dryRun: false, Ct);

        Assert.Equal(CompactionVerdict.Refused, summary.Verdict);
        Assert.True(summary.Before!.BooksViolations > 0);
        Assert.Contains(world.TaiXiuSettled.ToString(CultureInfo.InvariantCulture), await world.RoundsLeftAsync(), StringComparison.Ordinal);
        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT (SELECT count(*) FROM report.rollup_day) + (SELECT count(*) FROM ledger.compaction_run)"));
    }

    /// <summary>
    /// What each round counts in the statistics, game by game — a winner, a loser, a voided round; Tài Xỉu's balancing
    /// refund and rake; Sicbo with no rake; a card seat's hold as `staked` and its table's stake as `table_stake` — read
    /// whole, as report.player_lifetime returns it, once the rounds are compacted.
    /// </summary>
    [Fact]
    public async Task Each_round_counts_in_the_statistics_what_it_moved()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CompactionWorld.PlayAsync(db);
        await world.AgeAsync(Forty);
        Assert.Equal(CompactionVerdict.Done, (await world.Compactor().RunAsync("the tests", dryRun: false, Ct)).Verdict);

        // game rounds voided staked voided refunded won lost rake table_stake
        Assert.Equal(["100 2 0 7000 0 2000 4900 0 100 0"], await LifetimeAsync(db, world.Tai.Id));
        Assert.Equal(["100 2 1 6000 1000 0 0 5000 0 0"], await LifetimeAsync(db, world.Xiu.Id));
        Assert.Equal(["407 2 0 12000 0 0 12000 0 0 0"], await LifetimeAsync(db, world.SicboWinner.Id));
        Assert.Equal(["407 1 1 6000 1000 0 0 5000 0 0"], await LifetimeAsync(db, world.SicboLoser.Id));
        Assert.Equal(["1 1 0 100000 0 0 6860 0 140 1000"], await LifetimeAsync(db, world.CardPlayers[0].Id));
        Assert.Equal(["1 1 0 100000 0 0 0 7000 0 1000"], await LifetimeAsync(db, world.CardPlayers[1].Id));
        Assert.Equal(["1 0 1 100000 100000 0 0 0 0 0"], await LifetimeAsync(db, world.CardPlayers[4].Id));
    }

    /// <summary>
    /// The statistics are checked against what is left of the rounds while it is there (N2), and against the ledger once
    /// it is not (N3, with the account's own balance and its batch): a coin edited into either is found.
    /// </summary>
    [Fact]
    public async Task A_coin_edited_into_the_statistics_or_into_what_was_compacted_is_found()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var rolled = await CompactionWorld.PlayAsync(db);
        await rolled.AgeAsync(TimeSpan.FromDays(20));
        Assert.Equal(CompactionVerdict.Done, (await rolled.Compactor().RunAsync("the tests", dryRun: false, Ct)).Verdict);
        await rolled.AsOwnerAsync($"UPDATE report.player_day SET won = won + 1 WHERE player_id = {rolled.Tai.Id}");
        var report = await rolled.Reconciler().RunAsync(Ct);
        // Against the rounds still there (N2), and against the ledger, which saw no such coin leave or reach the player (N3).
        Assert.Equal(
            [$"{ReconciliationCheck.StatisticsMatchCompactedLedger} {rolled.Tai.Id}", $"{ReconciliationCheck.StatisticsMatchRoundRows} {rolled.Tai.Id}"],
            report.Violations.Where(v => !ReconciliationChecks.IsOperational(v.Check)).Select(v => $"{v.Check} {v.Subject}").Order(StringComparer.Ordinal));

        await using var other = await fixture.CreateDatabaseAsync();
        var compacted = await CompactionWorld.PlayAsync(other);
        await compacted.AgeAsync(Forty);
        Assert.Equal(CompactionVerdict.Done, (await compacted.Compactor().RunAsync("the tests", dryRun: false, Ct)).Verdict);
        await compacted.AsOwnerAsync($"UPDATE ledger.compaction_account SET credited = credited + 1 WHERE account_id = {compacted.Tai.Main.Value}");
        var broken = (await compacted.Reconciler().RunAsync(Ct)).Violations.Select(v => v.Check).Distinct().OrderBy(check => check.Name, StringComparer.Ordinal).ToList();
        Assert.Equal(
            new[] { ReconciliationCheck.BalanceEqualsSumOfEntries, ReconciliationCheck.CompactionBatchBalances, ReconciliationCheck.StatisticsMatchCompactedLedger }.OrderBy(check => check.Name, StringComparer.Ordinal),
            broken.Where(check => !ReconciliationChecks.IsOperational(check)));
    }

    /// <summary>
    /// A reader counts every round once: before any roll-up (all raw), once days are rolled up while their rounds are still
    /// there (statistics up to the horizon, raw rows from it — never the raw rows below it), and once they are compacted.
    /// </summary>
    [Fact]
    public async Task A_lifetime_is_the_same_before_a_roll_up_after_it_and_after_the_compaction()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CompactionWorld.PlayAsync(db);
        var before = await world.LifetimesAsync();
        await world.AgeAsync(TimeSpan.FromDays(20));

        var summary = await world.Compactor().RunAsync("the tests", dryRun: false, Ct);

        Assert.True(summary.Verdict == CompactionVerdict.Done, Describe(summary));
        Assert.Null(summary.RunId);
        Assert.True(await db.ScalarAsync<long>("SELECT count(*) FROM report.player_day") > 0);
        Assert.Equal(before, await world.LifetimesAsync());
    }

    /// <summary>
    /// Rounds are counted before they go: with no day rolled up, nothing is compactable, and a round asked for by id is
    /// refused — however old.
    /// </summary>
    [Fact]
    public async Task Nothing_is_compacted_past_the_statistics_horizon()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CompactionWorld.PlayAsync(db);
        await world.AgeAsync(Forty);

        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM ledger.compactable_rounds(ledger.compaction_limit(clock_timestamp() - interval '31 days'))"));
        var run = (long)(await ScalarAsync(db.App, "SELECT ledger.start_compaction('the tests', clock_timestamp() - interval '31 days')"))!;
        Assert.Equal("LDG08", (await Assert.ThrowsAsync<PostgresException>(() => CompactAsync(db, run, LedgerReferenceKind.GameRound, world.TaiXiuSettled))).SqlState);
    }

    /// <summary>The newest round of each game stays, and the next round follows it: Tài Xỉu's session, Sicbo's game number.</summary>
    [Fact]
    public async Task The_newest_round_of_each_game_stays_and_the_next_follows_it()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CompactionWorld.PlayAsync(db);
        var taiXiuNewest = await db.ScalarAsync<long>($"SELECT sid FROM game.round WHERE id = {world.TaiXiuNewest}");
        var sicboNewest = await db.ScalarAsync<long>($"SELECT gn FROM game.sicbo_round WHERE id = {world.SicboNewest}");
        await world.AgeAsync(Forty);
        Assert.Equal(CompactionVerdict.Done, (await world.Compactor().RunAsync("the tests", dryRun: false, Ct)).Verdict);

        Assert.Equal(taiXiuNewest + 1, (await world.TaiXiu.OpenAsync(world.TaiXiuLease, Ct)).Sid);
        Assert.Equal(sicboNewest + 1, (await world.Sicbo.OpenAsync(world.SicboLease, SicboWorld.Draw(CompactionWorld.Nine), Ct)).Gn);
    }

    /// <summary>
    /// A batch takes no lock a game's money waits for: while one is open, uncommitted, a Tài Xỉu round of the same players
    /// is bet, closed and settled — rake to house_rake included — and a reconciliation sees the books whole.
    /// </summary>
    [Fact]
    public async Task A_batch_in_progress_neither_blocks_a_settlement_nor_shows_half_a_round()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CompactionWorld.PlayAsync(db);
        await world.AgeAsync(Forty);
        await RollUpAsync(db);
        var run = (long)(await ScalarAsync(db.App, "SELECT ledger.start_compaction('the tests', clock_timestamp() - interval '31 days')"))!;

        await using var batch = await db.App.OpenConnectionAsync(Ct);
        await using var open = await batch.BeginTransactionAsync(Ct);
        await using (var compact = new NpgsqlCommand("SELECT ledger.compact_rounds($1, 2::smallint, $2)", batch, open))
        {
            compact.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = run });
            compact.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Bigint, Value = new[] { world.TaiXiuSettled, world.TaiXiuVoided } });
            await compact.ExecuteScalarAsync(Ct);
        }

        var round = await world.TaiXiu.OpenAsync(world.TaiXiuLease, Ct);
        await world.TaiXiu.Store.PostBetBatchAsync(TaiXiuWorld.Batch(round.Id, TaiXiuWorld.Bet(world.Tai, Games.TaiXiu.Side.Tai, 4_000), TaiXiuWorld.Bet(world.Xiu, Games.TaiXiu.Side.Xiu, 4_000)), Ct);
        await world.TaiXiu.MakeDueAsync(round.Id, Ct);
        Assert.True(await world.TaiXiu.Store.CloseAsync(world.TaiXiuLease, round.Id, CompactionWorld.Thirteen, Ct));
        Assert.True(await world.TaiXiu.Store.SettleAsync(world.TaiXiuLease, round.Id, Ct).WaitAsync(TimeSpan.FromSeconds(15), Ct));
        Assert.Empty(CompactionWorld.BooksViolations(await world.Reconciler().RunAsync(Ct)));

        await open.CommitAsync(Ct);
        Assert.Empty(CompactionWorld.BooksViolations(await world.Reconciler().RunAsync(Ct)));
    }

    /// <summary>
    /// The race of B5 (THIET-KE-P7B §3): a spin's order asked again while the batch that takes the spin is open, uncommitted. The
    /// request's claim of its key waits for the batch — which is deleting the transaction that holds the key; once the batch
    /// commits, the claim succeeds and the spin's row fits again under its old id. Read after that row, the batch is committed
    /// and seen: refused, nothing written.
    /// </summary>
    [Fact]
    public async Task A_spin_asked_again_while_its_compaction_commits_is_refused()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CompactionWorld.PlayAsync(db);
        var slots = await SlotWorld.CreateAsync(db, Ct);
        var player = await slots.Players.PlayerAsync(10_000_000, Ct);
        var first = await slots.SpinOrderAsync(player, MiniPokerMachine.Gid, 100, SlotWorld.OneLine, Ct);
        Assert.NotNull((await slots.Store.SpinAsync(first, Ct)).Taken);
        Assert.NotNull((await slots.SpinAsync(player, MiniPokerMachine.Gid, 100, SlotWorld.OneLine, Ct)).Taken);
        await world.AgeAsync(Forty);
        await RollUpAsync(db);
        var run = (long)(await ScalarAsync(db.App, "SELECT ledger.start_compaction('the tests', clock_timestamp() - interval '31 days')"))!;
        var balances = await world.BalancesAsync();

        await using var batch = await db.App.OpenConnectionAsync(Ct);
        await using var open = await batch.BeginTransactionAsync(Ct);
        await using (var compact = new NpgsqlCommand("SELECT ledger.compact_rounds($1, $2, $3)", batch, open))
        {
            compact.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = run });
            compact.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = LedgerReferenceKind.SlotSpin });
            compact.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Bigint, Value = new[] { first.SpinId } });
            await compact.ExecuteScalarAsync(Ct);
        }

        var again = slots.Store.SpinAsync(first, Ct);
        await LockWaits.UntilOneAsync(db, Ct);
        await open.CommitAsync(Ct);

        Assert.Equal(SlotSpinRefusal.Compacted, (await again.WaitAsync(TimeSpan.FromSeconds(15), Ct)).Refusal);
        Assert.Equal(balances, await world.BalancesAsync());
        Assert.Equal(0L, await slots.LedgerTransactionsAsync(first.SpinId));
        Assert.Equal(0L, await db.ScalarAsync<long>($"SELECT count(*) FROM game.slot_spin WHERE id = {first.SpinId}"));
        Assert.Empty(CompactionWorld.BooksViolations(await world.Reconciler().RunAsync(Ct)));
    }

    [Fact]
    public async Task A_second_compaction_while_one_runs_is_refused()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CompactionWorld.PlayAsync(db);
        await world.AgeAsync(Forty);
        await using var holder = await db.App.OpenConnectionAsync(Ct);
        await using (var hold = new NpgsqlCommand($"SELECT pg_advisory_lock({LedgerCompactor.LockKey})", holder))
        {
            await hold.ExecuteNonQueryAsync(Ct);
        }

        var summary = await world.Compactor().RunAsync("the tests", dryRun: false, Ct);

        Assert.Equal(CompactionVerdict.Refused, summary.Verdict);
        Assert.Contains("another compaction is running", summary.Refusal, StringComparison.Ordinal);
        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM report.rollup_day"));
    }

    /// <summary>The runtime role deletes nothing and writes no statistics itself: only through V016's functions (and V505's, V506's).</summary>
    [Fact]
    public async Task The_runtime_role_can_delete_nothing_and_write_no_statistics_but_through_the_functions()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        string[] refused =
        [
            "DELETE FROM ledger.entry",
            "DELETE FROM ledger.transaction",
            "DELETE FROM ledger.account WHERE kind = 20",
            "DELETE FROM game.round",
            "DELETE FROM game.sicbo_round",
            "DELETE FROM game.card_round",
            "DELETE FROM game.card_table",
            "DELETE FROM game.card_seat",
            "DELETE FROM game.card_buy_in",
            "DELETE FROM report.player_day",
            "INSERT INTO report.rollup_day (business_day, day_from, day_until, positions, rolled_by) VALUES ('2026-01-01', '2026-01-01', '2026-01-02', 0, 'x')",
            "INSERT INTO report.rollup_supplement (business_day, positions, supplemented_by) VALUES ('2026-01-01', 0, 'x')",
            "DELETE FROM report.rollup_supplement",
            "INSERT INTO ledger.compaction_run (started_by, cutoff) VALUES ('x', '2026-01-01')",
            "UPDATE ledger.compaction_run SET finished_at = now()",
        ];
        foreach (var sql in refused)
        {
            var error = await Assert.ThrowsAsync<PostgresException>(() => ScalarAsync(db.App, sql));
            Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, error.SqlState);
        }

        // The owner of the functions logs in nowhere and lends its rights to nobody.
        Assert.Equal(
            "false false",
            await db.ScalarAsync<string>(
                """
                SELECT r.rolcanlogin::text || ' ' || EXISTS (SELECT 1 FROM pg_auth_members AS m WHERE m.member = r.oid OR m.roleid = r.oid)::text
                  FROM pg_roles AS r WHERE r.rolname = 'ledger_compactor'
                """));
    }

    /// <summary>The command: its arguments, its one JSON line, its exit codes — a dry run changes nothing.</summary>
    [Fact]
    public async Task The_command_says_what_it_would_do_and_does_nothing_in_a_dry_run()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CompactionWorld.PlayAsync(db);
        await world.AgeAsync(Forty);
        var compactor = world.Compactor();

        string[][] wrongs = [[], ["--by"], ["--by", " "], ["--by", "a", "--by", "b"], ["--dry-run"], ["--by", "a", "--now"]];
        foreach (var wrong in wrongs)
        {
            var errors = new StringWriter();
            Assert.Equal(CompactionCommand.CouldNotRun, await CompactionCommand.RunAsync(compactor, wrong, new StringWriter(), errors, Ct));
            Assert.Contains("usage:", errors.ToString(), StringComparison.Ordinal);
        }

        var output = new StringWriter();
        Assert.Equal(CompactionCommand.Done, await CompactionCommand.RunAsync(compactor, ["--by", "the tests", "--dry-run"], output, new StringWriter(), Ct));
        var line = JsonNode.Parse(output.ToString())!;
        Assert.Equal("planned", (string?)line["outcome"]);
        Assert.Equal(2L, (long?)line["compacted"]![0]!["rounds"]);
        Assert.NotEmpty(line["rolled_up"]!.AsArray());
        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT (SELECT count(*) FROM report.rollup_day) + (SELECT count(*) FROM ledger.compaction_run)"));
    }

    [Theory]
    [InlineData("2026-10-13T21:29:59Z", "2026-10-13T21:30:00Z")] // 04:29:59 in Vietnam: today's 04:30
    [InlineData("2026-10-13T21:30:00Z", "2026-10-14T21:30:00Z")] // 04:30 itself: tomorrow's
    [InlineData("2026-10-13T03:00:00Z", "2026-10-13T21:30:00Z")] // 10:00 in Vietnam: the next morning
    public void The_schedule_starts_at_half_past_four_in_the_business_time_zone(string now, string next)
    {
        var at = CompactionService.NextRun(DateTimeOffset.Parse(now, CultureInfo.InvariantCulture), CompactionWorld.Calendar, new TimeOnly(4, 30));
        Assert.Equal(DateTimeOffset.Parse(next, CultureInfo.InvariantCulture), at);
    }

    [Fact]
    public void The_days_kept_are_the_same_in_the_code_and_in_the_database()
    {
        var sql = File.ReadAllText(Path.Combine(RepositoryRoot(), "backend", "src", "Platform.Infrastructure", "Persistence", "Sql", "V016_ledger_compaction.sql"));
        Assert.Contains($"p_cutoff > clock_timestamp() - interval '{LedgerCompactor.DetailDays} days'", sql, StringComparison.Ordinal);
        Assert.Contains($"interval '{(int)LedgerCompactor.RollUpGrace.TotalMinutes} minutes'", sql, StringComparison.Ordinal);
    }

    // ---------------------------------------------------------------------------------------------------------------------

    private static string RepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !Directory.Exists(Path.Combine(directory.FullName, "backend", "src")))
        {
            directory = directory.Parent;
        }

        return directory?.FullName ?? throw new InvalidOperationException("The repository's root was not found.");
    }

    private static string Describe(CompactionSummary summary) =>
        $"{summary.Verdict} {summary.Refusal} before: {string.Join(" | ", summary.Before?.FirstBooksViolations ?? [])} after: {string.Join(" | ", summary.After?.FirstBooksViolations ?? [])}";

    /// <summary>What a call returned, or the exception it threw — the money is asserted from the ledger, not from this.</summary>
    private static async Task<object?> OutcomeOf<T>(Func<Task<T>> call)
    {
        try
        {
            return await call();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return ex;
        }
    }

    private static async Task<object?> ScalarAsync(NpgsqlDataSource dataSource, string sql)
    {
        await using var command = dataSource.CreateCommand(sql);
        return await command.ExecuteScalarAsync(Ct);
    }

    private static async Task CompactAsync(TestDatabase db, long run, short kind, params long[] rounds)
    {
        await using var command = db.App.CreateCommand("SELECT ledger.compact_rounds($1, $2, $3)");
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = run });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = kind });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Bigint, Value = rounds });
        await command.ExecuteScalarAsync(Ct);
    }

    /// <summary>
    /// Every business day over, rolled up as the compactor does — each with its table-stack rounds in the same transaction (V505) —
    /// without compacting anything.
    /// </summary>
    private static async Task RollUpAsync(TestDatabase db)
    {
        var now = await InstantAsync(db, "SELECT clock_timestamp()");
        var first = await InstantAsync(
            db,
            """
            SELECT min(x) FROM (SELECT min(coalesce(settled_at, voided_at)) AS x FROM game.round WHERE status IN (3, 4)
                                UNION ALL SELECT min(coalesce(settled_at, voided_at)) FROM game.sicbo_round WHERE status IN (3, 4)
                                UNION ALL SELECT min(ended_at) FROM game.card_round WHERE status IN (2, 3)) AS e
            """);
        var calendar = CompactionWorld.Calendar;
        for (var day = calendar.BusinessDayOf(first); calendar.StartOf(day.AddDays(1)) + LedgerCompactor.RollUpGrace <= now; day = day.AddDays(1))
        {
            await using var connection = await db.App.OpenConnectionAsync(Ct);
            await using var transaction = await connection.BeginTransactionAsync(Ct);
            await using (var command = new NpgsqlCommand("SELECT report.roll_up_day($1, $2, $3, 'the tests')", connection, transaction))
            {
                command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Date, Value = day });
                command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.TimestampTz, Value = calendar.StartOf(day) });
                command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.TimestampTz, Value = calendar.StartOf(day.AddDays(1)) });
                await command.ExecuteScalarAsync(Ct);
            }

            await StatisticsSupplement.SupplementAsync(connection, transaction, day, "the tests", Ct);
            await transaction.CommitAsync(Ct);
        }
    }

    private static async Task<DateTimeOffset> InstantAsync(TestDatabase db, string sql)
    {
        await using var command = db.Admin.CreateCommand(sql);
        await using var reader = await command.ExecuteReaderAsync(Ct);
        Assert.True(await reader.ReadAsync(Ct));
        return reader.GetFieldValue<DateTimeOffset>(0);
    }

    private static async Task<List<string>> LifetimeAsync(TestDatabase db, long player)
    {
        var lines = new List<string>();
        await using var command = db.App.CreateCommand(
            "SELECT game_id, rounds, voided_rounds, staked, voided, refunded, won, lost, rake, table_stake FROM report.player_lifetime($1)");
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = player });
        await using var reader = await command.ExecuteReaderAsync(Ct);
        while (await reader.ReadAsync(Ct))
        {
            lines.Add(string.Join(' ', Enumerable.Range(0, reader.FieldCount).Select(i => Convert.ToString(reader.GetValue(i), CultureInfo.InvariantCulture))));
        }

        return lines;
    }
}
