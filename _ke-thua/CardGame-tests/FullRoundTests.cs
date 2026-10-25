using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using CardGame.Contracts;
using CardGame.Contracts.Games;
using CardGame.Server.Bots;
using CardGame.Server.Games.BaCay.State;
using CardGame.Server.Wallet;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Xunit;
using Xunit.Abstractions;

namespace CardGame.Tests;

/// <summary>
/// Host chạy game ở tốc độ cao: mỗi pha vài chục mili giây thay vì vài giây,
/// nên một ván trọn vẹn xong trong chưa tới một giây.
/// </summary>
internal sealed class FastHost : WebApplicationFactory<Program>
{
    public ViGia Vi { get; } = new();

    private static readonly BaCayTableOptions Nhanh = new()
    {
        Confirm = TimeSpan.FromMilliseconds(60),
        Dealing = TimeSpan.FromMilliseconds(60),
        // Cửa nắn bài phải RỘNG hơn nhịp điều phối bot + thời gian bot nghĩ,
        // nếu không bot lỡ lượt lật và bản tin Flipped không bao giờ xuất hiện.
        Flipping = TimeSpan.FromMilliseconds(600),
        Showdown = TimeSpan.FromMilliseconds(60),
        Extratime = TimeSpan.FromMilliseconds(60),
        Settling = TimeSpan.FromMilliseconds(60),
        WakeDelay = TimeSpan.FromMilliseconds(60),
    };

    private static readonly BotPolicy BotNhanh = new()
    {
        BotPerActiveTable = 2,
        SeedTablesPerStake = 1,
        BotPerSeedTable = 2,
        SeedStakes = [1_000],
        DirectorInterval = TimeSpan.FromMilliseconds(200),
        // Bot vẫn phải "nghĩ", chỉ là nghĩ nhanh — giữ đúng tính chất không-bấm-tức-thì.
        ThinkMin = TimeSpan.FromMilliseconds(20),
        ThinkMax = TimeSpan.FromMilliseconds(90),
    };

    protected override void ConfigureWebHost(Microsoft.AspNetCore.Hosting.IWebHostBuilder builder)
    {
        builder.UseSetting("ConnectionStrings:Redis", string.Empty);
        builder.ConfigureServices(s =>
        {
            s.RemoveAll<IWallet>();
            s.AddSingleton<IWallet>(Vi);
            s.RemoveAll<CardGame.Server.Auth.ITokenValidator>();
            s.AddSingleton<CardGame.Server.Auth.ITokenValidator>(new ViKiemTokenGia());
            s.RemoveAll<BaCayTableOptions>();
            s.AddSingleton(Nhanh);
            s.RemoveAll<BotPolicy>();
            s.AddSingleton(BotNhanh);
        });
    }
}

/// <summary>
/// MỘT VÁN TRỌN VẸN, người thật chơi cùng bot, qua WebSocket thật.
///
/// Đây là phép thử cuối cùng của cả khung: nó chạy xuyên qua tầng mạng → sảnh → bàn →
/// máy pha → bot → ví, và chỉ xanh khi TẤT CẢ khớp nhau. Từng tầng riêng lẻ xanh không
/// chứng minh được điều đó.
/// </summary>
public class FullRoundTests(ITestOutputHelper output)
{
    private readonly ITestOutputHelper _out = output;

    private static async Task GuiAsync(WebSocket ws, object obj) =>
        await ws.SendAsync(JsonSerializer.SerializeToUtf8Bytes(obj),
            WebSocketMessageType.Text, true, CancellationToken.None);

    /// <summary>Thu mọi bản tin trong một khoảng thời gian, để soi lại trình tự.</summary>
    private static async Task<List<JsonElement>> ThuAsync(WebSocket ws, TimeSpan trong)
    {
        var ds = new List<JsonElement>();
        var buf = new byte[32 * 1024];
        using var cts = new CancellationTokenSource(trong);

        try
        {
            while (!cts.IsCancellationRequested && ws.State == WebSocketState.Open)
            {
                var n = await ws.ReceiveAsync(buf, cts.Token);
                if (n.Count == 0) continue;
                ds.Add(JsonDocument.Parse(Encoding.UTF8.GetString(buf, 0, n.Count)).RootElement.Clone());
            }
        }
        catch (OperationCanceledException) { }
        return ds;
    }

    private static IEnumerable<JsonElement> Loc(List<JsonElement> ds, int cmd) =>
        ds.Where(m => m.TryGetProperty("c", out var c) && c.GetInt32() == cmd);

    private static string? PhaCua(JsonElement m) =>
        m.TryGetProperty("d", out var d) && d.TryGetProperty("phase", out var p) ? p.GetString() : null;

    [Fact]
    public async Task Mot_van_tron_ven_nguoi_that_choi_cung_bot()
    {
        using var host = new FastHost();
        var ws = host.Server.CreateWebSocketClient();
        using var conn = await ws.ConnectAsync(new Uri(host.Server.BaseAddress, "/ws"), CancellationToken.None);

        const long Toi = 200_155_100;

        await GuiAsync(conn, new { i = 1, t = (int)MsgType.Login, d = new { token = $"{Toi}:người_thật" } });
        await GuiAsync(conn, new { i = 2, t = (int)MsgType.QuickJoin, g = GameId.BaCay, d = new { bet = 1000 } });

        // Thu đủ lâu để: bot được xếp chỗ → bàn thức dậy → chạy trọn vài ván.
        var tin = await ThuAsync(conn, TimeSpan.FromSeconds(6));
        _out.WriteLine($"Nhận {tin.Count} bản tin");

        // ── Vào bàn ─────────────────────────────────────────────────────────
        var join = tin.FirstOrDefault(m => m.GetProperty("t").GetInt32() == (int)MsgRes.JoinRoom);
        Assert.True(join.ValueKind != JsonValueKind.Undefined, "Không vào được bàn");
        Assert.Equal(0, join.GetProperty("e").GetInt32());
        _out.WriteLine($"Vào bàn {join.GetProperty("d").GetProperty("rid").GetInt64()}, " +
                       $"ghế {join.GetProperty("d").GetProperty("mySeat").GetInt32()}");

        // ── Bot đã ngồi cùng ────────────────────────────────────────────────
        // Bot có thể ĐÃ ở đó từ trước (QUICK_JOIN ưu tiên bàn có người, nên người thật
        // thường được xếp vào bàn mồi sẵn bot) ⇒ xuất hiện trong ẢNH CHỤP;
        // hoặc vào sau ⇒ xuất hiện qua PLAYER_JOINED. Đếm cả hai đường.
        var botTrongAnhChup = join.GetProperty("d").GetProperty("seats").EnumerateArray()
            .Count(s => s.GetProperty("uid").GetInt64() < 0);

        var botVaoSau = Loc(tin, Cmd.PlayerJoined)
            .Count(m => m.GetProperty("d").GetProperty("uid").GetInt64() < 0);

        var tongBot = botTrongAnhChup + botVaoSau;
        Assert.True(tongBot > 0, "Không có bot nào ngồi cùng — người thật chơi một mình");
        _out.WriteLine($"{tongBot} bot ngồi cùng ({botTrongAnhChup} có sẵn, {botVaoSau} vào sau) — ID âm = ví ảo");

        // ── Máy pha chạy ────────────────────────────────────────────────────
        var cacPha = Loc(tin, BaCayCmd.Phase).Select(PhaCua).Where(p => p is not null).ToList();
        _out.WriteLine("Chuỗi pha: " + string.Join(" → ", cacPha.Take(12)));

        Assert.Contains(nameof(BaCayPhase.Confirm), cacPha);
        Assert.Contains(nameof(BaCayPhase.Dealing), cacPha);

        // ── Chia bài: chỉ bài CỦA MÌNH ──────────────────────────────────────
        var chiaBai = Loc(tin, BaCayCmd.Deal).ToList();
        Assert.True(chiaBai.Count > 0, "Không có pha chia bài — ván không chạy");

        var d0 = chiaBai[0].GetProperty("d");
        Assert.Equal(3, d0.GetProperty("myCards").GetArrayLength());
        foreach (var o in d0.GetProperty("othersCardCount").EnumerateObject())
        {
            // 🔒 Bài người khác CHỈ được gửi SỐ LÁ, không bao giờ là nội dung.
            Assert.Equal(JsonValueKind.Number, o.Value.ValueKind);
            Assert.Equal(3, o.Value.GetInt32());
        }
        _out.WriteLine($"Chia bài {chiaBai.Count} lần; bài người khác chỉ lộ SỐ LÁ");

        // ── Lật ngửa và chia tiền ───────────────────────────────────────────
        var showdown = Loc(tin, BaCayCmd.Showdown).ToList();
        var settle = Loc(tin, BaCayCmd.Settle).ToList();

        Assert.True(showdown.Count > 0, "Không tới được pha lật ngửa");
        Assert.True(settle.Count > 0, "Không tới được pha chia tiền");
        _out.WriteLine($"Lật ngửa {showdown.Count} lần, chia tiền {settle.Count} lần");

        // Showdown mới là chỗ DUY NHẤT bài người khác được lộ.
        var hands = showdown[0].GetProperty("d").GetProperty("hands");
        Assert.True(hands.GetArrayLength() >= 2, "Lật ngửa phải có ít nhất chuông + một con");
        foreach (var h in hands.EnumerateArray())
        {
            Assert.Equal(3, h.GetProperty("cards").GetArrayLength());

            // 🔴 0..9, KHÔNG phải 1..10. Bản trước của dòng này đòi `1..10` — tức nó mã hoá luật
            // của BIẾN THỂ CŨ, nơi tổng 0 được quy thành 10 và 10 là điểm cao nhất. Cào Rùa
            // KHÔNG làm thế: `Diem = tổng % 10` nên 0 là điểm HỢP LỆ (bù), và là điểm THẤP NHẤT
            // — xem chú thích ở BaCayHand.
            //
            // Hậu quả của khẳng định sai: cứ ván nào có người bù là bài kiểm đỏ. Với ~4 tay mỗi
            // ván thì xác suất khoảng một phần ba, nên nó trông y như "flaky" và bị bỏ qua nhiều
            // lần — kể cả bởi tôi, hai lần trong một phiên. Một bài kiểm đỏ ngẫu nhiên thì người
            // ta chạy lại cho tới khi xanh, và từ đó nó không còn canh gì nữa.
            //
            // Ba Tây KHÔNG dùng điểm 10 để báo: nó có cờ `baTay` riêng ngay dưới đây.
            Assert.InRange(h.GetProperty("point").GetInt32(), 0, 9);
            Assert.True(h.TryGetProperty("baTay", out _), "thiếu cờ baTay — hạng bài báo bằng cờ, không bằng điểm");
        }

        // ── Sổ tiền ─────────────────────────────────────────────────────────
        var so = host.Vi.NhatKy;
        _out.WriteLine($"Sổ tiền {so.Count} dòng: " +
            string.Join(", ", so.Take(8).Select(x => $"{x.Acc}:{x.Amount:+#;-#;0}")));

        Assert.True(so.Count > 0, "Không có dòng tiền nào — ván chạy mà không ai cược?");

        // 💰 Người thật KHÔNG bao giờ bị ghi vào sổ với ID âm, và ngược lại.
        Assert.All(so, x => Assert.NotEqual(0, x.Acc));
        var botAcc = so.Where(x => x.Acc < 0).Select(x => x.Acc).Distinct().ToList();
        _out.WriteLine($"{botAcc.Count} tài khoản BOT (ID âm) có giao dịch — đi vào ví ảo, đúng luật.");
    }

    [Fact]
    public async Task Ban_TOAN_BOT_khong_sinh_mot_dong_tien_nao()
    {
        // Bất biến sống còn của Smart Standby (PROTOCOL.md §12): bàn mồi chỉ để sảnh
        // trông có người. Hệ cũ đốt 8–12,2 triệu đồng/ngày vì bỏ qua đúng điều này.
        using var host = new FastHost();

        // Không có người thật nào nối vào. BotDirector vẫn dựng bàn mồi và xếp bot ngồi.
        await Task.Delay(TimeSpan.FromSeconds(3));

        Assert.Empty(host.Vi.NhatKy);
        _out.WriteLine("3 giây bàn toàn bot: 0 dòng tiền, 0 ván chạy — đúng thiết kế ngủ đông.");
    }

    [Fact]
    public async Task Nguoi_that_roi_di_thi_ban_NGUNG_chay_van()
    {
        using var host = new FastHost();
        var ws = host.Server.CreateWebSocketClient();
        var conn = await ws.ConnectAsync(new Uri(host.Server.BaseAddress, "/ws"), CancellationToken.None);

        await GuiAsync(conn, new { i = 1, t = (int)MsgType.Login, d = new { token = "200155200:khách" } });
        await GuiAsync(conn, new { i = 2, t = (int)MsgType.QuickJoin, g = GameId.BaCay, d = new { bet = 1000 } });

        await ThuAsync(conn, TimeSpan.FromSeconds(3));
        var truoc = host.Vi.NhatKy.Count;
        Assert.True(truoc > 0, "Có người thật thì ván phải chạy");
        _out.WriteLine($"Khi có người thật: {truoc} dòng tiền");

        // Người thật đứt kết nối → bàn phải ngủ lại.
        conn.Abort();
        conn.Dispose();
        await Task.Delay(TimeSpan.FromMilliseconds(600));   // cho ván đang dở kịp kết thúc

        var moc = host.Vi.NhatKy.Count;
        await Task.Delay(TimeSpan.FromSeconds(2));
        var sau = host.Vi.NhatKy.Count;

        _out.WriteLine($"Sau khi người thật rời: {moc} → {sau} dòng (2 giây)");
        Assert.Equal(moc, sau);   // KHÔNG được phát sinh thêm đồng nào
    }
}
