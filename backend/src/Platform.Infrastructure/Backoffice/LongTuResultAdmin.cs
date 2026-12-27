using System.Data;
using System.Globalization;
using System.Net;
using System.Text.Json.Nodes;
using Games.LongTu;
using Microsoft.Extensions.Configuration;
using Npgsql;
using NpgsqlTypes;
using Platform.Infrastructure.Identity;

namespace Platform.Infrastructure.Backoffice;

/// <summary>
/// A pending Long Tu set result (chỉnh cầu): who is to win — 1 blue, 2 red, 3 a draw — at the game's next close that can be made to end
/// that way, with how many closes have passed it by because none could (<paramref name="Missed"/>, contract §8.3).
/// </summary>
public sealed record LongTuResultOverrideRow(int Result, string CreatedBy, DateTimeOffset CreatedAt, string? Note, int Missed);

/// <summary>
/// What a result would do to the newest round's real money, by the game's own rules (<see cref="RoundRules.Settle"/>), and whether a lever
/// can still reach it (<see cref="Lever.Reachable(IReadOnlyList{int}, IReadOnlyList{int})"/>): null until all three cards of each side are
/// up, because only then is it known which pairs are left to deal.
/// </summary>
public sealed record LongTuPreview(int Result, bool? Reachable, long Staked, long Returned, long HouseNet);

/// <summary>
/// The admin panel's set result (chỉnh cầu, P8) for Long Tu 612, connected as backoffice_app — a copy of Tam Hoa's
/// (<see cref="TamHoaResultAdmin"/>). The game host lays the pending result at the CLOSE of the game's next round, before auto-lose
/// (LongTuRoundStore.CloseAsync; contract §8.3), and marks the round "admin set". A SET replaces any pending one; it is refused while
/// public sign-up is open (the lab gate, docs/TINH-NANG-CHO-PHEP.md). Clearing cancels a pending one. Every set, refusal and clear writes
/// an audit.event row in the same transaction.
/// <para>
/// 🔴 Long Tu's lever can MISS: by the close three cards of each side are face up and were bet on, so only the last card of each side may
/// be swapped and an outcome can be out of reach ("blue wins" while blue is twenty behind). Then the round ends as it was dealt, the
/// standing order stays pending and its <c>missed</c> grows — which this page shows, so the admin is never left wondering. Whether an
/// outcome is still reachable is the rules' answer on the cards the board hands over, never a second copy of them here.
/// </para>
/// The board is read through game.longtu_admin_table (V941): this role reads no round or bet table itself, and the board's own role reads
/// no card that is not turned over yet and never the round's key.
/// </summary>
public sealed class LongTuResultAdmin(NpgsqlDataSource dataSource, IConfiguration configuration)
{
    public const short GameId = LongTuGame.GameId;

    private const string PendingSql =
        "SELECT result, created_by, created_at, note, missed FROM game.longtu_result_override WHERE game_id = $1 AND status = 1";

    /// <summary>
    /// The chỉnh cầu page's board: the round numbered <paramref name="counter"/>, or the newest when null — its cards up, its cells and
    /// their quotes, its real bettors, the last settled rounds, the set results —, with what only the rules know (<see cref="Decorate"/>).
    /// </summary>
    public async Task<string> TableAsync(long? counter, CancellationToken cancellationToken)
    {
        var board = await BoardAsync(counter, cancellationToken).ConfigureAwait(false);
        Decorate(board);
        return board.ToJsonString();
    }

    /// <summary>What the result <paramref name="result"/> would do to the newest round's money, and whether a lever can still reach it.</summary>
    public async Task<LongTuPreview> PreviewAsync(int result, CancellationToken cancellationToken)
    {
        var outcome = Outcome(result);
        var board = await BoardAsync(null, cancellationToken).ConfigureAwait(false);
        return Weigh(board, outcome);
    }

    /// <summary>
    /// What the page shows beyond the rows, from the rules so that it cannot differ from them: what each side holds on the table
    /// (<see cref="Deck.ScoreOf(IReadOnlyList{int})"/>), what each of the three results would leave the house and which of them a lever can
    /// still reach, and — once the round is closed — what its own result left.
    /// </summary>
    internal static void Decorate(JsonObject board)
    {
        ArgumentNullException.ThrowIfNull(board);
        if (board["round"] is not JsonObject round)
        {
            return;
        }

        var (blue, red) = CardsOf(round);
        round["blueScore"] = Deck.ScoreOf(blue);
        round["redScore"] = Deck.ScoreOf(red);

        var bets = MoneyOf(board);
        round["staked"] = bets.Sum(bet => bet.Amount);
        if (round["result"] is JsonValue result)
        {
            var settlement = RoundRules.Settle(Outcome((int)result), bets);
            round["paid"] = settlement.Paid;
            round["houseNet"] = settlement.HouseNet;
        }

        var weighed = new JsonArray();
        foreach (var outcome in new[] { RoundOutcome.Blue, RoundOutcome.Red, RoundOutcome.Draw })
        {
            var weigh = Weigh(board, outcome);
            weighed.Add(new JsonObject
            {
                ["result"] = weigh.Result,
                ["reachable"] = weigh.Reachable,
                ["paid"] = weigh.Returned,
                ["houseNet"] = weigh.HouseNet,
            });
        }

        round["weighed"] = weighed;
    }

    public async Task<LongTuResultOverrideRow?> PendingAsync(CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = new NpgsqlCommand(PendingSql, connection);
        AddGame(command);
        return await ReadRowAsync(command, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Sets (or replaces) the result the game's next close lays; the pending set as written. Null: refused while public sign-up is open (the
    /// lab gate) — audited, nothing set.
    /// </summary>
    public async Task<LongTuResultOverrideRow?> SetAsync(
        int result, long actorUserId, string actorUsername, string? note, IPAddress? ip, CancellationToken cancellationToken)
    {
        var outcome = Outcome(result);
        var by = $"admin:{actorUsername}";
        var detail = string.Create(CultureInfo.InvariantCulture, $"\"result\":{(short)outcome}");
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken).ConfigureAwait(false);

        if (!IdentityOptions.RegistrationClosed(configuration))
        {
            await BackofficeAudit.WriteAsync(
                connection, transaction, actorUserId, "longtu.result.set.refused", Target, $"{{{detail},\"reason\":\"sign_up_open\"}}", ip, cancellationToken).ConfigureAwait(false);
            await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
            return null;
        }

        await CancelPendingAsync(connection, transaction, cancellationToken).ConfigureAwait(false);
        await using (var insert = new NpgsqlCommand(
            "INSERT INTO game.longtu_result_override (game_id, result, created_by, note) VALUES ($1, $2, $3, $4)", connection, transaction))
        {
            AddGame(insert);
            insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = (short)outcome });
            insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = by });
            insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = (object?)note ?? DBNull.Value });
            await insert.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        await BackofficeAudit.WriteAsync(connection, transaction, actorUserId, "longtu.result.set", Target, $"{{{detail}}}", ip, cancellationToken).ConfigureAwait(false);

        LongTuResultOverrideRow? pending;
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
            await BackofficeAudit.WriteAsync(connection, transaction, actorUserId, "longtu.result.clear", Target, "{}", ip, cancellationToken).ConfigureAwait(false);
        }

        await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
        return cancelled > 0;
    }

    /// <summary>Whether <paramref name="result"/> is a result of a round: 1 blue · 2 red · 3 a draw.</summary>
    public static bool IsSettable(int? result) => result is { } wanted && Enum.IsDefined((RoundOutcome)(short)wanted) && wanted is >= 1 and <= 3;

    /// <summary>An outcome; anything else is the caller's mistake.</summary>
    internal static RoundOutcome Outcome(int result) => IsSettable(result)
        ? (RoundOutcome)(short)result
        : throw new ArgumentOutOfRangeException(nameof(result), result, "A Long Tu result is 1 blue, 2 red or 3 a draw.");

    /// <summary>The audit rows' target: the game, as every Long Tu set names it (longtu.result.*).</summary>
    private static string Target => string.Create(CultureInfo.InvariantCulture, $"game:{GameId}");

    /// <summary>
    /// What <paramref name="outcome"/> would leave the house on the board's money, and whether a lever can still lay it: the cards up on
    /// each side are the rules' to answer from, and until all three are up (the close's standing) there is no answer — null.
    /// </summary>
    private static LongTuPreview Weigh(JsonObject board, RoundOutcome outcome)
    {
        var bets = MoneyOf(board);
        var settlement = RoundRules.Settle(outcome, bets);
        return new LongTuPreview(
            (short)outcome, ReachableFrom(board, outcome), settlement.Staked, settlement.Paid, settlement.HouseNet);
    }

    /// <summary>
    /// Whether the board's round can still be made to end in <paramref name="outcome"/>: only with three cards up on each side and the
    /// round still taking bets — a closed round has been laid already, and before the last turn the cards the lever will choose between are
    /// not on the table yet (and the board holds none that is not turned over).
    /// </summary>
    private static bool? ReachableFrom(JsonObject board, RoundOutcome outcome)
    {
        if (board["round"] is not JsonObject round || round["status"] is not JsonValue status || (int)status != 1)
        {
            return null;
        }

        var (blue, red) = CardsOf(round);
        return blue.Count == RoundRules.Turns && red.Count == RoundRules.Turns
            ? Lever.Reachable(blue, red).Contains(outcome)
            : null;
    }

    /// <summary>The cards the board hands over for each side: the ones turned over, or all four once they are shown.</summary>
    private static (IReadOnlyList<int> Blue, IReadOnlyList<int> Red) CardsOf(JsonObject round) =>
        (CardsOf(round["blue"]), CardsOf(round["red"]));

    private static IReadOnlyList<int> CardsOf(JsonNode? cards) =>
        cards is JsonArray array ? [.. array.Select(card => (int)card!)] : [];

    /// <summary>
    /// The board's round's real money as the rules take it: each cell's stake at the quote the round published for it, cut into bets of at
    /// most what one player may hold on a cell (a return is the stake times the quote in hundredths — stakes are whole 500s, so the cut
    /// changes no sum). A cell no bet reached is left out, and so is a cell the round never quoted: no bet can be on it.
    /// </summary>
    private static List<PlacedBet> MoneyOf(JsonObject board)
    {
        var bets = new List<PlacedBet>();
        foreach (var cell in board["cells"]!.AsArray().Select(cell => cell!.AsObject()))
        {
            var turn = (int)cell["turn"]!;
            var side = (BetSide)(short)(int)cell["side"]!;
            var odds = (int)cell["odds"]!;
            for (var left = (long)cell["stake"]!; left > 0 && odds > Odds.Closed; left -= BetAdmission.MostPerCell)
            {
                bets.Add(new PlacedBet(0, turn, side, Math.Min(left, BetAdmission.MostPerCell), odds));
            }
        }

        return bets;
    }

    private async Task<JsonObject> BoardAsync(long? counter, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = new NpgsqlCommand("SELECT game.longtu_admin_table($1, $2)::text", connection);
        AddGame(command);
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = (object?)counter ?? DBNull.Value });
        var board = (string?)await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false)
            ?? throw new InvalidOperationException("The board function returned nothing.");
        return JsonNode.Parse(board)!.AsObject();
    }

    private static async Task<int> CancelPendingAsync(NpgsqlConnection connection, NpgsqlTransaction transaction, CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(
            "UPDATE game.longtu_result_override SET status = 3 WHERE game_id = $1 AND status = 1", connection, transaction);
        AddGame(command);
        return await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    private static async Task<LongTuResultOverrideRow?> ReadRowAsync(NpgsqlCommand command, CancellationToken cancellationToken)
    {
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            return null;
        }

        return new LongTuResultOverrideRow(
            reader.GetInt16(0),
            reader.GetString(1),
            reader.GetFieldValue<DateTimeOffset>(2),
            await reader.IsDBNullAsync(3, cancellationToken).ConfigureAwait(false) ? null : reader.GetString(3),
            reader.GetInt32(4));
    }

    /// <summary>$1 the game.</summary>
    private static void AddGame(NpgsqlCommand command) =>
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = GameId });
}
