using System.Globalization;
using Games.Aviator;
using Platform.GameHost.Games.Bots;
using Platform.Infrastructure.Games.Aviator;
using Platform.Infrastructure.Games.Jackpot;
using Platform.Protocol.Aviator.SunPhung;

namespace Platform.GameHost.Games.Aviator.SunPhung;

/// <summary>A guest of the virtual table as it is shown: the money it has at the table now.</summary>
internal readonly record struct AviatorSunPhungGuest(long PlayerId, string DisplayName, long Money);

/// <summary>A guest's bet the bird carried past its target.</summary>
internal readonly record struct AviatorSunPhungGuestCashOut(long PlayerId, int Rate, long Won);

/// <summary>A guest's bet put down: what the chat may call.</summary>
internal readonly record struct AviatorSunPhungGuestBet(long PlayerId, int TargetRate);

/// <summary>What a guest's round came to, over what it staked.</summary>
internal readonly record struct AviatorSunPhungGuestResult(long PlayerId, long Net);

/// <summary>What the table did since it was last asked: the list's lines that changed, and the guests behind them.</summary>
internal sealed record AviatorSunPhungGuestNews(IReadOnlyList<AviatorSunPhungBetLine> Lines, IReadOnlyList<AviatorSunPhungGuestBet> Placed, IReadOnlyList<AviatorSunPhungGuestCashOut> CashedOut)
{
    public static AviatorSunPhungGuestNews None { get; } = new([], [], []);
}

/// <summary>
/// Aviator's virtual table (docs/THIET-KE-AVIATOR.md §14; the owner's Q5). The house banks every bet, so what a guest does is something a player can only see, never check: the
/// table shows it without writing it. No bet, no row, no ledger entry, no wallet. A guest's money is this host's alone, in memory while it stays.
/// </summary>
/// <remarks>
/// 🔴 It never reads a crash point and does not know the word: it is told how long the round has been open and how long the bird has flown, and only while the database says it
/// is flying. A guest whose target comes within <see cref="TellGrace"/> of the crash is simply a guest that did not make it, so nothing shown before the crash depends on where it
/// is: every line told is a function of the round's number, the names and the flight's clock.
/// </remarks>
/// <param name="options">What the game's rounds are played under: its curve says when the bird passes a guest's target.</param>
/// <param name="knobs">The game's bot settings in force: the share of guests that bet (docs/THIET-KE-QUAN-LY-BOT.md §3.3); none, the plan's.</param>
internal sealed class AviatorSunPhungVirtualTable(AviatorSunPhungCrowd crowd, [FromKeyedServices(AviatorSunPhungGame.GameId)] AviatorOptions options, IBotKnobs? knobs = null)
{
    /// <summary>
    /// A guest's cash-out is told this long after the bird passed its target: longer than the driver takes to commit a crash, so that the view that says the bird still flies this
    /// far past the target also says it flew past the target at all. No frame can then show a guest out above the crash point.
    /// </summary>
    public static readonly TimeSpan TellGrace = TimeSpan.FromMilliseconds(500);

    private readonly Lock _gate = new();
    private readonly Dictionary<long, AviatorBot> _present = [];
    private readonly Dictionary<long, long> _money = [];
    private readonly Dictionary<(long PlayerId, int Panel), Line> _lines = [];
    private readonly List<AviatorSunPhungVirtualBet> _waiting = [];
    private readonly HashSet<long> _bettors = [];
    private IReadOnlyList<AviatorSunPhungVirtualBet> _plan = [];
    private int _placed;
    private long _staked;
    private long _won;
    private long _roundId;
    private long _endedRound;

    // How long the round's betting lasts, and how far into the round the table has been told: what it showed by the take-off is whole
    // only once it was told the betting's end.
    private long _bettingMs;
    private long _advancedMs = -1;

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

    /// <summary>The guests at the table, the richest first: a page of 1106 goes by this order.</summary>
    public IReadOnlyList<AviatorSunPhungGuest> Guests
    {
        get
        {
            lock (_gate)
            {
                return
                [
                    .. _present.Values
                        .Select(guest => new AviatorSunPhungGuest(guest.PlayerId, guest.DisplayName, _money[guest.PlayerId]))
                        .OrderByDescending(guest => guest.Money)
                        .ThenBy(guest => guest.PlayerId),
                ];
            }
        }
    }

    /// <summary>What the guests add to the round's totals so far.</summary>
    public AviatorSunPhungTotals Totals
    {
        get
        {
            lock (_gate)
            {
                return new AviatorSunPhungTotals(_staked, _won, _bettors.Count);
            }
        }
    }

    /// <summary>The list's <paramref name="count"/> largest lines of the round so far.</summary>
    public IReadOnlyList<AviatorSunPhungBetLine> Lines(int count)
    {
        lock (_gate)
        {
            return [.. _lines.Values.OrderByDescending(line => line.Stake).ThenBy(line => line.Uid, StringComparer.Ordinal).Take(Math.Max(0, count)).Select(line => line.Wire)];
        }
    }

    /// <summary>A round opens with these <paramref name="guests"/>: those gone forget their money, those come bring theirs. Again with the same round, nothing.</summary>
    public void Begin(long roundId, long gn, TimeSpan betting, IReadOnlyList<AviatorBot> guests)
    {
        ArgumentNullException.ThrowIfNull(guests);
        lock (_gate)
        {
            if (_roundId == roundId)
            {
                return;
            }

            _roundId = roundId;
            _bettingMs = (long)betting.TotalMilliseconds;
            _advancedMs = -1;
            _placed = 0;
            _staked = 0;
            _won = 0;
            _lines.Clear();
            _waiting.Clear();
            _bettors.Clear();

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
                    _money[guest.PlayerId] = AviatorSunPhungVirtualPlan.InitialMoney(guest.PlayerId);
                }
            }

            _plan = Enabled ? AviatorSunPhungVirtualPlan.ForRound(gn, betting, guests, knobs?.Now(AviatorSunPhungGame.GameId)?.BetPercent ?? AviatorSunPhungVirtualPlan.BetChance) : [];
        }
    }

    /// <summary>
    /// What came due by now, once: the bets of a round open for <paramref name="openMs"/>, and, 🔴 only while the database says the bird flies, <paramref name="flownMs"/> of
    /// flight, the cash-outs of what they targeted. A bet its guest cannot afford is left out: the plan does not know the money.
    /// </summary>
    public AviatorSunPhungGuestNews Advance(long roundId, long openMs, long? flownMs)
    {
        lock (_gate)
        {
            if (_roundId != roundId || _endedRound == roundId)
            {
                return AviatorSunPhungGuestNews.None;
            }

            _advancedMs = Math.Max(_advancedMs, openMs);
            var changed = new List<Line>();
            var placed = new List<AviatorSunPhungGuestBet>();
            for (; _placed < _plan.Count && _plan[_placed].PlacedMs <= openMs; _placed++)
            {
                var bet = _plan[_placed];
                if (_money.GetValueOrDefault(bet.PlayerId) < bet.Stake)
                {
                    continue;
                }

                _money[bet.PlayerId] -= bet.Stake;
                _staked += bet.Stake;
                _bettors.Add(bet.PlayerId);
                _waiting.Add(bet);
                var line = new Line(Uid(bet.PlayerId), _present[bet.PlayerId].DisplayName, bet.Stake, bet.Panel, null, null);
                _lines[(bet.PlayerId, bet.Panel)] = line;
                changed.Add(line);
                placed.Add(new AviatorSunPhungGuestBet(bet.PlayerId, bet.TargetRate));
            }

            var cashed = new List<AviatorSunPhungGuestCashOut>();
            if (flownMs is { } flown)
            {
                foreach (var bet in _waiting.Where(bet => flown >= options.Version.Curve.MsOf(bet.TargetRate) + (long)TellGrace.TotalMilliseconds).OrderBy(bet => bet.TargetRate).ToList())
                {
                    _waiting.Remove(bet);
                    var won = Payout.Won(bet.Stake, bet.TargetRate, options.Version);
                    _money[bet.PlayerId] += won;
                    _won += won;
                    var line = _lines[(bet.PlayerId, bet.Panel)] with { Rate = bet.TargetRate, Won = won };
                    _lines[(bet.PlayerId, bet.Panel)] = line;
                    changed.Add(line);
                    cashed.Add(new AviatorSunPhungGuestCashOut(bet.PlayerId, bet.TargetRate, won));
                }
            }

            return changed.Count == 0 ? AviatorSunPhungGuestNews.None : new AviatorSunPhungGuestNews([.. changed.Select(line => line.Wire)], placed, cashed);
        }
    }

    /// <summary>
    /// What the table showed staked in round <paramref name="roundId"/> by its take-off, for the jackpot (docs/THIET-KE-AVIATOR.md §17): the
    /// guests' stakes, which add to the pool beside the players', and on the one gate every guest that bet, both panels together — a pop is
    /// shared to exactly those. 🔴 Null when the table cannot say: it has not begun the round, or was not told its betting's end (a narrator
    /// that fell behind) — a pop shared then would give the wallets the guests' part of real coins; the take-off decides no ask instead.
    /// </summary>
    public JackpotClose? ShownToTheClose(long roundId)
    {
        lock (_gate)
        {
            if (_roundId != roundId || _advancedMs < _bettingMs)
            {
                return null;
            }

            IReadOnlyList<JackpotStake> names =
            [
                .. _lines.GroupBy(line => line.Key.PlayerId)
                    .Select(guest => new JackpotStake(guest.Key, guest.First().Value.DisplayName, guest.Sum(line => line.Value.Stake)))
                    .Where(stake => stake.Amount > 0)
                    .OrderBy(stake => stake.PlayerId),
            ];
            return new JackpotClose(_staked, new Dictionary<int, IReadOnlyList<JackpotStake>> { [AviatorRoundStore.JackpotGate] = names });
        }
    }

    /// <summary>The round is over: what each guest that bet came to. Once a round; whatever had not left has lost.</summary>
    public IReadOnlyList<AviatorSunPhungGuestResult> Finish(long roundId) => FinishWith(roundId, jackpotRate: null).Results;

    /// <summary>
    /// The round popped the jackpot and crashed at <paramref name="crashRate"/>: whatever had not left wins there, as the client draws a
    /// player's own (docs/THIET-KE-AVIATOR.md §17, J6) — the list's lines that changed, and what each guest came to. Once a round.
    /// </summary>
    public (IReadOnlyList<AviatorSunPhungGuestResult> Results, IReadOnlyList<AviatorSunPhungBetLine> Lines) FinishPopped(long roundId, int crashRate) =>
        FinishWith(roundId, crashRate);

    private (IReadOnlyList<AviatorSunPhungGuestResult> Results, IReadOnlyList<AviatorSunPhungBetLine> Lines) FinishWith(long roundId, int? jackpotRate)
    {
        lock (_gate)
        {
            if (_roundId != roundId || _endedRound == roundId)
            {
                return ([], []);
            }

            _endedRound = roundId;
            var changed = new List<AviatorSunPhungBetLine>();
            if (jackpotRate is { } rate)
            {
                foreach (var bet in _waiting)
                {
                    var won = Payout.Won(bet.Stake, rate, options.Version);
                    _money[bet.PlayerId] = _money.GetValueOrDefault(bet.PlayerId) + won;
                    _won += won;
                    var line = _lines[(bet.PlayerId, bet.Panel)] with { Rate = rate, Won = won };
                    _lines[(bet.PlayerId, bet.Panel)] = line;
                    changed.Add(line.Wire);
                }
            }

            _waiting.Clear();
            IReadOnlyList<AviatorSunPhungGuestResult> results =
            [
                .. _lines.GroupBy(line => line.Key.PlayerId)
                    .Select(guest => new AviatorSunPhungGuestResult(guest.Key, guest.Sum(line => (line.Value.Won ?? 0) - line.Value.Stake))),
            ];
            return (results, changed);
        }
    }

    /// <summary>The round was refunded: each guest gets back what had not left. Once a round.</summary>
    public void Refund(long roundId)
    {
        lock (_gate)
        {
            if (_roundId != roundId || _endedRound == roundId)
            {
                return;
            }

            _endedRound = roundId;
            foreach (var bet in _waiting)
            {
                _money[bet.PlayerId] += bet.Stake;
            }

            _waiting.Clear();
        }
    }

    private static string Uid(long playerId) => playerId.ToString(CultureInfo.InvariantCulture);

    private readonly record struct Line(string Uid, string DisplayName, long Stake, int Panel, int? Rate, long? Won)
    {
        public AviatorSunPhungBetLine Wire => new(Uid, DisplayName, Stake, Panel, Rate, Won);
    }
}
