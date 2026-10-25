using CardGame.Server.Simms;
using Xunit;

namespace CardGame.Tests;

/// <summary>
/// Chat của bot phải KHỚP với bài và kết quả thật của nó.
///
/// Vì sao đáng một bộ kiểm riêng: cuối ván <c>cmd 1502</c> lật bài và điểm của tất cả mọi người
/// ra màn hình. Một con bot vừa thua mà khoe "9 nút nè bà con" thì người chơi đối chiếu được
/// trong một giây — chat lúc đó không làm sảnh sinh động nữa mà thành thứ chỉ mặt bot.
/// Đây là loại lỗi KHÔNG bao giờ làm văng exception, nên không có bộ kiểm thì không ai biết.
///
/// Cách kiểm: quét TOÀN BỘ tổ hợp (thắng/thua × điểm 0..9 × có/không bộ tây), mỗi tổ hợp bốc
/// nhiều lần, và đòi không bao giờ lọt ra câu mâu thuẫn.
/// </summary>
public class BotChatTests
{
    private const int SoLanBoc = 400;

    private static readonly string[] CauThang =
        ["9 nút nè bà con", "Ba con tây nè", "Thần rùa nhập rồi!", "Bài đẹp ghê", "May quá mấy bạn", "Mày hả bưởi"];

    private static readonly string[] CauThua =
        ["Đen quá ông giáo ạ", "Lại thua rồi", "Xui quá anh em ơi"];

    private static IEnumerable<BotChat.KetQuaVan> MoiToHop()
    {
        foreach (var thang in new[] { true, false })
        foreach (var boTay in new[] { true, false })
        for (var diem = 0; diem <= 9; diem++)
        {
            yield return new BotChat.KetQuaVan(thang, diem, boTay);
        }
    }

    [Fact]
    public void Bot_thua_khong_bao_gio_noi_cau_cua_nguoi_thang()
    {
        var r = new Random(1);
        foreach (var k in MoiToHop().Where(x => !x.Thang))
        {
            for (var i = 0; i < SoLanBoc; i++)
            {
                var cau = BotChat.ChonCau(k, r);
                Assert.False(cau is not null && CauThang.Contains(cau),
                    $"bot THUA (điểm {k.Diem}, bộ tây {k.CoBoTay}) lại nói câu của người thắng: \"{cau}\"");
            }
        }
    }

    [Fact]
    public void Bot_thang_khong_bao_gio_than_tho()
    {
        var r = new Random(2);
        foreach (var k in MoiToHop().Where(x => x.Thang))
        {
            for (var i = 0; i < SoLanBoc; i++)
            {
                var cau = BotChat.ChonCau(k, r);
                Assert.False(cau is not null && CauThua.Contains(cau),
                    $"bot THẮNG (điểm {k.Diem}, bộ tây {k.CoBoTay}) lại than thở: \"{cau}\"");
            }
        }
    }

    [Fact]
    public void Chi_khoe_chin_nut_khi_dung_chin_diem()
    {
        var r = new Random(3);
        foreach (var k in MoiToHop().Where(x => x.Diem != 9))
        {
            for (var i = 0; i < SoLanBoc; i++)
            {
                Assert.NotEqual("9 nút nè bà con", BotChat.ChonCau(k, r));
            }
        }
    }

    [Fact]
    public void Chi_khoe_ba_con_tay_khi_that_su_co_bo_tay()
    {
        var r = new Random(4);
        foreach (var k in MoiToHop().Where(x => !x.CoBoTay))
        {
            for (var i = 0; i < SoLanBoc; i++)
            {
                Assert.NotEqual("Ba con tây nè", BotChat.ChonCau(k, r));
            }
        }
    }

    [Fact]
    public void Chi_khen_bai_dep_khi_bai_that_su_cao()
    {
        var r = new Random(5);
        foreach (var k in MoiToHop().Where(x => x.Diem < 7))
        {
            for (var i = 0; i < SoLanBoc; i++)
            {
                Assert.NotEqual("Bài đẹp ghê", BotChat.ChonCau(k, r));
            }
        }
    }

    /// <summary>
    /// Thắng bằng 9 nút mà kêu "may quá" thì nghe sai — may là khi thắng bằng bài thường.
    /// </summary>
    [Fact]
    public void Khong_goi_la_may_khi_thang_bang_bai_cao()
    {
        var r = new Random(6);
        foreach (var k in MoiToHop().Where(x => x.Thang && x.Diem >= 7))
        {
            for (var i = 0; i < SoLanBoc; i++)
            {
                Assert.NotEqual("May quá mấy bạn", BotChat.ChonCau(k, r));
            }
        }
    }

    /// <summary>
    /// Mọi tổ hợp đều phải có ít nhất một câu nói được, nếu không bot sẽ câm vĩnh viễn ở
    /// một số trạng thái và im lặng có quy luật cũng là một dấu hiệu.
    /// </summary>
    [Fact]
    public void To_hop_nao_cung_co_it_nhat_mot_cau_hop_le()
    {
        var r = new Random(7);
        foreach (var k in MoiToHop())
        {
            Assert.NotNull(BotChat.ChonCau(k, r));
        }
    }

    /// <summary>
    /// Phải dùng ĐÚNG bộ 10 câu mà client cho người thật bấm
    /// (<c>BaCayController.getListChatDefaultText</c>). Một câu lạ là người chơi nhận ra ngay
    /// vì bảng chat của họ chỉ có 10 lựa chọn đó.
    /// </summary>
    [Fact]
    public void Chi_dung_dung_bo_cau_cua_client()
    {
        string[] boCuaClient =
        [
            "9 nút nè bà con", "Đen quá ông giáo ạ", "Tiếp nào", "Thần rùa nhập rồi!", "Lại thua rồi",
            "Ba con tây nè", "Xui quá anh em ơi", "Bài đẹp ghê", "Mày hả bưởi", "May quá mấy bạn",
        ];

        var r = new Random(8);
        foreach (var k in MoiToHop())
        {
            for (var i = 0; i < SoLanBoc; i++)
            {
                var cau = BotChat.ChonCau(k, r);
                Assert.Contains(cau, boCuaClient);
            }
        }
    }
}
