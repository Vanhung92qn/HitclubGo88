using Games.Sicbo;
using Platform.GameHost.Games.Sicbo.Dragon;

namespace Platform.GameHost.Tests;

/// <summary>
/// Sicbo Dragon's history codes: the gate names its own popup knows. <c>getBetItemByCode</c> maps exactly these 52 strings to a
/// drawing (subgames/ktek_rng_3998/scripts/T413/HistoryPopup3998.js:344-525) and shows nothing for any other, so a round of the
/// player's that names a gate otherwise would come back with blank rows.
/// </summary>
public sealed class SicboDragonHistoryCodesTests
{
    /// <summary>The popup's cases, in the order it writes them — gate 1 to gate 52 of <see cref="Gates.All"/>.</summary>
    private static readonly string[] Codes =
    [
        "EVEN", "ODD", "BIG", "SMALL", "PAIR_1", "PAIR_2",
        "PAIR_3", "PAIR_4", "PAIR_5", "PAIR_6", "TRIPLE_ANY", "TRIPLE_1",
        "TRIPLE_2", "TRIPLE_3", "TRIPLE_4", "TRIPLE_5", "TRIPLE_6", "NUMBERS_12",
        "NUMBERS_13", "NUMBERS_14", "NUMBERS_15", "NUMBERS_16", "NUMBERS_23", "NUMBERS_24",
        "NUMBERS_25", "NUMBERS_26", "NUMBERS_34", "NUMBERS_35", "NUMBERS_36", "NUMBERS_45",
        "NUMBERS_46", "NUMBERS_56", "NUMBER_1", "NUMBER_2", "NUMBER_3", "NUMBER_4",
        "NUMBER_5", "NUMBER_6", "SUM_4", "SUM_5", "SUM_6", "SUM_7",
        "SUM_8", "SUM_9", "SUM_10", "SUM_11", "SUM_12", "SUM_13",
        "SUM_14", "SUM_15", "SUM_16", "SUM_17",
    ];

    [Fact]
    public void Every_gate_is_named_as_its_own_history_popup_reads_it()
    {
        Assert.Equal(Codes.Length, Gates.All.Count);
        Assert.Equal(Codes.Length, Codes.Distinct(StringComparer.Ordinal).Count());
        Assert.Equal(Codes, Gates.All.Select(SicboDragonRest.CodeOf));

        // The order is the gates' own: the popup's nth case is gate n (its ids are 1..52, MAP_GATE_NAME of Config3998.js:186-239).
        Assert.Equal(Enumerable.Range(1, Codes.Length), Gates.All.Select(gate => (int)gate.Id));
        Assert.Equal("EVEN", SicboDragonRest.CodeOf(Gates.Of(1)));
        Assert.Equal("SUM_17", SicboDragonRest.CodeOf(Gates.Of(52)));
    }
}
