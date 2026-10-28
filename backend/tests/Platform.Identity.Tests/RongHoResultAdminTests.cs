using System.Net;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Npgsql;
using Platform.Infrastructure.Backoffice;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Identity.Tests;

/// <summary>
/// The admin panel's Rồng Hổ set result and board (RongHoResultAdmin over V102), connected as backoffice_app: a coup kind
/// or two cards, one pending at a time (a set replaces it), refused while public sign-up is open, every path audited; the
/// board shows the round, its gate totals and the pending override, and the cards only once the round is closed. What the
/// close does with the override is proved against the store (RongHoRoundStoreTests).
/// </summary>
public sealed class RongHoResultAdminTests(PostgresFixture fixture)
{
    private const short GameId = 507;
    private static readonly IPAddress Ip = IPAddress.Parse("203.0.113.9");
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Sets_a_coup_kind_replaces_it_with_two_cards_and_audits_both()
    {
        await using var h = await Harness.CreateAsync(fixture, signUpOpen: false);
        var actor = await h.InsertAdminAsync();

        var first = await h.Admin.SetAsync(GameId, 4, null, null, actor, "smokeadmin", "hoà", Ip, Ct);
        Assert.Equal(RongHoResultSetResult.Ok, first.Result);
        Assert.Equal((4, (int?)null, (int?)null), (first.Pending!.CoupKind!.Value, first.Pending.DragonCard, first.Pending.TigerCard));
        Assert.Equal("admin:smokeadmin", first.Pending.CreatedBy);

        var second = await h.Admin.SetAsync(GameId, null, 51, 0, actor, "smokeadmin", null, Ip, Ct);
        Assert.Equal(((int?)null, 51, 0), (second.Pending!.CoupKind, second.Pending.DragonCard!.Value, second.Pending.TigerCard!.Value));
        Assert.Equal(second.Pending, await h.Admin.PendingAsync(GameId, Ct));

        Assert.Equal(1, await h.CountAsync("SELECT count(*) FROM game.rongho_result_override WHERE status = 1"));
        Assert.Equal(1, await h.CountAsync("SELECT count(*) FROM game.rongho_result_override WHERE status = 3"));
        Assert.Equal(2, await h.CountAsync("SELECT count(*) FROM audit.event WHERE action = 'rongho.result.set' AND target = 'game:507'"));
    }

    [Fact]
    public async Task Refuses_while_sign_up_is_open_and_writes_only_the_audit()
    {
        await using var h = await Harness.CreateAsync(fixture, signUpOpen: true);
        var actor = await h.InsertAdminAsync();

        var outcome = await h.Admin.SetAsync(GameId, 0, null, null, actor, "smokeadmin", null, Ip, Ct);

        Assert.Equal(RongHoResultSetResult.Disabled, outcome.Result);
        Assert.Null(outcome.Pending);
        Assert.Equal(0, await h.CountAsync("SELECT count(*) FROM game.rongho_result_override"));
        Assert.Equal(1, await h.CountAsync("SELECT count(*) FROM audit.event WHERE action = 'rongho.result.set.refused'"));
    }

    [Fact]
    public async Task Clears_a_pending_override_once()
    {
        await using var h = await Harness.CreateAsync(fixture, signUpOpen: false);
        var actor = await h.InsertAdminAsync();
        await h.Admin.SetAsync(GameId, 2, null, null, actor, "smokeadmin", null, Ip, Ct);

        Assert.True(await h.Admin.ClearAsync(GameId, actor, "smokeadmin", Ip, Ct));
        Assert.False(await h.Admin.ClearAsync(GameId, actor, "smokeadmin", Ip, Ct));

        Assert.Null(await h.Admin.PendingAsync(GameId, Ct));
        Assert.Equal(1, await h.CountAsync("SELECT count(*) FROM game.rongho_result_override WHERE status = 3"));
        Assert.Equal(1, await h.CountAsync("SELECT count(*) FROM audit.event WHERE action = 'rongho.result.clear'"));
    }

    [Fact]
    public async Task The_board_shows_the_round_its_gates_and_the_pending_override_and_the_cards_only_once_closed()
    {
        await using var h = await Harness.CreateAsync(fixture, signUpOpen: false);
        var actor = await h.InsertAdminAsync();
        var roundId = await h.OpenRoundAsync(gn: 7, dragonCard: 47, tigerCard: 3);
        await h.OwnerAsync($"INSERT INTO game.rongho_round_gate (round_id, gate, stake) VALUES ({roundId}, 2, 15000)");
        await h.Admin.SetAsync(GameId, 1, null, null, actor, "smokeadmin", null, Ip, Ct);

        using (var open = JsonDocument.Parse(await h.Admin.TableAsync(GameId, Ct)))
        {
            var round = open.RootElement.GetProperty("round");
            Assert.Equal(7, round.GetProperty("gn").GetInt64());
            Assert.Equal(1, round.GetProperty("status").GetInt32());
            Assert.Equal(JsonValueKind.Null, round.GetProperty("dragonCard").ValueKind);
            Assert.Equal(JsonValueKind.Null, round.GetProperty("tigerCard").ValueKind);
            var gate = Assert.Single(open.RootElement.GetProperty("gates").EnumerateArray());
            Assert.Equal((2, 15000L), (gate.GetProperty("gate").GetInt32(), gate.GetProperty("stake").GetInt64()));
            Assert.Equal(1, open.RootElement.GetProperty("pending").GetProperty("coupKind").GetInt32());
            // The jackpot's pool (V103): the owner's seed, no cap.
            Assert.Equal(50_000_000, open.RootElement.GetProperty("jackpot").GetProperty("pot").GetInt64());
            Assert.Equal(JsonValueKind.Null, open.RootElement.GetProperty("jackpot").GetProperty("cap").ValueKind);
        }

        await h.OwnerAsync($"UPDATE game.rongho_round SET status = 2, closed_at = clock_timestamp() WHERE id = {roundId}");

        using var closed = JsonDocument.Parse(await h.Admin.TableAsync(GameId, Ct));
        var shown = closed.RootElement.GetProperty("round");
        Assert.Equal((47, 3), (shown.GetProperty("dragonCard").GetInt32(), shown.GetProperty("tigerCard").GetInt32()));
    }

    /// <summary>The admin's pop of Rồng Hổ goes through its own function (V103): a side of the round taking bets, audited; a colour gate is not asked.</summary>
    [Fact]
    public async Task Asks_a_pop_of_the_round_taking_bets_on_a_side_through_its_own_function_and_audits_it()
    {
        await using var h = await Harness.CreateAsync(fixture, signUpOpen: false);
        var actor = await h.InsertAdminAsync();
        var roundId = await h.OpenRoundAsync(gn: 9, dragonCard: 0, tigerCard: 4);
        var pops = new JackpotPopAdmin(h.Backoffice, h.Configuration);

        Assert.Equal(JackpotPopAskResult.NotAsked, await pops.AskAsync(GameId, 5, null, actor, "smokeadmin", null, Ip, Ct));
        Assert.Equal(JackpotPopAskResult.Asked, await pops.AskAsync(GameId, 1, null, actor, "smokeadmin", "thử nổ", Ip, Ct));

        Assert.Equal(1, await h.CountAsync($"SELECT count(*) FROM game.jackpot_pop WHERE game_id = 507 AND round_id = {roundId} AND gate = 1 AND status = 1 AND asked_by = 'admin:smokeadmin'"));
        Assert.Equal(1, await h.CountAsync("SELECT count(*) FROM audit.event WHERE action = 'jackpot.pop.asked' AND target = 'game:507'"));
        Assert.Equal(1, await h.CountAsync("SELECT count(*) FROM audit.event WHERE action = 'jackpot.pop.not_asked' AND target = 'game:507'"));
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
            Configuration = configuration;
            Admin = new RongHoResultAdmin(Backoffice, configuration);
        }

        public IConfiguration Configuration { get; }

        public TestDatabase Db { get; }

        public NpgsqlDataSource Backoffice { get; }

        public RongHoResultAdmin Admin { get; }

        public static async Task<Harness> CreateAsync(PostgresFixture fixture, bool signUpOpen) => new(await fixture.CreateDatabaseAsync(), signUpOpen);

        public Task<long> CountAsync(string sql) => Db.ScalarAsync<long>(sql);

        public async Task OwnerAsync(string sql)
        {
            await using var command = Db.Admin.CreateCommand(sql);
            await command.ExecuteNonQueryAsync(Ct);
        }

        /// <summary>An open round of the game, written as the OWNER, its schedule around the database's clock.</summary>
        public async Task<long> OpenRoundAsync(long gn, int dragonCard, int tigerCard)
        {
            await using var insert = Db.Admin.CreateCommand(
                $"""
                INSERT INTO game.rongho_round (game_id, gn, min_stake, opens_at, betting_at, closes_at, reveals_at, settles_at, ends_at,
                                               dragon_card, tiger_card, gem1, gem2, gem3, gem4, gem5)
                VALUES ({GameId}, {gn}, 1000, now() - interval '2 seconds', now() - interval '1 second', now() + interval '20 seconds',
                        now() + interval '22 seconds', now() + interval '30 seconds', now() + interval '32 seconds',
                        {dragonCard}, {tigerCard}, 1, 2, 3, 4, 5)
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
