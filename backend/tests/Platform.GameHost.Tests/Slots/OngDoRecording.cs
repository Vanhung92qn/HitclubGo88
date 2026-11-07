using System.Text.Json.Nodes;
using Games.Slots;
using Games.Slots.Cc30;
using Games.Slots.OngDo;
using static Games.Slots.OngDo.OngDoSymbols;

namespace Platform.GameHost.Tests.Slots;

/// <summary>
/// Ông Đồ's tutorial (cc30-ongdo-9932/scripts/tutorial/TutorialData9932.json: player bot_tutorial, 2022-01-10), copied byte for byte as
/// Slots/TutorialData9932.json — CI has no client repository. The three sessions the old server played in trial play, every frame as it
/// sent it (docs/HOP-DONG-SLOT-CC30.md §18): session 0 one spin of "70", session 1 one of "80", session 2 a spin of "80" that opens ten
/// free spins, the ninth of which pops GRAND. Each is played again here through <see cref="OngDoGame"/>: the paid spins with the
/// draws that land the recorded cells and ribbon cells, the free spins read from the recorded cells (one of them shows the Wild on
/// reel 1, which no draw makes).
/// </summary>
internal static class OngDoRecording
{
    /// <summary>The client's file's SHA-256 (<c>sha256sum</c> in the client repository).</summary>
    public const string Sha256 = "5ca5e2b630df3a4e8fcbc768ec834aa2c795c965bc91000f2dcebb22eb38d490";

    public const string UserId = "bot_tutorial";

    /// <summary>
    /// What the level of session 0, "70", held before it: the client's trial ribbon of "70" (DEFAULT_TRIAL_BONUSROLL, Config9932.ts:193),
    /// which the recorded <c>bro</c> shows slid one cell. Of "80": what session 0's <c>abro</c> tells.
    /// </summary>
    public const string Seventy = "Z100;F;T100;X200;Y500;Z200;U200";

    public const string Eighty = "T200;T100;X200;Y100;Z200;G;Z100";

    public static byte[] Bytes => File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Slots", "TutorialData9932.json"));

    /// <summary>Each session's frames in order: what the file holds under the service, each its <c>data</c>.</summary>
    public static IReadOnlyList<IReadOnlyList<JsonObject>> Sessions { get; } =
    [
        .. JsonNode.Parse(Bytes)!.AsArray().Select(session =>
            (IReadOnlyList<JsonObject>)[.. session!.AsArray().Select(step => step!["9932"]!["data"]!.AsObject())]),
    ];

    /// <summary>The draws of a paid spin of the recording: the cell entering the ribbon, the cells, and the free ribbon if it opens one.</summary>
    public static int[] PaidDraws(JsonObject frame)
    {
        var draws = new List<int>();
        Entering(draws, BonusRoll.Parse(frame["bro"]!.GetValue<string>())[BonusRoll.Length - 1], free: false);
        Cells(draws, Matrix(frame), free: false);
        if (frame["nxbro"] is { } free)
        {
            foreach (var cell in BonusRoll.Parse(free.GetValue<string>()).Cells)
            {
                Entering(draws, cell, free: true);
            }
        }

        return [.. draws];
    }

    /// <summary>The draws of a recorded free spin: the cell entering the free ribbon, then the cells, every reel open.</summary>
    public static int[] FreeDraws(JsonObject frame)
    {
        var draws = new List<int>();
        Entering(draws, BonusRoll.Parse(frame["bro"]!.GetValue<string>())[BonusRoll.Length - 1], free: true);
        Cells(draws, Matrix(frame), free: true);
        return [.. draws];
    }

    /// <summary>The draws of the paid ribbon the free game's last spin leaves (its <c>nxbro</c>).</summary>
    public static int[] RibbonDraws(string roll)
    {
        var draws = new List<int>();
        foreach (var cell in BonusRoll.Parse(roll).Cells)
        {
            Entering(draws, cell, free: false);
        }

        return [.. draws];
    }

    public static short[] Matrix(JsonObject frame) =>
        [.. frame["mx"]!.AsArray().Select(name => OngDoSymbols.Parse(name!.GetValue<string>()) ?? throw new ArgumentException($"\"{name}\" is no symbol of Ông Đồ."))];

    private static void Entering(List<int> draws, BonusCell cell, bool free)
    {
        draws.Add(IndexOf(OngDoOdds.EnteringGlyphs, (short)cell.Glyph));
        if (!cell.IsGold)
        {
            draws.Add(IndexOf(free ? OngDoOdds.FreeCredits : OngDoOdds.NormalCredits, (short)cell.Credit));
        }
    }

    // Each reel's three cells (under a Scatter, the table's first symbol, which it covers), then its Scatter's chance and row.
    private static void Cells(List<int> draws, short[] matrix, bool free)
    {
        for (var reel = 1; reel <= 5; reel++)
        {
            var table = OngDoOdds.CellsOf(reel);
            var row = Array.IndexOf(matrix, Scatter, (reel - 1) * 3, 3) - ((reel - 1) * 3);
            for (var at = 0; at < 3; at++)
            {
                var symbol = matrix[((reel - 1) * 3) + at];
                draws.Add(IndexOf(table, symbol == Scatter ? table.Weights[0].Symbol : symbol));
            }

            if (OngDoOdds.ScatterPpm(reel, free) > 0)
            {
                draws.Add(row >= 0 ? 0 : OngDoOdds.ChanceScale - 1);
                if (row >= 0)
                {
                    draws.Add(row);
                }
            }
        }
    }

    private static int IndexOf(WeightedSymbols table, short symbol)
    {
        var at = 0;
        foreach (var (candidate, weight) in table.Weights)
        {
            if (candidate == symbol)
            {
                return at;
            }

            at += weight;
        }

        throw new ArgumentException($"The table holds no {symbol}.", nameof(symbol));
    }
}
