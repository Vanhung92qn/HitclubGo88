using Games.RussianRoulette;
using Platform.Core.Identity;
using Platform.GameHost.Games.Bots;
using Platform.GameHost.Games.Live;
using Platform.Infrastructure.Bots;
using Platform.Infrastructure.Games.Jackpot;
using Platform.Infrastructure.Games.RussianRoulette;
using Platform.Protocol.RussianRoulette;

namespace Platform.GameHost.Games.RussianRoulette;

/// <summary>
/// One stake a guest is shown putting down: a gate as the client numbers it (<see cref="Entries"/>: 10, 11, 1..6), an amount, and when after
/// betting opened — never a bet, a row or a ledger entry.
/// </summary>
internal readonly record struct RussianRouletteGuestBet(long PlayerId, int Gate, long Amount, TimeSpan At);

/// <summary>A round of Russian Roulette's virtual table: its guests' stakes over its betting <paramref name="Window"/>, in the order they go down.</summary>
internal sealed record RussianRouletteVirtualRound(long RoundId, TimeSpan Window, IReadOnlyList<RussianRouletteGuestBet> Bets)
{
    /// <summary>The guests' money on each of the eight gates, <paramref name="elapsed"/> into the betting, in <see cref="Entries.All"/>'s order.</summary>
    public long[] ShownAt(TimeSpan elapsed)
    {
        var gates = new long[Entries.All.Count];
        foreach (var bet in Bets)
        {
            if (bet.At > elapsed)
            {
                break;
            }

            var at = Entries.IndexOf(bet.Gate);
            gates[at] = checked(gates[at] + bet.Amount);
        }

        return gates;
    }

    /// <summary>Every stake of the round: what it shows once betting stopped (every one is down by <see cref="RussianRouletteVirtualPlan.LastShare"/> of it).</summary>
    public long[] All => ShownAt(TimeSpan.MaxValue);
}

/// <summary>
/// What a guest seems to hold (8016 shows every player's gold; docs/cong/go88/HOP-DONG-CO-QUAY-NGA.md §6.7): a number made from its id — it has
/// no wallet. Most hold under a million, a few over a billion; it drifts from round to round by at most a tenth, in whole thousands as chips do,
/// and is the same on every host. Pure; no money depends on it. Bát Môn's purse, copied, with this game's round length in its drift.
/// </summary>
internal static class RussianRouletteGuestPurse
{
    public const long Least = 200_000;

    /// <summary>The richest hold <see cref="Least"/> × 10^this.</summary>
    private const double Decades = 4;

    /// <summary>How the gold is spread: the higher, the fewer rich.</summary>
    private const double Skew = 3;

    private const double Drift = 0.1;

    /// <summary>The drift turns once in so many rounds — about twenty minutes at a round a minute (§4: 20 s of betting and a show of 28 to 48,5 s).</summary>
    private const int DriftRounds = 20;

    private const ulong WealthSalt = 0x0611_90D5_0000_0001UL;
    private const ulong DriftSalt = 0x0611_90D5_0000_0002UL;

    /// <summary>What the guest holds before it bets in the round numbered <paramref name="counter"/>.</summary>
    public static long GoldOf(long playerId, long counter)
    {
        var wealth = Wealth(playerId);
        var phase = (int)(BotPresence.Mix((ulong)playerId ^ DriftSalt) % DriftRounds);
        var at = counter + phase;
        var turn = Math.DivRem(at, DriftRounds, out var into);
        var from = Swing(playerId, turn);
        var share = into / (double)DriftRounds;
        var drifted = wealth * (1 + (Drift * (from + ((Swing(playerId, turn + 1) - from) * share))));
        return ((long)(drifted / 1_000) * 1_000) + (long)(BotPresence.Mix((ulong)playerId) % 1_000);
    }

    /// <summary>What the guest's stakes are sized by: its gold without the drift.</summary>
    public static double Wealth(long playerId) =>
        Least * Math.Pow(10, Decades * Math.Pow(Unit(BotPresence.Mix((ulong)playerId ^ WealthSalt)), Skew));

    // −1 to 1, one a guest and turn.
    private static double Swing(long playerId, long turn) =>
        (2 * Unit(BotPresence.Mix(BotPresence.Mix((ulong)turn ^ DriftSalt) ^ (ulong)playerId))) - 1;

    private static double Unit(ulong value) => (value >> 11) * (1.0 / (1UL << 53));
}

/// <summary>
/// Draws a round of Russian Roulette's virtual table (docs/cong/go88/HOP-DONG-CO-QUAY-NGA.md §8.5). Pure: the same round and guests give the same
/// stakes on every host — its draws are seeded by the round's id and the guest (<see cref="Random"/>: no money depends on them). It takes the
/// round's id, its betting time and the names — never the outcome drawn, the commitment nor anyone's bet. A guest bets one to three gates a
/// round, with the table's own chips (T661/RRConfig103.ts:18, 500…100M) sized to what it seems to hold
/// (<see cref="RussianRouletteGuestPurse"/>), never over a gate's limit; every stake is down by <see cref="LastShare"/> of the betting time.
/// <para>Where they go is not even: the two gunmen are the table's headline buttons at 1:2 and take most of the money, the six chambers at 1:6
/// the rest, the first and the last chamber a little more than the four between them (<see cref="Appetite"/>) — a round's own crowd leans one way
/// or the other on top of that.</para>
/// </summary>
internal static class RussianRouletteVirtualPlan
{
    /// <summary>How many of the table's guests bet in a round, per cent, without bot settings (their <c>bet_percent</c> otherwise).</summary>
    public const int BetChance = 80;

    /// <summary>The share of the betting time every stake is down by: none is ever shown after the close.</summary>
    public const double LastShare = 0.9;

    /// <summary>The table's chips (T661/RRConfig103.ts:18 <c>_LIST_BET_CHIP_VALUES</c>).</summary>
    public static readonly IReadOnlyList<long> Chips =
        [500, 1_000, 5_000, 10_000, 50_000, 100_000, 500_000, 1_000_000, 5_000_000, 10_000_000, 50_000_000, 100_000_000];

    /// <summary>
    /// How the guests' money divides over the eight gates before a round's own lean, in <see cref="Entries.All"/>'s order (green, red, chambers
    /// 1..6): the two gunmen three in five of it, the six chambers the rest — the first and the sixth a little more, as the ends of a row are
    /// picked more often than its middle. Weights, not shares — <see cref="CrowdOf"/> multiplies them.
    /// </summary>
    public static readonly IReadOnlyList<int> Appetite = [30, 30, 8, 6, 6, 6, 6, 8];

    private const ulong BetSalt = 0x0611_BE75_0000_0001UL;
    private const ulong RoundSalt = 0x0611_BE75_0000_0002UL;
    private const ulong LikingSalt = 0x0611_BE75_0000_0003UL;

    // A stake is this share of what the guest seems to hold, drawn evenly on a log scale: small ones as often as large ones.
    private const double LeastStakeShare = 0.0005;
    private const double MostStakeShare = 0.006;

    // How often a guest goes to the gate it likes rather than where the round's crowd goes, per cent.
    private const int LikingChance = 30;

    private static readonly (int Gates, int Weight)[] GatesABet = [(1, 55), (2, 30), (3, 15)];

    // How many times the chip is clicked for one gate.
    private static readonly (int Clicks, int Weight)[] Clicks = [(1, 60), (2, 25), (3, 15)];

    /// <summary>The stakes of round <paramref name="roundId"/> over its betting <paramref name="window"/>, in the order they are put down.</summary>
    /// <param name="betChance">How often a guest bets, per cent: the bot settings' share when given, else <see cref="BetChance"/>.</param>
    public static RussianRouletteVirtualRound ForRound(
        long roundId, TimeSpan window, IReadOnlyList<RussianRouletteGuest> guests, int betChance = BetChance)
    {
        ArgumentNullException.ThrowIfNull(guests);
        var bets = new List<RussianRouletteGuestBet>();
        if (window <= TimeSpan.Zero)
        {
            return new RussianRouletteVirtualRound(roundId, window, bets);
        }

        var crowd = CrowdOf(roundId);
        foreach (var guest in guests)
        {
            var random = new Random(Seed(roundId, guest.PlayerId));
            if (random.Next(100) >= betChance)
            {
                continue;
            }

            var wealth = RussianRouletteGuestPurse.Wealth(guest.PlayerId);
            var liked = LikedBy(guest.PlayerId);
            var chosen = new HashSet<int>();
            var gates = Pick(GatesABet, random);
            while (chosen.Count < gates)
            {
                chosen.Add(random.Next(100) < LikingChance ? liked : GateOf(crowd, random.NextDouble()));
                liked = GateOf(crowd, random.NextDouble());
            }

            foreach (var gate in chosen)
            {
                var share = LeastStakeShare * Math.Pow(MostStakeShare / LeastStakeShare, random.NextDouble());
                var amount = Math.Min(ChipFor(wealth * share) * Pick(Clicks, random), BetAdmission.MostPerGate);
                bets.Add(new RussianRouletteGuestBet(
                    guest.PlayerId, gate, amount, TimeSpan.FromTicks((long)(window.Ticks * LastShare * Math.Pow(random.NextDouble(), 0.7)))));
            }
        }

        return new RussianRouletteVirtualRound(
            roundId, window, [.. bets.OrderBy(bet => bet.At).ThenBy(bet => bet.PlayerId).ThenBy(bet => Entries.IndexOf(bet.Gate))]);
    }

    /// <summary>
    /// Where the round's crowd goes: each gate's share of it, summed up to 1 — the appetite above, leaned one way or the other by the round, so
    /// one night's red is not every night's.
    /// </summary>
    private static double[] CrowdOf(long roundId)
    {
        var random = new Random(Seed(roundId, (long)RoundSalt));
        var weights = Appetite.Select(appetite => appetite * (0.5 + (1.5 * random.NextDouble()))).ToArray();
        var all = weights.Sum();
        var upTo = 0.0;
        return [.. weights.Select(weight => upTo += weight / all)];
    }

    /// <summary>The gate a guest comes back to: drawn once from the appetite, so it is the same in every round.</summary>
    private static int LikedBy(long playerId)
    {
        var roll = (long)(BotPresence.Mix((ulong)playerId ^ LikingSalt) % (ulong)Appetite.Sum());
        for (var at = 0; at < Appetite.Count; at++)
        {
            if (roll < Appetite[at])
            {
                return Entries.All[at];
            }

            roll -= Appetite[at];
        }

        return Entries.All[^1];
    }

    private static int GateOf(double[] crowd, double roll)
    {
        var at = Array.FindIndex(crowd, upTo => roll < upTo);
        return at < 0 ? Entries.All[^1] : Entries.All[at];
    }

    private static long ChipFor(double stake) => Chips.LastOrDefault(chip => chip <= stake, Chips[0]);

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

    private static int Seed(long roundId, long playerId) =>
        (int)(BotPresence.Mix(BotPresence.Mix((ulong)roundId ^ BetSalt) ^ (ulong)playerId) & int.MaxValue);
}

/// <summary>A round of the virtual table as this host drew it: its plan, and the guests it was drawn for.</summary>
internal sealed class RussianRouletteDrawnRound(RussianRouletteVirtualRound plan, IReadOnlyList<RussianRouletteGuest> guests)
{
    private readonly ILookup<long, RussianRouletteGuestBet> _bets = plan.Bets.ToLookup(bet => bet.PlayerId);
    private readonly Dictionary<long, string> _names = guests.ToDictionary(guest => guest.PlayerId, guest => guest.DisplayName);

    public RussianRouletteVirtualRound Plan => plan;

    public IReadOnlyList<RussianRouletteGuest> Guests => guests;

    /// <summary>The name a guest of the round is shown under.</summary>
    public string NameOf(long playerId) => _names[playerId];

    /// <summary>What the guest puts down in the round, in order; nothing for one that sits it out.</summary>
    public IEnumerable<RussianRouletteGuestBet> BetsOf(long playerId) => _bets[playerId];

    /// <summary>What the guest's stakes come back as, its stakes included: the game's own paytable (<see cref="RoundRules.ReturnOf"/>).</summary>
    public long ReturnOf(long playerId, Outcome outcome) =>
        _bets[playerId].Sum(bet => RoundRules.ReturnOf(new PlacedBet(playerId, bet.Gate, bet.Amount), outcome));
}

/// <summary>
/// Russian Roulette's virtual table on this host (docs/cong/go88/HOP-DONG-CO-QUAY-NGA.md §8.5): the crowd's names CrowdNames gives game 611 shown
/// betting — display only: no bet, no row, no ledger entry, no wallet. A round's plan is drawn once on this host and is the same on every host
/// (<see cref="RussianRouletteVirtualPlan"/>). The game has no chair (§6.11), so its guests show in four places and no other: the gates' totals
/// and their bettors (<c>bs[].v</c>, <c>bs[].bc</c> of 8000, 8002 and 8007), the count at the table (<c>tTU</c>), the players 8016 lists, and
/// their chat. What it showed by the close goes into the jackpot's pool, and its names share a pop on their gate — shown, never paid
/// (docs/THIET-KE-HU.md model A). Nothing the levers weigh: a set result and auto-lose read real bets alone. Off ⇒ nothing. Bát Môn's table,
/// copied.
/// </summary>
internal sealed class RussianRouletteVirtualTable(RussianRouletteCrowd crowd)
{
    /// <summary>How many rounds' plans the table keeps: the one played, and the ones just before it.</summary>
    public const int PlansKept = 4;

    /// <summary>The guests are still counted this long after a round's end: the next one opens within it, or the game is closed.</summary>
    public static readonly TimeSpan LeftAfter = TimeSpan.FromSeconds(10);

    private readonly Lock _lock = new();
    private readonly Dictionary<long, RussianRouletteDrawnRound> _drawn = [];
    private readonly Queue<long> _order = new();

    public bool Enabled => crowd.Enabled;

    /// <summary>The guests' money on each gate of <paramref name="round"/> as the table shows it at <paramref name="now"/>, the database's clock.</summary>
    public long[] ShownAt(RussianRouletteRoundRecord round, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(round);
        return DrawnOf(round) is not { } drawn ? new long[Entries.All.Count]
            : round.Status == RussianRouletteRoundStatus.Open ? drawn.Plan.ShownAt(now - round.OpensAt) : drawn.Plan.All;
    }

    /// <summary>
    /// How many guests of <paramref name="round"/> have money on each gate at <paramref name="now"/>, and how many have money down at all: the
    /// table's own player counts, told beside the real ones (<see cref="RussianRouletteVirtualTableFigures.ReadTableAsync"/>). A guest on two
    /// gates is one player on each and one player betting.
    /// </summary>
    public (int[] OnGate, int Betting) BettorsAt(RussianRouletteRoundRecord round, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(round);
        var onGate = new int[Entries.All.Count];
        if (DrawnOf(round) is not { } drawn)
        {
            return (onGate, 0);
        }

        var elapsed = Elapsed(round, now);
        var down = drawn.Plan.Bets.Where(bet => bet.At <= elapsed).ToList();
        foreach (var gate in down.GroupBy(bet => bet.Gate))
        {
            onGate[Entries.IndexOf(gate.Key)] = gate.Select(bet => bet.PlayerId).Distinct().Count();
        }

        return (onGate, down.Select(bet => bet.PlayerId).Distinct().Count());
    }

    /// <summary>
    /// The guests at the table while <paramref name="round"/> is its newest: those it was drawn for, until the next one — none before the game's
    /// first round, nor once a round ended and no other followed (the game closed by its switch).
    /// </summary>
    public IReadOnlyList<RussianRouletteGuest> GuestsAt(RussianRouletteRoundRecord? round, DateTimeOffset now) =>
        round is not null && Standing(round, now) && DrawnOf(round) is { } drawn ? drawn.Guests : [];

    /// <summary>
    /// The guests as the players' list shows them (8016): what each seems to hold, less what it has put down in the round, with what came back
    /// once the round is paid.
    /// </summary>
    public IReadOnlyList<RussianRoulettePlayer> PlayersAt(RussianRouletteRoundRecord? round, DateTimeOffset now)
    {
        var guests = GuestsAt(round, now);
        if (guests.Count == 0 || DrawnOf(round!) is not { } drawn)
        {
            return [];
        }

        var elapsed = Elapsed(round!, now);
        return [.. guests.Select(guest =>
        {
            var gold = RussianRouletteGuestPurse.GoldOf(guest.PlayerId, round!.Counter)
                - drawn.BetsOf(guest.PlayerId).Where(bet => bet.At <= elapsed).Sum(bet => bet.Amount);
            if (round is { Status: RussianRouletteRoundStatus.Settled, Reveal: { Outcome: var outcome } })
            {
                gold += drawn.ReturnOf(guest.PlayerId, outcome);
            }

            return new RussianRoulettePlayer(guest.PlayerId, guest.DisplayName, Math.Max(0, gold), AvatarNames.IdFor(guest.PlayerId, avatarId: null));
        })];
    }

    /// <summary>
    /// What the table shows at <paramref name="now"/>, for the admin page (game.virtual_table_shown, V975): the guests at it, and by gate their
    /// money down so far with how many of them hold some. Null before the game's first round.
    /// </summary>
    public VirtualTableShown? ToldToAdmins(RussianRouletteRoundRecord? round, DateTimeOffset now)
    {
        if (round is null)
        {
            return null;
        }

        var guests = GuestsAt(round, now).Count;
        if (guests == 0 || DrawnOf(round) is not { } drawn)
        {
            return new VirtualTableShown(round.Id, 0, []);
        }

        var elapsed = Elapsed(round, now);
        return new VirtualTableShown(round.Id, guests, [.. drawn.Plan.Bets
            .Where(bet => bet.At <= elapsed)
            .GroupBy(bet => bet.Gate)
            .OrderBy(gate => Entries.IndexOf(gate.Key))
            .Select(gate => new VirtualGateShown(gate.Key, gate.Sum(bet => bet.Amount), gate.Select(bet => bet.PlayerId).Distinct().Count()))]);
    }

    /// <summary>
    /// What <paramref name="round"/> shows staked by its close — every stake of its plan, all of them down before it —, for the jackpot
    /// (docs/THIET-KE-HU.md model A): the table's whole stake into the pool, and on each gate the names shown betting it, with how much. Nothing
    /// while off, or with nobody at the table. 🔴 Null while this host cannot say who stands at it (<see cref="RussianRouletteCrowd.HasRead"/>,
    /// the first seconds of a host): a pop shared then would give the wallets the guests' part in real coins; the close decides no ask instead.
    /// </summary>
    public JackpotClose? ShownToTheClose(RussianRouletteRoundRecord round)
    {
        ArgumentNullException.ThrowIfNull(round);
        if (DrawnOf(round) is not { Plan.Bets.Count: > 0 } drawn)
        {
            return !crowd.Enabled || crowd.HasRead ? JackpotClose.Nothing : null;
        }

        return new JackpotClose(
            drawn.Plan.Bets.Sum(bet => bet.Amount),
            drawn.Plan.Bets
                .GroupBy(bet => bet.Gate)
                .ToDictionary(
                    gate => gate.Key,
                    gate => (IReadOnlyList<JackpotStake>)[.. gate.Select(bet => new JackpotStake(bet.PlayerId, drawn.NameOf(bet.PlayerId), bet.Amount))]));
    }

    /// <summary>
    /// The round as this host drew it, drawn now if it has not been: once a round — the first kept wins. Null while off, or while this host cannot
    /// say who stands at the table yet (<see cref="RussianRouletteCrowd.Knows"/>): nothing is kept then, and the round is drawn once it can. Drawn
    /// outside the lock (the crowd's names are many), kept under it.
    /// </summary>
    public RussianRouletteDrawnRound? DrawnOf(RussianRouletteRoundRecord round)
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

        if (!crowd.Knows)
        {
            return null;
        }

        var guests = crowd.GuestsAt(round.OpensAt);
        var drawn = new RussianRouletteDrawnRound(
            RussianRouletteVirtualPlan.ForRound(
                round.Id,
                round.ClosesAt - round.OpensAt,
                guests,
                LiveBotKnobs.BetPercent(crowd.Knobs, RussianRouletteVirtualPlan.BetChance)),
            guests);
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

    /// <summary>How far into the betting <paramref name="now"/> is; every stake is down once the round is no longer open.</summary>
    internal static TimeSpan Elapsed(RussianRouletteRoundRecord round, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(round);
        return round.Status == RussianRouletteRoundStatus.Open ? now - round.OpensAt : TimeSpan.MaxValue;
    }

    /// <summary>
    /// Whether the round's guests still stand there: while it is live, and while its show runs (<see cref="RussianRouletteRoundRecord.EndsAt"/>,
    /// written by the close) and a little after it — the next round opens within that.
    /// </summary>
    private static bool Standing(RussianRouletteRoundRecord round, DateTimeOffset now) =>
        round.IsLive || (round.EndsAt is { } ends && now < ends + LeftAfter);
}
