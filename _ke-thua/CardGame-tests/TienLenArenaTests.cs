using CardGame.Server.Bots;
using CardGame.Server.Games.TienLen;
using Xunit;
using Xunit.Abstractions;

namespace CardGame.Tests;

/// <summary>
/// THE ARENA, AND THE BASELINE IT ESTABLISHES.
///
/// Tien Len bots play with house money, and because the ledgers are separate a losing bot mints
/// real money. So no bot policy ships on the strength of an argument; it ships on the strength
/// of a number, measured against the policy it claims to beat.
///
/// This file does two jobs:
///   1. Proves the arena can actually detect skill. A measuring tool nobody measured would bless
///      any future policy equally, which is worse than having no tool at all.
///   2. Records today's baseline. Every later brain has to beat these numbers, in this arena,
///      before it gets near a real wallet.
/// </summary>
public class TienLenArenaTests(ITestOutputHelper output)
{
    private readonly ITestOutputHelper _out = output;

    private static IBotBrain Real() => new TienLenBotBrain(new BotPolicy());

    /// <summary>
    /// 🔴 THE TOOL'S OWN TEST. Real brain against the coin-flipper. If this gap ever disappears,
    /// stop trusting every other number in this file — the arena has stopped measuring.
    /// </summary>
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public void Arena_can_tell_a_real_brain_from_a_random_one(int seats)
    {
        var ghe = new List<(string, IBotBrain)> { ("that", Real()) };
        for (var i = 1; i < seats; i++) ghe.Add(($"ngau_nhien_{i}", new TienLenRandomBrain(1000 + i)));

        var kq = TienLenArena.Run(ghe, rounds: 2000, bet: 2_000, seed: 20260924);

        foreach (var s in kq)
            _out.WriteLine($"  ghế {s.Seat} {s.BrainName,-14} thắng {s.WinRate:P1} · " +
                           $"lãi/ván {s.NetPerRound,9:N0} · bỏ lượt {s.Passes,5} · nước sai {s.IllegalMoves}");

        var that = kq[0];
        var ngauNhien = kq.Skip(1).ToArray();

        Assert.Equal(0, kq.Sum(s => s.IllegalMoves));

        // Win rate has to clear chance by a real margin, not by noise.
        var coHoi = 1.0 / seats;
        Assert.True(that.WinRate > coHoi * 1.15,
            $"Bộ não thật chỉ thắng {that.WinRate:P1}, gần như ngẫu nhiên ({coHoi:P1}) — " +
            "hoặc bot không giỏi hơn thật, hoặc SÀN ĐẤU KHÔNG ĐO ĐƯỢC. Kiểm sàn đấu trước.");

        // And it has to make money off them, which is the number that actually matters.
        Assert.True(that.NetPerRound > 0,
            $"Bộ não thật LỖ {that.NetPerRound:N0}/ván trước bot ngẫu nhiên — đó là đốt tiền nhà cái");

        foreach (var s in ngauNhien)
            Assert.True(that.WinRate > s.WinRate,
                $"Bộ não thật ({that.WinRate:P1}) không thắng nổi bot ngẫu nhiên ({s.WinRate:P1})");

        _out.WriteLine($"\n  ⇒ chênh lệch đo được: {that.WinRate - ngauNhien.Average(s => s.WinRate):P1} tỉ lệ thắng");
    }

    /// <summary>
    /// Baseline of record. Identical brains at every seat must come out roughly level and, above
    /// all, must not leak money as a group: the only thing leaving the table should be the rake.
    ///
    /// A skew here would mean a positional advantage the arena is handing out — which would make
    /// every head-to-head number suspect.
    /// </summary>
    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void Baseline_identical_brains_come_out_level(int seats)
    {
        var ghe = Enumerable.Range(0, seats).Select(i => ($"moc_{i}", Real())).ToList();
        var kq = TienLenArena.Run(ghe, rounds: 2000, bet: 2_000, seed: 424242);

        foreach (var s in kq)
            _out.WriteLine($"  {seats} ghế · ghế {s.Seat}: thắng {s.WinRate:P1} · " +
                           $"lãi/ván {s.NetPerRound,9:N0} · bỏ lượt {s.Passes,5} · nước sai {s.IllegalMoves}");

        Assert.Equal(0, kq.Sum(s => s.IllegalMoves));

        // No seat may stray far from its fair share of wins.
        var coHoi = 1.0 / seats;
        foreach (var s in kq)
            Assert.True(Math.Abs(s.WinRate - coHoi) < 0.08,
                $"Ghế {s.Seat} thắng {s.WinRate:P1} so với kỳ vọng {coHoi:P1} — sàn đấu đang thiên vị vị trí");

        // Money leaving the table is rake and nothing else, so the group total must be negative
        // but small. A positive total would mean the settlement is inventing chips.
        var tong = kq.Sum(s => s.Net);
        _out.WriteLine($"  tổng cả bàn: {tong:N0} chip (phải âm = phế nhà cái, không bao giờ dương)");
        Assert.True(tong <= 0, $"Cả bàn LÃI {tong:N0} chip — quyết toán đang sinh tiền từ không khí");
    }

    /// <summary>
    /// The numbers to beat. Not an assertion about quality — just the record, printed so the next
    /// policy has something concrete to be compared against.
    /// </summary>
    [Fact]
    public void Record_the_current_baseline()
    {
        _out.WriteLine("  MỐC THAM CHIẾU — bộ não hiện tại, 4000 ván mỗi cấu hình\n");

        foreach (var seats in new[] { 2, 3, 4 })
        {
            var ghe = Enumerable.Range(0, seats).Select(i => ($"moc_{i}", Real())).ToList();
            var kq = TienLenArena.Run(ghe, rounds: 4000, bet: 2_000, seed: 99);

            var boLuot = kq.Sum(s => s.Passes) / (double)(4000 * seats);
            _out.WriteLine($"  {seats} ghế: thắng {string.Join(" / ", kq.Select(s => s.WinRate.ToString("P1")))}" +
                           $" · tổng cả bàn {kq.Sum(s => s.Net),12:N0} chip" +
                           $" · bỏ lượt {boLuot:P0} số lượt");
        }

        _out.WriteLine("\n  Bộ não sau PHẢI thắng được những con số này trong CÙNG sàn đấu, cùng hạt giống.");
    }
}
