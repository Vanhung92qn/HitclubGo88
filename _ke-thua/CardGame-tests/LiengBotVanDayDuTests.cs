using CardGame.Server.Bots;
using CardGame.Server.Games.Lieng;
using CardGame.Server.Simms;
using Xunit;
using Xunit.Abstractions;

namespace CardGame.Tests;

/// <summary>
/// BÀN TOÀN BOT PHẢI CHƠI ĐƯỢC TRỌN VÁN LIÊNG.
///
/// ── VÌ SAO BÀI NÀY TỒN TẠI ──────────────────────────────────────────────────────────────
/// Bộ não bot đã có bộ kiểm riêng (<c>LiengBotBrainTests</c>), nhưng nó chỉ chứng minh bộ não
/// quyết định hợp lý — KHÔNG chứng minh quyết định đó tới được bàn. Mà đúng chỗ nối ấy đã đứt
/// BỐN lần, cả bốn đều im lặng:
///   1. <c>BotDirector</c> gửi lệnh qua <c>IGameModule</c> (đường phong bì Roy88 cũ) — bàn
///      Simms không có module nào nên <c>_modules.TryGetValue</c> trượt và nó bỏ qua, không log.
///   2. Bộ não tra theo <c>GameId</c>, mà bộ não duy nhất khai 51 còn bàn Simms khai 200/201.
///   3. Không bàn Simms nào cập nhật <c>GameTable.Phase</c> — nó đứng ở 0 vĩnh viễn.
///   4. Và cả khi có <c>Phase</c> thì vẫn sai nhịp: game cược theo lượt đổi LƯỢT nhiều lần
///      trong cùng một pha.
///
/// Cào Rùa sống sót qua cả bốn vì lật bài chỉ là hiệu ứng. Liêng thì không: mỗi lượt là một
/// quyết định có giá, và bot không ra tay nghĩa là mọi lượt hết giờ — ván lê thê, bot thua
/// đều, mà <b>bot thua là in tiền thật</b>.
///
/// Bài này mô phỏng ĐÚNG vòng lặp của <c>BotDirector.NhipBanSimmsAsync</c> nên nó khoá được
/// cả bốn chỗ trên cùng lúc.
/// </summary>
public class LiengBotVanDayDuTests(ITestOutputHelper output)
{
    private readonly ITestOutputHelper _out = output;

    private const long Cuoc = 100;

    private static SimmsOptions Opt() => new()
    {
        GameId = CardGame.Contracts.GameId.LiengGo88,
        GidGiaoThuc = 5,
    };

    /// <summary>
    /// Chạy một ván với toàn bot, bắt chước <c>BotDirector.NhipBanSimmsAsync</c>.
    /// Trả về (ván đã chốt chưa, số lượt bị HẾT GIỜ).
    /// </summary>
    private (bool DaChot, int SoLuotHetGio) ChayMotVan(int soBot, long chipMoiCon, int hatGiong)
    {
        var game = new LiengGame(Opt());
        var ban = (SimmsLiengTable)game.DungBan(new ThamSoBan(55, "Lieng#0", Cuoc, SoGhe: 5));
        var nao = new LiengBotBrain(new BotPolicy());

        // AccountId ÂM = ví bot. Dấu âm là thứ tách hai sổ cái — xem SqlWallet.GetBalanceAsync.
        for (var i = 0; i < soBot; i++) ban.TrySit(-2900 - i, "bot" + i, conn: null, chipMoiCon);

        // 🔴 PHẢI neo vào `DateTime.UtcNow` THẬT. Bàn đặt hạn pha và hạn lượt bằng
        // `DateTime.UtcNow` bên trong (`BatDauDemNguoc`, `HetGioLuot`), chứ không bằng tham số
        // `now` truyền vào `Nhip`. Bản đầu của bài này bắt đầu từ 2026-01-01 nên hai đồng hồ
        // không bao giờ gặp nhau: đếm ngược không bao giờ hết, bàn đứng ở pha 0 suốt 1.200 nhịp.
        var t = DateTime.UtcNow;
        var hetGio = 0;

        // 🔴 Bot ra tay NGAY khi tới lượt, KHÔNG chờ hết `Delay`. `Delay` là khoảng "nghĩ" cho
        // giống người thật; ở đây nó chỉ tạo ra chính cái lệch hai đồng hồ nói trên (hạn lượt
        // tính theo giờ thật, còn `t` chạy nhanh hơn thật rất nhiều), khiến lượt nào cũng hết
        // giờ trước khi bot kịp đi. Bài này kiểm ĐƯỜNG DÂY quyết-định-tới-bàn, không kiểm nhịp
        // tay — nhịp tay đã có `LiengBotBrainTests` khoá riêng.
        for (var nhip = 0; nhip < 2_000; nhip++)
        {
            t = t.AddMilliseconds(250);
            ban.Nhip(t);

            foreach (var ghe in ban.Seats)
            {
                if (ghe.IsEmpty) continue;

                var view = game.AnhChupChoBot(ban, ghe);
                if (view is null || !view.Value.DenLuot) continue;

                var viec = nao.Decide(view.Value);
                if (viec is null) { hetGio++; continue; }

                game.BotRaTay(ban, ghe.AccountId, viec.Value);
            }

            if (ban.KetQuaVanVuaXong is not null) return (true, hetGio);
        }

        _out.WriteLine($"  (hạt {hatGiong}) chưa chốt sau 2.000 nhịp — pha cuối {ban.GameStateChoClient}");
        return (false, hetGio);
    }

    /// <summary>
    /// 🔴 BÀI CHÍNH: bàn toàn bot phải CHỐT ĐƯỢC VÁN. Không chốt nghĩa là dây bot–bàn đứt ở
    /// đâu đó, và trên bàn thật thì nó biểu hiện thành "bàn đứng im, lượt nào cũng hết giờ".
    ///
    /// Chạy nhiều hạt giống vì bộ não CỐ Ý có ngẫu nhiên: một ván chạy được có thể là may.
    /// </summary>
    [Fact]
    public void Ban_toan_bot_chot_duoc_van()
    {
        var chot = 0;
        const int N = 60;
        for (var i = 0; i < N; i++)
        {
            var (daChot, _) = ChayMotVan(soBot: 3, chipMoiCon: 10_000, hatGiong: i);
            if (daChot) chot++;
        }
        _out.WriteLine($"  {chot}/{N} ván chốt được với 3 bot");
        Assert.Equal(N, chot);
    }

    /// <summary>
    /// Bàn hai người là trường hợp hay gãy nhất: lượt quay vòng về đúng một người ngay đầu
    /// vòng mới, và đó chính là chỗ chốt chống bấm đôi của Liêng dễ chặn nhầm bot.
    /// </summary>
    [Fact]
    public void Ban_hai_bot_van_chot_duoc()
    {
        var chot = 0;
        const int N = 40;
        for (var i = 0; i < N; i++)
            if (ChayMotVan(soBot: 2, chipMoiCon: 10_000, hatGiong: i).DaChot) chot++;

        _out.WriteLine($"  {chot}/{N} ván chốt được với 2 bot");
        Assert.Equal(N, chot);
    }

    /// <summary>
    /// Bot nghèo (chip chỉ hơn mức bảo đảm một chút) phải vẫn chốt được ván — đường tất tay.
    /// Đây là chỗ dễ kẹt: tố quá chip thì bàn chối, mà chối liên tục thì không ai đi tiếp.
    /// </summary>
    [Fact]
    public void Bot_it_chip_van_khong_lam_ket_ban()
    {
        var chot = 0;
        const int N = 40;
        for (var i = 0; i < N; i++)
            if (ChayMotVan(soBot: 3, chipMoiCon: Cuoc * 12, hatGiong: i).DaChot) chot++;

        _out.WriteLine($"  {chot}/{N} ván chốt được với bot chỉ có {Cuoc * 12} chip");
        Assert.Equal(N, chot);
    }
}
