using Games.NumberGame;

namespace Games.NumberGame.Tests;

/// <summary>
/// What a <c>bet_type</c> off the wire means. The client's high and low buttons send the same two names for four different gates, so the
/// name alone never decides: the version of the table and the segment do (docs/cong/go88/HOP-DONG-NUMBER-GAME.md §1.3), and on a Mini
/// table's segment 1 — where both Warrior buttons send <c>next_l</c>, defect N4 — the label in <c>bet_desc</c> does.
/// </summary>
public sealed class NumberGameBetTypeTests
{
    /// <summary>A plain name and the gate it is: the name, and the kind and index it comes back as.</summary>
    public static TheoryData<string, NumberGameBetKind, short> Names => new()
    {
        { "no1", NumberGameBetKind.OneNumber, 1 },
        { "no75", NumberGameBetKind.OneNumber, 75 },
        { "col3", NumberGameBetKind.Column, 3 },
        { "row15", NumberGameBetKind.Row, 15 },
        { "group3_5", NumberGameBetKind.Group3, 5 },
        { "group5_2", NumberGameBetKind.Group5, 2 },
        { "over", NumberGameBetKind.Over, 0 },
        { "under", NumberGameBetKind.Under, 0 },
        { "odd", NumberGameBetKind.Odd, 0 },
        { "even", NumberGameBetKind.Even, 0 },
        { "next_combo_oe", NumberGameBetKind.ComboOverEven, 0 },
        { "next_combo_oo", NumberGameBetKind.ComboOverOdd, 0 },
        { "next_combo_ue", NumberGameBetKind.ComboUnderEven, 0 },
        { "next_combo_uo", NumberGameBetKind.ComboUnderOdd, 0 },
    };

    [Theory]
    [MemberData(nameof(Names))]
    public void ANameOffTheWireIsItsGate(string wireName, NumberGameBetKind kind, short index)
    {
        Assert.True(NumberGameBetTypes.TryParse(wireName, NumberGameVariant.Normal, segment: 1, warriorLabel: null, out var bet));

        Assert.Equal(new NumberGameBet(kind, index), bet);
        Assert.Equal(wireName, NumberGameBetTypes.WireName(bet));
    }

    [Fact]
    public void EveryGateOfEveryBoardGoesOutAndComesBackUnchanged()
    {
        foreach (var variant in Enum.GetValues<NumberGameVariant>())
        {
            foreach (var segment in Enumerable.Range(1, NumberGameGame.Segments))
            {
                var gates = NumberGameBoard.Of(variant).Gates()
                    .Where(gate => NumberGameBetTypes.OfferedAt(variant, segment, gate))
                    .ToArray();
                Assert.NotEmpty(gates);
                foreach (var gate in gates)
                {
                    var label = gate.Kind switch
                    {
                        NumberGameBetKind.Warrior2 => NumberGameBetTypes.WarriorSecondLabel,
                        NumberGameBetKind.Warrior3 => NumberGameBetTypes.WarriorThirdLabel,
                        _ => null,
                    };
                    Assert.True(
                        NumberGameBetTypes.TryParse(NumberGameBetTypes.WireName(gate), variant, segment, label, out var back),
                        $"{variant} segment {segment}: {NumberGameBetTypes.WireName(gate)}");
                    Assert.Equal(gate, back);
                }
            }
        }
    }

    /// <summary>What the high and the low button mean: the version, the segment, the name sent, and the gate it is there.</summary>
    public static TheoryData<NumberGameVariant, int, string, NumberGameBetKind> NextButtons => new()
    {
        { NumberGameVariant.Normal, 1, "next_h", NumberGameBetKind.Warrior2 },
        { NumberGameVariant.Normal, 1, "next_l", NumberGameBetKind.Warrior3 },
        { NumberGameVariant.Normal, 2, "next_h", NumberGameBetKind.NextHigh },
        { NumberGameVariant.Normal, 3, "next_l", NumberGameBetKind.NextLow },
        { NumberGameVariant.Supper, 1, "next_h", NumberGameBetKind.Blue },
        { NumberGameVariant.Supper, 2, "next_h", NumberGameBetKind.Blue },
        { NumberGameVariant.Supper, 3, "next_l", NumberGameBetKind.Red },
    };

    [Theory]
    [MemberData(nameof(NextButtons))]
    public void TheNextButtonsMeanWhatTheVersionAndTheSegmentSay(NumberGameVariant variant, int segment, string wireName, NumberGameBetKind kind)
    {
        Assert.True(NumberGameBetTypes.TryParse(wireName, variant, segment, warriorLabel: null, out var bet));

        Assert.Equal(kind, bet.Kind);
    }

    [Theory]
    [InlineData("Banh thứ 2", NumberGameBetKind.Warrior2)]
    [InlineData("Banh thứ 3", NumberGameBetKind.Warrior3)]
    public void AMiniWarriorIsToldApartByItsLabel(string label, NumberGameBetKind kind)
    {
        // Both of a Mini table's Warrior buttons send next_l (PDM:405-415), so the label is all there is to go on.
        Assert.True(NumberGameBetTypes.TryParse("next_l", NumberGameVariant.Mini, segment: 1, label, out var bet));

        Assert.Equal(kind, bet.Kind);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("Warrior")]
    [InlineData("Banh thu 2")]
    [InlineData("Đã chọn: Banh thứ 2")]
    [InlineData("banh thứ 2")]
    public void AMiniWarriorWithALabelWeDoNotKnowIsRefused(string? label)
    {
        // The lead's, 2026-12-27: a label that is neither of the two is refused, never guessed at.
        Assert.False(NumberGameBetTypes.TryParse("next_l", NumberGameVariant.Mini, segment: 1, label, out _));
    }

    /// <summary>Names that are no gate there: the version, the segment and the name.</summary>
    public static TheoryData<NumberGameVariant, int, string> Refused => new()
    {
        { NumberGameVariant.Mini, 2, "next_h" },
        { NumberGameVariant.Mini, 3, "next_l" },
        { NumberGameVariant.Mini, 1, "next_combo_oe" },
        { NumberGameVariant.Mini, 1, "no36" },
        { NumberGameVariant.Mini, 1, "row8" },
        { NumberGameVariant.Mini, 1, "group3_3" },
        { NumberGameVariant.Mini, 1, "group5_3" },
        { NumberGameVariant.Normal, 1, "no76" },
        { NumberGameVariant.Normal, 1, "no0" },
        { NumberGameVariant.Normal, 1, "no05" },
        { NumberGameVariant.Normal, 1, "col6" },
        { NumberGameVariant.Normal, 1, "row16" },
        { NumberGameVariant.Normal, 1, "group3_6" },
        { NumberGameVariant.Normal, 1, "group5_4" },
        { NumberGameVariant.Normal, 1, "OVER" },
        { NumberGameVariant.Normal, 1, "over " },
        { NumberGameVariant.Normal, 1, "no" },
        { NumberGameVariant.Normal, 1, "" },
        { NumberGameVariant.Normal, 1, "next_combo_xx" },
    };

    [Theory]
    [MemberData(nameof(Refused))]
    public void ANameThatIsNoGateThereIsRefused(NumberGameVariant variant, int segment, string wireName)
    {
        Assert.False(NumberGameBetTypes.TryParse(wireName, variant, segment, NumberGameBetTypes.WarriorSecondLabel, out _));
    }

    [Fact]
    public void AllSeventyFiveSinglesShareOneOddsCell()
    {
        var keys = NumberGameBoard.Of(NumberGameVariant.Normal).Gates()
            .Where(gate => gate.Kind == NumberGameBetKind.OneNumber)
            .Select(NumberGameBetTypes.OddsKey)
            .Distinct()
            .ToArray();

        Assert.Equal(["single_default"], keys);
    }

    [Theory]
    [InlineData(NumberGameBetKind.Warrior2, 1, 3)]
    [InlineData(NumberGameBetKind.Warrior3, 1, 3)]
    [InlineData(NumberGameBetKind.Over, 1, 1)]
    [InlineData(NumberGameBetKind.Over, 2, 2)]
    [InlineData(NumberGameBetKind.NextHigh, 3, 3)]
    public void OnlyWarriorWaitsForABallOfALaterSegment(NumberGameBetKind kind, int segment, int settles)
    {
        Assert.Equal(settles, NumberGameBetTypes.SettlesAt(new NumberGameBet(kind), segment));
    }
}
