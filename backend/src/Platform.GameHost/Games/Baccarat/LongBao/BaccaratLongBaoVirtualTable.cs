using Games.Baccarat.LongBao;
using Platform.GameHost.Games.Baccarat.Live;
using Platform.GameHost.Games.Bots;
using Platform.GameHost.Games.Live;
using Platform.Infrastructure.Games.Live.Money;

namespace Platform.GameHost.Games.Baccarat.LongBao;

/// <summary>One chip of a virtual guest: who, on which stored gate, how much, and when after our round's opening it shows.</summary>
internal readonly record struct BaccaratLongBaoGuestBet(long PlayerId, short Gate, long Amount, TimeSpan At);

/// <summary>The virtual table's plan of one round of ours: every chip its guests show, each at its moment of the betting window.</summary>
internal sealed record BaccaratLongBaoVirtualRound(long SessionId, TimeSpan Window, IReadOnlyList<BaccaratLongBaoGuestBet> Bets)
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
/// How a Baccarat Long Bảo guest bets (docs/THIET-KE-BACCARAT-LONG-BAO.md §7.1; the owner's Q10: the C5 standard, as 324's): the live capture
/// of table 77779 put a round's money a third on Banker, a sixth each on Player and the Banker's Long Bảo, a tenth on the Player's Long Bảo and
/// the rest on the tie and the pairs — so a guest picks ONE side (never both, as a player does), often backs it with that side's Long Bảo, and
/// now and then a tie or a pair; chips of the page (10K and up, r000/C5_BaccaratLiveLongBaoController.ts:220), small ones most; the money comes
/// in on 324's ramp, every chip before 90 % of our window. Pure: the same round and guest give the same chips.
/// </summary>
internal static class BaccaratLongBaoVirtualPlan
{
    /// <summary>The chips a guest puts down on a side or its Long Bảo, by how often: the page's own, the small ones most.</summary>
    public static IReadOnlyList<(long Amount, int Weight)> Chips => BaccaratLiveVirtualPlan.Chips;

    /// <summary>A guest of the round bets with this chance: 9 in 10, the C5 pages' standard (the owner's note of 2026-11-17).</summary>
    public const double BetChance = BaccaratLiveVirtualPlan.BetChance;

    /// <summary>How many chips a guest who bets puts down, by how often: more than 324's, the table having nine gates.</summary>
    public static readonly IReadOnlyList<(int Entries, int Weight)> EntriesARound = [(1, 40), (2, 30), (3, 18), (4, 8), (5, 4)];

    /// <summary>
    /// Of a guest's chips after the first that are not its side again: its side's Long Bảo most, then the tie and the pairs — weighed so the
    /// money lands as the capture's did (about half on the two sides, a quarter on the Long Bảo, the rest on the tie and the pairs).
    /// </summary>
    public static readonly IReadOnlyList<(BaccaratLongBaoGate Gate, int Weight)> Extras =
    [
        (BaccaratLongBaoGate.PlayerDragon, 41), // read as the guest's own side's Long Bảo
        (BaccaratLongBaoGate.Tie, 10),
        (BaccaratLongBaoGate.PlayerPair, 7),
        (BaccaratLongBaoGate.BankerPair, 6),
        (BaccaratLongBaoGate.EitherPair, 5),
        (BaccaratLongBaoGate.PerfectPair, 2),
    ];

    /// <summary>Of a guest's chips after the first, how many in a hundred go on its side again.</summary>
    public const int SideAgainPercent = 10;

    /// <summary>The share of our window the guests' chips come in: the last chip before 90 % of it, so none outlives our close.</summary>
    public const double LastShare = BaccaratLiveVirtualPlan.LastShare;

    private const ulong BetSalt = 0xBA0C_0A00_0000_0328UL;

    /// <param name="betChance">How often a guest bets: the bot settings' share when given (docs/THIET-KE-QUAN-LY-BOT.md §3.3), else <see cref="BetChance"/>.</param>
    public static BaccaratLongBaoVirtualRound ForRound(long sessionId, TimeSpan window, IReadOnlyList<BaccaratLongBaoGuest> guests, double betChance = BetChance)
    {
        ArgumentNullException.ThrowIfNull(guests);
        var bets = new List<BaccaratLongBaoGuestBet>();
        if (window <= TimeSpan.Zero)
        {
            return new BaccaratLongBaoVirtualRound(sessionId, window, bets);
        }

        foreach (var guest in guests)
        {
            var random = new Random(Seed(sessionId, guest.PlayerId));
            if (random.NextDouble() >= betChance)
            {
                continue;
            }

            // Banker twice as often as Player, as the capture's money was (its commission notwithstanding).
            var banker = random.Next(3) < 2;
            var side = banker ? BaccaratLongBaoGate.Banker : BaccaratLongBaoGate.Player;
            var dragon = banker ? BaccaratLongBaoGate.BankerDragon : BaccaratLongBaoGate.PlayerDragon;
            var entries = Pick(EntriesARound, random);
            for (var i = 0; i < entries; i++)
            {
                var gate = i == 0 || random.Next(100) < SideAgainPercent ? side : Pick(Extras, random);
                gate = gate == BaccaratLongBaoGate.PlayerDragon ? dragon : gate;
                var at = TimeSpan.FromTicks((long)(window.Ticks * LastShare * BaccaratLiveVirtualPlan.TimeOf(random.NextDouble())));
                var chip = Pick(Chips, random);
                bets.Add(new BaccaratLongBaoGuestBet(guest.PlayerId, BaccaratLongBaoGates.Stored(gate), chip, at));
            }
        }

        return new BaccaratLongBaoVirtualRound(sessionId, window, bets);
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
/// Baccarat Long Bảo's virtual table (docs/THIET-KE-BACCARAT-LONG-BAO.md §7.1; the owner's D6): the crowd's names standing at the page, their
/// chips added to its totals and count — display only: no seat, no row, no money. The plan of our round is made once, when first asked.
/// </summary>
internal sealed class BaccaratLongBaoVirtualTable(BaccaratLongBaoCrowd crowd, IBotKnobs? knobs = null)
{
    private readonly Lock _lock = new();
    private long _roundId = -1;
    private BaccaratLongBaoVirtualRound? _round;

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

    /// <summary>The plan of our round; null while off.</summary>
    public BaccaratLongBaoVirtualRound? PlanOf(LiveBetRoundRecord round)
    {
        ArgumentNullException.ThrowIfNull(round);
        // Nothing while the bot settings hide the game's bots; its guests bet as often as they say when the round is drawn.
        var settings = knobs?.Now(BaccaratLongBaoRules.Id);
        if (!crowd.Enabled || !LiveBotKnobs.Shown(settings))
        {
            return null;
        }

        lock (_lock)
        {
            if (_roundId != round.Id || _round is null)
            {
                _round = BaccaratLongBaoVirtualPlan.ForRound(
                    round.SessionId,
                    round.ClosesAt - round.OpensAt,
                    crowd.GuestsAt(round.OpensAt),
                    LiveBotKnobs.BetChance(settings, BaccaratLongBaoVirtualPlan.BetChance));
                _roundId = round.Id;
            }

            return _round;
        }
    }
}
