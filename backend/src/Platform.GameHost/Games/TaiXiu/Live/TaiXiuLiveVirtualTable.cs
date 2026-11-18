using Games.TaiXiu.Live;
using Platform.GameHost.Games.Bots;
using Platform.GameHost.Games.Live;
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
/// (<see cref="BettingShare"/>), and a guest holds at most one gate of each pair, as a player must. The table shows every bet planned — a guest has
/// no purse — so a round's plan, drawn again, is what it showed (the session statistics, 1965).
/// </summary>
/// <remarks>
/// The numbers follow Sunwin's own table, measured on 347 hours of its frames (owner, 2026-11-13: "đông hơn Sunwin"): of the room, about 80 % on Tài or Xỉu
/// and 19 % on Chẵn or Lẻ each round; about 550,000 a bettor on a side (a gate's median 46 million with 84 bettors) and 185,000 on a parity (3.7 million
/// with 20).
/// </remarks>
internal static class TaiXiuLiveVirtualPlan
{
    /// <summary>How many of a table's guests bet in a round, per cent.</summary>
    public const int BetChance = 90;

    /// <summary>The bets come in the first part of our betting time: nobody's last click is shown after the close.</summary>
    public const double BettingShare = 0.9;

    private const ulong BetSalt = 0x7305_7000_0000_0001UL;

    // What a bettor bets: Tài or Xỉu alone most often, Chẵn or Lẻ alone or with a side seldom (Sunwin: 80 % of the room on a side, 19 % on a parity).
    private static readonly (Shape Shape, int Weight)[] Shapes = [(Shape.Side, 79), (Shape.Both, 10), (Shape.Parity, 11)];

    // The client's chips (TaiXiuLiveStreamController.ts:253) by how often a guest stakes them on Tài or Xỉu: a gate's median about 49 million with 84
    // bettors (Sunwin's 46 million), the big chips rarely.
    private static readonly (long Chip, int Weight)[] SideChips =
    [
        (1_000, 60), (5_000, 110), (10_000, 160), (50_000, 190), (100_000, 190), (500_000, 150), (1_000_000, 85), (5_000_000, 22), (10_000_000, 6),
        (20_000_000, 2),
    ];

    // On Chẵn or Lẻ, smaller: a gate's median about 3.8 million with 20 bettors (Sunwin's 3.7 million).
    private static readonly (long Chip, int Weight)[] ParityChips =
    [
        (1_000, 90), (5_000, 150), (10_000, 200), (50_000, 230), (100_000, 180), (500_000, 100), (1_000_000, 40), (5_000_000, 7), (10_000_000, 1),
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
    /// <param name="betChance">How many guests bet, per cent: the bot settings' when given (docs/THIET-KE-QUAN-LY-BOT.md §3.3), else <see cref="BetChance"/>.</param>
    public static IReadOnlyList<TaiXiuLiveVirtualBet> ForRound(long sessionId, TimeSpan betting, IReadOnlyList<TaiXiuLiveGuestName> guests, int betChance = BetChance)
    {
        ArgumentNullException.ThrowIfNull(guests);
        var window = Math.Max(0, betting.TotalMilliseconds * BettingShare);
        var bets = new List<TaiXiuLiveVirtualBet>();
        foreach (var guest in guests)
        {
            var random = new Random(Seed(sessionId, guest.PlayerId));
            if (random.Next(100) >= betChance)
            {
                continue;
            }

            var shape = Pick(Shapes, random);
            if (shape is Shape.Side or Shape.Both)
            {
                bets.Add(Bet(guest.PlayerId, random.Next(2) == 0 ? (short)TaiXiuLiveGate.Tai : (short)TaiXiuLiveGate.Xiu, SideChips, window, random));
            }

            if (shape is Shape.Parity or Shape.Both)
            {
                bets.Add(Bet(guest.PlayerId, random.Next(2) == 0 ? (short)TaiXiuLiveGate.Even : (short)TaiXiuLiveGate.Odd, ParityChips, window, random));
            }
        }

        return [.. bets.OrderBy(bet => bet.PlacedMs).ThenBy(bet => bet.PlayerId).ThenBy(bet => bet.Gate)];
    }

    // Later rather than earlier, as people do.
    private static TaiXiuLiveVirtualBet Bet(long playerId, short gate, (long Chip, int Weight)[] chips, double window, Random random) =>
        new(playerId, gate, Pick(chips, random) * Pick(Clicks, random), (long)(Math.Pow(random.NextDouble(), 0.6) * window));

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
/// way: what a guest does is shown, never written — no bet, no row, no ledger entry, no wallet, no purse: it shows every bet of the plan. 🔴 Nothing it
/// shows before the result depends on the result: it is told how long our round has been open, and its bets are the plan's, all put down before our
/// close; it learns the dice only once the result is told (<see cref="Finish"/>).
/// </summary>
internal sealed class TaiXiuLiveVirtualTable(TaiXiuLiveCrowd crowd, IBotKnobs? knobs = null)
{
    private static readonly TaiXiuLiveRules Rules = new();

    private readonly Lock _gate = new();
    private readonly Dictionary<long, TaiXiuLiveGuestName> _present = [];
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

    /// <summary>Our round <paramref name="roundId"/> opens with these <paramref name="guests"/> at the table. Again for the same round, nothing.</summary>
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
            _present.Clear();
            foreach (var guest in guests)
            {
                _present.TryAdd(guest.PlayerId, guest);
            }

            // The bot settings as the round opens (docs/THIET-KE-QUAN-LY-BOT.md §3.3): no chip in a round that opens while they hide the game's
            // bots, and its guests bet as often as they say. Decided once a round: what the table shows by the close stays whole (AtClose).
            var settings = knobs?.Now(TaiXiuLiveNarrator.GameId);
            _plan = Enabled && LiveBotKnobs.Shown(settings)
                ? TaiXiuLiveVirtualPlan.ForRound(sessionId, betting, guests, LiveBotKnobs.BetPercent(settings, TaiXiuLiveVirtualPlan.BetChance))
                : [];
            _lastPlannedMs = _plan.Count == 0 ? 0 : _plan[^1].PlacedMs;
        }
    }

    /// <summary>What came due by now, once: the bets of our round open for <paramref name="openMs"/>.</summary>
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

    /// <summary>Our round is settled and its result told: what the dice pay each guest's gates, at the game's odds (its chat's mood). Once a round.</summary>
    public IReadOnlyList<TaiXiuLiveGuestResult> Finish(long roundId, string resultRaw)
    {
        lock (_gate)
        {
            if (_roundId != roundId || _endedRound == roundId || Rules.Returns(resultRaw) is not { } returns)
            {
                return [];
            }

            _endedRound = roundId;
            return
            [
                .. _stakes.GroupBy(stake => stake.Key.PlayerId)
                    .Select(guest => new TaiXiuLiveGuestResult(
                        guest.Key, guest.Sum(stake => stake.Value), guest.Sum(stake => stake.Value * returns[stake.Key.Gate] / 10_000))),
            ];
        }
    }

    /// <summary>Our round was refunded: it ends with no result to tell its guests (no "won", no "lost"). Once a round.</summary>
    public void Refund(long roundId)
    {
        lock (_gate)
        {
            if (_roundId == roundId)
            {
                _endedRound = roundId;
            }
        }
    }

    /// <summary>
    /// What the table showed its guests putting down in our round on Dealer round <paramref name="sessionId"/>, opened at <paramref name="opens"/>
    /// for <paramref name="betting"/> with these <paramref name="guests"/> (the crowd at that opening): the plan drawn again, each bet at its time —
    /// the table shows every bet planned. None while the table is off.
    /// </summary>
    public IReadOnlyList<(TaiXiuLiveGuestName Guest, short Gate, long Stake, DateTimeOffset At)> ShownIn(
        long sessionId, DateTimeOffset opens, TimeSpan betting, IReadOnlyList<TaiXiuLiveGuestName> guests)
    {
        ArgumentNullException.ThrowIfNull(guests);
        if (!Enabled || guests.Count == 0)
        {
            return [];
        }

        var named = guests.ToDictionary(guest => guest.PlayerId);
        return
        [
            .. TaiXiuLiveVirtualPlan.ForRound(sessionId, betting, guests)
                .Select(bet => (named[bet.PlayerId], bet.Gate, bet.Stake, opens.AddMilliseconds(bet.PlacedMs))),
        ];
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
