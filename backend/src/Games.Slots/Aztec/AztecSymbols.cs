namespace Games.Slots.Aztec;

/// <summary>
/// The symbols of Kho Báu Aztec and what a run of them pays, in coins a way. The codes are the client's own
/// (T778/C6_AZTEC_FullApiAdapter.ts:290-318 <c>symbolIdToCode</c>) and go on the wire unchanged; the table is the one the
/// Vietnamese rule page draws (assets/resources/c6-resources/c6-aztec/textures/i18n/vi/) and the client repeats
/// (T776/C6_AZTEC_SymbolDefinitions.ts, each symbol's <c>payout</c> [3, 4, 5, 6 reels]).
/// </summary>
public static class AztecSymbols
{
    public const short Wild = 2;
    public const short Scatter = 3;
    public const short Ace = 100;
    public const short King = 101;
    public const short Queen = 102;
    public const short Jack = 103;
    public const short Ten = 104;
    public const short Yellow = 200;
    public const short Red = 201;
    public const short Pink = 202;
    public const short Violet = 203;
    public const short Blue = 204;
    public const short Green = 205;

    /// <summary>The shortest run the table pays.</summary>
    public const int ShortestRun = 3;

    /// <summary>The longest run there is: the board's six reels.</summary>
    public const int LongestRun = 6;

    /// <summary>The eleven symbols the table pays, richest first. Neither Wild nor Scatter is one of them.</summary>
    public static readonly IReadOnlyList<short> Paying = [Yellow, Red, Pink, Violet, Blue, Green, Ace, King, Queen, Jack, Ten];

    /// <summary>What a run of 3, 4, 5 and 6 reels pays, in coins a way, for each symbol the table pays.</summary>
    private static readonly Dictionary<short, int[]> Table = new()
    {
        [Yellow] = [30, 40, 60, 80],
        [Red] = [20, 25, 50, 70],
        [Pink] = [10, 25, 40, 60],
        [Violet] = [8, 15, 20, 30],
        [Blue] = [6, 10, 12, 15],
        [Green] = [6, 10, 12, 15],
        [Ace] = [4, 6, 8, 10],
        [King] = [4, 6, 8, 10],
        [Queen] = [1, 2, 3, 4],
        [Jack] = [1, 2, 3, 4],
        [Ten] = [1, 2, 3, 4],
    };

    /// <summary>Whether the table pays this symbol at all. Wild pays nothing of its own and Scatter pays nothing.</summary>
    public static bool Pays(short symbol) => Table.ContainsKey(symbol);

    /// <summary>What one way of a run over this many reels pays, in coins; 0 for a run the table does not pay.</summary>
    public static int Pay(short symbol, int reels) =>
        reels >= ShortestRun && reels <= LongestRun && Table.TryGetValue(symbol, out var row) ? row[reels - ShortestRun] : 0;

    /// <summary>Whether a Wild standing here counts as <paramref name="symbol"/>: it stands in for everything but the Scatter.</summary>
    public static bool SubstitutedBy(short symbol) => Pays(symbol);
}
