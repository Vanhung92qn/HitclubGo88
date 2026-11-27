using Microsoft.Extensions.DependencyInjection;
using Platform.Core.Identity;
using Platform.GameHost.Realtime;

namespace Platform.GameHost.Tests;

/// <summary>
/// Part B3 of docs/THIET-KE-CHI-TIET-NGUOI-CHOI.md (§5): the host's read of the admin's chat bans — everywhere or game by game, the latest
/// until of those that reach a game (for good when one is), a ban of one game never closing another's chat, its time passing, and the
/// reader closed as B2's: busy past 10 s of reads that fail.
/// </summary>
public sealed partial class SocketProtocolTests
{
    [Fact]
    public async Task The_hosts_read_of_the_chat_bans_tells_where_they_reach_and_until_when()
    {
        await using var host = new FakeHost();
        var restrictions = host.Services.GetRequiredService<PlayerRestrictions>();
        var now = host.Clock.GetUtcNow();
        host.Restrictions.Mute(42, until: now.AddMinutes(30));
        host.Restrictions.Mute(42, 100, now.AddHours(2));
        host.Restrictions.Mute(43, 100);
        host.Restrictions.Ban(44, 100);
        await restrictions.ReadAsync(Ct);

        // 42: everywhere for 30 minutes, game 100 for two hours — the later tells there, the earlier elsewhere.
        Assert.Equal(IdentityMessages.ChatBannedUntil(now.AddHours(2), restrictions.Calendar), restrictions.ChatRefusal(42, 100));
        Assert.Equal(IdentityMessages.ChatBannedUntil(now.AddMinutes(30), restrictions.Calendar), restrictions.ChatRefusal(42, 200));

        // 43: game 100 only, for good; another game's chat open. 44: banned from the game, its chat open; and no chat ban is a game ban.
        Assert.Equal(IdentityMessages.ChatBanned, restrictions.ChatRefusal(43, 100));
        Assert.Null(restrictions.ChatRefusal(43, 200));
        Assert.Null(restrictions.ChatRefusal(44, 100));
        Assert.Null(restrictions.Refusal(42, 100));

        // The everywhere ban's time passes: game 100 still closed, the rest open.
        host.Clock.Advance(TimeSpan.FromMinutes(31));
        Assert.Null(restrictions.ChatRefusal(42, 200));
        Assert.NotNull(restrictions.ChatRefusal(42, 100));

        // Reads that fail past 10 s close every chat gate (busy); answering again opens it.
        host.Restrictions.Failing = true;
        await restrictions.ReadAsync(Ct);
        Assert.Null(restrictions.ChatRefusal(45, 100));
        host.Clock.Advance(PlayerRestrictions.StaleAfter + TimeSpan.FromSeconds(1));
        Assert.Equal(IdentityMessages.Busy, restrictions.ChatRefusal(45, 100));
        host.Restrictions.Failing = false;
        await restrictions.ReadAsync(Ct);
        Assert.Null(restrictions.ChatRefusal(45, 100));
    }
}
