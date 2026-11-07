namespace Games.CoUp;

/// <summary>A special checking pattern, worth five stakes on its own (the rules image LC5).</summary>
public enum Formation
{
    /// <summary>Pháo lồng: a cannon checks and its screen is the other cannon of the same side (wire <c>PT</c>).</summary>
    DoubleCannon = 1,

    /// <summary>Xe-Pháo-Mã: a chariot, a cannon and a horse all check the general (wire <c>XPM</c>).</summary>
    ChariotCannonHorse = 2,
}

/// <summary>
/// What made a checkmate (docs/THIET-KE-CO-UP.md §5, owner 2026-11-07, Q5): the special patterns, the checking pieces not already in a
/// pattern, and the guards — pieces of the winner that cover a square the mated general could otherwise have stepped to.
/// </summary>
public sealed record CheckAnalysis(IReadOnlyList<Formation> Formations, IReadOnlyList<PieceKind> Checkers, IReadOnlyList<PieceKind> Guards)
{
    /// <summary>The check money in basis points of the stake, capped at five stakes.</summary>
    public int Bp => Math.Min(
        Rates.CheckCapBp,
        (Formations.Count * Rates.FormationBp) + Checkers.Sum(Rates.ParticipantBp) + Guards.Sum(Rates.ParticipantBp));

    /// <summary>
    /// The result screen's detail (<c>tn</c>, the history's <c>theCoChieu</c>): the patterns and checking pieces, then — after a
    /// <c>|</c>, when there are any — the guards; a piece letter with <c>:count</c> when it is more than one (<c>ResultWinTypeDetail7993</c>).
    /// </summary>
    public string Describe()
    {
        var left = Formations.Select(f => f == Formation.DoubleCannon ? "PT" : "XPM").Concat(Counted(Checkers));
        var guards = Counted(Guards).ToList();
        var text = string.Join(',', left);
        return guards.Count == 0 ? text : $"{text}|{string.Join(',', guards)}";

        static IEnumerable<string> Counted(IEnumerable<PieceKind> kinds) =>
            kinds.GroupBy(k => k).OrderBy(g => g.Key).Select(g => g.Count() == 1 ? Pieces.Letter(g.Key) : $"{Pieces.Letter(g.Key)}:{g.Count()}");
    }
}

/// <summary>The rates of the rules images (LC4, LC5), in basis points of the stake (10 000 = one stake).</summary>
public static class Rates
{
    public const int Stake = 10_000;
    public const int CaptureCapBp = 40_000;
    public const int CheckCapBp = 50_000;
    public const int FormationBp = 50_000;
    public const int StalemateBp = 50_000;
    public const int ForfeitBp = 100_000;
    public const int RakeBp = 200;

    /// <summary>What taking a piece is worth (Xe 0.75 · Pháo 0.3 · Mã 0.3 · Sĩ 0.2 · Tượng 0.2 · Tốt 0.1).</summary>
    public static int CaptureBp(PieceKind kind) => kind switch
    {
        PieceKind.Chariot => 7_500,
        PieceKind.Cannon => 3_000,
        PieceKind.Horse => 3_000,
        PieceKind.Advisor => 2_000,
        PieceKind.Elephant => 2_000,
        PieceKind.Pawn => 1_000,
        _ => 0,
    };

    /// <summary>What a piece taking part in a checkmate is worth (Mã ×1 · Pháo ×1 · Tướng ×1.5 · Xe ×1.5 · Tốt ×2 · Sĩ ×2 · Tượng ×2).</summary>
    public static int ParticipantBp(PieceKind kind) => kind switch
    {
        PieceKind.Horse => 10_000,
        PieceKind.Cannon => 10_000,
        PieceKind.General => 15_000,
        PieceKind.Chariot => 15_000,
        PieceKind.Pawn => 20_000,
        PieceKind.Advisor => 20_000,
        PieceKind.Elephant => 20_000,
        _ => 0,
    };

    /// <summary>A share of a stake, rounded towards zero (whole coins; the rounding never moves money anywhere — it is an amount, not a split).</summary>
    public static long Of(long stake, long bp) => checked(Math.Sign(bp) * (stake * Math.Abs(bp) / Stake));
}

/// <summary>
/// The money of a round (the rules images LC4–LC5). <see cref="Amount"/> moves from the loser (or the side that lost on captures, in a
/// draw) to the <see cref="Gainer"/>, who gives up <see cref="Rake"/> of it to the house. The parts are kept for the result screen.
/// </summary>
public sealed record Payout(
    Side? Gainer,
    long Amount,
    long Rake,
    long TableMoney,
    long CaptureMoney,
    long CheckMoney,
    long RedCaptureNet,
    bool Protected,
    CheckAnalysis? Check)
{
    /// <summary>What a side's balance changes by when the round settles.</summary>
    public long Net(Side side) => Gainer is null ? 0 : side == Gainer ? Amount - Rake : -Amount;

    /// <summary>A side's capture money as the result screen shows it (signed: positive when it took more).</summary>
    public long CaptureNet(Side side) => side == Side.Red ? RedCaptureNet : -RedCaptureNet;
}

public static class CoUpPayout
{
    /// <summary>The money of a finished round at a table of <paramref name="stake"/>.</summary>
    public static Payout Of(long stake, RoundEnd end, IReadOnlyList<Capture> captures, Board final)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(stake);
        ArgumentNullException.ThrowIfNull(end);
        ArgumentNullException.ThrowIfNull(captures);
        ArgumentNullException.ThrowIfNull(final);

        var redBp = captures.Where(c => c.By == Side.Red).Sum(c => Rates.CaptureBp(c.Kind))
                    - captures.Where(c => c.By == Side.Black).Sum(c => Rates.CaptureBp(c.Kind));
        var redNet = Rates.Of(stake, Math.Clamp(redBp, -Rates.CaptureCapBp, Rates.CaptureCapBp));

        if (end.Winner is not { } winner)
        {
            // A draw: the capture money only, from the side that took less to the side that took more (rake included — Q4).
            var amount = Math.Abs(redNet);
            Side? gainer = redNet > 0 ? Side.Red : redNet < 0 ? Side.Black : null;
            return new Payout(gainer, amount, Rake(amount), 0, amount, 0, redNet, false, null);
        }

        switch (end.Reason)
        {
            case EndReason.Resign:
            case EndReason.Timeout:
            case EndReason.Abandon:
                // Giving up, running out of time or leaving: ten stakes flat (the rules images LC4, HD3).
                var forfeit = Rates.Of(stake, Rates.ForfeitBp);
                return new Payout(winner, forfeit, Rake(forfeit), forfeit, 0, 0, redNet, false, null);

            case EndReason.Checkmate:
            case EndReason.Stalemate:
                var check = end.Reason == EndReason.Checkmate ? Analyze(final, winner) : null;
                var checkMoney = Rates.Of(stake, check?.Bp ?? Rates.StalemateBp);
                var winnerCapture = winner == Side.Red ? redNet : -redNet;

                // The winner's protection: a winner does not pay capture money, a loser is not paid it.
                var captureMoney = Math.Max(0, winnerCapture);
                var total = checked(stake + captureMoney + checkMoney);
                return new Payout(winner, total, Rake(total), stake, captureMoney, checkMoney, redNet, winnerCapture < 0, check);

            default:
                throw new ArgumentOutOfRangeException(nameof(end), end, "A win ends by mate, stalemate, resignation, time or abandonment.");
        }
    }

    /// <summary>The house's two percent of what a player gains, rounded down.</summary>
    public static long Rake(long amount) => checked(amount * Rates.RakeBp / Rates.Stake);

    /// <summary>
    /// What delivered the mate on <paramref name="final"/> (the board after the mating move), for the check money and the result
    /// screen. Face-down attackers count as the kind of their square — the kind they attack as.
    /// </summary>
    public static CheckAnalysis Analyze(Board final, Side winner)
    {
        ArgumentNullException.ThrowIfNull(final);
        var loser = winner.Other();
        var cells = final.CopyCells();
        var general = final.General(loser);

        var checkers = new List<int>();
        for (var square = 0; square < Squares.Count; square++)
        {
            if (cells[square] != 0 && Board.SideOf(cells[square]) == winner && Moves.Attacks(cells, square, general))
            {
                checkers.Add(square);
            }
        }

        var formations = new List<Formation>();
        var counted = new HashSet<int>();
        foreach (var cannon in checkers.Where(s => Board.KindOf(cells[s]) == PieceKind.Cannon))
        {
            var screen = ScreenBetween(cells, cannon, general);
            if (Board.SideOf(cells[screen]) == winner && Board.KindOf(cells[screen]) == PieceKind.Cannon)
            {
                formations.Add(Formation.DoubleCannon);
                counted.Add(cannon);
                counted.Add(screen);
                break;
            }
        }

        var chariot = checkers.FirstOrDefault(s => Board.KindOf(cells[s]) == PieceKind.Chariot, -1);
        var gun = checkers.FirstOrDefault(s => Board.KindOf(cells[s]) == PieceKind.Cannon, -1);
        var horse = checkers.FirstOrDefault(s => Board.KindOf(cells[s]) == PieceKind.Horse, -1);
        if (chariot >= 0 && gun >= 0 && horse >= 0)
        {
            formations.Add(Formation.ChariotCannonHorse);
            counted.UnionWith([chariot, gun, horse]);
        }

        var plain = checkers.Where(s => !counted.Contains(s)).ToList();
        counted.UnionWith(checkers);

        // The squares the general could step to were it not attacked: orthogonal, in its palace, not held by its own pieces.
        var guards = new SortedSet<int>();
        var rank = Squares.Rank(general);
        var file = Squares.File(general);
        foreach (var (dr, df) in new[] { (0, -1), (0, 1), (1, 0), (-1, 0) })
        {
            if (!Squares.OnBoard(rank + dr, file + df))
            {
                continue;
            }

            var escape = Squares.At(rank + dr, file + df);
            if (!Squares.InPalace(loser, escape) || (cells[escape] != 0 && Board.SideOf(cells[escape]) == loser))
            {
                continue;
            }

            var moved = (byte[])cells.Clone();
            moved[escape] = moved[general];
            moved[general] = 0;
            for (var square = 0; square < Squares.Count; square++)
            {
                if (moved[square] != 0 && Board.SideOf(moved[square]) == winner && !counted.Contains(square)
                    && (Moves.Attacks(moved, square, escape)
                        || (Board.KindOf(moved[square]) == PieceKind.General && Moves.FacesGeneral(moved, escape, loser))))
                {
                    guards.Add(square);
                }
            }
        }

        return new CheckAnalysis(
            formations,
            [.. plain.Select(s => Board.KindOf(cells[s]))],
            [.. guards.Select(s => Board.KindOf(cells[s]))]);
    }

    private static int ScreenBetween(byte[] cells, int from, int to)
    {
        var dr = Math.Sign(Squares.Rank(to) - Squares.Rank(from));
        var df = Math.Sign(Squares.File(to) - Squares.File(from));
        for (int r = Squares.Rank(from) + dr, f = Squares.File(from) + df; Squares.At(r, f) != to; r += dr, f += df)
        {
            if (cells[Squares.At(r, f)] != 0)
            {
                return Squares.At(r, f);
            }
        }

        throw new InvalidOperationException("A checking cannon has a screen.");
    }
}
