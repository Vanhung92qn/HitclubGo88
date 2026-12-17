using Npgsql;
using Platform.Infrastructure.Backoffice;
using Platform.Infrastructure.Tables;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.Tables;

/// <summary>
/// What the house paid into card rounds (V761; docs/cong/go88/HOP-DONG-CAO-RUA.md §18.4 row 9) as the admin reads it, as backoffice_app:
/// a round's own, and a day's and a stake's sums — with the part paid into the rounds no person was dealt into apart, as their rake is,
/// so that the day's numbers close: the people's and the bots' nets and the rake of the rounds a person was in sum to what the house
/// paid those rounds. The overview and the bots' day read it too.
/// </summary>
public sealed class CardHousePaidAdminTests(PostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_admin_reads_what_the_house_paid_a_round_a_day_and_a_stake_and_the_day_closes()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CardTableWorld.CreateAsync(db);
        await world.AsOwnerAsync($"UPDATE game.card_game SET house_bonus_stakes = 3 WHERE game_id = {CardTableWorld.Game}");
        var (ann, bob, cat, dan, eve) = (await world.PlayerAsync(), await world.PlayerAsync(), await world.PlayerAsync(), await world.PlayerAsync(), await world.PlayerAsync());
        await world.AsOwnerAsync($"UPDATE identity.player SET kind = 2 WHERE id IN ({ann.Id}, {dan.Id}, {eve.Id})");

        // A round of the bot ann and the people bob and cat: ann wins a base of 2,000 (40 of rake), cat lost it and is paid 3,000.
        // A round of the bots dan and eve alone: dan wins a base of 1,000 (20 of rake), eve lost it and is paid 2,000 (within the bound:
        // the two rounds paid apart, so that the day cannot mistake one for the other).
        var (_, peopled) = await world.HeldAsync(ann, bob, cat);
        Assert.IsType<MoneyOutcome<SettledRound, SettleRefusal>.Applied>(await world.Store.SettleAsync(
            new SettleRequest(world.Host, peopled, [new SeatSettlement(0, 1_960, 40, 1, 0), new SeatSettlement(1, -1_000, 0, 1, 0), new SeatSettlement(2, 2_000, 0, 1, 0)],
                2_000, 40, 1, new byte[] { 1 }, HousePaid: 3_000),
            Ct));
        var (_, staged) = await world.HeldAsync(dan, eve);
        Assert.IsType<MoneyOutcome<SettledRound, SettleRefusal>.Applied>(await world.Store.SettleAsync(
            new SettleRequest(world.Host, staged, [new SeatSettlement(0, 980, 20, 1, 0), new SeatSettlement(1, 1_000, 0, 1, 0)], 1_000, 20, 1, new byte[] { 2 }, HousePaid: 2_000),
            Ct));
        await using var backoffice = NpgsqlDataSource.Create(PostgresFixture.AsBackofficeRole(db.AppConnectionString));
        var now = TimeProvider.System.GetUtcNow();
        var (since, until) = (now.AddDays(-1), now.AddDays(1));

        var round = await new CardRoundsAdmin(backoffice).RoundAsync(peopled, Ct);
        var day = Assert.Single(await new CardStatsAdmin(backoffice).DaysAsync([new CardStatsDay(DateOnly.FromDateTime(now.UtcDateTime), since, until)], CardTableWorld.Game, Ct));
        var stake = Assert.Single(await new CardStatsAdmin(backoffice).StakesAsync(since, until, CardTableWorld.Game, Ct));

        Assert.Equal(3_000, round!.HousePaid);
        Assert.Equal((5_000L, 2_000L, 60L, 20L), (day.HousePaid, day.StagedHousePaid, day.Rake, day.StagedRake));
        Assert.Equal((1_000L, 1_960L), (day.PeopleNet, day.BotNet));
        Assert.Equal(day.HousePaid - day.StagedHousePaid, day.PeopleNet + day.BotNet + day.Rake - day.StagedRake);
        Assert.Equal((5_000L, 60L), (stake.HousePaid, stake.Rake));
    }

    /// <summary>
    /// The overview (CardTablesAdmin) and the bots' day (CardBotAdmin) read what the house paid as the day does, and count it once a
    /// round: two bots in each round, so that a sum over the bots' seats would read it twice; and the overview's numbers close.
    /// </summary>
    [Fact]
    public async Task The_overview_and_the_bots_day_read_what_the_house_paid_once_a_round_and_the_overview_closes()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CardTableWorld.CreateAsync(db);
        await world.AsOwnerAsync($"UPDATE game.card_game SET house_bonus_stakes = 3 WHERE game_id = {CardTableWorld.Game}");
        var (ann, bob, cat, dan, eve) = (await world.PlayerAsync(), await world.PlayerAsync(), await world.PlayerAsync(), await world.PlayerAsync(), await world.PlayerAsync());
        await world.AsOwnerAsync($"UPDATE identity.player SET kind = 2 WHERE id IN ({ann.Id}, {bob.Id}, {dan.Id}, {eve.Id})");

        // A round of the bots ann and bob and the person cat: ann wins a base of 2,000 (40 of rake), bob and cat lost 1,000 each and
        // cat is paid 3,000. A round of the bots dan and eve alone: dan wins a base of 1,000 (20 of rake), eve lost it and is paid 2,000.
        var (_, peopled) = await world.HeldAsync(ann, bob, cat);
        Assert.IsType<MoneyOutcome<SettledRound, SettleRefusal>.Applied>(await world.Store.SettleAsync(
            new SettleRequest(world.Host, peopled, [new SeatSettlement(0, 1_960, 40, 1, 0), new SeatSettlement(1, -1_000, 0, 1, 0), new SeatSettlement(2, 2_000, 0, 1, 0)],
                2_000, 40, 1, new byte[] { 1 }, HousePaid: 3_000),
            Ct));
        var (_, staged) = await world.HeldAsync(dan, eve);
        Assert.IsType<MoneyOutcome<SettledRound, SettleRefusal>.Applied>(await world.Store.SettleAsync(
            new SettleRequest(world.Host, staged, [new SeatSettlement(0, 980, 20, 1, 0), new SeatSettlement(1, 1_000, 0, 1, 0)], 1_000, 20, 1, new byte[] { 2 }, HousePaid: 2_000),
            Ct));
        await using var backoffice = NpgsqlDataSource.Create(PostgresFixture.AsBackofficeRole(db.AppConnectionString));
        var since = TimeProvider.System.GetUtcNow().AddDays(-1);

        var glance = Assert.Single(await new CardTablesAdmin(backoffice).GlanceAsync(since, Ct), g => g.GameId == CardTableWorld.Game);
        var bots = Assert.Single(await new CardBotAdmin(backoffice).DayAsync(since, Ct));
        var stagedDay = Assert.Single(await new CardBotAdmin(backoffice).StagedDayAsync(since, Ct));

        Assert.Equal((2L, 1L, 60L, 20L), (glance.Settled, glance.WithPeople, glance.Rake, glance.StagedRake));
        Assert.Equal((5_000L, 2_000L), (glance.HousePaid, glance.StagedHousePaid));
        Assert.Equal((2_000L, 960L), (glance.PeopleNet, glance.BotNet));
        Assert.Equal(glance.HousePaid - glance.StagedHousePaid, glance.PeopleNet + glance.BotNet + glance.Rake - glance.StagedRake);
        Assert.Equal(((short)CardTableWorld.Game, 1L, 2L, 960L, 40L, 3_000L), (bots.GameId, bots.Rounds, bots.Bots, bots.Net, bots.Rake, bots.HousePaid));
        Assert.Equal(((short)CardTableWorld.Game, 1L, 20L, 2_000L), (stagedDay.GameId, stagedDay.Rounds, stagedDay.Rake, stagedDay.HousePaid));
    }
}
