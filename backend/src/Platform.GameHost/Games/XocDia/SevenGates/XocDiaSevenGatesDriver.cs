using Games.XocDia;
using Platform.GameHost.Games.TaiXiu;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.XocDia;

namespace Platform.GameHost.Games.XocDia.SevenGates;

/// <summary>
/// A version's round driver at its ten rooms: the family's (<see cref="XocDiaDriver"/>) over the version's six players' tables and
/// four house rooms — one lease for the ten, under the version's gid, each room's round opened at its least bet, a table named by
/// its stake in the logs and tagged by it in the numbers, a house room by its name. While the version's switch is closed — as its migration brought it in (V585 for 2009) — it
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

    /// <summary>The ten rooms in the order a turn steps them — their index — each with its minimum, its name and its tag.</summary>
    private static XocDiaDriverOptions DriverOptions(XocDiaSevenGatesOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        return new XocDiaDriverOptions(
            Game: options.Version.Name,
            RoomsWord: "the ten rooms",
            Migration: options.Version.Migration,
            options.Schedule,
            [.. options.Tables.Select((table, index) => new XocDiaDriverRoom((short)index, table.MinimumStake, table.Name, table.Tag))]);
    }
}
