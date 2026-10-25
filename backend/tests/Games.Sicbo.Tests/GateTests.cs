namespace Games.Sicbo.Tests;

/// <summary>The 52 gates carry the client's ids: a gate the server numbers differently is a bet paid on the wrong box.</summary>
public sealed class GateTests
{
    // Config3979.ts:420-473 (MAP_BET_BOX), copied character for character — the client's spelling included ("twele").
    private static readonly string[] ClientBoxNames =
    [
        "Chan", "Le", "Tai", "Xiu",
        "one-oneDice", "two-twoDice", "three-threeDice", "four-fourDice", "five-fiveDice", "six-sixDice",
        "anyThree",
        "one-one-oneDice", "two-two-twoDice", "three-three-threeDice", "four-four-fourDice", "five-five-fiveDice", "six-six-sixDice",
        "one-twoDice", "one-threeDice", "one-fourDice", "one-fiveDice", "one-sixDice",
        "two-threeDice", "two-fourDice", "two-fiveDice", "two-sixDice",
        "three-fourDice", "three-fiveDice", "three-sixDice",
        "four-fiveDice", "four-sixDice",
        "five-sixDice",
        "oneDice", "twoDice", "threeDice", "fourDice", "fiveDice", "sixDice",
        "four", "five", "six", "seven", "eight", "nine", "ten", "eleven", "twele", "thirdTeen", "fourTeen", "fifTeen", "sixTeen", "sevenTeen",
    ];

    private static readonly string[] Faces = ["one", "two", "three", "four", "five", "six"];

    [Fact]
    public void Every_gate_is_the_box_the_client_gives_its_id()
    {
        Assert.Equal(52, ClientBoxNames.Length);
        Assert.Equal(Gates.Count, Gates.All.Count);
        for (var id = 1; id <= Gates.Count; id++)
        {
            var gate = Gates.Of(id);
            Assert.Equal(id, gate.Id);
            Assert.Equal(ClientBoxNames[id - 1], ClientName(gate));
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(53)]
    [InlineData(-1)]
    public void An_id_outside_1_to_52_is_no_gate(int id)
    {
        Assert.False(Gates.IsValid(id));
        Assert.Throws<ArgumentOutOfRangeException>(() => Gates.Of(id));
    }

    [Fact]
    public void The_winning_gates_of_two_two_five_are_odd_xiu_double_two_two_and_five_single_two_and_five_and_total_nine()
    {
        Assert.Equal([2, 4, 6, 25, 34, 37, 44], Gates.Winning(new Dice(2, 5, 2)));
    }

    [Fact]
    public void Every_roll_wins_some_gate()
    {
        foreach (var dice in PaytableTests.AllRolls())
        {
            Assert.NotEmpty(Gates.Winning(dice));
        }
    }

    // The client's naming scheme, rebuilt from what the gate says it is.
    private static string ClientName(Gate gate) => gate.Kind switch
    {
        GateKind.Even => "Chan",
        GateKind.Odd => "Le",
        GateKind.Tai => "Tai",
        GateKind.Xiu => "Xiu",
        GateKind.SpecificDouble => $"{Faces[gate.Face - 1]}-{Faces[gate.Face - 1]}Dice",
        GateKind.AnyTriple => "anyThree",
        GateKind.SpecificTriple => $"{Faces[gate.Face - 1]}-{Faces[gate.Face - 1]}-{Faces[gate.Face - 1]}Dice",
        GateKind.TwoDiceCombination => $"{Faces[gate.Face - 1]}-{Faces[gate.OtherFace - 1]}Dice",
        GateKind.SingleFace => $"{Faces[gate.Face - 1]}Dice",
        GateKind.Total => ClientBoxNames[38 + gate.Total - 4],
        _ => throw new ArgumentOutOfRangeException(nameof(gate)),
    };
}
