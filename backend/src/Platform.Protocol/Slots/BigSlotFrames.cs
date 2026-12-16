using System.Text.Json.Nodes;

namespace Platform.Protocol.Slots;

/// <summary>What only the big slots send and are sent (docs/HOP-DONG-SLOT-LON.md §2): X2's picks and stop, and the trial spin.</summary>
public static class BigSlotWire
{
    /// <summary>X2: one card picked (ASX2View.ts:110-119), answered with <c>iid</c> and <c>crd</c>.</summary>
    public const long Gamble = 1306;

    /// <summary>A spin of the trial stake (ASFullScreenGameView.ts:584): answered as a spin, under this number.</summary>
    public const long Trial = 1307;

    /// <summary>X2: stop and take the credit (ASX2View.ts:213-223). The client reads no answer.</summary>
    public const long GambleStop = 1309;

    /// <summary>
    /// The client's X2 tax (ASX2View.ts:77), as 1300's <c>taxes</c> tells it: a figure the client shows, 2 − tax being what its
    /// screen promises. Money is never reckoned with it: the server keeps 198/100 of a credit, in whole coins (Games.Slots.Gamble).
    /// </summary>
    public const double Tax = 0.02;
}

/// <summary>A stake's free spins as 1300 tells them: <c>{aid, b, fs, ls}</c>.</summary>
public sealed record BigSlotFreeSpinsShown(long Stake, int Left, IReadOnlyList<int> Lines);

/// <summary>A bonus round as the client lays it out: <c>MG {rate, items, stg:[{id, b2}], m}</c>.</summary>
/// <param name="Table">Every item and what it holds: the client looks each of <paramref name="Items"/> up here.</param>
public sealed record BigSlotBonusShown(int Multiplier, IReadOnlyList<short> Items, IReadOnlyList<(short Item, int Prize)> Table, long Won);

/// <summary>
/// A big slot's X2 pick and its refusals (docs/HOP-DONG-SLOT-LON.md §2), each spelled exactly as the client reads it, no naming
/// policy. 🔴 Every frame names its gid: the big slots keep only the frames naming their own.
/// </summary>
public static class BigSlotFrames
{
    private const long ExtensionResponse = 5;

    /// <summary>1306 (ASX2View.ts:128-145): <c>iid</c> 0 a win, then <c>crd</c> the credit it leaves; 1 a loss.</summary>
    public static JsonArray Picked(short gameId, bool won, long credit) =>
        Extension(new JsonObject { ["cmd"] = Int(BigSlotWire.Gamble), ["gid"] = Int(gameId), ["iid"] = Int(won ? 0 : 1), ["crd"] = Int(credit) });

    /// <summary>A refused spin, trial or pick: a toast for a spin (ASFullScreenGameView.ts:738-742); for a pick, the X2 window closes.</summary>
    public static JsonArray Refused(long command, long gameId, string message)
    {
        ArgumentException.ThrowIfNullOrEmpty(message);
        return Extension(new JsonObject { ["cmd"] = Int(command), ["gid"] = Int(gameId), ["mgs"] = message });
    }

    private static JsonArray Extension(JsonObject body) => new(JsonValue.Create(ExtensionResponse), body);

    private static JsonValue Int(long value) => JsonValue.Create(value);
}
