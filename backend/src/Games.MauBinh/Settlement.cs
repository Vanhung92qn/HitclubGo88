using System.Collections.Immutable;

namespace Games.MauBinh;

/// <summary>What a seat ends a round with: its rows, and the Mậu Binh it declared and the server accepted, if any.</summary>
/// <param name="Seat">The seat's number at the table.</param>
/// <param name="Arrangement">Its rows, in wire order.</param>
/// <param name="Natural">The Mậu Binh accepted at its declaration (<c>605</c>) — a hand that is one but was never declared plays as rows.</param>
public sealed record SeatPlay(int Seat, Arrangement Arrangement, NaturalKind? Natural);

/// <summary>How a seat was settled.</summary>
public enum SeatStanding
{
    /// <summary>Its rows were compared with every other seat that was compared.</summary>
    Compared,

    /// <summary>It declared a Mậu Binh: it is settled in the "So Binh" step, never by rows.</summary>
    Natural,

    /// <summary>"Binh Lủng": rows out of order and no Mậu Binh — settled in the "So Binh" step.</summary>
    Fouled,
}

/// <summary>One cell of a result's <c>gr</c>: the chi one row won (positive) or lost against one other seat.</summary>
public readonly record struct RowScore(int Opponent, int Chi);

/// <summary>One seat's result, every number the <c>602</c> carries for it.</summary>
public sealed class SeatResult
{
    internal SeatResult(int seat, SeatStanding standing, NaturalKind? natural, ImmutableArray<ImmutableArray<RowScore>> rows,
        int scoop, int scoopAll, int showdown, long gross, long rake)
    {
        Seat = seat;
        Standing = standing;
        Natural = natural;
        Rows = rows;
        Scoop = scoop;
        ScoopAll = scoopAll;
        Showdown = showdown;
        Total = rows.Sum(row => row.Sum(cell => cell.Chi)) + scoop + scoopAll + showdown;
        Gross = gross;
        Rake = rake;
    }

    public int Seat { get; }

    public SeatStanding Standing { get; }

    public NaturalKind? Natural { get; }

    /// <summary>
    /// <c>gr</c>: for each row (<see cref="RowPosition"/>), one cell per other seat of the round, by ascending seat — 0
    /// against a seat that was not compared. The client sums a row's cells into its "+N Chi" (BV:1453-1457, 1618, 1779).
    /// </summary>
    public ImmutableArray<ImmutableArray<RowScore>> Rows { get; }

    /// <summary>
    /// <c>psh</c>, "Sập Hầm": what this seat took from each seat it won all three rows from, less what it paid each seat that did
    /// so to it (<see cref="IMauBinhRules.ScoopChi"/>).
    /// </summary>
    public int Scoop { get; }

    /// <summary>
    /// <c>psl</c>, "Sập Làng": what this seat took from each other seat when it scooped every seat it was compared with (two at
    /// least), or paid the seat that did so to it (<see cref="IMauBinhRules.ScoopAllChi"/>).
    /// </summary>
    public int ScoopAll { get; }

    /// <summary><c>rp</c>, "So Binh": what Mậu Binh and Binh Lủng won and lost.</summary>
    public int Showdown { get; }

    /// <summary><c>tp</c>: every chi of the round for this seat. Σ over the seats is 0.</summary>
    public int Total { get; }

    /// <summary><see cref="Total"/> × the stake, before the rake.</summary>
    public long Gross { get; }

    /// <summary>The house's share: <see cref="Settlement.RakeBasisPoints"/> of a win, rounded down; 0 on a loss or a draw.</summary>
    public long Rake { get; }

    /// <summary><c>mX</c>: what the seat's balance moves by. A winner keeps the rounding of its rake; a loser pays its loss whole.</summary>
    public long Net => Gross - Rake;

    /// <summary>
    /// The wire's <c>rr</c>: 1 for a fouled hand, the Mậu Binh's code for one, nothing for rows (the client reads its
    /// absence as "compared", BV:926-930).
    /// </summary>
    public int? Code => Standing switch
    {
        SeatStanding.Fouled => Naturals.FouledCode,
        SeatStanding.Natural => (int)Natural!.Value,
        _ => null,
    };
}

/// <summary>
/// Settling a round under a version's rules (<see cref="IMauBinhRules"/>): every pair of seats once, symmetrically, then the
/// scoops, then money (docs/THIET-KE-MAU-BINH.md §3):
/// <list type="bullet">
/// <item>Two compared seats, each row: the higher row wins <see cref="IMauBinhRules.RowMultiplier"/> of ITS OWN row (the
/// client's <c>compareChi1/2/3</c>, BV:2053-2066); a tie is 0.</item>
/// <item>"Sập Hầm": winning all three rows from one seat takes <see cref="IMauBinhRules.ScoopChi"/> more from it. "Sập Làng":
/// doing that to every seat one was compared with, at least <see cref="ScoopAllMinimumOpponents"/> of them, takes
/// <see cref="IMauBinhRules.ScoopAllChi"/> more from each — on top of the scoop.</item>
/// <item>"So Binh" (<c>rp</c>): a Mậu Binh takes its <see cref="Naturals.Payout"/> from every seat without one, a fouled
/// one included; two Mậu Binh: the higher payout takes its own, equal ones draw. A fouled hand pays
/// <see cref="IMauBinhRules.FouledChi"/> to every compared seat; two fouled hands draw.</item>
/// <item>Money: <c>tp × stake</c>; a winner pays the rake on its win, rounded down (2% — 200 basis points).</item>
/// </list>
/// Invariants, checked before a settlement leaves and by the tests on ten thousand rounds: Σ <c>tp</c> = 0,
/// Σ net + Σ rake = 0, every cell the negative of its mirror, no net below −<see cref="MaximumLoss"/>.
/// </summary>
public sealed class Settlement
{
    public const int DefaultRakeBasisPoints = 200;

    /// <summary>"Sập Làng" needs this many compared seats besides the scooper ("from three players comparing rows").</summary>
    public const int ScoopAllMinimumOpponents = 2;

    private const int BasisPointsPerWhole = 10_000;

    /// <summary>The largest amount the client can show exactly (JavaScript numbers, CLAUDE.md rule 13).</summary>
    public const long MaximumWireAmount = (1L << 53) - 1;

    public const int MinimumPlayers = 2;

    public const int MaximumPlayers = 4;

    private Settlement(IMauBinhRules rules, long stake, int rakeBasisPoints, ImmutableArray<SeatResult> seats)
    {
        Rules = rules;
        Stake = stake;
        RakeBasisPoints = rakeBasisPoints;
        Seats = seats;
        Collected = seats.Where(s => s.Gross > 0).Sum(s => s.Gross);
        Rake = seats.Sum(s => s.Rake);
        AnyCompared = seats.Count(s => s.Standing == SeatStanding.Compared) >= 2;
        AnyScoop = seats.Any(s => s.Scoop != 0);
        AnyScoopAll = seats.Any(s => s.ScoopAll != 0);
        AnyShowdown = seats.Any(s => s.Standing != SeatStanding.Compared);
    }

    /// <summary>The version's rules the round was settled under.</summary>
    public IMauBinhRules Rules { get; }

    public long Stake { get; }

    public int RakeBasisPoints { get; }

    /// <summary>By ascending seat.</summary>
    public ImmutableArray<SeatResult> Seats { get; }

    /// <summary>What the winners won before the rake: the base the rake is a share of.</summary>
    public long Collected { get; }

    public long Rake { get; }

    /// <summary><c>hsc</c>: at least two seats compared rows — the client plays the three rows (BV:951).</summary>
    public bool AnyCompared { get; }

    /// <summary><c>hsh</c>: someone was scooped — the client plays "So Sập Hầm" (BV:1019).</summary>
    public bool AnyScoop { get; }

    /// <summary><c>hsl</c>: "So Sập Làng" (BV:1037).</summary>
    public bool AnyScoopAll { get; }

    /// <summary><c>hb</c>: a Mậu Binh or a Binh Lủng — the client plays "So Binh" and shows <c>rp</c> (BV:1057-1075).</summary>
    public bool AnyShowdown { get; }

    /// <summary>
    /// The hold of one seat: the most it can lose in a round of <paramref name="dealt"/> seats at this stake, under these rules
    /// (<see cref="IMauBinhRules.MaximumChiPerOpponent"/> for each other seat).
    /// </summary>
    public static long MaximumLoss(IMauBinhRules rules, long stake, int dealt)
    {
        ArgumentNullException.ThrowIfNull(rules);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(stake);
        if (dealt is < MinimumPlayers or > MaximumPlayers)
        {
            throw new ArgumentOutOfRangeException(nameof(dealt), dealt, $"A round has {MinimumPlayers} to {MaximumPlayers} players.");
        }

        var loss = checked((dealt - 1) * rules.MaximumChiPerOpponent * stake);
        return loss <= MaximumWireAmount
            ? loss
            : throw new ArgumentOutOfRangeException(nameof(stake), stake, "The hold would not fit a JavaScript number.");
    }

    public static Settlement Settle(IReadOnlyList<SeatPlay> plays, IMauBinhRules rules, long stake, int rakeBasisPoints = DefaultRakeBasisPoints)
    {
        ArgumentNullException.ThrowIfNull(plays);
        ArgumentNullException.ThrowIfNull(rules);
        if (plays.Count is < MinimumPlayers or > MaximumPlayers)
        {
            throw new ArgumentException($"A round has {MinimumPlayers} to {MaximumPlayers} players, not {plays.Count}.", nameof(plays));
        }

        if (rakeBasisPoints is < 0 or >= BasisPointsPerWhole)
        {
            throw new ArgumentOutOfRangeException(nameof(rakeBasisPoints), rakeBasisPoints, "The rake is 0 to 9,999 basis points.");
        }

        _ = MaximumLoss(rules, stake, plays.Count);
        var ordered = plays.OrderBy(p => p.Seat).ToArray();
        for (var i = 1; i < ordered.Length; i++)
        {
            if (ordered[i].Seat == ordered[i - 1].Seat)
            {
                throw new ArgumentException($"Seat {ordered[i].Seat} plays twice.", nameof(plays));
            }
        }

        var all = ordered.SelectMany(p => p.Arrangement.Cards).ToArray();
        if (all.Distinct().Count() != all.Length)
        {
            throw new ArgumentException("Two seats hold the same card.", nameof(plays));
        }

        foreach (var play in ordered)
        {
            if (play.Natural is { } natural && Naturals.Of(play.Arrangement) != natural)
            {
                throw new ArgumentException($"Seat {play.Seat} is not the Mậu Binh it is paid as.", nameof(plays));
            }
        }

        var n = ordered.Length;
        var standing = ordered.Select(p => p.Natural is not null ? SeatStanding.Natural
            : rules.IsFouled(p.Arrangement) ? SeatStanding.Fouled : SeatStanding.Compared).ToArray();

        // rows[seat][row][opponent index]; computed ONCE per pair and mirrored, so a cell is always the negative of its
        // mirror — two separate computations are how a table stops summing to zero, and only in rare rounds.
        var rows = new int[n][][];
        for (var i = 0; i < n; i++)
        {
            rows[i] = [new int[n], new int[n], new int[n]];
        }

        var showdown = new int[n];
        for (var i = 0; i < n; i++)
        {
            for (var j = i + 1; j < n; j++)
            {
                if (standing[i] == SeatStanding.Compared && standing[j] == SeatStanding.Compared)
                {
                    foreach (var position in Enum.GetValues<RowPosition>())
                    {
                        var chi = RowChi(rules, ordered[i].Arrangement.Row(position), ordered[j].Arrangement.Row(position), position);
                        rows[i][(int)position][j] = chi;
                        rows[j][(int)position][i] = -chi;
                    }
                }
                else
                {
                    var chi = ShowdownChi(rules, ordered[i], standing[i], ordered[j], standing[j]);
                    showdown[i] += chi;
                    showdown[j] -= chi;
                }
            }
        }

        var scoop = new int[n];
        var scoopAll = new int[n];
        for (var i = 0; i < n; i++)
        {
            if (standing[i] != SeatStanding.Compared)
            {
                continue;
            }

            var compared = 0;
            var scooped = new List<int>();
            for (var j = 0; j < n; j++)
            {
                if (j == i || standing[j] != SeatStanding.Compared)
                {
                    continue;
                }

                compared++;
                if (rows[i].All(row => row[j] > 0))
                {
                    var chi = rules.ScoopChi(RowsLost(rows[i], j));
                    scooped.Add(j);
                    scoop[i] += chi;
                    scoop[j] -= chi;
                }
            }

            if (compared >= ScoopAllMinimumOpponents && scooped.Count == compared)
            {
                foreach (var j in scooped)
                {
                    var chi = rules.ScoopAllChi(RowsLost(rows[i], j));
                    scoopAll[i] += chi;
                    scoopAll[j] -= chi;
                }
            }
        }

        var results = new SeatResult[n];
        for (var i = 0; i < n; i++)
        {
            var cells = rows[i]
                .Select(row => Enumerable.Range(0, n).Where(j => j != i).Select(j => new RowScore(ordered[j].Seat, row[j])).ToImmutableArray())
                .ToImmutableArray();
            var total = cells.Sum(row => row.Sum(cell => cell.Chi)) + scoop[i] + scoopAll[i] + showdown[i];
            var gross = checked(total * stake);
            var rake = gross > 0 ? RakeOf(gross, rakeBasisPoints) : 0;
            results[i] = new SeatResult(ordered[i].Seat, standing[i], ordered[i].Natural, cells, scoop[i], scoopAll[i], showdown[i], gross, rake);
        }

        return Check(new Settlement(rules, stake, rakeBasisPoints, [.. results]));
    }

    /// <summary>The house's share of one win: rounded down, the rounding stays with the winner.</summary>
    public static long RakeOf(long win, int basisPoints) => (long)((Int128)win * basisPoints / BasisPointsPerWhole);

    // Each row of two compared seats: the winner takes its own row's multiplier (BV:2053-2066).
    private static int RowChi(IMauBinhRules rules, IReadOnlyList<Card> mine, IReadOnlyList<Card> theirs, RowPosition position)
    {
        var contest = RowContest.Compare(mine, theirs, rules);
        return contest switch
        {
            > 0 => rules.RowMultiplier(RowMark.Of(mine, rules), position),
            < 0 => -rules.RowMultiplier(RowMark.Of(theirs, rules), position),
            _ => 0,
        };
    }

    // What the scooped seat j lost to the scooper by its three rows: the scooper's cells against it, every one won.
    private static int RowsLost(int[][] scooperRows, int j) => scooperRows.Sum(row => row[j]);

    // A compared seat's three multipliers summed: what its rows are worth to the version's price of a foul.
    private static int RowsWorth(IMauBinhRules rules, Arrangement arrangement) =>
        Enum.GetValues<RowPosition>().Sum(position => rules.RowMultiplier(RowMark.Of(arrangement.Row(position), rules), position));

    // "So Binh" between two seats when at least one is not compared: positive, seat a wins.
    private static int ShowdownChi(IMauBinhRules rules, SeatPlay a, SeatStanding sa, SeatPlay b, SeatStanding sb)
    {
        if (sa == SeatStanding.Natural || sb == SeatStanding.Natural)
        {
            var pa = sa == SeatStanding.Natural ? Naturals.Payout(a.Natural!.Value) : 0;
            var pb = sb == SeatStanding.Natural ? Naturals.Payout(b.Natural!.Value) : 0;
            return pa > pb ? pa : pa < pb ? -pb : 0;
        }

        // Neither is a Mậu Binh, so at least one is fouled; the other, if it is not, was compared.
        return (sa, sb) switch
        {
            (SeatStanding.Fouled, SeatStanding.Fouled) => 0,
            (SeatStanding.Fouled, _) => -rules.FouledChi(RowsWorth(rules, b.Arrangement)),
            _ => rules.FouledChi(RowsWorth(rules, a.Arrangement)),
        };
    }

    // Fail closed: a settlement that does not balance never leaves the rules.
    private static Settlement Check(Settlement settlement)
    {
        var seats = settlement.Seats;
        if (seats.Sum(s => s.Total) != 0)
        {
            throw new InvalidOperationException("The chi of a round do not sum to zero.");
        }

        if (seats.Sum(s => s.Net) + settlement.Rake != 0)
        {
            throw new InvalidOperationException("The money of a round does not balance.");
        }

        var hold = MaximumLoss(settlement.Rules, settlement.Stake, seats.Length);
        foreach (var seat in seats)
        {
            if (seat.Net < -hold || seat.Gross > hold || seat.Rake < 0 || seat.Rake > Math.Max(seat.Gross, 0))
            {
                throw new InvalidOperationException($"Seat {seat.Seat} settles outside its bounds.");
            }
        }

        return settlement;
    }
}
