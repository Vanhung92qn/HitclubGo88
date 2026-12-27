using System.Globalization;
using Games.NumberGame;
using Platform.Infrastructure.Games.Crowd;
using Platform.Infrastructure.Games.NumberGame;

namespace Platform.GameHost.Games.NumberGame;

/// <summary>A ticket of a guest as the board shows it: who, which table, the gate's label, the coins, and the moment it is told.</summary>
internal readonly record struct NumberGameGuestBet(CrowdName Guest, short TableId, string Label, long Amount, DateTimeOffset At);

/// <summary>
/// What the guests are shown betting on the page's "Vé cược" board (docs/cong/go88/HOP-DONG-NUMBER-GAME.md §6; the pattern of
/// <see cref="BauCua.BauCuaVirtualTable"/>): Number Game is house-banked — no player's payment depends on anybody else's money — so a
/// guest's ticket is something a player can only see, never check. It is TOLD and nothing else: no bet, no row, no escrow, no ledger
/// entry, no history. A page that opens later is told the room's history, which holds the players' tickets alone.
/// <para>
/// A window's tickets are drawn once, when this host first sees the window open: every guest in the room then bets with the game's
/// <c>bet_percent</c> chance, at its own moment inside the window, on a gate the client itself can write — the labels are read off the
/// bet popups (PDN:521-756, PDS:462-696, PDM:287-413) and are the SAME in both portals' clients, down to "Banh thứ 2" and "High" (the
/// buttons differ, "3nd" against "3rd", but what goes in <c>bet_desc</c> does not). At most <see cref="MostAWindow"/> a window, whatever
/// the settings say, so a slip of the knobs cannot flood an eight-row board.
/// </para>
/// One caller at a time (the guests' loop).
/// </summary>
internal sealed class NumberGameGuestBets(Random random)
{
    /// <summary>The most tickets one window shows: the page's board holds eight rows (NGC:687).</summary>
    public const int MostAWindow = 6;

    /// <summary>A ticket is told this long before its window closes, at least: a bet of the last instant looks like a machine's.</summary>
    public static readonly TimeSpan EndsBefore = TimeSpan.FromSeconds(2);

    /// <summary>A window's draw is forgotten this long after it closed.</summary>
    public static readonly TimeSpan Forgets = TimeSpan.FromMinutes(2);

    // The coins a guest stakes, and how often each: small money is the room's, a million is rare. Thousands, as the popup's own
    // amounts are (PDN: tienMin 1, tienMax 5,000, in thousands).
    private static readonly (long Thousands, int Weight)[] Stakes =
    [
        (10, 30), (20, 25), (50, 18), (100, 12), (200, 8), (500, 5), (1_000, 2),
    ];

    private static readonly int StakeWeight = Stakes.Sum(stake => stake.Weight);

    // What a guest plays, and how often: a single ball is the game's own gate, the halves are the crowd's, a block is rarer.
    private const int SingleWeight = 34;
    private const int HalfWeight = 30;
    private const int BlockWeight = 18;
    private const int ColourWeight = 10;
    private const int WarriorWeight = 8;

    private readonly Dictionary<long, List<NumberGameGuestBet>> _planned = [];
    private readonly Dictionary<long, DateTimeOffset> _closes = [];

    /// <summary>
    /// One look at the tables at <paramref name="now"/>: the tickets whose moment has come, oldest first. A window seen open for the
    /// first time is drawn here; a window gone is forgotten.
    /// </summary>
    /// <param name="tables">Every table's newest round as the store read it; a table between rounds may be null.</param>
    /// <param name="guests">Who is in the room now.</param>
    /// <param name="betPercent">How often a guest bets a window, in a hundred (the settings' <c>bet_percent</c>).</param>
    public IReadOnlyList<NumberGameGuestBet> Look(
        IReadOnlyList<NumberGameRoundState?> tables, IReadOnlyList<CrowdName> guests, int betPercent, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(tables);
        ArgumentNullException.ThrowIfNull(guests);
        Forget(now);
        if (guests.Count > 0 && betPercent > 0)
        {
            foreach (var state in tables)
            {
                if (state?.Open is { } open && !_planned.ContainsKey(open.Id))
                {
                    _planned[open.Id] = Draw(state, open, guests, betPercent, now);
                    _closes[open.Id] = open.ClosesAt;
                }
            }
        }

        var due = new List<NumberGameGuestBet>();
        foreach (var (_, bets) in _planned)
        {
            while (bets.Count > 0 && bets[0].At <= now)
            {
                due.Add(bets[0]);
                bets.RemoveAt(0);
            }
        }

        due.Sort((left, right) => left.At.CompareTo(right.At));
        return due;
    }

    private List<NumberGameGuestBet> Draw(
        NumberGameRoundState state, NumberGameSegmentRecord open, IReadOnlyList<CrowdName> guests, int betPercent, DateTimeOffset now)
    {
        var bets = new List<NumberGameGuestBet>();
        var from = open.OpensAt > now ? open.OpensAt : now;
        var until = open.ClosesAt - EndsBefore;
        if (until <= from)
        {
            // The window is all but over — this host came to it late. Nobody bets in it.
            return bets;
        }

        var table = state.Round.Table;
        var pool = state.Pool;
        var span = until - from;
        foreach (var guest in guests)
        {
            if (bets.Count >= MostAWindow || random.Next(100) >= betPercent)
            {
                continue;
            }

            var at = from + (span * random.NextDouble());
            bets.Add(new NumberGameGuestBet(guest, table.TableId, Gate(table, open.Segment, pool), Stake(), at));
        }

        bets.Sort((left, right) => left.At.CompareTo(right.At));
        return bets;
    }

    /// <summary>A gate the client itself would write beside a bet of <paramref name="table"/> in <paramref name="segment"/>.</summary>
    private string Gate(NumberGameTable table, short segment, NumberGamePool pool)
    {
        var board = table.Board;
        var supper = table.Variant == NumberGameVariant.Supper;
        // Mini hides the Warrior gate after the first window and has no next H/L at all (TMU:119-123).
        var warrior = segment == 1;
        var highLow = segment > 1 && table.Variant != NumberGameVariant.Mini && pool.PreviousBall is > 1 && pool.PreviousBall < board.Balls;
        var weight = SingleWeight + HalfWeight + BlockWeight
            + (supper ? ColourWeight : 0) + (warrior || highLow ? WarriorWeight : 0);
        var roll = random.Next(weight);
        if ((roll -= SingleWeight) < 0)
        {
            return Single(pool, board);
        }

        if ((roll -= HalfWeight) < 0)
        {
            return random.Next(2) == 0
                ? random.Next(2) == 0 ? "Tài" : "Xỉu"
                : random.Next(2) == 0 ? "Chẵn" : "Lẻ";
        }

        if ((roll -= BlockWeight) < 0)
        {
            return Block(board);
        }

        if (supper && (roll -= ColourWeight) < 0)
        {
            return random.Next(2) == 0 ? "Blue" : "Red";
        }

        if (warrior)
        {
            return random.Next(2) == 0 ? "Banh thứ 2" : "Banh thứ 3";
        }

        return highLow ? random.Next(2) == 0 ? "High" : "Low" : Single(pool, board);
    }

    // A ball the window can still take: the client turns off a ball the round has drawn (TNU:484, 615).
    private string Single(NumberGamePool pool, NumberGameBoard board)
    {
        for (var tries = 0; tries < 8; tries++)
        {
            var ball = random.Next(1, board.Balls + 1);
            if (!pool.Holds(ball))
            {
                return ball.ToString(CultureInfo.InvariantCulture);
            }
        }

        return pool.RemainingBalls.First().ToString(CultureInfo.InvariantCulture);
    }

    // One of the blocks the popup writes as a range: a row of five, a third, or a fifth of the board (PDN:552-688, PDM:287-378).
    private string Block(NumberGameBoard board)
    {
        var rows = board.Rows;
        return random.Next(3) switch
        {
            0 => Range((random.Next(rows) * 5) + 1, 5),
            1 => board.Balls == 35
                ? random.Next(2) == 0 ? Range(1, 15) : "16~35"
                : Range((random.Next(5) * 15) + 1, 15),
            _ => board.Balls == 35
                ? random.Next(2) == 0 ? Range(1, 25) : "26~35"
                : Range((random.Next(3) * 25) + 1, 25),
        };

        static string Range(int first, int size) =>
            string.Create(CultureInfo.InvariantCulture, $"{first}~{first + size - 1}");
    }

    private long Stake()
    {
        var roll = random.Next(StakeWeight);
        foreach (var (thousands, weight) in Stakes)
        {
            if ((roll -= weight) < 0)
            {
                return thousands * 1_000;
            }
        }

        return Stakes[0].Thousands * 1_000;
    }

    private void Forget(DateTimeOffset now)
    {
        if (_closes.Count == 0)
        {
            return;
        }

        foreach (var (id, closes) in _closes.Where(entry => now - entry.Value >= Forgets || now < entry.Value - Forgets).ToList())
        {
            _closes.Remove(id);
            _planned.Remove(id);
        }
    }
}
