using Npgsql;
using NpgsqlTypes;
using Platform.Core.Ledger;
using Platform.Infrastructure.Tables;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.Tables;

/// <summary>
/// What a bot's recovery reads of the ledger (docs/THIET-KE-BOT-GAME-BAI.md §12.2) over real card rounds, through the
/// runtime role: the nets of the rounds a player sat in that were SETTLED since an instant, in the order they ended — a
/// round still being played is none of them, and a player without one is left out.
/// </summary>
public sealed class CardRecoveryNetsTests(PostgresFixture fixture)
{
    /// <summary>Rounds that ended before the day, every one older than the day's (as production's 193,848 were, 2026-11-25).</summary>
    private const int OlderRounds = 200_000;

    /// <summary>The day's rounds so far: a share of the rounds large enough for the planner to expect one soon along the key.</summary>
    private const int DaysRounds = 5_000;

    /// <summary>The day's rounds the measured bot played with a person.</summary>
    private const int BotsDayRounds = 20;

    /// <summary>The read finds the day's first round among the day's rounds alone; walking the older ones by key took 113,640 on production.</summary>
    private const long MostBuffers = 1_000;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_days_first_round_is_found_among_the_days_rounds_however_many_ended_before()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CardTableWorld.CreateAsync(db);
        var (bot, person) = (await world.PlayerAsync(), await world.PlayerAsync());
        await world.AsOwnerAsync($"UPDATE identity.player SET kind = 2 WHERE id = {bot.Id}");
        await SeedSettledRoundsAsync(db, bot.Id, person.Id);
        await using (var analyze = db.Admin.CreateCommand("ANALYZE game.card_round, game.card_round_seat"))
        {
            await analyze.ExecuteNonQueryAsync(Ct);
        }

        // As a bot's recovery reads it: the bot's seats since the instant are found by the day's first round, which the read must find.
        var since = (await ClockAsync(db, seconds: -3_600)).ToUniversalTime();
        long[] asked = [bot.Id];
        var buffers = await PlanBuffers.OfAsync(
            db.App,
            CardDealLeverStore.NetsSinceSql,
            [
                new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Bigint, Value = asked },
                new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.TimestampTz, Value = since },
            ],
            Ct);
        Assert.True(buffers < MostBuffers, $"the read touched {buffers} buffers over {OlderRounds} older rounds (at most {MostBuffers})");

        // What was measured read the day: the bot's rounds of the day, and none before it.
        var nets = await new CardDealLeverStore(db.App).NetsSinceAsync(asked, since, Ct);
        Assert.Equal(BotsDayRounds, nets[bot.Id].Count);
    }

    /// <summary>
    /// The day's first round is the smallest id among those that ended since the instant, not the first of them to end: a round held
    /// earlier at one table can end after a round held later at another, and is the day's all the same.
    /// </summary>
    [Fact]
    public async Task A_round_held_earlier_and_settled_later_is_one_of_the_days_rounds()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CardTableWorld.CreateAsync(db);
        var (ann, bob, cat, dan) = (await world.PlayerAsync(), await world.PlayerAsync(), await world.PlayerAsync(), await world.PlayerAsync());
        var levers = new CardDealLeverStore(db.App);
        var before = await ClockAsync(db, seconds: -60);

        // Two tables: the first holds its round before the second, and settles after it (less the rake, 2 % of 8,000).
        var (_, early) = await world.HeldAsync(ann, bob);
        var (_, late) = await world.HeldAsync(cat, dan);
        Assert.True(early < late);
        Assert.IsType<MoneyOutcome<SettledRound, SettleRefusal>.Applied>(await world.Store.SettleAsync(world.SettlementOf(late, 8_000, -8_000, 8_000), Ct));
        Assert.IsType<MoneyOutcome<SettledRound, SettleRefusal>.Applied>(await world.Store.SettleAsync(world.SettlementOf(early, 8_000, 8_000, -8_000), Ct));

        var nets = await levers.NetsSinceAsync([ann.Id, bob.Id, cat.Id, dan.Id], before, Ct);
        Assert.Equal([7_840L], nets[ann.Id]);
        Assert.Equal([-8_000L], nets[bob.Id]);
        Assert.Equal([-8_000L], nets[cat.Id]);
        Assert.Equal([7_840L], nets[dan.Id]);
    }

    [Fact]
    public async Task The_nets_since_an_instant_are_the_players_settled_rounds_in_the_order_they_ended()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CardTableWorld.CreateAsync(db);
        var (ann, bob, cat) = (await world.PlayerAsync(), await world.PlayerAsync(), await world.PlayerAsync());
        var levers = new CardDealLeverStore(db.App);
        var before = await ClockAsync(db, seconds: -60);

        // Two rounds settled at one table — bob wins the first (less the rake, 2 % of 8,000), ann the second — and a third
        // held, still being played.
        var (table, first) = await world.HeldAsync(ann, bob);
        Assert.IsType<MoneyOutcome<SettledRound, SettleRefusal>.Applied>(await world.Store.SettleAsync(world.SettlementOf(first, 8_000, -8_000, 8_000), Ct));
        var second = await world.RoundIdAsync();
        Assert.IsType<MoneyOutcome<HeldRound, HoldRefusal>.Applied>(await world.Store.HoldAsync(world.HoldOf(second, table, ann, bob), Ct));
        Assert.IsType<MoneyOutcome<SettledRound, SettleRefusal>.Applied>(await world.Store.SettleAsync(world.SettlementOf(second, 3_000, 3_000, -3_000), Ct));
        var third = await world.RoundIdAsync();
        Assert.IsType<MoneyOutcome<HeldRound, HoldRefusal>.Applied>(await world.Store.HoldAsync(world.HoldOf(third, table, ann, bob), Ct));

        var nets = await levers.NetsSinceAsync([ann.Id, bob.Id, cat.Id], before, Ct);

        Assert.Equal([-8_000L, 2_940], nets[ann.Id]);
        Assert.Equal([7_840L, -3_000], nets[bob.Id]);
        Assert.False(nets.ContainsKey(cat.Id));

        // Since a moment after them: none.
        Assert.Empty(await levers.NetsSinceAsync([ann.Id, bob.Id], await ClockAsync(db, seconds: 60), Ct));
    }

    /// <summary>
    /// A round of bots alone — staged for a person (docs/THIET-KE-BOT-GAME-BAI.md §4.7, part E) — is no bot's loss to recover
    /// (the owner 2026-10-29): its nets are none of the bots' nets; the round a person then sits in and is dealt counts.
    /// </summary>
    [Fact]
    public async Task A_round_of_bots_alone_is_none_of_their_nets_and_the_round_a_person_is_dealt_in_counts()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CardTableWorld.CreateAsync(db);
        var (ann, bob, cat) = (await world.PlayerAsync(), await world.PlayerAsync(), await world.PlayerAsync());
        await world.AsOwnerAsync($"UPDATE identity.player SET kind = 2 WHERE id IN ({ann.Id}, {bob.Id})");
        var levers = new CardDealLeverStore(db.App);
        var before = await ClockAsync(db, seconds: -60);

        // The bots ann and bob alone at a table of four: bob wins the staged round.
        var table = await world.TableAsync(seats: 4);
        await world.SitAsync(table, 0, ann);
        await world.SitAsync(table, 1, bob);
        var staged = await world.RoundIdAsync();
        Assert.IsType<MoneyOutcome<HeldRound, HoldRefusal>.Applied>(await world.Store.HoldAsync(world.HoldOf(staged, table, ann, bob), Ct));
        Assert.IsType<MoneyOutcome<SettledRound, SettleRefusal>.Applied>(await world.Store.SettleAsync(world.SettlementOf(staged, 8_000, -8_000, 8_000), Ct));
        Assert.Empty(await levers.NetsSinceAsync([ann.Id, bob.Id], before, Ct));

        // The person cat sits down and is dealt in with them: ann wins that one (less the rake, 2 % of 6,000).
        await world.SitAsync(table, 2, cat);
        var played = await world.RoundIdAsync();
        Assert.IsType<MoneyOutcome<HeldRound, HoldRefusal>.Applied>(await world.Store.HoldAsync(world.HoldOf(played, table, ann, bob, cat), Ct));
        Assert.IsType<MoneyOutcome<SettledRound, SettleRefusal>.Applied>(await world.Store.SettleAsync(world.SettlementOf(played, 6_000, 6_000, -3_000, -3_000), Ct));

        var nets = await levers.NetsSinceAsync([ann.Id, bob.Id, cat.Id], before, Ct);
        Assert.Equal([5_880L], nets[ann.Id]);
        Assert.Equal([-3_000L], nets[bob.Id]);
        Assert.Equal([-3_000L], nets[cat.Id]);
    }

    /// <summary>
    /// Settled rounds as the owner writes them, the tables' and holds' keys and triggers off: the older ones ended two days ago, the day's
    /// half an hour ago, and the day's hold the newest ids, as rounds do — the order that made a walk by key cross every older round first.
    /// The bot played a person in one older round of four and in the first <see cref="BotsDayRounds"/> of the day's.
    /// </summary>
    private static async Task SeedSettledRoundsAsync(TestDatabase db, long bot, long person)
    {
        await using var connection = await db.Admin.OpenConnectionAsync(Ct);
        await using var transaction = await connection.BeginTransactionAsync(Ct);
        await using (var replica = new NpgsqlCommand("SET LOCAL session_replication_role = replica", connection, transaction))
        {
            await replica.ExecuteNonQueryAsync(Ct);
        }

        await using (var insert = new NpgsqlCommand(
            $"""
            INSERT INTO game.card_round (id, table_id, game_id, host_slot, host_epoch, status, stake, hold, dealt, rake_bp, rules_version,
                                         parameters, held_at, ended_at, collected, rake, record_format, record)
            SELECT 1000000 + g, 1, 1, 1, 1, 2, 100, 1000, 2, 0, 1, jsonb_build_object(), e.at, e.at, 0, 0, 1, '\x00'::bytea
              FROM generate_series(1, {OlderRounds + DaysRounds}) AS g
             CROSS JOIN LATERAL (SELECT CASE WHEN g <= {OlderRounds} THEN clock_timestamp() - interval '2 days'
                                             ELSE clock_timestamp() - interval '30 minutes' END AS at) AS e
            """,
            connection,
            transaction))
        {
            Assert.Equal(OlderRounds + DaysRounds, await insert.ExecuteNonQueryAsync(Ct));
        }

        await using (var seats = new NpgsqlCommand(
            $"""
            INSERT INTO game.card_round_seat (round_id, seat, player_id, actor_kind, login_id, hold, net, rake, balance_after, turns, machine_turns)
            SELECT r.id, s.seat, CASE s.seat WHEN 0 THEN {bot} ELSE {person} END, CASE s.seat WHEN 0 THEN 2 ELSE 1 END,
                   CASE s.seat WHEN 0 THEN NULL ELSE 1 END, 1000, CASE s.seat WHEN 0 THEN 10 ELSE -10 END, 0, 1000, 1, 0
              FROM game.card_round AS r
             CROSS JOIN (VALUES (0::smallint), (1::smallint)) AS s (seat)
             WHERE (r.id <= 1000000 + {OlderRounds} AND r.id % 4 = 0)
                OR (r.id > 1000000 + {OlderRounds} AND r.id <= 1000000 + {OlderRounds} + {BotsDayRounds})
            """,
            connection,
            transaction))
        {
            Assert.Equal(2 * ((OlderRounds / 4) + BotsDayRounds), await seats.ExecuteNonQueryAsync(Ct));
        }

        await transaction.CommitAsync(Ct);
    }

    // The database's own clock — the one that stamps a round's end — moved by some seconds.
    private static async Task<DateTimeOffset> ClockAsync(TestDatabase db, int seconds) =>
        DateTimeOffset.FromUnixTimeMilliseconds(await db.ScalarAsync<long>("SELECT (extract(epoch FROM clock_timestamp()) * 1000)::bigint") + (seconds * 1_000L));
}
