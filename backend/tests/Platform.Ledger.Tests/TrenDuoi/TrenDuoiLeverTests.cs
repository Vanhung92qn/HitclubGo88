using Games.TrenDuoi;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using Platform.Core.Time;
using Platform.Infrastructure.Backoffice;
using Platform.Infrastructure.Games.TrenDuoi;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.TrenDuoi;

/// <summary>
/// The admin's levers on real PostgreSQL (docs/THIET-KE-TREN-DUOI.md §9): a set card shows once and marks its step, the stored
/// card staying as it was; auto-lose shows a losing card; a lever that cannot be read leaves the stored card; the jackpot's amount
/// moves through the ledger; and the board, read as the admin host, holds no next card.
/// </summary>
public sealed class TrenDuoiLeverTests(PostgresFixture fixture)
{
    private const long Funds = 1_000_000;
    private const long Stake = 1_000;
    private const int NineOfSpades = 32;
    private const int TenOfSpades = 36;
    private const int KingOfSpades = 48;
    private const int AceOfSpades = 0;
    private const int AceOfHearts = 3;
    private const int AceOfClubs = 1;
    private const int EightOfSpades = 28;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static async Task<TrenDuoiWorld> WorldAsync(TestDatabase db, bool labClosed = true, NpgsqlDataSource? levers = null)
    {
        // The lever's own draws are not the game's scripted cards.
        var lever = new TrenDuoiCardLever(levers ?? db.App, new CryptoRandomSource(), labClosed, NullLogger<TrenDuoiCardLever>.Instance);
        return await TrenDuoiWorld.CreateAsync(db, Ct, lever: lever);
    }

    private static TrenDuoiAdmin Admin(TestDatabase db, string open = "false") => new(
        NpgsqlDataSource.Create(PostgresFixture.AsBackofficeRole(db.AppConnectionString)),
        new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Identity:RegistrationOpen"] = open }).Build(),
        BusinessCalendar.FromTimeZoneId(BusinessCalendar.DefaultTimeZoneId),
        TimeProvider.System);

    private static Task SetAsync(TestDatabase db, long player, int card) => AsOwnerAsync(
        db, $"SELECT game.admin_set_trenduoi_card({player}, {card}::smallint, 'admin:tests', NULL)");

    private static async Task AsOwnerAsync(TestDatabase db, string sql)
    {
        await using var command = db.Admin.CreateCommand(sql);
        await command.ExecuteNonQueryAsync(Ct);
    }

    /// <summary>An admin user: an audit row names who, or nobody.</summary>
    private static async Task<long> ActorAsync(TestDatabase db)
    {
        await using var insert = db.Admin.CreateCommand(
            """
            INSERT INTO backoffice.admin_user (username, display_name, password_hash, totp_secret, status)
            VALUES ('smokeadmin', 'smokeadmin', 'AQAAAAIAAYagAAAAEPlaceholderHashForBaccaratTestsOnly==', decode(repeat('00', 32), 'hex'), 1)
            RETURNING id
            """);
        return (long)(await insert.ExecuteScalarAsync(Ct))!;
    }

    [Fact]
    public async Task A_set_card_shows_once_and_the_step_says_so_and_the_stored_card_is_kept_in_it()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await WorldAsync(db);
        var (player, watch, session) = await world.OpenAsync(Funds, Stake, NineOfSpades, TenOfSpades, Ct);
        world.Cards.Next(NineOfSpades);
        await SetAsync(db, player.Id, EightOfSpades);

        var step = (await world.GuessAsync(session.SessionId, player.Id, watch, Direction.Down, Ct)).Step!;

        Assert.Equal(EightOfSpades, step.Card);
        Assert.Equal(1_679, step.Credit);
        Assert.Equal(1_679, await world.EscrowAsync(session.SessionId, Ct));
        Assert.True(await db.ScalarAsync<bool>($"SELECT steered FROM game.trenduoi_step WHERE session_id = {session.SessionId} AND step = 1"));
        Assert.Equal(TenOfSpades, await db.ScalarAsync<short>($"SELECT drawn_card FROM game.trenduoi_step WHERE session_id = {session.SessionId} AND step = 1"));
        Assert.Equal(2, await db.ScalarAsync<short>("SELECT status FROM game.trenduoi_result_override"));

        // Used: the next guess shows the card stored for it.
        var next = (await world.GuessAsync(session.SessionId, player.Id, watch, Direction.Up, Ct)).Step!;
        Assert.Equal(NineOfSpades, next.Card);
        Assert.False(await db.ScalarAsync<bool>($"SELECT steered FROM game.trenduoi_step WHERE session_id = {session.SessionId} AND step = 2"));
    }

    [Fact]
    public async Task Three_set_aces_pop_the_jackpot()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await WorldAsync(db);
        var (player, watch, session) = await world.OpenAsync(Funds, Stake, NineOfSpades, TenOfSpades, Ct);
        long? jackpot = null;
        var direction = Direction.Up;
        foreach (var ace in new[] { AceOfSpades, AceOfHearts, AceOfClubs })
        {
            await SetAsync(db, player.Id, ace);
            var step = (await world.GuessAsync(session.SessionId, player.Id, watch, direction, Ct)).Step!;
            jackpot = step.Jackpot;
            direction = Direction.Down;
        }

        Assert.Equal(20_010, jackpot);
        Assert.Equal(20_000, await world.PoolAsync(Stake, Ct));
    }

    [Fact]
    public async Task Auto_lose_at_a_hundred_shows_a_losing_card_and_marks_the_step()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await WorldAsync(db);
        await AsOwnerAsync(db, "INSERT INTO game.result_control (game_id, auto_lose, auto_lose_percent, updated_by) VALUES (206, true, 100, 'admin:tests')");
        var (player, watch, session) = await world.OpenAsync(Funds, Stake, NineOfSpades, TenOfSpades, Ct);

        var step = (await world.GuessAsync(session.SessionId, player.Id, watch, Direction.Up, Ct)).Step!;

        Assert.True(step.Lost);
        Assert.True(new Card(step.Card).Value < 9);
        Assert.True(await db.ScalarAsync<bool>($"SELECT steered FROM game.trenduoi_step WHERE session_id = {session.SessionId} AND step = 1"));
        Assert.Equal(TenOfSpades, await db.ScalarAsync<short>($"SELECT drawn_card FROM game.trenduoi_step WHERE session_id = {session.SessionId} AND step = 1"));
    }

    [Fact]
    public async Task Auto_lose_leaves_a_guess_that_cannot_lose_to_its_stored_card()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await WorldAsync(db);
        await AsOwnerAsync(db, "INSERT INTO game.result_control (game_id, auto_lose, auto_lose_percent, updated_by) VALUES (206, true, 100, 'admin:tests')");
        var (player, watch, session) = await world.OpenAsync(Funds, Stake, AceOfSpades, KingOfSpades, Ct);

        var step = (await world.GuessAsync(session.SessionId, player.Id, watch, Direction.Down, Ct)).Step!;

        Assert.Equal(KingOfSpades, step.Card);
        Assert.False(step.Lost);
    }

    [Fact]
    public async Task Sign_up_open_no_lever_applies()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await WorldAsync(db, labClosed: false);
        await AsOwnerAsync(db, "INSERT INTO game.result_control (game_id, auto_lose, auto_lose_percent, updated_by) VALUES (206, true, 100, 'admin:tests')");
        var (player, watch, session) = await world.OpenAsync(Funds, Stake, NineOfSpades, TenOfSpades, Ct);
        await SetAsync(db, player.Id, EightOfSpades);

        var step = (await world.GuessAsync(session.SessionId, player.Id, watch, Direction.Up, Ct)).Step!;

        Assert.Equal(TenOfSpades, step.Card);
        Assert.False(step.Lost);
    }

    [Fact]
    public async Task A_lever_that_cannot_be_read_leaves_the_stored_card()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        // A data source that never connects: every read of the levers fails.
        await using var dead = NpgsqlDataSource.Create("Host=127.0.0.1;Port=1;Database=x;Username=x;Password=x;Timeout=1");
        var world = await WorldAsync(db, levers: dead);
        var (player, watch, session) = await world.OpenAsync(Funds, Stake, NineOfSpades, TenOfSpades, Ct);

        var step = (await world.GuessAsync(session.SessionId, player.Id, watch, Direction.Up, Ct)).Step!;

        Assert.Equal(TenOfSpades, step.Card);
        Assert.False(await db.ScalarAsync<bool>($"SELECT steered FROM game.trenduoi_step WHERE session_id = {session.SessionId} AND step = 1"));
    }

    [Fact]
    public async Task The_admins_amount_for_a_jackpot_moves_through_the_ledger_once()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await WorldAsync(db);
        await world.Store.EnsureSeededAsync(Stake, Ct);
        var house = await world.HouseAsync(Ct);

        var actor = await ActorAsync(db);
        Assert.Equal(TrenDuoiAdminResult.BelowSeed, await Admin(db).SetJackpotAsync(Stake, 19_999, actor, "tests", null, Ct));
        Assert.Equal(TrenDuoiAdminResult.Ok, await Admin(db).SetJackpotAsync(Stake, 500_000, actor, "tests", null, Ct));
        Assert.Equal(20_000, await world.PoolAsync(Stake, Ct));

        Assert.Equal(1, await world.Store.ApplyJackpotOrdersAsync(Ct));
        Assert.Equal(0, await world.Store.ApplyJackpotOrdersAsync(Ct));

        Assert.Equal(500_000, await world.PoolAsync(Stake, Ct));
        Assert.Equal(house - 480_000, await world.HouseAsync(Ct));
        Assert.Equal(480_000, await db.ScalarAsync<long>("SELECT moved FROM game.trenduoi_jackpot_order"));
    }

    [Fact]
    public async Task The_board_read_as_the_admin_host_shows_the_game_and_no_next_card()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await WorldAsync(db);
        // A next card that shows on nothing else: 51 is the K♥, no stake or credit reads as it among the cards.
        var (player, _, session) = await world.OpenAsync(Funds, Stake, NineOfSpades, 51, Ct);
        var admin = Admin(db);
        Assert.Equal(TrenDuoiAdminResult.Ok, await admin.SetCardAsync(player.Id, EightOfSpades, "a note", await ActorAsync(db), "tests", null, Ct));

        var board = System.Text.Json.Nodes.JsonNode.Parse(await admin.BoardAsync(Ct))!;

        var row = board["sessions"]![0]!;
        Assert.Equal(session.SessionId, row["sessionId"]!.GetValue<long>());
        Assert.Equal(player.Id, row["playerId"]!.GetValue<long>());
        Assert.False(string.IsNullOrEmpty(row["username"]!.GetValue<string>()));
        var first = Assert.Single(row["steps"]!.AsArray())!;
        Assert.Equal(NineOfSpades, first["card"]!.GetValue<int>());
        Assert.Null(first["drawn"]);
        Assert.Equal(EightOfSpades, row["pendingCard"]!.GetValue<int>());
        Assert.Equal(5, board["pools"]!.AsArray().Count);
        Assert.Equal(1, board["day"]!["sessions"]!.GetValue<int>());
        Assert.True(Assert.Single(board["players"]!.AsArray())!["playing"]!.GetValue<bool>());
        Assert.Equal(1, Assert.Single(board["hours"]!.AsArray())!["sessions"]!.GetValue<int>());
        Assert.True(board["leversOn"]!.GetValue<bool>());
        Assert.DoesNotContain("next", board.ToJsonString(), StringComparison.OrdinalIgnoreCase);

        // Nor can the role behind the board read it, whatever a later function asks.
        var refused = await Assert.ThrowsAsync<PostgresException>(() => AsOwnerAsync(
            db, "BEGIN; SET LOCAL ROLE admin_board_reader; SELECT next_card FROM game.trenduoi_session; COMMIT"));
        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, refused.SqlState);
    }

    [Fact]
    public async Task Sign_up_open_the_admin_is_refused_and_it_is_audited()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await WorldAsync(db);
        var player = await world.Players.PlayerAsync(Funds, Ct);

        Assert.Equal(TrenDuoiAdminResult.Disabled, await Admin(db, open: "true").SetCardAsync(player.Id, EightOfSpades, null, await ActorAsync(db), "tests", null, Ct));

        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM game.trenduoi_result_override"));
        Assert.Equal(1L, await db.ScalarAsync<long>("SELECT count(*) FROM audit.event WHERE action = 'trenduoi.card.set.refused'"));
    }
}
