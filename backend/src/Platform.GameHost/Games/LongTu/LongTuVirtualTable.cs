using Games.LongTu;
using Platform.Core.Identity;
using Platform.GameHost.Games.Bots;
using Platform.GameHost.Games.Live;
using Platform.Infrastructure.Bots;
using Platform.Infrastructure.Games.Crowd;
using Platform.Infrastructure.Games.LongTu;
using Platform.Protocol.LongTu;

namespace Platform.GameHost.Games.LongTu;

/// <summary>
/// One entry a guest is shown putting down: a cell (<see cref="CellIndex"/>), an amount, and when after the round opened - never a bet, a
/// row or a ledger entry.
/// </summary>
internal readonly record struct LongTuGuestBet(long PlayerId, int Cell, long Amount, TimeSpan At);

/// <summary>A round of Long Tu's virtual table: its guests' entries over its betting <paramref name="Window"/>, in the order they go down.</summary>
internal sealed record LongTuVirtualRound(long RoundId, TimeSpan Window, IReadOnlyList<LongTuGuestBet> Bets)
{
    /// <summary>The guests' money on each of the six cells, <paramref name="elapsed"/> into the round.</summary>
    public long[] ShownAt(TimeSpan elapsed)
    {
        var cells = new long[Cells.Count];
        foreach (var bet in Bets)
        {
            if (bet.At > elapsed)
            {
                break;
            }

            cells[bet.Cell] = checked(cells[bet.Cell] + bet.Amount);
        }

        return cells;
    }

    /// <summary>Every entry of the round: what it shows once betting stopped.</summary>
    public long[] All => ShownAt(TimeSpan.MaxValue);
}

/// <summary>
/// What a guest seems to hold (15016 shows every player's gold; contract §6.7): a number made from its id - it has no wallet. Most hold
/// under a million, a few over a billion; it drifts from round to round by at most a tenth, in whole thousands as chips do, and is the same
/// on every host. Pure; no money depends on it. A copy of Bat Mon's (BatMonGuestPurse), with Long Tu's own salts.
/// </summary>
internal static class LongTuGuestPurse
{
    public const long Least = 200_000;

    /// <summary>The richest hold <see cref="Least"/> x 10^this.</summary>
    private const double Decades = 4;

    /// <summary>How the gold is spread: the higher, the fewer rich.</summary>
    private const double Skew = 3;

    private const double Drift = 0.1;

    /// <summary>The drift turns once in so many rounds, about twenty minutes at a minute a round.</summary>
    private const int DriftRounds = 20;

    private const ulong WealthSalt = 0x0612_90D5_0000_0001UL;
    private const ulong DriftSalt = 0x0612_90D5_0000_0002UL;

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

    // -1 to 1, one a guest and turn.
    private static double Swing(long playerId, long turn) =>
        (2 * Unit(BotPresence.Mix(BotPresence.Mix((ulong)turn ^ DriftSalt) ^ (ulong)playerId))) - 1;

    private static double Unit(ulong value) => (value >> 11) * (1.0 / (1UL << 53));
}

/// <summary>
/// Draws a round of Long Tu's virtual table (contract §8.4). Pure: the same round, quotes and guests give the same entries on every host -
/// its draws are seeded by the round's id and the guest (no money depends on them). It takes the round's id, its betting time, its six
/// published quotes and the names - never the cards dealt, the result nor anyone's bet.
/// <para>
/// 🔴 Long Tu's cells open one betting turn at a time, and a cell the round priced out of its range takes no bet at all (quote
/// <see cref="Odds.Closed"/>, the client's <c>eid -1</c>; contract §2). A guest therefore bets in the turn it joins, on a cell that turn
/// quoted, and never after that turn's end: an entry shown on a shut cell would be money the table could not take.
/// </para>
/// A guest bets in one to three turns, one cell each, leaning to the side the round made the favourite (the shorter quote) more often than
/// to the other, with the table's own chips (LTC:177, 500..10M) sized to what it seems to hold, never over a cell's limit.
/// </summary>
internal static class LongTuVirtualPlan
{
    /// <summary>How many of the table's guests bet in a round, per cent, without bot settings (their <c>bet_percent</c> otherwise).</summary>
    public const int BetChance = 80;

    /// <summary>The share of a turn every entry of it is down by: none is ever shown after its turn stopped taking bets.</summary>
    public const double LastShare = 0.82;

    /// <summary>The table's chips (T595/LongTuController.ts:177).</summary>
    public static readonly IReadOnlyList<long> Chips =
        [500, 1_000, 5_000, 10_000, 50_000, 100_000, 500_000, 1_000_000, 5_000_000, 10_000_000];

    private const ulong BetSalt = 0x0612_BE75_0000_0001UL;
    private const ulong LikingSalt = 0x0612_BE75_0000_0003UL;

    // A stake is this share of what the guest seems to hold, drawn evenly on a log scale: small ones as often as large ones.
    private const double LeastStakeShare = 0.0006;
    private const double MostStakeShare = 0.008;

    // How often a guest goes to the side it likes rather than to the round's favourite, per cent.
    private const int LikingChance = 34;

    private static readonly (int Turns, int Weight)[] TurnsABet = [(1, 52), (2, 31), (3, 17)];

    // How many times the chip is clicked for one entry.
    private static readonly (int Clicks, int Weight)[] Clicks = [(1, 58), (2, 26), (3, 16)];

    /// <summary>
    /// The entries of round <paramref name="roundId"/> over its betting <paramref name="window"/>, in the order they are put down.
    /// </summary>
    /// <param name="quotes">The round's six quotes, a turn each: a side quoted <see cref="Odds.Closed"/> takes nothing.</param>
    /// <param name="betChance">How often a guest bets, per cent: the bot settings' share when given, else <see cref="BetChance"/>.</param>
    public static LongTuVirtualRound ForRound(
        long roundId, TimeSpan window, IReadOnlyList<TurnOdds> quotes, IReadOnlyList<LongTuGuest> guests, int betChance = BetChance)
    {
        ArgumentNullException.ThrowIfNull(quotes);
        ArgumentNullException.ThrowIfNull(guests);
        var bets = new List<LongTuGuestBet>();
        if (window <= TimeSpan.Zero || quotes.Count < RoundRules.Turns)
        {
            return new LongTuVirtualRound(roundId, window, bets);
        }

        var span = window / RoundRules.Turns;
        foreach (var guest in guests)
        {
            var random = new Random(Seed(roundId, guest.PlayerId));
            if (random.Next(100) >= betChance)
            {
                continue;
            }

            var wealth = LongTuGuestPurse.Wealth(guest.PlayerId);
            var liked = BotPresence.Mix((ulong)guest.PlayerId ^ LikingSalt) % 2 == 0 ? BetSide.Blue : BetSide.Red;
            foreach (var turn in TurnsOf(random))
            {
                if (SideOf(quotes[turn], liked, random) is not { } side)
                {
                    continue;
                }

                var share = LeastStakeShare * Math.Pow(MostStakeShare / LeastStakeShare, random.NextDouble());
                var amount = Math.Min(ChipFor(wealth * share) * Pick(Clicks, random), BetAdmission.MostPerCell);
                var at = (span * turn) + TimeSpan.FromTicks((long)(span.Ticks * LastShare * Math.Pow(random.NextDouble(), 0.7)));
                bets.Add(new LongTuGuestBet(guest.PlayerId, CellIndex.Of(turn, side), amount, at));
            }
        }

        return new LongTuVirtualRound(roundId, window, [.. bets.OrderBy(bet => bet.At).ThenBy(bet => bet.PlayerId).ThenBy(bet => bet.Cell)]);
    }

    /// <summary>Which turns a guest puts money down in, the earliest first: one to three of the three, drawn without repeats.</summary>
    private static IEnumerable<int> TurnsOf(Random random)
    {
        var turns = new HashSet<int>();
        var wanted = Pick(TurnsABet, random);
        while (turns.Count < wanted)
        {
            turns.Add(random.Next(RoundRules.Turns));
        }

        return turns.Order();
    }

    /// <summary>
    /// Which side the guest puts the turn's money on: the one it likes, or the turn's favourite (the shorter quote) - and whichever is
    /// drawn, never a side the turn does not take bets on. Null when the turn quoted neither.
    /// </summary>
    private static BetSide? SideOf(TurnOdds quote, BetSide liked, Random random)
    {
        var blue = quote.Of(BetSide.Blue) > Odds.Closed;
        var red = quote.Of(BetSide.Red) > Odds.Closed;
        if (!blue && !red)
        {
            return null;
        }

        if (!blue || !red)
        {
            return blue ? BetSide.Blue : BetSide.Red;
        }

        var favourite = quote.Of(BetSide.Blue) <= quote.Of(BetSide.Red) ? BetSide.Blue : BetSide.Red;
        return random.Next(100) < LikingChance ? liked : favourite;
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
internal sealed class LongTuDrawnRound(LongTuVirtualRound plan, IReadOnlyList<LongTuGuest> guests, IReadOnlyList<TurnOdds> quotes)
{
    private readonly ILookup<long, LongTuGuestBet> _bets = plan.Bets.ToLookup(bet => bet.PlayerId);
    private readonly Dictionary<long, string> _names = guests.ToDictionary(guest => guest.PlayerId, guest => guest.DisplayName);

    public LongTuVirtualRound Plan => plan;

    public IReadOnlyList<LongTuGuest> Guests => guests;

    /// <summary>The name a guest of the round is shown under.</summary>
    public string NameOf(long playerId) => _names[playerId];

    /// <summary>What the guest puts down in the round, in order; nothing for one that sits it out.</summary>
    public IEnumerable<LongTuGuestBet> BetsOf(long playerId) => _bets[playerId];

    /// <summary>What the guest's entries come back as, its stakes included: the game's own rule (<see cref="Paytable.ReturnOf"/>).</summary>
    public long ReturnOf(long playerId, RoundOutcome outcome) => _bets[playerId].Sum(bet =>
    {
        var (turn, side) = CellIndex.At(bet.Cell);
        return Paytable.ReturnOf(side, bet.Amount, quotes[turn].Of(side), outcome);
    });
}

/// <summary>
/// Long Tu's virtual table on this host (contract §8.4): the crowd's names CrowdNames gives game 612 shown betting - display only: no bet,
/// no row, no ledger entry, no wallet. A round's plan is drawn once on this host and is the same on every host
/// (<see cref="LongTuVirtualPlan"/>). Its entries are told with the round's own bets wherever the cells' totals are (15000, 15007), its
/// guests counted (<c>tTU</c>) and listed (15016) beside the players watching. Nothing the levers weigh: a set result and auto-lose read
/// real bets alone, and the game has no jackpot to share. Off ⇒ nothing.
/// </summary>
internal sealed class LongTuVirtualTable(LongTuCrowd crowd)
{
    /// <summary>How many rounds' plans the table keeps: the one played, and the ones just gone.</summary>
    public const int PlansKept = 4;

    /// <summary>
    /// How many guests ride in the lists the table sends (<c>tPs</c> of 15000, 15007 and 15020, and 15016): the scene seats the four
    /// richest of whoever it is sent (LongTu.fire, GbTablePlayerJoinRoomManager's four chairs) and its list shows the rest, so a hundred
    /// more names would be bytes a second nobody reads. How many are AT the table is <c>tTU</c>, which counts them all.
    /// </summary>
    public const int SeatsShown = 20;

    /// <summary>The guests are still counted this long after a round's end: the next one opens within it, or the game is closed.</summary>
    public static readonly TimeSpan LeftAfter = TimeSpan.FromSeconds(10);

    private readonly Lock _lock = new();
    private readonly Dictionary<long, LongTuDrawnRound> _drawn = [];
    private readonly Queue<long> _order = new();

    public bool Enabled => crowd.Enabled;

    /// <summary>
    /// The guests' money on each cell of <paramref name="round"/> as the table shows it at <paramref name="now"/>, the database's clock:
    /// six zeroes while the table is off or the round is none of its own.
    /// </summary>
    public long[] ShownAt(LongTuRoundRecord round, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(round);
        return DrawnOf(round) is not { } drawn ? new long[Cells.Count]
            : round.Status == LongTuRoundStatus.Open ? drawn.Plan.ShownAt(now - round.OpensAt) : drawn.Plan.All;
    }

    /// <summary>
    /// The guests at the table while <paramref name="round"/> is its newest: those it was drawn for, until the next one - none before the
    /// game's first round, nor once a round ended and no other followed (the game closed by its switch).
    /// </summary>
    public IReadOnlyList<LongTuGuest> GuestsAt(LongTuRoundRecord? round, DateTimeOffset now) =>
        round is not null && (round.IsLive || now < round.EndsAt + LeftAfter) && DrawnOf(round) is { } drawn ? drawn.Guests : [];

    /// <summary>
    /// The guests as the players' list shows them (15016): what each seems to hold, less what it has put down in the round, with what came
    /// back once the round is settled.
    /// </summary>
    public IReadOnlyList<LongTuSeat> SeatsAt(LongTuRoundRecord? round, DateTimeOffset now)
    {
        var guests = GuestsAt(round, now);
        if (guests.Count == 0 || DrawnOf(round!) is not { } drawn)
        {
            return [];
        }

        var elapsed = round!.Status == LongTuRoundStatus.Open ? now - round.OpensAt : TimeSpan.MaxValue;
        return [.. guests.Select(guest =>
        {
            var gold = LongTuGuestPurse.GoldOf(guest.PlayerId, round.Counter)
                - drawn.BetsOf(guest.PlayerId).Where(bet => bet.At <= elapsed).Sum(bet => bet.Amount);
            if (round is { Status: LongTuRoundStatus.Settled, Reveal: { } reveal })
            {
                gold += drawn.ReturnOf(guest.PlayerId, reveal.Result);
            }

            return new LongTuSeat(guest.PlayerId, guest.DisplayName, Math.Max(0, gold), AvatarNames.IdFor(guest.PlayerId, avatarId: null));
        })];
    }

    /// <summary>
    /// What a guest holds on each cell of <paramref name="round"/> at <paramref name="now"/>, for the rows the table shows beside the real
    /// players' (<c>ps</c>, contract §6.3): the guests that have put something down, each with its six cells.
    /// </summary>
    public IReadOnlyDictionary<long, IReadOnlyList<long>> HoldingsAt(LongTuRoundRecord? round, DateTimeOffset now)
    {
        var held = new Dictionary<long, IReadOnlyList<long>>();
        if (round is null || GuestsAt(round, now).Count == 0 || DrawnOf(round) is not { } drawn)
        {
            return held;
        }

        var elapsed = round.Status == LongTuRoundStatus.Open ? now - round.OpensAt : TimeSpan.MaxValue;
        foreach (var bet in drawn.Plan.Bets)
        {
            if (bet.At > elapsed)
            {
                break;
            }

            if (!held.TryGetValue(bet.PlayerId, out var cells))
            {
                cells = new long[Cells.Count];
                held[bet.PlayerId] = cells;
            }

            ((long[])cells)[bet.Cell] = checked(cells[bet.Cell] + bet.Amount);
        }

        return held;
    }

    /// <summary>
    /// What the table shows at <paramref name="now"/>, for the admin page (game.virtual_table_shown, V975): the guests at it, and by cell
    /// their money down so far with how many of them hold some. Null before the game's first round.
    /// </summary>
    public VirtualTableShown? ToldToAdmins(LongTuRoundRecord? round, DateTimeOffset now)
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

        var elapsed = round.Status == LongTuRoundStatus.Open ? now - round.OpensAt : TimeSpan.MaxValue;
        return new VirtualTableShown(round.Id, guests, [.. drawn.Plan.Bets
            .Where(bet => bet.At <= elapsed)
            .GroupBy(bet => bet.Cell)
            .OrderBy(cell => cell.Key)
            .Select(cell => new VirtualGateShown(cell.Key, cell.Sum(bet => bet.Amount), cell.Select(bet => bet.PlayerId).Distinct().Count()))]);
    }

    /// <summary>
    /// The round as this host drew it, drawn now if it has not been: once a round - the first kept wins. Null while off, or while this host
    /// cannot say who stands at the table yet (<see cref="LongTuCrowd.Knows"/>): nothing is kept then, and the round is drawn once it can.
    /// Drawn outside the lock (the crowd's names are many), kept under it.
    /// </summary>
    public LongTuDrawnRound? DrawnOf(LongTuRoundRecord round)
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
        var drawn = new LongTuDrawnRound(
            LongTuVirtualPlan.ForRound(
                round.Id,
                round.SettlesAt - round.OpensAt,
                round.Quotes,
                guests,
                LiveBotKnobs.BetPercent(crowd.Knobs, LongTuVirtualPlan.BetChance)),
            guests,
            round.Quotes);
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
}
