using CardGame.Server.Bots;
using CardGame.Server.Games.Cards;
using CardGame.Server.Games.TienLen.Rules;
using CardGame.Server.Games.TienLen.State;

namespace CardGame.Tests;

/// <summary>
/// Result of one arena run, from one seat's point of view.
/// </summary>
/// <param name="Seat">Seat index.</param>
/// <param name="BrainName">Which brain sat there.</param>
/// <param name="Rounds">Rounds played.</param>
/// <param name="Wins">Rounds finished first.</param>
/// <param name="Net">Net money, in chips, after rake.</param>
/// <param name="IllegalMoves">Moves the rules rejected. Must be zero.</param>
/// <param name="Passes">Turns passed.</param>
public readonly record struct ArenaSeat(
    int Seat, string BrainName, int Rounds, int Wins, long Net, int IllegalMoves, int Passes)
{
    public double WinRate => Rounds == 0 ? 0 : Wins / (double)Rounds;

    /// <summary>Net money per round. This is the number that decides whether a bot costs money.</summary>
    public double NetPerRound => Rounds == 0 ? 0 : Net / (double)Rounds;
}

/// <summary>
/// BOT-VERSUS-BOT ARENA FOR TIEN LEN.
///
/// ── WHY THIS EXISTS BEFORE ANY "SMARTER" BOT DOES ───────────────────────────────────────
/// Tien Len bots play with house money, and in this system a losing bot does not merely lose —
/// the two ledgers are separate, so bot losses MINT real money. That makes bot strength a
/// money-path concern rather than a polish concern.
///
/// Which means the tempting move — sit down and write a clever bot — is the wrong one. A bot
/// that is strong on paper and unmeasured burns money faster than a simple one, and nobody can
/// tell which happened until the ledger says so. So: measurement first, and every later policy
/// has to beat the current one BY NUMBER before it goes anywhere near a real wallet.
///
/// The arena drives the real rules engine, so anything it reports is a fact about the same code
/// that runs on the table. It settles with the real <see cref="TienLenQuyetToan"/>, so "net
/// chips" here means net chips there, rake included.
///
/// 🔴 A MEASURING TOOL HAS TO BE MEASURED TOO. An arena that cannot tell a competent bot from a
/// coin-flipping one would happily bless any future policy. <c>TienLenArenaTests</c> therefore
/// pits the real brain against a deliberately mindless one and requires a decisive margin — if
/// that check ever goes quiet, the arena is broken and its verdicts are worthless.
/// </summary>
public static class TienLenArena
{
    /// <summary>Safety stop. A round that needs this many turns is a bug, not a long game.</summary>
    private const int MaxTurnsPerRound = 500;

    /// <summary>
    /// Play <paramref name="rounds"/> complete rounds, one brain per contestant.
    ///
    /// 🔴 CONTESTANTS ROTATE THROUGH EVERY SEAT. Position is worth something in Tien Len, and the
    /// first version of this arena did not rotate: two copies of the SAME brain came out 53.3%
    /// against 46.7% over 4000 rounds — more than four standard errors apart, so not noise. Left
    /// alone, that hands roughly three points of win rate to whoever sits at seat 0, and a future
    /// policy could "beat the baseline" by doing nothing but starting there.
    ///
    /// Contestant <c>b</c> plays physical seat <c>(b + round) % n</c>, so over the run every
    /// contestant spends an equal number of rounds in every position and the edge cancels. Results
    /// are reported per CONTESTANT, and <see cref="ArenaSeat.Seat"/> is their index in the input
    /// list, not a fixed chair.
    /// </summary>
    public static ArenaSeat[] Run(
        IReadOnlyList<(string Name, IBotBrain Brain)> seats,
        int rounds,
        long bet,
        int seed)
    {
        var rnd = new Random(seed);
        var n = seats.Count;

        var wins = new int[n];
        var net = new long[n];
        var illegal = new int[n];
        var passes = new int[n];

        for (var r = 0; r < rounds; r++)
        {
            // Physical seat g is played by contestant (g - r) mod n; equivalently contestant b
            // sits at (b + r) mod n. Every contestant visits every chair equally often.
            int DauThu(int gheVatLy) => ((gheVatLy - r) % n + n) % n;

            var van = Deal(n, rnd);
            var turns = 0;

            while (!van.DaChot)
            {
                if (++turns > MaxTurnsPerRound)
                    throw new InvalidOperationException(
                        $"Ván {r} KHÔNG KẾT THÚC sau {MaxTurnsPerRound} lượt — bot đang khoá lẫn nhau");

                var ghe = van.LuotCua
                    ?? throw new InvalidOperationException($"Ván {r} mất lượt mà chưa chốt");

                var dauThu = DauThu(ghe);
                var viec = seats[dauThu].Brain.Decide(View(van, ghe, bet));

                // No decision on your own turn is itself a failure: the table would stall until
                // the clock ran out. Count it as a forced pass so it shows up in the numbers.
                if (viec is null)
                {
                    illegal[dauThu]++;
                    ApplyForcedPass(van, ghe, ref passes[dauThu]);
                    continue;
                }

                if (viec.Value.Cmd == 254)
                {
                    var kqPass = TienLenMayVan.BoLuot(van, ghe);
                    if (!kqPass.HopLe) { illegal[dauThu]++; ApplyForcedPass(van, ghe, ref passes[dauThu]); }
                    else passes[dauThu]++;
                    continue;
                }

                var cs = ReadCards(viec.Value.Data);
                var kq = cs is { Length: > 0 }
                    ? TienLenMayVan.DanhBai(van, ghe, cs)
                    : TienLenKetQua.Chan(TienLenTuChoi.KhongCoLaDo);

                if (!kq.HopLe)
                {
                    illegal[dauThu]++;
                    ApplyForcedPass(van, ghe, ref passes[dauThu]);
                }
            }

            // Settle with the production settlement, so "net" means the same thing it means on a
            // real table — losses, rake and all.
            var theoGhe = van.Players.Values.OrderBy(p => p.Ghe).ToArray();
            var ketQua = TienLenQuyetToan.Tinh(
                [.. theoGhe.Select(p => (p.Ghe, p.ThuHang, (IReadOnlyList<Card>)p.Bai))], bet);

            for (var i = 0; i < theoGhe.Length; i++)
            {
                var b = DauThu(theoGhe[i].Ghe);
                net[b] += ketQua[i].MX;
                if (ketQua[i].ThuHang == 1) wins[b]++;
            }
        }

        return [.. Enumerable.Range(0, n).Select(i =>
            new ArenaSeat(i, seats[i].Name, rounds, wins[i], net[i], illegal[i], passes[i]))];
    }

    /// <summary>
    /// Keep the round moving when a brain fails to produce a usable move. On a free lead passing
    /// is not allowed, so fall back to the engine's own timeout behaviour — the same thing the
    /// live table would do.
    /// </summary>
    private static void ApplyForcedPass(TienLenRoundState van, int ghe, ref int passes)
    {
        var kq = TienLenMayVan.HetGioLuot(van, ghe);
        if (!kq.DidPlay) passes++;
        if (!kq.HopLe)
            throw new InvalidOperationException($"Ghế {ghe} không đi được nước nào, kể cả hết giờ");
    }

    private static TienLenRoundState Deal(int soNguoi, Random rnd)
    {
        var bo = Enumerable.Range(0, 52).OrderBy(_ => rnd.Next()).ToArray();
        var van = new TienLenRoundState { RoundId = 1 };
        for (var i = 0; i < soNguoi; i++)
            van.Players[i] = new TienLenNguoiVan
            {
                Ghe = i,
                AccountId = -1000 - i,
                Bai = [.. bo.Skip(i * 13).Take(13).Select(o => new Card(o))],
            };

        // Whoever holds the three of spades leads, exactly as the table does.
        var mo = van.Players.Values
            .FirstOrDefault(p => p.Bai.Any(c => c.Ordinal == 8))?.Ghe ?? 0;
        van.MoVongMoi(mo);
        return van;
    }

    internal static BotView View(TienLenRoundState van, int ghe, long bet) => new(
        Phase: 1,
        SeatIndex: ghe,
        AccountId: -1000 - ghe,
        Balance: 10_000_000,
        TableBet: bet,
        SeatedCount: van.Players.Count,
        HumanCount: 0,
        MyHandPoint: 0,
        MyHandRank: 0,
        ConTrongVan: van.ConBai.Count(),
        DenLuot: van.LuotCua == ghe,
        MyCards: [.. van.Nguoi(ghe)!.Bai.Select(c => c.Ordinal)],
        TableCards: [.. van.LaTrenBan.Select(c => c.Ordinal)],

        // 🔴 These must mirror SimmsTienLenTable.AnhChupChoBot exactly. Leave them out and an
        // ability that depends on them measures as worthless — not because it is, but because the
        // arena starved it. A measuring tool that feeds the subject less than the real table does
        // produces confident, wrong verdicts.
        PlayedThisRound: [.. van.DaDanhCaVan],
        OpponentCardCounts: van.Players.Values
            .Where(p => p.Ghe != ghe)
            .ToDictionary(p => p.Ghe, p => p.Bai.Count),
        PassHistory: [.. van.LichSuBoLuot.Select(x =>
            new BotPassRecord(x.Ghe, x.Bo, x.SoLa, x.KhoaCaoNhat))]);

    private static int[]? ReadCards(object? data) =>
        data?.GetType().GetProperty("cs")?.GetValue(data) as int[];
}

/// <summary>
/// The floor to measure against: picks a legal move completely at random, and passes at random
/// even when it could play.
///
/// Its only job is to be obviously worse than anything worth shipping. If the arena cannot show
/// a clear gap between this and a real brain, the arena is not measuring skill and no number it
/// produces can be trusted.
/// </summary>
public sealed class TienLenRandomBrain(int seed) : IBotBrain
{
    private readonly Random _rnd = new(seed);

    public int GameId => CardGame.Contracts.GameId.TienLenGo88;

    public BotAction? Decide(in BotView view)
    {
        if (!view.DenLuot || view.MyCards is not { Count: > 0 } mine) return null;

        var hand = mine.Select(o => new Card(o)).ToList();
        var table = (view.TableCards ?? []).Select(o => new Card(o)).ToList();
        var onTable = table.Count == 0 ? NuocDi.BanTrong : TienLenLuat.Doc(table);

        var moves = TienLenMoveGenerator.Generate(hand, onTable);
        if (moves.Count == 0) return new BotAction(254, null, TimeSpan.FromMilliseconds(1));

        // Throws away turns at random, but only where passing is legal at all.
        if (onTable.Bo != TienLenBo.Khong && _rnd.Next(4) == 0)
            return new BotAction(254, null, TimeSpan.FromMilliseconds(1));

        var pick = moves[_rnd.Next(moves.Count)];
        return new BotAction(253, new { cs = pick.Select(c => c.Ordinal).ToArray() }, TimeSpan.FromMilliseconds(1));
    }
}
