using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using Platform.Core.Identity;
using Platform.GameHost.Games.House;
using Platform.GameHost.Realtime;
using Platform.Protocol.TaiXiu.Classic;
using Games.TaiXiu.Classic;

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

        // Reads that fail past 10 s close every chat gate (busy); answering again opens it. The answer at the new time is read by hand
        // first: the loop's own read at the jump may come late (its lane busy), after the reads begin to fail — and a read that fails
        // moves no answer's time.
        await restrictions.ReadAsync(Ct);
        host.Restrictions.Failing = true;
        await restrictions.ReadAsync(Ct);
        Assert.Null(restrictions.ChatRefusal(45, 100));
        host.Clock.Advance(PlayerRestrictions.StaleAfter + TimeSpan.FromSeconds(1));
        Assert.Equal(IdentityMessages.Busy, restrictions.ChatRefusal(45, 100));
        host.Restrictions.Failing = false;
        await restrictions.ReadAsync(Ct);
        Assert.Null(restrictions.ChatRefusal(45, 100));
    }

    /// <summary>Gate C5 on the real socket, in MessagePack and in JSON: a Tài Xỉu line of a person whose chat is closed is refused in Tài Xỉu's own toast.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_tai_xiu_line_of_a_person_whose_chat_is_closed_is_refused_with_the_owners_words(bool json)
    {
        await using var host = new FakeHost();
        var restrictions = host.Services.GetRequiredService<PlayerRestrictions>();
        host.Restrictions.Mute(42, TaiXiuClassicGame.GameId);
        await restrictions.ReadAsync(Ct);

        using var minigame = await host.ConnectAsync("/ws/minigame");
        await SendAsync(minigame, LogIn("MiniGame", "sg_fake"), json);
        Assert.Equal("""[1,true]""", (await ReceiveAsync(minigame, json)).ToJsonString());
        await SendAsync(minigame, Frame(6, "MiniGame", "taixiuPlugin", new JsonObject { ["cmd"] = Platform.Protocol.TaiXiu.Classic.TaiXiuClassicWire.Chat, ["mgs"] = "xin chào" }), json);
        Assert.Equal($$"""[5,{"cmd":1,"mgs":"{{IdentityMessages.ChatBanned}}"}]""", (await ReceiveAsync(minigame, json)).ToJsonString(Unescaped));
    }

    /// <summary>
    /// Part B3 (gates C4, C5): a line of chat is refused for a chat ban only where its command declares the gate. A game added later that
    /// forgets it would tell a muted person's lines with no test turning red — so every zone command and every house room command spending a
    /// chat budget on this host declares its chat (the live games' lines are asked in LivestreamChat instead, gate C1).
    /// </summary>
    [Fact]
    public async Task Every_command_spending_a_chat_budget_declares_its_chat_gate()
    {
        await using var host = new FakeHost();
        var zone = host.Services.GetRequiredService<ZoneCommands>();
        var commands = Enumerable.Range(0, zone.Count).Select(i => zone[i]).ToArray();
        static bool Chats(RequestBudget? budget) => budget is { Name: var name } && name.EndsWith(" chat", StringComparison.Ordinal);

        var chats = commands.Where(c => Chats(c.Budget)).ToArray();
        // It saw the host's chats: Tài Xỉu's, Aviator's brag, a Dual game's.
        Assert.Contains(chats, c => (c.Plugin, c.Command) == ("taixiuPlugin", Platform.Protocol.TaiXiu.Classic.TaiXiuClassicWire.Chat));
        Assert.Contains(chats, c => c.Command == Platform.Protocol.Aviator.SunPhung.AviatorSunPhungWire.Brag);
        Assert.Contains(chats, c => c.Zone == "ShakeDisk");
        Assert.All(chats, c => Assert.True(c.Chat is not null, $"{c.Zone}/{c.Plugin}/{c.Command} spends {c.Budget!.Name} and declares no chat gate"));
        Assert.All(commands.Where(c => !Chats(c.Budget)), c => Assert.Null(c.Chat));

        // The house rooms by their games, named: a game that joins them is added here, and its chat is one of houseChats.
        var houses = host.Services.GetServices<IHouseRoomGame>().ToArray();
        Assert.Equal([9L, 12L, 13L, 2009L, 2012L], houses.Select(house => house.GameId).Order());
        var houseChats = houses.SelectMany(house => house.Commands.Select(command => (house.GameId, Command: command))).Where(c => Chats(c.Command.Budget)).ToArray();
        Assert.Equal(houses.Length, houseChats.Length);
        Assert.All(houseChats, c => Assert.True(c.Command.Chat is not null, $"house {c.GameId}/{c.Command.Command} declares no chat gate"));
    }
}
