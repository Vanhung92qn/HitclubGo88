using Games.Keno.TwentyOfEighty;
using Platform.Infrastructure.Games.Crowd;
using Platform.Infrastructure.Games.Keno.TwentyOfEighty;

namespace Platform.GameHost.Games.Keno.TwentyOfEighty;

/// <summary>A ticket of a guest as the board shows it: who, on which round, the gate, the coins, and the moment it is told.</summary>
internal readonly record struct KenoTwentyOfEightyGuestBet(
    CrowdName Guest, long RoundId, TwentyOfEightyBetType Type, long Amount, DateTimeOffset At);

/// <summary>
/// What the guests are shown betting on the page's "Cược mới" board (docs/cong/go88/HOP-DONG-KENO.md §6.1): Keno is house-banked — no
/// player's payment depends on anybody else's money — so a guest's ticket is something a player can only see. It is TOLD and nothing else:
/// no bet, no row, no escrow, no ledger entry. A page that opens later is told the room's history, which holds the players' tickets alone.
/// <para>
/// A round's tickets are drawn once, when this host first sees it open: every guest in the room then bets with the game's
/// <c>bet_percent</c> chance, at its own moment while the page's gates are open, one in four of them on a second gate as well. At most
/// <see cref="MostARound"/> a round, whatever the settings say: the board holds fourteen rows (KC:726).
/// </para>
/// One caller at a time (the guests' loop).
/// </summary>
internal sealed class KenoTwentyOfEightyGuestBets(Random random)
{
    /// <summary>The most tickets one round shows: the rows of the page's board.</summary>
    public const int MostARound = 14;

    /// <summary>The page opens its gates this long after the round does: until then the last round's balls lie on it (contract §3.3).</summary>
    public static readonly TimeSpan PageOpensAfter = TimeSpan.FromSeconds(6);

    /// <summary>A ticket is told this long before the bets close, at least: a bet of the last instant looks like a machine's.</summary>
    public static readonly TimeSpan EndsBefore = TimeSpan.FromSeconds(3);

    private const int SecondGatePercent = 25;

    // What a guest plays, and how often: the two halves are the room's, a single element is rare.
    private static readonly (TwentyOfEightyBetType Type, int Weight)[] Gates =
    [
        (TwentyOfEightyBetType.Big, 18), (TwentyOfEightyBetType.Small, 18), (TwentyOfEightyBetType.Odd, 11), (TwentyOfEightyBetType.Even, 11),
        (TwentyOfEightyBetType.Dragon, 7), (TwentyOfEightyBetType.Tiger, 7), (TwentyOfEightyBetType.DragonTigerTie, 2),
        (TwentyOfEightyBetType.Up, 5), (TwentyOfEightyBetType.Down, 5), (TwentyOfEightyBetType.UpDownTie, 2),
        (TwentyOfEightyBetType.BigOdd, 2), (TwentyOfEightyBetType.SmallOdd, 2), (TwentyOfEightyBetType.BigEven, 2), (TwentyOfEightyBetType.SmallEven, 2),
        (TwentyOfEightyBetType.Gold, 1), (TwentyOfEightyBetType.Wood, 1), (TwentyOfEightyBetType.Water, 2), (TwentyOfEightyBetType.Fire, 1),
        (TwentyOfEightyBetType.Earth, 1),
    ];

    // The coins a guest stakes, in the popup's own thousands, and how often: small money is the room's, five million rare.
    private static readonly (long Thousands, int Weight)[] Stakes =
    [
        (10, 24), (20, 20), (30, 8), (50, 18), (100, 14), (200, 7), (500, 5), (1_000, 3), (2_000, 1), (5_000, 1),
    ];

    private static readonly int GateWeight = Gates.Sum(gate => gate.Weight);
    private static readonly int StakeWeight = Stakes.Sum(stake => stake.Weight);

    private readonly List<KenoTwentyOfEightyGuestBet> _told = [];
    private readonly Queue<KenoTwentyOfEightyGuestBet> _due = new();
    private long? _roundId;

    /// <summary>The tickets told so far of the round last looked at, oldest first: what its guests may speak of.</summary>
    public IReadOnlyList<KenoTwentyOfEightyGuestBet> Told => _told;

    /// <summary>
    /// One look at the table at <paramref name="now"/>: the tickets whose moment has come, oldest first. A round seen open for the first
    /// time is drawn here; the round before it is forgotten.
    /// </summary>
    /// <param name="round">The table's newest round as the store read it; null before the table's first.</param>
    /// <param name="guests">Who is in the room now.</param>
    /// <param name="betPercent">How often a guest bets a round, in a hundred (the settings' <c>bet_percent</c>).</param>
    public IReadOnlyList<KenoTwentyOfEightyGuestBet> Look(
        KenoTwentyOfEightyRoundRecord? round, IReadOnlyList<CrowdName> guests, int betPercent, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(guests);
        if (round is null)
        {
            return [];
        }

        if (round.Id != _roundId)
        {
            _roundId = round.Id;
            _told.Clear();
            _due.Clear();
            if (round.Status == KenoTwentyOfEightyRoundStatus.Open)
            {
                Draw(round, guests, betPercent, now);
            }
        }

        if (round.Status != KenoTwentyOfEightyRoundStatus.Open || now >= round.ClosesAt)
        {
            // A ticket this host was late for is not told once the bets are closed.
            _due.Clear();
            return [];
        }

        var due = new List<KenoTwentyOfEightyGuestBet>();
        while (_due.TryPeek(out var bet) && bet.At <= now)
        {
            due.Add(_due.Dequeue());
        }

        _told.AddRange(due);
        return due;
    }

    private void Draw(KenoTwentyOfEightyRoundRecord round, IReadOnlyList<CrowdName> guests, int betPercent, DateTimeOffset now)
    {
        var from = round.OpensAt + PageOpensAfter;
        if (now > from)
        {
            from = now;
        }

        var span = round.ClosesAt - EndsBefore - from;
        if (span <= TimeSpan.Zero)
        {
            // This host came to the round too late: nobody bets in it.
            return;
        }

        // In no order: a room of many would otherwise show the same first names every round.
        var order = guests.ToArray();
        random.Shuffle(order);
        var bets = new List<KenoTwentyOfEightyGuestBet>();
        foreach (var guest in order)
        {
            if (random.Next(100) >= betPercent)
            {
                continue;
            }

            var type = Gate();
            var at = from + (span * random.NextDouble());
            bets.Add(new KenoTwentyOfEightyGuestBet(guest, round.Id, type, Stake(), at));
            if (random.Next(100) < SecondGatePercent && Gate() is var second
                && TwentyOfEightyBetTypes.GroupOf(second) != TwentyOfEightyBetTypes.GroupOf(type))
            {
                var next = at + TimeSpan.FromSeconds(3 + (5 * random.NextDouble()));
                if (next < from + span)
                {
                    bets.Add(new KenoTwentyOfEightyGuestBet(guest, round.Id, second, Stake(), next));
                }
            }

            if (bets.Count >= MostARound)
            {
                break;
            }
        }

        foreach (var bet in bets.Take(MostARound).OrderBy(bet => bet.At))
        {
            _due.Enqueue(bet);
        }
    }

    private TwentyOfEightyBetType Gate()
    {
        var roll = random.Next(GateWeight);
        return Gates.First(gate => (roll -= gate.Weight) < 0).Type;
    }

    private long Stake()
    {
        var roll = random.Next(StakeWeight);
        return Stakes.First(stake => (roll -= stake.Weight) < 0).Thousands * 1_000;
    }
}
