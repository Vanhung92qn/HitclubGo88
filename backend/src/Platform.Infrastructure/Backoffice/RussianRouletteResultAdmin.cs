using System.Data;
using System.Globalization;
using System.Net;
using System.Text.Json.Nodes;
using Games.RussianRoulette;
using Microsoft.Extensions.Configuration;
using Npgsql;
using NpgsqlTypes;
using Platform.Infrastructure.Identity;

namespace Platform.Infrastructure.Backoffice;

/// <summary>
/// A pending Cò Quay Nga set result (chỉnh cầu): who fires first and which chamber holds the live round at the game's next close, with
/// the gunman that leaves standing (the rules', never a second copy of them: <see cref="Outcome.Of"/>).
/// </summary>
public sealed record RussianRouletteResultOverrideRow(int Starter, int Winner, int Chamber, string CreatedBy, DateTimeOffset CreatedAt, string? Note);

/// <summary>What an outcome shown would do to the newest round's real money, by the game's own rules (<see cref="RoundRules.Settle"/>).</summary>
public sealed record RussianRoulettePreview(int Starter, int Winner, int Chamber, long Staked, long Returned, long HouseNet);

/// <summary>
/// The admin panel's set result (chỉnh cầu, P8) for Cò Quay Nga 611, connected as backoffice_app — a copy of Tam Hoa's
/// (<see cref="TamHoaResultAdmin"/>), itself Bát Môn's. The game host lays the pending result at the CLOSE of the game's next round, before
/// a pop or auto-lose (RussianRouletteRoundStore.CloseAsync; contract §8.3), and marks the round "admin set". A SET replaces any pending
/// one; it is refused while public sign-up is open (the lab gate, docs/TINH-NANG-CHO-PHEP.md). Clearing cancels a pending one. Every set,
/// refusal and clear writes an audit.event row in the same transaction. What an outcome would do is worked out here by the game's rules on
/// the board's money — never by a copy of them. The board is read through game.russianroulette_admin_table (V932): this role reads no
/// round, position or bet table itself, and the board's own role none of a round's draw or key.
/// </summary>
public sealed class RussianRouletteResultAdmin(NpgsqlDataSource dataSource, IConfiguration configuration)
{
    public const short GameId = RussianRouletteGame.GameId;

    private const string PendingSql =
        "SELECT starter, chamber, created_by, created_at, note FROM game.russianroulette_result_override WHERE game_id = $1 AND status = 1";

    /// <summary>
    /// The chỉnh cầu page's board: the round numbered <paramref name="counter"/>, or the newest when null — its outcome only once closed —,
    /// its money per gate, its real bettors, the last settled rounds, the pending set result, the jackpot; with what only the rules know
    /// (<see cref="Decorate"/>).
    /// </summary>
    public async Task<string> TableAsync(long? counter, CancellationToken cancellationToken)
    {
        var board = await BoardAsync(counter, cancellationToken).ConfigureAwait(false);
        Decorate(board);
        return board.ToJsonString();
    }

    /// <summary>What <paramref name="starter"/> firing first and chamber <paramref name="chamber"/> would do to the newest round's money.</summary>
    public async Task<RussianRoulettePreview> PreviewAsync(int starter, int chamber, CancellationToken cancellationToken)
    {
        var outcome = Settable(starter, chamber);
        var board = await BoardAsync(null, cancellationToken).ConfigureAwait(false);
        var settlement = RoundRules.Settle(outcome, MoneyOf(board));
        return new RussianRoulettePreview(
            outcome.Starter, outcome.Winner, outcome.Chamber, settlement.Staked, settlement.Paid, settlement.HouseNet);
    }

    /// <summary>
    /// What the page shows beyond the rows, from the rules so that it cannot differ from them: what the round's outcome leaves the house,
    /// what each of the twelve outcomes would leave it (<see cref="HouseIf"/>), and the gunman a pending set leaves standing.
    /// </summary>
    internal static void Decorate(JsonObject board)
    {
        ArgumentNullException.ThrowIfNull(board);
        if (board["round"] is JsonObject round && round["starter"] is JsonValue starter && round["chamber"] is JsonValue chamber)
        {
            var settlement = RoundRules.Settle(Outcome.Of((int)starter, (int)chamber), MoneyOf(board));
            round["staked"] = settlement.Staked;
            // A settled round is told by what it paid: the table it was paid by may be an older one (game.russianroulette_round.rules_version).
            var paid = (int)round["status"]! == SettledStatus
                ? board["bettors"]!.AsArray().Sum(bettor => (long?)bettor!["returned"] ?? 0)
                : settlement.Paid;
            round["paid"] = paid;
            round["houseNet"] = settlement.Staked - paid;
        }

        board["houseIf"] = HouseIf(board);

        if (board["pending"] is JsonObject pending)
        {
            pending["winner"] = Outcome.Of((int)pending["starter"]!, (int)pending["chamber"]!).Winner;
        }
    }

    public async Task<RussianRouletteResultOverrideRow?> PendingAsync(CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = new NpgsqlCommand(PendingSql, connection);
        AddGame(command);
        return await ReadRowAsync(command, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Sets (or replaces) the outcome the game's next close lays; the pending set as written. Null: refused while public sign-up is open
    /// (the lab gate) — audited, nothing set.
    /// </summary>
    public async Task<RussianRouletteResultOverrideRow?> SetAsync(
        int starter, int chamber, long actorUserId, string actorUsername, string? note, IPAddress? ip, CancellationToken cancellationToken)
    {
        var outcome = Settable(starter, chamber);
        var by = $"admin:{actorUsername}";
        var detail = string.Create(CultureInfo.InvariantCulture, $"\"starter\":{outcome.Starter},\"chamber\":{outcome.Chamber}");
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken).ConfigureAwait(false);

        if (!IdentityOptions.RegistrationClosed(configuration))
        {
            await BackofficeAudit.WriteAsync(
                connection, transaction, actorUserId, "russianroulette.result.set.refused", Target, $"{{{detail},\"reason\":\"sign_up_open\"}}", ip, cancellationToken).ConfigureAwait(false);
            await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
            return null;
        }

        await CancelPendingAsync(connection, transaction, cancellationToken).ConfigureAwait(false);
        await using (var insert = new NpgsqlCommand(
            "INSERT INTO game.russianroulette_result_override (game_id, starter, chamber, created_by, note) VALUES ($1, $2, $3, $4, $5)", connection, transaction))
        {
            AddGame(insert);
            insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = (short)outcome.Starter });
            insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = (short)outcome.Chamber });
            insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = by });
            insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = (object?)note ?? DBNull.Value });
            await insert.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        await BackofficeAudit.WriteAsync(
            connection, transaction, actorUserId, "russianroulette.result.set", Target, $"{{{detail}}}", ip, cancellationToken).ConfigureAwait(false);

        RussianRouletteResultOverrideRow? pending;
        await using (var read = new NpgsqlCommand(PendingSql, connection, transaction))
        {
            AddGame(read);
            pending = await ReadRowAsync(read, cancellationToken).ConfigureAwait(false);
        }

        await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
        return pending ?? throw new InvalidOperationException("The set result just written is not pending.");
    }

    /// <summary>Cancels the game's pending set; whether there was one (audited only then).</summary>
    public async Task<bool> ClearAsync(long actorUserId, IPAddress? ip, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken).ConfigureAwait(false);

        var cancelled = await CancelPendingAsync(connection, transaction, cancellationToken).ConfigureAwait(false);
        if (cancelled > 0)
        {
            await BackofficeAudit.WriteAsync(connection, transaction, actorUserId, "russianroulette.result.clear", Target, "{}", ip, cancellationToken).ConfigureAwait(false);
        }

        await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
        return cancelled > 0;
    }

    /// <summary>
    /// Whether <paramref name="starter"/> is a gunman's gate (10 green, 11 red) and <paramref name="chamber"/> a chamber 1..6: the twelve
    /// outcomes a round can have. The gunman left standing follows from the pair and is never asked for (contract §2's invariant).
    /// </summary>
    public static bool IsSettable(int starter, int chamber) => Entries.IsColour(starter) && Entries.IsChamber(chamber);

    /// <summary>The outcome of a settable pair; anything else is the caller's mistake.</summary>
    internal static Outcome Settable(int starter, int chamber) => IsSettable(starter, chamber)
        ? Outcome.Of(starter, chamber)
        : throw new ArgumentOutOfRangeException(
            nameof(chamber), $"A Cò Quay Nga result is a gunman 10 or 11 firing first and a chamber 1 to 6, not {starter} and {chamber}.");

    /// <summary>A settled round (game.russianroulette_round.status).</summary>
    private const int SettledStatus = 3;

    /// <summary>The audit rows' target: the game, as every Cò Quay Nga set names it (russianroulette.result.*).</summary>
    private static string Target => string.Create(CultureInfo.InvariantCulture, $"game:{GameId}");

    /// <summary>
    /// The board's round's real money: each gate's stake, cut in bets of at most what one bet takes (a return is the stake times a whole
    /// multiplier — 2 on a gunman, 6 on a chamber —, nothing rounded, so the cut changes no sum).
    /// </summary>
    private static List<PlacedBet> MoneyOf(JsonObject board)
    {
        var bets = new List<PlacedBet>();
        foreach (var gate in board["gates"]!.AsArray().Select(gate => gate!.AsObject()))
        {
            var on = (int)gate["gate"]!;
            for (var left = (long)gate["stake"]!; left > 0; left -= BetAdmission.MostPerGate)
            {
                bets.Add(new PlacedBet(0, on, Math.Min(left, BetAdmission.MostPerGate)));
            }
        }

        return bets;
    }

    /// <summary>
    /// What the round's real money leaves the house under each of the twelve outcomes, in <see cref="Outcome.All"/>'s order: the plain
    /// measure of where the money is before the close. Worked out by the game's own rules, as the preview is.
    /// </summary>
    private static JsonArray HouseIf(JsonObject board)
    {
        var bets = MoneyOf(board);
        return new([.. Outcome.All.Select(outcome => (JsonNode)new JsonObject
        {
            ["starter"] = outcome.Starter,
            ["winner"] = outcome.Winner,
            ["chamber"] = outcome.Chamber,
            ["houseNet"] = RoundRules.Settle(outcome, bets).HouseNet,
        })]);
    }

    private async Task<JsonObject> BoardAsync(long? counter, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = new NpgsqlCommand("SELECT game.russianroulette_admin_table($1, $2)::text", connection);
        AddGame(command);
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = (object?)counter ?? DBNull.Value });
        var board = (string?)await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false)
            ?? throw new InvalidOperationException("The board function returned nothing.");
        return JsonNode.Parse(board)!.AsObject();
    }

    private static async Task<int> CancelPendingAsync(NpgsqlConnection connection, NpgsqlTransaction transaction, CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(
            "UPDATE game.russianroulette_result_override SET status = 3 WHERE game_id = $1 AND status = 1", connection, transaction);
        AddGame(command);
        return await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    private static async Task<RussianRouletteResultOverrideRow?> ReadRowAsync(NpgsqlCommand command, CancellationToken cancellationToken)
    {
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            return null;
        }

        var outcome = Outcome.Of(reader.GetInt16(0), reader.GetInt16(1));
        return new RussianRouletteResultOverrideRow(
            outcome.Starter,
            outcome.Winner,
            outcome.Chamber,
            reader.GetString(2),
            reader.GetFieldValue<DateTimeOffset>(3),
            await reader.IsDBNullAsync(4, cancellationToken).ConfigureAwait(false) ? null : reader.GetString(4));
    }

    /// <summary>$1 the game.</summary>
    private static void AddGame(NpgsqlCommand command) =>
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = GameId });
}
