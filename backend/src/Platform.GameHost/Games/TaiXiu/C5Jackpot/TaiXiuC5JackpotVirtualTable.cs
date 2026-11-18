using Games.TaiXiu.C5Jackpot;
using Platform.GameHost.Games.Bots;
using Platform.GameHost.Games.Live;
using Platform.GameHost.Games.Live.Shell;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games.Live.Money;

namespace Platform.GameHost.Games.TaiXiu.C5Jackpot;

/// <summary>One chip a guest is shown putting down: a gate, an amount, when after betting opened — never a bet, a row or a ledger entry.</summary>
internal readonly record struct TaiXiuC5JackpotGuestBet(long PlayerId, short Gate, long Amount, TimeSpan At);

/// <summary>A round of the virtual table: its guests' chips over its betting <paramref name="Window"/>.</summary>
internal sealed record TaiXiuC5JackpotVirtualRound(long SessionId, TimeSpan Window, IReadOnlyList<TaiXiuC5JackpotGuestBet> Bets)
{
    /// <summary>The guests' money on each gate and how many have put any down on each, <paramref name="elapsed"/> into the betting.</summary>
    public (IReadOnlyDictionary<short, long> Totals, IReadOnlyDictionary<short, int> Players) ShownAt(TimeSpan elapsed)
    {
        var totals = new Dictionary<short, long>();
        var players = new Dictionary<short, HashSet<long>>();
        foreach (var bet in Bets)
        {
            if (bet.At <= elapsed)
            {
                totals[bet.Gate] = totals.GetValueOrDefault(bet.Gate) + bet.Amount;
                if (!players.TryGetValue(bet.Gate, out var on))
                {
                    players[bet.Gate] = on = [];
                }

                on.Add(bet.PlayerId);
            }
        }

        return (totals, players.ToDictionary(entry => entry.Key, entry => entry.Value.Count));
    }
}

/// <summary>
/// Draws a round of Tài Xỉu Jackpot's virtual table (docs/THIET-KE-TAI-XIU-JACKPOT.md §4.6; owner 2026-11-13 for the live pages: our players and the
/// lane's virtual bots, never the upstream's numbers). Pure: the same Dealer round and guests give the same round on every host — its draws are
/// seeded by the round's number (<see cref="Random"/>: no money depends on them). It takes the round's number and the names, never the dice. A guest
/// bets as people do at this table: Tài or Xỉu alone mostly, Chẵn or Lẻ alone or beside it now and then, one gate of each pair (Tài Xỉu Live's shape,
/// measured on Sunwin), with the page's chips (10K and up, r003/C5TXJP_Define.ts:73-84). Every chip is down by <see cref="LastShare"/> of the betting
/// time: none is ever shown after our close.
/// </summary>
internal static class TaiXiuC5JackpotVirtualPlan
{
    /// <summary>How many of a table's guests bet in a round, per cent.</summary>
    public const int BetChance = 90;

    /// <summary>The share of the betting time every chip is down by.</summary>
    public const double LastShare = 0.9;

    private const ulong BetSalt = 0x7327_C5A0_0000_0001UL;

    // What a bettor bets: a side alone most often, a parity alone or with a side seldom (Tài Xỉu Live's measure of Sunwin's room).
    private static readonly (Shape Shape, int Weight)[] Shapes = [(Shape.Side, 79), (Shape.Both, 10), (Shape.Parity, 11)];

    // The page's chips by how often a guest stakes them on Tài or Xỉu: a proposal — the upstream's room puts ~6–9 million on a side with ~50
    // bettors (capture of 2026-11-16), about 150 000 each.
    private static readonly (long Chip, int Weight)[] SideChips =
        [(10_000, 300), (50_000, 280), (100_000, 200), (500_000, 130), (1_000_000, 60), (2_000_000, 20), (5_000_000, 8), (10_000_000, 2)];

    // On Chẵn or Lẻ, smaller.
    private static readonly (long Chip, int Weight)[] ParityChips =
        [(10_000, 400), (50_000, 300), (100_000, 180), (500_000, 90), (1_000_000, 25), (2_000_000, 5)];

    // How many times the chip is clicked on a gate.
    private static readonly (int Clicks, int Weight)[] Clicks = [(1, 60), (2, 25), (3, 15)];

    private enum Shape
    {
        Side,
        Both,
        Parity,
    }

    /// <summary>The chips of Dealer round <paramref name="sessionId"/> over our betting <paramref name="window"/>, in the order they are put down.</summary>
    /// <param name="betChance">How often a guest bets: the bot settings' share when given (docs/THIET-KE-QUAN-LY-BOT.md §3.3), else <see cref="BetChance"/>.</param>
    public static TaiXiuC5JackpotVirtualRound ForRound(long sessionId, TimeSpan window, IReadOnlyList<TaiXiuC5JackpotGuest> guests, int betChance = BetChance)
    {
        ArgumentNullException.ThrowIfNull(guests);
        var bets = new List<TaiXiuC5JackpotGuestBet>();
        if (window <= TimeSpan.Zero)
        {
            return new TaiXiuC5JackpotVirtualRound(sessionId, window, bets);
        }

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
                bets.Add(Bet(guest.PlayerId, random.Next(2) == 0 ? TaiXiuC5JackpotGate.Tai : TaiXiuC5JackpotGate.Xiu, SideChips, window, random));
            }

            if (shape is Shape.Parity or Shape.Both)
            {
                bets.Add(Bet(guest.PlayerId, random.Next(2) == 0 ? TaiXiuC5JackpotGate.Even : TaiXiuC5JackpotGate.Odd, ParityChips, window, random));
            }
        }

        return new TaiXiuC5JackpotVirtualRound(sessionId, window, [.. bets.OrderBy(bet => bet.At).ThenBy(bet => bet.PlayerId).ThenBy(bet => bet.Gate)]);
    }

    // Later rather than earlier, as people do.
    private static TaiXiuC5JackpotGuestBet Bet(long playerId, TaiXiuC5JackpotGate gate, (long Chip, int Weight)[] chips, TimeSpan window, Random random) =>
        new(playerId, (short)gate, Pick(chips, random) * Pick(Clicks, random), TimeSpan.FromTicks((long)(window.Ticks * LastShare * Math.Pow(random.NextDouble(), 0.6))));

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
/// A round of ours as this host drew it: its plan, the guests it was drawn for (the names the chat and a pop's shares go by), and whether this host
/// could say who stood at the table then (<see cref="TaiXiuC5JackpotCrowd.Knows"/>): a plan drawn before it could shows nobody, and is "not known"
/// to a pop rather than "nobody there".
/// </summary>
internal sealed record TaiXiuC5JackpotDrawnRound(TaiXiuC5JackpotVirtualRound Plan, IReadOnlyList<TaiXiuC5JackpotGuest> Guests, bool Known);

/// <summary>
/// Tài Xỉu Jackpot's virtual table on this host: the plan of each of our rounds, drawn once and shared by every page (§4.6) — drawn as the round opens
/// on every host, whether a page is open or not (<see cref="TaiXiuC5JackpotGuestFollower"/>), since the host holding the lease may have none. Off ⇒
/// nothing. Display only — no bet, no row, no ledger entry, no wallet —, and what the core asks, as a round closes, of the guests it showed
/// (<see cref="ILiveShownStakes"/>): a Sunwin pop on the round is shared among our players and them by stake (owner 2026-11-18: as 305/306).
/// </summary>
internal sealed class TaiXiuC5JackpotVirtualTable(TaiXiuC5JackpotCrowd crowd, IBotKnobs? knobs = null) : ILiveShownStakes
{
    /// <summary>How many rounds' plans the table remembers: the one taking bets, the one closing, one telling its result, one more.</summary>
    public const int PlansKept = 4;

    private readonly Lock _lock = new();
    private readonly Dictionary<long, TaiXiuC5JackpotDrawnRound> _drawn = [];
    private readonly Queue<long> _order = new();

    public short GameId => TaiXiuC5JackpotRules.Gid;

    /// <summary>
    /// The core, inside its close's transaction: the guests' stakes this table showed on the Dealer's round <paramref name="sessionId"/> — all its
    /// chips, every one down before our close (<see cref="TaiXiuC5JackpotVirtualPlan.LastShare"/>) — one line a guest and gate. None when the table
    /// is off, or the round was drawn while the bot settings hid the game's bots (it showed nobody: our players share the pop). Null when this host
    /// drew no plan for the round, or drew it before it knew who stood at the table: a pop of the round then pays nothing rather than on a guess
    /// (the owner's Q-J6). Memory only, under a short lock.
    /// </summary>
    public IReadOnlyList<LiveShownStake>? AtClose(long sessionId)
    {
        if (!crowd.Enabled)
        {
            return [];
        }

        lock (_lock)
        {
            return _drawn.Values.FirstOrDefault(drawn => drawn.Plan.SessionId == sessionId) is { Known: true } shown ? StakesOf(shown) : null;
        }
    }

    /// <summary>A drawn round's chips, one line a guest and gate, named as shown (pure).</summary>
    internal static IReadOnlyList<LiveShownStake> StakesOf(TaiXiuC5JackpotDrawnRound drawn)
    {
        ArgumentNullException.ThrowIfNull(drawn);
        var names = drawn.Guests.ToDictionary(guest => guest.PlayerId, guest => guest.DisplayName);
        return [.. drawn.Plan.Bets.GroupBy(bet => (bet.PlayerId, bet.Gate))
            .OrderBy(chips => chips.Key.PlayerId)
            .ThenBy(chips => chips.Key.Gate)
            .Select(chips => new LiveShownStake(chips.Key.PlayerId, names[chips.Key.PlayerId], chips.Key.Gate, chips.Sum(bet => bet.Amount)))];
    }

    /// <summary>The guests' money and players on each gate of <paramref name="round"/> as shown at <paramref name="now"/>; none while off.</summary>
    public (IReadOnlyDictionary<short, long> Totals, IReadOnlyDictionary<short, int> Players) ShownAt(LiveBetRoundRecord round, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(round);
        if (PlanOf(round) is not { } plan)
        {
            return (new Dictionary<short, long>(), new Dictionary<short, int>());
        }

        return plan.ShownAt(round.Status == LiveBetRoundStatus.Open ? now - round.OpensAt : plan.Window);
    }

    /// <summary>The plan of <paramref name="round"/>, the one every page is shown and the guests' chat speaks of; none while off.</summary>
    public TaiXiuC5JackpotVirtualRound? PlanOf(LiveBetRoundRecord round) => DrawnOf(round)?.Plan;

    /// <summary>The guests <paramref name="round"/> was drawn for: who may speak of its chips; none while off.</summary>
    public IReadOnlyList<TaiXiuC5JackpotGuest> GuestsOf(LiveBetRoundRecord round) => DrawnOf(round)?.Guests ?? [];

    /// <summary>
    /// <paramref name="round"/> as this host drew it, drawn now if it has not been: once a round, never again — not at the close either. The bot settings
    /// as it is drawn (docs/THIET-KE-QUAN-LY-BOT.md §3.3): drawn while they hide the game's bots it has no guest — still a plan, so the close knows the
    /// table showed none — and its guests bet as often as they say. Drawn outside the lock (the crowd's names are many), kept under it: the first kept wins.
    /// </summary>
    internal TaiXiuC5JackpotDrawnRound? DrawnOf(LiveBetRoundRecord round)
    {
        ArgumentNullException.ThrowIfNull(round);
        if (!crowd.Enabled)
        {
            return null;
        }

        lock (_lock)
        {
            if (_drawn.TryGetValue(round.Id, out var kept))
            {
                return kept;
            }
        }

        var drawn = Draw(round);
        lock (_lock)
        {
            if (_drawn.TryGetValue(round.Id, out var kept))
            {
                return kept;
            }

            _drawn[round.Id] = drawn;
            _order.Enqueue(round.Id);
            while (_order.Count > PlansKept)
            {
                _drawn.Remove(_order.Dequeue());
            }

            return drawn;
        }
    }

    private TaiXiuC5JackpotDrawnRound Draw(LiveBetRoundRecord round)
    {
        var settings = knobs?.Now(TaiXiuC5JackpotRules.Gid);
        var shown = LiveBotKnobs.Shown(settings);
        var known = !shown || crowd.Knows;
        IReadOnlyList<TaiXiuC5JackpotGuest> guests = shown && known ? crowd.GuestsAt(round.OpensAt) : [];
        var plan = TaiXiuC5JackpotVirtualPlan.ForRound(
            round.SessionId,
            round.ClosesAt - round.OpensAt,
            guests,
            LiveBotKnobs.BetPercent(settings, TaiXiuC5JackpotVirtualPlan.BetChance));
        return new TaiXiuC5JackpotDrawnRound(plan, guests, known);
    }
}

/// <summary>
/// Draws each of our rounds of Tài Xỉu Jackpot's virtual table as it opens, on every host (§4.6): the core asks the host holding the game's lease what
/// its table showed as the round closes (<see cref="ILiveShownStakes"/>), and that host may have no page open — a plan drawn only when a page or the
/// chat asks would leave a pop of the round unpaid. Every half a second, the table's own sweep (<see cref="LiveTables.Sweep"/>), from the table as
/// this host reads it: no I/O of its own. Off with the virtual table.
/// </summary>
internal sealed partial class TaiXiuC5JackpotGuestFollower(
    TaiXiuC5JackpotCrowd crowd,
    ILiveBetDesk desk,
    TaiXiuC5JackpotVirtualTable table,
    TimeProvider time,
    ILogger<TaiXiuC5JackpotGuestFollower> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!crowd.Enabled)
        {
            return;
        }

        var failures = new LogThrottle(time, TimeSpan.FromMinutes(1));
        using var timer = new PeriodicTimer(LiveTables.Sweep, time);
        while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false))
        {
            try
            {
                Follow();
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

    /// <summary>One look at the table: our round taking bets is drawn, if it has not been.</summary>
    internal void Follow()
    {
        if (desk.TableOf(TaiXiuC5JackpotRules.Gid)?.Table.Round is { Status: LiveBetRoundStatus.Open } round)
        {
            table.DrawnOf(round);
        }
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Tài Xỉu Jackpot: the virtual table could not draw our round; a pop of it pays nobody ({HeldBack} more failures held back)")]
    private static partial void FollowFailed(ILogger logger, Exception exception, long heldBack);
}
