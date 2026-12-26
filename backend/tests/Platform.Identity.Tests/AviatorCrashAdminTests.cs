using System.Net;
using System.Text.Json;
using Games.Aviator.Classic;
using Microsoft.Extensions.Configuration;
using Npgsql;
using Platform.Infrastructure.Backoffice;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Identity.Tests;

/// <summary>
/// The admin panel's lever on Aviator's crash and its board (AviatorCrashAdmin over V202), connected as backoffice_app: for the round
/// running, an order before its flight and a move in flight, refused between two rounds and within a second of the bird, refused
/// while public sign-up is open, each refusal of the database by its own reason (a rate past its ceiling, a popping round), every path
/// audited. What the take-off and the settlement do with it is proved against the store
/// (AviatorLeverTests).
/// </summary>
public sealed class AviatorCrashAdminTests(PostgresFixture fixture)
{
    private const short GameId = ClassicRules.GameId;
    private static readonly IPAddress Ip = IPAddress.Parse("203.0.113.9");
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task An_order_waits_for_the_take_off_a_second_replaces_it_and_both_are_audited()
    {
        await using var h = await Harness.CreateAsync(fixture, signUpOpen: false);
        var actor = await h.InsertAdminAsync();
        var round = await h.OpenRoundAsync(gn: 7);

        Assert.Equal(new AviatorCrashSetOutcome(AviatorCrashSetResult.Waiting, 7), await h.Admin.SetAsync(GameId, ClassicRules.Curve, 300, actor, "smokeadmin", "thử", Ip, Ct));
        Assert.Equal(new AviatorCrashSetOutcome(AviatorCrashSetResult.Waiting, 7), await h.Admin.SetAsync(GameId, ClassicRules.Curve, 250, actor, "smokeadmin", null, Ip, Ct));

        Assert.Equal(1, await h.CountAsync($"SELECT count(*) FROM game.aviator_crash_order WHERE status = 1 AND round_id = {round} AND crash_rate = 250 AND created_by = 'admin:smokeadmin'"));
        Assert.Equal(1, await h.CountAsync("SELECT count(*) FROM game.aviator_crash_order WHERE status = 3 AND reason = 'Thay bằng lệnh mới.' AND note = 'thử'"));
        Assert.Equal(2, await h.CountAsync("SELECT count(*) FROM audit.event WHERE action = 'aviator.crash.set' AND target = 'game:2506' AND detail->>'phase' = 'ground'"));
    }

    [Fact]
    public async Task A_crash_in_flight_moves_now_and_says_what_it_was()
    {
        await using var h = await Harness.CreateAsync(fixture, signUpOpen: false);
        var actor = await h.InsertAdminAsync();
        var round = await h.OpenRoundAsync(gn: 7, flying: true);

        Assert.Equal(new AviatorCrashSetOutcome(AviatorCrashSetResult.Moved, 7, 900), await h.Admin.SetAsync(GameId, ClassicRules.Curve, 700, actor, "smokeadmin", null, Ip, Ct));

        Assert.Equal(1, await h.CountAsync($"SELECT count(*) FROM game.aviator_round WHERE id = {round} AND crash_rate = 700 AND crash_ms = {ClassicRules.Curve.MsOf(700)}"));
        Assert.Equal(1, await h.CountAsync($"SELECT count(*) FROM game.aviator_crash_order WHERE round_id = {round} AND kind = 2 AND status = 2 AND from_rate = 900"));
        Assert.Equal(1, await h.CountAsync("SELECT count(*) FROM audit.event WHERE action = 'aviator.crash.set' AND detail->>'phase' = 'flight' AND (detail->>'fromRate')::int = 900"));
    }

    [Fact]
    public async Task Refuses_between_two_rounds_and_within_a_second_of_the_bird_and_writes_only_the_audit()
    {
        await using var h = await Harness.CreateAsync(fixture, signUpOpen: false);
        var actor = await h.InsertAdminAsync();

        Assert.Equal(new AviatorCrashSetOutcome(AviatorCrashSetResult.Closed), await h.Admin.SetAsync(GameId, ClassicRules.Curve, 300, actor, "smokeadmin", null, Ip, Ct));
        await h.OpenRoundAsync(gn: 7, flying: true);
        Assert.Equal(new AviatorCrashSetOutcome(AviatorCrashSetResult.TooSoon, 7), await h.Admin.SetAsync(GameId, ClassicRules.Curve, 100, actor, "smokeadmin", null, Ip, Ct));

        Assert.Equal(0, await h.CountAsync("SELECT count(*) FROM game.aviator_crash_order"));
        Assert.Equal(1, await h.CountAsync("SELECT count(*) FROM audit.event WHERE action = 'aviator.crash.set.refused' AND detail->>'reason' = 'closed'"));
        Assert.Equal(1, await h.CountAsync("SELECT count(*) FROM audit.event WHERE action = 'aviator.crash.set.refused' AND detail->>'reason' = 'soon'"));
    }

    [Fact]
    public async Task A_rate_past_the_databases_ceiling_and_a_popping_round_are_refused_by_their_own_reason_and_audited_as_such()
    {
        await using var h = await Harness.CreateAsync(fixture, signUpOpen: false);
        var actor = await h.InsertAdminAsync();
        var round = await h.OpenRoundAsync(gn: 7, flying: true);

        // The database's ceiling below the rate: refused for the rate — not a closed round.
        await h.OwnerAsync($"UPDATE game.aviator_version SET ordinary_ceiling = 500 WHERE game_id = {GameId}");
        Assert.Equal(new AviatorCrashSetOutcome(AviatorCrashSetResult.Rate), await h.Admin.SetAsync(GameId, ClassicRules.Curve, 700, actor, "smokeadmin", null, Ip, Ct));

        await h.OwnerAsync($"UPDATE game.aviator_version SET ordinary_ceiling = {ClassicRules.OrdinaryCeiling} WHERE game_id = {GameId}");
        await h.OwnerAsync($"UPDATE game.aviator_round SET jackpot = true WHERE id = {round}");
        Assert.Equal(new AviatorCrashSetOutcome(AviatorCrashSetResult.Jackpot, 7), await h.Admin.SetAsync(GameId, ClassicRules.Curve, 700, actor, "smokeadmin", null, Ip, Ct));

        Assert.Equal(1, await h.CountAsync($"SELECT count(*) FROM game.aviator_round WHERE id = {round} AND crash_rate = 900"));
        Assert.Equal(0, await h.CountAsync("SELECT count(*) FROM game.aviator_crash_order"));
        Assert.Equal(1, await h.CountAsync("SELECT count(*) FROM audit.event WHERE action = 'aviator.crash.set.refused' AND detail->>'reason' = 'rate'"));
        Assert.Equal(1, await h.CountAsync("SELECT count(*) FROM audit.event WHERE action = 'aviator.crash.set.refused' AND detail->>'reason' = 'jackpot' AND (detail->>'gn')::bigint = 7"));
        Assert.Equal(2, await h.CountAsync("SELECT count(*) FROM audit.event WHERE action = 'aviator.crash.set.refused'"));
    }

    [Fact]
    public async Task Crash_now_brings_the_bird_down_a_little_over_a_second_later_and_says_where()
    {
        await using var h = await Harness.CreateAsync(fixture, signUpOpen: false);
        var actor = await h.InsertAdminAsync();
        var round = await h.OpenRoundAsync(gn: 7, flying: true);

        var outcome = await h.Admin.CrashNowAsync(GameId, ClassicRules.Version, actor, "smokeadmin", Ip, Ct);

        Assert.Equal((AviatorCrashSetResult.Moved, 7L, 900), (outcome.Result, outcome.Gn!.Value, outcome.FromRate!.Value));
        Assert.Equal(1, await h.CountAsync($"SELECT count(*) FROM game.aviator_round WHERE id = {round} AND crash_rate = {outcome.CrashRate} AND crash_ms = {ClassicRules.Curve.MsOf(outcome.CrashRate!.Value)}"));
        // From when the lever moved it: past the second it must leave, and no more than a hundredth of the curve past the quarter it adds.
        Assert.Equal(1, await h.CountAsync(
            "SELECT count(*) FROM game.aviator_crash_order AS o JOIN game.aviator_round AS r ON r.id = o.round_id " +
            "WHERE o.kind = 2 AND o.status = 2 AND r.crash_at - o.applied_at BETWEEN interval '900 milliseconds' AND interval '1500 milliseconds'"));
        Assert.Equal(1, await h.CountAsync("SELECT count(*) FROM audit.event WHERE action = 'aviator.crash.set' AND detail->>'phase' = 'flight' AND (detail->>'fromRate')::int = 900"));

        // Again at once: the crash already coming is sooner than a new one, and stays.
        Assert.Equal(new AviatorCrashSetOutcome(AviatorCrashSetResult.Moved, 7, FromRate: null, outcome.CrashRate), await h.Admin.CrashNowAsync(GameId, ClassicRules.Version, actor, "smokeadmin", Ip, Ct));
        Assert.Equal(1, await h.CountAsync("SELECT count(*) FROM game.aviator_crash_order"));
    }

    [Fact]
    public async Task Crash_now_with_no_bird_in_the_air_is_closed_and_leaves_no_order_for_the_round_on_the_ground()
    {
        await using var h = await Harness.CreateAsync(fixture, signUpOpen: false);
        var actor = await h.InsertAdminAsync();
        Assert.Equal(AviatorCrashSetResult.Closed, (await h.Admin.CrashNowAsync(GameId, ClassicRules.Version, actor, "smokeadmin", Ip, Ct)).Result);
        await h.OpenRoundAsync(gn: 7);

        Assert.Equal(AviatorCrashSetResult.Closed, (await h.Admin.CrashNowAsync(GameId, ClassicRules.Version, actor, "smokeadmin", Ip, Ct)).Result);

        Assert.Equal(0, await h.CountAsync("SELECT count(*) FROM game.aviator_crash_order"));
        Assert.Equal(2, await h.CountAsync("SELECT count(*) FROM audit.event WHERE action = 'aviator.crash.set.refused' AND detail->>'reason' = 'closed'"));
    }

    [Fact]
    public async Task Crash_now_leaves_a_popping_round_to_its_jackpot()
    {
        await using var h = await Harness.CreateAsync(fixture, signUpOpen: false);
        var actor = await h.InsertAdminAsync();
        var round = await h.OpenRoundAsync(gn: 7, flying: true);
        await h.OwnerAsync($"UPDATE game.aviator_round SET jackpot = true WHERE id = {round}");

        Assert.Equal(new AviatorCrashSetOutcome(AviatorCrashSetResult.Jackpot, 7), await h.Admin.CrashNowAsync(GameId, ClassicRules.Version, actor, "smokeadmin", Ip, Ct));
        Assert.Equal(1, await h.CountAsync($"SELECT count(*) FROM game.aviator_round WHERE id = {round} AND crash_rate = 900"));
    }

    [Fact]
    public async Task Refuses_while_sign_up_is_open_and_writes_only_the_audit()
    {
        await using var h = await Harness.CreateAsync(fixture, signUpOpen: true);
        var actor = await h.InsertAdminAsync();
        var round = await h.OpenRoundAsync(gn: 7, flying: true);

        Assert.Equal(new AviatorCrashSetOutcome(AviatorCrashSetResult.Disabled), await h.Admin.SetAsync(GameId, ClassicRules.Curve, 700, actor, "smokeadmin", null, Ip, Ct));

        Assert.Equal(1, await h.CountAsync($"SELECT count(*) FROM game.aviator_round WHERE id = {round} AND crash_rate = 900"));
        Assert.Equal(0, await h.CountAsync("SELECT count(*) FROM game.aviator_crash_order"));
        Assert.Equal(1, await h.CountAsync("SELECT count(*) FROM audit.event WHERE action = 'aviator.crash.set.refused' AND detail->>'reason' = 'sign_up_open'"));
    }

    [Fact]
    public async Task Clears_what_waits_once_and_audits_it()
    {
        await using var h = await Harness.CreateAsync(fixture, signUpOpen: false);
        var actor = await h.InsertAdminAsync();
        await h.OpenRoundAsync(gn: 7);
        await h.Admin.SetAsync(GameId, ClassicRules.Curve, 300, actor, "smokeadmin", null, Ip, Ct);

        Assert.True(await h.Admin.ClearAsync(GameId, actor, Ip, Ct));
        Assert.False(await h.Admin.ClearAsync(GameId, actor, Ip, Ct));

        Assert.Equal(1, await h.CountAsync("SELECT count(*) FROM game.aviator_crash_order WHERE status = 3 AND reason = 'Admin huỷ lệnh.'"));
        Assert.Equal(1, await h.CountAsync("SELECT count(*) FROM audit.event WHERE action = 'aviator.crash.clear'"));
    }

    [Fact]
    public async Task The_board_shows_the_round_what_waits_and_the_crash_once_it_flies()
    {
        await using var h = await Harness.CreateAsync(fixture, signUpOpen: false);
        var actor = await h.InsertAdminAsync();
        await h.OpenRoundAsync(gn: 7);
        await h.Admin.SetAsync(GameId, ClassicRules.Curve, 300, actor, "smokeadmin", "thử", Ip, Ct);

        using (var open = JsonDocument.Parse(await h.Admin.TableAsync(GameId, Ct)))
        {
            var round = open.RootElement.GetProperty("round");
            Assert.Equal((7, 1), (round.GetProperty("gn").GetInt64(), round.GetProperty("status").GetInt32()));
            Assert.Equal(JsonValueKind.Null, round.GetProperty("crashRate").ValueKind);
            Assert.Equal((300, 7L), (open.RootElement.GetProperty("pending").GetProperty("crashRate").GetInt32(), open.RootElement.GetProperty("pending").GetProperty("gn").GetInt64()));
            Assert.Equal((1, 1), (open.RootElement.GetProperty("lever").GetProperty("kind").GetInt32(), open.RootElement.GetProperty("lever").GetProperty("status").GetInt32()));
            Assert.Equal(0, open.RootElement.GetProperty("autoLose").GetInt32());
            Assert.Empty(open.RootElement.GetProperty("bets").EnumerateArray());
        }

        await h.OwnerAsync("UPDATE game.aviator_crash_order SET status = 3, reason = 'x' WHERE status = 1");
        await h.OwnerAsync("UPDATE game.aviator_round SET status = 4, closed_at = clock_timestamp(), voided_at = clock_timestamp() WHERE gn = 7");
        await h.OpenRoundAsync(gn: 8, flying: true);

        using var flying = JsonDocument.Parse(await h.Admin.TableAsync(GameId, Ct));
        Assert.Equal(900, flying.RootElement.GetProperty("round").GetProperty("crashRate").GetInt32());
        Assert.Equal(JsonValueKind.Null, flying.RootElement.GetProperty("pending").ValueKind);
        var log = Assert.Single(flying.RootElement.GetProperty("log").EnumerateArray());
        Assert.Equal((7L, 300), (log.GetProperty("gn").GetInt64(), log.GetProperty("crashRate").GetInt32()));
    }

    private sealed class Harness : IAsyncDisposable
    {
        private Harness(TestDatabase db, bool signUpOpen)
        {
            Db = db;
            Backoffice = NpgsqlDataSource.Create(PostgresFixture.AsBackofficeRole(db.AppConnectionString));
            var configuration = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?> { ["Identity:RegistrationOpen"] = signUpOpen ? "true" : "false" })
                .Build();
            Admin = new AviatorCrashAdmin(Backoffice, configuration);
        }

        public TestDatabase Db { get; }

        public NpgsqlDataSource Backoffice { get; }

        public AviatorCrashAdmin Admin { get; }

        public static async Task<Harness> CreateAsync(PostgresFixture fixture, bool signUpOpen) => new(await fixture.CreateDatabaseAsync(), signUpOpen);

        public Task<long> CountAsync(string sql) => Db.ScalarAsync<long>(sql);

        public async Task OwnerAsync(string sql)
        {
            await using var connection = await Db.Admin.OpenConnectionAsync(Ct);
            await using var transaction = await connection.BeginTransactionAsync(Ct);
            await using (var replica = new NpgsqlCommand("SET LOCAL session_replication_role = replica", connection, transaction))
            {
                await replica.ExecuteNonQueryAsync(Ct);
            }

            await using (var command = new NpgsqlCommand(sql, connection, transaction))
            {
                await command.ExecuteNonQueryAsync(Ct);
            }

            await transaction.CommitAsync(Ct);
        }

        /// <summary>A live round, written as the OWNER around the database's clock: taking bets, or flying 2 s into a crash at 9.00. now() is one instant: crash_at must be exactly flying_at + crash_ms.</summary>
        public async Task<long> OpenRoundAsync(long gn, bool flying = false)
        {
            var crashMs = ClassicRules.Curve.MsOf(900);
            var state = flying
                ? $"now() - interval '10 seconds', now() - interval '2 seconds', 2, now(), now() - interval '2 seconds', {crashMs}, 900, now() - interval '2 seconds' + {crashMs} * interval '1 millisecond'"
                : "now() + interval '10 seconds', now() + interval '12 seconds', 1, NULL, NULL, NULL, NULL, NULL";
            await using var insert = Db.Admin.CreateCommand(
                $"""
                INSERT INTO game.aviator_round (game_id, gn, opens_at, ends_at, crash_to_end_ms, rest_ms, script_seed,
                                                closes_at, flies_at, status, closed_at, flying_at, crash_ms, crash_rate, crash_at)
                VALUES ({GameId}, {gn}, now() - interval '20 seconds', now() + interval '100 seconds', 2000, 3000, 42, {state})
                RETURNING id
                """);
            return (long)(await insert.ExecuteScalarAsync(Ct))!;
        }

        public async Task<long> InsertAdminAsync()
        {
            await using var insert = Db.Admin.CreateCommand(
                """
                INSERT INTO backoffice.admin_user (username, display_name, password_hash, totp_secret, status)
                VALUES ('smokeadmin', 'smokeadmin', 'AQAAAAIAAYagAAAAEPlaceholderHashForGameTestsOnly==', decode(repeat('00', 40), 'hex'), 1)
                RETURNING id
                """);
            return (long)(await insert.ExecuteScalarAsync(Ct))!;
        }

        public async ValueTask DisposeAsync()
        {
            await Backoffice.DisposeAsync();
            await Db.DisposeAsync();
        }
    }
}
