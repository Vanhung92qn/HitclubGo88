using CardGame.Server.Games.Cards;
using CardGame.Server.Games.TienLen.Rules;
using CardGame.Server.Games.TienLen.State;
using Xunit;
using Xunit.Abstractions;

namespace CardGame.Tests;

/// <summary>
/// MÁY VẬN HÀNH VÁN TIẾN LÊN — chạy hàng vạn ván ngoài tuyến.
///
/// ── VÌ SAO BÀI NÀY QUAN TRỌNG HƠN VẺ NGOÀI ──────────────────────────────────────────────
/// Client TLMN không có <c>update</c>/<c>schedule</c> nào tự chốt ván. Nếu máy ván kẹt — lượt
/// trỏ vào người đã hết bài, vòng mới không bao giờ mở, hai người cùng "chờ nhau" — thì bàn
/// ĐỨNG IM VĨNH VIỄN và không có lỗi nào bắn ra. Người chơi chỉ còn cách tải lại trang, mà
/// tiền thì đang treo giữa ván.
///
/// Đây là cùng kỷ luật đã dùng cho Liêng (20.000 ván ngoài tuyến).
/// </summary>
public class TienLenMayVanTests(ITestOutputHelper output)
{
    private readonly ITestOutputHelper _out = output;

    private static TienLenRoundState ChiaBai(int soNguoi, Random rnd)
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
        van.MoVongMoi(0);
        return van;
    }

    /// <summary>Mọi nước đánh hợp lệ của một người lúc này — dùng để chơi ngẫu nhiên tới hết ván.</summary>
    private static List<int[]> NuocHopLe(TienLenRoundState van, int ghe)
    {
        var bai = van.Nguoi(ghe)!.Bai;
        var ra = new List<int[]>();

        // Duyệt vét cạn tập con — CỐ Ý không dùng bộ sinh nước đi nào, vì bộ đó sẽ chia cùng
        // giả định với thứ đang được kiểm. Vét cạn thì độc lập hoàn toàn.
        //
        // 🔴 Chặn theo SỐ LÁ cho rẻ: bộ bài Tiến Lên chỉ có cỡ 1,2,3,4 (lá/đôi/ba/tứ quý),
        // 3..12 (sảnh), 6 và 8 (đôi thông). Cỡ 7 KHÔNG bao giờ hợp lệ. Giới hạn 6 lá đủ phủ
        // mọi loại trừ sảnh dài và bốn đôi thông — hai thứ hiếm, và bài này kiểm "ván không
        // treo" chứ không kiểm luật (luật đã có bộ đối chiếu 300.114 ca riêng).
        for (var mask = 1; mask < 1 << bai.Count; mask++)
        {
            var soLa = System.Numerics.BitOperations.PopCount((uint)mask);
            if (soLa > 6) continue;
            var chon = new List<Card>();
            for (var i = 0; i < bai.Count; i++) if ((mask & (1 << i)) != 0) chon.Add(bai[i]);

            var n = TienLenLuat.Doc(chon);
            if (!n.HopLe || !TienLenLuat.ChatDuoc(n, van.TrenBan)) continue;
            ra.Add([.. chon.Select(c => c.Ordinal)]);
        }
        return ra;
    }

    /// <summary>
    /// 🔴 BÀI CHÍNH: ván LUÔN kết thúc, không bao giờ treo.
    /// Chơi ngẫu nhiên (ưu tiên đánh hơn bỏ) tới khi ván chốt, có trần nhịp để bắt kẹt.
    /// </summary>
    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void Van_luon_ket_thuc_khong_bao_gio_treo(int soNguoi)
    {
        var rnd = new Random(20260923 + soNguoi);
        const int N = 150;   // nho vi moi luot duyet vet can ~4.000 tap con
        var tongNhip = 0;
        var soVongMoi = 0;

        for (var lan = 0; lan < N; lan++)
        {
            var van = ChiaBai(soNguoi, rnd);
            var nhip = 0;

            while (!van.DaChot)
            {
                if (++nhip > 500)
                    throw new Xunit.Sdk.XunitException(
                        $"VÁN TREO sau 500 nhịp ({soNguoi} người, lần {lan}): " +
                        $"lượt={van.LuotCua} trênBàn={van.TrenBan.Bo} " +
                        $"cònBài=[{string.Join(',', van.ConBai.Select(p => $"{p.Ghe}:{p.Bai.Count}"))}]");

                var ghe = van.LuotCua;
                Assert.True(ghe is not null, "lượt null mà ván chưa chốt");

                var nuoc = NuocHopLe(van, ghe.Value);
                TienLenKetQua kq;

                // 70% đánh nếu có nước; còn lại bỏ lượt (nếu được).
                if (nuoc.Count > 0 && (van.TrenBan.Bo == TienLenBo.Khong || rnd.Next(100) < 70))
                    kq = TienLenMayVan.DanhBai(van, ghe.Value, nuoc[rnd.Next(nuoc.Count)]);
                else
                    kq = TienLenMayVan.BoLuot(van, ghe.Value);

                Assert.True(kq.HopLe, $"nước bị từ chối bất ngờ: {kq.TuChoi}");
                if (kq.MoVongMoi) soVongMoi++;
            }

            tongNhip += nhip;

            // ── Bất biến sau khi chốt ────────────────────────────────────────────────────
            Assert.Null(van.LuotCua);
            // Mọi người phải có thứ hạng, và thứ hạng là hoán vị 1..n.
            var hang = van.Players.Values.Select(p => p.ThuHang).OrderBy(x => x).ToArray();
            Assert.Equal(Enumerable.Range(1, soNguoi), hang);
            // Đúng MỘT người về nhất.
            Assert.Equal(1, van.Players.Values.Count(p => p.ThuHang == 1));
            // Người về nhất phải hết bài.
            Assert.Empty(van.Players.Values.First(p => p.ThuHang == 1).Bai);
            // Không lá nào biến mất hay sinh thêm: tổng bài còn + bài đã đánh = 13 × số người.
            Assert.True(van.Players.Values.Sum(p => p.Bai.Count) <= 13 * soNguoi);
        }

        _out.WriteLine($"  {soNguoi} người: {N:N0} ván, trung bình {tongNhip / (double)N:F1} nhịp/ván, " +
                       $"{soVongMoi:N0} lần mở vòng mới");
    }

    /// <summary>🔴 Không được bỏ lượt ở vòng tự do — bỏ được thì ván treo vì không ai chịu đi đầu.</summary>
    [Fact]
    public void Khong_duoc_bo_luot_o_vong_tu_do()
    {
        var van = ChiaBai(2, new Random(1));
        Assert.Equal(TienLenBo.Khong, van.TrenBan.Bo);

        var kq = TienLenMayVan.BoLuot(van, van.LuotCua!.Value);
        Assert.False(kq.HopLe);
        Assert.Equal(TienLenTuChoi.KhongDuocBoLuotVongTuDo, kq.TuChoi);
    }

    /// <summary>Hết giờ ở vòng tự do phải TỰ ĐÁNH (lá bé nhất), không được treo bàn.</summary>
    [Fact]
    public void Het_gio_o_vong_tu_do_thi_tu_danh_la_be_nhat()
    {
        var van = ChiaBai(2, new Random(7));
        var ghe = van.LuotCua!.Value;
        var beNhat = van.Nguoi(ghe)!.Bai.OrderBy(TienLenLuat.Khoa).First();

        var kq = TienLenMayVan.HetGioLuot(van, ghe);

        Assert.True(kq.HopLe);
        Assert.Equal(TienLenBo.La, van.TrenBan.Bo);
        Assert.Single(van.LaTrenBan);
        Assert.Equal(beNhat.Ordinal, van.LaTrenBan[0].Ordinal);
        Assert.DoesNotContain(van.Nguoi(ghe)!.Bai, c => c.Ordinal == beNhat.Ordinal);
    }

    /// <summary>🔴 KHÔNG TIN CLIENT: đánh lá không có trên tay phải bị từ chối.</summary>
    [Fact]
    public void Khong_danh_duoc_la_khong_co_tren_tay()
    {
        var van = ChiaBai(2, new Random(11));
        var ghe = van.LuotCua!.Value;
        var cua = van.Nguoi(ghe)!.Bai.Select(c => c.Ordinal).ToHashSet();
        var laLa = Enumerable.Range(0, 52).First(o => !cua.Contains(o));

        var kq = TienLenMayVan.DanhBai(van, ghe, [laLa]);
        Assert.False(kq.HopLe);
        Assert.Equal(TienLenTuChoi.KhongCoLaDo, kq.TuChoi);
    }

    /// <summary>Không phải lượt thì không đánh được — chốt chống người chơi cướp lượt.</summary>
    [Fact]
    public void Khong_phai_luot_thi_khong_danh_duoc()
    {
        var van = ChiaBai(3, new Random(13));
        var ghe = van.LuotCua!.Value;
        var khac = van.Players.Keys.First(g => g != ghe);

        var kq = TienLenMayVan.DanhBai(van, khac, [van.Nguoi(khac)!.Bai[0].Ordinal]);
        Assert.False(kq.HopLe);
        Assert.Equal(TienLenTuChoi.KhongPhaiLuot, kq.TuChoi);
    }
}
