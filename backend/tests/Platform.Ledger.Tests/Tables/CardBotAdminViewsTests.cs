using System.Net;
using Npgsql;
using Platform.Infrastructure.Backoffice;
using Platform.Infrastructure.Tables;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.Tables;

/// <summary>
/// The bots at work as the admin panel reads them (docs/THIET-KE-BOT-GAME-BAI.md §7.1, V097) over real card rounds, as
/// backoffice_app: who sits where now and what each played at its table since it sat down; each game's bots in the rounds
/// settled since an instant — the ledger's nets and the rake they paid, never a person's; the reserve by balance; and every
/// game's bots switched off at once, audited.
/// </summary>
public sealed class CardBotAdminViewsTests(PostgresFixture fixture)
{
    private static readonly IPAddress Ip = IPAddress.Parse("203.0.113.9");

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_admin_reads_the_bots_seated_now_their_day_and_the_reserve_by_balance_and_switches_every_game_off()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CardTableWorld.CreateAsync(db);
        var (ann, bob, dan, cat) = (await world.PlayerAsync(), await world.PlayerAsync(), await world.PlayerAsync(60_000_000), await world.PlayerAsync());
        await world.AsOwnerAsync($"UPDATE identity.player SET kind = 2 WHERE id IN ({ann.Id}, {bob.Id}, {dan.Id})");
        await using var backoffice = NpgsqlDataSource.Create(PostgresFixture.AsBackofficeRole(db.AppConnectionString));
        var admin = new CardBotAdmin(backoffice);
        var before = await ClockAsync(db, seconds: -60);

        // The bot ann and the person cat: ann wins the first round (less the rake, 2 % of 8,000), cat the second; a third is
        // still being played. The bot bob sits alone at another table; the bot dan sits nowhere.
        var (table, first) = await world.HeldAsync(ann, cat);
        Assert.IsType<MoneyOutcome<SettledRound, SettleRefusal>.Applied>(await world.Store.SettleAsync(world.SettlementOf(first, 8_000, 8_000, -8_000), Ct));
        var second = await world.RoundIdAsync();
        Assert.IsType<MoneyOutcome<HeldRound, HoldRefusal>.Applied>(await world.Store.HoldAsync(world.HoldOf(second, table, ann, cat), Ct));
        Assert.IsType<MoneyOutcome<SettledRound, SettleRefusal>.Applied>(await world.Store.SettleAsync(world.SettlementOf(second, 3_000, -3_000, 3_000), Ct));
        var third = await world.RoundIdAsync();
        Assert.IsType<MoneyOutcome<HeldRound, HoldRefusal>.Applied>(await world.Store.HoldAsync(world.HoldOf(third, table, ann, cat), Ct));
        var alone = await world.TableOfAsync(bob);

        // ann plays with a person; bob waits for one (docs/THIET-KE-BOT-GAME-BAI.md §4.7).
        var sittings = await admin.SittingsAsync(Ct);
        Assert.Equal(
            [(table, (short)0, ann.Id, 2L, 7_840L - 3_000, false), (alone, (short)0, bob.Id, 0L, 0L, true)],
            sittings.Select(s => (s.TableId, s.Seat, s.PlayerId, s.Rounds, s.Net, s.Waiting)));
        Assert.All(sittings, s => Assert.Equal((CardTableWorld.Game, CardTableWorld.Stake), ((int)s.GameId, s.Stake)));
        Assert.Equal(await world.MainAsync(ann), sittings[0].Balance);

        // The day: the two settled rounds, one bot in them, its net and the rake it paid — cat's money is none of it.
        var day = Assert.Single(await admin.DayAsync(before, Ct));
        Assert.Equal(((short)CardTableWorld.Game, 2L, 1L, 7_840L - 3_000, 160L), (day.GameId, day.Rounds, day.Bots, day.Net, day.Rake));
        Assert.Empty(await admin.DayAsync(await ClockAsync(db, seconds: 60), Ct));

        // Every band given, the bots in the ones they fall in.
        var bands = await admin.BandsAsync(Ct);
        Assert.Equal(CardBotAdmin.BandFloors, bands.Select(band => band.Least));
        Assert.Null(bands[^1].Most);
        Assert.Equal((2L, await world.MainAsync(ann) + await world.MainAsync(bob)), (bands[0].Bots, bands[0].Coins));
        Assert.Equal((1L, 60_000_000L), (bands[2].Bots, bands[2].Coins));
        Assert.Equal(3L, bands.Sum(band => band.Bots));

        // Two games' bots on (and no other: V764 and V765 turn the generation-B games' on), switched off at once with one audit line; nothing on,
        // nothing to switch.
        await using (var enable = db.Admin.CreateCommand("UPDATE game.card_bot_settings SET enabled = game_id IN (1, 8)"))
        {
            await enable.ExecuteNonQueryAsync(Ct);
        }

        var actor = await InsertAdminAsync(db);
        Assert.Equal(2, await admin.StopAllAsync(actor, "smokeadmin", Ip, Ct));
        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM game.card_bot_settings WHERE enabled"));
        Assert.Equal("admin:smokeadmin", await db.ScalarAsync<string>("SELECT updated_by FROM game.card_bot_settings WHERE game_id = 8"));
        Assert.Equal(0, await admin.StopAllAsync(actor, "smokeadmin", Ip, Ct));
        Assert.Equal(2L, await db.ScalarAsync<long>("SELECT count(*) FROM audit.event WHERE action = 'card.bots.stop'"));
    }

    /// <summary>
    /// The admin's "Hôm nay" counts no round of bots alone — staged for a person (docs/THIET-KE-BOT-GAME-BAI.md §4.7, part E;
    /// the owner 2026-10-29) —; a round a person is dealt in counts, the bots' nets and rake of it alone.
    /// </summary>
    [Fact]
    public async Task The_day_counts_no_round_of_bots_alone_and_counts_the_round_a_person_is_dealt_in()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CardTableWorld.CreateAsync(db);
        var (ann, bob, cat) = (await world.PlayerAsync(), await world.PlayerAsync(), await world.PlayerAsync());
        await world.AsOwnerAsync($"UPDATE identity.player SET kind = 2 WHERE id IN ({ann.Id}, {bob.Id})");
        await using var backoffice = NpgsqlDataSource.Create(PostgresFixture.AsBackofficeRole(db.AppConnectionString));
        var admin = new CardBotAdmin(backoffice);
        var before = await ClockAsync(db, seconds: -60);

        var table = await world.TableAsync(seats: 4);
        await world.SitAsync(table, 0, ann);
        await world.SitAsync(table, 1, bob);
        var staged = await world.RoundIdAsync();
        Assert.IsType<MoneyOutcome<HeldRound, HoldRefusal>.Applied>(await world.Store.HoldAsync(world.HoldOf(staged, table, ann, bob), Ct));
        Assert.IsType<MoneyOutcome<SettledRound, SettleRefusal>.Applied>(await world.Store.SettleAsync(world.SettlementOf(staged, 8_000, -8_000, 8_000), Ct));
        Assert.Empty(await admin.DayAsync(before, Ct));

        // It is the day's staged round, with the rake the bots paid in it (2 % of 8,000): read-only, the lead's L3.
        Assert.Equal([((short)CardTableWorld.Game, 1L, 160L)], (await admin.StagedDayAsync(before, Ct)).Select(g => (g.GameId, g.Rounds, g.Rake)));

        // The person cat in the next round: ann wins it (less the rake, 2 % of 6,000), bob and cat lose 3,000 each.
        await world.SitAsync(table, 2, cat);
        var played = await world.RoundIdAsync();
        Assert.IsType<MoneyOutcome<HeldRound, HoldRefusal>.Applied>(await world.Store.HoldAsync(world.HoldOf(played, table, ann, bob, cat), Ct));
        Assert.IsType<MoneyOutcome<SettledRound, SettleRefusal>.Applied>(await world.Store.SettleAsync(world.SettlementOf(played, 6_000, 6_000, -3_000, -3_000), Ct));

        var day = Assert.Single(await admin.DayAsync(before, Ct));
        Assert.Equal((1L, 2L, 5_880L - 3_000, 120L), (day.Rounds, day.Bots, day.Net, day.Rake));
        Assert.Equal([((short)CardTableWorld.Game, 1L, 160L)], (await admin.StagedDayAsync(before, Ct)).Select(g => (g.GameId, g.Rounds, g.Rake)));
        Assert.Empty(await admin.StagedDayAsync(await ClockAsync(db, seconds: 60), Ct));
    }

    // The database's own clock — the one that stamps a round's end — moved by some seconds.
    private static async Task<DateTimeOffset> ClockAsync(TestDatabase db, int seconds) =>
        DateTimeOffset.FromUnixTimeMilliseconds(await db.ScalarAsync<long>("SELECT (extract(epoch FROM clock_timestamp()) * 1000)::bigint") + (seconds * 1_000L));

    private static async Task<long> InsertAdminAsync(TestDatabase db)
    {
        await using var insert = db.Admin.CreateCommand(
            """
            INSERT INTO backoffice.admin_user (username, display_name, password_hash, totp_secret, status)
            VALUES ('smokeadmin', 'smokeadmin', 'AQAAAAIAAYagAAAAEPlaceholderHashForCardTestsOnly==', decode(repeat('00', 40), 'hex'), 1)
            RETURNING id
            """);
        return (long)(await insert.ExecuteScalarAsync(Ct))!;
    }
}
