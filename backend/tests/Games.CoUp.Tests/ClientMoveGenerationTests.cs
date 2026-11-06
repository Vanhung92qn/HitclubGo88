using System.Text;

namespace Games.CoUp.Tests;

/// <summary>
/// The server's move generation against the client's own (docs/THIET-KE-CO-UP.md §13.2). Every line of <c>Data/client-moves.txt</c>
/// is a position from a random game played by the client's <c>XiangqiBoard.ts</c> (tools/coup_diff/coup_diff.mjs), with the moves the
/// client allows and its check flags; the server must agree on every one. <c>COUP_CLIENT_MOVES</c> points at a bigger file of the
/// same form for a long run.
/// </summary>
public sealed class ClientMoveGenerationTests
{
    [Fact]
    public void The_server_allows_exactly_the_moves_the_client_allows()
    {
        var checkedLines = Compare(Path.Combine(AppContext.BaseDirectory, "Data", "client-moves.txt"), out var withHidden, out var withCheck);

        // The comparison saw data: a known count, positions with face-down pieces and positions in check among them.
        Assert.True(checkedLines >= 1_500, $"Only {checkedLines} positions compared.");
        Assert.True(withHidden >= 500, $"Only {withHidden} positions with face-down pieces.");
        Assert.True(withCheck >= 20, $"Only {withCheck} positions in check.");
    }

    [Fact]
    public void A_long_run_against_the_client_when_a_bigger_file_is_given()
    {
        var path = Environment.GetEnvironmentVariable("COUP_CLIENT_MOVES");
        if (string.IsNullOrEmpty(path))
        {
            return;
        }

        var checkedLines = Compare(path, out _, out _);
        Assert.True(checkedLines > 0);
    }

    private static int Compare(string path, out int withHidden, out int withCheck)
    {
        withHidden = 0;
        withCheck = 0;
        var mismatches = new List<string>();
        var count = 0;
        foreach (var line in File.ReadLines(path))
        {
            if (line.Length == 0)
            {
                continue;
            }

            var parts = line.Split('|');
            var board = Parse(parts[0]);
            var side = parts[1] == "1" ? Side.Red : Side.Black;
            var server = Encode(Moves.Legal(board, side));
            var checks = (Moves.InCheck(board, Side.Red) ? "1" : "0") + (Moves.InCheck(board, Side.Black) ? "1" : "0");
            if (server != parts[2] || checks != parts[3])
            {
                mismatches.Add($"{line}\n  server: {server}|{checks}");
            }

            count++;
            withHidden += parts[0].Contains('*', StringComparison.Ordinal) ? 1 : 0;
            withCheck += parts[3] == "00" ? 0 : 1;
        }

        Assert.True(mismatches.Count == 0, $"{mismatches.Count} of {count} positions differ:\n" + string.Join('\n', mismatches.Take(5)));
        return count;
    }

    private static Board Parse(string cells)
    {
        const string letters = "PAEHCRG";
        var board = Board.Empty;
        for (var square = 0; square < Squares.Count; square++)
        {
            var c = cells[square];
            if (c == '.')
            {
                continue;
            }

            var piece = c == '*'
                ? new Piece(Squares.OriginSide(square), Squares.OriginKind(square)!.Value, true)
                : new Piece(char.IsUpper(c) ? Side.Red : Side.Black, (PieceKind)(letters.IndexOf(char.ToUpperInvariant(c), StringComparison.Ordinal) + 1), false);
            board = board.With(square, piece);
        }

        return board;
    }

    private static string Encode(IEnumerable<Move> moves)
    {
        var text = new StringBuilder();
        foreach (var code in moves.Select(m => $"{m.From:00}{m.To:00}").Order(StringComparer.Ordinal))
        {
            text.Append(code);
        }

        return text.ToString();
    }
}
