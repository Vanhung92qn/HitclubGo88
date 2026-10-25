using System.Text;
using CardGame.Server.Simms;
using Xunit;

namespace CardGame.Tests;

/// <summary>
/// Khung Simms đọc theo VỊ TRÍ, nên mọi lỗi ở đây đều là lỗi lệch ô — im lặng, không ngoại lệ
/// nào được ném, chỉ là dữ liệu sai. Bộ kiểm này khoá lại đúng những vị trí đã có thật trên dây.
///
/// Trọng tâm: <see cref="SimmsFrame.OThuTu"/>. Mật khẩu bàn nằm ở ô thứ tư, và khung vào bàn có
/// tới BỐN hình dạng với số ô khác nhau — chỉ hình dạng ngắn nhất mới có mật khẩu ở ô cuối. Đọc
/// theo ô cuối thì ba dạng còn lại nhận nhầm <c>true</c> / <c>{m:…}</c> / <c>gid</c>, và hậu quả
/// là bàn khoá từ chối cả người gõ ĐÚNG mật khẩu.
/// </summary>
public class SimmsFrameTests
{
    private static SimmsFrame Doc(string json) =>
        SimmsFrame.Doc(Encoding.UTF8.GetBytes(json))
        ?? throw new Xunit.Sdk.XunitException("không phân tích được khung: " + json);

    [Theory]
    // GamePlayManager.joinRoom — dạng thường
    [InlineData("""[3,"Simms",181,"matkhau"]""", "matkhau")]
    // GamePlayManager.joinRoom(..., isConfirmedPassword: true) — ô cuối là `true`
    [InlineData("""[3,"Simms",181,"matkhau",true]""", "matkhau")]
    // GamePlayManager.joinRoomAndBuyIn — ô cuối là object tiền mua chip
    [InlineData("""[3,"Simms",181,"matkhau",null,{"m":50000}]""", "matkhau")]
    // GamePlayManager.joinRoomWithGameID — ô cuối là gid
    [InlineData("""[8,"Simms",181,"matkhau",15]""", "matkhau")]
    public void MatKhauLuonNamOOThuTu(string khung, string mongDoi)
    {
        Assert.Equal(mongDoi, Doc(khung).OThuTu);
    }

    [Fact]
    public void KhungVaoBanKhongCoMatKhauThiOThuTuRong()
    {
        var k = Doc("""[3,"Simms",181,""]""");
        Assert.Equal(string.Empty, k.OThuTu);
        Assert.Equal(181, k.RoomId);
    }

    [Fact]
    public void KhungDangNhapNamOThuTuRongChuKhongPhaiToken()
    {
        // [1, zone, "", "", {payload}] — hai ô rỗng ở giữa là di sản Go88. Token nằm ở ô CUỐI;
        // OThuTu ở đây phải là chuỗi rỗng, không được vô tình mang theo gì.
        var k = Doc("""[1,"Simms","","",{"accessToken":"abc"}]""");
        Assert.Equal(string.Empty, k.OThuTu);
        Assert.Equal("abc", k.Data.GetProperty("accessToken").GetString());
    }

    [Fact]
    public void OThuTuKhongLamHongCacKhungCu()
    {
        // Lệnh trong bàn: [5, zone, rid, {cmd}] — ô thứ tư CHÍNH LÀ ô cuối và là object, nên
        // OThuTu (đọc dạng chuỗi) phải rỗng chứ không được ném.
        var k = Doc("""[5,"Simms",-1,{"cmd":1503}]""");
        Assert.Equal(string.Empty, k.OThuTu);
        Assert.Equal(1503, k.Cmd);
        Assert.Equal(-1, k.RoomId);
    }

    [Fact]
    public void PingCoTypeLaChuoiVanDocRa7()
    {
        var k = Doc("""["7","Simms","1",42]""");
        Assert.Equal(7, k.Type);
        Assert.Equal(42, SimmsFrame.DocSo(k.Data));
    }

    [Fact]
    public void LenhNgoaiBanLayRidVaUsTuData()
    {
        // [6, zone, "channelPlugin", {cmd, rid, us}] — rid KHÔNG ở ô thứ ba.
        var k = Doc("""[6,"Simms","channelPlugin",{"cmd":304,"rid":187,"us":["1_910032"]}]""");
        Assert.Equal(304, k.Cmd);
        Assert.Equal(-1, k.RoomId);            // ô thứ ba là chuỗi, không phải số
        Assert.Equal(187, k.RoomIdTuData());
        Assert.Equal(new[] { 910032L }, k.DanhSachUsTuData());
    }
}
