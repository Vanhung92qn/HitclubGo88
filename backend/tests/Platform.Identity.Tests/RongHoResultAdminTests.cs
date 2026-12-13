using System.Net;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Npgsql;
using Platform.Infrastructure.Backoffice;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Identity.Tests;

/// <summary>
/// The admin panel's Rồng Hổ set result and board (RongHoResultAdmin over V102, V104), connected as backoffice_app: a coup kind
/// or two cards for the round running — refused between two rounds, in a round's last second and while the round has a jackpot
/// ask —, one pending at a time (a set replaces it), refused while public sign-up is open, every path audited; the board shows
/// the round, its gate totals, its levers and the cards and gems only once the round is closed. The jackpot's ask says why it
/// was not asked. What the close does with them is proved against the store (RongHoRoundStoreTests, RongHoJackpotTests).
/// </summary>
public sealed class RongHoResultAdminTests(PostgresFixture fixture)
{
    private const short GameId = 507;
    private static readonly IPAddress Ip = IPAddress.Parse("203.0.113.9");
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Sets_a_coup_kind_for_the_round_running_replaces_it_with_two_cards_and_audits_both()
    {
        await using var h = await Harness.CreateAsync(fixture, signUpOpen: false);
        var actor = await h.InsertAdminAsync();
        var roundId = await h.OpenRoundAsync(gn: 7, dragonCard: 47, tigerCard: 3);

        var first = await h.Admin.SetAsync(GameId, 4, null, null, actor, "smokeadmin", "hoà", Ip, Ct);
        Assert.Equal((RongHoResultSetResult.Ok, (long?)7), (first.Result, first.Gn));
        Assert.Equal((4, (int?)null, (int?)null), (first.Pending!.CoupKind!.Value, first.Pending.DragonCard, first.Pending.TigerCard));
        Assert.Equal("admin:smokeadmin", first.Pending.CreatedBy);

        var second = await h.Admin.SetAsync(GameId, null, 51, 0, actor, "smokeadmin", null, Ip, Ct);
        Assert.Equal(((int?)null, 51, 0), (second.Pending!.CoupKind, second.Pending.DragonCard!.Value, second.Pending.TigerCard!.Value));
        Assert.Equal(second.Pending, await h.Admin.PendingAsync(GameId, Ct));

        Assert.Equal(1, await h.CountAsync($"SELECT count(*) FROM game.rongho_result_override WHERE status = 1 AND round_id = {roundId}"));
        Assert.Equal(1, await h.CountAsync("SELECT count(*) FROM game.rongho_result_override WHERE status = 3 AND reason = 'Thay bằng lệnh mới.'"));
        Assert.Equal(2, await h.CountAsync("SELECT count(*) FROM audit.event WHERE action = 'rongho.result.set' AND target = 'game:507'"));
    }

    [Fact]
    public async Task Refuses_while_sign_up_is_open_and_writes_only_the_audit()
    {
        await using var h = await Harness.CreateAsync(fixture, signUpOpen: true);
        var actor = await h.InsertAdminAsync();
        await h.OpenRoundAsync(gn: 7, dragonCard: 47, tigerCard: 3);

        var outcome = await h.Admin.SetAsync(GameId, 0, null, null, actor, "smokeadmin", null, Ip, Ct);

        Assert.Equal(RongHoResultSetResult.Disabled, outcome.Result);
        Assert.Null(outcome.Pending);
        Assert.Equal(0, await h.CountAsync("SELECT count(*) FROM game.rongho_result_override"));
        Assert.Equal(1, await h.CountAsync("SELECT count(*) FROM audit.event WHERE action = 'rongho.result.set.refused'"));
    }

    /// <summary>No round taking bets, then a round in its last second: nothing written, the refusal audited (V104).</summary>
    [Fact]
    public async Task Refuses_a_set_between_two_rounds_and_in_a_rounds_last_second()
    {
        await using var h = await Harness.CreateAsync(fixture, signUpOpen: false);
        var actor = await h.InsertAdminAsync();

        Assert.Equal(RongHoResultSetResult.Closed, (await h.Admin.SetAsync(GameId, 0, null, null, actor, "smokeadmin", null, Ip, Ct)).Result);
        await h.OpenRoundAsync(gn: 7, dragonCard: 47, tigerCard: 3, closesInMilliseconds: 500);
        var late = await h.Admin.SetAsync(GameId, 0, null, null, actor, "smokeadmin", null, Ip, Ct);

        Assert.Equal((RongHoResultSetResult.Closed, (long?)null), (late.Result, late.Gn));
        Assert.Equal(0, await h.CountAsync("SELECT count(*) FROM game.rongho_result_override"));
        Assert.Equal(2, await h.CountAsync("SELECT count(*) FROM audit.event WHERE action = 'rongho.result.set.refused' AND detail->>'reason' = 'closed'"));
    }

    [Fact]
    public async Task Clears_a_pending_override_once()
    {
        await using var h = await Harness.CreateAsync(fixture, signUpOpen: false);
        var actor = await h.InsertAdminAsync();
        await h.OpenRoundAsync(gn: 7, dragonCard: 47, tigerCard: 3);
        await h.Admin.SetAsync(GameId, 2, null, null, actor, "smokeadmin", null, Ip, Ct);

        Assert.True(await h.Admin.ClearAsync(GameId, actor, "smokeadmin", Ip, Ct));
        Assert.False(await h.Admin.ClearAsync(GameId, actor, "smokeadmin", Ip, Ct));

        Assert.Null(await h.Admin.PendingAsync(GameId, Ct));
        Assert.Equal(1, await h.CountAsync("SELECT count(*) FROM game.rongho_result_override WHERE status = 3 AND reason = 'Admin huỷ lệnh.'"));
        Assert.Equal(1, await h.CountAsync("SELECT count(*) FROM audit.event WHERE action = 'rongho.result.clear'"));
    }

    [Fact]
    public async Task The_board_shows_the_round_its_gates_and_levers_and_the_cards_and_gems_only_once_closed()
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
            Assert.Equal(JsonValueKind.Null, round.GetProperty("gems").ValueKind);
            var gate = Assert.Single(open.RootElement.GetProperty("gates").EnumerateArray());
            Assert.Equal((2, 15000L, 0L), (gate.GetProperty("gate").GetInt32(), gate.GetProperty("stake").GetInt64(), gate.GetProperty("players").GetInt64()));
            var pending = open.RootElement.GetProperty("pending");
            Assert.Equal((1, 7L), (pending.GetProperty("coupKind").GetInt32(), pending.GetProperty("gn").GetInt64()));
            var lever = open.RootElement.GetProperty("lever");
            Assert.Equal((1, 1), (lever.GetProperty("result").GetProperty("status").GetInt32(), lever.GetProperty("result").GetProperty("coupKind").GetInt32()));
            Assert.Equal(JsonValueKind.Null, lever.GetProperty("pop").ValueKind);
            // The jackpot's pool (V103): the owner's seed, no cap.
            Assert.Equal(50_000_000, open.RootElement.GetProperty("jackpot").GetProperty("pot").GetInt64());
            Assert.Equal(JsonValueKind.Null, open.RootElement.GetProperty("jackpot").GetProperty("cap").ValueKind);
        }

        await h.OwnerAsync($"UPDATE game.rongho_round SET status = 2, closed_at = clock_timestamp() WHERE id = {roundId}");

        using var closed = JsonDocument.Parse(await h.Admin.TableAsync(GameId, Ct));
        var shown = closed.RootElement.GetProperty("round");
        Assert.Equal((47, 3), (shown.GetProperty("dragonCard").GetInt32(), shown.GetProperty("tigerCard").GetInt32()));
        Assert.Equal([1, 2, 3, 4, 5], shown.GetProperty("gems").EnumerateArray().Select(g => g.GetInt32()));
    }

    /// <summary>
    /// The admin's pop of Rồng Hổ goes through its own function (V103, V104, V270): a side of the round taking bets, audited — a
    /// side a wallet already bet too (the jackpot's version 2: the wallet shares the pop) —; a colour gate and a second ask are
    /// not asked, each with why; a set result is then refused.
    /// </summary>
    [Fact]
    public async Task Asks_a_pop_of_the_round_taking_bets_on_a_side_a_wallet_bet_and_says_why_it_would_not()
    {
        await using var h = await Harness.CreateAsync(fixture, signUpOpen: false);
        var actor = await h.InsertAdminAsync();
        var roundId = await h.OpenRoundAsync(gn: 9, dragonCard: 0, tigerCard: 4);
        await h.OwnerAsync($"INSERT INTO game.rongho_round_gate (round_id, gate, stake) VALUES ({roundId}, 2, 6000), ({roundId}, 4, 3000)");
        var pops = new JackpotPopAdmin(h.Backoffice, h.Configuration);

        Assert.Equal(new JackpotPopAsked(JackpotPopAskResult.NotAsked, "gate"), await pops.AskAsync(GameId, 5, null, actor, "smokeadmin", null, Ip, Ct));
        // A wallet on Hổ (2) no longer stops a pop on Hổ: it shares it.
        Assert.Equal(new JackpotPopAsked(JackpotPopAskResult.Asked, null, 9), await pops.AskAsync(GameId, 2, null, actor, "smokeadmin", "thử nổ", Ip, Ct));
        Assert.Equal(new JackpotPopAsked(JackpotPopAskResult.NotAsked, "standing", 9), await pops.AskAsync(GameId, 1, null, actor, "smokeadmin", null, Ip, Ct));
        Assert.Equal(new JackpotPopAsked(JackpotPopAskResult.NotAsked, "standing", 9), await pops.AskAsync(GameId, 3, null, actor, "smokeadmin", null, Ip, Ct));
        var set = await h.Admin.SetAsync(GameId, 4, null, null, actor, "smokeadmin", null, Ip, Ct);

        Assert.Equal((RongHoResultSetResult.Popping, (long?)9), (set.Result, set.Gn));
        Assert.Equal(1, await h.CountAsync($"SELECT count(*) FROM game.jackpot_pop WHERE game_id = 507 AND round_id = {roundId} AND gate = 2 AND status = 1 AND asked_by = 'admin:smokeadmin'"));
        Assert.Equal(1, await h.CountAsync("SELECT count(*) FROM game.jackpot_pop"));
        Assert.Equal(0, await h.CountAsync("SELECT count(*) FROM game.rongho_result_override"));
        Assert.Equal(1, await h.CountAsync("SELECT count(*) FROM audit.event WHERE action = 'jackpot.pop.asked' AND target = 'game:507'"));
        Assert.Equal(3, await h.CountAsync("SELECT count(*) FROM audit.event WHERE action = 'jackpot.pop.not_asked' AND target = 'game:507'"));
        Assert.Equal(0, await h.CountAsync("SELECT count(*) FROM audit.event WHERE action = 'jackpot.pop.not_asked' AND detail->>'refused' = 'wallet'"));
    }

    /// <summary>A round whose result is set has no pop; between two rounds nothing is asked (V104).</summary>
    [Fact]
    public async Task Refuses_a_pop_between_two_rounds_and_of_a_round_whose_result_is_set()
    {
        await using var h = await Harness.CreateAsync(fixture, signUpOpen: false);
        var actor = await h.InsertAdminAsync();
        var pops = new JackpotPopAdmin(h.Backoffice, h.Configuration);

        Assert.Equal(new JackpotPopAsked(JackpotPopAskResult.NotAsked, "closed"), await pops.AskAsync(GameId, 1, null, actor, "smokeadmin", null, Ip, Ct));
        await h.OpenRoundAsync(gn: 9, dragonCard: 0, tigerCard: 4);
        Assert.Equal(RongHoResultSetResult.Ok, (await h.Admin.SetAsync(GameId, 0, null, null, actor, "smokeadmin", null, Ip, Ct)).Result);

        Assert.Equal(new JackpotPopAsked(JackpotPopAskResult.NotAsked, "forced", 9), await pops.AskAsync(GameId, 1, null, actor, "smokeadmin", null, Ip, Ct));
        Assert.Equal(0, await h.CountAsync("SELECT count(*) FROM game.jackpot_pop"));
    }

    private sealed class Harness : IAsyncDisposable
    {
        private Harness(TestDatabase db, bool signUpOpen)
        {
            Db = db;
            Backoffice = NpgsqlDataSource.Create(PostgresFixture.AsBackofficeRole(db.AppConnectionString));
            var configuration = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["Identity:RegistrationOpen"] = signUpOpen ? "true" : "false",
                    // The game's jackpot switch, as production's compose sets it: the panel's pop is refused while it is off (JackpotPopAdmin).
                    [$"Jackpot:Games:{GameId}:Enabled"] = "true",
                })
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
        public async Task<long> OpenRoundAsync(long gn, int dragonCard, int tigerCard, int closesInMilliseconds = 20_000)
        {
            await using var insert = Db.Admin.CreateCommand(
                $"""
                INSERT INTO game.rongho_round (game_id, gn, min_stake, opens_at, betting_at, closes_at, reveals_at, settles_at, ends_at,
                                               dragon_card, tiger_card, gem1, gem2, gem3, gem4, gem5)
                VALUES ({GameId}, {gn}, 1000, now() - interval '2 seconds', now() - interval '1 second', now() + interval '{closesInMilliseconds} milliseconds',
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
