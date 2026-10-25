using CardGame.Server.Bots;
using CardGame.Server.Games.Lieng;
using CardGame.Server.Games.Lieng.Rules;
using Xunit;
using Xunit.Abstractions;

namespace CardGame.Tests;

/// <summary>
/// Bộ não bot Liêng. Hàm thuần nên kiểm được bằng cách chạy hàng vạn tình huống offline —
/// cách duy nhất để biết chắc bot không làm gì ngu TRƯỚC khi thả vào bàn có tiền thật.
///
/// 🔴 Theo mô hình dòng tiền của hệ này, <b>bot thua là in tiền thật</b>. Nên những bài kiểm
/// dưới đây không phải để bot chơi GIỎI, mà để chặn các nước đi ngu RÕ RÀNG — thứ chảy thẳng
/// ra quỹ: úp khi đang được xem miễn phí, tố quá số chip đang có, ra tay khi không phải lượt.
/// </summary>
public class LiengBotBrainTests(ITestOutputHelper log)
{
    private readonly ITestOutputHelper _log = log;
    private static readonly LiengBotBrain Nao = new(new BotPolicy());

    private const int Xem = 710, Theo = 705, To = 704, Up = 706;

    private static BotView V(
        int rh = 5, int diem = 5, long canTheo = 0, long chip = 10_000,
        long noi = 1_000, int vong = 1, int conTrongVan = 3, bool denLuot = true,
        long cuocBan = 100) =>
        new(Phase: 3, SeatIndex: 0, AccountId: -2801, Balance: chip, TableBet: cuocBan,
            SeatedCount: 4, HumanCount: 1, MyHandPoint: diem, MyHandRank: rh,
            CanTheo: canTheo, TongNoi: noi, Vong: vong, ConTrongVan: conTrongVan,
            DenLuot: denLuot);

    /// <summary>
    /// 🔴 Bộ điều phối hỏi MỌI bot ở bàn mỗi nhịp, không chỉ con đang tới lượt. Không kiểm cờ
    /// này thì cả bàn cùng hẹn giờ ra tay rồi bị bàn chối — log đầy lệnh bị chối, che mất lệnh
    /// bị chối THẬT khi có lỗi luật.
    /// </summary>
    [Fact]
    public void KhongPhaiLuotThiKhongLamGi()
    {
        for (var rh = 0; rh <= 12; rh++)
            for (var canTheo = 0; canTheo <= 5_000; canTheo += 500)
                Assert.Null(Nao.Decide(V(rh: rh, diem: rh, canTheo: canTheo, denLuot: false)));
    }

    /// <summary>
    /// Được xem miễn phí mà úp là VỨT BÀI KHÔNG LÝ DO — mất trắng phần đã góp vào nồi.
    /// Đây là nước ngu tốn tiền rõ ràng nhất của game cược theo vòng.
    /// </summary>
    [Fact]
    public void DuocXemMienPhiThiKHONG_BAO_GIO_up()
    {
        var n = 0;
        for (var rh = 0; rh <= 12; rh++)
            for (var vong = 1; vong <= 3; vong++)
                for (var lan = 0; lan < 400; lan++)
                {
                    var viec = Nao.Decide(V(rh: rh, diem: rh, canTheo: 0, vong: vong));
                    Assert.NotNull(viec);
                    Assert.NotEqual(Up, viec!.Value.Cmd);
                    n++;
                }
        _log.WriteLine($"đã chạy {n:N0} tình huống được-xem-miễn-phí, không lần nào úp");
    }

    /// <summary>
    /// Tố quá số chip còn lại SAU KHI theo thì bàn chối lệnh và bot mất lượt — lặp lại là bot
    /// đứng hình cả ván.
    /// </summary>
    [Fact]
    public void KhongBaoGioToQuaSoChipDangCo()
    {
        var soLanTo = 0;
        for (var lan = 0; lan < 30_000; lan++)
        {
            var chip = Random.Shared.NextInt64(1, 50_000);
            var canTheo = Random.Shared.NextInt64(0, chip + 5_000);
            var v = V(rh: Random.Shared.Next(0, 13), diem: Random.Shared.Next(0, 10),
                canTheo: canTheo, chip: chip,
                noi: Random.Shared.NextInt64(100, 200_000),
                vong: Random.Shared.Next(1, 4),
                cuocBan: 100 * (1 << Random.Shared.Next(0, 6)));

            var viec = Nao.Decide(v);
            if (viec is null || viec.Value.Cmd != To) continue;

            soLanTo++;
            var them = Assert.IsType<long>(viec.Value.Data);
            Assert.True(them > 0, "tố phải là số dương");
            Assert.True(them <= chip - canTheo,
                $"tố {them} vượt chip còn lại sau khi theo ({chip} - {canTheo} = {chip - canTheo})");
        }
        Assert.True(soLanTo > 0, "không có lần tố nào — bài kiểm này chưa chạm tới nhánh cần kiểm");
        _log.WriteLine($"đã soát {soLanTo:N0} lần tố trên 30.000 tình huống ngẫu nhiên");
    }

    /// <summary>Chỉ được trả về đúng bốn mã lệnh mà người thật gửi. Mã lạ là bàn bỏ qua im lặng.</summary>
    [Fact]
    public void ChiTraVeMaLenhHopLe()
    {
        for (var lan = 0; lan < 30_000; lan++)
        {
            var viec = Nao.Decide(V(
                rh: Random.Shared.Next(0, 13), diem: Random.Shared.Next(0, 10),
                canTheo: Random.Shared.NextInt64(0, 20_000),
                chip: Random.Shared.NextInt64(0, 50_000),
                noi: Random.Shared.NextInt64(0, 200_000),
                vong: Random.Shared.Next(1, 4)));
            if (viec is null) continue;
            Assert.Contains(viec.Value.Cmd, new[] { Xem, Theo, To, Up });
            // Bấm tức thì là dấu hiệu lộ bot rõ nhất.
            Assert.True(viec.Value.Delay > TimeSpan.Zero, "phải có khoảng nghĩ");
        }
    }

    /// <summary>
    /// Hết chip thì mọi đường đều là tất tay — không còn quyết định nào, để bàn tự xử.
    /// Trả về một lệnh ở đây là lệnh chắc chắn bị chối.
    /// </summary>
    [Fact]
    public void HetChipMaPhaiTheoThiKhongRaLenh()
        => Assert.Null(Nao.Decide(V(rh: 12, diem: 9, canTheo: 500, chip: 0)));

    /// <summary>
    /// Kiểm THỐNG KÊ, không kiểm từng nước: bộ não cố ý có ngẫu nhiên để không đọc được, nên
    /// khẳng định đúng phải ở mức phân phối. Bài mạnh phải theo/tố nhiều hơn hẳn bài rác trong
    /// CÙNG một tình huống tiền.
    /// </summary>
    [Fact]
    public void BaiCangManhCangIt_up()
    {
        var tyLeUp = new double[13];
        for (var rh = 0; rh <= 12; rh++)
        {
            var up = 0;
            const int N = 4_000;
            for (var i = 0; i < N; i++)
            {
                var viec = Nao.Decide(V(rh: rh, diem: rh, canTheo: 2_000, chip: 10_000, noi: 3_000, vong: 2));
                if (viec?.Cmd == Up) up++;
            }
            tyLeUp[rh] = up * 100.0 / N;
            _log.WriteLine($"  rh {rh,2} (sức {(rh >= 10 ? "đặc biệt" : "điểm " + rh),-9}) → úp {tyLeUp[rh],5:F1}%");
        }

        // Bài rác (0-2 điểm) gần như luôn úp trước một khoản theo đáng kể.
        Assert.True(tyLeUp[0] > 70, $"bài 0 điểm chỉ úp {tyLeUp[0]:F1}% — quá liều");
        // Hàng đặc biệt (Ảnh/Liêng/Sáp) thì không bao giờ úp.
        Assert.Equal(0, tyLeUp[(int)LoaiBaiLieng.Anh]);
        Assert.Equal(0, tyLeUp[(int)LoaiBaiLieng.Lieng]);
        Assert.Equal(0, tyLeUp[(int)LoaiBaiLieng.Sap]);
        // Và phải giảm đều, không nhảy loạn.
        Assert.True(tyLeUp[0] >= tyLeUp[5] && tyLeUp[5] >= tyLeUp[9],
            $"tỉ lệ úp không giảm theo sức bài: {tyLeUp[0]:F1} / {tyLeUp[5]:F1} / {tyLeUp[9]:F1}");

        // 🔴 KHÔNG ĐƯỢC CÓ VÁCH ĐỨNG. Bản đầu của bộ não so thẳng `suc >= nguong` nên ra đúng
        // kiểu này: 0–6 điểm úp 100%, 7 điểm trở lên úp 0%. Đối thủ chơi vài ván là đọc được
        // "bot theo tức là bài ≥ 7", và đọc được bot thì khai thác được — mà bot thua là in
        // tiền thật. Ngưỡng mềm (cộng dao động) làm các nước sát ngưỡng trộn vào nhau.
        for (var rh = 1; rh <= 9; rh++)
            Assert.True(tyLeUp[rh - 1] - tyLeUp[rh] < 85,
                $"vách đứng giữa điểm {rh - 1} ({tyLeUp[rh - 1]:F1}%) và {rh} ({tyLeUp[rh]:F1}%) — bot đọc được");

        // Phải có ÍT NHẤT một bậc điểm mà bot lúc úp lúc theo. Không có bậc nào như vậy nghĩa
        // là quyết định vẫn tất-định theo sức bài, chỉ là vách đã dịch chỗ.
        Assert.Contains(tyLeUp.Take(10), t => t is > 5 and < 95);
    }

    /// <summary>
    /// Tỉ lệ nồi phải có tác dụng: cùng một bài, nồi càng to so với khoản phải theo thì càng
    /// nên theo. Không có tác dụng nghĩa là bộ não đang bỏ qua tiền — đúng thứ làm rò quỹ.
    /// </summary>
    [Fact]
    public void NoiCangToCangDeTheo()
    {
        double TyLeDiTiep(long noi)
        {
            var diTiep = 0;
            const int N = 4_000;
            for (var i = 0; i < N; i++)
            {
                var viec = Nao.Decide(V(rh: 6, diem: 6, canTheo: 1_000, chip: 20_000, noi: noi, vong: 1));
                if (viec?.Cmd is Theo or To) diTiep++;
            }
            return diTiep * 100.0 / N;
        }

        var noiNho = TyLeDiTiep(500);
        var noiTo = TyLeDiTiep(20_000);
        _log.WriteLine($"  bài 6 điểm, phải theo 1.000 — nồi 500: đi tiếp {noiNho:F1}% | nồi 20.000: {noiTo:F1}%");
        Assert.True(noiTo > noiNho + 20, $"tỉ lệ nồi gần như không có tác dụng ({noiNho:F1}% → {noiTo:F1}%)");
    }
}
