using Platform.GameHost.Games.Bots;
using Platform.GameHost.Games.Live;
using Platform.Infrastructure.Games.Live.Money;

namespace Platform.GameHost.Games.Sicbo.Live;

/// <summary>One chip of a guest, on a gate, put down this long after our round opened. Display only.</summary>
internal readonly record struct SicboLiveGuestBet(long PlayerId, short Gate, long Amount, TimeSpan At);

/// <summary>A Dealer round's virtual chips: who puts down what, where and when — the same on every host.</summary>
internal sealed record SicboLiveVirtualRound(long SessionId, TimeSpan Window, IReadOnlyList<SicboLiveGuestBet> Bets)
{
    /// <summary>The money on each gate and the guests who bet, <paramref name="elapsed"/> after our round opened.</summary>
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
/// What the guests of Sicbo Live's virtual table put down in a round (docs/THIET-KE-SICBO-LIVE.md §4.4; the owner's Q7, 2026-11-17): pure, by
/// the Dealer round's number and the guest's id, so every host shows the same chips. The table's shape is the Dealer's own table as captured
/// on 2026-11-16 (game-live's read-only observer, 5 rounds): most of the money on Tài/Xỉu, then the totals, then Chẵn/Lẻ, a little on the
/// triples, hardly any on the doubles, combinations and faces; a guest never holds both sides of Tài–Xỉu or of Chẵn–Lẻ (the rules' own pairs).
/// The page's chips only (r000/C5SBL_GameController.ts:212). Not money: no row, no ledger.
/// </summary>
internal static class SicboLiveVirtualPlan
{
    /// <summary>How likely a guest at the table bets a round.</summary>
    public const double BetChance = 0.9;

    /// <summary>The chips a guest puts down, from the page's own (10K…10M) — so the table holds tens of millions a round, as the Dealer's does.</summary>
    public static readonly IReadOnlyList<(long Amount, int Weight)> Chips =
        [(10_000, 300), (20_000, 120), (50_000, 180), (100_000, 180), (200_000, 80), (500_000, 70), (1_000_000, 40), (5_000_000, 8), (10_000_000, 2)];

    /// <summary>How many chips a betting guest puts down a round.</summary>
    public static readonly IReadOnlyList<(int Entries, int Weight)> EntriesARound = [(1, 30), (2, 30), (3, 20), (4, 10), (5, 6), (6, 4)];

    /// <summary>The kinds of gate a chip goes on, per mille, by the captured table's money: Tài/Xỉu, totals, Chẵn/Lẻ, triples, any triple, doubles, combinations, faces.</summary>
    public static readonly IReadOnlyList<(GateGroup Group, int Weight)> Groups =
    [
        (GateGroup.TaiXiu, 380), (GateGroup.Total, 250), (GateGroup.ChanLe, 140), (GateGroup.Triple, 80),
        (GateGroup.AnyTriple, 60), (GateGroup.Double, 40), (GateGroup.Pair, 25), (GateGroup.Face, 25),
    ];

    /// <summary>Every chip is down by this share of the round's window: the last seconds stay quiet, as at a real table.</summary>
    public const double LastShare = 0.9;

    private const ulong BetSalt = 0x51CB_0A00_0000_0322UL;

    /// <summary>A kind of gate: the family's gates 1..52 grouped (Games.Sicbo.Gates).</summary>
    internal enum GateGroup
    {
        TaiXiu,
        ChanLe,
        Total,
        Triple,
        AnyTriple,
        Double,
        Pair,
        Face,
    }

    /// <summary>The round's chips: each guest at the table bets or not, a few chips each, spread over the window.</summary>
    /// <param name="betChance">How often a guest bets: the bot settings' share when given (docs/THIET-KE-QUAN-LY-BOT.md §3.3), else <see cref="BetChance"/>.</param>
    public static SicboLiveVirtualRound ForRound(long sessionId, TimeSpan window, IReadOnlyList<SicboLiveGuest> guests, double betChance = BetChance)
    {
        ArgumentNullException.ThrowIfNull(guests);
        var bets = new List<SicboLiveGuestBet>();
        if (window <= TimeSpan.Zero)
        {
            return new SicboLiveVirtualRound(sessionId, window, bets);
        }

        foreach (var guest in guests)
        {
            var random = new Random(Seed(sessionId, guest.PlayerId));
            if (random.NextDouble() >= betChance)
            {
                continue;
            }

            // One side of each of the rules' exclusive pairs, for all of this guest's chips this round.
            var tai = random.Next(2) == 0;
            var even = random.Next(2) == 0;
            var entries = Pick(EntriesARound, random);
            for (var i = 0; i < entries; i++)
            {
                var at = TimeSpan.FromTicks((long)(window.Ticks * LastShare * random.NextDouble()));
                bets.Add(new SicboLiveGuestBet(guest.PlayerId, GateOf(Pick(Groups, random), tai, even, random), Pick(Chips, random), at));
            }
        }

        return new SicboLiveVirtualRound(sessionId, window, bets);
    }

    // A gate of the group, in the family's numbering: 1 Chẵn, 2 Lẻ, 3 Tài, 4 Xỉu, 5–10 doubles, 11 any triple, 12–17 triples, 18–32 combinations,
    // 33–38 faces, 39–52 totals.
    private static short GateOf(GateGroup group, bool tai, bool even, Random random) => group switch
    {
        GateGroup.TaiXiu => tai ? (short)3 : (short)4,
        GateGroup.ChanLe => even ? (short)1 : (short)2,
        GateGroup.Double => (short)(5 + random.Next(6)),
        GateGroup.AnyTriple => 11,
        GateGroup.Triple => (short)(12 + random.Next(6)),
        GateGroup.Pair => (short)(18 + random.Next(15)),
        GateGroup.Face => (short)(33 + random.Next(6)),
        _ => (short)(39 + random.Next(14)),
    };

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
/// Sicbo Live's virtual table on this host (docs/THIET-KE-SICBO-LIVE.md §4.4): the plan of our newest round, made once a round from the guests
/// standing at the table when it opened, and what of it is shown now. Display only — added to the page's <c>tableBets</c> and
/// <c>qbPlayerCount</c>, never to a win, a player's own bets or any money. Any thread.
/// </summary>
internal sealed class SicboLiveVirtualTable(SicboLiveCrowd crowd, IBotKnobs? knobs = null)
{
    private readonly Lock _lock = new();
    private long _roundId = -1;
    private SicboLiveVirtualRound? _round;

    /// <summary>The guests' money and number on <paramref name="round"/> at <paramref name="now"/>: all of it once betting is over.</summary>
    public (IReadOnlyDictionary<short, long> Totals, int Players) ShownAt(LiveBetRoundRecord round, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(round);
        if (PlanOf(round) is not { } plan)
        {
            return (new Dictionary<short, long>(), 0);
        }

        return plan.ShownAt(round.Status == LiveBetRoundStatus.Open ? now - round.OpensAt : plan.Window);
    }

    /// <summary>The plan of <paramref name="round"/>; none while the table is off.</summary>
    public SicboLiveVirtualRound? PlanOf(LiveBetRoundRecord round)
    {
        ArgumentNullException.ThrowIfNull(round);
        // Nothing while the bot settings hide the game's bots; its guests bet as often as they say when the round is drawn
        // (docs/THIET-KE-QUAN-LY-BOT.md §3.3).
        var settings = knobs?.Now(global::Games.Sicbo.Live.SicboLiveRules.Id);
        if (!crowd.Enabled || !LiveBotKnobs.Shown(settings))
        {
            return null;
        }

        lock (_lock)
        {
            if (_roundId != round.Id || _round is null)
            {
                _round = SicboLiveVirtualPlan.ForRound(
                    round.SessionId,
                    round.ClosesAt - round.OpensAt,
                    crowd.GuestsAt(round.OpensAt),
                    LiveBotKnobs.BetChance(settings, SicboLiveVirtualPlan.BetChance));
                _roundId = round.Id;
            }

            return _round;
        }
    }
}
