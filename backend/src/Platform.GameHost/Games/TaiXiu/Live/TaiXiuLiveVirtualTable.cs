using Games.TaiXiu.Live;
using Platform.GameHost.Games.Bots;
using Platform.Infrastructure.Games.Live.Money;
using Platform.Protocol.TaiXiu.Live;

namespace Platform.GameHost.Games.TaiXiu.Live;

/// <summary>A bet a guest is shown putting down: never a bet, a row or a ledger entry.</summary>
/// <param name="PlacedMs">How long after our round opened it is put down.</param>
internal readonly record struct TaiXiuLiveVirtualBet(long PlayerId, short Gate, long Stake, long PlacedMs);

/// <summary>What a guest's round came to: what it staked, and what came back under the Dealer's dice.</summary>
internal readonly record struct TaiXiuLiveGuestResult(long PlayerId, long Staked, long Returned);

/// <summary>A guest's stake on one gate, as the table showed it.</summary>
internal readonly record struct TaiXiuLiveGuestStake(long PlayerId, string DisplayName, long Stake);

/// <summary>
/// Draws what the guests of a round are shown betting (docs/THIET-KE-TAI-XIU-LIVE.md §14). Pure: the same round and guests give the same bets on every
/// host, from seeds derived from the Dealer round's number (<see cref="Random"/>: what the table shows is decoration; a jackpot shared over it is shared
/// over what the table SHOWED, recorded at the close). It takes the round's number and the names, never the dice: every bet comes before our close
/// (<see cref="BettingShare"/>), and a guest holds at most one gate of each pair, as a player must. The numbers are a proposal: the owner tunes them.
/// </summary>
internal static class TaiXiuLiveVirtualPlan
{
    /// <summary>How many of a table's guests bet in a round, per cent.</summary>
    public const int BetChance = 60;

    /// <summary>The bets come in the first part of our betting time: nobody's last click is shown after the close.</summary>
    public const double BettingShare = 0.9;

    public const long LeastMoney = 1_000_000;

    public const long MostMoney = 200_000_000;

    private const ulong BetSalt = 0x7305_7000_0000_0001UL;
    private const ulong MoneySalt = 0x7305_7000_0000_0002UL;

    // What a bettor bets: Tài or Xỉu alone most often, both a side and a parity often, Chẵn or Lẻ alone the least.
    private static readonly (Shape Shape, int Weight)[] Shapes = [(Shape.Side, 50), (Shape.Both, 35), (Shape.Parity, 15)];

    // The client's chips (TaiXiuLiveStreamController.ts:253) by how often a guest stakes them; the big ones rarely.
    private static readonly (long Chip, int Weight)[] Chips =
    [
        (1_000, 6), (5_000, 12), (10_000, 18), (50_000, 16), (100_000, 16), (500_000, 12), (1_000_000, 9), (5_000_000, 6), (10_000_000, 3),
        (20_000_000, 1), (50_000_000, 1),
    ];

    // How many times the chip is clicked on a gate.
    private static readonly (int Clicks, int Weight)[] Clicks = [(1, 60), (2, 25), (3, 15)];

    private enum Shape
    {
        Side,
        Both,
        Parity,
    }

    /// <summary>The bets of Dealer round <paramref name="sessionId"/>, in the order they are put down, over our betting time <paramref name="betting"/>.</summary>
    public static IReadOnlyList<TaiXiuLiveVirtualBet> ForRound(long sessionId, TimeSpan betting, IReadOnlyList<TaiXiuLiveGuestName> guests)
    {
        ArgumentNullException.ThrowIfNull(guests);
        var window = Math.Max(0, betting.TotalMilliseconds * BettingShare);
        var bets = new List<TaiXiuLiveVirtualBet>();
        foreach (var guest in guests)
        {
            var random = new Random(Seed(sessionId, guest.PlayerId));
            if (random.Next(100) >= BetChance)
            {
                continue;
            }

            var shape = Pick(Shapes, random);
            if (shape is Shape.Side or Shape.Both)
            {
                bets.Add(Bet(guest.PlayerId, random.Next(2) == 0 ? (short)TaiXiuLiveGate.Tai : (short)TaiXiuLiveGate.Xiu, window, random));
            }

            if (shape is Shape.Parity or Shape.Both)
            {
                bets.Add(Bet(guest.PlayerId, random.Next(2) == 0 ? (short)TaiXiuLiveGate.Even : (short)TaiXiuLiveGate.Odd, window, random));
            }
        }

        return [.. bets.OrderBy(bet => bet.PlacedMs).ThenBy(bet => bet.PlayerId).ThenBy(bet => bet.Gate)];
    }

    /// <summary>The money a guest comes to the table with, from its id: spread evenly in log, in whole thousands.</summary>
    public static long InitialMoney(long botId)
    {
        var u = (BotPresence.Mix(BotPresence.Mix((ulong)botId ^ MoneySalt)) >> 11) * (1.0 / (1UL << 53));
        var money = LeastMoney * Math.Pow((double)MostMoney / LeastMoney, u);
        return Math.Clamp((long)(money / 1_000) * 1_000, LeastMoney, MostMoney);
    }

    // Later rather than earlier, as people do.
    private static TaiXiuLiveVirtualBet Bet(long playerId, short gate, double window, Random random) =>
        new(playerId, gate, Pick(Chips, random) * Pick(Clicks, random), (long)(Math.Pow(random.NextDouble(), 0.6) * window));

    private static T Pick<T>((T Value, int Weight)[] table, Random random)
    {
        var roll = random.Next(table.Sum(entry => entry.Weight));
        foreach (var (value, weight) in table)
        {
            if (roll < weight)
            {
                return value;
            }

            roll -= weight;
        }

        throw new InvalidOperationException("A weight table adds up to more than its weights.");
    }

    private static int Seed(long sessionId, long playerId) =>
        (int)(BotPresence.Mix(BotPresence.Mix((ulong)sessionId ^ BetSalt) ^ (ulong)playerId) & int.MaxValue);
}

/// <summary>
/// Tài Xỉu Live's virtual table (docs/THIET-KE-TAI-XIU-LIVE.md §14; the owner, 2026-11-13: the table's people and bets our own, with bots), Sun Rồng's
/// way: what a guest does is shown, never written — no bet, no row, no ledger entry, no wallet. A guest's money is this host's alone, in memory while it
/// stays. 🔴 Nothing it shows before the result depends on the result: it is told how long our round has been open, and its bets are the plan's, all put
/// down before our close; it learns the dice only once the result is told (<see cref="Finish"/>).
/// </summary>
internal sealed class TaiXiuLiveVirtualTable(TaiXiuLiveCrowd crowd)
{
    private static readonly TaiXiuLiveRules Rules = new();

    private readonly Lock _gate = new();
    private readonly Dictionary<long, TaiXiuLiveGuestName> _present = [];
    private readonly Dictionary<long, long> _money = [];
    private readonly Dictionary<(long PlayerId, short Gate), long> _stakes = [];
    private IReadOnlyList<TaiXiuLiveVirtualBet> _plan = [];
    private int _placed;
    private long _roundId;
    private long _sessionId;
    private long _endedRound;

    // How far into the round the table has been told, and when its plan's last bet comes: what it showed by the close is whole only once told that far.
    private long _advancedMs = -1;
    private long _lastPlannedMs;

    public bool Enabled => crowd.Enabled;

    /// <summary>How many guests are at the table.</summary>
    public long InRoom
    {
        get
        {
            lock (_gate)
            {
                return _present.Count;
            }
        }
    }

    /// <summary>The guests at the table: who may speak.</summary>
    public IReadOnlyList<TaiXiuLiveGuestName> Guests
    {
        get
        {
            lock (_gate)
            {
                return [.. _present.Values.OrderBy(guest => guest.PlayerId)];
            }
        }
    }

    /// <summary>Our round <paramref name="roundId"/> opens with these <paramref name="guests"/>: those gone forget their money, those come bring theirs. Again for the same round, nothing.</summary>
    public void Begin(long roundId, long sessionId, TimeSpan betting, IReadOnlyList<TaiXiuLiveGuestName> guests)
    {
        ArgumentNullException.ThrowIfNull(guests);
        lock (_gate)
        {
            if (_roundId == roundId)
            {
                return;
            }

            _roundId = roundId;
            _sessionId = sessionId;
            _advancedMs = -1;
            _placed = 0;
            _stakes.Clear();
            var staying = guests.Select(guest => guest.PlayerId).ToHashSet();
            foreach (var gone in _present.Keys.Where(id => !staying.Contains(id)).ToList())
            {
                _present.Remove(gone);
                _money.Remove(gone);
            }

            foreach (var guest in guests)
            {
                if (_present.TryAdd(guest.PlayerId, guest))
                {
                    _money[guest.PlayerId] = TaiXiuLiveVirtualPlan.InitialMoney(guest.PlayerId);
                }
            }

            _plan = Enabled ? TaiXiuLiveVirtualPlan.ForRound(sessionId, betting, guests) : [];
            _lastPlannedMs = _plan.Count == 0 ? 0 : _plan[^1].PlacedMs;
        }
    }

    /// <summary>What came due by now, once: the bets of our round open for <paramref name="openMs"/>. A bet its guest cannot afford is left out.</summary>
    public IReadOnlyList<TaiXiuLiveVirtualBet> Advance(long roundId, long openMs)
    {
        lock (_gate)
        {
            if (_roundId != roundId || _endedRound == roundId)
            {
                return [];
            }

            _advancedMs = Math.Max(_advancedMs, openMs);
            var placed = new List<TaiXiuLiveVirtualBet>();
            for (; _placed < _plan.Count && _plan[_placed].PlacedMs <= openMs; _placed++)
            {
                var bet = _plan[_placed];
                if (_money.GetValueOrDefault(bet.PlayerId) < bet.Stake)
                {
                    continue;
                }

                _money[bet.PlayerId] -= bet.Stake;
                _stakes[(bet.PlayerId, bet.Gate)] = _stakes.GetValueOrDefault((bet.PlayerId, bet.Gate)) + bet.Stake;
                placed.Add(bet);
            }

            return placed;
        }
    }

    /// <summary>What the guests have put on each gate of our round <paramref name="roundId"/> so far, and how many bet it; nothing for another round.</summary>
    public IReadOnlyDictionary<short, (long Amount, int Players)> TotalsOf(long roundId)
    {
        lock (_gate)
        {
            if (_roundId != roundId || _stakes.Count == 0)
            {
                return new Dictionary<short, (long, int)>();
            }

            return _stakes.GroupBy(stake => stake.Key.Gate)
                .ToDictionary(gate => gate.Key, gate => (gate.Sum(stake => stake.Value), gate.Count()));
        }
    }

    /// <summary>
    /// What the table showed of its guests by the close of the Dealer's round <paramref name="sessionId"/>, one line a guest and gate, as the core's
    /// close asks it (<see cref="ILiveShownStakes.AtClose"/>, live-core-4): Sunwin's jackpot of the round is shared among our players AND these, by
    /// stake. 🔴 Null when it cannot say — another round, or not told as far as its plan's last bet (a narrator that fell behind, a host that just
    /// started): a pop of the round then pays nobody (the owner's Q-J6). A table off has no guests: an empty list, the players share it all.
    /// In memory under the table's lock alone: the close asks it inside its transaction.
    /// </summary>
    public IReadOnlyList<LiveShownStake>? AtClose(long sessionId)
    {
        if (!Enabled)
        {
            return [];
        }

        lock (_gate)
        {
            if (_roundId == 0 || _sessionId != sessionId || _advancedMs < _lastPlannedMs)
            {
                return null;
            }

            return
            [
                .. _stakes.Where(stake => stake.Value > 0)
                    .OrderBy(stake => stake.Key.PlayerId)
                    .ThenBy(stake => stake.Key.Gate)
                    .Select(stake => new LiveShownStake(stake.Key.PlayerId, _present[stake.Key.PlayerId].DisplayName, stake.Key.Gate, stake.Value)),
            ];
        }
    }

    /// <summary>
    /// What the table showed staked in our round by its close, gate by gate, guest by guest (<see cref="AtClose"/> by our round's id). Null when it
    /// cannot say: it has not begun the round, or was not told as far as its plan's last bet.
    /// </summary>
    public IReadOnlyDictionary<short, IReadOnlyList<TaiXiuLiveGuestStake>>? ShownToTheClose(long roundId)
    {
        lock (_gate)
        {
            if (_roundId != roundId || _advancedMs < _lastPlannedMs)
            {
                return null;
            }

            return _stakes.Where(stake => stake.Value > 0)
                .GroupBy(stake => stake.Key.Gate)
                .ToDictionary(
                    gate => gate.Key,
                    gate => (IReadOnlyList<TaiXiuLiveGuestStake>)[.. gate.OrderBy(stake => stake.Key.PlayerId)
                        .Select(stake => new TaiXiuLiveGuestStake(stake.Key.PlayerId, _present[stake.Key.PlayerId].DisplayName, stake.Value))]);
        }
    }

    /// <summary>Our round is settled and its result told: each guest gets back what the dice pay its gates, at the game's odds. Once a round.</summary>
    public IReadOnlyList<TaiXiuLiveGuestResult> Finish(long roundId, string resultRaw)
    {
        lock (_gate)
        {
            if (_roundId != roundId || _endedRound == roundId || Rules.Returns(resultRaw) is not { } returns)
            {
                return [];
            }

            _endedRound = roundId;
            var results = new List<TaiXiuLiveGuestResult>();
            foreach (var guest in _stakes.GroupBy(stake => stake.Key.PlayerId))
            {
                var returned = guest.Sum(stake => stake.Value * returns[stake.Key.Gate] / 10_000);
                if (_money.ContainsKey(guest.Key))
                {
                    _money[guest.Key] += returned;
                }

                results.Add(new TaiXiuLiveGuestResult(guest.Key, guest.Sum(stake => stake.Value), returned));
            }

            return results;
        }
    }

    /// <summary>Our round was refunded: each guest gets back what it put down. Once a round.</summary>
    public void Refund(long roundId)
    {
        lock (_gate)
        {
            if (_roundId != roundId || _endedRound == roundId)
            {
                return;
            }

            _endedRound = roundId;
            foreach (var ((playerId, _), stake) in _stakes)
            {
                if (_money.ContainsKey(playerId))
                {
                    _money[playerId] += stake;
                }
            }
        }
    }

    /// <summary>The four gates' totals, ours plus the guests': what 1950 and 1957 show (§14).</summary>
    public static IReadOnlyList<TaiXiuLiveGateTotal> Merged(IReadOnlyList<TaiXiuLiveGateTotal> players, IReadOnlyDictionary<short, (long Amount, int Players)> guests)
    {
        ArgumentNullException.ThrowIfNull(players);
        ArgumentNullException.ThrowIfNull(guests);
        return
        [
            .. players.Select(total => TaiXiuLiveWire.GateOf(total.Eid) is { } gate && guests.TryGetValue(gate, out var shown)
                ? total with { Amount = total.Amount + shown.Amount, Players = total.Players + shown.Players }
                : total),
        ];
    }
}

/// <summary>Tài Xỉu Live's virtual table as the core's close asks it (live-core-4, HUONG-DAN-VIET-GAME-LIVE.md §2.11): <see cref="TaiXiuLiveVirtualTable.AtClose"/>.</summary>
internal sealed class TaiXiuLiveShownStakes(TaiXiuLiveVirtualTable table) : ILiveShownStakes
{
    public short GameId => TaiXiuLiveRules.Gid;

    public IReadOnlyList<LiveShownStake>? AtClose(long sessionId) => table.AtClose(sessionId);
}
