using System.Globalization;
using System.Net;
using Microsoft.Extensions.Configuration;
using Npgsql;
using Platform.Infrastructure.Backoffice;
using Platform.Infrastructure.Identity;
using Platform.Infrastructure.Tables;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Identity.Tests;

/// <summary>
/// The card-game intervention over V093 on a real PostgreSQL (docs/THIET-KE-CAN-THIEP-GAME-BAI.md §7): the admin host
/// (<see cref="CardDealAdmin"/>, backoffice_app) sets the bias and the set hands behind the lab gate; the game host
/// (<see cref="CardDealLeverStore"/>, platform_app) reads them, reads the players' labels and writes a steered round down,
/// stamping its set hand applied ONCE. At most one set hand waits per (game, player): the database says so, not the
/// admin host.
/// </summary>
public sealed class CardDealLeversTests(PostgresFixture fixture)
{
    private const short Lieng = 5;
    private const short MauBinh = 4;
    private static readonly IPAddress Ip = IPAddress.Parse("203.0.113.7");

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_new_set_hand_replaces_the_one_that_waits_and_the_database_keeps_one_waiting_per_game_and_player()
    {
        await using var h = await Harness.CreateAsync(fixture);
        var actor = await h.InsertAdminAsync();
        var player = await h.InsertPlayerAsync("cardtest1");

        Assert.Equal(CardSetHandResult.Ok, await h.Admin.SetHandAsync(Lieng, "cardtest1", "strongest", null, actor, "smokeadmin", Ip, Ct));
        Assert.Equal(CardSetHandResult.Ok, await h.Admin.SetHandAsync(Lieng, "cardtest1", "named:triple", "sáp", actor, "smokeadmin", Ip, Ct));

        var hands = await h.Admin.SetHandsAsync(10, Ct);
        Assert.Equal([("named:triple", (short)1), ("strongest", (short)3)], hands.Select(hand => (hand.Kind, hand.Status)));
        Assert.Equal(2, await h.CountAsync("SELECT count(*) FROM audit.event WHERE action = 'card.sethand.set'"));

        // A second waiting row for the same game and player, written past the admin host, is refused by the index.
        var refused = await Assert.ThrowsAsync<PostgresException>(() => h.ExecuteAsync(
            $"INSERT INTO game.card_deal_override (game_id, player_id, kind, created_by) VALUES ({Lieng}, {player}, 'weakest', 'admin:smokeadmin')"));
        Assert.Equal(PostgresErrorCodes.UniqueViolation, refused.SqlState);

        // Another game of the same player waits on its own.
        Assert.Equal(CardSetHandResult.Ok, await h.Admin.SetHandAsync(MauBinh, "cardtest1", "named:natural", null, actor, "smokeadmin", Ip, Ct));
        Assert.Equal(2, await h.CountAsync("SELECT count(*) FROM game.card_deal_override WHERE status = 1"));
    }

    [Fact]
    public async Task The_game_host_reads_the_levers_and_stamps_a_set_hand_applied_once()
    {
        await using var h = await Harness.CreateAsync(fixture);
        var actor = await h.InsertAdminAsync();
        var player = await h.InsertPlayerAsync("cardtest2");
        Assert.True(await h.Admin.SetBiasAsync(Lieng, 70, actor, "smokeadmin", Ip, Ct));
        Assert.Equal(CardSetHandResult.Ok, await h.Admin.SetHandAsync(Lieng, "cardtest2", "weakest", null, actor, "smokeadmin", Ip, Ct));

        var levers = await h.Host.ReadAsync(Ct);
        Assert.Equal([new CardDealBiasRow(Lieng, 70, CardLabelRanks.TestFirst)], levers.Bias);
        var waiting = Assert.Single(levers.SetHands);
        Assert.Equal((Lieng, player, "weakest"), (waiting.GameId, waiting.PlayerId, waiting.Kind));

        var row = new CardDealSteeredRow(5_000_001, Lieng, 2, waiting.Id, "weakest", 200, true, """[{"seat":0,"player":1,"rank":0,"strength":5}]""");
        await h.Host.WriteSteeredAsync(row, Ct);
        await h.Host.WriteSteeredAsync(row, Ct);

        // Sent twice: one journal line, the set hand applied with that round — and no longer read as waiting.
        Assert.Equal(1, await h.CountAsync("SELECT count(*) FROM game.card_deal_rigging"));
        Assert.Equal(5_000_001, await h.ScalarAsync<long>($"SELECT applied_round_id FROM game.card_deal_override WHERE id = {waiting.Id} AND status = 2"));
        Assert.Empty((await h.Host.ReadAsync(Ct)).SetHands);

        // A later round naming the same set hand (a host that spent it twice) leaves it applied to the first.
        await h.Host.WriteSteeredAsync(row with { RoundId = 5_000_002 }, Ct);
        Assert.Equal(5_000_001, await h.ScalarAsync<long>($"SELECT applied_round_id FROM game.card_deal_override WHERE id = {waiting.Id}"));
        Assert.Equal(2, await h.CountAsync("SELECT count(*) FROM game.card_deal_rigging"));

        var steered = await h.Admin.SteeredAsync(10, Ct);
        Assert.Equal([5_000_002L, 5_000_001], steered.Select(round => round.RoundId).Order().Reverse());
        Assert.All(steered, round => Assert.Equal(5, Assert.Single(round.Seats).Strength));
    }

    [Fact]
    public async Task The_journal_takes_a_bots_recovery_and_a_recovery_goal_under_no_other_lever()
    {
        await using var h = await Harness.CreateAsync(fixture);
        const string seats = """[{"seat":0,"player":1,"rank":2,"strength":9}]""";

        // V096: lever 3, no set hand, one of the two recovery goals.
        await h.Host.WriteSteeredAsync(new CardDealSteeredRow(6_000_001, Lieng, 3, null, "recover:light", 64, true, seats), Ct);
        await h.Host.WriteSteeredAsync(new CardDealSteeredRow(6_000_002, Lieng, 3, null, "recover:strong", 200, true, seats), Ct);
        Assert.Equal(2, await h.CountAsync("SELECT count(*) FROM game.card_deal_rigging WHERE lever = 3"));
        Assert.Equal(["recover:light", "recover:strong"], (await h.Admin.SteeredAsync(10, Ct)).Select(round => round.Goal).Order());

        // A recovery's goal under the bias, the bias's goal under a recovery, a goal no lever has.
        var round = 6_000_010L;
        foreach (var (lever, goal) in new[] { ((short)1, "recover:light"), ((short)3, "bias"), ((short)3, "recover:fast") })
        {
            var refused = await Assert.ThrowsAsync<PostgresException>(
                () => h.Host.WriteSteeredAsync(new CardDealSteeredRow(round++, Lieng, lever, null, goal, 1, true, seats), Ct));
            Assert.Equal(PostgresErrorCodes.CheckViolation, refused.SqlState);
        }

        Assert.Equal(2, await h.CountAsync("SELECT count(*) FROM game.card_deal_rigging"));
    }

    /// <summary>V098: a round the bots give away and a round they play to win each have one lever and one goal, and neither has a set hand.</summary>
    [Fact]
    public async Task The_journal_takes_a_round_given_and_a_round_played_to_win_and_their_goals_under_no_other_lever()
    {
        await using var h = await Harness.CreateAsync(fixture);
        const string seats = """[{"seat":0,"player":1,"rank":0,"strength":9}]""";

        await h.Host.WriteSteeredAsync(new CardDealSteeredRow(6_000_021, Lieng, 4, null, "give", 64, true, seats), Ct);
        await h.Host.WriteSteeredAsync(new CardDealSteeredRow(6_000_022, Lieng, 5, null, "win", 3, true, seats), Ct);
        Assert.Equal(["give", "win"], (await h.Admin.SteeredAsync(10, Ct)).Select(round => round.Goal).Order());

        var round = 6_000_030L;
        foreach (var (lever, goal) in new[] { ((short)4, "win"), ((short)5, "give"), ((short)1, "give"), ((short)3, "win"), ((short)4, "bias"), ((short)6, "give") })
        {
            var refused = await Assert.ThrowsAsync<PostgresException>(
                () => h.Host.WriteSteeredAsync(new CardDealSteeredRow(round++, Lieng, lever, null, goal, 1, true, seats), Ct));
            Assert.Equal(PostgresErrorCodes.CheckViolation, refused.SqlState);
        }

        Assert.Equal(2, await h.CountAsync("SELECT count(*) FROM game.card_deal_rigging"));
    }

    [Fact]
    public async Task A_set_hand_is_refused_while_sign_up_is_open()
    {
        await using var h = await Harness.CreateAsync(fixture, registrationOpen: true);
        var actor = await h.InsertAdminAsync();
        await h.InsertPlayerAsync("cardtest3");

        Assert.Equal(CardSetHandResult.Disabled, await h.Admin.SetHandAsync(Lieng, "cardtest3", "strongest", null, actor, "smokeadmin", Ip, Ct));
        Assert.Equal(0, await h.CountAsync("SELECT count(*) FROM game.card_deal_override"));
        Assert.Equal(1, await h.CountAsync("SELECT count(*) FROM audit.event WHERE action = 'card.sethand.set.refused'"));
        Assert.False(h.Admin.LabClosed);
    }

    [Fact]
    public async Task The_admin_sets_a_bias_only_for_a_card_game_and_a_hand_only_from_its_games_list()
    {
        await using var h = await Harness.CreateAsync(fixture);
        var actor = await h.InsertAdminAsync();
        await h.InsertPlayerAsync("cardtest4");

        Assert.True(await h.Admin.SetBiasAsync(1, 150, actor, "smokeadmin", Ip, Ct));
        Assert.False(await h.Admin.SetBiasAsync(100, 50, actor, "smokeadmin", Ip, Ct));
        // One row for every card game the schema holds, in order, the portal versions with Sunwin's; only game 1 was set.
        var cardGames = (await h.ScalarAsync<string>("SELECT string_agg(game_id::text, ',' ORDER BY game_id) FROM game.card_game"))
            .Split(',')
            .Select(id => int.Parse(id, CultureInfo.InvariantCulture))
            .ToList();
        Assert.Contains(1, cardGames);
        Assert.Contains(2001, cardGames);
        var bias = await h.Admin.BiasAsync(Ct);
        Assert.Equal(cardGames.Select(game => (game, game == 1 ? 100 : 0)), bias.Select(row => ((int)row.GameId, (int)row.Percent)));

        // Every one of them takes a set hand: a version left out of the lists was refused as no card game at all (2001 … 3001, until 2026-12-29).
        foreach (var game in cardGames)
        {
            Assert.Equal((game, CardSetHandResult.Ok), (game, await h.Admin.SetHandAsync((short)game, "cardtest4", "strongest", null, actor, "smokeadmin", Ip, Ct)));
        }

        Assert.Equal(CardSetHandResult.Ok, await h.Admin.SetHandAsync(2004, "cardtest4", "named:natural", null, actor, "smokeadmin", Ip, Ct));
        Assert.Equal(CardSetHandResult.UnknownHand, await h.Admin.SetHandAsync(2008, "cardtest4", "named:triple", null, actor, "smokeadmin", Ip, Ct));
        Assert.Equal(CardSetHandResult.UnknownHand, await h.Admin.SetHandAsync(8, "cardtest4", "named:triple", null, actor, "smokeadmin", Ip, Ct));
        Assert.Equal(CardSetHandResult.NotACardGame, await h.Admin.SetHandAsync(100, "cardtest4", "strongest", null, actor, "smokeadmin", Ip, Ct));
        Assert.Equal(CardSetHandResult.NoSuchPlayer, await h.Admin.SetHandAsync(Lieng, "nobody_here", "strongest", null, actor, "smokeadmin", Ip, Ct));
    }

    /// <summary>
    /// The rank a game's bias gives each label (V097, docs/THIET-KE-BOT-GAME-BAI.md §7.2): TEST first for a game set nothing
    /// and for a row of before; the admin sets "BOT trước" or any ranks 0–4, audited, and the host reads them with the bias;
    /// a rank above 4 is refused by the database and nothing changes.
    /// </summary>
    [Fact]
    public async Task The_admin_orders_a_games_labels_within_0_to_4_and_the_host_reads_them_with_its_bias()
    {
        await using var h = await Harness.CreateAsync(fixture);
        var actor = await h.InsertAdminAsync();
        Assert.All(await h.Admin.BiasAsync(Ct), row => Assert.Equal(CardLabelRanks.TestFirst, row.Ranks));

        // The ranks first, at a game with no row: its bias stays 0, and the host reads none of it until there is one.
        Assert.Equal(CardRanksSetResult.Ok, await h.Admin.SetRanksAsync(Lieng, CardLabelRanks.BotFirst, actor, "smokeadmin", Ip, Ct));
        Assert.Empty((await h.Host.ReadAsync(Ct)).Bias);
        Assert.True(await h.Admin.SetBiasAsync(Lieng, 60, actor, "smokeadmin", Ip, Ct));
        Assert.Equal([new CardDealBiasRow(Lieng, 60, CardLabelRanks.BotFirst)], (await h.Host.ReadAsync(Ct)).Bias);

        // A row written with its percent alone, as before V097: TEST first.
        await h.ExecuteAsync($"INSERT INTO game.card_deal_bias (game_id, percent, updated_by) VALUES ({MauBinh}, 30, 'admin:smokeadmin')");
        Assert.Equal(CardLabelRanks.TestFirst, (await h.Admin.BiasAsync(Ct)).Single(row => row.GameId == MauBinh).Ranks);

        // A rank of 5: refused, Liêng's ranks as they were; a game that is no card game: none.
        Assert.Equal(CardRanksSetResult.OutOfBounds, await h.Admin.SetRanksAsync(Lieng, new CardLabelRanks(5, 0, 0, 0), actor, "smokeadmin", Ip, Ct));
        Assert.Equal(CardLabelRanks.BotFirst, (await h.Admin.BiasAsync(Ct)).Single(row => row.GameId == Lieng).Ranks);
        Assert.Equal(CardRanksSetResult.NotACardGame, await h.Admin.SetRanksAsync(100, CardLabelRanks.BotFirst, actor, "smokeadmin", Ip, Ct));
        Assert.Equal(1, await h.CountAsync("SELECT count(*) FROM audit.event WHERE action = 'card.ranks.set'"));
    }

    [Fact]
    public async Task The_game_host_reads_each_players_effective_label()
    {
        await using var h = await Harness.CreateAsync(fixture);
        var test = await h.InsertPlayerAsync("cardtest5");
        var plain = await h.InsertPlayerAsync("cardtest6");
        await h.ExecuteAsync($"UPDATE identity.player SET label = 6 WHERE id = {test}");

        var labels = await h.Host.LabelsAsync([test, plain, 987_654_321], Ct);

        Assert.Equal(new Dictionary<long, short> { [test] = 6, [plain] = 1 }, labels);
    }

    private sealed class Harness : IAsyncDisposable
    {
        private Harness(TestDatabase db, bool registrationOpen)
        {
            Db = db;
            Backoffice = NpgsqlDataSource.Create(PostgresFixture.AsBackofficeRole(db.AppConnectionString));
            var configuration = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?> { [IdentityOptions.RegistrationOpenKey] = registrationOpen ? "true" : "false" })
                .Build();
            Admin = new CardDealAdmin(Backoffice, configuration);
            Host = new CardDealLeverStore(db.App);
        }

        public TestDatabase Db { get; }

        public NpgsqlDataSource Backoffice { get; }

        public CardDealAdmin Admin { get; }

        public CardDealLeverStore Host { get; }

        public static async Task<Harness> CreateAsync(PostgresFixture fixture, bool registrationOpen = false) =>
            new(await fixture.CreateDatabaseAsync(), registrationOpen);

        public Task<long> CountAsync(string sql) => Db.ScalarAsync<long>(sql);

        public Task<T> ScalarAsync<T>(string sql) => Db.ScalarAsync<T>(sql);

        public async Task ExecuteAsync(string sql)
        {
            await using var command = Db.Admin.CreateCommand(sql);
            await command.ExecuteNonQueryAsync(Ct);
        }

        public async Task<long> InsertAdminAsync()
        {
            await using var insert = Db.Admin.CreateCommand(
                """
                INSERT INTO backoffice.admin_user (username, display_name, password_hash, totp_secret, status)
                VALUES ('smokeadmin', 'smokeadmin', 'AQAAAAIAAYagAAAAEPlaceholderHashForCardTestsOnly==', decode(repeat('00', 40), 'hex'), 1)
                RETURNING id
                """);
            return (long)(await insert.ExecuteScalarAsync(Ct))!;
        }

        public async Task<long> InsertPlayerAsync(string username)
        {
            await using var insert = Db.Admin.CreateCommand(
                """
                INSERT INTO identity.player (id, kind, username, display_name, password_hash, invite_code, referral_path)
                SELECT s.id, 1, $1, $1 || 'show', 'AQAAAAIAAYagAAAAEPlaceholderHashForCardTestsOnly==',
                       'zz' || translate(lpad(s.id::text, 6, '0'), '01', 'ab'), text2ltree(s.id::text)
                  FROM (SELECT nextval('identity.player_id_seq') AS id) AS s
                RETURNING id
                """);
            insert.Parameters.Add(new NpgsqlParameter { Value = username });
            return (long)(await insert.ExecuteScalarAsync(Ct))!;
        }

        public async ValueTask DisposeAsync()
        {
            await Backoffice.DisposeAsync();
            await Db.DisposeAsync();
        }
    }
}
