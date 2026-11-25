using System.Globalization;
using Games.Slots.Cc30;
using Games.Slots.NaTra;
using Platform.Core.Ledger;
using Platform.Infrastructure.Games.Slots.Cc30;
using Platform.Infrastructure.Ledger.Compaction;
using Platform.Ledger.Tests.Cc30Slot;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.Compaction;

/// <summary>
/// The cc30 slot family's sessions in the ledger compaction and the statistics (V281): over 30 days a finished session goes whole —
/// its steps, the operator's order it applied, every ledger transaction that names it; the game's newest session is kept, and an open
/// one is never touched. Not one balance moves, pools included, and not one player's lifetime changes by a coin.
/// </summary>
public sealed class Cc30SlotCompactionTests(PostgresFixture fixture)
{
    private const long Funds = 10_000_000;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Sessions_over_thirty_days_go_whole_the_newest_and_the_open_stay_and_no_balance_or_lifetime_moves()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CompactionWorld.PlayAsync(db);
        var game = await Cc30SlotWorld.CreateAsync(db, Ct);

        // A paid spin that pays nothing; a pick that pops Xích Hỏa; Đại Chiến and Luyện Công to their end — each on an order.
        var loser = await game.Players.PlayerAsync(Funds, Ct);
        await game.OrderAsync(loser, NaTraOrders.Nothing, null);
        var lost = await game.SpinAsync(loser, "55", Ct);
        Assert.True(lost.Finished);
        var picker = await game.Players.PlayerAsync(Funds, Ct);
        await game.OrderAsync(picker, NaTraOrders.JackpotPick, JackpotTier.Mini);
        await game.SpinAsync(picker, "35", Ct);
        var picks = await game.PlayOutAsync(picker, 0, Ct);
        Assert.Equal(JackpotTier.Mini, picks[^1].JackpotTier);
        var fighter = await game.Players.PlayerAsync(Funds, Ct);
        await game.OrderAsync(fighter, NaTraOrders.FreeOption, null);
        await game.SpinAsync(fighter, "55", Ct);
        var fights = await game.PlayOutAsync(fighter, 1, Ct);
        var trainer = await game.Players.PlayerAsync(Funds, Ct);
        await game.OrderAsync(trainer, NaTraOrders.FreeOption, null);
        await game.SpinAsync(trainer, "55", Ct);
        var training = await game.PlayOutAsync(trainer, 2, Ct);

        // Open, waiting for its option: never compacted. The newest, finished: kept.
        var waiter = await game.Players.PlayerAsync(Funds, Ct);
        await game.OrderAsync(waiter, NaTraOrders.FreeOption, null);
        var open = await game.SpinAsync(waiter, "55", Ct);
        Assert.False(open.Finished);
        var last = await game.Players.PlayerAsync(Funds, Ct);
        await game.OrderAsync(last, NaTraOrders.Nothing, null);
        var newest = await game.SpinAsync(last, "11", Ct);

        var balances = await world.BalancesAsync();
        var lifetimes = await world.LifetimesAsync();
        Assert.Contains(lifetimes, line => line.StartsWith(string.Create(CultureInfo.InvariantCulture, $"{picker.Id} {NaTraGame.Gid} 1 0 "), StringComparison.Ordinal));
        var pools = await PoolsAsync(db);
        await world.AgeAsync(TimeSpan.FromDays(40));

        var summary = await world.Compactor().RunAsync("the tests", dryRun: false, Ct);

        Assert.True(summary.Verdict == CompactionVerdict.Done, summary.Refusal ?? string.Join("; ", summary.After?.FirstBooksViolations ?? []));
        var compacted = summary.Compacted.Single(kind => kind.ReferenceKind == LedgerReferenceKind.Cc30SlotSession);
        Assert.Equal("cc30slot", compacted.Game);
        Assert.Equal(4L, compacted.Rounds);
        Assert.Equal(4L, compacted.RowsDeleted["game.cc30_slot_session"]);
        Assert.Equal(4L + picks.Count + fights.Count + training.Count, compacted.RowsDeleted["game.cc30_slot_step"]);
        Assert.Equal(4L, compacted.RowsDeleted["game.cc30_slot_force"]);
        Assert.Equal(balances, await world.BalancesAsync());
        Assert.Equal(lifetimes, await world.LifetimesAsync());
        Assert.Equal(pools, await PoolsAsync(db));

        Assert.Equal(
            string.Create(CultureInfo.InvariantCulture, $"{open.SessionId},{newest.SessionId}"),
            await db.ScalarAsync<string>("SELECT string_agg(id::text, ',' ORDER BY id) FROM game.cc30_slot_session"));
        Assert.Equal(0L, await db.ScalarAsync<long>(string.Create(CultureInfo.InvariantCulture, $"""
            SELECT count(*) FROM ledger.transaction
             WHERE reference_kind = {LedgerReferenceKind.Cc30SlotSession} AND reference_id NOT IN ({open.SessionId}, {newest.SessionId})
            """)));
        Assert.Equal(2L, await db.ScalarAsync<long>("SELECT count(*) FROM game.cc30_slot_force"));
        Assert.Empty(CompactionWorld.BooksViolations(await world.Reconciler().RunAsync(Ct)));

        // A step of a compacted session sent again moves nothing: its session is gone, and its player has none open.
        Assert.Equal(Cc30SlotRefusal.NoSession, (await game.StepAsync(fighter, PlayCommand.FreeSpin, 0, Ct, fights[^1].CommandId)).Refusal);
        Assert.Equal(balances[fighter.Main.Value], await game.BalanceAsync(fighter.Main, Ct));

        // The open session plays on after it: its option, its spins, its money.
        var after = await game.PlayOutAsync(waiter, 1, Ct);
        Assert.True(after[^1].Finished);
    }

    /// <summary>A session's state holds what is still to come — a pick's winner and the order of its reveals (Q8): the roles that read sessions for the statistics read their money only.</summary>
    [Fact]
    public async Task The_roles_that_read_a_session_for_the_statistics_cannot_read_its_state()
    {
        await using var db = await fixture.CreateDatabaseAsync();

        foreach (var role in new[] { "ledger_compactor", "admin_board_reader" })
        {
            // The board's reader owns the admin's slot section (the owner's P8): its steps' shown for the replay (V470,
            // game.slot_admin_seen leaves out what an open session still holds) and a session's state for game.slot_admin_ahead (V474).
            // The backoffice reaches both only through those SECURITY DEFINER functions. The compactor reads neither.
            var reader = role == "admin_board_reader";
            Assert.Equal(reader, await db.ScalarAsync<bool>($"SELECT has_column_privilege('{role}', 'game.cc30_slot_session', 'state', 'SELECT')"));
            Assert.True(await db.ScalarAsync<bool>($"SELECT has_column_privilege('{role}', 'game.cc30_slot_session', 'won', 'SELECT')"), role);
            Assert.Equal(reader, await db.ScalarAsync<bool>($"SELECT has_column_privilege('{role}', 'game.cc30_slot_step', 'shown', 'SELECT')"));
        }
    }

    /// <summary>Every pool of the family by its row, what it holds.</summary>
    private static async Task<string> PoolsAsync(TestDatabase db) =>
        await db.ScalarAsync<string>($"""
            SELECT string_agg(p.id || ':' || coalesce(a.balance, 0), ' ' ORDER BY p.id)
              FROM game.cc30_slot_pool AS p
              LEFT JOIN ledger.account AS a ON a.kind = {(short)AccountKind.Cc30SlotJackpot} AND a.owner_id = p.id
            """);
}
