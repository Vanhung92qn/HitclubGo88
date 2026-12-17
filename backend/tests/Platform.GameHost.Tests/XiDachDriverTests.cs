using System.Globalization;
using Games.XiDach;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Platform.Core.Time;
using Platform.GameHost.Games.Cc30;
using Platform.GameHost.Games.TaiXiu;
using Platform.GameHost.Games.XiDach;
using Platform.GameHost.Games.XiDach.AutoDrawTo21;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games.Crowd;
using Platform.Infrastructure.Games.XiDach;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.XiDach;

namespace Platform.GameHost.Tests;

/// <summary>
/// Xì Dách's driver over real PostgreSQL. Across a deploy (docs/THIET-KE-VONG-DOI-DU-LIEU.md §12): a host of the code before V501 opens rounds
/// their table does not name, under its lease until it gives the lease up. The driver that takes the lease next must find each of them, drive
/// it to its end and open the next. At every table, the only kind left (cleanup 2D-solo): "chống non" at its moment, and the guests at the
/// opening. Stepped by hand; the rounds' times moved instead of waited for.
/// </summary>
public sealed class XiDachDriverTests(PostgresFixture fixture)
{
    private const long Funds = 10_000_000;

    private static readonly BusinessCalendar Calendar = BusinessCalendar.FromTimeZoneId(BusinessCalendar.DefaultTimeZoneId);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_round_the_code_before_V501_opened_is_driven_to_its_end_by_the_driver_that_takes_the_lease_and_the_next_opens()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await XiDachWorld.CreateAsync(db, Ct);
        var old = await world.LeaseAsync(cancellationToken: Ct);
        var table = await world.PublicTableAsync(cancellationToken: Ct);
        await world.SeatedAsync(table, Funds, Ct);

        // After the migration, a host of the old code opens a round: its table does not name it.
        var round = await XiDachBeforeV501.OpenAsync(world, old, table, Ct);
        Assert.Null(await XiDachBeforeV501.LatestAsync(db, table));

        // Its drain offers the lease; a driver of this code takes it, and the table names its round before the first look.
        Assert.True(await world.Store.OfferLeaseAsync(old, Ct));
        using var gate = new DatabaseGate(RealtimeMetrics.Unread, TimeProvider.System);
        var driver = Driver(world, gate, "host-b");
        var lease = await driver.TakeLeaseAsync(Ct);
        Assert.NotNull(lease);
        Assert.Equal(round, await XiDachBeforeV501.LatestAsync(db, table));

        // Its betting over with no stake in it, the driver ends it empty ...
        await world.ShiftAsync(round, TimeSpan.FromMinutes(1), Ct);
        await driver.StepAsync(lease, Ct);
        Assert.Equal(XiDachRoundStatus.Empty, (await world.RoundAsync(round, Ct)).Status);

        // ... and, its end over, opens the table's next round and names it.
        await world.ShiftAsync(round, TimeSpan.FromMinutes(1), Ct);
        await driver.StepAsync(lease, Ct);
        var next = await NewestAsync(db, table);
        Assert.True(next > round);
        Assert.Equal(XiDachRoundStatus.Betting, (await world.RoundAsync(next, Ct)).Status);
        Assert.Equal(next, await XiDachBeforeV501.LatestAsync(db, table));
    }

    [Fact]
    public async Task The_driver_draws_chong_non_once_the_round_reaches_auto_draw_at_before_the_dealers_turn()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await XiDachWorld.CreateAsync(db, Ct);
        using var gate = new DatabaseGate(RealtimeMetrics.Unread, TimeProvider.System);

        // The player: 2♥ 4♣ (6) · the dealer: 9♠ 6♦; then 10♣ for the player's "chống non" to 16.
        var deck = new ScriptedDeck("2C", "9B", "4H", "6R", "MH");
        var driver = Driver(world, gate, "host-a", deck);
        var lease = await driver.TakeLeaseAsync(Ct);
        Assert.NotNull(lease);
        var table = await world.PublicTableAsync(cancellationToken: Ct);
        var player = await world.SeatedAsync(table, Funds, Ct);
        Assert.Equal(XiDachAnswer.Done, await world.Store.SetAutoDrawAsync(player.Id, enabled: true, 16, Ct));
        var round = await world.BettingAsync(lease, table, Ct);
        Assert.Equal(XiDachAnswer.Done, await world.BetAsync(round, table, player, "a", XiDachWorld.MainBet(5_000)));

        // Its betting over, the driver deals ...
        await world.ShiftAsync(round, TimeSpan.FromSeconds(20), Ct);
        await driver.StepAsync(lease, Ct);
        Assert.Equal(XiDachRoundStatus.Drawing, (await world.RoundAsync(round, Ct)).Status);

        // ... and 20 s on — past auto_draw_at (17 s after the deal), short of host_at (23 s) — draws the hand to 16, the round still drawing.
        await world.ShiftAsync(round, TimeSpan.FromSeconds(20), Ct);
        await driver.StepAsync(lease, Ct);
        var drawing = await world.RoundAsync(round, Ct);
        Assert.Equal(XiDachRoundStatus.Drawing, drawing.Status);
        var hand = Assert.Single(drawing.Hands);
        Assert.True(hand.AutoDrawn);
        Assert.Equal(["2C", "4H", "MH"], hand.Cards.Select(card => card.Code));
        Assert.Equal(0, deck.Left);
    }

    [Fact]
    public async Task The_driver_opens_a_round_with_guests_beside_the_player_seated_at_its_table()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await XiDachWorld.CreateAsync(db, Ct);
        for (var name = 1; name <= 60; name++)
        {
            await world.CrowdNameAsync("khach" + name.ToString(CultureInfo.InvariantCulture), Ct);
        }

        // The guests on, the game's seats given the crowd's sixty names; the names read as the driver's tidy step reads them.
        var options = XiDachBotOptions.FromConfiguration(
            new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { [$"{XiDachAutoDrawTo21Hosting.BotsSection}:Enabled"] = "true" }).Build(),
            XiDachAutoDrawTo21Hosting.BotsSection);
        var uses = CrowdUses.From(new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            [CrowdUses.ReserveKey] = "60",
            [$"{CrowdUses.UsesKey}:{XiDachWorld.GameId}:Seats:Size"] = "36",
            [$"{CrowdUses.UsesKey}:{XiDachWorld.GameId}:Seats:StayMinutes"] = CrowdNames.StintMinutes.ToString(CultureInfo.InvariantCulture),
        }).Build());
        var guests = new XiDachGuests(world.Store, XiDachWorld.GameId, options, uses, Calendar, new CryptoRandomSource());
        Assert.True(guests.Enabled);
        await guests.RefreshAsync(TimeProvider.System.GetUtcNow(), Ct);

        using var gate = new DatabaseGate(RealtimeMetrics.Unread, TimeProvider.System);
        var driver = Driver(world, gate, "host-a", guests: guests);
        var lease = await driver.TakeLeaseAsync(Ct);
        Assert.NotNull(lease);
        var table = await world.PublicTableAsync(cancellationToken: Ct);
        await world.SeatedAsync(table, Funds, Ct);

        // A player sits: the driver opens the table's round, and its planner seats at least one guest beside the player.
        await driver.StepAsync(lease, Ct);
        Assert.Equal(XiDachRoundStatus.Betting, (await world.RoundAsync(await NewestAsync(db, table), Ct)).Status);
        Assert.InRange(await db.ScalarAsync<long>($"SELECT count(*) FROM game.xidach_guest WHERE table_id = {table} AND left_at IS NULL"), 1L, 2L);
    }

    private static XiDachDriver Driver(XiDachWorld world, DatabaseGate gate, string host, ScriptedDeck? deck = null, XiDachGuests? guests = null)
    {
        var time = new FakeTimeProvider();
        var narrator = new XiDachAutoDrawTo21Narrator(
            world.Store,
            world.Db.Ledger,
            new DatabaseWork(world.Db.Ledger, time, gate),
            new Cc30Clock(time),
            time,
            NullLogger<XiDachAutoDrawTo21Narrator>.Instance);
        return new XiDachDriver(world.Store, deck ?? new ScriptedDeck(), narrator, time, NullLogger.Instance, host, LeaseTiming.Production, guests);
    }

    private static Task<long> NewestAsync(TestDatabase db, long tableId) =>
        db.ScalarAsync<long>($"SELECT max(id) FROM game.xidach_round WHERE table_id = {tableId}");
}
