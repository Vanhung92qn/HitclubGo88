using Games.Slots.Cc30;
using Games.Slots.OngDo;
using Platform.Infrastructure.Games.Slots.Cc30;
using Platform.Infrastructure.Ledger;
using Platform.Ledger.Tests.Correctness;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.Cc30Slot;

/// <summary>
/// Ông Đồ through the family's session store (docs/THIET-KE-SLOT-CC30.md §16.3–§16.5, step D), on real PostgreSQL as the runtime
/// role: each bet level's ribbon is read in the paid spin's transaction and written with the step, in its transaction — the ribbon
/// and the money go or stay together, a level's spin slides only that level's ribbon, the free game's last spin leaves a fresh one,
/// and a step read again shows the ribbons it showed then.
/// </summary>
public sealed class OngDoSessionStoreTests(PostgresFixture fixture)
{
    private const long Funds = 100_000_000;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public static TheoryData<LedgerFaultPoint> EveryFaultPoint => new(Enum.GetValues<LedgerFaultPoint>());

    [Fact]
    public async Task Each_paid_spin_slides_its_own_levels_ribbon_and_the_frame_tells_every_level_as_the_database_holds_it()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await Cc30SlotWorld.CreateAsync(db, Ct, gameId: OngDoGame.Gid);
        var player = await world.Players.PlayerAsync(Funds, Ct);

        for (var spin = 0; spin < 12; spin++)
        {
            var level = spin % 3 == 2 ? 2 : 1;
            var before = await CarriesAsync(db, player.Id);
            var played = await world.SpinAsync(player, $"{level}0", Ct);
            var shown = OngDoGame.ReadShown(played.Shown);
            var after = await CarriesAsync(db, player.Id);

            AssertSlid(OngDoGame.CarryOf(before, level).Roll, OngDoGame.CarryOf(after, level).Roll);
            Assert.Equal(shown.Spin.Roll, OngDoGame.CarryOf(after, level).Roll);
            Assert.Equal(OngDoGame.RollsOf(after), shown.After.Rolls);                         // abro: every level as it now stands
            Assert.Equal(OngDoGame.CarryOf(before, 3 - level).Roll, OngDoGame.CarryOf(after, 3 - level).Roll);
            if (!played.Finished)
            {
                var steps = await world.PlayOutAsync(player, 0, Ct);
                Assert.All(steps.SkipLast(1), step => Assert.Equal(shown.Spin.Roll, OngDoGame.ReadShown(step.Shown).After.Rolls[level - 1]));
                var last = OngDoGame.ReadShown(steps[^1].Shown);
                Assert.Equal(last.NextRoll, OngDoGame.CarryOf(await CarriesAsync(db, player.Id), level).Roll);
            }
        }

        Assert.Equal(2, await db.ScalarAsync<long>($"SELECT count(*) FROM game.cc30_slot_carry WHERE player_id = {player.Id} AND game_id = {OngDoGame.Gid}"));
        Assert.True(await world.AssertBooksBalanceAsync() >= 12);
    }

    [Fact]
    public async Task An_order_with_no_gold_to_take_sends_one_in_unseen_and_waits_for_the_spin_that_takes_it()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await Cc30SlotWorld.CreateAsync(db, Ct, gameId: OngDoGame.Gid);
        var player = await world.Players.PlayerAsync(Funds, Ct);

        // A level never played starts with no gold: the order sends one in, at cell 6, and stays waiting — where the operator sees it,
        // and may cancel it — for the next spin.
        await world.OrderAsync(player, OngDoOrders.FreeGame, JackpotTier.Major);
        var planted = await world.SpinAsync(player, "10", Ct);
        Assert.True(planted.Finished);
        Assert.True(OngDoGame.CarryOf(await CarriesAsync(db, player.Id), 1).Roll[BonusRoll.Length - 1].IsGold);
        Assert.Equal(2, await db.ScalarAsync<short>($"SELECT outcome_from FROM game.cc30_slot_session WHERE id = {planted.SessionId}"));
        Assert.Equal("1:", await db.ScalarAsync<string>($"SELECT status || ':' || coalesce(applied_session_id::text, '') FROM game.cc30_slot_force WHERE player_id = {player.Id}"));

        // The level's next spin takes the gold over reel 5: the order is applied to the session it opens.
        var opened = await world.SpinAsync(player, "10", Ct);
        Assert.False(opened.Finished);
        Assert.Contains(OngDoGame.ReadShown(opened.Shown).Spin.Taken, taken => taken.Reel == 5 && taken.Cell.IsGold);
        Assert.Equal(2, await db.ScalarAsync<short>($"SELECT outcome_from FROM game.cc30_slot_session WHERE id = {opened.SessionId}"));
        Assert.Equal($"2:{opened.SessionId}", await db.ScalarAsync<string>($"SELECT status || ':' || applied_session_id FROM game.cc30_slot_force WHERE player_id = {player.Id}"));

        // Its free game pops Hũ Lộc of the level, which goes back to its seed.
        var steps = await world.PlayOutAsync(player, 0, Ct);
        var seed = OngDoGame.Pools.Seed(JackpotTier.Major, OngDoGame.Ladder.Of("10")!.Value);
        Assert.Contains(steps, step => step.JackpotTier == JackpotTier.Major && step.JackpotWon >= seed);
        Assert.Equal(seed, await world.PoolAsync(1, JackpotTier.Major, Ct));
        await world.AssertBooksBalanceAsync();
    }

    [Fact]
    public async Task An_order_cancelled_once_its_gold_is_in_leaves_the_gold_to_the_draw()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await Cc30SlotWorld.CreateAsync(db, Ct, gameId: OngDoGame.Gid);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        await world.OrderAsync(player, OngDoOrders.FreeGame, JackpotTier.Grand);
        var planted = await world.SpinAsync(player, "10", Ct);
        var sent = OngDoGame.CarryOf(await CarriesAsync(db, player.Id), 1).Roll;
        Assert.True(sent[BonusRoll.Length - 1].IsGold);

        // Cancelled as the admin page cancels it (V282 admin_cancel_cc30_slot_orders): nothing of it is left to play.
        await using (var cancel = db.Admin.CreateCommand($"UPDATE game.cc30_slot_force SET status = 3 WHERE player_id = {player.Id} AND status = 1"))
        {
            Assert.Equal(1, await cancel.ExecuteNonQueryAsync(Ct));
        }

        var next = await world.SpinAsync(player, "10", Ct);
        Assert.Equal(1, await db.ScalarAsync<short>($"SELECT outcome_from FROM game.cc30_slot_session WHERE id = {next.SessionId}"));
        AssertSlid(sent, OngDoGame.ReadShown(next.Shown).Spin.Roll);
        Assert.Equal("3:", await db.ScalarAsync<string>($"SELECT status || ':' || coalesce(applied_session_id::text, '') FROM game.cc30_slot_force WHERE player_id = {player.Id}"));
        Assert.NotEqual(planted.SessionId, next.SessionId);
        if (!next.Finished)
        {
            await world.PlayOutAsync(player, 0, Ct);
        }

        await world.AssertBooksBalanceAsync();
    }

    [Fact]
    public async Task A_command_sent_again_is_answered_with_the_ribbons_its_step_showed()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await Cc30SlotWorld.CreateAsync(db, Ct, gameId: OngDoGame.Gid);
        var player = await world.Players.PlayerAsync(Funds, Ct);

        var order = await world.SpinOrderAsync(player, "10", Ct);
        var first = (await world.Store.SpinAsync(order, Ct)).Played!;
        if (!first.Finished)
        {
            await world.PlayOutAsync(player, 0, Ct);
        }

        var later = await world.SpinAsync(player, "10", Ct);
        if (!later.Finished)
        {
            await world.PlayOutAsync(player, 0, Ct);
        }

        // Read back from its jsonb (keys reordered, spaces added): what it tells is the same.
        var again = (await world.Store.SpinAsync(order, Ct)).Played!;
        Assert.Equal(Told(first.Shown), Told(again.Shown));
        Assert.Equal(OngDoGame.ReadShown(first.Shown).Spin.Roll, OngDoGame.ReadShown(again.Shown).After.Rolls[0]);
        Assert.NotEqual(OngDoGame.CarryOf(await CarriesAsync(db, player.Id), 1).Roll, OngDoGame.ReadShown(again.Shown).After.Rolls[0]);
    }

    [Theory]
    [MemberData(nameof(EveryFaultPoint))]
    public async Task A_paid_spin_killed_anywhere_moves_its_ribbon_with_its_money_and_once(LedgerFaultPoint point)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await Cc30SlotWorld.CreateAsync(db, Ct, gameId: OngDoGame.Gid);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        await world.OrderAsync(player, OngDoOrders.Nothing, null);
        await world.SpinAsync(player, "10", Ct);
        var before = OngDoGame.CarryOf(await CarriesAsync(db, player.Id), 1);
        var funds = await world.BalanceAsync(player.Main, Ct);

        var order = await world.SpinOrderAsync(player, "10", Ct);
        var fault = new OneShotFault(point, async (connection, ct) => await Backends.TerminateAsync(db.Admin, connection.ProcessID, ct));
        db.Ledger.FaultInjector = fault.InjectAsync;
        Cc30SlotResult? first = null;
        try
        {
            first = await world.Store.SpinAsync(order, Ct);
        }
        catch (Exception ex) when (ex is not Xunit.Sdk.XunitException)
        {
            // Killed: neither its money nor its ribbon moved.
            Assert.Equal(funds, await world.BalanceAsync(player.Main, Ct));
            Assert.Equal(before, OngDoGame.CarryOf(await CarriesAsync(db, player.Id), 1));
        }

        Assert.True(fault.Fired, $"The ledger never reached {point}.");
        db.Ledger.FaultInjector = null;
        var played = (first ?? await world.Store.SpinAsync(order, Ct)).Played!;
        var after = OngDoGame.CarryOf(await CarriesAsync(db, player.Id), 1);

        // Applied once: the ribbon slid one cell from where it stood, whatever attempt applied it, and the step shows it so.
        AssertSlid(before.Roll, after.Roll);
        Assert.Equal(OngDoGame.ReadShown(played.Shown).Spin.Roll, after.Roll);
        Assert.Equal(funds - 1_000 + played.Paid, await world.BalanceAsync(player.Main, Ct));
    }

    /// <summary>What the player carries of Ông Đồ, as the database holds it.</summary>
    private static async Task<Cc30SlotCarries> CarriesAsync(TestDatabase db, long playerId)
    {
        var rows = await db.ScalarAsync<string>(
            $"SELECT coalesce(string_agg(bet_level || '=' || state::text, '\n' ORDER BY bet_level), '') FROM game.cc30_slot_carry WHERE player_id = {playerId} AND game_id = {OngDoGame.Gid}");
        var carries = new Dictionary<int, string>();
        foreach (var row in rows.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var at = row.IndexOf('=', StringComparison.Ordinal);
            carries.Add(int.Parse(row[..at], System.Globalization.CultureInfo.InvariantCulture), row[(at + 1)..]);
        }

        return new Cc30SlotCarries(carries);
    }

    /// <summary>What a step's frame is built from, written out: its cells, its ribbon, every level's ribbon, the next one.</summary>
    private static string Told(string shown)
    {
        var read = OngDoGame.ReadShown(shown);
        return $"{read.Command}|{string.Join(',', read.Spin.Matrix)}|{read.Spin.Roll}|{string.Join(',', read.After.Rolls)}|{read.NextRoll}|{read.After.Free?.Left}";
    }

    /// <summary>The ribbon <paramref name="after"/> is <paramref name="before"/> slid one cell: nothing seen changed.</summary>
    private static void AssertSlid(BonusRoll before, BonusRoll after) =>
        Assert.Equal(before.Cells.Skip(1), after.Cells.Take(BonusRoll.Length - 1));
}
