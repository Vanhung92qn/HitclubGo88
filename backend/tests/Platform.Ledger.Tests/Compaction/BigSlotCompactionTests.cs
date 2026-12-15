using System.Globalization;
using Platform.Core.Ledger;
using Games.Slots;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.Slots;
using Platform.Infrastructure.Ledger.Compaction;
using Platform.Infrastructure.Reconciliation;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.Slots;
using Platform.Ledger.Tests.TaiXiu;

namespace Platform.Ledger.Tests.Compaction;

/// <summary>
/// The big slots in the ledger compaction and the statistics (V221): over 30 days a spin goes whole as the mini slots' do - a free
/// spin and a bonus round's included - and an X2 gamble that ended goes with its picks, its transactions and its escrow, each
/// game's newest gamble kept and one that plays never taken. Not one balance moves and not one player's lifetime changes by a
/// coin; the books, the free spins and the gambles left reconcile as before.
/// </summary>
public sealed class BigSlotCompactionTests(PostgresFixture fixture)
{
    private static readonly TimeSpan Forty = TimeSpan.FromDays(40);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Spins_and_gambles_over_thirty_days_go_whole_and_no_balance_or_lifetime_moves()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CompactionWorld.PlayAsync(db);
        var session = await BigSlotSession.PlayAsync(db, Ct);
        // A second player's gamble, ended and newer than the one that plays: the newest of the game, kept; the one that plays is
        // no longer the newest, and still never taken.
        var later = await BigSlotSession.PlayAsync(db, Ct);
        Assert.NotNull(await later.Gambles.CollectAsync(later.Player.Id, BigSlotSession.Game, SlotGambleCollector.Player, Ct));
        var newestSpin = await db.ScalarAsync<long>("SELECT max(id) FROM game.slot_spin WHERE game_id = 204");

        var balances = await world.BalancesAsync();
        var lifetimes = await world.LifetimesAsync();
        Assert.Contains(lifetimes, line => line.StartsWith(string.Create(CultureInfo.InvariantCulture, $"{session.Player.Id} 204 "), StringComparison.Ordinal));
        await world.AgeAsync(Forty);

        var summary = await world.Compactor().RunAsync("the tests", dryRun: false, Ct);

        Assert.True(summary.Verdict == CompactionVerdict.Done, summary.Refusal ?? string.Join("; ", summary.After?.FirstBooksViolations ?? []));
        var spins = summary.Compacted.Single(kind => kind.ReferenceKind == LedgerReferenceKind.SlotSpin);
        Assert.Equal(11L, spins.Rounds);
        var gambles = summary.Compacted.Single(kind => kind.ReferenceKind == LedgerReferenceKind.SlotGamble);
        Assert.Equal("x2", gambles.Game);
        // Both players' collected and lost gambles; the newest - the second player's, collected - stays, and so does the one that plays.
        Assert.Equal(4L, gambles.Rounds);
        Assert.Equal(4L, gambles.RowsDeleted["game.slot_gamble"]);
        Assert.Equal(6L, gambles.RowsDeleted["game.slot_gamble_step"]);
        Assert.Equal(balances, await world.BalancesAsync());
        Assert.Equal(lifetimes, await world.LifetimesAsync());

        Assert.Equal(
            string.Create(CultureInfo.InvariantCulture, $"{session.Playing},{later.Playing}"),
            await db.ScalarAsync<string>("SELECT string_agg(id::text, ',' ORDER BY id) FROM game.slot_gamble"));
        Assert.Equal(newestSpin, await db.ScalarAsync<long>("SELECT max(id) FROM game.slot_spin WHERE game_id = 204"));
        Assert.Equal(1L, await db.ScalarAsync<long>("SELECT count(*) FROM game.slot_spin WHERE game_id = 204"));
        // The escrows left are the gambles' left: the one that plays holds its credit, the newest is empty.
        Assert.Equal(
            string.Create(CultureInfo.InvariantCulture, $"{session.Playing}:297000,{later.Playing}:0"),
            await db.ScalarAsync<string>($"SELECT string_agg(owner_id || ':' || balance, ',' ORDER BY owner_id) FROM ledger.account WHERE kind = {(short)AccountKind.SlotGambleEscrow}"));
        Assert.Equal(
            await db.ScalarAsync<long>($"SELECT count(*) FROM ledger.transaction WHERE reference_kind = {LedgerReferenceKind.SlotGamble} AND reference_id IN ({session.Playing}, {later.Playing})"),
            await db.ScalarAsync<long>($"SELECT count(*) FROM ledger.transaction WHERE reference_kind = {LedgerReferenceKind.SlotGamble}"));

        var report = await world.Reconciler().RunAsync(Ct);
        Assert.Empty(CompactionWorld.BooksViolations(report));
        // Forty days on, the gamble that plays was swept by nobody here: told, and told alone, as an operational check.
        Assert.Equal([session.Playing], report.Violations.Where(v => v.Check == ReconciliationCheck.SlotGambleNotLeftBehind).Select(v => v.Subject ?? 0));
    }

    /// <summary>
    /// Thủy Cung's spins go as every slot's do (C7): treasure rounds, free spins and a pop among them, the game's newest kept. Not
    /// one balance or lifetime moves; the right of two free spins stays, and the chain of the spins left reconciles as before.
    /// </summary>
    [Fact]
    public async Task A_thuy_cung_session_goes_whole_and_its_free_spins_reconcile_as_before()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CompactionWorld.PlayAsync(db);
        var session = await ThuyCungSession.PlayAsync(db, Ct);
        var balances = await world.BalancesAsync();
        var lifetimes = await world.LifetimesAsync();
        Assert.Contains(lifetimes, line => line.StartsWith(string.Create(CultureInfo.InvariantCulture, $"{session.Player.Id} 205 "), StringComparison.Ordinal));
        await world.AgeAsync(Forty);

        var summary = await world.Compactor().RunAsync("the tests", dryRun: false, Ct);

        Assert.True(summary.Verdict == CompactionVerdict.Done, summary.Refusal ?? string.Join("; ", summary.After?.FirstBooksViolations ?? []));
        Assert.Equal(
            string.Create(CultureInfo.InvariantCulture, $"1|{session.Middle}"),
            await db.ScalarAsync<string>("SELECT count(*) || '|' || max(id) FROM game.slot_spin WHERE game_id = 205"));
        Assert.Equal(balances, await world.BalancesAsync());
        Assert.Equal(lifetimes, await world.LifetimesAsync());
        Assert.Equal(
            string.Create(CultureInfo.InvariantCulture, $"2|{session.Middle}"),
            await db.ScalarAsync<string>("SELECT remaining || '|' || last_spin_id FROM game.slot_free_spin WHERE game_id = 205"));

        var report = await world.Reconciler().RunAsync(Ct);
        Assert.Empty(CompactionWorld.BooksViolations(report));
        Assert.DoesNotContain(
            report.Violations,
            violation => ((ReconciliationCheck[])[ReconciliationCheck.SlotFreeSpinsFollowTheirSpins, ReconciliationCheck.SlotFreeSpinsAreWhatTheLastSpinLeft, ReconciliationCheck.SlotSpinMovedWhatItSays]).Contains(violation.Check));
    }

    /// <summary>
    /// Avenger's spins go as every slot's do (D7): stone rounds, free spins and a pop on covered wild reels among them, the game's newest
    /// kept. Not one balance or lifetime moves; the right of two free spins stays, and the chain of the spins left reconciles as before.
    /// </summary>
    [Fact]
    public async Task An_avenger_session_goes_whole_and_its_free_spins_reconcile_as_before()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CompactionWorld.PlayAsync(db);
        var session = await AvengerSession.PlayAsync(db, Ct);
        var balances = await world.BalancesAsync();
        var lifetimes = await world.LifetimesAsync();
        Assert.Contains(lifetimes, line => line.StartsWith(string.Create(CultureInfo.InvariantCulture, $"{session.Player.Id} 218 "), StringComparison.Ordinal));
        await world.AgeAsync(Forty);

        var summary = await world.Compactor().RunAsync("the tests", dryRun: false, Ct);

        Assert.True(summary.Verdict == CompactionVerdict.Done, summary.Refusal ?? string.Join("; ", summary.After?.FirstBooksViolations ?? []));
        Assert.Equal(
            string.Create(CultureInfo.InvariantCulture, $"1|{session.Middle}"),
            await db.ScalarAsync<string>("SELECT count(*) || '|' || max(id) FROM game.slot_spin WHERE game_id = 218"));
        Assert.Equal(balances, await world.BalancesAsync());
        Assert.Equal(lifetimes, await world.LifetimesAsync());
        Assert.Equal(
            string.Create(CultureInfo.InvariantCulture, $"2|{session.Middle}"),
            await db.ScalarAsync<string>("SELECT remaining || '|' || last_spin_id FROM game.slot_free_spin WHERE game_id = 218"));

        var report = await world.Reconciler().RunAsync(Ct);
        Assert.Empty(CompactionWorld.BooksViolations(report));
        Assert.DoesNotContain(
            report.Violations,
            violation => ((ReconciliationCheck[])[ReconciliationCheck.SlotFreeSpinsFollowTheirSpins, ReconciliationCheck.SlotFreeSpinsAreWhatTheLastSpinLeft, ReconciliationCheck.SlotSpinMovedWhatItSays]).Contains(violation.Check));
    }

    /// <summary>
    /// Hải Tặc's spins go as every slot's do (E7): a treasure hunt, a chain's free spins at ×2 with the reels they stuck, a pop, the game's newest
    /// kept. Not one balance or lifetime moves; the chain waits with its five spins, its stuck reels and its multiplier, and the reconciliation
    /// - of the chain's state too - says what it said before.
    /// </summary>
    [Fact]
    public async Task A_hai_tac_session_goes_whole_and_its_chain_waits_as_it_was()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CompactionWorld.PlayAsync(db);
        var session = await HaiTacSession.PlayAsync(db, Ct);
        var balances = await world.BalancesAsync();
        var lifetimes = await world.LifetimesAsync();
        Assert.Contains(lifetimes, line => line.StartsWith(string.Create(CultureInfo.InvariantCulture, $"{session.Player.Id} 217 "), StringComparison.Ordinal));
        await world.AgeAsync(Forty);

        var summary = await world.Compactor().RunAsync("the tests", dryRun: false, Ct);

        Assert.True(summary.Verdict == CompactionVerdict.Done, summary.Refusal ?? string.Join("; ", summary.After?.FirstBooksViolations ?? []));
        Assert.Equal(
            string.Create(CultureInfo.InvariantCulture, $"1|{session.Pop}"),
            await db.ScalarAsync<string>("SELECT count(*) || '|' || max(id) FROM game.slot_spin WHERE game_id = 217"));
        Assert.Equal(balances, await world.BalancesAsync());
        Assert.Equal(lifetimes, await world.LifetimesAsync());
        Assert.Equal(
            string.Create(CultureInfo.InvariantCulture, $"5|{session.FreeThird}|6|2"),
            await db.ScalarAsync<string>("SELECT remaining || '|' || last_spin_id || '|' || sticky_reels || '|' || multiplier FROM game.slot_free_spin WHERE game_id = 217"));

        var report = await world.Reconciler().RunAsync(Ct);
        Assert.Empty(CompactionWorld.BooksViolations(report));
        Assert.DoesNotContain(
            report.Violations,
            violation => ((ReconciliationCheck[])[ReconciliationCheck.SlotFreeSpinsFollowTheirSpins, ReconciliationCheck.SlotFreeSpinsAreWhatTheLastSpinLeft,
                ReconciliationCheck.SlotSpinMovedWhatItSays, ReconciliationCheck.SlotChainPlaysAsItsStateSays]).Contains(violation.Check));
    }

    /// <summary>
    /// A spin kept past its gamble is never gambled a second time. Here A's win is the game's newest spin - kept - and A's lost
    /// gamble is not the game's newest gamble (B's came after): the gamble goes, by its own table's rule alone, and the win stays.
    /// A asks X2 of it again: nothing to gamble - a win is gambled only within a day of its spin (review of B9; a rule reading
    /// whether the spin is still there would leave an unfinished run's gambles overdue, and every later run refused).
    /// </summary>
    [Fact]
    public async Task A_win_kept_past_its_compacted_gamble_is_never_gambled_twice()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CompactionWorld.PlayAsync(db);
        var slots = await SlotWorld.CreateAsync(db, Ct);
        Assert.NotNull(await new GameSwitchStore(db.App).SetAsync(BigSlotSession.Game, open: true, "the tests", "open for the tests", Ct));
        var draws = new Draws();
        var gambles = new SlotGambleStore(db.App, db.Ledger, TimeProvider.System, draws, SlotWorld.SignUpClosed, TimeSpan.Zero);
        var a = await slots.Players.PlayerAsync(10_000_000, Ct);
        var b = await slots.Players.PlayerAsync(10_000_000, Ct);

        // B wins first; A wins after - the game's newest spin - and gambles it, lost; then B gambles his, won, and stops.
        var bSpin = await AcesAsync(slots, b);
        var aSpin = await AcesAsync(slots, a);
        draws.Lose();
        var aGamble = (await gambles.PickAsync(new SlotGambleOrder(await gambles.NextGambleIdAsync(Ct), a.Id, a.LoginId, BigSlotSession.Game), Ct)).Picked!;
        Assert.False(aGamble.Won);
        var bGamble = (await gambles.PickAsync(new SlotGambleOrder(await gambles.NextGambleIdAsync(Ct), b.Id, b.LoginId, BigSlotSession.Game), Ct)).Picked!;
        Assert.NotNull(await gambles.CollectAsync(b.Id, BigSlotSession.Game, SlotGambleCollector.Player, Ct));
        Assert.True(aGamble.GambleId < bGamble.GambleId && bSpin < aSpin);
        var balances = await world.BalancesAsync();
        await world.AgeAsync(Forty);

        var summary = await world.Compactor().RunAsync("the tests", dryRun: false, Ct);

        Assert.True(summary.Verdict == CompactionVerdict.Done, summary.Refusal ?? string.Join("; ", summary.After?.FirstBooksViolations ?? []));
        Assert.Equal(aSpin.ToString(CultureInfo.InvariantCulture), await db.ScalarAsync<string>("SELECT string_agg(id::text, ',') FROM game.slot_spin WHERE game_id = 204"));
        Assert.Equal(bGamble.GambleId.ToString(CultureInfo.InvariantCulture), await db.ScalarAsync<string>("SELECT string_agg(id::text, ',' ORDER BY id) FROM game.slot_gamble"));
        Assert.Equal(balances, await world.BalancesAsync());
        Assert.Equal(
            SlotGambleRefusal.NothingToGamble,
            (await gambles.AimAsync(new SlotGambleOrder(await gambles.NextGambleIdAsync(Ct), a.Id, a.LoginId, BigSlotSession.Game), Ct)).Refusal);
        Assert.Empty(CompactionWorld.BooksViolations(await world.Reconciler().RunAsync(Ct)));
    }

    /// <summary>
    /// A first pick asked again with its aim once the compaction took its gamble (B5, THIET-KE-P7B §3): the aim keeps the gamble's
    /// id and the win, the key (sl:x2:start:&lt;id&gt;) went with the gamble, and the win's spin - the game's newest - is kept, so the
    /// row fits again under its old id: the win would be gambled a second time. The transaction sees that a batch of gambles reached
    /// the id and refuses: nothing written. A new win is gambled.
    /// </summary>
    [Fact]
    public async Task A_first_pick_asked_again_with_its_aim_after_its_gamble_was_compacted_is_refused()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CompactionWorld.PlayAsync(db);
        var slots = await SlotWorld.CreateAsync(db, Ct);
        Assert.NotNull(await new GameSwitchStore(db.App).SetAsync(BigSlotSession.Game, open: true, "the tests", "open for the tests", Ct));
        var draws = new Draws();
        var gambles = new SlotGambleStore(db.App, db.Ledger, TimeProvider.System, draws, SlotWorld.SignUpClosed, TimeSpan.Zero);
        var a = await slots.Players.PlayerAsync(10_000_000, Ct);
        var b = await slots.Players.PlayerAsync(10_000_000, Ct);

        // As above: A's win is the game's newest spin, A's gamble of it is lost, and B's gamble comes after it.
        await AcesAsync(slots, b);
        await AcesAsync(slots, a);
        var aim = await gambles.AimAsync(new SlotGambleOrder(await gambles.NextGambleIdAsync(Ct), a.Id, a.LoginId, BigSlotSession.Game), Ct);
        draws.Lose();
        Assert.False((await gambles.PickAsync(aim, Ct)).Picked!.Won);
        Assert.NotNull((await gambles.PickAsync(new SlotGambleOrder(await gambles.NextGambleIdAsync(Ct), b.Id, b.LoginId, BigSlotSession.Game), Ct)).Picked);
        Assert.NotNull(await gambles.CollectAsync(b.Id, BigSlotSession.Game, SlotGambleCollector.Player, Ct));
        await world.AgeAsync(Forty);
        var summary = await world.Compactor().RunAsync("the tests", dryRun: false, Ct);
        Assert.True(summary.Verdict == CompactionVerdict.Done, summary.Refusal ?? string.Join("; ", summary.After?.FirstBooksViolations ?? []));
        Assert.Equal(0L, await db.ScalarAsync<long>($"SELECT count(*) FROM game.slot_gamble WHERE id = {aim.Order.NewGambleId}"));
        var balances = await world.BalancesAsync();
        var transactions = await world.TransactionsAsync();

        var again = await gambles.PickAsync(aim, Ct);

        Assert.Equal(SlotGambleRefusal.Compacted, again.Refusal);
        Assert.Equal(balances, await world.BalancesAsync());
        Assert.Equal(transactions, await world.TransactionsAsync());
        Assert.Equal(1L, await db.ScalarAsync<long>("SELECT count(*) FROM game.slot_gamble"));
        Assert.Empty(CompactionWorld.BooksViolations(await world.Reconciler().RunAsync(Ct)));

        // A new win, a new gamble: its id is past every one the compaction took.
        await AcesAsync(slots, a);
        Assert.NotNull((await gambles.PickAsync(new SlotGambleOrder(await gambles.NextGambleIdAsync(Ct), a.Id, a.LoginId, BigSlotSession.Game), Ct)).Picked);
    }

    /// <summary>Five aces on line 0 at stake 100, ordered as an operator orders it: a win of 15,000; the spin's id.</summary>
    private static async Task<long> AcesAsync(SlotWorld slots, TestPlayer player)
    {
        await slots.OrderAsync(player, BigSlotSession.Game, [7, 6, 8, 8, 8, 5, 5, 5, 5, 5, 7, 6, 8, 8, 8], Ct);
        var taken = (await slots.SpinAsync(player, BigSlotSession.Game, 100, [.. Enumerable.Range(0, 25)], Ct)).Taken!;
        Assert.Equal(15_000, taken.Paid);
        return taken.SpinId;
    }

    /// <summary>The picks' draws: a win unless a loss was asked for.</summary>
    private sealed class Draws : IRandomSource
    {
        private readonly Queue<int> _draws = new();

        public void Lose() => _draws.Enqueue(1);

        public int NextBelow(int exclusiveMax) => _draws.TryDequeue(out var draw) ? draw % exclusiveMax : 0;
    }
}
