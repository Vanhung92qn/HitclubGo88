using CardGame.Contracts.Games;
using CardGame.Server.Bots;
using CardGame.Server.Games.BaCay;
using Xunit;
using Xunit.Abstractions;

namespace CardGame.Tests;

/// <summary>
/// Bộ não bot Cào Rùa.
///
/// Bộ kiểm này ngắn hơn hẳn bản cũ, và đó là tin tốt: luật Cào Rùa <b>không cho người chơi
/// quyết định gì ảnh hưởng tới kết quả</b>, nên bot cũng không còn chỗ nào để chơi ngu hay
/// chơi gian. Thứ duy nhất còn phải canh là nó KHÔNG nhìn trộm bài và KHÔNG bấm tức thì.
/// </summary>
public class BotTests(ITestOutputHelper output)
{
    private readonly ITestOutputHelper _out = output;

    private static BotView View(BaCayPhase phase, long balance = 1_000_000, long bet = 1_000, int seated = 4) =>
        new(Phase: (int)phase, SeatIndex: 1, AccountId: -1001, Balance: balance,
            TableBet: bet, SeatedCount: seated, HumanCount: 1,
            MyHandPoint: 0, MyHandRank: 0);

    // ── Chống gian lận ─────────────────────────────────────────────────────

    /// <summary>
    /// Security invariant: a bot plays with EXACTLY the information a human in that seat has.
    ///
    /// This started as a blanket ban on any field whose name mentions cards, hands or the deck.
    /// Tien Len broke that, legitimately: a trick-taking brain cannot decide anything without its
    /// own cards and without the face-up combo on the table — both of which the human in that
    /// seat is looking at. So the ban became an allow-list.
    ///
    /// 🔴 THE ALLOW-LIST IS THE POINT, AND IT IS NOT A FORMALITY. Every entry is a field somebody
    /// argued is public to that seat. Anything new — OpponentCards, DeckRemaining, AllHands,
    /// NextCard — still turns this red, and the only way past is to add it here deliberately and
    /// say why. Deleting a check because a new feature tripped it is how a guard quietly stops
    /// guarding; widening it one justified name at a time is how it keeps working.
    /// </summary>
    [Fact]
    public void BotView_KHONG_duoc_chua_bai_cua_ai()
    {
        // Name -> why this seat is allowed to see it.
        var duocPhep = new Dictionary<string, string>
        {
            ["MyHandPoint"] = "điểm bài của CHÍNH bot (Liêng)",
            ["MyHandRank"] = "hạng bài của CHÍNH bot (Liêng)",
            ["MyCards"] = "bài trên tay của CHÍNH bot (Tiến Lên) — người thật ở ghế đó cũng thấy",
            ["TableCards"] = "bộ bài NGỬA trên bàn — cả bàn đều thấy",
            ["PlayedThisRound"] = "mọi lá ĐÃ ĐÁNH ván này — đều từng lật ngửa trước mặt cả bàn",
            ["OpponentCardCounts"] = "SỐ LÁ còn lại của từng ghế — client vẽ đúng bấy nhiêu lưng bài, " +
                                     "ai cũng đếm được; KHÔNG phải lá nào",
        };

        var truong = typeof(BotView).GetProperties().Select(p => p.Name).ToArray();

        var dangNgo = truong
            .Where(t => t.Contains("Card", StringComparison.OrdinalIgnoreCase)
                        || t.Contains("Hand", StringComparison.OrdinalIgnoreCase)
                        || t.Contains("Deck", StringComparison.OrdinalIgnoreCase)
                        || t.Contains("Bai", StringComparison.OrdinalIgnoreCase))
            .ToArray();

        var chuaDuocXet = dangNgo.Where(t => !duocPhep.ContainsKey(t)).ToArray();
        Assert.True(chuaDuocXet.Length == 0,
            "BotView có trường mang thông tin bài CHƯA ĐƯỢC XÉT: " + string.Join(", ", chuaDuocXet) +
            ". Nếu ghế đó thật sự được thấy, hãy thêm vào danh sách cho phép kèm lý do. " +
            "Nếu không, đó là bot nhìn trộm bài.");

        // Và chiều ngược lại: không ai được lặng lẽ bỏ một trường đã được xét, vì như vậy là
        // danh sách cho phép mục ruỗng dần mà bài kiểm vẫn xanh.
        foreach (var (ten, lyDo) in duocPhep)
            Assert.True(truong.Contains(ten), $"Mất trường '{ten}' ({lyDo}) — cập nhật lại danh sách cho phép");

        _out.WriteLine("BotView: " + string.Join(", ", truong));
        _out.WriteLine("Trường mang thông tin bài, đã xét: " + string.Join(", ", dangNgo));
    }

    // ── Quyết định ─────────────────────────────────────────────────────────

    [Fact]
    public void Chi_hanh_dong_o_pha_LAT_BAI_va_khong_o_pha_nao_khac()
    {
        var brain = new BaCayBotBrain(new BotPolicy());

        Assert.NotNull(brain.Decide(View(BaCayPhase.Flipping)));

        foreach (var pha in Enum.GetValues<BaCayPhase>().Where(p => p != BaCayPhase.Flipping))
        {
            Assert.Null(brain.Decide(View(pha)));
        }

        _out.WriteLine("Bot chỉ bấm ở pha nắn bài — mọi pha khác im lặng");
    }

    [Fact]
    public void Lat_bai_lat_HET_mot_lan_va_KHONG_kem_tien()
    {
        var brain = new BaCayBotBrain(new BotPolicy());
        var act = brain.Decide(View(BaCayPhase.Flipping));

        Assert.NotNull(act);
        Assert.Equal(BaCayCmd.Flip, act!.Value.Cmd);

        var all = act.Value.Data!.GetType().GetProperty("all")!.GetValue(act.Value.Data)!;
        Assert.True((bool)all);
    }

    [Fact]
    public void Quyet_dinh_KHONG_phu_thuoc_so_du_vi_lat_bai_khong_ton_tien()
    {
        // Bản cũ phải cân số dư vì còn đặt cược. Giờ thì không — và nếu một ngày nào đó
        // số dư lại ảnh hưởng quyết định, bài kiểm này đỏ để bắt phải giải thích vì sao.
        var brain = new BaCayBotBrain(new BotPolicy());

        foreach (var soDu in new long[] { 0, 1, 1_000, 999_999_999 })
        {
            var act = brain.Decide(View(BaCayPhase.Flipping, balance: soDu));
            Assert.NotNull(act);
        }
    }

    // ── Không được lộ là bot ───────────────────────────────────────────────

    [Fact]
    public void Luon_co_khoang_NGHI_va_khoang_do_phai_TAN_RA()
    {
        var brain = new BaCayBotBrain(new BotPolicy
        {
            ThinkMin = TimeSpan.FromMilliseconds(300),
            ThinkMax = TimeSpan.FromMilliseconds(1500),
        });

        var cacDoTre = new List<double>();
        for (var i = 0; i < 3_000; i++)
        {
            var act = brain.Decide(View(BaCayPhase.Flipping));
            Assert.NotNull(act);
            cacDoTre.Add(act!.Value.Delay.TotalMilliseconds);
        }

        // Trong khoảng cho phép — bấm tức thì là dấu hiệu lộ bot rõ nhất.
        Assert.All(cacDoTre, d => Assert.InRange(d, 300, 1500));

        // Và phải TẢN RA: bấm đều tăm tắp cũng lộ y như bấm tức thì.
        var min = cacDoTre.Min();
        var max = cacDoTre.Max();
        var tb = cacDoTre.Average();
        Assert.True(max - min > 800, $"Độ trễ dồn cục quá: {min:F0}–{max:F0} ms");

        // Phân phối nghiêng về phía nhanh (bình phương), nên trung bình phải dưới trung điểm.
        Assert.True(tb < 900, $"Trung bình {tb:F0} ms — không nghiêng về phía nhanh như thiết kế");

        _out.WriteLine($"3.000 lần nghĩ: {min:F0}–{max:F0} ms, trung bình {tb:F0} ms");
    }
}
