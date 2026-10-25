using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using CardGame.Server.Auth;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;
using Xunit.Abstractions;

namespace CardGame.Tests;

/// <summary>
/// Bản sao THUẬT TOÁN phát token của hệ cũ, dùng để kiểm tương thích.
///
/// Cố ý dùng bí mật RIÊNG của test, KHÔNG lấy bí mật production — thứ cần chứng minh là
/// thuật toán khớp, và bí mật thật thì không nên nằm trong repo hay lịch sử git.
/// </summary>
internal static class LegacyTokenMaker
{
    public static string Make(
        string signalSecret, string keyString,
        long userId, string nick, int serviceId, int avatarId, DateTime expiredAt)
    {
        var json = JsonSerializer.Serialize(new
        {
            UserID = userId,
            NickName = nick,
            IPAddress = "127.0.0.1",
            ServiceID = serviceId,
            ExpiredAt = expiredAt,
            AvatarID = avatarId,
            DeviceId = "Empty",
            DeviceType = 1,
        });

        var ma = TripleDesEncrypt(keyString, json);
        var chuKy = Convert.ToHexStringLower(
            SHA256.HashData(Encoding.UTF8.GetBytes($"{signalSecret}.{ma}")));
        return $"{ma}.{chuKy}";
    }

    private static string TripleDesEncrypt(string keyString, string data)
    {
        var md5Hex = Convert.ToHexStringLower(MD5.HashData(Encoding.ASCII.GetBytes(keyString)));
        using var des = TripleDES.Create();
        des.Mode = CipherMode.ECB;
        des.Padding = PaddingMode.PKCS7;
        des.Key = Encoding.ASCII.GetBytes(md5Hex[..24]);

        using var enc = des.CreateEncryptor();
        var plain = Encoding.ASCII.GetBytes(data.Trim());
        return Convert.ToBase64String(enc.TransformFinalBlock(plain, 0, plain.Length));
    }
}

/// <summary>
/// Kiểm chứng xác thực token. Sai ở đây là hoặc người thật không vào được game,
/// hoặc người lạ vào được bằng token bịa.
/// </summary>
public class TokenTests(ITestOutputHelper output)
{
    private readonly ITestOutputHelper _out = output;

    private const string Signal = "test-signal-secret-khong-phai-production";
    private const string KeyStr = "System.Byte[]";   // đúng thứ hệ cũ thật sự dùng làm khoá

    private static LegacyTokenValidator Dung() =>
        new(new AuthOptions { SignalSecret = Signal, LegacyKeyString = KeyStr },
            NullLogger<LegacyTokenValidator>.Instance);

    private static string TokenTot(long uid = 200_154_259, string nick = "nguoi_choi", int phut = 60) =>
        LegacyTokenMaker.Make(Signal, KeyStr, uid, nick, serviceId: 7, avatarId: 3,
            DateTime.Now.AddMinutes(phut));

    // ── Đường thuận ────────────────────────────────────────────────────────

    [Fact]
    public void Token_dung_dinh_dang_he_cu_thi_KIEM_QUA()
    {
        var kq = Dung().Validate(TokenTot());

        Assert.NotNull(kq);
        Assert.Equal(200_154_259, kq!.Value.UserId);
        Assert.Equal("nguoi_choi", kq.Value.NickName);
        Assert.Equal(7, kq.Value.ServiceId);
        Assert.Equal(3, kq.Value.AvatarId);
        _out.WriteLine($"Token hợp lệ → user {kq.Value.UserId} ({kq.Value.NickName}), hạn {kq.Value.ExpiresAt:HH:mm:ss}");
    }

    [Fact]
    public void Token_di_qua_query_string_bi_doi_dau_cong_thanh_khoang_trang_van_KIEM_QUA()
    {
        // Base64 có ký tự '+', qua query string hay bị biến thành ' '. Hệ cũ xử lý chuyện này
        // và ta phải xử lý y hệt, nếu không người chơi đăng nhập được lúc được lúc không.
        var token = TokenTot();
        var biLoi = token.Replace('+', ' ');

        Assert.NotNull(Dung().Validate(biLoi));
        _out.WriteLine("Token bị '+' → ' ' vẫn kiểm qua");
    }

    // ── Đường từ chối ──────────────────────────────────────────────────────

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("khong-co-dau-cham")]
    [InlineData(".")]
    [InlineData("a.")]
    [InlineData(".b")]
    [InlineData("khong-phai-base64.deadbeef")]
    public void Token_hong_dinh_dang_thi_TU_CHOI_ma_khong_nem(string? xau)
    {
        // Token xấu là chuyện thường ngày, KHÔNG phải sự cố — tuyệt đối không được ném
        // exception lên tầng mạng.
        Assert.Null(Dung().Validate(xau));
    }

    [Fact]
    public void SUA_CHU_KY_thi_bi_tu_choi()
    {
        var token = TokenTot();
        var cham = token.LastIndexOf('.');
        var gia = token[..cham] + "." + new string('0', 64);

        Assert.Null(Dung().Validate(gia));
        _out.WriteLine("Chữ ký giả bị từ chối");
    }

    [Fact]
    public void SUA_PHAN_MA_HOA_thi_bi_tu_choi_vi_chu_ky_khong_con_khop()
    {
        var token = TokenTot();
        var cham = token.LastIndexOf('.');
        var ma = token[..cham];

        // Đổi một ký tự trong phần mã hoá, giữ nguyên chữ ký cũ.
        var doi = ma[0] == 'A' ? 'B' : 'A';
        var gia = doi + ma[1..] + token[cham..];

        Assert.Null(Dung().Validate(gia));
        _out.WriteLine("Sửa payload nhưng giữ chữ ký cũ → bị từ chối");
    }

    [Fact]
    public void Token_ky_bang_BI_MAT_KHAC_thi_bi_tu_choi()
    {
        var cuaKeLa = LegacyTokenMaker.Make(
            "bi-mat-cua-ke-tan-cong", KeyStr, 200_154_259, "ke_gia_mao", 7, 3,
            DateTime.Now.AddHours(1));

        Assert.Null(Dung().Validate(cuaKeLa));
        _out.WriteLine("Token ký bằng bí mật khác → bị từ chối");
    }

    [Fact]
    public void Token_HET_HAN_thi_bi_tu_choi()
    {
        var hetHan = LegacyTokenMaker.Make(Signal, KeyStr, 200_154_259, "nguoi_choi", 7, 3,
            DateTime.Now.AddMinutes(-1));

        Assert.Null(Dung().Validate(hetHan));
        _out.WriteLine("Token hết hạn 1 phút trước → bị từ chối");
    }

    [Fact]
    public void Token_co_UserID_khong_hop_le_thi_bi_tu_choi()
    {
        foreach (var uid in new long[] { 0, -1, -200_154_259 })
        {
            var t = LegacyTokenMaker.Make(Signal, KeyStr, uid, "x", 7, 3, DateTime.Now.AddHours(1));
            Assert.Null(Dung().Validate(t));
        }
        // ID âm là dải của BOT. Token mang ID âm mà lọt là người ngoài điều khiển được ví ảo.
        _out.WriteLine("UserID 0 và ÂM đều bị từ chối (ID âm là dải bot)");
    }

    [Fact]
    public void Khoa_TripleDES_khac_thi_bi_tu_choi()
    {
        var t = LegacyTokenMaker.Make(Signal, "khoa-khac", 200_154_259, "x", 7, 3,
            DateTime.Now.AddHours(1));

        // Chữ ký vẫn khớp (cùng SignalSecret) nhưng giải mã ra rác ⇒ vẫn phải từ chối.
        Assert.Null(Dung().Validate(t));
        _out.WriteLine("Chữ ký đúng nhưng khoá mã hoá khác → vẫn từ chối");
    }

    [Fact]
    public void Han_token_duoc_tra_ve_de_client_kip_xin_token_moi()
    {
        var kq = Dung().Validate(TokenTot(phut: 30));
        Assert.NotNull(kq);

        var conLai = kq!.Value.ExpiresAt - DateTime.Now;
        Assert.InRange(conLai.TotalMinutes, 28, 31);
        _out.WriteLine($"Còn lại {conLai.TotalMinutes:F0} phút — client biết đường xin token mới");
    }
}
