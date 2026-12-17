namespace Platform.GameHost.Games.Roulette;

/// <summary>Roulette's gates as the virtual table draws them.</summary>
internal enum RouletteGateFamily
{
    /// <summary>Red, black, odd, even, low, high: the table's bulk. On every one, every round.</summary>
    EvenMoney,

    /// <summary>The columns and the dozens. On every one, every round.</summary>
    TwoToOne,

    /// <summary>A single number. On a few each round, leaning to the hot ones.</summary>
    Straight,

    /// <summary>Splits, streets, corners, lines. On a few each round, at random.</summary>
    Inside,
}
