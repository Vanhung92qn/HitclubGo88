using Games.BanCa;
using Games.BanCa.HaiThan;
using Games.BanCa.ThiemThu;
using Microsoft.Extensions.Logging.Abstractions;
using Platform.GameHost.Games.BanCa;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games.BanCa;

namespace Platform.GameHost.Tests.BanCa;

/// <summary>
/// A version's jackpot news reaches the sockets of that version only (BanCaSockets.Jackpots, step B2a): Hải Thần's pop is not told to
/// Thiềm Thừ's lobby, nor Thiềm Thừ's amounts to Hải Thần's desk — one host serves both versions' sockets from one book.
/// </summary>
public sealed class BanCaVersionNewsTests
{
    [Fact]
    public void A_versions_news_reaches_its_own_sockets_only()
    {
        var sockets = new BanCaSockets(TimeProvider.System, NullLogger<BanCaSockets>.Instance);
        var thiemThu = new NewsSocket(BanCaThiemThuRules.GameId, PlayerId: 1);
        var haiThan = new NewsSocket(BanCaHaiThanRules.GameId, PlayerId: 2);
        var haiThanToo = new NewsSocket(BanCaHaiThanRules.GameId, PlayerId: 3);
        using var a = sockets.Join(thiemThu);
        using var b = sockets.Join(haiThan);
        using var c = sockets.Join(haiThanToo);

        var haiThanPop = News(BanCaHaiThanRules.GameId, 2_400);
        var thiemThuMove = News(BanCaThiemThuRules.GameId, 400);
        sockets.Jackpots(haiThanPop);
        sockets.Jackpots(thiemThuMove);

        Assert.Equal([thiemThuMove], thiemThu.Told);
        Assert.Equal([haiThanPop], haiThan.Told);
        Assert.Equal([haiThanPop], haiThanToo.Told);
    }

    private static BanCaJackpotNews News(short gameId, long amount) =>
        new(gameId, new Dictionary<RoomKind, long> { [RoomKind.Dragon] = amount }, Moved: true, [new BanCaPopNotice(amount, (short)RoomKind.Dragon, amount, "a player", BanCaPopCause.DragonBall, 1, DateTimeOffset.UnixEpoch)]);

    /// <summary>A socket of one version: the news it was told.</summary>
    private sealed class NewsSocket(short GameId, long PlayerId) : IBanCaSocket
    {
        public long PlayerId { get; } = PlayerId;

        public long LoginId => 500 + PlayerId;

        public short GameId { get; } = GameId;

        public List<BanCaJackpotNews> Told { get; } = [];

        public void Kick(int code, Closing closing)
        {
        }

        public void Close(Closing closing)
        {
        }

        public void Jackpots(BanCaJackpotNews news) => Told.Add(news);
    }
}
