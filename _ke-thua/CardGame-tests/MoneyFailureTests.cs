using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using CardGame.Contracts;
using CardGame.Server.Bots;
using CardGame.Server.Games.BaCay.State;
using CardGame.Server.Net;
using CardGame.Server.Table;
using CardGame.Server.Wallet;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using Xunit.Abstractions;

namespace CardGame.Tests;

/// <summary>
/// Một lệnh TIỀN ném lỗi giữa chừng thì chuyện gì xảy ra với khoá chống trùng.
///
/// 🔴 Đây là lỗ hổng trừ tiền hai lần nguy hiểm nhất, vì cái sai lại là cái NGHE HỢP LÝ:
/// "lệnh hỏng rồi thì nhả khoá ra để người ta thử lại chứ". Nhưng trường hợp thực tế nhất
/// trên một DB đang chạy hàng nghìn phiên mỗi giờ là <b>timeout SAU KHI stored procedure đã
/// commit</b> — tiền đã đi, chỉ có câu trả lời là không về kịp. Nhả khoá lúc đó là mời
/// client gửi lại đúng khoá cũ và trừ tiền lần thứ hai.
/// </summary>
public class MoneyFailureTests(ITestOutputHelper output)
{
    private readonly ITestOutputHelper _out = output;

    /// <summary>Lệnh tiền của một game giả, luôn ném lỗi — mô phỏng ví timeout sau khi đã trừ.</summary>
    private sealed class ModuleHayHong : IGameModule
    {
        public int SoLanChay;

        public int GameId => Contracts.GameId.Lieng;
        public string Name => "Game giả hay hỏng";
        public int DefaultMaxSeat => 4;

        /// <summary>Mã 59001 là lệnh TIỀN — khung sẽ bắt buộc có khoá chống trùng.</summary>
        public bool IsMoneyCommand(int cmd) => cmd == 59_001;

        public Task<Envelope> HandleAsync(GameContext ctx, Envelope env, CancellationToken ct)
        {
            Interlocked.Increment(ref SoLanChay);
            throw new TimeoutException("Ví đã trừ tiền nhưng câu trả lời không về kịp");
        }

        public GameTable CreateTable(long bet, string? password) =>
            throw new NotSupportedException("Game giả, không mở bàn");

        public object BuildSnapshot(GameTable table, long forAccountId) => new { };
    }

    private sealed class HostCoModuleHong(ModuleHayHong hong) : WebApplicationFactory<Program>
    {
        public ViGia Vi { get; } = new();

        protected override void ConfigureWebHost(Microsoft.AspNetCore.Hosting.IWebHostBuilder builder)
        {
            builder.UseSetting("ConnectionStrings:Redis", string.Empty);
            builder.ConfigureServices(s =>
            {
                s.AddSingleton<IWallet>(_ => Vi);
                s.AddSingleton<CardGame.Server.Auth.ITokenValidator>(new ViKiemTokenGia());
                s.AddSingleton(new BaCayTableOptions());
                s.AddSingleton(new BotPolicy { SeedStakes = [], BotPerActiveTable = 0, SeedTablesPerStake = 0 });
                s.AddSingleton<IGameModule>(hong);
            });
        }
    }

    private static async Task GuiAsync(WebSocket ws, object o) =>
        await ws.SendAsync(JsonSerializer.SerializeToUtf8Bytes(o),
            WebSocketMessageType.Text, true, CancellationToken.None);

    private static async Task<JsonElement> ChoAsync(WebSocket ws, int seq, int toiDa = 60)
    {
        var buf = new byte[64 * 1024];
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        for (var i = 0; i < toiDa; i++)
        {
            var n = await ws.ReceiveAsync(buf, cts.Token);
            if (n.Count == 0) continue;
            var m = JsonDocument.Parse(Encoding.UTF8.GetString(buf, 0, n.Count)).RootElement.Clone();
            if (m.TryGetProperty("i", out var iv) && iv.GetInt32() == seq) return m;
        }
        throw new TimeoutException($"Không nhận được phản hồi cho seq {seq}");
    }

    [Fact]
    public async Task Lenh_tien_nem_loi_thi_GUI_LAI_KHONG_chay_lan_hai()
    {
        var hong = new ModuleHayHong();
        using var host = new HostCoModuleHong(hong);

        using var c = await host.Server.CreateWebSocketClient()
            .ConnectAsync(new Uri(host.Server.BaseAddress, "/ws"), CancellationToken.None);

        await GuiAsync(c, new { i = 1, t = (int)MsgType.Login, d = new { token = "200158100:An" } });
        await ChoAsync(c, 1);

        // Phải đang ngồi trong MỘT bàn nào đó thì khung mới nhận lệnh trong bàn.
        await GuiAsync(c, new { i = 2, t = (int)MsgType.QuickJoin, g = Contracts.GameId.BaCay, d = new { bet = 1000 } });
        await ChoAsync(c, 2);

        // Cùng MỘT khoá chống trùng cho cả hai lần gửi — đúng như client gửi lại khi mất mạng.
        const string Khoa = "khoa-cua-mot-lan-bam";

        await GuiAsync(c, new
        {
            i = 10, t = (int)MsgType.RoomCmd, g = Contracts.GameId.Lieng, c = 59_001,
            x = Khoa, d = new { amount = 1000 },
        });
        var lan1 = await ChoAsync(c, 10);

        await GuiAsync(c, new
        {
            i = 11, t = (int)MsgType.RoomCmd, g = Contracts.GameId.Lieng, c = 59_001,
            x = Khoa, d = new { amount = 1000 },
        });
        var lan2 = await ChoAsync(c, 11);

        // 🔴 Điều quan trọng nhất của cả bài kiểm: lệnh chỉ được chạy THẬT đúng một lần.
        Assert.Equal(1, hong.SoLanChay);

        // Và cả hai lần đều phải trả về "không rõ kết quả", KHÔNG phải ServerError —
        // client cần phân biệt để biết là ĐỪNG tự động gửi lại.
        Assert.Equal((int)Err.PendingReview, lan1.GetProperty("e").GetInt32());
        Assert.Equal((int)Err.PendingReview, lan2.GetProperty("e").GetInt32());

        // Lần gửi lại phải vọng đúng seq CỦA LẦN NÀY, không phải seq cũ —
        // nếu không client sẽ không bao giờ khớp được cặp và nút chết im lặng.
        Assert.Equal(11, lan2.GetProperty("i").GetInt32());

        _out.WriteLine("Lệnh tiền ném lỗi: chạy thật 1 lần, gửi lại 2 lần đều nhận -98 (không rõ kết quả)");
    }

    [Fact]
    public async Task Lenh_tien_THIEU_khoa_chong_trung_bi_tu_choi_THANG()
    {
        // Bài kiểm này từng nằm ở EndToEndTests và dùng lệnh đặt cược của Ba Cây.
        // Cào Rùa KHÔNG còn lệnh tiền nào do client gửi (tiền chỉ đi ở pha chia tiền),
        // nên nó chuyển về đây, nơi có sẵn một game giả với lệnh tiền thật sự.
        var hong = new ModuleHayHong();
        using var host = new HostCoModuleHong(hong);

        using var c = await host.Server.CreateWebSocketClient()
            .ConnectAsync(new Uri(host.Server.BaseAddress, "/ws"), CancellationToken.None);

        await GuiAsync(c, new { i = 1, t = (int)MsgType.Login, d = new { token = "200158200:An" } });
        await ChoAsync(c, 1);
        await GuiAsync(c, new { i = 2, t = (int)MsgType.QuickJoin, g = Contracts.GameId.BaCay, d = new { bet = 1000 } });
        await ChoAsync(c, 2);

        // Cố ý KHÔNG gửi x.
        await GuiAsync(c, new
        {
            i = 9, t = (int)MsgType.RoomCmd, g = Contracts.GameId.Lieng, c = 59_001,
            d = new { amount = 1000 },
        });

        var res = await ChoAsync(c, 9);
        Assert.Equal((int)Err.BadMessage, res.GetProperty("e").GetInt32());

        // Và quan trọng: nó bị chặn ở TẦNG KHUNG, module không hề được gọi.
        Assert.Equal(0, hong.SoLanChay);
        _out.WriteLine("Lệnh tiền thiếu khoá chống trùng bị chặn ngay ở khung — đúng PROTOCOL §7");
    }

    [Fact]
    public async Task Ma_loi_KHONG_RO_khac_han_ma_loi_SERVER_thuong()
    {
        // Hai mã này tuyệt đối không được gộp: ServerError nghĩa là "chắc chắn không có gì
        // xảy ra, cứ thử lại"; PendingReview nghĩa là "có thể đã xảy ra rồi, đừng thử lại".
        Assert.NotEqual((int)Err.ServerError, (int)Err.PendingReview);
        Assert.Equal(-98, (int)Err.PendingReview);
        Assert.Equal(-99, (int)Err.ServerError);
    }
}
