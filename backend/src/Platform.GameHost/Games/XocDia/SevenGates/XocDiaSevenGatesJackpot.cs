using System.Collections.Concurrent;
using Games.XocDia.SevenGates;
using Platform.Infrastructure.Games.Jackpot;
using Platform.Infrastructure.Games.XocDia;
using Platform.Infrastructure.Games.XocDia.SevenGates;

namespace Platform.GameHost.Games.XocDia.SevenGates;

/// <summary>
/// "Hũ Phụng", the jackpot of 2009's Phoenix room in the host (docs/cong/go88/HOP-DONG-XOC-DIA.md "Hũ Phụng"; the lead 2026-12-18 —
/// LAB ONLY): whether it runs (<see cref="JackpotSwitch"/>: its switch on and public sign-up explicitly closed; off, the room shows no
/// meter and its close draws no slot), what the virtual table staked in a round and whom it names on each gate — the narrator offers
/// it, the driver's close takes it into the close's transaction (<see cref="Offer"/>, <see cref="CloseOf"/>) — and what the narrator and
/// the history read: the pool, a round's pop and its shares, the pops. It pops nothing itself: the close draws the slot and decides,
/// in the database (<see cref="IXocDiaRoundStore.CloseWithJackpotAsync"/>).
/// </summary>
internal sealed partial class XocDiaSevenGatesJackpot
{
    /// <summary>The salt of the names the crowd's money goes under (<see cref="XocDiaSevenGatesJackpotNames"/>): the Phoenix room's own.</summary>
    public const ulong Salt = 0x5D5D_C1A5_0000_000AUL;

    /// <summary>
    /// How much later the Phoenix room's next round opens after a round that popped (the lead 2026-12-18, Q1): the client plays the pop
    /// for about 17 s after its 907 (XDC:643-665, :1715-1765), the schedule leaves 7.5 s — without it the next 904 would cut it short.
    /// </summary>
    public static readonly TimeSpan PopPause = TimeSpan.FromSeconds(9.5);

    /// <summary>The rounds an offer is kept for: a close takes its own round's within seconds of it.</summary>
    private const int Kept = 16;

    private readonly JackpotStore _store;
    private readonly ConcurrentDictionary<long, JackpotClose> _offers = new();

    /// <param name="asked">Whether its switch is on (<see cref="JackpotSwitch.Asked"/>): asked for and refused is logged.</param>
    /// <param name="state">Whether it runs, and why not (<see cref="JackpotSwitch.Read"/>).</param>
    public XocDiaSevenGatesJackpot(bool asked, (bool On, string? Off) state, JackpotStore store, ILogger<XocDiaSevenGatesJackpot> logger)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(logger);
        _store = store;
        On = state.On;
        if (asked && !state.On)
        {
            Log.Refused(logger, XocDiaSevenGatesJackpotRoom.GameId, state.Off ?? "it may not run");
        }
    }

    /// <summary>The jackpot runs: the Phoenix room shows its meter and its slot, its rounds' closes draw the slot.</summary>
    public bool On { get; }

    /// <summary>Whether room <paramref name="room"/> shows the jackpot: the Phoenix room, while it runs.</summary>
    public bool ShownAt(int room) => On && room == XocDiaSevenGatesJackpotRoom.Room;

    /// <summary>
    /// The four cells a settled round of the Phoenix room shows (907's and 202's <c>jSRs</c>): those its close drew; a round closed without
    /// them — its jackpot off at the close, or its jackpot's close failed and the plain close took it — four that are not its bowl's, none
    /// alike: no slot was drawn, so none shows a pop. The client needs four to stop its reels (XDC:643-652) — without them it draws its own,
    /// some past its five frames.
    /// </summary>
    public static IReadOnlyList<int> CellsOf(XocDiaRoundRecord round)
    {
        ArgumentNullException.ThrowIfNull(round);
        if (round.Slot is { } cells)
        {
            return cells;
        }

        var figure = round.Draw.Coins.WhiteCount;
        return [.. Enumerable.Range(1, XocDiaSevenGatesSlot.Cells).Select(step => (figure + step) % XocDiaSevenGatesSlot.Figures)];
    }

    /// <summary>The narrator's: what round <paramref name="roundId"/> of the Phoenix room staked on the virtual table and its names by gate.</summary>
    public void Offer(long roundId, JackpotClose close)
    {
        ArgumentNullException.ThrowIfNull(close);
        _offers[roundId] = close;
        if (_offers.Count > Kept)
        {
            foreach (var old in _offers.Keys.Where(id => id < roundId).OrderBy(id => id).Take(_offers.Count - Kept))
            {
                _offers.TryRemove(old, out _);
            }
        }
    }

    /// <summary>The driver's: what the narrator offered of the round — nothing when it offered none (the host began no plan of it).</summary>
    public JackpotClose CloseOf(long roundId) => _offers.TryGetValue(roundId, out var close) ? close : JackpotClose.Nothing;

    /// <summary>The pool as it stands. None is a fault (V803 made it): thrown, never shown as 0 (CLAUDE.md rule 20).</summary>
    public async Task<long> ReadPoolAsync(CancellationToken cancellationToken) =>
        (await _store.ReadPoolAsync(XocDiaSevenGatesJackpotRoom.GameId, cancellationToken))?.Amount
        ?? throw new InvalidOperationException($"Xóc Đĩa {XocDiaSevenGatesJackpotRoom.GameId} has no jackpot pool.");

    /// <summary>
    /// Round <paramref name="roundId"/>'s pop and every share of it, the largest first. Asked only of a round whose cells pop — the database
    /// holds its pop then (V803) —, so none is a fault: thrown.
    /// </summary>
    public async Task<(JackpotPop Pop, IReadOnlyList<JackpotShare> Shares)> ReadPopAsync(long roundId, CancellationToken cancellationToken)
    {
        var pop = await _store.ReadPoppedAsync(XocDiaSevenGatesJackpotRoom.GameId, roundId, cancellationToken)
            ?? throw new InvalidOperationException($"Xóc Đĩa round {roundId}: its cells pop and no pop of it was found.");
        var shares = await _store.ReadSharesAsync(pop.Id, int.MaxValue, cancellationToken);
        return (pop, shares);
    }

    /// <summary>The newest pops, each with its largest shares (916): none while the jackpot is off.</summary>
    public async Task<IReadOnlyList<(JackpotPop Pop, IReadOnlyList<JackpotShare> Winners)>> PopsAsync(int limit, CancellationToken cancellationToken)
    {
        if (!On)
        {
            return [];
        }

        var (items, _) = await _store.ReadHistoryAsync(XocDiaSevenGatesJackpotRoom.GameId, limit, 0, cancellationToken);
        return items;
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Error, Message = "Xoc Dia {GameId}'s Phoenix jackpot is OFF although its switch is on: {Why}")]
        public static partial void Refused(ILogger logger, short gameId, string why);
    }
}
