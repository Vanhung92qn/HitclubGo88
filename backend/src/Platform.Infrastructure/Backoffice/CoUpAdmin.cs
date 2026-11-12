using System.Text;
using System.Text.Json.Nodes;
using Games.CoUp;
using Microsoft.Extensions.Configuration;
using Npgsql;
using NpgsqlTypes;

namespace Platform.Infrastructure.Backoffice;

/// <summary>
/// The admin panel's Cờ Úp page (gid 402; docs/THIET-KE-CO-UP.md §11.2, version 2 §11.7), connected as backoffice_app: the board (V337's
/// game.coup_admin_table — the switch, the bias, the bots' settings, every open table with its players, its live round and the round it just
/// ended, the orders, the last rounds, the business day and each player's part), the business day in full (game.coup_admin_day), and one
/// round in full (game.coup_admin_round); and its writes (CoUpAdmin.Write.cs). Rounds come back as their arrangement and moves; they are played again here
/// with the pure rules, as the game host plays them, so every piece the page draws is the one played — the face-down ones as what they really
/// are (Q18: the admin's page only; no frame of the client ever carries it).
/// </summary>
public sealed partial class CoUpAdmin(NpgsqlDataSource dataSource, IConfiguration configuration)
{
    /// <summary>The client's gid: Cờ Úp.</summary>
    public const short GameId = 402;

    /// <summary>How many of a live round's last moves the board carries (the page's move list; a round rarely runs longer).</summary>
    public const int LiveLines = 200;

    /// <summary>The board, its business day from <paramref name="since"/>; each live round played again into where every piece stands.</summary>
    public async Task<string> BoardAsync(DateTimeOffset since, CancellationToken cancellationToken)
    {
        var board = await ReadAsync("SELECT game.coup_admin_table($1, $2)::text", since, null, cancellationToken).ConfigureAwait(false)
            ?? throw new InvalidOperationException("game.coup_admin_table answered NULL.");
        foreach (var table in board["tables"]!.AsArray())
        {
            foreach (var key in (ReadOnlySpan<string>)["round", "last"])
            {
                if (table![key] is JsonObject round)
                {
                    var replay = Replay(round);
                    round["view"] = View(replay.Round, replay.Truth);
                    round["lines"] = new JsonArray([.. replay.Steps.TakeLast(LiveLines).Select(Line)]);
                    round["edges"] = Edges(replay.Truth);
                    round.Remove("moves");
                    round.Remove("arrangement");
                }
            }
        }

        board["voids"] = await VoidOrdersAsync(cancellationToken).ConfigureAwait(false);
        return board.ToJsonString();
    }

    /// <summary>The business day from <paramref name="since"/>: totals and each end reason, the money, every ended round, every player.</summary>
    public async Task<string> DayAsync(DateTimeOffset since, CancellationToken cancellationToken) =>
        (await ReadAsync("SELECT game.coup_admin_day($1, $2)::text", since, null, cancellationToken).ConfigureAwait(false)
            ?? throw new InvalidOperationException("game.coup_admin_day answered NULL.")).ToJsonString();

    /// <summary>One round in full: the opening, every move and the board after it, the arrangement's edge; null when there is none.</summary>
    public async Task<string?> RoundAsync(long roundId, CancellationToken cancellationToken)
    {
        if (await ReadAsync("SELECT game.coup_admin_round($1, $2)::text", null, roundId, cancellationToken).ConfigureAwait(false) is not { } round)
        {
            return null;
        }

        var replay = Replay(round);
        round["opening"] = View(Round.Start(), replay.Truth);
        round["steps"] = new JsonArray([.. replay.Steps.Select(step =>
        {
            var line = Line(step);
            line["view"] = step.View;
            return (JsonNode)line;
        })]);
        round["view"] = View(replay.Round, replay.Truth);
        round["edges"] = Edges(replay.Truth);
        round.Remove("moves");
        round.Remove("arrangement");
        return round.ToJsonString();
    }

    /// <summary>A round played again from its arrangement and its moves, as the store played it: each move must be taken.</summary>
    private static (Round Round, Arrangement Truth, List<Step> Steps) Replay(JsonObject round)
    {
        var truth = Arrangement.Parse(round["arrangement"]!.GetValue<string>());
        var played = Round.Start();
        var steps = new List<Step>();
        foreach (var move in round["moves"]!.AsArray())
        {
            var ply = move!["ply"]!.GetValue<int>();
            var side = ply % 2 == 1 ? Side.Red : Side.Black;
            var result = played.Play(side, new Move(move["from"]!.GetValue<int>(), move["to"]!.GetValue<int>()), truth);
            var done = result.Played ?? throw new InvalidOperationException($"Co Up round {round["id"]}: move {ply} is not taken by the rules ({result.Refused}).");
            steps.Add(new Step(ply, side, done, move["spentMs"]!.GetValue<long>(), move["bankAfterMs"]!.GetValue<long>(), move["playedAt"]!.DeepClone(),
                View(played, truth)));
        }

        return (played, truth, steps);
    }

    /// <summary>
    /// Where every piece stands: <c>board</c> — 90 letters in square order, '.' empty, a piece by what it really is (Red upper case, Black
    /// lower: P pawn, A advisor, E elephant, H horse, C cannon, R chariot, K general); <c>hidden</c> — '1' where the piece is still face
    /// down (it moves as its square's kind); the side to move, the pieces taken, whether the side to move is in check.
    /// </summary>
    private static JsonObject View(Round round, Arrangement truth)
    {
        var board = new StringBuilder(Squares.Count);
        var hidden = new StringBuilder(Squares.Count);
        for (var square = 0; square < Squares.Count; square++)
        {
            if (round.Board[square] is not { } piece)
            {
                board.Append('.');
                hidden.Append('0');
                continue;
            }

            var kind = piece.Hidden ? truth.KindAt(square) : piece.Kind;
            board.Append(piece.Side == Side.Red ? Letter(kind) : char.ToLowerInvariant(Letter(kind)));
            hidden.Append(piece.Hidden ? '1' : '0');
        }

        return new JsonObject
        {
            ["board"] = board.ToString(),
            ["hidden"] = hidden.ToString(),
            ["toMove"] = (int)round.ToMove,
            ["inCheck"] = round.End is null && Moves.InCheck(round.Board, round.ToMove),
            ["captures"] = new JsonArray([.. round.Captures.Select(c => (JsonNode)new JsonObject
            {
                ["ply"] = c.Ply,
                ["by"] = (int)c.By,
                ["kind"] = (int)c.Kind,
                ["hidden"] = c.WasHidden,
            })]),
        };
    }

    // One move as the page lists it: who, the notation (a turn-over says what came up), what moved (as its square's kind when it was face
    // down), what it took, whether it checks, the clock.
    private static JsonObject Line(Step step) => new()
    {
        ["ply"] = step.Ply,
        ["side"] = (int)step.Side,
        ["notation"] = Notation.Of(step.Played),
        ["from"] = step.Played.From,
        ["to"] = step.Played.To,
        ["kind"] = (int)step.Played.Kind,
        ["flipped"] = step.Played.Flipped,
        ["movedAs"] = (int)(step.Played.Flipped ? Squares.OriginKind(step.Played.From) ?? step.Played.Kind : step.Played.Kind),
        ["captured"] = step.Played.Captured is { } taken ? (int)taken : null,
        ["capturedHidden"] = step.Played.CapturedHidden,
        ["status"] = (int)step.Played.Status,
        ["spentMs"] = step.SpentMs,
        ["bankAfterMs"] = step.BankAfterMs,
        ["playedAt"] = step.PlayedAt,
    };

    // The arrangement's strength for each side and Red's edge (ArrangementLevers, Q19): what a bias or an order would have looked at.
    private static JsonObject Edges(Arrangement truth) => new()
    {
        ["red"] = ArrangementLevers.Strength(truth, Side.Red),
        ["black"] = ArrangementLevers.Strength(truth, Side.Black),
        ["redEdge"] = ArrangementLevers.Edge(truth, Side.Red),
    };

    private static char Letter(PieceKind kind) => kind switch
    {
        PieceKind.Pawn => 'P',
        PieceKind.Advisor => 'A',
        PieceKind.Elephant => 'E',
        PieceKind.Horse => 'H',
        PieceKind.Cannon => 'C',
        PieceKind.Chariot => 'R',
        PieceKind.General => 'K',
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Not a piece kind."),
    };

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

    private static NpgsqlParameter Smallint(short value) => new() { NpgsqlDbType = NpgsqlDbType.Smallint, Value = value };

    private static NpgsqlParameter Bigint(long value) => new() { NpgsqlDbType = NpgsqlDbType.Bigint, Value = value };

    private sealed record Step(int Ply, Side Side, PlayedMove Played, long SpentMs, long BankAfterMs, JsonNode? PlayedAt, JsonObject View);
}
