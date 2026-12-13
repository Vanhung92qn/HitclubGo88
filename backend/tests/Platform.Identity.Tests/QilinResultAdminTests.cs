using System.Net;
using Microsoft.Extensions.Configuration;
using Npgsql;
using Platform.Infrastructure.Backoffice;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Identity.Tests;

/// <summary>
/// The admin panel's Kỳ Lân set result (QilinResultAdmin over V292), connected as backoffice_app: a tile — with three alike or not —
/// for the round taking bets, refused between two rounds, in a round's last second and for a tile the qilin cannot reach from where the
/// round starts; one order waiting at a time (a set replaces it); refused while public sign-up is open; every path audited; cleared
/// once; and the panel's jackpot ask on a gate. What the close does with an order is proved against the store (QilinLeverTests,
/// QilinJackpotTests); the board as the backoffice reads it, over a whole round, in AdminDefinerTests.
/// </summary>
public sealed class QilinResultAdminTests(PostgresFixture fixture)
{
    private const short GameId = 508;
    private static readonly IPAddress Ip = IPAddress.Parse("203.0.113.9");
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>The game's first round starts on tile 1: tile 10 is nine steps on, tile 7 six — a triple's.</summary>
    [Fact]
    public async Task Sets_a_tile_for_the_round_taking_bets_replaces_it_and_audits_both()
    {
        await using var h = await Harness.CreateAsync(fixture, signUpOpen: false);
        var actor = await h.InsertAdminAsync();
        var roundId = await h.OpenRoundAsync(gn: 7);

        var first = await h.Admin.SetAsync(GameId, 10, triple: false, actor, "smokeadmin", "lam", Ip, Ct);
        var second = await h.Admin.SetAsync(GameId, 7, triple: true, actor, "smokeadmin", null, Ip, Ct);

        Assert.Equal((QilinResultSetResult.Set, (long?)7), (first.Result, first.Gn));
        Assert.Equal((QilinResultSetResult.Set, (long?)7), (second.Result, second.Gn));
        Assert.Equal(1, await h.CountAsync($"SELECT count(*) FROM game.qilin_result_override WHERE status = 1 AND round_id = {roundId} AND tile = 7 AND triple AND created_by = 'admin:smokeadmin'"));
        Assert.Equal(1, await h.CountAsync("SELECT count(*) FROM game.qilin_result_override WHERE status = 3 AND tile = 10 AND NOT triple AND reason = 'Thay bằng lệnh mới.' AND note = 'lam'"));
        Assert.Equal(2, await h.CountAsync("SELECT count(*) FROM audit.event WHERE action = 'qilin.result.set' AND target = 'game:508'"));
        Assert.Equal(1, await h.CountAsync("SELECT count(*) FROM audit.event WHERE action = 'qilin.result.set' AND detail->>'tile' = '7' AND detail->>'triple' = 'true' AND detail->>'gn' = '7'"));
    }

    [Fact]
    public async Task Refuses_while_sign_up_is_open_and_writes_only_the_audit()
    {
        await using var h = await Harness.CreateAsync(fixture, signUpOpen: true);
        var actor = await h.InsertAdminAsync();
        await h.OpenRoundAsync(gn: 7);

        var outcome = await h.Admin.SetAsync(GameId, 10, triple: false, actor, "smokeadmin", null, Ip, Ct);

        Assert.Equal(QilinResultSetResult.Disabled, outcome.Result);
        Assert.Equal(0, await h.CountAsync("SELECT count(*) FROM game.qilin_result_override"));
        Assert.Equal(1, await h.CountAsync("SELECT count(*) FROM audit.event WHERE action = 'qilin.result.set.refused' AND detail->>'reason' = 'sign_up_open'"));
    }

    /// <summary>No round taking bets, then a round in its last second: nothing written, the refusal audited (V292).</summary>
    [Fact]
    public async Task Refuses_a_set_between_two_rounds_and_in_a_rounds_last_second()
    {
        await using var h = await Harness.CreateAsync(fixture, signUpOpen: false);
        var actor = await h.InsertAdminAsync();

        Assert.Equal(QilinResultSetResult.Closed, (await h.Admin.SetAsync(GameId, 10, triple: false, actor, "smokeadmin", null, Ip, Ct)).Result);
        await h.OpenRoundAsync(gn: 7, closesInMilliseconds: 500);
        var late = await h.Admin.SetAsync(GameId, 10, triple: false, actor, "smokeadmin", null, Ip, Ct);

        Assert.Equal((QilinResultSetResult.Closed, (long?)null), (late.Result, late.Gn));
        Assert.Equal(0, await h.CountAsync("SELECT count(*) FROM game.qilin_result_override"));
        Assert.Equal(2, await h.CountAsync("SELECT count(*) FROM audit.event WHERE action = 'qilin.result.set.refused' AND detail->>'reason' = 'closed'"));
    }

    /// <summary>From tile 1, tile 2 is one step on and tile 5 four (no triple walks four): neither can be set; the refusal names the round.</summary>
    [Fact]
    public async Task Refuses_a_tile_the_qilin_cannot_reach_and_audits_it()
    {
        await using var h = await Harness.CreateAsync(fixture, signUpOpen: false);
        var actor = await h.InsertAdminAsync();
        await h.OpenRoundAsync(gn: 7);

        var near = await h.Admin.SetAsync(GameId, 2, triple: false, actor, "smokeadmin", null, Ip, Ct);
        var odd = await h.Admin.SetAsync(GameId, 5, triple: true, actor, "smokeadmin", null, Ip, Ct);

        Assert.Equal((QilinResultSetResult.Unreachable, (long?)7), (near.Result, near.Gn));
        Assert.Equal((QilinResultSetResult.Unreachable, (long?)7), (odd.Result, odd.Gn));
        Assert.Equal(0, await h.CountAsync("SELECT count(*) FROM game.qilin_result_override"));
        Assert.Equal(2, await h.CountAsync("SELECT count(*) FROM audit.event WHERE action = 'qilin.result.set.refused' AND detail->>'reason' = 'tile'"));
    }

    [Fact]
    public async Task Clears_a_waiting_order_once()
    {
        await using var h = await Harness.CreateAsync(fixture, signUpOpen: false);
        var actor = await h.InsertAdminAsync();
        await h.OpenRoundAsync(gn: 7);
        await h.Admin.SetAsync(GameId, 10, triple: false, actor, "smokeadmin", null, Ip, Ct);

        Assert.True(await h.Admin.ClearAsync(GameId, actor, Ip, Ct));
        Assert.False(await h.Admin.ClearAsync(GameId, actor, Ip, Ct));

        Assert.Equal(1, await h.CountAsync("SELECT count(*) FROM game.qilin_result_override WHERE status = 3 AND reason = 'Admin huỷ lệnh.'"));
        Assert.Equal(1, await h.CountAsync("SELECT count(*) FROM audit.event WHERE action = 'qilin.result.clear'"));
        Assert.Contains("\"pending\": null", await h.Admin.TableAsync(GameId, Ct), StringComparison.Ordinal);
    }

    /// <summary>
    /// The panel's "nổ hũ" for Kỳ Lân goes through its own ask (V293), on a gate of the round taking bets: asked once, a second ask
    /// standing, refused for a round whose tile is set, every path audited (JackpotPopAdmin).
    /// </summary>
    [Fact]
    public async Task Asks_a_pop_on_a_gate_of_the_round_taking_bets_and_says_why_it_would_not()
    {
        await using var h = await Harness.CreateAsync(fixture, signUpOpen: false);
        var actor = await h.InsertAdminAsync();
        var pops = new JackpotPopAdmin(h.Backoffice, h.Configuration);

        Assert.Equal(new JackpotPopAsked(JackpotPopAskResult.NotAsked, "closed"), await pops.AskAsync(GameId, 6, null, actor, "smokeadmin", null, Ip, Ct));
        var roundId = await h.OpenRoundAsync(gn: 7);
        Assert.Equal(new JackpotPopAsked(JackpotPopAskResult.Asked, null, 7), await pops.AskAsync(GameId, 0, null, actor, "smokeadmin", "thử nổ Chẵn", Ip, Ct));
        Assert.Equal(new JackpotPopAsked(JackpotPopAskResult.NotAsked, "standing", 7), await pops.AskAsync(GameId, 5, null, actor, "smokeadmin", null, Ip, Ct));
        await h.Db.ScalarAsync<int>($"UPDATE game.jackpot_pop SET status = 3, decided_at = now(), reason = 'test' WHERE round_id = {roundId} RETURNING 1");
        Assert.Equal(QilinResultSetResult.Set, (await h.Admin.SetAsync(GameId, 10, triple: false, actor, "smokeadmin", null, Ip, Ct)).Result);
        Assert.Equal(new JackpotPopAsked(JackpotPopAskResult.NotAsked, "forced", 7), await pops.AskAsync(GameId, 6, null, actor, "smokeadmin", null, Ip, Ct));

        Assert.Equal(1, await h.CountAsync($"SELECT count(*) FROM game.jackpot_pop WHERE game_id = 508 AND round_id = {roundId} AND gate = 0 AND asked_by = 'admin:smokeadmin' AND note = 'thử nổ Chẵn'"));
        Assert.Equal(1, await h.CountAsync("SELECT count(*) FROM audit.event WHERE action = 'jackpot.pop.asked' AND target = 'game:508'"));
        Assert.Equal(3, await h.CountAsync("SELECT count(*) FROM audit.event WHERE action = 'jackpot.pop.not_asked' AND target = 'game:508'"));
    }

    private sealed class Harness : IAsyncDisposable
    {
        private Harness(TestDatabase db, bool signUpOpen)
        {
            Db = db;
            Backoffice = NpgsqlDataSource.Create(PostgresFixture.AsBackofficeRole(db.AppConnectionString));
            Configuration = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["Identity:RegistrationOpen"] = signUpOpen ? "true" : "false",
                    // The game's jackpot switch, as production's compose sets it: the panel's pop is refused while it is off (JackpotPopAdmin).
                    [$"Jackpot:Games:{GameId}:Enabled"] = "true",
                })
                .Build();
            Admin = new QilinResultAdmin(Backoffice, Configuration);
        }

        public TestDatabase Db { get; }

        public IConfiguration Configuration { get; }

        public NpgsqlDataSource Backoffice { get; }

        public QilinResultAdmin Admin { get; }

        public static async Task<Harness> CreateAsync(PostgresFixture fixture, bool signUpOpen) => new(await fixture.CreateDatabaseAsync(), signUpOpen);

        public Task<long> CountAsync(string sql) => Db.ScalarAsync<long>(sql);

        /// <summary>The game's first round, open, written as the OWNER on tile 1, its schedule around the database's clock; no throw (V290).</summary>
        public async Task<long> OpenRoundAsync(long gn, int closesInMilliseconds = 20_000)
        {
            await using var insert = Db.Admin.CreateCommand(
                $"""
                INSERT INTO game.qilin_round (game_id, gn, min_stake, max_stake, opens_at, closes_at, settles_at, ends_at, start_position)
                VALUES ({GameId}, {gn}, 1000, 100000000, now() - interval '2 seconds', now() + interval '{closesInMilliseconds} milliseconds',
                        now() + interval '50 seconds', now() + interval '57 seconds', 1)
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
