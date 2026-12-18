using Games.XocDia;
using Platform.GameHost.Games.TaiXiu;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.Jackpot;
using Platform.Infrastructure.Games.XocDia;
using Platform.Infrastructure.Games.XocDia.SevenGates;

namespace Platform.GameHost.Games.XocDia.SevenGates;

/// <summary>
/// A version's round driver at its ten rooms: the family's (<see cref="XocDiaDriver"/>) over the version's six players' tables and
/// four house rooms — one lease for the ten, under the version's gid, each room's round opened at its least bet, a table named by
/// its stake in the logs and tagged by it in the numbers, a house room by its name. While the version's switch is closed — as its migration brought it in (V585 for 2009) — it
/// opens nothing. While "Hũ Phụng" runs (<see cref="XocDiaSevenGatesJackpot"/>), the Phoenix room's rounds close with it — the slot drawn
/// and the jackpot decided in the close's transaction —, and the room's next round after a pop opens <see cref="XocDiaSevenGatesJackpot.PopPause"/>
/// later.
/// </summary>
internal sealed partial class XocDiaSevenGatesDriver : XocDiaDriver
{
    /// <summary>
    /// The closes of one Phoenix round that may fail with its jackpot before the plain close takes it: a pop's ask committed between the
    /// close's reads is refused at COMMIT (V803) and closes on the next try; past it, the round closes plainly, no slot drawn, and the next
    /// close cancels its ask.
    /// </summary>
    public const int JackpotTries = 3;

    private readonly XocDiaSevenGatesJackpot? _jackpot;
    private readonly string _game;
    private readonly ILogger _logger;
    private readonly Lock _failuresLock = new();
    private (long RoundId, int Failures) _failures;

    public XocDiaSevenGatesDriver(
        IXocDiaRoundStore store,
        IGameSwitches switches,
        XocDiaSevenGatesOptions options,
        IRandomSource random,
        TimeProvider time,
        XocDiaMetrics metrics,
        ILogger<XocDiaSevenGatesDriver> logger,
        XocDiaSevenGatesJackpot jackpot)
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
    /// <param name="jackpot">The Phoenix room's jackpot; null in tests that close every room plainly.</param>
    internal XocDiaSevenGatesDriver(
        IXocDiaRoundStore store,
        XocDiaSevenGatesOptions options,
        IRandomSource random,
        TimeProvider time,
        XocDiaMetrics metrics,
        ILogger logger,
        string host,
        LeaseTiming timing,
        IGameSwitches? switches = null,
        XocDiaSevenGatesJackpot? jackpot = null)
        : base(store, DriverOptions(options), random, time, metrics, logger, host, timing, switches)
    {
        options.Owns(store.GameId, "round store");
        _jackpot = jackpot;
        _game = options.Version.Name;
        _logger = logger;
    }

    /// <summary>
    /// A round of the Phoenix room while its jackpot runs: closed with it (<see cref="IXocDiaRoundStore.CloseWithJackpotAsync"/>), what the
    /// narrator offered of the round's virtual table in it. A close that fails is tried again — "not closed", the driver comes back at once —
    /// up to <see cref="JackpotTries"/> times; then the plain close takes the round, said as an error. Every other round: the plain close.
    /// </summary>
    protected override async Task<bool> CloseAsync(XocDiaLease lease, XocDiaRoundRecord round, CancellationToken cancellationToken)
    {
        if (_jackpot is not { } jackpot || !jackpot.ShownAt(round.Room))
        {
            return await base.CloseAsync(lease, round, cancellationToken);
        }

        XocDiaSevenGatesClose closed;
        try
        {
            closed = await Store.CloseWithJackpotAsync(lease, round.Id, jackpot.CloseOf(round.Id), cancellationToken);
        }
        catch (Exception failure) when (!(failure is OperationCanceledException && cancellationToken.IsCancellationRequested))
        {
            var failures = Failed(round.Id);
            if (failures < JackpotTries)
            {
                Log.JackpotRetried(_logger, failure, _game, round.Gn, failures, JackpotTries);
                return false;
            }

            Log.JackpotFailed(_logger, failure, _game, round.Gn, failures);
            return await base.CloseAsync(lease, round, cancellationToken);
        }

        if (closed.Jackpot is { } decided)
        {
            Log.JackpotDecided(_logger, _game, round.Gn, decided.Id, decided.Status, decided.Gate, decided.Amount ?? 0, decided.Reason ?? string.Empty);
        }

        return closed.Closed;
    }

    /// <summary>The Phoenix room's round that popped: its next round <see cref="XocDiaSevenGatesJackpot.PopPause"/> later, the pop played out.</summary>
    protected override DateTimeOffset NextOpensAt(XocDiaRoundRecord round)
    {
        ArgumentNullException.ThrowIfNull(round);
        return round.Room == XocDiaSevenGatesJackpotRoom.Room && round.PoppedJackpot ? round.Times.Ends + XocDiaSevenGatesJackpot.PopPause : round.Times.Ends;
    }

    // One more failed jackpot close of `roundId`: how many now — another round's count forgotten.
    private int Failed(long roundId)
    {
        lock (_failuresLock)
        {
            _failures = _failures.RoundId == roundId ? (roundId, _failures.Failures + 1) : (roundId, 1);
            return _failures.Failures;
        }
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

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Information, Message = "{Game}: Phoenix round #{Gn} decided jackpot ask #{PopId}: {Status} on gate {Gate}, {Amount} ({Reason})")]
        public static partial void JackpotDecided(ILogger logger, string game, long gn, long popId, JackpotPopStatus status, int gate, long amount, string reason);

        [LoggerMessage(Level = LogLevel.Warning, Message = "{Game}: Phoenix round #{Gn}'s close with its jackpot failed ({Failures} of {Tries}); tried again")]
        public static partial void JackpotRetried(ILogger logger, Exception exception, string game, long gn, int failures, int tries);

        [LoggerMessage(Level = LogLevel.Error, Message = "{Game}: Phoenix round #{Gn}'s close with its jackpot failed {Failures} times; it closes plainly, no slot drawn, and the next close cancels its ask")]
        public static partial void JackpotFailed(ILogger logger, Exception exception, string game, long gn, int failures);
    }
}
