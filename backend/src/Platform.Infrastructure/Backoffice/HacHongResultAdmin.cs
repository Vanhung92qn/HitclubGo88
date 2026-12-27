using System.Data;
using System.Globalization;
using System.Net;
using System.Text.Json.Nodes;
using Games.HacHong;
using Microsoft.Extensions.Configuration;
using Npgsql;
using NpgsqlTypes;
using Platform.Infrastructure.Identity;

namespace Platform.Infrastructure.Backoffice;

/// <summary>A pending Hắc Hồng set result (chỉnh cầu): the three cards the game's next close deals, in the order they are turned.</summary>
public sealed record HacHongResultOverrideRow(IReadOnlyList<int> Cards, string CreatedBy, DateTimeOffset CreatedAt, string? Note);

/// <summary>
/// What three cards would do to the newest round's real money, by the game's own rules (<see cref="RoundRules.Settle"/>): the entries they
/// pay, what goes back and what the house keeps. Three cards settle a round outright — nothing else is drawn at the close — so there is one
/// figure here, not the range Bát Môn's wheels need.
/// </summary>
public sealed record HacHongPreview(
    IReadOnlyList<int> Cards, IReadOnlyList<int> WinningEntries, bool StraightFlush, long Staked, long Returned, long HouseNet);

/// <summary>
/// The admin panel's set result (chỉnh cầu, P8) for Hắc Hồng 610, connected as backoffice_app. The game host lays the pending result at the
/// CLOSE of the game's next round, before a pop or auto-lose (HacHongRoundStore.CloseAsync; contract §8.3). A SET replaces any pending one;
/// it is refused while public sign-up is open (the lab gate, docs/TINH-NANG-CHO-PHEP.md). Clearing cancels a pending one. Every set, refusal
/// and clear writes an audit.event row in the same transaction. What three cards would do is worked out here by the game's rules on the
/// board's money — never by a copy of them. The board is read through game.hachong_admin_table (V922): this role reads no round or bet table
/// itself.
/// <para>
/// 🔴 A straight flush may be set like any other hand, and it pays red-or-black, the straight, the flush and its suit — it pops nothing
/// (contract §8.4: a pop is the jackpot's own ask, and only an ask writes <c>result_source</c> 4). The page says so beside the cards.
/// </para>
/// </summary>
public sealed class HacHongResultAdmin(NpgsqlDataSource dataSource, IConfiguration configuration)
{
    public const short GameId = HacHongGame.GameId;

    private const string PendingSql = "SELECT result, created_by, created_at, note FROM game.hachong_result_override WHERE game_id = $1 AND status = 1";

    /// <summary>
    /// The chỉnh cầu page's board: the round numbered <paramref name="counter"/>, or the newest when null — its cards only once closed —, its
    /// money per entry, its guests, its real bettors, the last settled rounds, the pending set result, the jackpot; with what only the rules
    /// know (<see cref="Decorate"/>).
    /// </summary>
    public async Task<string> TableAsync(long? counter, CancellationToken cancellationToken)
    {
        var board = await BoardAsync(counter, cancellationToken).ConfigureAwait(false);
        Decorate(board);
        return board.ToJsonString();
    }

    /// <summary>What <paramref name="cards"/> — three different cards — would do to the newest round's real money.</summary>
    public async Task<HacHongPreview> PreviewAsync(IReadOnlyList<int> cards, CancellationToken cancellationToken)
    {
        var outcome = Outcome.Of(Cards(cards));
        var board = await BoardAsync(null, cancellationToken).ConfigureAwait(false);
        return PreviewOf(outcome, MoneyOf(board));
    }

    /// <summary>
    /// What the page shows beyond the rows, from the rules so that it cannot differ from them: the entries the round's cards pay and what
    /// that leaves the house (once they are shown), the same for every settled round and for the pending set result; and for each entry what
    /// the round's real money on it would pay if it came (<see cref="PaysOf"/>).
    /// </summary>
    internal static void Decorate(JsonObject board)
    {
        ArgumentNullException.ThrowIfNull(board);
        var money = MoneyOf(board);
        if (board["round"] is JsonObject round && round["cards"] is JsonArray cards)
        {
            Mark(round, Outcome.Of(Ints(cards)), money);
        }

        // Each entry with what the round's real money on it gives back if it comes: the page reads it where it reads the stakes.
        board["entries"] = PaysOf(board);

        if (board["history"] is JsonArray history)
        {
            foreach (var past in history.Select(row => row!.AsObject()).Where(row => row["cards"] is JsonArray))
            {
                var outcome = Outcome.Of(Ints(past["cards"]!.AsArray()));
                past["winningEntries"] = Array(outcome.WinningEntries);
                past["straightFlush"] = outcome.IsStraightFlush;
            }
        }

        if (board["pending"] is JsonObject pending && pending["cards"] is JsonArray set)
        {
            Mark(pending, Outcome.Of(Ints(set)), money);
        }
    }

    public async Task<HacHongResultOverrideRow?> PendingAsync(CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = new NpgsqlCommand(PendingSql, connection);
        AddGame(command);
        return await ReadRowAsync(command, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Sets (or replaces) the three cards the game's next close deals; the pending set as written. Null: refused while public sign-up is open
    /// (the lab gate) — audited, nothing set.
    /// </summary>
    public async Task<HacHongResultOverrideRow?> SetAsync(
        IReadOnlyList<int> cards, long actorUserId, string actorUsername, string? note, IPAddress? ip, CancellationToken cancellationToken)
    {
        var three = Cards(cards);
        var by = $"admin:{actorUsername}";
        var detail = string.Create(CultureInfo.InvariantCulture, $"\"cards\":[{string.Join(',', three)}]");
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken).ConfigureAwait(false);

        if (!IdentityOptions.RegistrationClosed(configuration))
        {
            await BackofficeAudit.WriteAsync(
                connection, transaction, actorUserId, "hachong.result.set.refused", Target, $"{{{detail},\"reason\":\"sign_up_open\"}}", ip, cancellationToken).ConfigureAwait(false);
            await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
            return null;
        }

        await CancelPendingAsync(connection, transaction, cancellationToken).ConfigureAwait(false);
        await using (var insert = new NpgsqlCommand(
            "INSERT INTO game.hachong_result_override (game_id, result, created_by, note) VALUES ($1, $2, $3, $4)", connection, transaction))
        {
            AddGame(insert);
            insert.Parameters.Add(new NpgsqlParameter
            {
                NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Smallint,
                Value = three.Select(card => (short)card).ToArray(),
            });
            insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = by });
            insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = (object?)note ?? DBNull.Value });
            await insert.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        await BackofficeAudit.WriteAsync(connection, transaction, actorUserId, "hachong.result.set", Target, $"{{{detail}}}", ip, cancellationToken).ConfigureAwait(false);

        HacHongResultOverrideRow? pending;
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
            await BackofficeAudit.WriteAsync(connection, transaction, actorUserId, "hachong.result.clear", Target, "{}", ip, cancellationToken).ConfigureAwait(false);
        }

        await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
        return cancelled > 0;
    }

    /// <summary>Whether <paramref name="cards"/> are three different cards of the one deck — what a round deals.</summary>
    public static bool IsSettable(IReadOnlyList<int>? cards) =>
        cards is { Count: Deck.Dealt } && cards.All(Deck.IsCard) && cards.Distinct().Count() == Deck.Dealt;

    /// <summary>Three different cards; anything else is the caller's mistake.</summary>
    internal static IReadOnlyList<int> Cards(IReadOnlyList<int> cards)
    {
        ArgumentNullException.ThrowIfNull(cards);
        if (!IsSettable(cards))
        {
            throw new ArgumentOutOfRangeException(nameof(cards), "A Hắc Hồng result is three different cards of 0 to 51.");
        }

        return [.. cards];
    }

    /// <summary>The audit rows' target: the game, as every Hắc Hồng set names it (hachong.result.*).</summary>
    private static string Target => string.Create(CultureInfo.InvariantCulture, $"game:{GameId}");

    private static HacHongPreview PreviewOf(Outcome outcome, IReadOnlyList<PlacedBet> bets)
    {
        var settlement = RoundRules.Settle(outcome, bets);
        return new HacHongPreview(
            outcome.Cards, outcome.WinningEntries, outcome.IsStraightFlush, settlement.Staked, settlement.Paid, settlement.HouseNet);
    }

    /// <summary>The entries <paramref name="outcome"/> pays, and what it leaves the house on the board's real money.</summary>
    private static void Mark(JsonObject row, Outcome outcome, IReadOnlyList<PlacedBet> money)
    {
        row["winningEntries"] = Array(outcome.WinningEntries);
        row["straightFlush"] = outcome.IsStraightFlush;
        row["houseNet"] = RoundRules.Settle(outcome, money).HouseNet;
    }

    /// <summary>
    /// The board's round's real money, bet by bet: each entry's stake, cut into bets of at most what one player may hold on an entry (a
    /// return is the stake times a whole rate in hundredths, nothing rounded, so the cut changes no sum).
    /// </summary>
    private static List<PlacedBet> MoneyOf(JsonObject board)
    {
        var bets = new List<PlacedBet>();
        foreach (var entry in board["entries"]?.AsArray().Select(entry => entry!.AsObject()) ?? [])
        {
            var on = (BetEntry)(int)entry["entry"]!;
            for (var left = (long)entry["stake"]!; left > 0; left -= BetAdmission.MostPerEntry)
            {
                bets.Add(new PlacedBet(0, on, Math.Min(left, BetAdmission.MostPerEntry)));
            }
        }

        return bets;
    }

    /// <summary>
    /// The board's entries again, each with what the round's real money on it gives back if it comes: the entry's plain weight before the
    /// cards are turned. A preview of three cards says what the whole board does.
    /// </summary>
    private static JsonArray PaysOf(JsonObject board)
    {
        var entries = new JsonArray();
        foreach (var entry in board["entries"]?.AsArray().Select(entry => entry!.AsObject()) ?? [])
        {
            var on = (BetEntry)(int)entry["entry"]!;
            var stake = (long)entry["stake"]!;
            entries.Add(new JsonObject
            {
                ["entry"] = (int)on,
                ["stake"] = stake,
                ["players"] = (int)entry["players"]!,
                ["pays"] = checked(stake * Paytable.HundredthsOf(on)) / Paytable.Scale,
            });
        }

        return entries;
    }

    private static int[] Ints(JsonArray array) => [.. array.Select(item => (int)item!)];

    private static JsonArray Array(IEnumerable<int> values) => new([.. values.Select(value => (JsonNode)value)]);

    private async Task<JsonObject> BoardAsync(long? counter, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = new NpgsqlCommand("SELECT game.hachong_admin_table($1, $2)::text", connection);
        AddGame(command);
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = (object?)counter ?? DBNull.Value });
        var board = (string?)await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false)
            ?? throw new InvalidOperationException("The board function returned nothing.");
        return JsonNode.Parse(board)!.AsObject();
    }

    private static async Task<int> CancelPendingAsync(NpgsqlConnection connection, NpgsqlTransaction transaction, CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(
            "UPDATE game.hachong_result_override SET status = 3 WHERE game_id = $1 AND status = 1", connection, transaction);
        AddGame(command);
        return await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    private static async Task<HacHongResultOverrideRow?> ReadRowAsync(NpgsqlCommand command, CancellationToken cancellationToken)
    {
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            return null;
        }

        return new HacHongResultOverrideRow(
            [.. reader.GetFieldValue<short[]>(0).Select(card => (int)card)],
            reader.GetString(1),
            reader.GetFieldValue<DateTimeOffset>(2),
            await reader.IsDBNullAsync(3, cancellationToken).ConfigureAwait(false) ? null : reader.GetString(3));
    }

    /// <summary>$1 the game.</summary>
    private static void AddGame(NpgsqlCommand command) =>
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = GameId });
}
