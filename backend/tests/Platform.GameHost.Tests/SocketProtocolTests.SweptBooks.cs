using System.Net.WebSockets;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Platform.Core.Identity;
using Platform.GameHost.Games.BanCa;
using Platform.GameHost.Games.Live.C5;
using Platform.GameHost.Games.LoDe.Md5;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games.BanCa;
using Platform.Protocol.BanCa;
using Platform.GameHost.Realtime.Dialects;

namespace Platform.GameHost.Tests;

/// <summary>
/// The login sweep checks the other books of sockets too (docs/THIET-KE-CHI-TIET-NGUOI-CHOI.md §3.5, part B1): Bắn Cá's, cc30's, the C5 and
/// Volta pages', Lô Đề's chat heard only the bus, and a dropped event left a socket of an ended login open. Here no event at all: the
/// sweep alone finds the ended logins in two books and ends their sockets as each book tells it, leaves the live ones, and never asks about
/// a socket not logged in yet (login 0, which the database reads as unknown, ended).
/// </summary>
public sealed partial class SocketProtocolTests
{
    [Fact]
    public async Task The_sweep_ends_the_sockets_of_the_other_books_whose_logins_ended_unseen_and_leaves_the_rest()
    {
        await using var host = new FakeHost();
        var sweep = host.Services.GetServices<IHostedService>().OfType<LoginSweep>().Single();
        var banca = host.Services.GetRequiredService<BanCaSockets>();
        var c5 = host.Services.GetRequiredService<C5LiveSockets>();
        var lockedAtSea = new BookSocket(PlayerId: 1, LoginId: 501);
        var aliveAtSea = new BookSocket(PlayerId: 2, LoginId: 502);
        var chatNotLoggedIn = new BookSocket(PlayerId: 0, LoginId: 0);
        var loggedOutOnPage = new BookSocket(PlayerId: 4, LoginId: 504);
        using var a = banca.Join(lockedAtSea);
        using var b = banca.Join(aliveAtSea);
        using var c = c5.Join(chatNotLoggedIn);
        using var d = c5.Join(loggedOutOnPage);
        host.Identity.Ended[501] = LoginEnd.AdminEnded;
        host.Identity.Ended[504] = LoginEnd.Locked;
        // Were login 0 asked about, it would come back ended and close the chat socket before its first line.
        host.Identity.Ended[0] = LoginEnd.Unknown;

        await sweep.SweepAsync(Ct);

        Assert.Equal(BanCaWire.KickCodes.Unauthenticated, lockedAtSea.KickCode);
        Assert.True(loggedOutOnPage.Ended);
        Assert.Null(aliveAtSea.KickCode);
        Assert.False(chatNotLoggedIn.Ended);
    }

    /// <summary>
    /// Review B1 round 1: a book that faults listing its logins was inside the round's one try — no zone login checked, no use recorded.
    /// Now it is one line, and the registry's ended login and the other book's are ended all the same.
    /// </summary>
    [Fact]
    public async Task A_book_that_cannot_list_its_logins_holds_up_no_other_check()
    {
        await using var host = new FakeHost();
        var registry = host.Services.GetRequiredService<SocketRegistry>();
        var banca = host.Services.GetRequiredService<BanCaSockets>();
        var sweep = ActivatorUtilities.CreateInstance<LoginSweep>(host.Services, (IEnumerable<ISweptSocketBook>)[new FaultingBook(), banca]);
        using var stream = new MemoryStream();
        using var bare = System.Net.WebSockets.WebSocket.CreateFromStream(stream, new System.Net.WebSockets.WebSocketCreationOptions());
        var session = new SocketSession(bare, host.Identity, host.Ledger, registry, host.Clock, Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance, SunwinSocketDialect.Instance);
        using var registration = registry.Register(700, session);
        var atSea = new BookSocket(PlayerId: 1, LoginId: 701);
        using var joined = banca.Join(atSea);
        host.Identity.Ended[700] = LoginEnd.AdminEnded;
        host.Identity.Ended[701] = LoginEnd.AdminEnded;

        await sweep.SweepAsync(Ct);

        Assert.True(registry.HasTombstone(700), "the zone's login was never checked");
        Assert.Equal(BanCaWire.KickCodes.Unauthenticated, atSea.KickCode);
    }

    /// <summary>
    /// Lô Đề Siêu Tốc MD5's page sockets (2303) are a book too: a real socket whose login ended with no event is closed by the sweep, the
    /// other player's goes on, and is closed when its own login ends.
    /// </summary>
    [Fact]
    public async Task The_sweep_closes_the_lode_md5_sockets_of_an_ended_login_alone()
    {
        await using var host = new FakeHost(portal: "hitclub");
        using var ended = await host.ConnectAsync(LoDeMd5Rest.SocketPath, token: "sg_fake");
        using var alive = await host.ConnectAsync(LoDeMd5Rest.SocketPath, token: "sg_other");
        var sweep = host.Services.GetServices<IHostedService>().OfType<LoginSweep>().Single();
        var narrator = host.Services.GetRequiredService<LoDeMd5Narrator>();
        await WaitUntilAsync(() => narrator.LoginIds().Order().SequenceEqual([1L, 3L]));
        host.Identity.Ended[1] = LoginEnd.AdminEnded;

        await sweep.SweepAsync(Ct);

        // No board here (no database): a socket's welcome waits out its five seconds on the host's clock before it closes.
        Assert.Equal((WebSocketCloseStatus.NormalClosure, "bye"), await ReceiveCloseAfterAdvancingAsync(host.Clock, ended, TimeSpan.FromSeconds(30)));
        await WaitUntilAsync(() => narrator.LoginIds().SequenceEqual([3L]));

        host.Identity.Ended[3] = LoginEnd.Locked;
        await sweep.SweepAsync(Ct);
        Assert.Equal((WebSocketCloseStatus.NormalClosure, "bye"), await ReceiveCloseAfterAdvancingAsync(host.Clock, alive, TimeSpan.FromSeconds(30)));
    }

    private sealed class FaultingBook : ISweptSocketBook
    {
        public long[] LoginIds() => throw new InvalidOperationException("a book that cannot list its logins");

        public void EndLogins(IReadOnlySet<long> loginIds, LoginEnd reason)
        {
        }
    }

    /// <summary>A socket of Bắn Cá's book or of the C5 pages' book: what it was told.</summary>
    private sealed class BookSocket(long PlayerId, long LoginId) : IBanCaSocket, IC5Socket
    {
        public long PlayerId { get; } = PlayerId;

        public long LoginId { get; } = LoginId;

        public short GameId => global::Games.BanCa.ThiemThu.BanCaThiemThuRules.GameId;

        public int? KickCode { get; private set; }

        public bool Ended { get; private set; }

        public void Kick(int code, Closing closing) => KickCode = code;

        public void Close(Closing closing)
        {
        }

        public void Jackpots(BanCaJackpotNews news)
        {
        }

        public void LoginEnded() => Ended = true;
    }
}
