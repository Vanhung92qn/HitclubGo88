using Games.SunRong;
using Platform.GameHost.Games.Bots;
using Platform.Infrastructure.Games.Jackpot;
using Platform.Infrastructure.Games.SunRong;

namespace Platform.GameHost.Games.SunRong;

/// <summary>A guest of the virtual table as it is shown: the money it has at the table now.</summary>
internal readonly record struct SunRongGuest(long PlayerId, string DisplayName, long Money);

/// <summary>A guest's bet put down: what the chat may call.</summary>
internal readonly record struct SunRongGuestBet(long PlayerId, Gem Gem, long Stake);

/// <summary>What a guest's round came to: what it staked, and what came back on the colour the wheel stopped on.</summary>
internal readonly record struct SunRongGuestResult(long PlayerId, long Staked, long Returned)
{
    public long Net => Returned - Staked;
}

/// <summary>
/// Sun Rồng's virtual table (docs/THIET-KE-SUN-RONG.md §11; the owner's Q5), Aviator's way. The house banks every bet, so what a guest does is something a
/// player can only see, never check: the table shows it without writing it. No bet, no row, no ledger entry, no wallet. A guest's money is this host's
/// alone, in memory while it stays.
/// </summary>
/// <remarks>
/// 🔴 Nothing it shows before the result depends on the result: it is told how long the round has been open, and its bets are the plan's
/// (<see cref="SunRongVirtualPlan"/>, which never sees a turn), all put down before the close. It learns the colour only when the round is settled and
/// its result told (<see cref="Finish"/>), to pay the guests that bet it.
/// </remarks>
/// <param name="knobs">The game's bot settings in force: the share of guests that bet (docs/THIET-KE-QUAN-LY-BOT.md §3.3); none, the plan's.</param>
internal sealed class SunRongVirtualTable(SunRongCrowd crowd, IBotKnobs? knobs = null)
{
    private static readonly SunRongTableMoney NoMoney = new([], 0);

    private readonly Lock _gate = new();
    private readonly Dictionary<long, SunRongBot> _present = [];
    private readonly Dictionary<long, long> _money = [];
    private readonly Dictionary<(long PlayerId, Gem Gem), long> _stakes = [];
    private IReadOnlyList<SunRongVirtualBet> _plan = [];
    private int _placed;
    private long _roundId;
    private long _endedRound;

    // How far into the round the table has been told, and when its plan's last bet comes: what it showed by the close is whole only once it was told
    // that far — the close decides a jackpot ask over it (docs/THIET-KE-SUN-RONG.md §10).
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

    /// <summary>The guests at the table, the richest first: a page of 1968 goes by this order.</summary>
    public IReadOnlyList<SunRongGuest> Guests
    {
        get
        {
            lock (_gate)
            {
                return
                [
                    .. _present.Values
                        .Select(guest => new SunRongGuest(guest.PlayerId, guest.DisplayName, _money[guest.PlayerId]))
                        .OrderByDescending(guest => guest.Money)
                        .ThenBy(guest => guest.PlayerId),
                ];
            }
        }
    }

    /// <summary>What the guests have put on each colour of round <paramref name="roundId"/> so far, and how many of them bet; nothing for another round.</summary>
    public SunRongTableMoney MoneyOf(long roundId)
    {
        lock (_gate)
        {
            if (_roundId != roundId || _stakes.Count == 0)
            {
                return NoMoney;
            }

            return new SunRongTableMoney(
                [
                    .. _stakes.GroupBy(stake => stake.Key.Gem)
                        .OrderBy(gem => gem.Key)
                        .Select(gem => new SunRongGateTotal((int)gem.Key, gem.Sum(stake => stake.Value), gem.LongCount())),
                ],
                _stakes.Keys.Select(key => key.PlayerId).Distinct().LongCount());
        }
    }

    /// <summary>A round opens with these <paramref name="guests"/>: those gone forget their money, those come bring theirs. Again with the same round, nothing.</summary>
    public void Begin(long roundId, long gn, TimeSpan betting, IReadOnlyList<SunRongBot> guests)
    {
        ArgumentNullException.ThrowIfNull(guests);
        lock (_gate)
        {
            if (_roundId == roundId)
            {
                return;
            }

            _roundId = roundId;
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
                    _money[guest.PlayerId] = SunRongVirtualPlan.InitialMoney(guest.PlayerId);
                }
            }

            _plan = Enabled ? SunRongVirtualPlan.ForRound(gn, betting, guests, knobs?.Now(SunRongGame.GameId)?.BetPercent ?? SunRongVirtualPlan.BetChance) : [];
            _lastPlannedMs = _plan.Count == 0 ? 0 : _plan[^1].PlacedMs;
        }
    }

    /// <summary>What came due by now, once: the bets of a round open for <paramref name="openMs"/>. A bet its guest cannot afford is left out: the plan does not know the money.</summary>
    public IReadOnlyList<SunRongGuestBet> Advance(long roundId, long openMs)
    {
        lock (_gate)
        {
            if (_roundId != roundId || _endedRound == roundId)
            {
                return [];
            }

            _advancedMs = Math.Max(_advancedMs, openMs);
            var placed = new List<SunRongGuestBet>();
            for (; _placed < _plan.Count && _plan[_placed].PlacedMs <= openMs; _placed++)
            {
                var bet = _plan[_placed];
                if (_money.GetValueOrDefault(bet.PlayerId) < bet.Stake)
                {
                    continue;
                }

                _money[bet.PlayerId] -= bet.Stake;
                _stakes[(bet.PlayerId, bet.Gem)] = _stakes.GetValueOrDefault((bet.PlayerId, bet.Gem)) + bet.Stake;
                placed.Add(new SunRongGuestBet(bet.PlayerId, bet.Gem, bet.Stake));
            }

            return placed;
        }
    }

    /// <summary>
    /// What the table showed staked in round <paramref name="roundId"/> by its close, for the jackpot (docs/THIET-KE-SUN-RONG.md §10): the guests' stakes,
    /// which add to the pool beside the players', and on each colour the guests that bet it — a pop there is shared to exactly those. 🔴 Null when the table
    /// cannot say: it has not begun the round, or was not told as far as its plan's last bet (a narrator that fell behind) — a pop shared then would give
    /// the wallets the guests' part of real coins; the close decides no ask instead.
    /// </summary>
    public JackpotClose? ShownToTheClose(long roundId)
    {
        lock (_gate)
        {
            if (_roundId != roundId || _advancedMs < _lastPlannedMs)
            {
                return null;
            }

            var byGate = new Dictionary<int, IReadOnlyList<JackpotStake>>();
            foreach (var gem in _stakes.GroupBy(stake => stake.Key.Gem))
            {
                byGate[(int)gem.Key] =
                [
                    .. gem.Where(stake => stake.Value > 0)
                        .Select(stake => new JackpotStake(stake.Key.PlayerId, _present[stake.Key.PlayerId].DisplayName, stake.Value))
                        .OrderBy(stake => stake.PlayerId),
                ];
            }

            return new JackpotClose(_stakes.Values.Sum(), byGate);
        }
    }

    /// <summary>
    /// The round is settled and its result told: each guest that bet gets back what it put on <paramref name="stoppedOn"/>, at its odds — what each came to.
    /// Once a round.
    /// </summary>
    public IReadOnlyList<SunRongGuestResult> Finish(long roundId, Gem stoppedOn)
    {
        lock (_gate)
        {
            if (_roundId != roundId || _endedRound == roundId)
            {
                return [];
            }

            _endedRound = roundId;
            var results = new List<SunRongGuestResult>();
            foreach (var guest in _stakes.GroupBy(stake => stake.Key.PlayerId))
            {
                var returned = guest.Where(stake => stake.Key.Gem == stoppedOn).Sum(stake => stake.Value * Paytable.ReturnMultiple(stoppedOn));
                if (_money.ContainsKey(guest.Key))
                {
                    _money[guest.Key] += returned;
                }

                results.Add(new SunRongGuestResult(guest.Key, guest.Sum(stake => stake.Value), returned));
            }

            return results;
        }
    }

    /// <summary>The round was refunded: each guest gets back what it put down. Once a round.</summary>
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
}
