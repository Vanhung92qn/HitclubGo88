using System.Text.Json;
using Games.XiDach;
using Microsoft.Extensions.Configuration;
using Npgsql;
using NpgsqlTypes;
using Platform.Core.Ledger;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.XiDach;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.TaiXiu;

namespace Platform.Ledger.Tests.XiDach;

/// <summary>
/// One database with Xì Dách's store over it, connected as the RUNTIME role like the hosts. Players are real rows (made the way Tài
/// Xỉu's tests make them); the game's switch, closed by its migration, is opened. A round's times move as the OWNER with the triggers
/// off (<see cref="ShiftAsync"/>) so a test need not wait for a phase; its cards come from a <see cref="ScriptedDeck"/>.
/// </summary>
internal sealed class XiDachWorld
{
    /// <summary>Xì Dách AutoDrawTo21, the version V721 adds (its lease, its switch and its public tables).</summary>
    public const short GameId = XiDachVariants.AutoDrawTo21GameId;

    private XiDachWorld(TestDatabase db, IConfiguration? configuration, short version)
    {
        Db = db;
        Version = version;
        Store = new XiDachRoundStore(db.App, db.Ledger, version, configuration);
        Players = new TaiXiuWorld(db);
    }

    /// <summary>The version this world's store plays: <see cref="GameId"/> unless a test names another.</summary>
    public short Version { get; }

    /// <summary>The lab: public sign-up closed, so the admin's levers choose the dealer's cards (docs/THIET-KE-XI-HOANG-GIA.md §18).</summary>
    public static IConfiguration SignUpClosed { get; } = new ConfigurationBuilder()
        .AddInMemoryCollection(new Dictionary<string, string?> { ["Identity:RegistrationOpen"] = "false" })
        .Build();

    /// <summary>Public sign-up open: the levers are off.</summary>
    public static IConfiguration SignUpOpen { get; } = new ConfigurationBuilder()
        .AddInMemoryCollection(new Dictionary<string, string?> { ["Identity:RegistrationOpen"] = "true" })
        .Build();

    public TestDatabase Db { get; }

    public XiDachRoundStore Store { get; }

    /// <summary>For its players and logins only.</summary>
    public TaiXiuWorld Players { get; }

    public static async Task<XiDachWorld> CreateAsync(
        TestDatabase db, CancellationToken cancellationToken, IConfiguration? configuration = null, short version = GameId)
    {
        Assert.NotNull(await new GameSwitchStore(db.App).SetAsync(version, open: true, "the tests", "open for the tests", cancellationToken));
        return new XiDachWorld(db, configuration, version);
    }

    /// <summary>
    /// The world on a database migrated part of the way (a migration's test): its switch opened by the owner. <see cref="GameSwitchStore"/>
    /// reads every family's rounds, and a family that comes later in the stream has no table yet.
    /// </summary>
    public static async Task<XiDachWorld> PartWayAsync(TestDatabase db, short version = GameId)
    {
        Assert.Equal(
            1L,
            await db.ScalarAsync<long>(
                $"""
                WITH opened AS (
                    UPDATE game.game_switch SET open = true, changed_at = clock_timestamp(), changed_by = 'the tests', note = 'open for the tests'
                     WHERE game_id = {version}
                    RETURNING game_id)
                SELECT count(*) FROM opened
                """));
        return new XiDachWorld(db, configuration: null, version);
    }

    /// <summary>
    /// The admin's set result for a table, written as the admin host writes it: game.admin_set_xidach_result run by backoffice_app (V262).
    /// The id written, or null when it was refused.
    /// </summary>
    public Task<long?> SetResultAsync(long tableId, HandKind kind, int? points, bool pair, CancellationToken cancellationToken = default) =>
        SetResultAsync(Version, tableId, kind, points, pair, cancellationToken);

    /// <summary>The same, naming the game: a table of another game is refused.</summary>
    public async Task<long?> SetResultAsync(short gameId, long tableId, HandKind kind, int? points, bool pair, CancellationToken cancellationToken = default)
    {
        await using var backoffice = NpgsqlDataSource.Create(PostgresFixture.AsBackofficeRole(Db.AppConnectionString));
        await using var command = backoffice.CreateCommand("SELECT game.admin_set_xidach_result($1, $2, $3, $4, $5, 'admin:tester', NULL)::text");
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = gameId });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = tableId });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = (short)kind });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = points is { } value ? (short)value : DBNull.Value });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Boolean, Value = pair });
        using var answer = JsonDocument.Parse((string)(await command.ExecuteScalarAsync(cancellationToken))!);
        return answer.RootElement.TryGetProperty("id", out var id) ? id.GetInt64() : null;
    }

    /// <summary>A set result as stored: its status, the round it was applied to, whether it was reached, and why not.</summary>
    public async Task<(short Status, long? RoundId, bool? Reached, string? Reason)> SetResultRowAsync(long id, CancellationToken cancellationToken = default)
    {
        await using var read = Db.Admin.CreateCommand("SELECT status, round_id, reached, reason FROM game.xidach_result_override WHERE id = $1");
        read.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = id });
        await using var row = await read.ExecuteReaderAsync(cancellationToken);
        Assert.True(await row.ReadAsync(cancellationToken), $"no set result {id}");
        return (row.GetInt16(0), row.IsDBNull(1) ? null : row.GetInt64(1), row.IsDBNull(2) ? null : row.GetBoolean(2), row.IsDBNull(3) ? null : row.GetString(3));
    }

    public async Task<XiDachLease> LeaseAsync(string host = "host-a", CancellationToken cancellationToken = default) =>
        await Store.TryAcquireLeaseAsync(host, Guid.NewGuid(), TimeSpan.FromMinutes(5), cancellationToken)
        ?? throw new InvalidOperationException("The lease is held elsewhere.");

    /// <summary>The public tables of the world's version in the lobby's order: the first plays with nobody (V260, V721).</summary>
    public async Task<long> PublicTableAsync(int index = 1, CancellationToken cancellationToken = default) =>
        (await Store.ReadPublicTablesAsync(cancellationToken))[index].Table.Id;

    /// <summary>A player with <paramref name="funds"/> coins, seated at the table.</summary>
    public async Task<TestPlayer> SeatedAsync(long tableId, long funds, CancellationToken cancellationToken = default)
    {
        var player = await Players.PlayerAsync(funds, cancellationToken);
        var (answer, _) = await Store.SitAsync(tableId, player.Id, funds, cancellationToken);
        Assert.True(answer.IsDone, $"sit: {answer}");
        return player;
    }

    /// <summary>A round open at the table, its betting begun.</summary>
    public async Task<long> BettingAsync(XiDachLease lease, long tableId, CancellationToken cancellationToken = default)
    {
        var round = await Store.OpenAsync(lease, tableId, cancellationToken) ?? throw new InvalidOperationException("The round did not open.");
        await ShiftAsync(round, TimeSpan.FromSeconds(3), cancellationToken);
        return round;
    }

    /// <summary>A round open at a public table with the guests <paramref name="guests"/> asks (docs/THIET-KE-XI-HOANG-GIA.md §19), its betting begun 1 s ago.</summary>
    public async Task<long> BettingAsync(XiDachLease lease, long tableId, XiDachGuestPlan guests, CancellationToken cancellationToken = default)
    {
        var round = await Store.OpenAsync(lease, tableId, _ => guests, cancellationToken) ?? throw new InvalidOperationException("The round did not open.");
        await ShiftAsync(round, TimeSpan.FromSeconds(3), cancellationToken);
        return round;
    }

    /// <summary>A crowd name (identity.player kind 3: a name, no login, no wallet), made as the owner the way the worker's create-crowd command makes them.</summary>
    public async Task<long> CrowdNameAsync(string name, CancellationToken cancellationToken = default)
    {
        var id = await Db.ScalarAsync<long>("SELECT nextval(pg_get_serial_sequence('identity.player', 'id'))");
        var invite = "zz" + string.Concat((id % 1_000_000).ToString("D6", System.Globalization.CultureInfo.InvariantCulture).Select(digit => "abcdefghjk"[digit - '0']));
        await using var insert = Db.Admin.CreateCommand(
            "INSERT INTO identity.player (id, kind, username, display_name, password_hash, invite_code, referral_path) VALUES ($1, 3, $2, $3, repeat('h', 20), $4, $5::ltree)");
        insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = id });
        insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = "crowd" + id.ToString(System.Globalization.CultureInfo.InvariantCulture) });
        insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = name });
        insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = invite });
        insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = id.ToString(System.Globalization.CultureInfo.InvariantCulture) });
        Assert.Equal(1, await insert.ExecuteNonQueryAsync(cancellationToken));
        return id;
    }

    /// <summary>A plan that seats <paramref name="guests"/> (each with a wallet of 10,000,000) and bets for those it names: (guest, amount, shown after).</summary>
    public static XiDachGuestPlan Guests(IReadOnlyList<long> guests, params (long Guest, long Amount, double ShownAfterSeconds)[] bets) =>
        new([], [.. guests.Select(guest => new XiDachGuestRow(guest, default, 10_000_000))], [.. bets.Select(bet => new XiDachGuestBetPlan(bet.Guest, bet.Amount, TimeSpan.FromSeconds(bet.ShownAfterSeconds)))]);

    public Task<XiDachAnswer> BetAsync(long roundId, long tableId, TestPlayer player, string commandId, params BetAsk[] asks) =>
        Store.PlaceBetsAsync(new XiDachBetOrder(roundId, tableId, player.Id, player.LoginId, commandId, asks), TestContext.Current.CancellationToken);

    /// <summary>A command id as the client makes one: a fresh UUID (game-network.ts:301).</summary>
    public static string Command() => Guid.NewGuid().ToString();

    public static BetAsk MainBet(long total, int hand = 0) => new(BetGate.Main, hand, 0, total);

    public static BetAsk PlayerPair(long total, int hand = 0) => new(BetGate.PlayerPair, hand, 0, total);

    public static BetAsk DealerPair(long total) => new(BetGate.DealerPair, 0, 0, total);

    public static BetAsk Cross(TestPlayer target, long total) => new(BetGate.Cross, 0, target.Id, total);

    /// <summary>Betting over and the round dealt from <paramref name="deck"/>.</summary>
    public async Task<XiDachDealOutcome> DealAsync(XiDachLease lease, long roundId, ScriptedDeck deck, CancellationToken cancellationToken = default)
    {
        await ShiftAsync(roundId, TimeSpan.FromSeconds(20), cancellationToken);
        return await Store.DealAsync(lease, roundId, deck, cancellationToken);
    }

    /// <summary>Into the draw phase: its start moved into the past.</summary>
    public Task DrawingAsync(long roundId, CancellationToken cancellationToken = default) => ShiftAsync(roundId, TimeSpan.FromSeconds(8), cancellationToken);

    /// <summary>The draw phase over and the dealer's plan laid, from <paramref name="deck"/>.</summary>
    public async Task PlanAsync(XiDachLease lease, long roundId, ScriptedDeck deck, CancellationToken cancellationToken = default)
    {
        await ShiftAsync(roundId, TimeSpan.FromMinutes(2), cancellationToken);
        Assert.True(await Store.PlanAsync(lease, roundId, deck, cancellationToken));
    }

    /// <summary>The round's results shown and the round settled.</summary>
    public async Task SettleAsync(XiDachLease lease, long roundId, CancellationToken cancellationToken = default)
    {
        await ShiftAsync(roundId, TimeSpan.FromMinutes(2), cancellationToken);
        Assert.True(await Store.SettleAsync(lease, roundId, cancellationToken));
    }

    public async Task<XiDachRoundRow> RoundAsync(long roundId, CancellationToken cancellationToken = default) =>
        (await Store.ReadRoundAsync(roundId, cancellationToken)).Round ?? throw new InvalidOperationException($"No round {roundId}.");

    /// <summary>
    /// Moves every instant of a round <paramref name="back"/> in time, as the OWNER with the triggers off: whatever was due later is
    /// due that much sooner.
    /// </summary>
    public async Task ShiftAsync(long roundId, TimeSpan back, CancellationToken cancellationToken = default)
    {
        await using var connection = await Db.Admin.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await using (var replica = new NpgsqlCommand("SET LOCAL session_replication_role = replica", connection, transaction))
        {
            await replica.ExecuteNonQueryAsync(cancellationToken);
        }

        await using (var update = new NpgsqlCommand(
            """
            UPDATE game.xidach_round
               SET opens_at = opens_at - $2 * interval '1 millisecond', betting_at = betting_at - $2 * interval '1 millisecond',
                   closes_at = closes_at - $2 * interval '1 millisecond', dealt_at = dealt_at - $2 * interval '1 millisecond',
                   draw_at = draw_at - $2 * interval '1 millisecond', auto_draw_at = auto_draw_at - $2 * interval '1 millisecond',
                   host_at = host_at - $2 * interval '1 millisecond', result_at = result_at - $2 * interval '1 millisecond',
                   finish_at = finish_at - $2 * interval '1 millisecond', end_at = end_at - $2 * interval '1 millisecond',
                   ends_at = ends_at - $2 * interval '1 millisecond', turn_ends_at = turn_ends_at - $2 * interval '1 millisecond',
                   settled_at = settled_at - $2 * interval '1 millisecond', voided_at = voided_at - $2 * interval '1 millisecond'
             WHERE id = $1
            """,
            connection,
            transaction))
        {
            update.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = roundId });
            update.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = (long)back.TotalMilliseconds });
            Assert.Equal(1, await update.ExecuteNonQueryAsync(cancellationToken));
        }

        // The guests' shown bets keep their place in the round's betting.
        await using (var shown = new NpgsqlCommand("UPDATE game.xidach_guest_bet SET shown_at = shown_at - $2 * interval '1 millisecond' WHERE round_id = $1", connection, transaction))
        {
            shown.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = roundId });
            shown.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = (long)back.TotalMilliseconds });
            await shown.ExecuteNonQueryAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
    }

    /// <summary>
    /// A deal of hand 0 for each of <paramref name="hands"/>, in the store's order whatever the players' ids — every first card by player id, the
    /// dealer's first, every second card, the dealer's second — then <paramref name="after"/>, the cards drawn after it in their order.
    /// </summary>
    public static ScriptedDeck Deal(IReadOnlyList<(long Player, string First, string Second)> hands, (string First, string Second) dealer, params string[] after)
    {
        var ordered = hands.OrderBy(hand => hand.Player).ToList();
        return new ScriptedDeck([.. ordered.Select(hand => hand.First), dealer.First, .. ordered.Select(hand => hand.Second), dealer.Second, .. after]);
    }

    /// <summary>Runs a statement as the OWNER with the triggers off: a test's way to break what the code keeps.</summary>
    public async Task AsOwnerAsync(string statement, CancellationToken cancellationToken = default)
    {
        await using var connection = await Db.Admin.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await using (var replica = new NpgsqlCommand("SET LOCAL session_replication_role = replica", connection, transaction))
        {
            await replica.ExecuteNonQueryAsync(cancellationToken);
        }

        await using (var command = new NpgsqlCommand(statement, connection, transaction))
        {
            await command.ExecuteNonQueryAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
    }

    public Task<long> BalanceAsync(AccountId account, CancellationToken cancellationToken = default) => Db.Ledger.GetBalanceAsync(account, cancellationToken);

    /// <summary>The round's escrow: null when it never had one.</summary>
    public Task<long?> EscrowAsync(long roundId, CancellationToken cancellationToken = default) =>
        Db.Ledger.FindBalanceAsync(AccountKind.XiDachRoundEscrow, roundId, cancellationToken);

    /// <summary>The house capital: 0 when the account was never opened.</summary>
    public Task<long> HouseCapitalAsync() => Db.ScalarAsync<long>("SELECT coalesce((SELECT balance FROM ledger.account WHERE kind = 31), 0)");

    /// <summary>How many ledger transactions of this kind name the round.</summary>
    public Task<long> TransactionsAsync(long roundId, TransactionKind kind) =>
        Db.ScalarAsync<long>($"SELECT count(*) FROM ledger.transaction WHERE reference_kind = {LedgerReferenceKind.XiDachRound} AND reference_id = {roundId} AND kind = {(short)kind}");
}

/// <summary>
/// The cards a round is to see, in the order the store draws them: the deal (each hand's first card in player and hand order, the
/// dealer's, each hand's second, the dealer's), then every card drawn after. One instance serves a whole round: every card out in
/// it came from here, so it knows the deck the store draws from — and asserts the store drew from exactly that.
/// </summary>
internal sealed class ScriptedDeck(params string[] codes) : IRandomSource
{
    private readonly Queue<Card> _next = new(codes.Select(Card.Parse));
    private readonly HashSet<int> _out = [];

    public int Left => _next.Count;

    public int NextBelow(int exclusiveMax)
    {
        var card = _next.Count > 0 ? _next.Dequeue() : throw new InvalidOperationException("The script has no card left.");
        Assert.Equal(Card.Count - _out.Count, exclusiveMax);
        var remaining = Enumerable.Range(0, Card.Count).Where(index => !_out.Contains(index)).ToList();
        var pick = remaining.IndexOf(card.Index);
        if (pick < 0)
        {
            throw new InvalidOperationException($"{card.Code} is out already.");
        }

        _out.Add(card.Index);
        return pick;
    }
}
