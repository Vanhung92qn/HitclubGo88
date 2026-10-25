using System.Text.Json;
using CardGame.Server.Games.Cards;
using CardGame.Server.Games.MauBinh.Rules;
using Xunit;
using Xunit.Abstractions;

namespace CardGame.Tests;

/// <summary>
/// QUYẾT TOÁN MẬU BINH — phát lại 6 ván THẬT bắt được trên dây Go88 và đòi bản của ta ra
/// ĐÚNG TỪNG CON SỐ: lưới <c>sc</c>, <c>psh</c>, <c>psl</c>, <c>tp</c>, <c>mX</c>.
///
/// ── VÌ SAO ĐÂY LÀ PHÉP KIỂM ĐÁNG GIÁ NHẤT CỦA MẬU BINH ──────────────────────────────────
/// Luật tiền Mậu Binh KHÔNG có một dòng nào trong client — client chỉ vẽ theo số server gửi.
/// Nghĩa là nếu ta tự nghĩ ra công thức thì không có gì đối chiếu, và sai sót chỉ lộ ra khi
/// người chơi đã mất tiền. Nhưng bản bắt gói có 6 ván thật với đủ 2, 3 và 4 người, có cả sập
/// hầm lẫn sập làng lẫn thưởng cù lũ chi giữa — đủ để khoá toàn bộ công thức.
///
/// Dữ liệu ở <c>du-lieu/maubinh-van-that.json</c>, đã bỏ hết uid người chơi thật.
/// Hợp đồng: <c>docs/GO88-MAUBINH-HOP-DONG.md</c> §5.
/// </summary>
public class MauBinhSettlementTests(ITestOutputHelper output)
{
    private readonly ITestOutputHelper _out = output;

    private sealed record NguoiThat(int ghe, int[] cs, int[][] sc, int psh, int psl, int rp, int tp, long mX);
    private sealed record VanThat(string ten, long cuoc, NguoiThat[] nguoi, bool hsh, bool hsl, bool hsc, bool hb, int nbSCs);

    private static VanThat[] DocVanThat()
    {
        var d = AppContext.BaseDirectory;
        for (var i = 0; i < 8 && d is not null; i++)
        {
            var t = Path.Combine(d, "du-lieu", "maubinh-van-that.json");
            if (File.Exists(t))
                return JsonSerializer.Deserialize<VanThat[]>(File.ReadAllText(t),
                    new JsonSerializerOptions { PropertyNameCaseInsensitive = true })!;
            d = Path.GetDirectoryName(d);
        }
        throw new FileNotFoundException("Không thấy du-lieu/maubinh-van-that.json");
    }

    [Fact]
    public void Phat_lai_6_van_that_ra_dung_tung_con_so()
    {
        var lech = new List<string>();
        var soVan = 0;

        foreach (var v in DocVanThat())
        {
            soVan++;
            var bai = v.nguoi
                .Select(x => (x.ghe, BaiXep.Tu13La([.. x.cs.Select(o => new Card(o))])))
                .ToList();

            var kq = MauBinhSettlement.Tinh(bai, v.cuoc);

            for (var i = 0; i < v.nguoi.Length; i++)
            {
                var mong = v.nguoi[i];
                var that = kq[i];

                for (var c = 0; c < 3; c++)
                {
                    var a = string.Join(',', mong.sc[c]);
                    var b = string.Join(',', that.Sc[c]);
                    if (a != b) lech.Add($"{v.ten} ghế{i} chi{c}: go88=[{a}] ta=[{b}]");
                }
                if (mong.psh != that.Psh) lech.Add($"{v.ten} ghế{i} psh: go88={mong.psh} ta={that.Psh}");
                if (mong.psl != that.Psl) lech.Add($"{v.ten} ghế{i} psl: go88={mong.psl} ta={that.Psl}");
                if (mong.tp != that.Tp) lech.Add($"{v.ten} ghế{i} tp: go88={mong.tp} ta={that.Tp}");
                if (mong.mX != that.MX) lech.Add($"{v.ten} ghế{i} mX: go88={mong.mX} ta={that.MX}");
            }

            _out.WriteLine($"  {v.ten}: {v.nguoi.Length} người, tp go88=[{string.Join(',', v.nguoi.Select(x => x.tp))}] " +
                           $"ta=[{string.Join(',', kq.Select(x => x.Tp))}]");
        }

        Assert.Equal(6, soVan);
        Assert.True(lech.Count == 0, $"{lech.Count} chỗ lệch:\n  " + string.Join("\n  ", lech.Take(25)));
    }

    /// <summary>
    /// 🔴 BẤT BIẾN BẢO TOÀN: tổng <c>tp</c> của cả bàn phải bằng 0 — tiền chỉ chuyển từ túi
    /// này sang túi kia, không sinh ra. Đã kiểm đúng trên cả 6 ván thật (24−13−11 = 0 và
    /// 10+10−11−9 = 0), và đây là chốt duy nhất bắt được lỗi "in tiền" ở những ván chưa ai đo.
    /// </summary>
    [Fact]
    public void Tong_tp_luon_bang_0_tren_van_ngau_nhien()
    {
        var rnd = new Random(20260923);
        var xau = 0;

        for (var lan = 0; lan < 30_000; lan++)
        {
            var soNguoi = 2 + rnd.Next(3);              // 2..4
            var bo = Enumerable.Range(0, 52).OrderBy(_ => rnd.Next()).ToArray();

            var bai = new List<(int, BaiXep)>();
            for (var i = 0; i < soNguoi; i++)
                bai.Add((i, BaiXep.Tu13La([.. bo.Skip(i * 13).Take(13).Select(o => new Card(o))])));

            var kq = MauBinhSettlement.Tinh(bai, 100);
            if (kq.Sum(x => x.Tp) != 0) xau++;
        }

        Assert.Equal(0, xau);
        _out.WriteLine("  30.000 ván ngẫu nhiên (2–4 người), tổng tp luôn = 0");
    }

    /// <summary>
    /// Lưới <c>sc</c> phải ĐỐI XỨNG: <c>sc[i][j] == -sc[j][i]</c>. Lệch là bàn không bảo toàn
    /// tiền, và kiểu lệch ấy chỉ lộ ở những ván hiếm.
    /// </summary>
    [Fact]
    public void Luoi_sc_doi_xung()
    {
        var rnd = new Random(1102);
        for (var lan = 0; lan < 5_000; lan++)
        {
            var soNguoi = 2 + rnd.Next(3);
            var bo = Enumerable.Range(0, 52).OrderBy(_ => rnd.Next()).ToArray();
            var bai = Enumerable.Range(0, soNguoi)
                .Select(i => (i, BaiXep.Tu13La([.. bo.Skip(i * 13).Take(13).Select(o => new Card(o))])))
                .ToList();

            var kq = MauBinhSettlement.Tinh(bai, 100);

            for (var i = 0; i < soNguoi; i++)
            for (var j = 0; j < soNguoi; j++)
            {
                if (i == j) continue;
                var ki = j < i ? j : j - 1;
                var kj = i < j ? i : i - 1;
                for (var c = 0; c < 3; c++)
                    Assert.True(kq[i].Sc[c][ki] == -kq[j].Sc[c][kj],
                        $"lệch đối xứng: sc[{i}][{j}][{c}]={kq[i].Sc[c][ki]} vs sc[{j}][{i}][{c}]={kq[j].Sc[c][kj]}");
            }
        }
    }

    /// <summary>Phế 2% chỉ thu bên thắng — 7 mốc đo được trên dây.</summary>
    [Theory]
    [InlineData(1, 98)]
    [InlineData(3, 294)]
    [InlineData(4, 392)]
    [InlineData(6, 588)]
    [InlineData(8, 784)]
    [InlineData(10, 980)]
    [InlineData(24, 2352)]
    [InlineData(-1, -100)]
    [InlineData(-13, -1300)]
    public void Phe_2_phan_tram_chi_thu_ben_thang(int tp, long mongDoi)
    {
        var tho = tp * 100L;
        var mX = tho > 0 ? tho - (long)Math.Floor(tho * MauBinhSettlement.PheNhaCai) : tho;
        Assert.Equal(mongDoi, mX);
    }
}
