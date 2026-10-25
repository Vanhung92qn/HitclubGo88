using Games.XocDia;
using Platform.GameHost.Games.TaiXiu;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.XocDia;

namespace Platform.GameHost.Games.XocDia.TuLinh;

/// <summary>
/// Tứ Linh's round driver: the family's (<see cref="XocDiaDriver"/>) over game 14's four rooms — their order, their minimums,
/// the names and tags its logs and numbers have always said them by. Its type, its constructors and its log category are what
/// they were before the driver moved into the family (2026-10-16, docs/THIET-KE-XOC-DIA.md §12.2 6b). While the jackpot runs
/// (<see cref="XocDiaTuLinhJackpot"/> — LAB ONLY), Hoàng Kim Long's rounds close with the jackpot's part in the close's
/// transaction; that part failing never stands the room still: the round closes without it.
/// </summary>
internal sealed partial class XocDiaTuLinhDriver : XocDiaDriver
{
    private readonly XocDiaTuLinhJackpot? _jackpot;
    private readonly ILogger _logger;

    public XocDiaTuLinhDriver(
        [FromKeyedServices(XocDiaTuLinhOptions.GameId)] IXocDiaRoundStore store,
        IGameSwitches switches,
        XocDiaTuLinhOptions options,
        IRandomSource random,
        TimeProvider time,
        XocDiaMetrics metrics,
        XocDiaTuLinhJackpot jackpot,
        ILogger<XocDiaTuLinhDriver> logger)
        : this(
            store,
            options,
            random,
            time,
            metrics,
            logger,
            Environment.MachineName,
            LeaseTiming.Production,
            switches ?? throw new ArgumentNullException(nameof(switches)),
            jackpot ?? throw new ArgumentNullException(nameof(jackpot)))
    {
    }

    /// <param name="switches">Where the game's switch is read, to tell "closed by its switch" from the other refusals; null in tests.</param>
    /// <param name="jackpot">Tứ Linh's jackpot; null in tests that play without it.</param>
    internal XocDiaTuLinhDriver(
        IXocDiaRoundStore store,
        XocDiaTuLinhOptions options,
        IRandomSource random,
        TimeProvider time,
        XocDiaMetrics metrics,
        ILogger logger,
        string host,
        LeaseTiming timing,
        IGameSwitches? switches = null,
        XocDiaTuLinhJackpot? jackpot = null)
        : base(store, DriverOptions(options), random, time, metrics, logger, host, timing, switches)
    {
        _jackpot = jackpot;
        _logger = logger;
    }

    /// <summary>
    /// Hoàng Kim Long's round, while the jackpot runs, closes with the jackpot's part — what the narrator offered of the round's
    /// virtual table — in the close's own transaction. A part that fails for anything but the database being away is logged,
    /// and the round closes without it: its ask, left asked, is cancelled at the room's next close.
    /// </summary>
    protected override async Task<bool> CloseAsync(XocDiaLease lease, XocDiaRoundRecord round, CancellationToken cancellationToken)
    {
        if (_jackpot is not { Enabled: true } jackpot || round.Room != XocDiaJackpotRoom.Room)
        {
            return await base.CloseAsync(lease, round, cancellationToken);
        }

        try
        {
            return await Store.CloseAsync(lease, round.Id, jackpot.CloseOf(round.Id), XocDiaTuLinhJackpot.ResultsOf, cancellationToken);
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested && !DatabaseWork.IsTransient(ex))
        {
            Log.JackpotFailed(_logger, ex, round.Gn);
            return await base.CloseAsync(lease, round, cancellationToken);
        }
    }

    /// <summary>The four rooms in the order a turn steps them, each with its minimum, its name (HoangKimLong …) and its tag.</summary>
    private static XocDiaDriverOptions DriverOptions(XocDiaTuLinhOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        return new XocDiaDriverOptions(
            Game: "Xóc Đĩa",
            RoomsWord: "the four rooms",
            Migration: "V023",
            options.Schedule,
            [.. XocDiaTuLinhOptions.AllRooms.Select(room => new XocDiaDriverRoom((short)room, options.Of(room).MinimumStake, room.ToString(), XocDiaTuLinhRooms.Tag(room)))]);
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Error, Message = "Xóc Đĩa Tứ Linh: Hoàng Kim Long round #{Gn} closes without its jackpot's part, which failed; an ask of it is cancelled at the room's next close")]
        public static partial void JackpotFailed(ILogger logger, Exception exception, long gn);
    }
}
