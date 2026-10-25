using System.Text.Json;
using CardGame.Contracts;
using CardGame.Server.Net;
using CardGame.Server.Simms;
using Xunit;
using Xunit.Abstractions;

namespace CardGame.Tests;

/// <summary>
/// MỌI GÓI GỬI ĐI PHẢI TUẦN TỰ HOÁ ĐƯỢC.
///
/// ── VÌ SAO CẦN BÀI KIỂM RIÊNG CHO MỘT VIỆC TƯỞNG LÀ HIỂN NHIÊN ──────────────────────────
/// Ngày 2026-09-23, Liêng và TLMN trên dev đều "vào bàn là quay vòng mãi". Nguyên nhân:
/// <code>
///   InvalidOperationException: Members 'mMBI' and 'MMBI' … cannot both bind with
///   parameter 'MMBI' in the deserialization constructor
///      at Connection.PumpAsync   ← CHẾT LÚC TUẦN TỰ HOÁ, không phải lúc xử lý
/// </code>
/// Giao thức Go88 có hai trường chỉ khác nhau MỘT CHỮ HOA. Kiểu ẩn danh của C# làm
/// System.Text.Json dựng hàm khởi tạo để nạp ngược, và nó khớp tên KHÔNG PHÂN BIỆT HOA THƯỜNG
/// nên ném. Hỏng này <b>giết cả kết nối</b> chứ không chỉ một bản tin, và không có lỗi nào
/// hiện trên màn hình — người chơi chỉ thấy vòng xoay.
///
/// 🔴 Điều đáng nhớ hơn cả lỗi: lớp <see cref="MoTaBanTin"/> ĐÃ được dựng từ trước để trị đúng
/// vấn đề này, kèm chú thích "Lỗi này đã xảy ra thật". Nhưng chỉ MỘT trong BA chỗ mang cặp
/// trường đó dùng nó. Vá một chỗ mà không quét hết các chỗ cùng hình dạng thì lỗi quay lại.
/// Bài kiểm này là cái lưới cho cả ba.
/// </summary>
public class GoiTuanTuHoaTests(ITestOutputHelper output)
{
    private readonly ITestOutputHelper _out = output;

    /// <summary>
    /// Tuần tự hoá y hệt đường gửi thật: <c>Connection.PumpAsync</c> gọi bản nhận
    /// <c>Type</c> lúc chạy, với <c>JsonOpt.ChiGhi</c>. Bài kiểm PHẢI đi đúng đường đó —
    /// gọi bản generic hay đổi bộ tuỳ chọn là kiểm một thứ khác hẳn thứ đang chạy thật.
    /// </summary>
    private static string Gui(object goi) =>
        JsonSerializer.Serialize(goi, goi.GetType(), JsonOpt.ChiGhi);

    public static TheoryData<string, object> MoiGoiCoCapMMBI() => new()
    {
        {
            "cmd 202 — ảnh chụp bàn",
            new AnhChupBanTin
            {
                B = 1000, Mu = 4, UC = 2, MMBI = 50_000, MmBI = 10_000,
                GS = 4, RmT = 1234, Re = true, Fi = null,
                Ps = [new { uid = "1_1", dn = "x" }],
            }
        },
        {
            "cmd 315 — giữ chỗ",
            new GiuChoTin { Rid = 55, B = 1000, MMBI = 50_000, MmBI = 10_000 }
        },
        {
            "cmd 300 — mô tả bàn trong danh sách sảnh",
            new MoTaBanTin { Rid = 55, Rn = "Lieng#0", B = 1000, MM = 10_000, Gid = 5, Mu = 5, MMBI = 50_000, MmBI = 10_000 }
        },
    };

    /// <summary>
    /// 🔴 BÀI CHÍNH. Kiểu ẩn danh sẽ NÉM ở đây; lớp tường minh thì không.
    /// Và phải có ĐỦ CẢ HAI tên đúng chữ hoa thường — client đọc theo đúng tên Go88.
    /// </summary>
    [Theory]
    [MemberData(nameof(MoiGoiCoCapMMBI))]
    public void Goi_mang_ca_mMBI_va_MMBI_phai_tuan_tu_hoa_duoc(string ten, object goi)
    {
        var json = Gui(goi);
        _out.WriteLine($"  {ten}: {json[..Math.Min(json.Length, 160)]}");

        using var d = JsonDocument.Parse(json);
        var g = d.RootElement;

        Assert.True(g.TryGetProperty("MMBI", out var max), $"{ten}: THIẾU ô MMBI");
        Assert.True(g.TryGetProperty("mMBI", out var min), $"{ten}: THIẾU ô mMBI");
        Assert.Equal(50_000, max.GetInt64());
        Assert.Equal(10_000, min.GetInt64());
    }

    /// <summary>
    /// 🔴 BÀI QUAN TRỌNG NHẤT TRONG TỆP. Chứng minh <c>JsonOpt.ChiGhi</c> thật sự diệt cả LỚP
    /// lỗi, chứ không phải ba lớp DTO ở trên tình cờ xanh.
    ///
    /// Vế trái: bộ hai chiều <c>JsonOpt.Default</c> — đúng cái đã chạy trên dev — NÉM.
    /// Vế phải: bộ một chiều <c>JsonOpt.ChiGhi</c> — cái đang chạy bây giờ — ra JSON đủ hai ô.
    ///
    /// Vế trái chính là cái răng: nếu ai đó lỡ trỏ đường dây về lại bộ hai chiều, hoặc gộp hai
    /// bộ làm một, bài này đổi màu ngay. Và vì gói ở đây là KIỂU ẨN DANH nên nó còn canh được
    /// cả những chỗ gọi tương lai chưa kịp có lớp DTO tường minh.
    /// </summary>
    [Fact]
    public void ChiGhi_diet_ca_lop_loi_ke_ca_voi_kieu_an_danh()
    {
        var goi = new { cmd = 202, b = 1000L, MMBI = 50_000L, mMBI = 10_000L };

        var ex = Assert.Throws<InvalidOperationException>(
            () => JsonSerializer.Serialize(goi, goi.GetType(), JsonOpt.Default));
        _out.WriteLine($"  hai chiều  → ném như trên dev: {ex.Message[..Math.Min(ex.Message.Length, 100)]}");
        Assert.Contains("MMBI", ex.Message);

        var json = Gui(goi);
        _out.WriteLine($"  một chiều  → {json}");
        using var d = JsonDocument.Parse(json);
        Assert.Equal(50_000, d.RootElement.GetProperty("MMBI").GetInt64());
        Assert.Equal(10_000, d.RootElement.GetProperty("mMBI").GetInt64());
    }

    /// <summary>
    /// 🔴 MẶT KIA CỦA CÙNG MỘT QUYẾT ĐỊNH. <c>JsonOpt.ChiGhi</c> gỡ hàm gán để ghi được cặp ô
    /// khác-mỗi-chữ-hoa; cái giá là nó KHÔNG đọc ngược được. Mà <c>RedisIdempotencyStore</c>
    /// lại cất <see cref="Envelope"/> xuống Redis rồi dựng lại khi client gửi trùng lệnh.
    ///
    /// Nếu sau này ai đó gộp hai bộ tuỳ chọn cho "gọn", chống-trùng-lệnh chết ngay lần đầu có
    /// client gửi lại lệnh cũ. Bài này giữ hai mặt đối nhau để không ai gộp được trong im lặng.
    ///
    /// Cách hỏng là ĐO ĐƯỢC chứ không suy đoán: bộ một chiều ném <c>NotSupportedException</c>
    /// — to và rõ, chứ KHÔNG trả về envelope rỗng như tôi tưởng lúc đầu. Đó là tin tốt (hỏng
    /// to bao giờ cũng hơn hỏng lặng), nhưng vẫn phải có bài canh: nó vẫn là một đường sống
    /// bị cắt.
    /// </summary>
    [Fact]
    public void Default_van_phai_doc_nguoc_duoc_Envelope_cho_chong_trung_lenh()
    {
        var goc = new Envelope { I = 42, T = 3, G = 201, C = 202, E = 7 };

        var json = JsonSerializer.Serialize(goc, JsonOpt.Default);
        var lai = JsonSerializer.Deserialize<Envelope>(json, JsonOpt.Default);

        Assert.NotNull(lai);
        Assert.Equal(42, lai!.I);
        Assert.Equal(201, lai.G);
        Assert.Equal(202, lai.C);
        Assert.Equal(3, lai.T);
        Assert.Equal(7, lai.E);
        _out.WriteLine($"  Envelope đi-về nguyên vẹn: {json}");

        // Và chứng minh bài này CÓ RĂNG: bộ một chiều KHÔNG đọc ngược được, nên gộp hai bộ
        // làm một là chống-trùng-lệnh chết. Ném to — không phải hỏng lặng.
        var ex = Assert.Throws<NotSupportedException>(
            () => JsonSerializer.Deserialize<Envelope>(json, JsonOpt.ChiGhi));
        Assert.Contains("parameterless constructor", ex.Message);
        _out.WriteLine($"  (bộ một chiều đọc ngược → ném: {ex.Message[..Math.Min(ex.Message.Length, 80)]})");
    }

    /// <summary>
    /// Ảnh chụp bàn của MỌI game đang khai phải tuần tự hoá được — kể cả phần <c>ps[]</c> do
    /// từng game tự dựng. Đây là chỗ game thứ năm rất dễ làm hỏng mà không ai biết.
    /// </summary>
    [Fact]
    public void Anh_chup_ban_cua_moi_game_deu_tuan_tu_hoa_duoc()
    {
        foreach (var ho in HoGame.TatCa)
        {
            var opt = new SimmsOptions { GidGiaoThuc = ho.GidGiaoThuc, GameId = ho.GameId };
            var game = ho.Dung(opt);
            var ts = game.BanSanhMacDinh()[0];
            var ban = game.DungBan(ts);

            ban.TrySit(-9001, "bot1", conn: null, 1_000_000);
            ban.TrySit(-9002, "bot2", conn: null, 1_000_000);

            var ps = ban.Seats.Where(s => !s.IsEmpty).Select(s => ban.MoTaNguoi(s, -9001)).ToArray();
            var goi = new AnhChupBanTin
            {
                B = ban.Bet,
                Mu = ban.Seats.Length,
                UC = ban.SeatedCount,
                MMBI = ban.MuaChipToiDa,
                MmBI = ban.MuaChipToiThieu,
                GS = ban.GameStateChoClient,
                RmT = ban.ConLaiMs,
                Ps = ps,
            };

            var json = Gui(goi);
            Assert.False(string.IsNullOrWhiteSpace(json));
            _out.WriteLine($"  {ho.Khoa,-9} 202 = {json.Length} byte, {ps.Length} ghế");
        }
    }
}
