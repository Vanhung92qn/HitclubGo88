using Games.XocDia;
using Platform.GameHost.Games.TaiXiu;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.XocDia;

namespace Platform.GameHost.Games.XocDia.SevenGates;

/// <summary>
/// A version's round driver at the six tables: the family's (<see cref="XocDiaDriver"/>) over the version's six tables — one lease
/// for the six, under the version's gid, each table's round opened at its stake's minimum, the tables named by their stake in the
/// logs and tagged by it in the numbers. While the version's switch is closed — as its migration brought it in (V585 for 2009) — it
/// opens nothing.
/// </summary>
internal sealed class XocDiaSevenGatesDriver : XocDiaDriver
{
    public XocDiaSevenGatesDriver(
        IXocDiaRoundStore store,
        IGameSwitches switches,
        XocDiaSevenGatesOptions options,
        IRandomSource random,
        TimeProvider time,
        XocDiaMetrics metrics,
        ILogger<XocDiaSevenGatesDriver> logger)
        : this(
            store,
            options,
            random,
            time,
            metrics,
            logger,
            Environment.MachineName,
            LeaseTiming.Production,
            switches ?? throw new ArgumentNullException(nameof(switches)))
    {
    }

    /// <param name="switches">Where the game's switch is read, to tell "closed by its switch" from the other refusals; null in tests.</param>
    internal XocDiaSevenGatesDriver(
        IXocDiaRoundStore store,
        XocDiaSevenGatesOptions options,
        IRandomSource random,
        TimeProvider time,
        XocDiaMetrics metrics,
        ILogger logger,
        string host,
        LeaseTiming timing,
        IGameSwitches? switches = null)
        : base(store, DriverOptions(options), random, time, metrics, logger, host, timing, switches)
    {
        options.Owns(store.GameId, "round store");
    }

    /// <summary>The six tables in the order a turn steps them — their index — each with its minimum, its name and its tag.</summary>
    private static XocDiaDriverOptions DriverOptions(XocDiaSevenGatesOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        return new XocDiaDriverOptions(
            Game: options.Version.Name,
            RoomsWord: "the six tables",
            Migration: options.Version.Migration,
            options.Schedule,
            [.. options.Tables.Select((table, index) => new XocDiaDriverRoom((short)index, table.MinimumStake, XocDiaSevenGatesTables.Name(table.Stake), XocDiaSevenGatesTables.Tag(table.Stake)))]);
    }
}
