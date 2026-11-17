using Games.Keno;
using Platform.GameHost.Games.Bots;
using Platform.Infrastructure.Games.Keno;
using Platform.Infrastructure.Games.Crowd;

namespace Platform.GameHost.Games.Keno;

/// <summary>What the virtual table showed bet, at once or over a round: the guests' bets under their ids, the crowd's money by gate, the crowd's tickets.</summary>
internal sealed record KenoShownBets(IReadOnlyList<PlacedBet> Guests, IReadOnlyDictionary<int, long> Crowd, IReadOnlyList<PlacedTicket> Tickets)
{
    public static readonly KenoShownBets None = new([], new Dictionary<int, long>(), []);
}

/// <summary>
/// Keno's virtual table (docs/THIET-KE-KENO.md §4.14; owner, 2026-11-05: "duyệt theo đề xuất", Roulette's). Keno is house-banked — no player's
/// payout depends on anybody else's money — so what the others bet is something a player can only see, never check; the table shows it without
/// writing it: no bet, no ticket, no row, no ledger entry, no money. Each round, drawn when this host first sees it (<see cref="KenoVirtualPlan"/>,
/// the same on every host): guests at the table — the crowd's names CrowdNames gives the game (<see cref="KenoCrowd.GuestsAt"/>) —, the richest of
/// them seated after the players and betting under their ids, a crowd's chips on every side gate under "a", and the crowd's tickets of six and of
/// eight numbers on the "soi số" boxes (<c>hn</c>). Their bets are told in the frames the narrator tells (<see cref="KenoNarrator"/>) merged with
/// the players' — <c>lbd</c>, <c>tbd</c>, <c>psm</c> —, settled at the end with the round's own balls through the game's rules and told in
/// <c>pfe</c> with the players' wins; a guest's chat is told under its id (<see cref="KenoBotChatter"/>). The crowd's tickets are only counted.
/// <para>
/// A guest's money is this host's alone, in memory from round to round while it stays at the table: a seat candidate comes with money of the seat
/// band (<see cref="SeatMoney"/>: the owner's "tens of millions up to about 200 million" for the seats of every game), a standing guest with less
/// (<see cref="StandingMoney"/>), then down by its bets and up by its wins, never below <see cref="LeastMoney"/> (its bets are kept above it) nor
/// above the top of the seat band (a win past it stops there). It reaches the seats, the players list and <c>psm</c> through the room
/// (<see cref="KenoRoom.Show"/>) and nothing else: no balance, history, ranking or wallet of anybody holds it.
/// </para>
/// The narrator's loop is its one caller: nothing here is shared between threads but the room, which locks its own.
/// </summary>
internal sealed class KenoVirtualTable(KenoCrowd crowd, KenoRoom room, KenoOptions options)
{
    /// <summary>The least a guest holds: its first draw is never lower, and its bets never take it lower.</summary>
    public const long LeastMoney = 300_000;

    /// <summary>What the guest in the middle of the standing holds at first: a few million, as most at a real table.</summary>
    public const long MedianMoney = 5_000_000;

    /// <summary>The spread (σ of the logarithm) of the standing guests' money around <see cref="MedianMoney"/>: Sicbo's 1.3.</summary>
    public const double MoneySpread = 1.3;

    /// <summary>The least fullness a round is drawn with: the audience's day never goes this low (BotAudience: ~28 % of its peak).</summary>
    private const double LeastFullness = 0.05;

    private const ulong MoneySalt = 0x3995_303E_0000_0004UL;
    private const ulong MoneyAngleSalt = 0x3995_303E_0000_0005UL;
    private const ulong SeatMoneySalt = 0x3995_303E_0000_0006UL;
    private const ulong AttemptSalt = 0x9E37_79B9_7F4A_7C15UL;

    // How many times a standing guest's money is drawn before it settles just below the seat band.
    private const ulong StandingDraws = 8;

    private readonly Dictionary<long, long> _money = [];
    private readonly Dictionary<int, long> _crowd = [];
    private readonly List<PlacedBet> _guests = [];
    private readonly List<PlacedTicket> _tickets = [];
    private KenoVirtualRound? _round;
    private int _counted;
    private long _returnedRound;

    public bool Enabled => crowd.Enabled;

    /// <summary>
    /// The money a seat candidate comes with: even in the logarithm over the seat band [<see cref="BotSeats.MinSeatMoney"/>,
    /// <see cref="BotSeats.MaxSeatMoney"/>] — the one in the middle ~63 million — in whole thousands, drawn from its id.
    /// </summary>
    public static long SeatMoney(long candidateId)
    {
        var money = BotSeats.MinSeatMoney * Math.Pow((double)BotSeats.MaxSeatMoney / BotSeats.MinSeatMoney, Uniform((ulong)candidateId ^ SeatMoneySalt));
        return (long)(Math.Round(money / KenoChips.Smallest) * KenoChips.Smallest);
    }

    /// <summary>
    /// The money a standing guest comes with: log-normal around <see cref="MedianMoney"/> with <see cref="MoneySpread"/>, drawn again while it would
    /// reach the seat band's floor (<see cref="BotSeats.MinSeatMoney"/>) — the candidates hold the band, the standing less — in whole thousands, at
    /// least <see cref="LeastMoney"/>.
    /// </summary>
    public static long StandingMoney(long guestId)
    {
        for (var attempt = 0UL; attempt < StandingDraws; attempt++)
        {
            var money = (long)Math.Max(LeastMoney, Drawn(guestId, attempt));
            if (money < BotSeats.MinSeatMoney)
            {
                return money;
            }
        }

        // One guest in ~(1/7)^StandingDraws: just below the floor.
        return BotSeats.MinSeatMoney - KenoChips.Smallest;
    }

    // A guest's money drawn from its id, the `attempt`-th time: log-normal around MedianMoney with MoneySpread — a standard normal (Box–Muller)
    // from two uniforms of the id's hashes — in whole thousands, as every amount it bets or wins.
    private static double Drawn(long guestId, ulong attempt)
    {
        var radius = Math.Sqrt(-2 * Math.Log(1 - Uniform((ulong)guestId ^ MoneySalt ^ (attempt * AttemptSalt))));
        var normal = radius * Math.Cos(2 * Math.PI * Uniform((ulong)guestId ^ MoneyAngleSalt ^ (attempt * AttemptSalt)));
        return Math.Round(MedianMoney * Math.Exp(MoneySpread * normal) / KenoChips.Smallest) * KenoChips.Smallest;
    }

    /// <summary>
    /// A new round: drawn, its guests seated in the room beside its players, and what its frames bet by <paramref name="now"/> counted without being
    /// told — a host that first sees a round in its middle tells only what comes after, as of the players' bets. Off, the room has no guest. Begun
    /// again — the narrator's step failed after it began the round — the round stands as drawn and counted, its guests seated anew.
    /// <para>
    /// The round is drawn for the seats the guests take beside this host's players — the seven richest sit, a player or a guest alike
    /// (<see cref="KenoRoom.SeatsFor"/>): only a seated guest bets. A guest keeps its money while it stays at the table — from the round this host
    /// drew before — and comes with its own when it was not there. <paramref name="hot"/> are the table's hot balls: the crowd's tickets lean to them.
    /// </para>
    /// </summary>
    public void Begin(KenoRoundRecord round, DateTimeOffset now, IReadOnlyList<int> hot)
    {
        ArgumentNullException.ThrowIfNull(round);
        if (_round?.RoundId != round.Id)
        {
            _round = null;
            _counted = 0;
            _crowd.Clear();
            _guests.Clear();
            _tickets.Clear();
            if (!crowd.Shows)
            {
                room.Seat([]);
                return;
            }

            // The audience over its peak: the bot settings' peak, or the live table's 1,000.
            var fullness = crowd.FullnessAt(round.Times.Opens, LeastFullness);
            var stayed = new Dictionary<long, long>(_money);
            _money.Clear();
            var guests = crowd.GuestsAt(round.Times.Opens);
            foreach (var guest in guests.Candidates)
            {
                _money[guest.PlayerId] = stayed.TryGetValue(guest.PlayerId, out var money) ? money : SeatMoney(guest.PlayerId);
            }

            foreach (var guest in guests.Standing)
            {
                _money[guest.PlayerId] = stayed.TryGetValue(guest.PlayerId, out var money) ? money : StandingMoney(guest.PlayerId);
            }

            // The seven richest at the table sit, a player or a guest alike (KenoRoom.Seat).
            var (seats, standingPlayersMoney) = room.SeatsFor([.. _money.Select(guest => new KenoGuest(guest.Key, string.Empty, guest.Value))]);
            var plan = KenoVirtualPlan.ForRound(
                round.Id,
                round.Times.Closes - round.Times.Betting,
                KenoNarrator.BettingEvery,
                guests.All,
                fullness,
                seats,
                standingPlayersMoney,
                options.Limits,
                hot,
                MoneyOf,
                crowd.BetPercent);
            Volatile.Write(ref _round, plan);
        }

        room.Seat([.. _round!.Guests.Select(guest => new KenoGuest(guest.PlayerId, guest.DisplayName, MoneyOf(guest.PlayerId)))]);
        Count(DueBy(round, now));
    }

    /// <summary>
    /// What round <paramref name="roundId"/> shows bought by its close, for its jackpots (<see cref="KenoVirtualPlan.ShownToTheClose"/>): the driver's,
    /// read from the plan alone, the same whenever and on whichever thread it is asked. Nothing for a round this table has not begun.
    /// </summary>
    public KenoJackpotClose ShownToTheClose(long roundId) =>
        Volatile.Read(ref _round) is { } plan && plan.RoundId == roundId ? KenoVirtualPlan.ShownToTheClose(plan) : KenoJackpotClose.Nothing;

    /// <summary>The frames of round <paramref name="round"/> over by <paramref name="now"/> and not told yet: told now.</summary>
    public KenoShownBets Take(KenoRoundRecord round, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(round);
        return _round?.RoundId == round.Id ? Count(DueBy(round, now)) : KenoShownBets.None;
    }

    /// <summary>Betting is over: every frame of the round counted, told or not — what the lock's <c>tbd</c> and <c>hn</c> hold.</summary>
    public void Close(long roundId)
    {
        if (_round is { } plan && plan.RoundId == roundId)
        {
            Count(plan.Frames.Count);
        }
    }

    /// <summary>The table's money by gate: the players' (<paramref name="players"/>, read) and what the virtual table counted.</summary>
    public IReadOnlyDictionary<int, long> Totals(IReadOnlyDictionary<int, long> players)
    {
        ArgumentNullException.ThrowIfNull(players);
        if (_crowd.Count == 0 && _guests.Count == 0)
        {
            return players;
        }

        var totals = new Dictionary<int, long>(players);
        foreach (var (gate, amount) in _crowd)
        {
            totals[gate] = totals.GetValueOrDefault(gate) + amount;
        }

        foreach (var bet in _guests)
        {
            totals[bet.GateId] = totals.GetValueOrDefault(bet.GateId) + bet.Amount;
        }

        return totals;
    }

    /// <summary>The tickets the "soi số" boxes count: the players' (<paramref name="players"/>, read) and the crowd's the virtual table counted.</summary>
    public IReadOnlyList<PlacedTicket> Tickets(IReadOnlyList<PlacedTicket> players)
    {
        ArgumentNullException.ThrowIfNull(players);
        return _tickets.Count == 0 ? players : [.. players, .. _tickets];
    }

    /// <summary>What round <paramref name="roundId"/> was shown bet, every frame counted: what its results are worked out on.</summary>
    public KenoShownBets Bets(long roundId) =>
        _round?.RoundId == roundId ? new KenoShownBets([.. _guests], new Dictionary<int, long>(_crowd), [.. _tickets]) : KenoShownBets.None;

    /// <summary>
    /// Round <paramref name="round"/> is paid: each guest gets back what its bets won on the round's own balls (<see cref="RoundRules.Settle"/>, the
    /// settlement's rules), up to the top of the seat band. Once a round.
    /// </summary>
    public void Paid(KenoRoundRecord round)
    {
        ArgumentNullException.ThrowIfNull(round);
        if (_round?.RoundId != round.Id || _returnedRound == round.Id)
        {
            return;
        }

        _returnedRound = round.Id;
        if (_guests.Count > 0 && round.Balls is { } balls)
        {
            foreach (var guest in RoundRules.Settle(balls, _guests, []).Players)
            {
                Move(guest.PlayerId, guest.Returned);
            }
        }
    }

    /// <summary>Round <paramref name="roundId"/> was refunded: each guest gets its stakes back. Once a round.</summary>
    public void Refunded(long roundId)
    {
        if (_round?.RoundId != roundId || _returnedRound == roundId)
        {
            return;
        }

        _returnedRound = roundId;
        foreach (var guest in _guests.GroupBy(bet => bet.PlayerId))
        {
            Move(guest.Key, guest.Sum(bet => bet.Amount));
        }
    }

    // A guest's money: this host's while it stays at the table, or drawn from its id as a standing guest's.
    private long MoneyOf(long guestId)
    {
        if (!_money.TryGetValue(guestId, out var money))
        {
            money = StandingMoney(guestId);
            _money[guestId] = money;
        }

        return money;
    }

    // Money back to a guest, the top of the seat band at the most, and shown.
    private void Move(long guestId, long amount)
    {
        var money = Math.Min(BotSeats.MaxSeatMoney, MoneyOf(guestId) + amount);
        _money[guestId] = money;
        room.Show(guestId, money);
    }

    // The frames over by `now`: frame k is over k + 1 frames after betting opened.
    private int DueBy(KenoRoundRecord round, DateTimeOffset now) =>
        _round is not { } plan ? 0 : (int)Math.Clamp(Math.Floor((now - round.Times.Betting) / plan.Frame), 0, plan.Frames.Count);

    // Counts the frames up to `upTo`: their money into the totals and the bets, their tickets onto the boxes, the guests' bets out of their money.
    private KenoShownBets Count(int upTo)
    {
        if (_round is not { } plan || upTo <= _counted)
        {
            return KenoShownBets.None;
        }

        var crowdNow = new Dictionary<int, long>();
        var guestsNow = new List<PlacedBet>();
        var ticketsNow = new List<PlacedTicket>();
        for (; _counted < upTo; _counted++)
        {
            var frame = plan.Frames[_counted];
            foreach (var (gate, amount) in frame.Crowd)
            {
                crowdNow[gate] = crowdNow.GetValueOrDefault(gate) + amount;
                _crowd[gate] = _crowd.GetValueOrDefault(gate) + amount;
            }

            guestsNow.AddRange(frame.Guests);
            ticketsNow.AddRange(frame.Tickets);
        }

        _guests.AddRange(guestsNow);
        _tickets.AddRange(ticketsNow);
        foreach (var guest in guestsNow.GroupBy(bet => bet.PlayerId))
        {
            var money = MoneyOf(guest.Key) - guest.Sum(bet => bet.Amount);
            _money[guest.Key] = money;
            room.Show(guest.Key, money);
        }

        return new KenoShownBets(guestsNow, crowdNow, ticketsNow);
    }

    // A uniform draw in [0, 1) from a hash of `value`: its top 53 bits.
    private static double Uniform(ulong value) => (BotPresence.Mix(BotPresence.Mix(value)) >> 11) * (1.0 / (1UL << 53));
}
