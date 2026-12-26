namespace Games.Plinko;

/// <summary>
/// One slice of a lucky wheel: what it pays on the bet of ONE ball, in parts of ten thousand, and the weight it is drawn with.
/// <see cref="BonusBp"/> is the slice that opens the mini game instead of paying.
/// </summary>
/// <remarks>
/// 🔴 The client picks the wheel's stopping animation by the multiplier alone and plays none it does not know
/// (PlinkoWheel.ts:59-99 and 143-177). A wheel left without a stopping animation never fires its complete listener, so
/// <c>rollDoneFunction</c> is never called and the round hangs with the wheel on screen. <see cref="LuckyWheel.MainGame"/> and
/// <see cref="LuckyWheel.MiniGame"/> hold only multipliers the client has an animation for, and <see cref="LuckyWheel.IsDrawable"/>
/// states which those are.
/// </remarks>
public readonly record struct WheelSlice(int PayBp, int Weight);

/// <summary>
/// The lucky wheels (<c>PlinkoWheel</c>): the main game's, which the Spin Bonus bar earns, and the mini game's, which a level
/// may award. Both pay a multiple of the bet on ONE ball — the server sends the amount (<c>wALw</c>), the client only draws the
/// slice it is told (PlinkoController.ts:524, 615; the lead, 2026-12-27).
/// </summary>
public static class LuckyWheel
{
    /// <summary>The main wheel's BONUS slice: it pays nothing and opens the mini game. On the wire its <c>mLw</c> is 0 (PlinkoWheel.ts:66-68).</summary>
    public const int BonusBp = 0;

    /// <summary>The multipliers the client can stop a wheel on, in parts of ten thousand: 0.5 · 1 · 2 · 5 · 10 · 20 · 100.</summary>
    private static readonly int[] Stoppable = [5_000, 10_000, 20_000, 50_000, 100_000, 200_000, 1_000_000];

    /// <summary>
    /// The main game's wheel: the seven paying slices and BONUS. The weights return 2.56 times the bet on one ball per spin of
    /// the wheel, and open the mini game on one wheel in fifty.
    /// </summary>
    public static IReadOnlyList<WheelSlice> MainGame { get; } =
    [
        new(5_000, 300),
        new(10_000, 280),
        new(20_000, 200),
        new(50_000, 120),
        new(100_000, 55),
        new(200_000, 24),
        new(1_000_000, 1),
        new(BonusBp, 20),
    ];

    /// <summary>
    /// A mini game level's wheel: the same paying slices, and NO bonus slice — the mini game's wheel has no animation for one
    /// (PlinkoWheel.ts:143-177), and the player is in the mini game already.
    /// </summary>
    public static IReadOnlyList<WheelSlice> MiniGame { get; } =
    [
        new(5_000, 300),
        new(10_000, 280),
        new(20_000, 200),
        new(50_000, 120),
        new(100_000, 55),
        new(200_000, 24),
        new(1_000_000, 1),
    ];

    /// <summary>
    /// How many of a spin's balls must land in the middle bin for the Spin Bonus bar to fill, by how many balls the spin drops.
    /// The bar truly counts them — the server draws no wheel of its own (PlinkoCommon.ts:264-292: each ball's <c>sP</c> is added,
    /// and the bar is wiped at the start of every spin, PlinkoController.ts:511-514).
    /// <para>
    /// The middle bin takes 22.53 % of balls, so these make a wheel 5.3 % of 10-ball spins, 11.8 % of 30-ball ones and 26.5 % of
    /// 60-ball ones — chosen so that what the wheel returns PER BALL BET comes out near enough the same at all three
    /// (PlinkoReturnTests measures each).
    /// </para>
    /// </summary>
    private static readonly Dictionary<int, int> BarThresholds = new() { [10] = 5, [30] = 10, [60] = 16 };

    /// <summary>How many middle-bin balls fill the Spin Bonus bar on a spin of <paramref name="balls"/> balls.</summary>
    public static int BarThreshold(int balls) =>
        BarThresholds.TryGetValue(balls, out var threshold) ? threshold : throw new ArgumentOutOfRangeException(nameof(balls), balls, "Plinko drops 10, 30 or 60 balls a spin.");

    /// <summary>Whether the client has a stopping animation for this multiplier; BONUS counts only on the main game's wheel.</summary>
    public static bool IsDrawable(int payBp, bool mainGame) => (mainGame && payBp == BonusBp) || Array.IndexOf(Stoppable, payBp) >= 0;

    /// <summary>One spin of a wheel: the slice it stops on.</summary>
    public static WheelSlice Spin(IReadOnlyList<WheelSlice> wheel, IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(wheel);
        ArgumentNullException.ThrowIfNull(random);
        var total = 0;
        foreach (var slice in wheel)
        {
            total = checked(total + slice.Weight);
        }

        var roll = random.NextBelow(total);
        foreach (var slice in wheel)
        {
            if (roll < slice.Weight)
            {
                return slice;
            }

            roll -= slice.Weight;
        }

        // Unreachable: the roll is below the weights' sum.
        throw new InvalidOperationException("A roll fell through Plinko's lucky wheel.");
    }

    /// <summary>The slice a rate names, for a spin read back from its row. Throws when the wheel has no such slice.</summary>
    public static WheelSlice SliceOf(int payBp, bool mainGame)
    {
        foreach (var slice in mainGame ? MainGame : MiniGame)
        {
            if (slice.PayBp == payBp)
            {
                return slice;
            }
        }

        throw new ArgumentOutOfRangeException(nameof(payBp), payBp, "Plinko's lucky wheel has no slice at that rate.");
    }

    /// <summary>What a slice pays on a bet of <paramref name="stake"/> on one ball; nothing for BONUS.</summary>
    public static long Pay(WheelSlice slice, long stake) => slice.PayBp == BonusBp ? 0 : PayRates.Pay(stake, slice.PayBp);

    /// <summary>The multiplier the wire names a slice by: <c>mLw</c>.</summary>
    public static decimal MultiplierOf(WheelSlice slice) => slice.PayBp / (decimal)PayRates.Scale;
}
