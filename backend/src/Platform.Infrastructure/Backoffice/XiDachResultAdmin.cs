using System.Data;
using System.Globalization;
using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using Games.XiDach;
using Microsoft.Extensions.Configuration;
using Npgsql;
using NpgsqlTypes;
using Platform.Infrastructure.Identity;

namespace Platform.Infrastructure.Backoffice;

public enum XiDachResultSetResult
{
    Ok,

    /// <summary>Public sign-up is open: the levers are off (the lab gate).</summary>
    Disabled,

    /// <summary>No such table of the game.</summary>
    NoTable,
}

/// <summary>What a set came to: the set result written, when one was.</summary>
public sealed record XiDachResultSetOutcome(XiDachResultSetResult Result, long? Id = null);

/// <summary>
/// The admin panel's set result (chỉnh cầu, P8) for a Xì Dách version (a gid of <see cref="XiDachVariants.All"/>, the caller's to check;
/// docs/THIET-KE-XI-HOANG-GIA.md §18, docs/cong/THIET-KE-XI-DACH-DOI-B.md §3.2), connected as backoffice_app.
/// A set result is one table's: the dealer's hand at the end of its turn and its pair (<see cref="DealerTarget"/>, the owner's Q22), taken by
/// the table's next deal with a main stake — game.admin_set_xidach_result (V262) writes it, replacing the table's pending one. Its target is
/// checked by the game's own rules before anything is written. Refused while public sign-up is open (the lab gate). Clearing cancels a table's
/// pending one. Every set, refusal and clear writes an audit.event row in the same transaction. The board, the business day and one round are
/// V266's read-only functions, with what the rules make of the cards added here.
/// </summary>
public sealed class XiDachResultAdmin(NpgsqlDataSource dataSource, IConfiguration configuration)
{
    /// <summary>
    /// The board (docs/THIET-KE-XI-HOANG-GIA.md §18.6, §18.7): V266's game.xidach_admin_table, and, worked out here by the game's own rules
    /// (one copy of them): for each table's newest round and the round that ended before it, what <see cref="DescribeRound"/> adds; for each
    /// settled round of the history, the dealer's hand and what the house kept.
    /// </summary>
    public async Task<string> TableAsync(short gameId, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = new NpgsqlCommand("SELECT game.xidach_admin_table($1)::text", connection);
        command.Parameters.Add(Smallint(gameId));
        var text = (string?)await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false)
            ?? throw new InvalidOperationException("game.xidach_admin_table answered NULL.");
        var board = JsonNode.Parse(text)?.AsObject() ?? throw new InvalidOperationException("game.xidach_admin_table answered no object.");

        foreach (var table in board["tables"]?.AsArray() ?? [])
        {
            if (table!["round"] is JsonObject round)
            {
                DescribeRound(round);
            }

            if (table["last"] is JsonObject last)
            {
                DescribeRound(last);
            }
        }

        foreach (var settled in board["history"]?.AsArray() ?? [])
        {
            var row = settled!.AsObject();
            Describe(row, "dealer", Hand.DealerAge, "dealerTotal", "dealerLabel");
            row["houseNet"] = (long)row["staked"]! + (long)row["extraPaid"]! - (long)row["returned"]!;
        }

        return board.ToJsonString();
    }

    /// <summary>
    /// The rounds real money was in that ended since <paramref name="since"/> — the start of the business day, which the caller computes
    /// with the business calendar (CLAUDE.md rule 14) — as V266's game.xidach_admin_day builds them, with, worked out here by the rules: each
    /// round's dealer hand and what the house kept, and how often the dealer ended on each outcome and what the house kept on it.
    /// </summary>
    public async Task<string> DayAsync(short gameId, DateTimeOffset since, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = new NpgsqlCommand("SELECT game.xidach_admin_day($1, $2)::text", connection);
        command.Parameters.Add(Smallint(gameId));
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.TimestampTz, Value = since.ToUniversalTime() });
        var text = (string?)await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false)
            ?? throw new InvalidOperationException("game.xidach_admin_day answered NULL.");
        var day = JsonNode.Parse(text)?.AsObject() ?? throw new InvalidOperationException("game.xidach_admin_day answered no object.");

        var outcomes = new Dictionary<string, (int Rounds, long HouseNet)>(StringComparer.Ordinal);
        foreach (var node in day["rounds"]?.AsArray() ?? [])
        {
            var row = node!.AsObject();
            Describe(row, "dealer", Hand.DealerAge, "dealerTotal", "dealerLabel");
            var houseNet = (long)row["stake"]! + (long)row["extraPaid"]! - (long)row["returned"]!;
            row["houseNet"] = houseNet;
            if ((bool)row["voided"]! || OutcomeOf(CardsOf(row["dealer"])) is not { } outcome)
            {
                continue;
            }

            row["outcome"] = outcome;
            var (rounds, net) = outcomes.GetValueOrDefault(outcome);
            outcomes[outcome] = (rounds + 1, net + houseNet);
        }

        day["outcomes"] = new JsonArray([.. Outcomes.Select(key => (JsonNode)new JsonObject
        {
            ["key"] = key,
            ["rounds"] = outcomes.GetValueOrDefault(key).Rounds,
            ["houseNet"] = outcomes.GetValueOrDefault(key).HouseNet,
        })]);
        return day.ToJsonString();
    }

    /// <summary>Round <paramref name="gn"/> as the page opens it (V266): its body worked out as the board's, its table, its people and its moves; null when there is none.</summary>
    public async Task<string?> RoundAsync(short gameId, long gn, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = new NpgsqlCommand("SELECT game.xidach_admin_round($1, $2)::text", connection);
        command.Parameters.Add(Smallint(gameId));
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = gn });
        if (await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is not string text)
        {
            return null;
        }

        var round = JsonNode.Parse(text)?.AsObject() ?? throw new InvalidOperationException("game.xidach_admin_round answered no object.");
        DescribeRound(round);
        return round.ToJsonString();
    }

    /// <summary>
    /// Sets (or replaces) a table's set result. Refused while sign-up is open (<see cref="XiDachResultSetResult.Disabled"/>) and for a table
    /// that is not the game's (<see cref="XiDachResultSetResult.NoTable"/>).
    /// </summary>
    public async Task<XiDachResultSetOutcome> SetAsync(
        short gameId, long tableId, DealerTarget target, long actorUserId, string actorUsername, string? note, IPAddress? ip, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(target);
        var by = $"admin:{actorUsername}";
        var detail = Detail(tableId, target);
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken).ConfigureAwait(false);

        if (!IdentityOptions.RegistrationClosed(configuration))
        {
            await BackofficeAudit.WriteAsync(
                connection, transaction, actorUserId, "xidach.result.set.refused", $"game:{gameId}",
                $"{{{detail},\"reason\":\"sign_up_open\"}}", ip, cancellationToken).ConfigureAwait(false);
            await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
            return new XiDachResultSetOutcome(XiDachResultSetResult.Disabled);
        }

        JsonElement answer;
        await using (var set = new NpgsqlCommand("SELECT game.admin_set_xidach_result($1, $2, $3, $4, $5, $6, $7)::text", connection, transaction))
        {
            set.Parameters.Add(Smallint(gameId));
            set.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = tableId });
            set.Parameters.Add(Smallint((short)target.Kind));
            set.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = target.Points is { } points ? (short)points : DBNull.Value });
            set.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Boolean, Value = target.Pair });
            set.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = by });
            set.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = (object?)note ?? DBNull.Value });
            var text = (string?)await set.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false)
                ?? throw new InvalidOperationException("game.admin_set_xidach_result answered NULL.");
            using var document = JsonDocument.Parse(text);
            answer = document.RootElement.Clone();
        }

        if (answer.TryGetProperty("refused", out _))
        {
            await BackofficeAudit.WriteAsync(
                connection, transaction, actorUserId, "xidach.result.set.refused", $"game:{gameId}",
                $"{{{detail},\"reason\":\"table\"}}", ip, cancellationToken).ConfigureAwait(false);
            await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
            return new XiDachResultSetOutcome(XiDachResultSetResult.NoTable);
        }

        var id = answer.GetProperty("id").GetInt64();
        await BackofficeAudit.WriteAsync(
            connection, transaction, actorUserId, "xidach.result.set", $"game:{gameId}",
            $"{{{detail},\"id\":{id.ToString(CultureInfo.InvariantCulture)}}}", ip, cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
        return new XiDachResultSetOutcome(XiDachResultSetResult.Ok, id);
    }

    /// <summary>
    /// Cancels a table's pending set result, if any: a brake, allowed whether sign-up is open or not. The audit names
    /// <paramref name="gameId"/>; the cancel itself goes by the table alone — backoffice_app may not read game.xidach_table, and while
    /// <see cref="XiDachVariants.All"/> holds 422 alone every Xì Dách table is 422's. 🔴 Before a second version joins it, V594
    /// (docs/cong/THIET-KE-XI-DACH-DOI-B.md §10) grants that read and this cancel names the game.
    /// </summary>
    public async Task<bool> ClearAsync(short gameId, long tableId, long actorUserId, IPAddress? ip, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken).ConfigureAwait(false);
        int cancelled;
        await using (var command = new NpgsqlCommand(
            "UPDATE game.xidach_result_override SET status = 3, reason = 'Admin huỷ lệnh.' WHERE table_id = $1 AND status = 1", connection, transaction))
        {
            command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = tableId });
            cancelled = await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        if (cancelled > 0)
        {
            await BackofficeAudit.WriteAsync(
                connection, transaction, actorUserId, "xidach.result.clear", $"game:{gameId}",
                $"{{\"table\":{tableId.ToString(CultureInfo.InvariantCulture)}}}", ip, cancellationToken).ConfigureAwait(false);
        }

        await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
        return cancelled > 0;
    }

    /// <summary>
    /// What the rules make of the cards at <paramref name="row"/>[<paramref name="key"/>] — 2 to 5 card indexes, or none yet: their count
    /// (at <paramref name="totalKey"/>) and what the client would call them (at <paramref name="labelKey"/>: Xì Bàng, Xì Dách, Ngũ Linh,
    /// Quắc, Non n, n điểm — under <paramref name="age"/> a plain hand is "non").
    /// </summary>
    private static void Describe(JsonObject row, string key, int age, string totalKey, string labelKey)
    {
        if (row[key] is not JsonArray indexes || indexes.Count < 2)
        {
            return;
        }

        var hand = Hand.Of([.. indexes.Select(index => new Card((int)index!))]);
        row[totalKey] = hand.Total;
        row[labelKey] = hand.Kind switch
        {
            HandKind.DoubleAces => "Xì Bàng",
            HandKind.Blackjack => "Xì Dách",
            HandKind.FiveCards => "Ngũ Linh",
            HandKind.Busted or HandKind.OverPoint => "Quắc",
            _ when hand.IsUnderage(age) => string.Create(CultureInfo.InvariantCulture, $"Non {hand.Total}"),
            _ => string.Create(CultureInfo.InvariantCulture, $"{hand.Total} điểm"),
        };
    }

    /// <summary>The dealer's outcomes the day counts, in the page's order: the naturals, the busts, each count the dealer may stand on, under age.</summary>
    private static readonly string[] Outcomes = ["xibang", "xidach", "ngulinh", "quac", "15", "16", "17", "18", "19", "20", "21", "non"];

    /// <summary>
    /// What the rules make of a round as the board shows it (<paramref name="round"/>: V266's round body), beside each hand's and the dealer's
    /// count and kind: each hand's result once the dealer's cards it was checked against are laid (<c>result</c>, <see cref="HandResult"/>:
    /// −2..2; the dealer's first <c>dealerCount</c> cards against the hand's, as the settlement does) and its pair; the dealer's pair; each
    /// bet's return and the extra a double loss asks once its gate's result is known (the main gate by its hand's result, every pair gate —
    /// Cái Đôi the dealer's first two, Con Đôi the hand's, a cross bet the target's hand 0 — by <see cref="Showdown.IsPair"/>, as
    /// <see cref="Paytable"/> pays); and each gate's stake, bettors, return and extra, the return null while a bet on it waits.
    /// </summary>
    private static void DescribeRound(JsonObject round)
    {
        Describe(round, "dealer", Hand.DealerAge, "dealerTotal", "dealerLabel");
        var dealer = CardsOf(round["dealer"]);
        if (dealer.Count >= 2)
        {
            round["dealerPair"] = Showdown.IsPair(dealer);
        }

        var cards = new Dictionary<(long Player, int Hand), IReadOnlyList<Card>>();
        var results = new Dictionary<(long Player, int Hand), HandResult>();
        foreach (var node in round["hands"]?.AsArray() ?? [])
        {
            var hand = node!.AsObject();
            Describe(hand, "cards", Hand.PlayerAge, "total", "label");
            var key = ((long)hand["playerId"]!, (int)hand["handNo"]!);
            var held = CardsOf(hand["cards"]);
            cards[key] = held;
            if (held.Count < 2)
            {
                continue;
            }

            hand["pair"] = Showdown.IsPair(held);
            if (hand["dealerCount"] is JsonValue counted && (int)counted is var count && count >= 2 && dealer.Count >= count)
            {
                var result = Showdown.Of(Hand.Of(held), Hand.Of([.. dealer.Take(count)]));
                hand["result"] = (int)result;
                results[key] = result;
            }
        }

        var gates = new SortedDictionary<int, (long Stake, HashSet<long> Bettors, long Returned, long Extra, bool Waiting)>();
        foreach (var node in round["bets"]?.AsArray() ?? [])
        {
            var bet = node!.AsObject();
            var player = (long)bet["playerId"]!;
            var gate = (int)bet["gate"]!;
            var total = (long)bet["total"]!;
            long? returned = null;
            long extra = 0;
            switch (gate)
            {
                case 1 when results.TryGetValue((player, (int)bet["handNo"]!), out var result):
                    returned = Paytable.MainReturned(total, result);
                    extra = Paytable.MainExtra(total, result);
                    break;
                case 2 when dealer.Count >= 2:
                    returned = Paytable.PairReturned(total, Showdown.IsPair(dealer));
                    break;
                case 3 when cards.TryGetValue((player, (int)bet["handNo"]!), out var own) && own.Count >= 2:
                    returned = Paytable.PairReturned(total, Showdown.IsPair(own));
                    break;
                case 4 when bet["targetId"] is JsonValue target && cards.TryGetValue(((long)target, 0), out var crossed) && crossed.Count >= 2:
                    returned = Paytable.PairReturned(total, Showdown.IsPair(crossed));
                    break;
            }

            if (returned is { } back)
            {
                bet["returned"] = back;
                bet["extra"] = extra;
            }

            var (stake, bettors, sum, extras, waiting) = gates.GetValueOrDefault(gate, (0L, new HashSet<long>(), 0L, 0L, false));
            bettors.Add(player);
            gates[gate] = (stake + total, bettors, sum + (returned ?? 0), extras + extra, waiting || returned is null);
        }

        round["gates"] = new JsonArray([.. gates.Select(g => (JsonNode)new JsonObject
        {
            ["gate"] = g.Key,
            ["stake"] = g.Value.Stake,
            ["bettors"] = g.Value.Bettors.Count,
            ["returned"] = g.Value.Waiting ? null : g.Value.Returned,
            ["extra"] = g.Value.Waiting ? null : g.Value.Extra,
        })]);
    }

    /// <summary>The day's name for a dealer's final hand (<see cref="Outcomes"/>); null for fewer than two cards.</summary>
    private static string? OutcomeOf(List<Card> dealer)
    {
        if (dealer.Count < 2)
        {
            return null;
        }

        var hand = Hand.Of(dealer);
        return hand.Kind switch
        {
            HandKind.DoubleAces => "xibang",
            HandKind.Blackjack => "xidach",
            HandKind.FiveCards => "ngulinh",
            HandKind.Busted or HandKind.OverPoint => "quac",
            _ when hand.IsUnderage(Hand.DealerAge) || hand.Total < 15 => "non",
            _ => hand.Total.ToString(CultureInfo.InvariantCulture),
        };
    }

    private static List<Card> CardsOf(JsonNode? node) =>
        node is JsonArray indexes ? [.. indexes.Select(index => new Card((int)index!))] : [];

    private static string Detail(long tableId, DealerTarget target) =>
        string.Create(
            CultureInfo.InvariantCulture,
            $"\"table\":{tableId},\"kind\":{(int)target.Kind},\"points\":{(target.Points is { } points ? points.ToString(CultureInfo.InvariantCulture) : "null")},\"pair\":{(target.Pair ? "true" : "false")}");

    private static NpgsqlParameter Smallint(short value) => new() { NpgsqlDbType = NpgsqlDbType.Smallint, Value = value };
}
