using Games.Baccarat;
using Platform.GameHost.Games.Bots;
using Platform.GameHost.Games.Live;
using Platform.GameHost.Games.Live.Shell;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games.Live.Money;

namespace Platform.GameHost.Games.Baccarat.Live;

/// <summary>One chip of a virtual guest: who, on which stored gate, how much, and when after our round's opening it shows.</summary>
internal readonly record struct BaccaratLiveGuestBet(long PlayerId, short Gate, long Amount, TimeSpan At);

/// <summary>The virtual table's plan of one round of ours: every chip its guests show, each at its moment of the betting window.</summary>
internal sealed record BaccaratLiveVirtualRound(long SessionId, TimeSpan Window, IReadOnlyList<BaccaratLiveGuestBet> Bets)
{
    /// <summary>What the guests have shown <paramref name="elapsed"/> after the opening: each gate's money, and how many of them.</summary>
    public (IReadOnlyDictionary<short, long> Totals, int Players) ShownAt(TimeSpan elapsed)
    {
        var totals = new Dictionary<short, long>();
        var players = new HashSet<long>();
        foreach (var bet in Bets)
        {
            if (bet.At <= elapsed)
            {
                totals[bet.Gate] = totals.GetValueOrDefault(bet.Gate) + bet.Amount;
                players.Add(bet.PlayerId);
            }
        }

        return (totals, players.Count);
    }
}

/// <summary>
/// How a Baccarat Live guest bets (docs/THIET-KE-BACCARAT-LIVE.md §7; the owner's Q6: as 323's, his to tune): the live capture of table 77778
/// put about 44 % of a round's money on each of Banker and Player, 5 % on the tie and 3 % on each pair — so a guest picks ONE side (never both,
/// as a player does) and now and then a tie or a pair; chips of the page (10K and up, r000/C5_BaccaratLiveController.ts:236), small ones
/// most; the money comes in as 323's ramp, every chip before 90 % of our window. Pure: the same round and guest give the same chips.
/// </summary>
internal static class BaccaratLiveVirtualPlan
{
    /// <summary>The chips a guest puts down, by how often: the page's own, the small ones most.</summary>
    public static readonly IReadOnlyList<(long Amount, int Weight)> Chips =
        [(10_000, 520), (20_000, 160), (50_000, 160), (100_000, 90), (200_000, 30), (500_000, 25), (1_000_000, 10), (5_000_000, 5)];

    /// <summary>A guest of the round bets with this chance: 9 in 10, as Xóc Đĩa Live's, Sicbo Live's and the C5 pages' standard (the owner's
    /// note of 2026-11-17: the page's count is of those who put chips down).</summary>
    public const double BetChance = 0.9;

    /// <summary>How many chips a guest who bets puts down, by how often.</summary>
    public static readonly IReadOnlyList<(int Entries, int Weight)> EntriesARound = [(1, 55), (2, 28), (3, 12), (4, 5)];

    /// <summary>Of a guest's chips after the first, how often each goes on the tie, a pair, or its side again.</summary>
    public static readonly IReadOnlyList<(Gate Gate, int Weight)> Extras = [(Gate.Tie, 12), (Gate.PlayerPair, 8), (Gate.BankerPair, 8)];

    /// <summary>The share of our window the guests' chips come in: the last chip before 90 % of it, so none outlives our close.</summary>
    public const double LastShare = 0.9;

    private const ulong BetSalt = 0xBA0C_0A00_0000_0324UL;

    // The money's ramp over the window (323's, BauCuaLiveShape): early chips few, most of it in the middle.
    private static readonly (double Time, double Share)[] RampPoints = [(0, 0), (0.1, 0.09), (0.25, 0.20), (0.5, 0.36), (0.8, 0.65), (0.9, 0.82), (1, 1)];

    /// <param name="betChance">How often a guest bets: the bot settings' share when given (docs/THIET-KE-QUAN-LY-BOT.md §3.3), else <see cref="BetChance"/>.</param>
    public static BaccaratLiveVirtualRound ForRound(long sessionId, TimeSpan window, IReadOnlyList<BaccaratLiveGuest> guests, double betChance = BetChance)
    {
        ArgumentNullException.ThrowIfNull(guests);
        var bets = new List<BaccaratLiveGuestBet>();
        if (window <= TimeSpan.Zero)
        {
            return new BaccaratLiveVirtualRound(sessionId, window, bets);
        }

        foreach (var guest in guests)
        {
            var random = new Random(Seed(sessionId, guest.PlayerId));
            if (random.NextDouble() >= betChance)
            {
                continue;
            }

            // Banker a little more often than Player, as the capture's money was (its commission notwithstanding).
            var side = random.Next(100) < 51 ? Gate.Banker : Gate.Player;
            var entries = Pick(EntriesARound, random);
            for (var i = 0; i < entries; i++)
            {
                var gate = i == 0 || random.Next(100) < 55 ? side : Pick(Extras, random);
                var at = TimeSpan.FromTicks((long)(window.Ticks * LastShare * TimeOf(random.NextDouble())));
                var chip = gate is Gate.Banker or Gate.Player ? Pick(Chips, random) : Chips[random.Next(3)].Amount;
                bets.Add(new BaccaratLiveGuestBet(guest.PlayerId, (short)gate, chip, at));
            }
        }

        return new BaccaratLiveVirtualRound(sessionId, window, bets);
    }

    /// <summary>The moment (a share of the window) a share of the round's money is in by.</summary>
    public static double TimeOf(double moneyShare)
    {
        var share = Math.Clamp(moneyShare, 0, 1);
        for (var i = 1; i < RampPoints.Length; i++)
        {
            var (time, reached) = RampPoints[i];
            if (share <= reached)
            {
                var (timeBefore, reachedBefore) = RampPoints[i - 1];
                return timeBefore + ((time - timeBefore) * (share - reachedBefore) / (reached - reachedBefore));
            }
        }

        return 1;
    }

    private static int Seed(long sessionId, long playerId)
    {
        var x = unchecked(((ulong)sessionId * 0x9E37_79B9_7F4A_7C15UL) ^ ((ulong)playerId * 0xC2B2_AE3D_27D4_EB4FUL) ^ BetSalt);
        x ^= x >> 33;
        x = unchecked(x * 0xFF51_AFD7_ED55_8CCDUL);
        x ^= x >> 33;
        return unchecked((int)x);
    }

    private static T Pick<T>(IReadOnlyList<(T Value, int Weight)> weighted, Random random)
    {
        var roll = random.Next(weighted.Sum(entry => entry.Weight));
        foreach (var (value, weight) in weighted)
        {
            if (roll < weight)
            {
                return value;
            }

            roll -= weight;
        }

        return weighted[^1].Value;
    }
}

/// <summary>
/// Baccarat Live's virtual table (docs/THIET-KE-BACCARAT-LIVE.md §7; the owner's D6, as 305/306/323): the crowd's names standing at the page,
/// their chips added to its totals and count — display only: no seat, no row, no money. The plan of each round of ours is drawn once on this
/// host — as it opens, by <see cref="BaccaratLiveGuestFollower"/>, a page open or not — and kept <see cref="PlansKept"/> rounds. It is also what
/// the core asks, as a round closes, of the guests the table showed (<see cref="ILiveShownStakes"/>): a Sunwin pop on the round is shared
/// with them by stake (the owner, 2026-11-18: as 305/306).
/// </summary>
internal sealed class BaccaratLiveVirtualTable(BaccaratLiveCrowd crowd, IBotKnobs? knobs = null) : ILiveShownStakes
{
    /// <summary>How many rounds' plans the table remembers: the one taking bets, the one closing, one telling its result (306's).</summary>
    public const int PlansKept = 4;

    private readonly Lock _lock = new();
    private readonly Dictionary<long, Drawn> _plans = [];
    private readonly Queue<long> _drawn = new();

    public short GameId => global::Games.Baccarat.Live.BaccaratLiveRules.Id;

    /// <summary>
    /// The core, inside its close's transaction: the guests' stakes this table showed on the Dealer's round <paramref name="sessionId"/> — all
    /// its chips, every one down before our close (<see cref="BaccaratLiveVirtualPlan.LastShare"/>) — one line a guest and gate. None when the
    /// table is off, or the round was drawn while the bot settings hid the game's bots (it showed no guest: the players share the pop); null
    /// when this host drew no plan for the round (it restarted, it had not read the crowd yet): a pop of the round then pays nothing rather
    /// than on a guess. Memory only, under a short lock.
    /// </summary>
    public IReadOnlyList<LiveShownStake>? AtClose(long sessionId)
    {
        if (!crowd.Enabled)
        {
            return [];
        }

        lock (_lock)
        {
            return _plans.Values.FirstOrDefault(drawn => drawn.Plan.SessionId == sessionId) is { } shown ? StakesOf(shown.Plan, shown.Guests) : null;
        }
    }

    /// <summary>A plan's chips, one line a guest and gate, with the name the guest was drawn with (pure).</summary>
    internal static IReadOnlyList<LiveShownStake> StakesOf(BaccaratLiveVirtualRound plan, IReadOnlyList<BaccaratLiveGuest> guests)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(guests);
        var names = guests.ToDictionary(guest => guest.PlayerId, guest => guest.DisplayName);
        return [.. plan.Bets.GroupBy(bet => (bet.PlayerId, bet.Gate))
            .Select(chips => new LiveShownStake(chips.Key.PlayerId, names[chips.Key.PlayerId], chips.Key.Gate, chips.Sum(bet => bet.Amount)))];
    }

    /// <summary>The follower's second on this host: the plan of <paramref name="round"/> drawn while it takes bets, a page open or not.</summary>
    public void Follow(LiveBetRoundRecord? round)
    {
        if (round is { Status: LiveBetRoundStatus.Open })
        {
            PlanOf(round);
        }
    }

    /// <summary>What the guests show on our round at <paramref name="now"/>: all of it once the round is no longer open. None while off.</summary>
    public (IReadOnlyDictionary<short, long> Totals, int Players) ShownAt(LiveBetRoundRecord round, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(round);
        if (PlanOf(round) is not { } plan)
        {
            return (new Dictionary<short, long>(), 0);
        }

        return plan.ShownAt(round.Status == LiveBetRoundStatus.Open ? now - round.OpensAt : plan.Window);
    }

    /// <summary>
    /// The plan of our round, drawn once on this host; null while off, or while this host does not know the crowd yet (its names unread,
    /// the split's settings unknown) — a plan drawn then would show nobody where the other hosts show guests, and say so to the close.
    /// </summary>
    public BaccaratLiveVirtualRound? PlanOf(LiveBetRoundRecord round)
    {
        ArgumentNullException.ThrowIfNull(round);
        if (!crowd.Enabled)
        {
            return null;
        }

        lock (_lock)
        {
            if (_plans.TryGetValue(round.Id, out var known))
            {
                return known.Plan;
            }
        }

        if (!crowd.Ready)
        {
            return null;
        }

        // The bot settings as the round is drawn (docs/THIET-KE-QUAN-LY-BOT.md §3.3): a round drawn while they hide the game's bots has no
        // guest — still a plan, so the close knows the table showed none (AtClose) — and its guests bet as often as they say. Drawn outside
        // the lock (the crowd's split is the long part): the close's AtClose waits on it only for a lookup.
        var settings = knobs?.Now(GameId);
        IReadOnlyList<BaccaratLiveGuest> guests = LiveBotKnobs.Shown(settings) ? crowd.GuestsAt(round.OpensAt) : [];
        var drawn = new Drawn(
            BaccaratLiveVirtualPlan.ForRound(
                round.SessionId,
                round.ClosesAt - round.OpensAt,
                guests,
                LiveBotKnobs.BetChance(settings, BaccaratLiveVirtualPlan.BetChance)),
            guests);
        lock (_lock)
        {
            // Two callers drawing the same round at once: the first one kept stands, so every page and the close see one plan.
            if (_plans.TryAdd(round.Id, drawn))
            {
                _drawn.Enqueue(round.Id);
                while (_drawn.Count > PlansKept)
                {
                    _plans.Remove(_drawn.Dequeue());
                }

                return drawn.Plan;
            }

            return _plans[round.Id].Plan;
        }
    }

    /// <summary>A round's plan and the guests it was drawn with (their names, as shown).</summary>
    private sealed record Drawn(BaccaratLiveVirtualRound Plan, IReadOnlyList<BaccaratLiveGuest> Guests);
}

/// <summary>
/// Draws the plan of each round of ours on THIS host as it opens, a page open or not (docs/THIET-KE-BACCARAT-LIVE.md §7): the core asks the
/// host holding the game's lease what its table showed as the round closes (<see cref="ILiveShownStakes"/>), and that host need not have a
/// page — a plan drawn only when a page or the chat asks would leave a pop there paying nobody. Every second, memory only. Off with the table.
/// </summary>
internal sealed partial class BaccaratLiveGuestFollower(
    BaccaratLiveVirtualTable table,
    BaccaratLiveCrowd crowd,
    ILiveBetDesk desk,
    TimeProvider time,
    ILogger<BaccaratLiveGuestFollower> logger) : BackgroundService
{
    public static readonly TimeSpan Tick = TimeSpan.FromSeconds(1);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!crowd.Enabled)
        {
            return;
        }

        var failures = new LogThrottle(time, TimeSpan.FromMinutes(1));
        using var timer = new PeriodicTimer(Tick, time);
        while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false))
        {
            try
            {
                table.Follow(desk.TableOf(table.GameId)?.Table.Round);
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !stoppingToken.IsCancellationRequested)
            {
                if (failures.TryWrite(out var heldBack))
                {
                    FollowFailed(logger, ex, heldBack);
                }
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Baccarat Live's virtual table could not draw our round; a pop on it pays nobody ({HeldBack} more failures held back)")]
    private static partial void FollowFailed(ILogger logger, Exception exception, long heldBack);
}
