using System.Diagnostics;
using CardGame.Server.Games.Cards;
using CardGame.Server.Games.MauBinh.Rules;
using Xunit;
using Xunit.Abstractions;

namespace CardGame.Tests;

/// <summary>
/// Tự xếp bài — dùng cho người hết 60 giây và cho bot.
///
/// 🔴 Bài này KHÔNG kiểm "xếp có giỏi không" mà kiểm hai thứ tốn tiền thật:
///   1. KHÔNG BAO GIỜ ra bài lủng — lủng là đền gấp đôi mỗi chi.
///   2. Giữ đúng 13 lá đã chia, không thêm không bớt.
/// </summary>
public class MauBinhTuXepTests(ITestOutputHelper output)
{
    private readonly ITestOutputHelper _out = output;

    [Fact]
    public void Khong_bao_gio_ra_bai_lung_va_giu_du_13_la()
    {
        var rnd = new Random(20260923);
        var dong = new Stopwatch();
        var theoHang = new Dictionary<HangChi, int>();

        const int N = 2_000;
        for (var lan = 0; lan < N; lan++)
        {
            var bo = Enumerable.Range(0, 52).OrderBy(_ => rnd.Next()).Take(13)
                               .Select(o => new Card(o)).ToArray();

            dong.Start();
            var xep = MauBinhTuXep.Xep(bo);
            dong.Stop();

            Assert.False(xep.Lung, $"ra bài LỦNG: {string.Join(' ', bo)}");
            Assert.Equal(5, xep.ChiDuoi.Count);
            Assert.Equal(5, xep.ChiGiua.Count);
            Assert.Equal(3, xep.ChiTren.Count);

            // Đúng 13 lá đã chia, không thêm không bớt.
            Assert.Equal(
                bo.Select(c => c.Ordinal).OrderBy(x => x),
                xep.TatCa.Select(c => c.Ordinal).OrderBy(x => x));

            var h = MauBinhChi.Hang(MauBinhChi.Mark(xep.ChiDuoi));
            theoHang[h] = theoHang.GetValueOrDefault(h) + 1;
        }

        _out.WriteLine($"  {N:N0} bộ bài, trung bình {dong.Elapsed.TotalMilliseconds / N:F1} ms/bộ");
        foreach (var (h, n) in theoHang.OrderByDescending(x => x.Value))
            _out.WriteLine($"    chi dưới {h,-14} {n,5:N0}");

        // Chốt hiệu năng: chạy lúc chốt ván, trên luồng ticker dùng chung CHO MỌI BÀN của
        // game này. Chậm ở đây là cả sảnh khựng. 50 ms/bộ là trần rất rộng.
        Assert.True(dong.Elapsed.TotalMilliseconds / N < 50,
            $"tự xếp quá chậm: {dong.Elapsed.TotalMilliseconds / N:F1} ms/bộ");
    }

    /// <summary>
    /// Bài có bộ mạnh thì bộ đó phải được dùng, không bị cắt vụn — đây là dấu hiệu bộ duyệt
    /// đang chạy đúng chứ không phải chỉ xếp giảm dần rồi cắt.
    /// </summary>
    [Fact]
    public void Biet_giu_bo_manh()
    {
        Card L(int rank, int suit) => new((rank - 1) * 4 + suit);

        // Tứ quý K + tứ quý 7 + xám A → phải ra tứ quý ở chi dưới, và chi trên là xám A.
        var bai = new[]
        {
            L(13, 0), L(13, 1), L(13, 2), L(13, 3),
            L(7, 0), L(7, 1), L(7, 2), L(7, 3),
            L(1, 0), L(1, 1), L(1, 2),
            L(5, 0), L(9, 1),
        };

        var xep = MauBinhTuXep.Xep(bai);
        _out.WriteLine($"  dưới: {string.Join(' ', xep.ChiDuoi)}  ({MauBinhChi.Hang(MauBinhChi.Mark(xep.ChiDuoi))})");
        _out.WriteLine($"  giữa: {string.Join(' ', xep.ChiGiua)}  ({MauBinhChi.Hang(MauBinhChi.Mark(xep.ChiGiua))})");
        _out.WriteLine($"  trên: {string.Join(' ', xep.ChiTren)}  ({MauBinhChi.Hang(MauBinhChi.Mark(xep.ChiTren))})");

        Assert.False(xep.Lung);
        Assert.Equal(HangChi.TuQuy, MauBinhChi.Hang(MauBinhChi.Mark(xep.ChiDuoi)));
        Assert.Equal(HangChi.Xam, MauBinhChi.Hang(MauBinhChi.Mark(xep.ChiTren)));
    }
}
