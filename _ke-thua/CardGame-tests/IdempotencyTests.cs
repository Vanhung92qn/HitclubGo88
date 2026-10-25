using CardGame.Contracts;
using CardGame.Server.Net;
using Microsoft.Extensions.Logging.Abstractions;
using StackExchange.Redis;
using Xunit;
using Xunit.Abstractions;

namespace CardGame.Tests;

/// <summary>
/// Kiểm chứng chốt chống trùng lệnh tiền (PROTOCOL.md §7).
///
/// Đây là bộ test về ĐÚNG ĐẮN, không phải hiệu năng: sai ở đây là trừ tiền người chơi hai lần.
/// </summary>
public class IdempotencyTests(ITestOutputHelper output)
{
    private readonly ITestOutputHelper _out = output;

    /// <summary>
    /// Test chạy trên Redis THẬT nên phải có db riêng: db15, tách khỏi db5 của bản chạy thật
    /// và khỏi db1 đang chứa 6,34 triệu khoá. Dùng chung db với bản thật là có ngày một lần
    /// chạy test xoá mất khoá của người đang chơi.
    /// </summary>
    private static readonly RedisOptions DbCuaTest = new() { Database = 15 };

    private static Envelope KetQua(int seq) =>
        Envelope.Ok(seq, (int)MsgRes.Extension, GameId.BaCay, 51001);

    // ── Bản trong bộ nhớ ───────────────────────────────────────────────────

    [Fact]
    public async Task Trong_mot_tien_trinh_chi_MOT_lenh_duoc_chay()
    {
        using var store = new InMemoryIdempotencyStore(NullLogger<InMemoryIdempotencyStore>.Instance);
        const string Key = "u1:abc-123";

        var (dau, _) = await store.TryBeginAsync(Key, default);
        Assert.True(dau);
        await store.CompleteAsync(Key, KetQua(1), default);

        // Gửi lại cùng khoá: PHẢI trả kết quả cũ, KHÔNG chạy lại.
        var (lai, cu) = await store.TryBeginAsync(Key, default);
        Assert.False(lai);
        Assert.NotNull(cu);
    }

    [Fact]
    public async Task Ba_muoi_hai_luong_giat_cung_mot_khoa_thi_dung_MOT_luong_thang()
    {
        using var store = new InMemoryIdempotencyStore(NullLogger<InMemoryIdempotencyStore>.Instance);
        const string Key = "u1:dua-nhau";

        var thang = 0;
        await Task.WhenAll(Enumerable.Range(0, 32).Select(async _ =>
        {
            var (dau, _) = await store.TryBeginAsync(Key, default);
            if (dau)
            {
                Interlocked.Increment(ref thang);
                await store.CompleteAsync(Key, KetQua(1), default);
            }
        }));

        Assert.Equal(1, thang);
    }

    [Fact]
    public async Task LO_HONG_da_tien_trinh_cua_ban_trong_bo_nho_phai_lo_ro()
    {
        // Test này CỐ Ý chứng minh bản trong bộ nhớ KHÔNG đủ khi chạy nhiều tiến trình.
        // Nó là lý do tồn tại của RedisIdempotencyStore — ghi lại đây để đừng ai
        // "tối giản" bằng cách bỏ Redis đi.
        using var tienTrinhA = new InMemoryIdempotencyStore(NullLogger<InMemoryIdempotencyStore>.Instance);
        using var tienTrinhB = new InMemoryIdempotencyStore(NullLogger<InMemoryIdempotencyStore>.Instance);
        const string Key = "u1:cung-mot-lenh";

        var (aDau, _) = await tienTrinhA.TryBeginAsync(Key, default);
        await tienTrinhA.CompleteAsync(Key, KetQua(1), default);

        // Client gửi lại, load balancer đẩy sang tiến trình B.
        var (bDau, _) = await tienTrinhB.TryBeginAsync(Key, default);

        Assert.True(aDau);
        Assert.True(bDau);   // ← CẢ HAI cùng chạy = TRỪ TIỀN HAI LẦN
        _out.WriteLine("Xác nhận: bản trong bộ nhớ KHÔNG chặn được trùng lệnh giữa 2 tiến trình.");
    }

    // ── Bản Redis ──────────────────────────────────────────────────────────

    private static async Task<IConnectionMultiplexer?> ThuNoiRedis()
    {
        try
        {
            var opt = ConfigurationOptions.Parse("127.0.0.1:6379");
            opt.ConnectTimeout = 2000;
            opt.AbortOnConnectFail = false;
            var mux = await ConnectionMultiplexer.ConnectAsync(opt);
            return mux.IsConnected ? mux : null;
        }
        catch (RedisConnectionException)
        {
            return null;
        }
    }

    [Fact]
    public async Task Redis_CHAN_duoc_trung_lenh_giua_HAI_tien_trinh()
    {
        var mux = await ThuNoiRedis();
        if (mux is null)
        {
            _out.WriteLine("Bỏ qua: không nối được Redis ở 127.0.0.1:6379");
            return;
        }

        await using var _ = mux;

        // Hai store RIÊNG BIỆT = mô phỏng hai tiến trình server sau load balancer.
        var tienTrinhA = new RedisIdempotencyStore(mux, DbCuaTest, NullLogger<RedisIdempotencyStore>.Instance);
        var tienTrinhB = new RedisIdempotencyStore(mux, DbCuaTest, NullLogger<RedisIdempotencyStore>.Instance);

        var key = $"test:{Guid.NewGuid():N}";

        var (aDau, _) = await tienTrinhA.TryBeginAsync(key, default);
        Assert.True(aDau);
        await tienTrinhA.CompleteAsync(key, KetQua(7), default);

        // Client gửi lại, lần này rơi vào tiến trình B.
        var (bDau, cu) = await tienTrinhB.TryBeginAsync(key, default);

        Assert.False(bDau);          // ← B KHÔNG được chạy lại
        Assert.NotNull(cu);          // ← và nhận đúng kết quả A đã tính
        Assert.Equal(7, cu!.I);

        _out.WriteLine("Redis chặn thành công: tiến trình B nhận lại kết quả của A, không chạy lại.");
    }

    [Fact]
    public async Task Redis_chi_cho_MOT_nguoi_thang_khi_nhieu_tien_trinh_giat_cung_luc()
    {
        var mux = await ThuNoiRedis();
        if (mux is null)
        {
            _out.WriteLine("Bỏ qua: không nối được Redis");
            return;
        }

        await using var _ = mux;

        // 16 "tiến trình" cùng nhận một lệnh gửi lại — tình huống xấu nhất của load balancer.
        var stores = Enumerable.Range(0, 16)
            .Select(_ => new RedisIdempotencyStore(mux, DbCuaTest, NullLogger<RedisIdempotencyStore>.Instance))
            .ToArray();

        var key = $"test:{Guid.NewGuid():N}";
        var thang = 0;

        await Task.WhenAll(stores.Select(async s =>
        {
            var (dau, _) = await s.TryBeginAsync(key, default);
            if (dau)
            {
                Interlocked.Increment(ref thang);
                await s.CompleteAsync(key, KetQua(1), default);
            }
        }));

        Assert.Equal(1, thang);
        _out.WriteLine($"16 tiến trình giành cùng lúc → đúng {thang} tiến trình được chạy.");
    }
}
