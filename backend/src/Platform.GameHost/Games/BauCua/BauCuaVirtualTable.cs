using Games.BauCua;
using Platform.GameHost.Games.Bots;
using Platform.Infrastructure.Games.BauCua;
using Platform.Infrastructure.Games.Jackpot;

namespace Platform.GameHost.Games.BauCua;

/// <summary>A guest of the virtual table as it is shown: its id, name and the money it has at the table now.</summary>
internal readonly record struct BauCuaGuest(long PlayerId, string DisplayName, long Money);

/// <summary>A guest the round paid: what it staked and what the dice gave it back (stake included).</summary>
internal readonly record struct BauCuaGuestPayment(long PlayerId, long Staked, long Returned);

/// <summary>
/// Who is at the virtual table in a round besides the players (docs/THIET-KE-BOT-CHUNG.md §3.1; owner, 2026-10-16: the crowd's
/// names, kind 3, for every seat and every guest — wallet bots are for the card games): the names for the seats, who come with
/// the seats' money and sit, and the standing guests.
/// </summary>
internal sealed record BauCuaTableGuests(IReadOnlyList<BauCuaBot> Seats, IReadOnlyList<BauCuaBot> Standing)
{
    public static BauCuaTableGuests None { get; } = new([], []);
}

/// <summary>
/// Bầu Cua's virtual table (docs/THIET-KE-BAU-CUA.md §4.11; owner, 2026-10-15: as Sicbo's "Ảo toàn bộ"). Bầu Cua is
/// house-banked — no player's payment depends on anybody else's money — so what the guests bet is something a player can only
/// see, never check: the table shows it without writing it — no bet, no row, no ledger entry, no money. Each round, drawn when
/// this host first sees it (<see cref="BauCuaVirtualPlan"/>, the same on every host): the round's guests (<see cref="BauCuaTableGuests"/>)
/// at the table, their chips in the frames the narrator tells beside the players', paid by the round's own dice through the
/// game's rule (<see cref="Paytable"/>).
/// <para>
/// A guest's money is this host's alone, in memory from round to round while it stays, down by its bets and up by what they
/// win, forgotten when it leaves. It comes with it, drawn from its id: a seat's name with the seats' money
/// (<see cref="BauCuaVirtualPlan.SeatMoney"/>, 20 to 200 million), a standing guest with the live table's
/// (<see cref="BauCuaVirtualPlan.InitialMoney"/>) — always below the poorest seat's name at the table, so that the seats are
/// the seats' names' (docs/THIET-KE-BOT-CHUNG.md §3.1). A bet the guest cannot afford is left out — the plan does not know the
/// money, so every host draws the same table. It reaches the players list, the chips and the payments through the narrator,
/// and nothing else: no balance, history, ranking or wallet of anybody holds it.
/// </para>
/// <para>
/// The seats: the client seats the <see cref="SeatCount"/> richest of everybody it lists, at each START_GAME
/// (BauCuaController.ts:1150-1199, 1223-1235). A guest among them may not bet below the richest left standing — a guest or a
/// player watching here —, so that while bets are taken nobody standing is shown richer than a seat (Sicbo's rule). Unlike
/// Sicbo's, Bầu Cua's standing people bet too, as the live table's did: a standing winner may pass a seat once the round
/// pays, and sits from the next START_GAME — as on the live table.
/// </para>
/// The narrator's loop is its caller, and the driver's close reads it once a round (<see cref="ShownToTheClose"/>, the jackpot's):
/// every member takes the table's lock.
/// </summary>
/// <param name="knobs">The game's bot settings in force: the share of guests that bet (docs/THIET-KE-QUAN-LY-BOT.md §3.3); none, the live table's.</param>
internal sealed class BauCuaVirtualTable(BauCuaCrowd crowd, IBotKnobs? knobs = null)
{
    /// <summary>The seats the client fills, the richest first (the prefab's eight player views).</summary>
    public const int SeatCount = 8;

    private const long Thousand = 1_000;

    private readonly Lock _gate = new();

    private readonly Dictionary<long, BauCuaBot> _present = [];
    private readonly Dictionary<long, long> _money = [];
    private readonly HashSet<long> _seatNames = [];
    private readonly Dictionary<long, long> _floors = [];
    private readonly Dictionary<long, Dictionary<int, long>> _stakes = [];
    private readonly long[] _totals = new long[Gates.Count];
    private BauCuaVirtualRound? _round;
    private long _roundId;
    private int _counted;
    private long _endedRound;
    private List<BauCuaGuest> _arrived = [];
    private List<long> _left = [];

    public bool Enabled => crowd.Enabled;

    /// <summary>The guests at the table now, in the order they came, each with the money it has now.</summary>
    public IReadOnlyList<BauCuaGuest> Guests
    {
        get
        {
            lock (_gate)
            {
                return [.. _present.Values.Select(Guest)];
            }
        }
    }

    /// <summary>The virtual table's money on each gate of the round so far (eid 0..5).</summary>
    public IReadOnlyList<long> Totals
    {
        get
        {
            lock (_gate)
            {
                return [.. _totals];
            }
        }
    }

    /// <summary>
    /// A new round: drawn with its <paramref name="guests"/> (<see cref="BauCuaCrowd.GuestsAtAsync"/>), the guests who came and
    /// who left kept for <see cref="TakeChanges"/>, the standing guests brought below the poorest seat's name, the seats as the
    /// client fills them — the guests and <paramref name="playersGold"/>, the golds of the players watching here, alike —, and
    /// what its frames bet by <paramref name="now"/> counted without being told: a host that first sees a round in its middle
    /// tells only what comes after, as of the players' bets. Off, every guest leaves. Begun again with the same round, it
    /// counts what came due.
    /// </summary>
    public void Begin(BauCuaRoundRecord round, DateTimeOffset now, TimeSpan frame, BauCuaTableGuests guests, IReadOnlyCollection<long> playersGold)
    {
        ArgumentNullException.ThrowIfNull(round);
        ArgumentNullException.ThrowIfNull(guests);
        ArgumentNullException.ThrowIfNull(playersGold);
        lock (_gate)
        {
            BeginLocked(round, now, frame, guests, playersGold);
        }
    }

    private void BeginLocked(BauCuaRoundRecord round, DateTimeOffset now, TimeSpan frame, BauCuaTableGuests guests, IReadOnlyCollection<long> playersGold)
    {
        if (_roundId != round.Id)
        {
            _roundId = round.Id;
            _counted = 0;
            _stakes.Clear();
            _floors.Clear();
            Array.Clear(_totals);
            var seats = Enabled ? guests.Seats : [];
            var standing = Enabled ? guests.Standing : [];
            List<BauCuaBot> all = [.. seats, .. standing];
            _round = Enabled
                ? BauCuaVirtualPlan.ForRound(
                    round.Gn, round.Times.Closes - round.Times.Betting, frame, all, knobs?.Now(crowd.GameId)?.BetPercent / 100.0 ?? BauCuaLiveShape.BetChance)
                : null;

            var staying = all.Select(guest => guest.PlayerId).ToHashSet();
            foreach (var gone in _present.Keys.Where(id => !staying.Contains(id)).ToList())
            {
                _present.Remove(gone);
                _money.Remove(gone);
                _left.Add(gone);
            }

            _seatNames.Clear();
            var came = new List<long>();
            foreach (var name in seats)
            {
                _seatNames.Add(name.PlayerId);
                Arrive(name, BauCuaVirtualPlan.SeatMoney(name.PlayerId), came);
            }

            foreach (var guest in standing)
            {
                Arrive(guest, BauCuaVirtualPlan.InitialMoney(guest.PlayerId), came);
            }

            BelowTheSeats();
            _arrived.AddRange(came.Select(id => Guest(_present[id])));
            Seat(playersGold);
        }

        Count(DueBy(round, now));
    }

    /// <summary>The guests who came and who left since the last call, once: what the table tells as players joining and leaving.</summary>
    public (IReadOnlyList<BauCuaGuest> Arrived, IReadOnlyList<long> Left) TakeChanges()
    {
        lock (_gate)
        {
            var changes = (Arrived: (IReadOnlyList<BauCuaGuest>)_arrived, Left: (IReadOnlyList<long>)_left);
            _arrived = [];
            _left = [];
            return changes;
        }
    }

    /// <summary>What a guest has on each gate of the round, as counted so far; empty for one that has not bet.</summary>
    public IReadOnlyDictionary<int, long> StakesOf(long guestId)
    {
        lock (_gate)
        {
            return _stakes.TryGetValue(guestId, out var stakes) ? new Dictionary<int, long>(stakes) : new Dictionary<int, long>();
        }
    }

    /// <summary>The bets of round <paramref name="round"/>'s frames over by <paramref name="now"/> and not told yet: told now.</summary>
    public IReadOnlyList<BauCuaVirtualBet> Take(BauCuaRoundRecord round, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(round);
        lock (_gate)
        {
            return _roundId == round.Id ? Count(DueBy(round, now)) : [];
        }
    }

    /// <summary>Betting is over: every frame of the round counted, told or not.</summary>
    public IReadOnlyList<BauCuaVirtualBet> Close(long roundId)
    {
        lock (_gate)
        {
            return _roundId == roundId && _round is { } plan ? Count(plan.Frames.Count) : [];
        }
    }

    /// <summary>
    /// What round <paramref name="roundId"/> shows staked by its close — the frames counted so far and those still to come,
    /// counted as <see cref="Close"/> will count them (the same guests, money and floors), on copies: nothing here changes.
    /// The jackpot's close takes it (docs/THIET-KE-HU.md "Bầu Cua theo Mô hình A"): the table's whole stake, and on each gate
    /// the names it shows betting it, with how much — exactly those, so that a pop is shared to names the table showed on the
    /// gate. Null for a round this table has not begun — the host just started, or the narrator behind —: it cannot say whom the gate held.
    /// </summary>
    public JackpotClose? ShownToTheClose(long roundId)
    {
        lock (_gate)
        {
            if (_roundId != roundId || _round is not { } plan)
            {
                return null;
            }

            var money = new Dictionary<long, long>(_money);
            var stakes = _stakes.ToDictionary(guest => guest.Key, guest => new Dictionary<int, long>(guest.Value));
            for (var k = _counted; k < plan.Frames.Count; k++)
            {
                foreach (var bet in plan.Frames[k])
                {
                    if (!Affords(bet, money, out var left))
                    {
                        continue;
                    }

                    money[bet.PlayerId] = left - bet.Amount;
                    if (!stakes.TryGetValue(bet.PlayerId, out var gates))
                    {
                        gates = [];
                        stakes[bet.PlayerId] = gates;
                    }

                    gates[bet.Gate] = gates.GetValueOrDefault(bet.Gate) + bet.Amount;
                }
            }

            long staked = 0;
            var byGate = new Dictionary<int, List<JackpotStake>>();
            foreach (var (guestId, gates) in stakes)
            {
                if (!_present.TryGetValue(guestId, out var guest))
                {
                    continue;
                }

                foreach (var (gate, amount) in gates)
                {
                    staked += amount;
                    if (!byGate.TryGetValue(gate, out var names))
                    {
                        names = [];
                        byGate[gate] = names;
                    }

                    names.Add(new JackpotStake(guestId, guest.DisplayName, amount));
                }
            }

            return new JackpotClose(staked, byGate.ToDictionary(gate => gate.Key, gate => (IReadOnlyList<JackpotStake>)gate.Value));
        }
    }

    /// <summary>
    /// Round <paramref name="round"/> is settled: each guest that bet gets back what its stakes won on the round's own dice
    /// (<see cref="Paytable.ReturnMultiple(Animal, Dice)"/>, the settlement's rule). Once a round; empty for another round.
    /// </summary>
    public IReadOnlyList<BauCuaGuestPayment> Paid(BauCuaRoundRecord round) => Paid(round, []);

    /// <summary>
    /// <see cref="Paid(BauCuaRoundRecord)"/> under the round's bonus <paramref name="cells"/> (Bầu Cua Bonus, 3012): a guest gets back
    /// what the settlement would pay a player on the same stakes
    /// (<see cref="Paytable.ReturnMultiple(Animal, Dice, IReadOnlyList{BonusCell})"/>), so what the table shows a guest paid agrees with
    /// the cells the round lit. No cells: exactly the classic odds.
    /// </summary>
    public IReadOnlyList<BauCuaGuestPayment> Paid(BauCuaRoundRecord round, IReadOnlyList<BonusCell> cells)
    {
        ArgumentNullException.ThrowIfNull(round);
        ArgumentNullException.ThrowIfNull(cells);
        lock (_gate)
        {
            return PaidLocked(round, cells);
        }
    }

    private List<BauCuaGuestPayment> PaidLocked(BauCuaRoundRecord round, IReadOnlyList<BonusCell> cells)
    {
        if (_roundId != round.Id || _endedRound == round.Id)
        {
            return [];
        }

        _endedRound = round.Id;
        var paid = new List<BauCuaGuestPayment>(_stakes.Count);
        foreach (var (guestId, stakes) in _stakes)
        {
            var staked = stakes.Values.Sum();
            var returned = stakes.Sum(stake => stake.Value * Paytable.ReturnMultiple((Animal)stake.Key, round.Dice, cells));
            if (_money.TryGetValue(guestId, out var money))
            {
                _money[guestId] = money + returned;
            }

            paid.Add(new BauCuaGuestPayment(guestId, staked, returned));
        }

        return paid;
    }

    /// <summary>Round <paramref name="roundId"/> was refunded: each guest gets its stakes back. Once a round.</summary>
    public void Refunded(long roundId)
    {
        lock (_gate)
        {
            RefundedLocked(roundId);
        }
    }

    private void RefundedLocked(long roundId)
    {
        if (_roundId != roundId || _endedRound == roundId)
        {
            return;
        }

        _endedRound = roundId;
        foreach (var (guestId, stakes) in _stakes)
        {
            if (_money.TryGetValue(guestId, out var money))
            {
                _money[guestId] = money + stakes.Values.Sum();
            }
        }
    }

    private BauCuaGuest Guest(BauCuaBot bot) => new(bot.PlayerId, bot.DisplayName, _money.GetValueOrDefault(bot.PlayerId));

    // A guest at the table from this round on, unless it was already: with `money`, told among those who came.
    private void Arrive(BauCuaBot guest, long money, List<long> came)
    {
        if (_present.TryAdd(guest.PlayerId, guest))
        {
            _money[guest.PlayerId] = money;
            came.Add(guest.PlayerId);
        }
    }

    // The standing guests below the poorest seat's name at the table (docs/THIET-KE-BOT-CHUNG.md §3.1): with names enough the
    // client seats the seats' names, and a standing guest that came richer, or won past one, stands again from this round's start.
    private void BelowTheSeats()
    {
        if (_seatNames.Count == 0)
        {
            return;
        }

        var ceiling = Math.Max(0, ((_seatNames.Min(id => _money[id]) - 1) / Thousand) * Thousand);
        foreach (var id in _present.Keys.Where(id => !_seatNames.Contains(id) && _money[id] > ceiling).ToList())
        {
            _money[id] = ceiling;
        }
    }

    // The seats as the client fills them at START_GAME: the SeatCount richest of everybody listed, the players watching here
    // (0 for a player: no guest's floor) and the guests alike. A seated guest may not bet below the richest left standing.
    private void Seat(IReadOnlyCollection<long> playersGold)
    {
        var everybody = _present.Keys.Select(id => (Guest: id, Money: _money[id]))
            .Concat(playersGold.Select(gold => (Guest: 0L, Money: gold)))
            .OrderByDescending(person => person.Money)
            .ThenBy(person => person.Guest)
            .ToList();
        var standing = everybody.Skip(SeatCount).Select(person => person.Money).DefaultIfEmpty(0).Max();
        foreach (var (guest, _) in everybody.Take(SeatCount).Where(person => person.Guest != 0))
        {
            _floors[guest] = standing;
        }
    }

    // The frames over by `now`: frame k is over k + 1 frames after betting opened.
    private int DueBy(BauCuaRoundRecord round, DateTimeOffset now) =>
        _round is not { } plan ? 0 : (int)Math.Clamp(Math.Floor((now - round.Times.Betting) / plan.Frame), 0, plan.Frames.Count);

    // Counts the frames up to `upTo`: each bet a guest can afford — a seated guest above its floor — into its stakes and the
    // totals, out of its money.
    private List<BauCuaVirtualBet> Count(int upTo)
    {
        var counted = new List<BauCuaVirtualBet>();
        if (_round is not { } plan || upTo <= _counted)
        {
            return counted;
        }

        for (; _counted < upTo; _counted++)
        {
            foreach (var bet in plan.Frames[_counted])
            {
                if (!Affords(bet, _money, out var money))
                {
                    continue;
                }

                _money[bet.PlayerId] = money - bet.Amount;
                if (!_stakes.TryGetValue(bet.PlayerId, out var stakes))
                {
                    stakes = [];
                    _stakes[bet.PlayerId] = stakes;
                }

                stakes[bet.Gate] = stakes.GetValueOrDefault(bet.Gate) + bet.Amount;
                _totals[bet.Gate] += bet.Amount;
                counted.Add(bet);
            }
        }

        return counted;
    }

    // A bet a guest at the table can afford out of `money` — a seated guest above its floor: the one rule both counts use.
    private bool Affords(BauCuaVirtualBet bet, Dictionary<long, long> money, out long left)
    {
        left = 0;
        return _present.ContainsKey(bet.PlayerId) && money.TryGetValue(bet.PlayerId, out left) && bet.Amount <= left - _floors.GetValueOrDefault(bet.PlayerId);
    }
}
