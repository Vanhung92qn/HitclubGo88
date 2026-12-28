using Games.Slots;
using Games.Slots.KhungLong;
using Games.Slots.Witcher;
using Platform.Core.Time;
using Platform.Infrastructure.Games.Slots;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.Slots;

/// <summary>
/// The slots' popups with their virtual board (docs/THIET-KE-SLOT-LON.md §19, VH1, VT1, VH3) on real PostgreSQL: every slot game's
/// board is on from V350; the jackpot history shows the board's pops up to now, newest first, a real pop among them by its time; the
/// top ranks the board's pops and big wins with the real spins, to its depth; the crowd's names, nobody else's; a board switched off
/// leaves the real spins alone once its switch is read again. No row is written for any of it.
/// </summary>
public sealed class SlotVirtualBoardStoreTests(PostgresFixture fixture)
{
    private const long Funds = 10_000_000;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_popups_show_the_virtual_board_among_the_real_spins_and_the_real_alone_once_it_is_off()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await SlotWorld.CreateAsync(db, Ct);
        await world.OpenAsync(SlotMachines.ThanTaiWildPopsGid, Ct);
        Assert.Equal(7L, await db.ScalarAsync<long>("SELECT count(*) FROM game.slot_virtual_board WHERE enabled AND changed_by = 'V350'"));
        await world.VirtualBoardOnAsync(SlotMachines.ThanTaiWildPopsGid, Ct);

        // The crowd: three names of kind 3.
        var crowd = new List<string>();
        for (var i = 0; i < 3; i++)
        {
            var one = await world.Players.PlayerAsync(0, Ct);
            Assert.Equal(1L, await db.ScalarAsync<long>($"WITH marked AS (UPDATE identity.player SET kind = 3 WHERE id = {one.Id} RETURNING 1) SELECT count(*) FROM marked"));
            crowd.Add(await db.ScalarAsync<string>($"SELECT display_name FROM identity.player WHERE id = {one.Id}"));
        }

        var clock = new SetClock(TimeProvider.System.GetUtcNow());
        var store = new SlotHistoryStore(db.App, new SlotVirtualBoards(db.App, clock, BusinessCalendar.FromTimeZoneId(BusinessCalendar.DefaultTimeZoneId)));
        var spins = await world.SpinCountAsync();

        var (pops, count) = await store.ReadPopsAsync(SlotMachines.ThanTaiWildPopsGid, 6, 0, Ct);
        var days = (clock.Now - new DateTimeOffset(SlotVirtualBoard.Epoch.ToDateTime(TimeOnly.MinValue), TimeSpan.FromHours(7))).TotalDays;
        Assert.InRange(count, days * SlotVirtualBoard.PopsPerDay.Sum() * 0.4, days * SlotVirtualBoard.PopsPerDay.Sum() * 1.8);
        Assert.Equal(6, pops.Count);
        Assert.Equal(pops.OrderByDescending(pop => pop.At), pops);
        Assert.All(pops, pop =>
        {
            Assert.True(pop.At <= clock.Now);
            Assert.Contains(pop.DisplayName, crowd);
            Assert.Equal("Nổ Hũ", pop.Description);
            Assert.Contains(pop.Stake, SlotMachines.Of(SlotMachines.ThanTaiWildPopsGid)!.Stakes);
        });

        // The generation-B history: the same pops, each with its grid and number, a page further on in the same order.
        var (shown, shownCount) = await store.ReadShownPopLinesAsync(SlotMachines.ThanTaiWildPopsGid, 6, 0, Ct);
        Assert.Equal(count, shownCount);
        Assert.Equal(pops.Select(pop => (pop.DisplayName, pop.Paid, pop.At)), shown.Select(pop => (pop.DisplayName, pop.JackpotWon, pop.At)));
        Assert.All(shown, pop => Assert.True(pop.SpinId > 0 && pop.Symbols.Count > 0));
        var (big, _) = await store.ReadShownBigPopLinesAsync(SlotMachines.ThanTaiWildPopsGid, 3, 3, Ct);
        Assert.Equal(shown.Skip(3).Select(pop => pop.SpinId), big.Select(pop => pop.SpinId));
        Assert.All(big, pop => Assert.True(pop.Lines is null && pop.FreeSpin is null));

        var (top, ranked) = await store.ReadTopAsync(SlotMachines.ThanTaiWildPopsGid, 6, 0, Ct);
        Assert.InRange(ranked, 6, SlotHistoryStore.RankingDepth);
        Assert.Equal(top.OrderByDescending(spin => spin.Paid), top);
        Assert.Equal(spins, await world.SpinCountAsync());

        // A real pop, after every virtual line: the newest of the history.
        var player = await world.Players.PlayerAsync(Funds, Ct);
        await world.OrderAsync(player, SlotMachines.ThanTaiWildPopsGid, null, Ct);
        int[] lines = [.. Enumerable.Range(0, SlotMachines.Of(SlotMachines.ThanTaiWildPopsGid)!.Lines.Count)];
        var popped = (await world.Store.SpinAsync(await world.SpinOrderAsync(player, SlotMachines.ThanTaiWildPopsGid, 100, lines, Ct), Ct)).Taken!;
        Assert.True(popped.Jackpot);
        var (afterPop, afterCount) = await store.ReadPopsAsync(SlotMachines.ThanTaiWildPopsGid, 6, 0, Ct);
        Assert.Equal(count + 1, afterCount);
        Assert.Equal((popped.JackpotWon, 100L), (afterPop[0].Paid, afterPop[0].Stake));
        Assert.DoesNotContain(afterPop[0].DisplayName, crowd);

        // Off: once the switch is read again, the real spins alone.
        await using (var off = db.Admin.CreateCommand($"UPDATE game.slot_virtual_board SET enabled = false WHERE game_id = {SlotMachines.ThanTaiWildPopsGid}"))
        {
            Assert.Equal(1, await off.ExecuteNonQueryAsync(Ct));
        }

        Assert.Equal(afterCount, (await store.ReadPopsAsync(SlotMachines.ThanTaiWildPopsGid, 6, 0, Ct)).Count);
        clock.Now += SlotVirtualBoards.SwitchFor + TimeSpan.FromSeconds(1);
        var (realPops, realCount) = await store.ReadPopsAsync(SlotMachines.ThanTaiWildPopsGid, 6, 0, Ct);
        Assert.Equal(1L, realCount);
        Assert.Equal(afterPop[0], Assert.Single(realPops));
        var (realTop, realRanked) = await store.ReadTopAsync(SlotMachines.ThanTaiWildPopsGid, 6, 0, Ct);
        Assert.Equal(1L, realRanked);
        Assert.DoesNotContain(realTop, spin => crowd.Contains(spin.DisplayName));
    }

    /// <summary>
    /// A version of the cc30 family (V1129): on from its migration, its pops up to now, newest first, taken by the crowd's names; none for a
    /// version without a jackpot; none once its switch is off.
    /// </summary>
    [Fact]
    public async Task A_cc30_slot_with_a_jackpot_has_virtual_pops_from_its_migration_until_it_is_switched_off()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await SlotWorld.CreateAsync(db, Ct);
        var one = await world.Players.PlayerAsync(0, Ct);
        await using (var kind = db.Admin.CreateCommand($"UPDATE identity.player SET kind = 3 WHERE id = {one.Id}"))
        {
            Assert.Equal(1, await kind.ExecuteNonQueryAsync(Ct));
        }

        var name = await db.ScalarAsync<string>($"SELECT display_name FROM identity.player WHERE id = {one.Id}");
        var clock = new SetClock(TimeProvider.System.GetUtcNow());
        var boards = new SlotVirtualBoards(db.App, clock, BusinessCalendar.FromTimeZoneId(BusinessCalendar.DefaultTimeZoneId));

        var pops = await boards.PopsAsync(WitcherGame.Gid, Ct);
        Assert.True(pops.Count >= 8, $"{pops.Count} pops: less than a page of the popup.");
        Assert.Equal(pops.OrderByDescending(pop => pop.At), pops);
        Assert.All(pops, pop => Assert.True(pop.At <= clock.Now && pop.Name == name && pop.Description == "GRAND"));
        Assert.Empty(await boards.PopsAsync(KhungLongGame.Gid, Ct));

        await using (var off = db.Admin.CreateCommand($"UPDATE game.slot_virtual_board SET enabled = false WHERE game_id = {WitcherGame.Gid}"))
        {
            Assert.Equal(1, await off.ExecuteNonQueryAsync(Ct));
        }

        clock.Now += SlotVirtualBoards.SwitchFor + TimeSpan.FromSeconds(1);
        Assert.Empty(await boards.PopsAsync(WitcherGame.Gid, Ct));
    }

    [Fact]
    public async Task Without_names_or_a_board_the_popups_are_the_real_spins_alone()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await SlotWorld.CreateAsync(db, Ct);
        var clock = new SetClock(TimeProvider.System.GetUtcNow());
        var calendar = BusinessCalendar.FromTimeZoneId(BusinessCalendar.DefaultTimeZoneId);

        // No crowd in this database: a board on, and nothing to show.
        Assert.Equal(0L, (await new SlotHistoryStore(db.App, new SlotVirtualBoards(db.App, clock, calendar)).ReadPopsAsync(SlotMachines.ThanTaiWildPopsGid, 6, 0, Ct)).Count);
        Assert.Equal(0L, (await new SlotHistoryStore(db.App).ReadTopAsync(SlotMachines.ThanTaiWildPopsGid, 6, 0, Ct)).Count);
        Assert.Equal(0L, await world.SpinCountAsync());
    }

    private sealed class SetClock(DateTimeOffset now) : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = now;

        public override DateTimeOffset GetUtcNow() => Now;
    }
}
