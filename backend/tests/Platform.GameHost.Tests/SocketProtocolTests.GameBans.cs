using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using Platform.Core.Cluster;
using Platform.Core.Identity;
using Platform.GameHost.Realtime;
using Games.TaiXiu.Classic;

namespace Platform.GameHost.Tests;

/// <summary>
/// Part B2 of docs/THIET-KE-CHI-TIET-NGUOI-CHOI.md (§4.2): the host's read of the admin's game bans — a ban read, its time passing, the
/// database away (closed past 10 s of failing reads, never on a clock that jumps while it answers), player.restricted reading at once — and
/// gate G1 on the real socket, in MessagePack and in JSON: a banned person's Tài Xỉu bet is refused in its own frame (the card tiles: RoomTileTests)
/// with the owner's words; another person's are not touched.
/// </summary>
public sealed partial class SocketProtocolTests
{
    [Fact]
    public async Task The_hosts_read_of_the_bans_tells_a_ban_its_time_and_closes_only_on_reads_that_fail()
    {
        await using var host = new FakeHost();
        var restrictions = host.Services.GetRequiredService<PlayerRestrictions>();
        var until = host.Clock.GetUtcNow().AddMinutes(30);
        host.Restrictions.Ban(42, 100, until);
        host.Restrictions.Ban(42, 199);

        // Not read yet: the host knows no ban.
        Assert.True(restrictions.Check(42, 100).IsAllowed);
        await restrictions.ReadAsync(Ct);
        Assert.Equal(IdentityMessages.GameBannedUntil(until, restrictions.Calendar), restrictions.Refusal(42, 100));
        Assert.Equal(IdentityMessages.GameBanned, restrictions.Refusal(42, 199));
        Assert.Null(restrictions.Refusal(42, 206));
        Assert.Null(restrictions.Refusal(44, 100));

        // Its time passes between two reads: the host lets it play.
        host.Clock.Advance(TimeSpan.FromMinutes(31));
        Assert.Null(restrictions.Refusal(42, 100));

        // A clock that jumps while the database answers closes nothing; reads that fail, past 10 s, close every gate. The answer at the new
        // time is read by hand: the loop's own read at the jump may come late (its lane busy), after the reads begin to fail — and a read
        // that fails moves no answer's time — or, still waiting for the lane at the jump, fail on its budget (the host's clock).
        host.Clock.Advance(TimeSpan.FromMinutes(5));
        await restrictions.ReadAsync(Ct);
        Assert.Null(restrictions.Refusal(44, 100));
        host.Restrictions.Failing = true;
        await restrictions.ReadAsync(Ct);
        Assert.Null(restrictions.Refusal(44, 100));
        host.Clock.Advance(PlayerRestrictions.StaleAfter + TimeSpan.FromSeconds(1));
        Assert.Equal(IdentityMessages.Busy, restrictions.Refusal(44, 100));
        host.Restrictions.Failing = false;
        await restrictions.ReadAsync(Ct);
        Assert.Null(restrictions.Refusal(44, 100));

        // player.restricted: read at once, not in two seconds.
        host.Restrictions.Ban(44, 100);
        await host.Bus.DeliverAsync(new PlayerRestricted(44));
        await WaitUntilAsync(() => restrictions.Refusal(44, 100) is not null);
        Assert.Equal(IdentityMessages.GameBanned, restrictions.Refusal(44, 100));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_bet_of_a_person_banned_from_the_game_is_refused_with_the_owners_words(bool json)
    {
        await using var host = new FakeHost();
        var restrictions = host.Services.GetRequiredService<PlayerRestrictions>();
        host.Restrictions.Ban(42, TaiXiuClassicGame.GameId);
        await restrictions.ReadAsync(Ct);

        using var minigame = await host.ConnectAsync("/ws/minigame");
        await SendAsync(minigame, LogIn("MiniGame", "sg_fake"), json);
        Assert.Equal("""[1,true]""", (await ReceiveAsync(minigame, json)).ToJsonString());
        await SendAsync(minigame, Frame(6, "MiniGame", "taixiuPlugin", new JsonObject { ["cmd"] = 1000, ["b"] = 1_000, ["aid"] = 1, ["sid"] = 1, ["eid"] = 1 }), json);
        Assert.Equal($$"""[5,{"cmd":1,"mgs":"{{IdentityMessages.GameBanned}}"}]""", (await ReceiveAsync(minigame, json)).ToJsonString(Unescaped));

    }
}
