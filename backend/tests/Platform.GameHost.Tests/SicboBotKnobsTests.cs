using System.Globalization;
using Games.Sicbo;
using Microsoft.Extensions.Configuration;
using Platform.Core.Ledger;
using Platform.Core.Time;
using Platform.GameHost.Games.Bots;
using Platform.GameHost.Games.Cc30;
using Platform.GameHost.Games.Sicbo;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Bots;
using Platform.Infrastructure.Games.Crowd;
using Platform.Infrastructure.Games.Sicbo;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.Sicbo;
using Platform.Protocol.Sicbo;

namespace Platform.GameHost.Tests;

/// <summary>
/// Sicbo's virtual table and top under the bot settings, end to end (docs/THIET-KE-QUAN-LY-BOT.md §3.3): the share of seated guests that
/// bet and the game's bots hidden decide each round as it is drawn; the top's leader goes by the settings as the business day began, read
/// from the database's crowd — never by the settings of now. The other cc30 tables' same parts: <see cref="Cc30BotKnobsTests"/>.
/// </summary>
public sealed class SicboBotKnobsTests(PostgresFixture fixture)
{
    private const long PlayerId = 9_000_001;

    private static readonly BusinessCalendar Calendar = BusinessCalendar.FromTimeZoneId(BusinessCalendar.DefaultTimeZoneId);

    /// <summary>22:00 in Vietnam.</summary>
    private static readonly DateTimeOffset Evening = new(2026, 10, 12, 15, 0, 0, TimeSpan.Zero);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public void A_round_drawn_while_the_settings_say_no_guest_bets_shows_the_crowds_chips_and_no_seated_guests_bet()
    {
        Assert.True(Shown(null).Guests > 5);
        Assert.True(Shown(Settings(settings => settings)).Guests > 5);

        var none = Shown(Settings(settings => settings with { BetPercent = 0 }));
        Assert.Equal(0, none.Guests);
        Assert.True(none.Crowd > 1_000, $"{none.Crowd} crowd chips");
        Assert.Equal(SicboWire.SeatCount, none.Seats);
    }

    [Fact]
    public void A_round_drawn_while_the_settings_hide_the_bots_shows_nobody_but_the_players()
    {
        var hidden = Shown(Settings(settings => settings with { Visible = false }));
        Assert.Equal((0, 0, 1), (hidden.Guests, hidden.Crowd, hidden.Seats));
    }

    [Fact]
    public async Task The_tops_leader_goes_by_the_settings_as_the_day_began_and_never_by_those_of_now()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await SicboWorld.CreateAsync(db, Ct);
        // The lone crowd name is not a big name: a big name races in no top (CrowdBigNames), one id in a hundred is one, and the ids
        // of TaiXiuWorld come from one counter for the whole test process, so the id this test gets depends on how many players the
        // tests before it made. Alone it gets 9001; in a full run it can be a big name's, and the top comes out empty (red once on
        // 2026-12-13; made red again by taking id 9010, a big name).
        var name = await world.Players.PlayerAsync(0, Ct);
        while (CrowdBigNames.IsBigName(name.Id))
        {
            name = await world.Players.PlayerAsync(0, Ct);
        }

        await using (var kind = db.Admin.CreateCommand($"UPDATE identity.player SET kind = 3 WHERE id = {name.Id}"))
        {
            await kind.ExecuteNonQueryAsync(Ct);
        }

        // One crowd name, racing in Sicbo's top today: the day's leader. The settings now say 5 billion, the day's 7 billion.
        var uses = CrowdUses.From(new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            [CrowdUses.ReserveKey] = "20",
            [$"{CrowdUses.UsesKey}:{SicboVariants.TaiPhuGameId}:Racers:Size"] = SicboVirtualTop.Racers.ToString(CultureInfo.InvariantCulture),
        }).Build());
        var knobs = new FixedKnobs(
            Row(settings => settings with { LeaderLeast = 5_000_000_000, LeaderMost = 5_000_000_000 }),
            Row(settings => settings with { LeaderLeast = 7_000_000_000, LeaderMost = 7_000_000_000 }));
        using var gate = new DatabaseGate(RealtimeMetrics.Unread, TimeProvider.System);
        var top = new SicboVirtualTop(new SicboHistoryStore(db.App, SicboVariants.TaiPhuGameId), SicboVariants.TaiPhuGameId, new DatabaseWork(null!, TimeProvider.System, gate), Calendar, uses, knobs);

        // The day's last minute: the leader has nearly all of its total.
        var day = Calendar.BusinessDayOf(TimeProvider.System.GetUtcNow());
        var standings = await top.StandingsAsync(Calendar.StartOf(day.AddDays(1)).AddMinutes(-1), Ct);
        var leader = Assert.Single(standings);
        Assert.Equal(name.Id, leader.PlayerId);
        Assert.InRange(leader.Net, 6_700_000_000, 7_250_000_000);
        Assert.Contains(day, knobs.DaysAsked);
    }

    // A round's virtual table at 22:00 with a player at the table, drawn under `knobs`: what its frames showed by the close.
    private static (int Guests, long Crowd, int Seats) Shown(FixedKnobs? knobs)
    {
        var options = SicboBotOptions.FromConfiguration(new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { [SicboBotOptions.EnabledKey] = "true" })
            .Build());
        var crowd = new SicboCrowd(SicboVariants.TaiPhuGameId, options, Calendar, CrowdUses.None, knobs);
        crowd.Know([.. Enumerable.Range(1, 40).Select(id => new SicboBot(500 + id, $"bot{id}"))]);
        var room = new SicboRoom(new Cc30Clock(TimeProvider.System), SicboVariants.TaiPhuGameId);
        var shown = new SicboVirtualTable(crowd, room);
        var round = new SicboRoundRecord(
            1,
            1,
            SicboRoundStatus.Settled,
            1_000,
            RoundSchedule.Measured.TimesFrom(Evening, false),
            null,
            null,
            null,
            new RoundDraw(new Dice(1, 2, 3), null, new string('b', Commitment.KeyRLength), new string('a', Commitment.KeyLength)),
            Md5: string.Empty,
            Steered: false);
        room.Join(PlayerId, "player1", new PlayerBalances(PlayerId, 500_000_000, 1, 0, 1));
        shown.Begin(round, round.Times.Betting);
        var seats = room.Seats().Count;
        shown.Close(round.Id);
        var bets = shown.Bets(round.Id);
        return (bets.Guests.Count, bets.Crowd.Values.Sum(), seats);
    }

    private static FixedKnobs Settings(Func<BotGameSettings, BotGameSettings> change) => new(Row(change));

    private static BotGameSettings Row(Func<BotGameSettings, BotGameSettings> change) => change(BotKnobs.Cc30(SicboVariants.TaiPhuGameId));
}
