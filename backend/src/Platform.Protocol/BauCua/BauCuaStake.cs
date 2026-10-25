namespace Platform.Protocol.BauCua;

/// <summary>One gate (its animal, eid 0..5: Nai, Bầu, Gà, Cá, Cua, Tôm) and an amount on it.</summary>
public readonly record struct BauCuaStake(int Gate, long Amount);

/// <summary>Three dice, each the gate of the animal it shows (0..5).</summary>
public readonly record struct BauCuaDice(int Die1, int Die2, int Die3);
