using CardGame.Server.Simms;
using Xunit;

namespace CardGame.Tests;

/// <summary>
/// Bảng họ game (<see cref="HoGame"/>) là công tắc chọn game của cả tiến trình. Sai ở đây thì
/// một service lặng lẽ phục vụ NHẦM game — không có dấu hiệu nào ngoài việc người chơi vào
/// nhầm sảnh. Nên nó được khoá bằng test.
/// </summary>
public class HoGameTests
{
    /// <summary>
    /// 🔴 Bản triển khai Cào Rùa đang CHẠY THẬT (C:\IIS\API\CaoRua) và appsettings của nó
    /// KHÔNG có khoá "Game". Mặc định đổi là lần deploy tới nó biến thành game khác.
    /// </summary>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    public void KhongKhaiGiThiVanLaCaoRua(string? khoa)
    {
        var ho = HoGame.Tra(khoa);
        Assert.Equal("caorua", ho.Khoa);
        Assert.Equal(Contracts.GameId.CaoRua, ho.GameId);
    }

    [Fact]
    public void TraDuocLieng()
    {
        var ho = HoGame.Tra("lieng");
        Assert.Equal(Contracts.GameId.LiengGo88, ho.GameId);
        Assert.Equal("CardGame.Lieng", ho.TenService);
    }

    [Theory]
    [InlineData("LIENG")]
    [InlineData("Lieng")]
    [InlineData(" lieng ")]
    public void KhongPhanBietHoaThuongVaKhoangTrang(string khoa)
        => Assert.Equal("lieng", HoGame.Tra(khoa).Khoa);

    /// <summary>
    /// Khoá lạ phải NÉM, không được im lặng rơi về mặc định: rơi về mặc định nghĩa là gõ sai
    /// "leing" thì service chạy lên bình thường và phục vụ Cào Rùa.
    /// </summary>
    [Fact]
    public void KhoaLaThiNem()
    {
        var ex = Assert.Throws<InvalidOperationException>(() => HoGame.Tra("leing"));
        Assert.Contains("leing", ex.Message);
        Assert.Contains("lieng", ex.Message);   // có gợi ý khoá hợp lệ
    }

    /// <summary>
    /// Hai con số của mỗi game phải DUY NHẤT trong bảng. Trùng <c>GameId</c> là hai game chung
    /// sổ cái; trùng <c>TenService</c> là hai service đè nhau lúc cài.
    /// </summary>
    [Fact]
    public void KhoaGameIdVaTenServiceDeuDuyNhat()
    {
        Assert.Equal(HoGame.TatCa.Count, HoGame.TatCa.Select(x => x.Khoa.ToLowerInvariant()).Distinct().Count());
        Assert.Equal(HoGame.TatCa.Count, HoGame.TatCa.Select(x => x.GameId).Distinct().Count());
        Assert.Equal(HoGame.TatCa.Count, HoGame.TatCa.Select(x => x.TenService).Distinct().Count());
        Assert.Equal(HoGame.TatCa.Count, HoGame.TatCa.Select(x => x.MaClient).Distinct().Count());
        Assert.Equal(HoGame.TatCa.Count, HoGame.TatCa.Select(x => x.TenMien).Distinct().Count());
    }

    /// <summary>
    /// 🔴 Redis database phải RIÊNG mỗi game. Redis giữ chốt chống trùng lệnh tiền và hộp thư
    /// đi; hai game chung một database là khoá của game này chặn nhầm lệnh của game kia — hỏng
    /// ngẫu nhiên, chỉ lộ khi hai bàn cùng bận, và không có lỗi nào bắn ra.
    ///
    /// Nguy hơn: mã đọc khoá có mặc định <c>5</c> (<c>Program.cs</c>), nên game nào quên khai
    /// sẽ lặng lẽ dùng chung database với Cào Rùa.
    /// </summary>
    [Fact]
    public void RedisDbRiengMoiGame()
    {
        Assert.Equal(HoGame.TatCa.Count, HoGame.TatCa.Select(x => x.RedisDb).Distinct().Count());
        // Redis mặc định có 16 database (0..15).
        Assert.All(HoGame.TatCa, h => Assert.InRange(h.RedisDb, 0, 15));
    }

    /// <summary>
    /// 🔴 <c>GidGiaoThuc</c> là mã CLIENT ghim cứng. Đổi nó là client không nhận ra game nữa
    /// (nó dùng số này để chọn cảnh lúc vào lại bàn). Khoá cứng bằng test.
    /// Nguồn: <c>MessageCardGameHandler.js:87-93</c> của client Go88.
    /// </summary>
    [Theory]
    [InlineData("caorua", 15)]
    [InlineData("lieng", 5)]
    public void GidGiaoThucDungSoClientGhim(string khoa, int gid)
        => Assert.Equal(gid, HoGame.Tra(khoa).GidGiaoThuc);

    /// <summary>
    /// Mã kế toán phải nằm trong dải 200+ dành riêng cho họ game bài Go88 — dải cũ (51–63) là
    /// của các game .NET Framework đã chết, dùng DB và engine khác.
    /// </summary>
    [Fact]
    public void GameIdNamTrongDaiRiengCuaGo88()
        => Assert.All(HoGame.TatCa, h => Assert.True(h.GameId >= 200,
            $"{h.Khoa}: GameId {h.GameId} không thuộc dải 200+"));

    /// <summary>
    /// 🔴 TÊN MIỀN PHẢI KHỚP BẢNG CỦA CLIENT. Client nối tới
    /// <c>wss://&lt;tenMien&gt;.&lt;host&gt;/websocket</c> theo bảng <c>TEN_MIEN_THEO_GAME</c>
    /// trong <c>assets/cardroom/scripts/GameConfigManager.js</c>. Lệch một chữ là dịch vụ đứng
    /// ở tên miền không ai gọi tới — không lỗi, không log, chỉ là bàn trống mãi.
    ///
    /// Chỗ này KHÔNG suy ra được: bundle Tiến Lên tên <c>tienlenMN</c> nhưng client gọi tên
    /// miền <c>tienlen</c>. Nên phải đọc thẳng tệp của client mà đối chiếu.
    ///
    /// Không thấy tệp client (máy khác, CI) thì BỎ QUA — nhưng thấy mà lệch thì HỎNG.
    /// </summary>
    [Fact]
    public void TenMienKhopBangCuaClient()
    {
        var tep = Environment.GetEnvironmentVariable("ROY88") ?? @"C:\ClientCaoRua";
        tep = Path.Combine(tep, "assets", "cardroom", "scripts", "GameConfigManager.js");
        if (!File.Exists(tep)) return;   // không có client ở máy này — không phải lỗi

        var ma = File.ReadAllText(tep);
        var khoi = System.Text.RegularExpressions.Regex.Match(
            ma, @"TEN_MIEN_THEO_GAME\s*=\s*\{(.*?)\}", System.Text.RegularExpressions.RegexOptions.Singleline);
        Assert.True(khoi.Success, $"không tìm thấy TEN_MIEN_THEO_GAME trong {tep}");

        var cuaClient = new Dictionary<int, string>();
        foreach (System.Text.RegularExpressions.Match m in
                 System.Text.RegularExpressions.Regex.Matches(khoi.Groups[1].Value, @"(\d+)\s*:\s*""([^""]+)"""))
            cuaClient[int.Parse(m.Groups[1].Value)] = m.Groups[2].Value;

        Assert.NotEmpty(cuaClient);

        foreach (var h in HoGame.TatCa)
        {
            Assert.True(cuaClient.TryGetValue(h.MaClient, out var tenMienClient),
                $"{h.Khoa}: client không khai mã {h.MaClient} trong TEN_MIEN_THEO_GAME");
            Assert.True(h.TenMien == tenMienClient,
                $"{h.Khoa}: tên miền lệch — server \"{h.TenMien}\" vs client \"{tenMienClient}\"");
        }
    }

    /// <summary>
    /// Mỗi họ game phải dựng được, và bộ bàn sảnh phải khớp số liệu đo từ client Go88.
    /// Đây là phép kiểm chống chuyện đăng ký nhầm lớp game cho một khoá.
    /// </summary>
    [Theory]
    [InlineData("caorua", 8, "CaoRua#")]
    [InlineData("lieng", 16, "Lieng#")]
    public void DungDuocVaRaDungBoBanSanh(string khoa, int soBan, string tienTo)
    {
        var ho = HoGame.Tra(khoa);
        var game = ho.Dung(new SimmsOptions { GidGiaoThuc = ho.GidGiaoThuc, GameId = ho.GameId });

        Assert.Equal(tienTo, game.TienToTenBan);

        var ban = game.BanSanhMacDinh();
        Assert.Equal(soBan, ban.Count);
        Assert.All(ban, b => Assert.StartsWith(tienTo, b.TenBan));
        // rid phải duy nhất — trùng rid là hai bàn đè nhau trong sổ bàn.
        Assert.Equal(soBan, ban.Select(b => b.Rid).Distinct().Count());
    }
}
