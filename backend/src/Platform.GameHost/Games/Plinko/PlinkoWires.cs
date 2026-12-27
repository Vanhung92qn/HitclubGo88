using System.Text.Json.Nodes;
using Games.Plinko;
using Platform.Infrastructure.Games.Plinko;
using Platform.Protocol.Plinko;

namespace Platform.GameHost.Games.Plinko;

/// <summary>
/// Plinko between the rules and the wire: a spin, a mini game and the jackpots as the generation-B client reads them
/// (docs/cong/go88/HOP-DONG-PLINKO.md §6). Nothing is decided here — the rules drew it and the ledger paid it; this only names it.
/// </summary>
internal static class PlinkoWires
{
    /// <summary>A full Spin Bonus bar in the parts the rules count it in; the client's bar is a fraction of one (PlinkoCommon.ts:264-292).</summary>
    private const decimal FullBar = 1_000_000_000m;

    /// <summary>
    /// A spin's frames, in the order they go out and all after the COMMIT (the lead, 2026-12-27): the spin, the mini game it opened
    /// with every one of its levels' balls, and the jackpots as the spin left them.
    /// </summary>
    public static IReadOnlyList<JsonArray> Spun(PlinkoSpinTaken spin, IReadOnlyList<PlinkoPool> pools)
    {
        ArgumentNullException.ThrowIfNull(spin);
        var frames = new List<JsonArray>
        {
            PlinkoFrames.Spun(new PlinkoSpun(
                spin.SpinId,
                [.. spin.Falls.Select(Ball)],
                spin.Wheel is not null,
                spin.Wheel is { } wheel ? LuckyWheel.MultiplierOf(wheel) : 0,
                spin.WheelPay,
                spin.MiniGame is not null,
                spin.MiniGame?.Second is not null,
                spin.Paid)),
        };
        frames.AddRange(MiniGame(spin));
        frames.Add(PlinkoFrames.Jackpots(Jackpots(pools)));
        return frames;
    }

    /// <summary>A won "Thử Vận May": the answer, then the mini game it opened and the jackpots as it left them.</summary>
    public static IReadOnlyList<JsonArray> Tried(PlinkoTryTaken tried, IReadOnlyList<PlinkoPool> pools)
    {
        ArgumentNullException.ThrowIfNull(tried);
        var frames = new List<JsonArray> { PlinkoFrames.Tried(tried.Won) };
        if (tried.Opened is { } opened)
        {
            frames.AddRange(MiniGame(opened));
            frames.Add(PlinkoFrames.Jackpots(Jackpots(pools)));
        }

        return frames;
    }

    public static IReadOnlyList<PlinkoJackpotShown> Jackpots(IReadOnlyList<PlinkoPool> pools)
    {
        ArgumentNullException.ThrowIfNull(pools);
        return [.. pools.Select(pool => new PlinkoJackpotShown(pool.Stake, pool.Amount))];
    }

    public static IReadOnlyList<PlinkoMeterShown> Meters(IReadOnlyList<PlinkoMeter> meters)
    {
        ArgumentNullException.ThrowIfNull(meters);
        return [.. meters.Select(meter => new PlinkoMeterShown(meter.Stake, meter.Points, meter.Total))];
    }

    /// <summary>
    /// The mini game of a spin, or none: 1908 and then one 1907 a level. 🔴 A level whose balls have not arrived when its turn comes
    /// ends at once and the screen stands still (PlinkoMiniGameController.ts:152-161), so they all go out with the 1908.
    /// </summary>
    private static List<JsonArray> MiniGame(PlinkoSpinTaken spin)
    {
        var frames = new List<JsonArray>();
        if (spin.MiniGame is not { } visit)
        {
            return frames;
        }

        frames.Add(PlinkoFrames.MiniGame(
            spin.SpinId,
            Levels(visit.First, spin.JackpotWon),
            visit.Second is { } second ? Levels(second, spin.JackpotWon) : null));
        frames.AddRange(Balls(round: 1, visit.First));
        if (visit.Second is { } rest)
        {
            frames.AddRange(Balls(round: 2, rest));
        }

        return frames;
    }

    private static List<PlinkoLevelShown> Levels(MiniGameRound round, long jackpotWon) =>
    [
        .. round.Levels.Select(level => new PlinkoLevelShown(
            // cLv is counted from one: the client reads a level's balls into lsLevels[cLv - 1].
            level.Level + 1,
            level.Balls,
            level.Wheel is not null,
            level.Wheel is { } wheel ? LuckyWheel.MultiplierOf(wheel) : 0,
            level.WheelPay,
            level.MeterTotal,
            level.Paid,
            level.Jackpot,
            level.Jackpot ? jackpotWon : 0)),
    ];

    private static IEnumerable<JsonArray> Balls(int round, MiniGameRound playing) =>
        playing.Levels.Select(level => PlinkoFrames.MiniGameBalls(round, level.Level + 1, [.. level.Falls.Select(Ball)]));

    private static PlinkoBallShown Ball(BallFall fall) =>
        new(Board.MultiplierOf(fall.Step), fall.BarChargePpb / FullBar, fall.Pay, fall.MeterPoints);
}
