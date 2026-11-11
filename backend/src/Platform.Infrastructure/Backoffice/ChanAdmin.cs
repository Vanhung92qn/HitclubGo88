using System.Collections.Immutable;
using System.Data;
using System.Globalization;
using System.Net;
using System.Text.Json.Nodes;
using Games.Chan;
using Microsoft.Extensions.Configuration;
using Npgsql;
using NpgsqlTypes;
using Platform.Infrastructure.Games.Chan;
using Platform.Infrastructure.Identity;

namespace Platform.Infrastructure.Backoffice;

public enum ChanAdminResult
{
    Ok,

    /// <summary>Public sign-up is open: the levers are off (the lab gate).</summary>
    Disabled,

    /// <summary>No such player.</summary>
    NoPlayer,

    /// <summary>A value outside its bounds (the database's CHECK refused it; nothing changed).</summary>
    OutOfBounds,
}

/// <summary>What a write came to: the order written, when one was.</summary>
public sealed record ChanAdminOutcome(ChanAdminResult Result, long? Id = null);

/// <summary>The game's settings as the admin writes them (<c>game.chan_settings</c>, V322, bounded there).</summary>
public sealed record ChanSettingsInput(short BiasPercent, short RankTest, short RankBot, short RankVip, short RankOther, bool Bots);

/// <summary>
/// The admin panel's Chắn page (gid 408; docs/THIET-KE-CHAN.md §15.5), connected as backoffice_app: the board (V323's game.chan_admin_table —
/// every open table and its live round, the orders, the last rounds, the business day), one round in full (game.chan_admin_round), the
/// settings (the bias by label, the bots' switch), a player's order for its next round and its cancelling. Rounds come back as their setup
/// and moves; they are replayed here with the pure rules, as the game host does, so every card the page shows is the one played. The
/// levers are refused while public sign-up is open (the lab gate) — cancelling an order, the bias at 0 and the bots' switch are not levers
/// and always go. Every write, and every refusal of the gate, writes an audit.event row in its transaction.
/// </summary>
public sealed class ChanAdmin(NpgsqlDataSource dataSource, IConfiguration configuration)
{
    /// <summary>The client's gid: Chắn.</summary>
    public const short GameId = 408;

    private const string Replaced = "Thay bằng lệnh mới.";
    private const string Cancelled = "Admin huỷ lệnh.";

    /// <summary>The board, its business day from <paramref name="since"/>; each live round replayed into what lies where.</summary>
    public async Task<string> BoardAsync(DateTimeOffset since, CancellationToken cancellationToken)
    {
        var board = await ReadAsync("SELECT game.chan_admin_table($1, $2)::text", since, null, cancellationToken).ConfigureAwait(false)
            ?? throw new InvalidOperationException("game.chan_admin_table answered NULL.");
        foreach (var table in board["tables"]!.AsArray())
        {
            // The round in play, and the one just ended (V324: within two minutes) — the stage shows its result as the client does.
            foreach (var key in new[] { "round", "last" })
            {
                if (table![key] is JsonObject round)
                {
                    var (_, changes, played) = Replay(round);
                    round["view"] = View(played, round);
                    round["dealt"] = Dealt(changes);
                    round["way"] = WayOf(changes);
                    round["moveCount"] = changes.Count;
                    Strip(round);
                }
            }
        }

        return board.ToJsonString();
    }

    /// <summary>
    /// The business day from <paramref name="since"/> (V324 game.chan_admin_day): totals, the money, every ended round and every player;
    /// each round's call read into its patterns (the winner's <c>call:</c> move), and how often each pattern was called.
    /// </summary>
    public async Task<string> DayAsync(DateTimeOffset since, CancellationToken cancellationToken)
    {
        var day = await ReadAsync("SELECT game.chan_admin_day($1, $2)::text", since, null, cancellationToken).ConfigureAwait(false)
            ?? throw new InvalidOperationException("game.chan_admin_day answered NULL.");
        var patterns = new SortedDictionary<int, int>();
        foreach (var round in day["rounds"]!.AsArray())
        {
            var called = CalledOf(round!["call"]?.GetValue<string>());
            round["called"] = new JsonArray([.. called.Select(id => (JsonNode)id)]);
            round.AsObject().Remove("call");
            foreach (var id in called)
            {
                patterns[id] = patterns.GetValueOrDefault(id) + 1;
            }
        }

        day["patterns"] = new JsonArray([.. patterns.Select(p => (JsonNode)new JsonObject { ["id"] = p.Key, ["count"] = p.Value })]);
        return day.ToJsonString();
    }

    /// <summary>One round in full: the hands dealt, every move as it happened, and where every card lies at its end; null when there is none.</summary>
    public async Task<string?> RoundAsync(long roundId, CancellationToken cancellationToken)
    {
        if (await ReadAsync("SELECT game.chan_admin_round($1, $2)::text", null, roundId, cancellationToken).ConfigureAwait(false) is not { } round)
        {
            return null;
        }

        var (_, changes, played) = Replay(round);
        var moves = round["moves"]!.AsArray();
        var lines = new JsonArray();
        for (var index = 0; index < changes.Count; index++)
        {
            // Each move with where every card lay right after it: the page's replay steps through these.
            var move = moves[index]!;
            lines.Add(new JsonObject
            {
                ["atMs"] = move["atMs"]!.GetValue<long>(),
                ["byClock"] = move["kind"]!.GetValue<short>() == ChanMoveRow.ByClock,
                ["place"] = move["place"]?.GetValue<short>(),
                ["events"] = new JsonArray([.. changes[index].Events.Select(Event)]),
                ["state"] = State(changes[index].Round),
            });
        }

        round["view"] = View(played, round);
        round["dealt"] = Dealt(changes);
        round["way"] = WayOf(changes);
        round["lines"] = lines;
        Strip(round);
        return round.ToJsonString();
    }

    /// <summary>The settings: the bias (above 0, a lever: the gate) and the bots' switch (never a lever).</summary>
    public Task<ChanAdminOutcome> SetSettingsAsync(ChanSettingsInput settings, long actorUserId, string actorUsername, IPAddress? ip, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var detail = string.Create(
            CultureInfo.InvariantCulture,
            $"\"bias\":{settings.BiasPercent},\"ranks\":[{settings.RankTest},{settings.RankBot},{settings.RankVip},{settings.RankOther}],\"bots\":{(settings.Bots ? "true" : "false")}");
        return WriteAsync(
            settings.BiasPercent > 0, "chan.settings.set", detail, actorUserId, ip,
            async (connection, transaction, token) =>
            {
                await using var update = new NpgsqlCommand(
                    """
                    UPDATE game.chan_settings
                       SET bias_percent = $2, rank_test = $3, rank_bot = $4, rank_vip = $5, rank_other = $6, bots = $7, updated_by = $8, updated_at = now()
                     WHERE game_id = $1
                    """,
                    connection,
                    transaction);
                update.Parameters.Add(Smallint(GameId));
                update.Parameters.Add(Smallint(settings.BiasPercent));
                update.Parameters.Add(Smallint(settings.RankTest));
                update.Parameters.Add(Smallint(settings.RankBot));
                update.Parameters.Add(Smallint(settings.RankVip));
                update.Parameters.Add(Smallint(settings.RankOther));
                update.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Boolean, Value = settings.Bots });
                update.Parameters.Add(Text($"admin:{actorUsername}"));
                await update.ExecuteNonQueryAsync(token).ConfigureAwait(false);
                return new ChanAdminOutcome(ChanAdminResult.Ok);
            },
            cancellationToken);
    }

    /// <summary>A player's order for its next round of the game (1 Thiên Ù · 2 win early · 3 never win), replacing its pending one.</summary>
    public Task<ChanAdminOutcome> OrderAsync(long playerId, ChanOrderKind kind, string? note, long actorUserId, string actorUsername, IPAddress? ip, CancellationToken cancellationToken)
    {
        var detail = string.Create(CultureInfo.InvariantCulture, $"\"player\":{playerId},\"kind\":{(short)kind}");
        return WriteAsync(
            true, "chan.order.set", detail, actorUserId, ip,
            async (connection, transaction, token) =>
            {
                await using (var replace = new NpgsqlCommand(
                    "UPDATE game.chan_hand_order SET status = 3, reason = $3 WHERE game_id = $1 AND player_id = $2 AND status = 1", connection, transaction))
                {
                    replace.Parameters.Add(Smallint(GameId));
                    replace.Parameters.Add(Bigint(playerId));
                    replace.Parameters.Add(Text(Replaced));
                    await replace.ExecuteNonQueryAsync(token).ConfigureAwait(false);
                }

                await using var insert = new NpgsqlCommand(
                    "INSERT INTO game.chan_hand_order (game_id, player_id, kind, created_by, note) VALUES ($1, $2, $3, $4, $5) RETURNING id", connection, transaction);
                insert.Parameters.Add(Smallint(GameId));
                insert.Parameters.Add(Bigint(playerId));
                insert.Parameters.Add(Smallint((short)kind));
                insert.Parameters.Add(Text($"admin:{actorUsername}"));
                insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = (object?)note ?? DBNull.Value });
                return new ChanAdminOutcome(ChanAdminResult.Ok, (long)(await insert.ExecuteScalarAsync(token).ConfigureAwait(false))!);
            },
            cancellationToken);
    }

    /// <summary>Cancels a pending order: a brake, whether sign-up is open or not. False when it was not pending.</summary>
    public async Task<bool> CancelOrderAsync(long orderId, long actorUserId, IPAddress? ip, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken).ConfigureAwait(false);
        int cancelled;
        await using (var command = new NpgsqlCommand(
            "UPDATE game.chan_hand_order SET status = 3, reason = $3 WHERE id = $1 AND game_id = $2 AND status = 1", connection, transaction))
        {
            command.Parameters.Add(Bigint(orderId));
            command.Parameters.Add(Smallint(GameId));
            command.Parameters.Add(Text(Cancelled));
            cancelled = await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        if (cancelled > 0)
        {
            await BackofficeAudit.WriteAsync(
                connection, transaction, actorUserId, "chan.order.cancel", $"game:{GameId}",
                string.Create(CultureInfo.InvariantCulture, $"{{\"order\":{orderId}}}"), ip, cancellationToken).ConfigureAwait(false);
        }

        await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
        return cancelled > 0;
    }

    // ---------------------------------------------------------------------------------------------------------------------------------
    // A round replayed: the setup and moves the board's functions return, through the very replay the game host uses.
    // ---------------------------------------------------------------------------------------------------------------------------------

    private static (Round Opening, IReadOnlyList<RoundChange> Changes, Round Played) Replay(JsonObject round)
    {
        var steer = round["steer"] is JsonObject s
            ? new ChanSteer(
                (ChanLever)s["lever"]!.GetValue<short>(),
                s["orderId"]?.GetValue<long>(),
                s["targetPlayer"]?.GetValue<long>(),
                [.. Shorts(s["deck"]).Select(id => new Card(id))],
                new StockPolicy([.. Shorts(s["fed"]).Select(seat => (int)seat)], [.. Shorts(s["starved"]).Select(seat => (int)seat)]))
            : null;
        var players = round["playerIds"]!.AsArray().Count;
        var setup = ChanRoundStore.SetupOf(
            players, Shorts(round["deck"]), round["drawer"]!.GetValue<short>(), [.. round["streaks"]!.AsArray().Select(node => node!.GetValue<bool>())],
            (WinRule)round["rule"]!.GetValue<short>(), steer);
        var moves = round["moves"]!.AsArray().Select(node => new ChanMoveRow(
            node!["seq"]!.GetValue<int>(), node["kind"]!.GetValue<short>(), node["place"]?.GetValue<short>(), node["playerId"]?.GetValue<long>(),
            null, node["move"]?.GetValue<string>(), node["atMs"]!.GetValue<long>())).ToList();
        var id = round["id"]!.GetValue<long>();
        var (opening, changes) = ChanRoundStore.Replay(id, setup, round["startedMs"]!.GetValue<long>(), moves);
        return (opening, changes, changes.Count == 0 ? opening : changes[^1].Round);
    }

    // Where every card lies: each seat's hand, laid groups, spot and passed cards; the stock in its order and the card a draw would take now.
    private static JsonObject View(Round round, JsonObject raw)
    {
        var next = round.Stock.Length >= 2 ? round.Setup.Policy.Pick(round) : 0;
        return new JsonObject
        {
            ["stage"] = round.Stage.ToString(),
            ["actor"] = round.Actor,
            ["dealer"] = round.Dealer,
            ["flipped"] = round.Flipped?.Id,
            ["stockGroup"] = round.StockGroup,
            ["stock"] = Ids(round.Stock),
            ["next"] = round.Stock.IsEmpty ? null : next,
            ["offered"] = round.Offered?.Id,
            ["exposure"] = round.Exposure?.Card.Id,
            ["winner"] = round.Winner,
            ["drawnBy"] = round.DrawnBy?.ToString(),
            ["verdict"] = round.Verdict is { } verdict
                ? new JsonObject { ["outcome"] = verdict.Outcome.ToString(), ["points"] = verdict.Points, ["called"] = new JsonArray([.. verdict.Called.Ids.Select(i => (JsonNode)i)]) }
                : null,
            ["policy"] = round.Setup.Policy.IsNone ? null : new JsonObject
            {
                ["fed"] = new JsonArray([.. round.Setup.Policy.Fed.Select(seat => (JsonNode)seat)]),
                ["starved"] = new JsonArray([.. round.Setup.Policy.Starved.Select(seat => (JsonNode)seat)]),
            },
            ["awaited"] = new JsonArray([.. round.Awaited.Select(entry => (JsonNode)new JsonObject { ["seat"] = entry.Seat, ["options"] = entry.Options.ToString(), ["deadline"] = entry.Deadline })]),
            ["seats"] = new JsonArray([.. round.Seats.Select((seat, place) => (JsonNode)new JsonObject
            {
                ["place"] = place,
                ["name"] = raw["names"]?[place]?.GetValue<string>(),
                ["hand"] = Ids(seat.Hand.OrderBy(card => card.Face.Value)),
                ["laid"] = new JsonArray([.. seat.Laid.Select(set => (JsonNode)new JsonObject { ["kind"] = set.Kind.ToString(), ["cards"] = Ids(set.Cards) })]),
                ["spot"] = Ids(seat.Spot),
                ["passed"] = Ids(seat.Passed),
                ["flagged"] = seat.Flagged,
                ["hanging"] = seat.Hanging,
                ["faults"] = new JsonArray([.. seat.Faults.Select(fault => (JsonNode)(int)fault)]),
            })]),
        };
    }

    // Where every card lies, briefly: the replay's step.
    private static JsonObject State(Round round) => new()
    {
        ["stage"] = round.Stage.ToString(),
        ["actor"] = round.Actor,
        ["dealer"] = round.Dealer,
        ["stock"] = round.Stock.Length,
        ["exposure"] = round.Exposure?.Card.Id,
        ["offered"] = round.Offered?.Id,
        ["winner"] = round.Winner,
        ["seats"] = new JsonArray([.. round.Seats.Select(seat => (JsonNode)new JsonObject
        {
            ["hand"] = Ids(seat.Hand.OrderBy(card => card.Face.Value)),
            ["laid"] = new JsonArray([.. seat.Laid.Select(set => (JsonNode)Ids(set.Cards))]),
            ["spot"] = Ids(seat.Spot),
            ["flagged"] = seat.Flagged,
        })]),
    };

    // How the round was won, if it was: on a drawn card, a claim win, or as dealt (Thiên Ù).
    private static string? WayOf(IReadOnlyList<RoundChange> changes) =>
        changes.SelectMany(change => change.Events).OfType<RoundEvent.Won>().Select(won => won.Win.Way.ToString()).FirstOrDefault();

    // The pattern ids of a "call:..." move's text; none for a silent call or no call.
    private static int[] CalledOf(string? call) =>
        call is { Length: > 5 } text && text.StartsWith("call:", StringComparison.Ordinal)
            ? [.. text[5..].Split(',', StringSplitOptions.RemoveEmptyEntries).Select(id => int.Parse(id, NumberStyles.None, CultureInfo.InvariantCulture))]
            : [];

    // Each seat's hand right after the deal (the change that found the dealer), if the round got there.
    private static JsonArray? Dealt(IReadOnlyList<RoundChange> changes) =>
        changes.FirstOrDefault(change => change.Events.Any(e => e is RoundEvent.DealerFound)) is { } deal
            ? new JsonArray([.. deal.Round.Seats.Select(seat => (JsonNode)Ids(seat.Hand.OrderBy(card => card.Face.Value)))])
            : null;

    private static JsonObject Event(RoundEvent happened)
    {
        var line = new JsonObject { ["type"] = happened.GetType().Name };
        switch (happened)
        {
            case RoundEvent.StockChosen(var seat, var group):
                (line["seat"], line["group"]) = (seat, group);
                break;
            case RoundEvent.DealerFound found:
                (line["seat"], line["drawer"], line["cards"]) = (found.Dealer, found.Drawer, Ids([found.Flipped]));
                break;
            case RoundEvent.Opened(var dealer):
                line["seat"] = dealer;
                break;
            case RoundEvent.Discarded(var seat, var card):
                (line["seat"], line["cards"]) = (seat, Ids([card]));
                break;
            case RoundEvent.Drew(var seat, var card):
                (line["seat"], line["cards"]) = (seat, Ids([card]));
                break;
            case RoundEvent.Passed(var seat, var card):
                (line["seat"], line["cards"]) = (seat, Ids([card]));
                break;
            case RoundEvent.Ate ate:
                (line["seat"], line["from"], line["cards"]) = (ate.Seat, ate.FromSeat, Ids([ate.HandCard, ate.Taken]));
                break;
            case RoundEvent.WindowOpened(var card, var seats):
                (line["cards"], line["seats"]) = (Ids([card]), new JsonArray([.. seats.Select(seat => (JsonNode)seat)]));
                break;
            case RoundEvent.Claimed claimed:
                (line["seat"], line["from"], line["cards"]) = (claimed.Seat, claimed.FromSeat, Ids(claimed.HandCards.Append(claimed.Taken)));
                break;
            case RoundEvent.SkippedClaim(var seat):
                line["seat"] = seat;
                break;
            case RoundEvent.Returned returned:
                (line["seat"], line["to"], line["cards"]) = (returned.Seat, returned.ToSeat, Ids([returned.Card]));
                break;
            case RoundEvent.WinDeclared declared:
                (line["seat"], line["byClaim"], line["cards"]) = (declared.Seat, declared.ByClaim, declared.Card is { } winning ? Ids([winning]) : new JsonArray());
                break;
            case RoundEvent.SkippedWin(var seat, var byClaim):
                (line["seat"], line["byClaim"]) = (seat, byClaim);
                break;
            case RoundEvent.Faulted faulted:
                (line["seat"], line["fault"], line["cards"]) = (faulted.Seat, (int)faulted.Fault, Ids(faulted.With is { } with ? [faulted.Card, with] : [faulted.Card]));
                break;
            case RoundEvent.Flagged(var seat):
                line["seat"] = seat;
                break;
            case RoundEvent.Won won:
                (line["seat"], line["way"]) = (won.Seat, won.Win.Way.ToString());
                break;
            case RoundEvent.Called(var seat, var verdict):
                (line["seat"], line["outcome"], line["points"], line["called"]) =
                    (seat, verdict.Outcome.ToString(), verdict.Points, new JsonArray([.. verdict.Called.Ids.Select(i => (JsonNode)i)]));
                break;
            case RoundEvent.Drawn(var reason):
                line["reason"] = reason.ToString();
                break;
            case RoundEvent.MachinePlayed(var seat, var move):
                (line["seat"], line["move"]) = (seat, MoveText.Format(move));
                break;
        }

        return line;
    }

    // The raw setup and moves stay here: the page needs what the replay made of them.
    private static void Strip(JsonObject round)
    {
        round.Remove("deck");
        round.Remove("moves");
        if (round["steer"] is JsonObject steer)
        {
            steer.Remove("deck");
        }
    }

    private static JsonArray Ids(IEnumerable<Card> cards) => new([.. cards.Select(card => (JsonNode)card.Id)]);

    private static short[] Shorts(JsonNode? node) => [.. node!.AsArray().Select(item => item!.GetValue<short>())];

    private async Task<JsonObject?> ReadAsync(string statement, DateTimeOffset? since, long? roundId, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = new NpgsqlCommand(statement, connection);
        command.Parameters.Add(Smallint(GameId));
        command.Parameters.Add(since is { } day
            ? new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.TimestampTz, Value = day.ToUniversalTime() }
            : Bigint(roundId!.Value));
        return await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is string text ? JsonNode.Parse(text)!.AsObject() : null;
    }

    // One write and its audit line, one transaction. A lever is refused while sign-up is open (audited as refused); a value the database's
    // CHECK refuses, or a player it does not know, changes nothing (the savepoint), and is said.
    private async Task<ChanAdminOutcome> WriteAsync(
        bool lever,
        string action,
        string detail,
        long actorUserId,
        IPAddress? ip,
        Func<NpgsqlConnection, NpgsqlTransaction, CancellationToken, Task<ChanAdminOutcome>> write,
        CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken).ConfigureAwait(false);
        if (lever && !IdentityOptions.RegistrationClosed(configuration))
        {
            await RefusedAsync(connection, transaction, action, detail, "sign_up_open", actorUserId, ip, cancellationToken).ConfigureAwait(false);
            return new ChanAdminOutcome(ChanAdminResult.Disabled);
        }

        await transaction.SaveAsync("write", cancellationToken).ConfigureAwait(false);
        ChanAdminOutcome outcome;
        try
        {
            outcome = await write(connection, transaction, cancellationToken).ConfigureAwait(false);
        }
        catch (PostgresException ex) when (ex.SqlState is PostgresErrorCodes.CheckViolation or PostgresErrorCodes.ForeignKeyViolation)
        {
            await transaction.RollbackAsync("write", cancellationToken).ConfigureAwait(false);
            var result = ex.SqlState == PostgresErrorCodes.ForeignKeyViolation ? ChanAdminResult.NoPlayer : ChanAdminResult.OutOfBounds;
            await RefusedAsync(connection, transaction, action, detail, result.ToString().ToLowerInvariant(), actorUserId, ip, cancellationToken).ConfigureAwait(false);
            return new ChanAdminOutcome(result);
        }

        var id = outcome.Id is { } written ? string.Create(CultureInfo.InvariantCulture, $",\"id\":{written}") : string.Empty;
        await BackofficeAudit.WriteAsync(connection, transaction, actorUserId, action, $"game:{GameId}", $"{{{detail}{id}}}", ip, cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
        return outcome;
    }

    private static async Task RefusedAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, string action, string detail, string reason, long actorUserId, IPAddress? ip, CancellationToken cancellationToken)
    {
        await BackofficeAudit.WriteAsync(
            connection, transaction, actorUserId, $"{action}.refused", $"game:{GameId}", $"{{{detail},\"reason\":\"{reason}\"}}", ip, cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
    }

    private static NpgsqlParameter Smallint(short value) => new() { NpgsqlDbType = NpgsqlDbType.Smallint, Value = value };

    private static NpgsqlParameter Bigint(long value) => new() { NpgsqlDbType = NpgsqlDbType.Bigint, Value = value };

    private static NpgsqlParameter Text(string value) => new() { NpgsqlDbType = NpgsqlDbType.Text, Value = value };
}
