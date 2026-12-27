using System.Net;
using System.Text.Json;
using Games.RongHo;
using Games.RongHo.Ktek;
using Microsoft.Extensions.Configuration;
using Npgsql;
using Platform.Infrastructure.Backoffice;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Identity.Tests;

/// <summary>
/// The admin panel's Rồng Hổ Ktek set result and board (RongHoKtekResultAdmin over V102, V104, V105 with gid 2507), connected as
/// backoffice_app: a coup kind or two cards for the round running — refused between two rounds and in a round's last second —,
/// one pending at a time (a set replaces it), refused while public sign-up is open, every path audited; the board shows the
/// round, its gate totals, its lever and the cards only once the round is closed. The Ktek bundle has no gems and no jackpot,
/// so the board's gems, its pop and its jackpot are null for 2507 where the Dual version (507) had all three. What the close
/// does with a set result is proved against the store (RongHoKtekRoundStoreTests).
/// </summary>
public sealed class RongHoKtekResultAdminTests(PostgresFixture fixture)
{
    private const short GameId = 2507;
    private static readonly IPAddress Ip = IPAddress.Parse("203.0.113.9");
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Sets_a_coup_kind_for_the_round_running_replaces_it_with_two_cards_and_audits_both()
    {
        await using var h = await Harness.CreateAsync(fixture, signUpOpen: false);
        var actor = await h.InsertAdminAsync();
        var roundId = await h.OpenRoundAsync(gn: 7, dragonCard: 47, tigerCard: 3);

        var first = await h.Admin.SetAsync(GameId, 4, null, null, actor, "smokeadmin", "hoà", Ip, Ct);
        Assert.Equal((RongHoKtekResultSetResult.Ok, (long?)7), (first.Result, first.Gn));
        Assert.Equal((4, (int?)null, (int?)null), (first.Pending!.CoupKind!.Value, first.Pending.DragonCard, first.Pending.TigerCard));
        Assert.Equal("admin:smokeadmin", first.Pending.CreatedBy);

        var second = await h.Admin.SetAsync(GameId, null, 51, 0, actor, "smokeadmin", null, Ip, Ct);
        Assert.Equal(((int?)null, 51, 0), (second.Pending!.CoupKind, second.Pending.DragonCard!.Value, second.Pending.TigerCard!.Value));
        Assert.Equal(second.Pending, await h.Admin.PendingAsync(GameId, Ct));

        Assert.Equal(1, await h.CountAsync($"SELECT count(*) FROM game.rongho_result_override WHERE status = 1 AND round_id = {roundId}"));
        Assert.Equal(1, await h.CountAsync("SELECT count(*) FROM game.rongho_result_override WHERE status = 3 AND reason = 'Thay bằng lệnh mới.'"));
        Assert.Equal(2, await h.CountAsync("SELECT count(*) FROM audit.event WHERE action = 'rongho.result.set' AND target = 'game:2507'"));
    }

    [Fact]
    public async Task Refuses_while_sign_up_is_open_and_writes_only_the_audit()
    {
        await using var h = await Harness.CreateAsync(fixture, signUpOpen: true);
        var actor = await h.InsertAdminAsync();
        await h.OpenRoundAsync(gn: 7, dragonCard: 47, tigerCard: 3);

        var outcome = await h.Admin.SetAsync(GameId, 0, null, null, actor, "smokeadmin", null, Ip, Ct);

        Assert.Equal(RongHoKtekResultSetResult.Disabled, outcome.Result);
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

        Assert.Equal(RongHoKtekResultSetResult.Closed, (await h.Admin.SetAsync(GameId, 0, null, null, actor, "smokeadmin", null, Ip, Ct)).Result);
        await h.OpenRoundAsync(gn: 7, dragonCard: 47, tigerCard: 3, closesInMilliseconds: 500);
        var late = await h.Admin.SetAsync(GameId, 0, null, null, actor, "smokeadmin", null, Ip, Ct);

        Assert.Equal((RongHoKtekResultSetResult.Closed, (long?)null), (late.Result, late.Gn));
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

    /// <summary>
    /// The board of 2507: the round, its gate totals — one of the twelve gates the Dual version never had — and its lever while
    /// it takes bets, the two cards only once it is closed, and nothing where the Dual version's gems, pop and jackpot were.
    /// </summary>
    [Fact]
    public async Task The_board_shows_the_round_its_gates_and_lever_and_the_cards_only_once_closed_and_no_gems_or_jackpot()
    {
        await using var h = await Harness.CreateAsync(fixture, signUpOpen: false);
        var actor = await h.InsertAdminAsync();
        var roundId = await h.OpenRoundAsync(gn: 7, dragonCard: 47, tigerCard: 3);
        // Gate 16 is Rồng Tép, one of the twelve this bundle added: the family's board reads it like any other.
        await h.OwnerAsync($"INSERT INTO game.rongho_round_gate (round_id, gate, stake) VALUES ({roundId}, 16, 15000)");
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
            Assert.Equal((16, 15000L, 0L), (gate.GetProperty("gate").GetInt32(), gate.GetProperty("stake").GetInt64(), gate.GetProperty("players").GetInt64()));
            var pending = open.RootElement.GetProperty("pending");
            Assert.Equal((1, 7L), (pending.GetProperty("coupKind").GetInt32(), pending.GetProperty("gn").GetInt64()));
            var lever = open.RootElement.GetProperty("lever");
            Assert.Equal((1, 1), (lever.GetProperty("result").GetProperty("status").GetInt32(), lever.GetProperty("result").GetProperty("coupKind").GetInt32()));
            // The Ktek bundle has no jackpot: no pool row, so no pop can ever stand for its round.
            Assert.Equal(JsonValueKind.Null, lever.GetProperty("pop").ValueKind);
            Assert.Equal(JsonValueKind.Null, open.RootElement.GetProperty("jackpot").ValueKind);
        }

        await h.OwnerAsync($"UPDATE game.rongho_round SET status = 2, closed_at = clock_timestamp() WHERE id = {roundId}");

        using var closed = JsonDocument.Parse(await h.Admin.TableAsync(GameId, Ct));
        var shown = closed.RootElement.GetProperty("round");
        Assert.Equal((47, 3), (shown.GetProperty("dragonCard").GetInt32(), shown.GetProperty("tigerCard").GetInt32()));
        // The family's board builds the gem array from five columns, so a closed round of 2507 shows five nulls rather than no
        // array at all. The page reads none of them; what matters is that no gem number is ever invented for this bundle.
        Assert.Equal([JsonValueKind.Null, JsonValueKind.Null, JsonValueKind.Null, JsonValueKind.Null, JsonValueKind.Null],
            shown.GetProperty("gems").EnumerateArray().Select(gem => gem.ValueKind));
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
                })
                .Build();
            Configuration = configuration;
            Admin = new RongHoKtekResultAdmin(Backoffice, configuration);
        }

        public IConfiguration Configuration { get; }

        public TestDatabase Db { get; }

        public NpgsqlDataSource Backoffice { get; }

        public RongHoKtekResultAdmin Admin { get; }

        public static async Task<Harness> CreateAsync(PostgresFixture fixture, bool signUpOpen) => new(await fixture.CreateDatabaseAsync(), signUpOpen);

        public Task<long> CountAsync(string sql) => Db.ScalarAsync<long>(sql);

        public async Task OwnerAsync(string sql)
        {
            await using var command = Db.Admin.CreateCommand(sql);
            await command.ExecuteNonQueryAsync(Ct);
        }

        /// <summary>
        /// An open round of 2507, written as the OWNER, its schedule around the database's clock. A round of this bundle must
        /// carry a commitment (V1075's ck_rongho_round_commitment_ktek) that opens on its own cards, so the hash is built here
        /// by the game's own code and the database's CHECK recomputes it its way.
        /// </summary>
        public async Task<long> OpenRoundAsync(long gn, int dragonCard, int tigerCard, int closesInMilliseconds = 20_000)
        {
            const string Key = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijk";
            const int KeyIndex = 11;
            var md5 = RongHoKtekCommitment.Md5Of(new Coup(Card.OfKind(dragonCard), Card.OfKind(tigerCard)), Key, KeyIndex);
            await using var insert = Db.Admin.CreateCommand(
                $"""
                INSERT INTO game.rongho_round (game_id, gn, min_stake, opens_at, betting_at, closes_at, reveals_at, settles_at, ends_at,
                                               dragon_card, tiger_card, result_key, key_index, md5)
                VALUES ({GameId}, {gn}, 1000, now() - interval '2 seconds', now() - interval '1 second', now() + interval '{closesInMilliseconds} milliseconds',
                        now() + interval '22 seconds', now() + interval '30 seconds', now() + interval '32 seconds',
                        {dragonCard}, {tigerCard}, '{Key}', {KeyIndex}, '{md5}')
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
