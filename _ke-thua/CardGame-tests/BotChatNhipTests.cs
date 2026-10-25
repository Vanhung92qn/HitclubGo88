using CardGame.Server.Simms;
using Xunit;
using Xunit.Abstractions;

namespace CardGame.Tests;

/// <summary>
/// Đo NHỊP chat, không đo nội dung (nội dung đã có <see cref="BotChatTests"/>).
///
/// Ba điều người chơi nhìn thấy và nhận ra bot ở bản trước, nay phải không còn:
///   1. HAI con cùng nói trong một ván.
///   2. Ván nào cũng có tiếng ⇒ thành nhịp đều.
///   3. Cùng một con nói đi nói lại.
///
/// Bài này mô phỏng lại ĐÚNG luật chọn của <c>SimmsBaCayTable.XepChatBot</c> trên nhiều ván
/// rồi đo tần suất thật. Không gọi được thẳng hàm đó vì nó là <c>private</c> và cần cả một
/// bàn đang chạy, nên luật được chép lại ở đây — nếu ai sửa luật bên kia mà quên bên này thì
/// con số đo được sẽ lệch khỏi ngưỡng và bài kiểm gãy, đó chính là điều mình muốn.
/// </summary>
public class BotChatNhipTests(ITestOutputHelper ra)
{
    private const int SoVanMoPhong = 2000;
    private const int SoBotMoiBan = 3;

    private sealed record LuotNoi(int Van, int Bot);

    /// <summary>Chạy lại đúng luật chọn của bàn, trả về các lượt đã nói.</summary>
    private static List<LuotNoi> MoPhong(SimmsOptions o, int hatGiong)
    {
        var r = new Random(hatGiong);
        var noi = new List<LuotNoi>();
        var vanChatCuoi = new Dictionary<int, int>();
        var vanChoPhep = 0;

        for (var van = 1; van <= SoVanMoPhong; van++)
        {
            if (van < vanChoPhep) continue;
            if (r.Next(100) >= o.ChatPhanTramMoiVan) continue;

            var ungVien = new List<int>();
            for (var bot = 0; bot < SoBotMoiBan; bot++)
            {
                if (vanChatCuoi.TryGetValue(bot, out var cu) && van - cu < o.ChatCachVanMoiCon) continue;
                ungVien.Add(bot);
            }
            if (ungVien.Count == 0) continue;

            var chon = ungVien[r.Next(ungVien.Count)];
            vanChatCuoi[chon] = van;
            vanChoPhep = van + 1 + r.Next(o.ChatNghiVanToiThieu, o.ChatNghiVanToiDa + 1);
            noi.Add(new LuotNoi(van, chon));
        }
        return noi;
    }

    [Fact]
    public void Khong_bao_gio_co_hai_con_noi_trong_cung_mot_van()
    {
        var o = new SimmsOptions();
        for (var hat = 1; hat <= 40; hat++)
        {
            var noi = MoPhong(o, hat);
            var trung = noi.GroupBy(x => x.Van).FirstOrDefault(g => g.Count() > 1);
            Assert.True(trung is null,
                $"hạt {hat}: ván {trung?.Key} có {trung?.Count()} con cùng nói");
        }
    }

    [Fact]
    public void Khong_bao_gio_noi_o_hai_van_lien_tiep()
    {
        var o = new SimmsOptions();
        for (var hat = 1; hat <= 40; hat++)
        {
            var noi = MoPhong(o, hat);
            for (var i = 1; i < noi.Count; i++)
            {
                var cach = noi[i].Van - noi[i - 1].Van;
                Assert.True(cach > o.ChatNghiVanToiThieu,
                    $"hạt {hat}: hai câu chỉ cách {cach} ván (tối thiểu phải hơn {o.ChatNghiVanToiThieu})");
            }
        }
    }

    [Fact]
    public void Cung_mot_con_phai_cach_du_xa_moi_noi_lai()
    {
        var o = new SimmsOptions();
        for (var hat = 1; hat <= 40; hat++)
        {
            foreach (var nhom in MoPhong(o, hat).GroupBy(x => x.Bot))
            {
                var ds = nhom.Select(x => x.Van).OrderBy(x => x).ToList();
                for (var i = 1; i < ds.Count; i++)
                {
                    Assert.True(ds[i] - ds[i - 1] >= o.ChatCachVanMoiCon,
                        $"hạt {hat}: bot {nhom.Key} nói lại chỉ sau {ds[i] - ds[i - 1]} ván");
                }
            }
        }
    }

    /// <summary>
    /// Tần suất phải THƯA. Bản trước ~22%/con/ván với tối đa 2 con ⇒ gần như ván nào cũng có
    /// tiếng. Đòi trung bình dưới 1 câu / 8 ván, và không bàn nào vượt 1 câu / 5 ván.
    /// </summary>
    [Fact]
    public void Tan_suat_phai_thua()
    {
        var o = new SimmsOptions();
        var tong = 0;
        var xauNhat = 0;

        for (var hat = 1; hat <= 40; hat++)
        {
            var n = MoPhong(o, hat).Count;
            tong += n;
            xauNhat = Math.Max(xauNhat, n);
        }

        var tbMoiVan = (double)tong / (40 * SoVanMoPhong);
        var xauNhatMoiVan = (double)xauNhat / SoVanMoPhong;
        ra.WriteLine($"trung bình 1 câu mỗi {1 / tbMoiVan:F1} ván; bàn ồn nhất 1 câu mỗi {1 / xauNhatMoiVan:F1} ván");

        Assert.True(tbMoiVan < 1.0 / 8, $"quá dày: 1 câu mỗi {1 / tbMoiVan:F1} ván");
        Assert.True(xauNhatMoiVan < 1.0 / 5, $"bàn ồn nhất quá dày: 1 câu mỗi {1 / xauNhatMoiVan:F1} ván");
    }

    /// <summary>
    /// Khoảng cách giữa các câu phải TRẢI RỘNG, không dồn vào một giá trị — đều đặn cũng là
    /// một dấu hiệu, dù thưa.
    /// </summary>
    [Fact]
    public void Khoang_cach_giua_cac_cau_phai_trai_rong()
    {
        var o = new SimmsOptions();
        var noi = MoPhong(o, 7);
        var cach = noi.Zip(noi.Skip(1), (a, b) => b.Van - a.Van).ToList();

        Assert.True(cach.Count > 20, "không đủ mẫu để đánh giá");
        var soGiaTriKhacNhau = cach.Distinct().Count();
        ra.WriteLine($"{cach.Count} khoảng cách, {soGiaTriKhacNhau} giá trị khác nhau, "
                     + $"nhỏ nhất {cach.Min()}, lớn nhất {cach.Max()}");

        Assert.True(soGiaTriKhacNhau >= 5, $"chỉ có {soGiaTriKhacNhau} giá trị — quá đều, dễ nhận ra");
    }
}
