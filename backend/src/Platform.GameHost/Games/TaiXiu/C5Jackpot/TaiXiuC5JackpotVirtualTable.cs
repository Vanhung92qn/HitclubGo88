using Games.TaiXiu.C5Jackpot;
using Platform.GameHost.Games.Bots;
using Platform.GameHost.Games.Live;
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
/// Tài Xỉu Jackpot's virtual table on this host: the plan of our newest round, drawn once and shared by every page (§4.6). Off ⇒ nothing. Display
/// only: no bet, no row, no ledger entry, no wallet.
/// </summary>
internal sealed class TaiXiuC5JackpotVirtualTable(TaiXiuC5JackpotCrowd crowd, IBotKnobs? knobs = null)
{
    private readonly Lock _lock = new();
    private long _roundId = -1;
    private TaiXiuC5JackpotVirtualRound? _round;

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
    public TaiXiuC5JackpotVirtualRound? PlanOf(LiveBetRoundRecord round)
    {
        ArgumentNullException.ThrowIfNull(round);
        // Nothing while the bot settings hide the game's bots; its guests bet as often as they say when the round is drawn
        // (docs/THIET-KE-QUAN-LY-BOT.md §3.3).
        var settings = knobs?.Now(TaiXiuC5JackpotRules.Gid);
        if (!crowd.Enabled || !LiveBotKnobs.Shown(settings))
        {
            return null;
        }

        lock (_lock)
        {
            if (_roundId != round.Id || _round is null)
            {
                _round = TaiXiuC5JackpotVirtualPlan.ForRound(
                    round.SessionId,
                    round.ClosesAt - round.OpensAt,
                    crowd.GuestsAt(round.OpensAt),
                    LiveBotKnobs.BetPercent(settings, TaiXiuC5JackpotVirtualPlan.BetChance));
                _roundId = round.Id;
            }

            return _round;
        }
    }
}
