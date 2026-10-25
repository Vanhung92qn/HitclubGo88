using Games.XocDia;
using Platform.GameHost.Games.TaiXiu;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.XocDia;

namespace Platform.GameHost.Games.XocDia.Classic;

/// <summary>
/// The classic game's round driver: the family's (<see cref="XocDiaDriver"/>) over game 9's six tables — one lease for the six,
/// each table's round opened at its stake's minimum, the tables named by their stake in the logs and tagged by it in the numbers.
/// While game 9's switch is closed — as V027 brought it in — it opens nothing.
/// </summary>
internal sealed class XocDiaClassicDriver : XocDiaDriver
{
    public XocDiaClassicDriver(
        [FromKeyedServices(XocDiaClassicOptions.GameId)] IXocDiaRoundStore store,
        IGameSwitches switches,
        XocDiaClassicOptions options,
        IRandomSource random,
        TimeProvider time,
        XocDiaMetrics metrics,
        ILogger<XocDiaClassicDriver> logger)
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
    internal XocDiaClassicDriver(
        IXocDiaRoundStore store,
        XocDiaClassicOptions options,
        IRandomSource random,
        TimeProvider time,
        XocDiaMetrics metrics,
        ILogger logger,
        string host,
        LeaseTiming timing,
        IGameSwitches? switches = null)
        : base(store, DriverOptions(options), random, time, metrics, logger, host, timing, switches)
    {
    }

    /// <summary>The six tables in the order a turn steps them — their index — each with its minimum, its name and its tag.</summary>
    private static XocDiaDriverOptions DriverOptions(XocDiaClassicOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        return new XocDiaDriverOptions(
            Game: "Xóc Đĩa (classic)",
            RoomsWord: "the six tables",
            Migration: "V027",
            options.Schedule,
            [.. options.Tables.Select((table, index) => new XocDiaDriverRoom((short)index, table.MinimumStake, XocDiaClassicTables.Name(table.Stake), XocDiaClassicTables.Tag(table.Stake)))]);
    }
}
