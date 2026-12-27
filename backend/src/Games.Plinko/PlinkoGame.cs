namespace Games.Plinko;

/// <summary>
/// Plinko's one version so far, the Hitclub and Go88 <c>vgs_270</c> (docs/cong/go88/HOP-DONG-PLINKO.md): its code lives in the
/// family's layer until a second version comes (CLAUDE.md §2), and then moves to a folder of its own with this id.
/// <para>
/// Every number the game is tuned by is here, in one place (the lead, 2026-12-27): what it returns is measured over many spins by
/// PlinkoReturnTests, which holds the whole game — board, lucky wheel, mini game and jackpot — to
/// <see cref="ReturnFloorBp"/>…<see cref="ReturnCeilingBp"/>.
/// </para>
/// </summary>
public static class PlinkoGame
{
    /// <summary>
    /// The canonical id (docs/cong/README.md §5): the switch, the jackpot pools, the levers and the spins are the game's. A new
    /// family's, 601-999 — under the table pools' (4096) and the house rooms' (4700) limits.
    /// </summary>
    public const short GameId = 608;

    /// <summary>The number the generation-B clients call it by, on the wire and in the lobby's <c>vgs_270</c>.</summary>
    public const int ClientGid = 270;

    /// <summary>
    /// What one ball may be bet, smallest first: <c>lsBetLevel</c> (PlinkoController.ts:96). The client cycles through these and
    /// sends the value, not its place in the list, so a bet outside them is no client of this game.
    /// </summary>
    public static IReadOnlyList<long> BetLevels { get; } = [100, 500, 1_000, 5_000, 10_000];

    /// <summary>
    /// How many balls one spin may drop: <c>lsCountBallDropsPerSpin</c> (PlinkoController.ts:97). A spin bets its bet level on
    /// EVERY ball (the tutorial's first card, <c>tutorialStep1.png</c>: "Chọn Số Bi và Tiền Cược cho 1 Bi").
    /// </summary>
    public static IReadOnlyList<int> BallCounts { get; } = [10, 30, 60];

    public static bool IsBetLevel(long stake) => BetLevels.Contains(stake);

    public static bool IsBallCount(int balls) => BallCounts.Contains(balls);

    /// <summary>What one spin costs: its bet on each of its balls.</summary>
    public static long TotalBet(long stake, int balls) =>
        IsBetLevel(stake) && IsBallCount(balls) ? checked(stake * balls) : throw new ArgumentOutOfRangeException(nameof(stake), $"Plinko has no spin of {balls} balls at {stake}.");

    // -----------------------------------------------------------------------------------------------------------------
    // The jackpot (one pool per bet level, as the client shows one for each: Js[{b,J}], PlinkoController.ts:732-745)
    // -----------------------------------------------------------------------------------------------------------------

    /// <summary>What a pool holds before its first spin and is brought back to once it pays, as a count of the bet level it belongs to.</summary>
    public const int JackpotSeedStakes = 5_000;

    /// <summary>Parts of ten thousand of a spin's total bet that go into its pool. A mini game's free balls bet nothing and put in nothing.</summary>
    public const int JackpotContributionBp = 100;

    // -----------------------------------------------------------------------------------------------------------------
    // What the game returns, measured end to end
    // -----------------------------------------------------------------------------------------------------------------

    /// <summary>What the game is tuned to return, in parts of ten thousand of what is bet (the owner's 95 %, through the lead 2026-12-27).</summary>
    public const int ReturnTargetBp = 9_500;

    /// <summary>The band PlinkoReturnTests holds the measured return to: 94.5 % to 96 %.</summary>
    public const int ReturnFloorBp = 9_450;

    /// <inheritdoc cref="ReturnFloorBp"/>
    public const int ReturnCeilingBp = 9_600;
}
