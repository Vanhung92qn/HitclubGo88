using System.Diagnostics.Metrics;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games.TaiXiu;

namespace Platform.GameHost.Games.TaiXiu;

/// <summary>
/// A player's own position in a round as its zone asks for it — the bet a snapshot (1005) shows — read together with those
/// of every zone asking at that moment (<see cref="CoalescingReader{TKey, TValue}"/>): after a colour switch, a restart or
/// a drain every minigame socket logs in again and asks for its snapshot within the same seconds (review P-4, P-5). One
/// query a snapshot, that herd is one statement a zone through the database door, as the lobbies' balances were
/// (docs/THIET-KE-P4.md §4.3).
/// </summary>
/// <remarks>
/// <para>The answer for a player who has not bet in the round is "none" (null) — an answer, not a key its read left
/// out: every pair asked gets one.</para>
/// <para>The two numbers, from the door (<see cref="DatabaseGate.Permits"/> = 24) and from what the balances' reader was
/// measured at (<see cref="BalanceReader"/>): <see cref="ReadsInFlight"/> = 2 — three permits a lane at the very worst
/// (<see cref="CoalescedRead.PermitsAtWorst"/>): 6 for this reader, 18 of the 24 with the balances' twelve
/// (<see cref="DatabaseGate.ReadersAtWorst"/>, where the door's arithmetic is written); a snapshot's herd is a storm
/// of logins, which the host admits at its own pace, not the whole house at one instant three times a round. A statement
/// is held to a read's budget as the balances' are (<see cref="CoalescedRead.Budget"/>): left behind past it, its pairs
/// read again. <see cref="PositionsPerRead"/> = 1,000, the size the balances are read
/// at: one statement of 1,000 pairs, by the table's key among 200,000 positions, took 5 to 9 ms at the median on a
/// workstation busy with other work (TaiXiuPositionsReadTests prints it).</para>
/// </remarks>
internal sealed class TaiXiuPositionReader : CoalescingReader<(long RoundId, long PlayerId), PositionRecord?>
{
    /// <summary>Positions in one read at most.</summary>
    public const int PositionsPerRead = 1_000;

    /// <summary>Reads at once at most: the permits of the database door the positions' lanes may hold.</summary>
    public const int ReadsInFlight = 2;

    private readonly Func<IReadOnlyList<(long RoundId, long PlayerId)>, CancellationToken, Task<IReadOnlyDictionary<(long RoundId, long PlayerId), PositionRecord>>> _read;
    private readonly Counter<long> _asks;
    private readonly Histogram<long> _readPairs;
    private readonly Histogram<double> _readDuration;
    private readonly Counter<long> _readsLeft;
    private readonly Histogram<double> _ask;

    public TaiXiuPositionReader(ITaiXiuRoundStore store, DatabaseWork database, TaiXiuMetrics metrics, TimeProvider time, ILogger<TaiXiuPositionReader> logger)
        : this((store ?? throw new ArgumentNullException(nameof(store))).ReadPositionsAsync, database, metrics, time, logger)
    {
    }

    /// <param name="read">The positions of many pairs at once, those without one left out — the store's in the host, the tests' own here.</param>
    internal TaiXiuPositionReader(
        Func<IReadOnlyList<(long RoundId, long PlayerId)>, CancellationToken, Task<IReadOnlyDictionary<(long RoundId, long PlayerId), PositionRecord>>> read,
        DatabaseWork database,
        TaiXiuMetrics metrics,
        TimeProvider time,
        ILogger logger)
        : base("Tài Xỉu positions", PositionsPerRead, ReadsInFlight, database, time, logger)
    {
        ArgumentNullException.ThrowIfNull(metrics);
        _read = read;
        // On the game's meter: the host's metrics line shows them beside the game's own.
        _asks = metrics.Meter.CreateCounter<long>("taixiu.position.asks", description: "Asks for a player's own position in a round, by outcome");
        _readPairs = metrics.Meter.CreateHistogram<long>("taixiu.position.read.pairs", "{position}", "Positions asked for in one read");
        _readDuration = metrics.Meter.CreateHistogram<double>(
            "taixiu.position.read.duration", "ms", "A positions read's command, from the read's start to the driver's return: its wait at the database door included");
        _readsLeft = metrics.Meter.CreateCounter<long>(
            "taixiu.position.reads.left", description: "Positions reads left behind at a read's budget: their asks went in the next read");
        _ask = metrics.Meter.CreateHistogram<double>(
            "taixiu.position.ask.duration", "ms", "Inside the positions' reader: from an ask to its answer, its failure or its budget");
    }

    protected override async Task<IReadOnlyDictionary<(long RoundId, long PlayerId), PositionRecord?>> ReadAsync(
        IReadOnlyList<(long RoundId, long PlayerId)> keys, CancellationToken cancellationToken)
    {
        var found = await _read(keys, cancellationToken);
        // No row is the answer "no bet in that round": every pair asked has an answer.
        return keys.ToDictionary(pair => pair, found.GetValueOrDefault);
    }

    protected override void Reading(int keys) => _readPairs.Record(keys);

    protected override void ReadReturned(TimeSpan took) => _readDuration.Record(took.TotalMilliseconds);

    protected override void ReadLeftBehind() => _readsLeft.Add(1);

    protected override void Asked(string outcome, TimeSpan waited)
    {
        _asks.Add(1, new KeyValuePair<string, object?>("outcome", outcome));
        _ask.Record(waited.TotalMilliseconds);
    }
}
