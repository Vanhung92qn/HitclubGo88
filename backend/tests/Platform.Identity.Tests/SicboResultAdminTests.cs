using System.Net;
using Games.Sicbo;
using Microsoft.Extensions.Configuration;
using Npgsql;
using Platform.Core.Time;
using Platform.Infrastructure.Backoffice;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Identity.Tests;

/// <summary>
/// The admin panel's Sicbo set result (SicboResultAdmin over V300's game.admin_set_sicbo_result), connected as backoffice_app:
/// three dice and a bonus or none for the round taking bets — refused between two rounds and in a round's last second —, one
/// pending at a time (a set replaces it), refused while public sign-up is open, every path audited. What the close does with
/// it is proved against the store (SicboSteeringTests).
/// </summary>
public sealed class SicboResultAdminTests(PostgresFixture fixture)
{
    private const short GameId = 407;
    private static readonly IPAddress Ip = IPAddress.Parse("203.0.113.9");
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Sets_a_result_for_the_round_taking_bets_replaces_it_and_audits_both()
    {
        await using var h = await Harness.CreateAsync(fixture, signUpOpen: false);
        var actor = await h.InsertAdminAsync();
        var roundId = await h.OpenRoundAsync(gn: 7);

        var first = await h.Admin.SetAsync(ResultOrder.Of(new Dice(6, 6, 5), new RoundBonus(10, 88)), actor, "smokeadmin", "ba sáu", Ip, Ct);
        Assert.Equal((SicboResultSetResult.Ok, (long?)7), (first.Result, first.Gn));
        Assert.Equal(new SicboResultOverrideRow(roundId, new Dice(6, 6, 5), new RoundBonus(10, 88), "admin:smokeadmin", first.Pending!.CreatedAt, "ba sáu"), first.Pending);

        var second = await h.Admin.SetAsync(ResultOrder.Of(new Dice(1, 2, 3), null), actor, "smokeadmin", null, Ip, Ct);
        Assert.Equal((new Dice(1, 2, 3), (RoundBonus?)null, roundId), (second.Pending!.Dice, second.Pending.Bonus, second.Pending.RoundId));
        Assert.Equal(second.Pending, await h.Admin.PendingAsync(Ct));

        Assert.Equal(1, await h.CountAsync($"SELECT count(*) FROM game.sicbo_result_override WHERE status = 1 AND round_id = {roundId}"));
        Assert.Equal(1, await h.CountAsync("SELECT count(*) FROM game.sicbo_result_override WHERE status = 3 AND reason = 'Thay bằng lệnh mới.'"));
        Assert.Equal(2, await h.CountAsync("SELECT count(*) FROM audit.event WHERE action = 'sicbo.result.set' AND target = 'game:407' AND detail->>'gn' = '7'"));
        Assert.Equal(1, await h.CountAsync("""SELECT count(*) FROM audit.event WHERE action = 'sicbo.result.set' AND detail @> '{"dice":[6,6,5],"bonus":{"gate":10,"multiple":88}}'"""));
    }

    [Fact]
    public async Task Refuses_while_sign_up_is_open_and_writes_only_the_audit()
    {
        await using var h = await Harness.CreateAsync(fixture, signUpOpen: true);
        var actor = await h.InsertAdminAsync();
        await h.OpenRoundAsync(gn: 7);

        var outcome = await h.Admin.SetAsync(ResultOrder.Of(new Dice(6, 6, 6), null), actor, "smokeadmin", null, Ip, Ct);

        Assert.Equal(new SicboResultSetOutcome(SicboResultSetResult.Disabled, null), outcome);
        Assert.Equal(0, await h.CountAsync("SELECT count(*) FROM game.sicbo_result_override"));
        Assert.Equal(1, await h.CountAsync("SELECT count(*) FROM audit.event WHERE action = 'sicbo.result.set.refused' AND detail->>'reason' = 'sign_up_open'"));
    }

    [Fact]
    public async Task Refuses_a_set_between_two_rounds_and_in_a_rounds_last_second()
    {
        await using var h = await Harness.CreateAsync(fixture, signUpOpen: false);
        var actor = await h.InsertAdminAsync();

        Assert.Equal(SicboResultSetResult.Closed, (await h.Admin.SetAsync(ResultOrder.Of(new Dice(6, 6, 6), null), actor, "smokeadmin", null, Ip, Ct)).Result);
        await h.OpenRoundAsync(gn: 7, closesInMilliseconds: 500);
        var late = await h.Admin.SetAsync(ResultOrder.Of(new Dice(6, 6, 6), null), actor, "smokeadmin", null, Ip, Ct);

        Assert.Equal(new SicboResultSetOutcome(SicboResultSetResult.Closed, null), late);
        Assert.Equal(0, await h.CountAsync("SELECT count(*) FROM game.sicbo_result_override"));
        Assert.Equal(2, await h.CountAsync("SELECT count(*) FROM audit.event WHERE action = 'sicbo.result.set.refused' AND detail->>'reason' = 'closed'"));
    }

    [Fact]
    public async Task Clears_a_pending_result_once_and_cannot_write_one_itself()
    {
        await using var h = await Harness.CreateAsync(fixture, signUpOpen: false);
        var actor = await h.InsertAdminAsync();
        var roundId = await h.OpenRoundAsync(gn: 7);
        await h.Admin.SetAsync(ResultOrder.Of(new Dice(2, 2, 2), null), actor, "smokeadmin", null, Ip, Ct);

        Assert.True(await h.Admin.ClearAsync(actor, Ip, Ct));
        Assert.False(await h.Admin.ClearAsync(actor, Ip, Ct));

        Assert.Null(await h.Admin.PendingAsync(Ct));
        Assert.Equal(1, await h.CountAsync("SELECT count(*) FROM game.sicbo_result_override WHERE status = 3 AND reason = 'Admin huỷ lệnh.'"));
        Assert.Equal(1, await h.CountAsync("SELECT count(*) FROM audit.event WHERE action = 'sicbo.result.clear'"));

        // The admin role writes no set result but through the function, and reads no round.
        await using var insert = h.Backoffice.CreateCommand(
            $"INSERT INTO game.sicbo_result_override (game_id, round_id, die1, die2, die3, created_by) VALUES (407, {roundId}, 1, 1, 1, 'admin:smokeadmin')");
        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, (await Assert.ThrowsAsync<PostgresException>(() => insert.ExecuteNonQueryAsync(Ct))).SqlState);
        await using var read = h.Backoffice.CreateCommand("SELECT die1 FROM game.sicbo_round");
        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, (await Assert.ThrowsAsync<PostgresException>(() => read.ExecuteScalarAsync(Ct))).SqlState);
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
            Admin = new SicboResultAdmin(Backoffice, configuration, BusinessCalendar.FromTimeZoneId("Asia/Ho_Chi_Minh"));
        }

        public TestDatabase Db { get; }

        public NpgsqlDataSource Backoffice { get; }

        public SicboResultAdmin Admin { get; }

        public static async Task<Harness> CreateAsync(PostgresFixture fixture, bool signUpOpen) => new(await fixture.CreateDatabaseAsync(), signUpOpen);

        public Task<long> CountAsync(string sql) => Db.ScalarAsync<long>(sql);

        /// <summary>An open round of the game, written as the OWNER — 2-3-5 and its MD5 —, its schedule around the database's clock.</summary>
        public async Task<long> OpenRoundAsync(long gn, int closesInMilliseconds = 20_000)
        {
            await using var insert = Db.Admin.CreateCommand(
                $"""
                INSERT INTO game.sicbo_round (game_id, gn, min_stake, opens_at, betting_at, closes_at, reveals_at, settles_at, ends_at,
                                              die1, die2, die3, result_key, md5, key_r)
                VALUES ({GameId}, {gn}, 1000, now() - interval '2 seconds', now() - interval '1 second', now() + interval '{closesInMilliseconds} milliseconds',
                        now() + interval '24 seconds', now() + interval '34 seconds', now() + interval '42 seconds',
                        2, 3, 5, repeat('a', 37), md5('2-3-5|' || repeat('a', 37)), '2-3-5')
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
