using System.Diagnostics.Metrics;
using System.Globalization;
using Platform.GameHost.Games.TaiXiu;

namespace Platform.GameHost.Games.Bots;

/// <summary>
/// The bot bets of the WHOLE host, every game's director together: at most <see cref="RateKey"/> a second (the owner's
/// number: 25), with a small burst. The contract a director keeps: before each bot bet it calls <see cref="TryTake"/> — a
/// synchronous, non-throwing yes or no — and on a no it SKIPS that bet. Never queued, never retried: a bot bet is
/// decoration, and a late one is worth nothing. Each answer is counted (<c>bots.bets</c>, by game and outcome).
/// <para>
/// Fair between games, by what each ASKS over the last <see cref="DemandWindow"/> (an exponentially decayed count): the
/// rate is shared max-min — a game asking less than an equal part of it is given all it asks (with
/// <see cref="Headroom"/>), and what it leaves is
/// shared the same way among the others; what nobody asks is shared equally, room for a game whose asks grow — and what a
/// game is given and does not use (past its own burst) may be taken by any game out of its own. So a busy game takes what
/// the others leave and never starves them: at 25 a second, a game asking 5 a second keeps its 5 beside one asking 200,
/// which gets the other 20. A game's first ask is answered (it has no share yet to have earned it by).
/// </para>
/// <para>
/// One budget a PROCESS. At a colour switch a game's lease moves from one host to the other — and two games' leases may
/// sit on two hosts for the minutes the switch takes — so the system may place up to twice the rate for that while. That
/// is accepted: the budget is there for the database's growth and the hosts' load over hours, and a few minutes at twice
/// a decoration's rate change neither; a budget shared across hosts would cost a round trip a bet.
/// </para>
/// </summary>
internal sealed class BotBetBudget
{
    /// <summary>The bot bets a second, for every game together (configuration).</summary>
    public const string RateKey = "Bots:BetsPerSecond";

    /// <summary>The owner's number.</summary>
    public const double DefaultRate = 25;

    /// <summary>
    /// The burst: a fifth of a second of the rate — five bets at 25 a second — and one bet at the least, a game; and as much
    /// again of what games were given and did not spend. After a quiet while, ten bets at once at the most.
    /// </summary>
    internal static readonly TimeSpan Burst = TimeSpan.FromMilliseconds(200);

    /// <summary>How far back a game's asks weigh in its share of the rate.</summary>
    internal static readonly TimeSpan DemandWindow = TimeSpan.FromSeconds(10);

    /// <summary>
    /// A game asking less than its equal part is given its recent asks times this: the count lags asks that grow, and a
    /// game given exactly what it asked, on average, would be refused whenever its asks came a little early.
    /// </summary>
    internal const double Headroom = 1.5;

    private readonly Lock _gate = new();
    private readonly Dictionary<long, Share> _games = [];
    private readonly TimeProvider _time;
    private readonly Counter<long> _bets;
    private long? _last;

    // Under _gate: what a game was given and did not hold — past its own burst — for any game out of its own: the rate is
    // spent whole, its headroom included. Its own burst at the most.
    private double _spare;

    public BotBetBudget(IConfiguration configuration, TimeProvider time, IMeterFactory meters)
        : this(RateOf(configuration), time, (meters ?? throw new ArgumentNullException(nameof(meters))).Create(TaiXiuMetrics.MeterName))
    {
    }

    internal BotBetBudget(double rate, TimeProvider time, Meter meter)
    {
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(meter);
        if (!(rate > 0) || rate > 10_000)
        {
            throw new InvalidOperationException($"{RateKey} must be a number of bets a second above 0 and at most 10000; got {rate}.");
        }

        Rate = rate;
        _time = time;
        _bets = meter.CreateCounter<long>("bots.bets", description: "Bot bets asked of the budget, by game and outcome: granted, or skipped (never queued)");
    }

    /// <summary>The bets a second this budget grants, every game together.</summary>
    public double Rate { get; }

    /// <summary>
    /// May a bot of <paramref name="gameId"/> bet now? True takes one bet of the budget; false: skip this bet. Synchronous,
    /// never throws, never waits.
    /// </summary>
    public bool TryTake(long gameId)
    {
        bool granted;
        lock (_gate)
        {
            var now = _time.GetTimestamp();
            if (_last is { } last)
            {
                Earn(_time.GetElapsedTime(last, now).TotalSeconds);
            }

            _last = now;
            if (!_games.TryGetValue(gameId, out var share))
            {
                // A game's first ask: answered — it has no share yet to have earned one by.
                share = new Share { Tokens = 1 };
                _games[gameId] = share;
            }

            share.Demand += 1;
            granted = share.Tokens >= 1 || _spare >= 1;
            if (granted)
            {
                // Its own first; what the others left, only when it has none.
                if (share.Tokens >= 1)
                {
                    share.Tokens -= 1;
                }
                else
                {
                    _spare -= 1;
                }

                share.Granted++;
            }
            else
            {
                share.Skipped++;
            }
        }

        _bets.Add(1, new KeyValuePair<string, object?>("game", gameId.ToString(CultureInfo.InvariantCulture)),
            new KeyValuePair<string, object?>("outcome", granted ? "granted" : "skipped"));
        return granted;
    }

    /// <summary>The bets of <paramref name="gameId"/> granted and skipped since the host started.</summary>
    internal (long Granted, long Skipped) Counts(long gameId)
    {
        lock (_gate)
        {
            return _games.TryGetValue(gameId, out var share) ? (share.Granted, share.Skipped) : (0, 0);
        }
    }

    /// <summary>Under _gate: <paramref name="seconds"/> of the rate, shared by recent asks; then the asks decay by as much.</summary>
    private void Earn(double seconds)
    {
        if (seconds <= 0)
        {
            return;
        }

        // Max-min by recent asks (a second's worth of each game's decayed count): the least asking first, each given what
        // it asks up to an equal part of what is left; then what is left over, equally — the rate is given out whole.
        var left = Rate;
        var waiting = _games.Count;
        foreach (var share in _games.Values.OrderBy(share => share.Demand))
        {
            share.Allotted = Math.Min(Headroom * share.Demand / DemandWindow.TotalSeconds, left / waiting);
            left -= share.Allotted;
            waiting--;
        }

        var decay = Math.Exp(-seconds / DemandWindow.TotalSeconds);
        foreach (var share in _games.Values)
        {
            var rate = share.Allotted + (left / _games.Count);
            var cap = Math.Max(1, rate * Burst.TotalSeconds);
            var tokens = share.Tokens + (rate * seconds);
            _spare += Math.Max(0, tokens - cap);
            share.Tokens = Math.Min(cap, tokens);
            share.Demand *= decay;
        }

        _spare = Math.Min(_spare, Math.Max(1, Rate * Burst.TotalSeconds));
    }

    private static double RateOf(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        var text = configuration[RateKey];
        if (string.IsNullOrWhiteSpace(text))
        {
            return DefaultRate;
        }

        return double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var rate)
            ? rate
            : throw new InvalidOperationException($"{RateKey} must be a number of bets a second; got '{text}'.");
    }

    private sealed class Share
    {
        public double Tokens;
        public double Demand;
        public double Allotted;
        public long Granted;
        public long Skipped;
    }
}
