using System.Text.Json;
using CardGame.Server.Games.Cards;
using CardGame.Server.Games.TienLen.Rules;
using Xunit;
using Xunit.Abstractions;

namespace CardGame.Tests;

/// <summary>
/// QUYẾT TOÁN TIẾN LÊN — phát lại 11 ván THẬT bắt trên dây Go88.
///
/// Bắt gói live ngày 2026-09-23, bàn <c>b = 2.000</c>, 2 người. Tệp gốc nằm NGOÀI repo
/// (chứa uid người chơi thật); dữ liệu ở <c>du-lieu/tlmn-van-that.json</c> đã bỏ hết uid.
///
/// ── BÀI NÀY KIỂM ĐƯỢC GÌ, VÀ KHÔNG KIỂM ĐƯỢC GÌ ─────────────────────────────────────────
/// Kiểm được: nền thua thường 1×, cóng 2×, thối heo đỏ 1×, thối heo đen 0,5×, phế 2%.
/// KHÔNG kiểm được: thối tứ quý 3×, ba đôi thông 1,5×, bốn đôi thông 3× — không ván nào
/// trong bản bắt gói có ai ôm mấy bộ đó. Ba hệ số ấy theo bảng luật của chủ dự án, và bảng
/// đó đã khớp dây ở TOÀN BỘ 5/5 điểm đo được.
/// </summary>
public class TienLenQuyetToanTests(ITestOutputHelper output)
{
    private readonly ITestOutputHelper _out = output;

    private sealed record NguoiThat(int ghe, int wI, int[] conLai, long mX, long m);
    private sealed record VanThat(string ten, long cuoc, NguoiThat[] nguoi);

    private static VanThat[] DocVanThat()
    {
        var d = AppContext.BaseDirectory;
        for (var i = 0; i < 8 && d is not null; i++)
        {
            var t = Path.Combine(d, "du-lieu", "tlmn-van-that.json");
            if (File.Exists(t))
                return JsonSerializer.Deserialize<VanThat[]>(File.ReadAllText(t),
                    new JsonSerializerOptions { PropertyNameCaseInsensitive = true })!;
            d = Path.GetDirectoryName(d);
        }
        throw new FileNotFoundException("Không thấy du-lieu/tlmn-van-that.json");
    }

    [Fact]
    public void Phat_lai_van_that_ra_dung_tung_con_so()
    {
        var lech = new List<string>();
        var soVan = 0;
        var coCong = 0;
        var coHeoDo = 0;
        var coHeoDen = 0;

        foreach (var v in DocVanThat())
        {
            soVan++;
            var vao = v.nguoi
                .Select(x => (x.ghe, x.wI, (IReadOnlyList<Card>)x.conLai.Select(o => new Card(o)).ToArray()))
                .ToList();

            var kq = TienLenQuyetToan.Tinh(vao, v.cuoc);

            for (var i = 0; i < v.nguoi.Length; i++)
            {
                if (v.nguoi[i].mX != kq[i].MX)
                    lech.Add($"{v.ten} ghế{i} (wI={v.nguoi[i].wI}): go88={v.nguoi[i].mX} ta={kq[i].MX}");

                var con = v.nguoi[i].conLai.Select(o => new Card(o)).ToArray();
                if (con.Length == TienLenQuyetToan.SoLaChia) coCong++;
                coHeoDo += con.Count(c => TienLenLuat.LaHeo(c) && c.Suit is Suit.Ro or Suit.Co);
                coHeoDen += con.Count(c => TienLenLuat.LaHeo(c) && c.Suit is Suit.Bich or Suit.Tep);
            }

            _out.WriteLine($"  {v.ten}: go88=[{string.Join(',', v.nguoi.Select(x => x.mX))}] " +
                           $"ta=[{string.Join(',', kq.Select(x => x.MX))}]");
        }

        _out.WriteLine($"  {soVan} ván · cóng {coCong} · heo đỏ {coHeoDo} · heo đen {coHeoDen}");

        // 🔴 Bộ dữ liệu phải THẬT SỰ chạm tới các nhánh, không thì bài này xanh mà chẳng kiểm gì.
        Assert.True(soVan >= 10, $"chỉ có {soVan} ván — quá ít để tin");
        Assert.True(coCong > 0, "bộ dữ liệu không có ván CÓNG nào");
        Assert.True(coHeoDo > 0, "bộ dữ liệu không có ván nào ôm heo ĐỎ");
        Assert.True(coHeoDen > 0, "bộ dữ liệu không có ván nào ôm heo ĐEN");

        Assert.True(lech.Count == 0, $"{lech.Count} chỗ lệch:\n  " + string.Join("\n  ", lech));
    }

    /// <summary>
    /// 🔴 BẢO TOÀN: tổng <c>mX</c> của cả bàn phải bằng ĐÚNG phần phế bị cắt, không hơn.
    /// Đây là chốt duy nhất bắt được lỗi "in tiền" ở những ván chưa ai đo — đặc biệt ở ba hệ
    /// số thối chưa đo được (tứ quý, ba/bốn đôi thông).
    /// </summary>
    [Fact]
    public void Khong_bao_gio_in_tien()
    {
        var rnd = new Random(20260923);
        const long cuoc = 1000;

        for (var lan = 0; lan < 20_000; lan++)
        {
            var soNguoi = 2 + rnd.Next(3);
            var bo = Enumerable.Range(0, 52).OrderBy(_ => rnd.Next()).ToArray();

            var nguoi = new List<(int, int, IReadOnlyList<Card>)>();
            for (var i = 0; i < soNguoi; i++)
            {
                // Người về nhất hết bài; những người khác giữ 0..13 lá ngẫu nhiên.
                var soLa = i == 0 ? 0 : rnd.Next(0, 14);
                nguoi.Add((i, i == 0 ? 1 : i + 1,
                    bo.Skip(i * 13).Take(soLa).Select(o => new Card(o)).ToArray()));
            }

            var kq = TienLenQuyetToan.Tinh(nguoi, cuoc);
            var tong = kq.Sum(x => x.MX);
            var thu = kq.Where(x => x.MX < 0).Sum(x => -x.MX);
            var pheMongDoi = (long)Math.Floor(thu * TienLenQuyetToan.PheNhaCai);

            Assert.True(tong == -pheMongDoi,
                $"tổng mX = {tong}, phải bằng -{pheMongDoi} (phế trên {thu})");
        }
    }

    /// <summary>
    /// 🔴 Cờ THỐI và TIỀN thối phải đi đôi. Client tự chấm cờ để bật hiệu ứng "THỐI"
    /// (<c>checkThoi</c>); nếu ta tính tiền thối ở ván client không bật hiệu ứng — hoặc ngược
    /// lại — thì màn hình và số tiền nói hai chuyện khác nhau mà không có lỗi nào.
    /// </summary>
    [Fact]
    public void Co_thoi_va_tien_thoi_luon_di_doi()
    {
        var rnd = new Random(1102);
        const long cuoc = 1000;

        for (var lan = 0; lan < 20_000; lan++)
        {
            var soLa = rnd.Next(1, 14);
            var con = Enumerable.Range(0, 52).OrderBy(_ => rnd.Next()).Take(soLa)
                                .Select(o => new Card(o)).ToArray();

            var kq = TienLenQuyetToan.Tinh(
                [(0, 1, Array.Empty<Card>()), (1, 2, con)], cuoc);

            var coThoi = kq[1].Thoi;
            // Nền (1× hoặc 2×) là phần KHÔNG phải thối; phần vượt lên mới là tiền thối.
            var nen = con.Length == TienLenQuyetToan.SoLaChia ? 2 * cuoc : cuoc;
            var tienThoi = -kq[1].MX - nen;

            Assert.True(coThoi == tienThoi > 0,
                $"lệch: cờ thối={coThoi} nhưng tiền thối={tienThoi} — bài [{string.Join(' ', con)}]");
        }
    }

    /// <summary>Ba hệ số CHƯA ĐO ĐƯỢC — khoá lại theo đúng bảng luật của chủ dự án.</summary>
    [Fact]
    public void Ba_he_so_theo_luat_nha()
    {
        Card L(int bac, int chat)
        {
            var rank = bac == 14 ? 1 : bac == 15 ? 2 : bac;
            return new Card((rank - 1) * 4 + chat);
        }
        const long cuoc = 1000;

        long Mat(params Card[] con) =>
            -TienLenQuyetToan.Tinh([(0, 1, Array.Empty<Card>()), (1, 2, con)], cuoc)[1].MX;

        // Tứ quý K + một lá vô hại ⇒ nền 1× + tứ quý 3× = 4×
        Assert.Equal(4 * cuoc, Mat(L(13, 0), L(13, 1), L(13, 2), L(13, 3), L(5, 0)));

        // Ba đôi thông 5-6-7 ⇒ nền 1× + 1,5× = 2,5×
        Assert.Equal(25 * cuoc / 10,
            Mat(L(5, 0), L(5, 1), L(6, 0), L(6, 1), L(7, 0), L(7, 1)));

        // Bốn đôi thông 5-6-7-8 ⇒ nền 1× + 3× = 4×  (KHÔNG cộng dồn cả 3 lẫn 4 đôi thông)
        Assert.Equal(4 * cuoc,
            Mat(L(5, 0), L(5, 1), L(6, 0), L(6, 1), L(7, 0), L(7, 1), L(8, 0), L(8, 1)));

        // Heo đỏ 1× · heo đen 0,5× — hai cái này ĐÃ ĐO, khoá cho chắc.
        Assert.Equal(2 * cuoc, Mat(L(15, 2)));            // nền 1× + heo rô 1×
        Assert.Equal(15 * cuoc / 10, Mat(L(15, 0)));      // nền 1× + heo bích 0,5×
    }
}
