using System.Net.WebSockets;
using Microsoft.Extensions.DependencyInjection;
using Platform.GameHost.Games.Live.C5;
using Platform.GameHost.Games.Live.Chat;
using Platform.GameHost.Games.Live.Shell;
using Platform.Infrastructure.Games.Live.Money;
using Platform.Infrastructure.Games.Live.Shell;
using Platform.Infrastructure.Hosting;
using Platform.Ledger.Tests.Live.Money;

namespace Platform.GameHost.Tests;

/// <summary>
/// The C5 live game socket on a generation-B host (step C1 of docs/cong/THIET-KE-C5-DOI-B.md, §5 D1–D4), on the real database: a page
/// names its table by the client's <c>lctp_*</c> id and is the lobby's socket signature (<c>sg_…</c>); a token that stands for no login is
/// told <c>{"code":198}</c>, a login that ended <c>{"code":199}</c> — at the opening and while the socket is open —, then closed with 1008.
/// Sunwin's wire is unchanged (its own tests, SocketGatewayTests.C5Live): its pages name the lane ids, with agent tickets.
/// </summary>
public sealed partial class SocketGatewayTests
{
    [Fact]
    public async Task A_generation_b_c5_page_opens_by_its_lctp_id_with_the_lobby_signature_and_is_told_198_or_199_when_it_is_nobody()
    {
        await using var host = await C5GenerationBHostAsync();
        var player = await host.SignUpAsync("c5genb01", "c5genbshow1");

        // The client's id of Bầu Cua's table, the lobby's signature: the game of that table, with the signature's login.
        using (var page = await ConnectC5Async(host, $"?token={player.Tokens.Signature}&tableId=77784&gameId=lctp_baucua_77784"))
        {
            Assert.True((await ReceiveC5Async(page, code: 101))["version"]!.GetValue<long>() >= 1);
            await SendC5Async(page, """{"code":200,"tableId":"77784","gameId":"lctp_baucua_77784"}""");
            Assert.Equal(player.PlayerId, (await ReceiveC5Async(page, code: 1200))["player"]!.GetValue<long>());
        }

        // The lane's own id is no id of this wire: no upgrade.
        var refused = await Assert.ThrowsAnyAsync<Exception>(() =>
            ConnectC5Async(host, $"?token={player.Tokens.Signature}&tableId=77784&gameId={EchoGame.Wire}"));
        Assert.Contains("404", refused.Message, StringComparison.Ordinal);

        // No token, one that is none, Sunwin's agent ticket of a live login: no login on this wire — 198, the page reads its token again.
        foreach (var token in new[] { "", "not-a-signature", await TicketOfAsync(host, player) })
        {
            using var page = await ConnectC5Async(host, $"?token={token}&tableId=77784&gameId=lctp_baucua_77784");
            Assert.Equal("""{"code":198}""", (await ReceiveC5Async(page)).ToJsonString());
            Assert.Equal((WebSocketCloseStatus.PolicyViolation, "login ended"), await ReceiveC5CloseAsync(page));
        }

        // The signature of a login that signed out: 199, the page stops.
        await host.Identity.SignOutAsync(player.Tokens.RefreshToken, player.Tokens.AccessToken, Ct);
        using (var page = await ConnectC5Async(host, $"?token={player.Tokens.Signature}&tableId=77784&gameId=lctp_baucua_77784"))
        {
            Assert.Equal("""{"code":199}""", (await ReceiveC5Async(page)).ToJsonString());
            Assert.Equal((WebSocketCloseStatus.PolicyViolation, "login ended"), await ReceiveC5CloseAsync(page));
        }
    }

    [Fact]
    public async Task A_generation_b_c5_socket_whose_login_ends_is_told_199_and_closed_and_the_others_stay()
    {
        await using var host = await C5GenerationBHostAsync();
        await host.StartBusAsync();
        var leaving = await host.SignUpAsync("c5genb02", "c5genbshow2");
        var staying = await host.SignUpAsync("c5genb03", "c5genbshow3");
        using var first = await ConnectC5Async(host, $"?token={leaving.Tokens.Signature}&tableId=77784&gameId=lctp_baucua_77784");
        using var second = await ConnectC5Async(host, $"?token={staying.Tokens.Signature}&tableId=77784&gameId=lctp_baucua_77784");
        await ReceiveC5Async(first, code: 101);
        await ReceiveC5Async(second, code: 101);

        // Signed out elsewhere: the bus ends that login's socket, in this wire's frame, and only that one.
        await host.Identity.SignOutAsync(leaving.Tokens.RefreshToken, leaving.Tokens.AccessToken, Ct);
        Assert.Equal("""{"code":199}""", (await ReceiveC5Async(first, code: 199)).ToJsonString());
        Assert.Equal((WebSocketCloseStatus.PolicyViolation, "login ended"), await ReceiveC5CloseAsync(first));
        await SendC5Async(second, """{"code":200,"gameId":"lctp_baucua_77784"}""");
        Assert.Equal(staying.PlayerId, (await ReceiveC5Async(second, code: 1200))["player"]!.GetValue<long>());
    }

    [Fact]
    public async Task A_sunwin_c5_page_that_names_its_table_by_the_generation_b_id_is_404()
    {
        await using var host = await C5HostAsync();
        var player = await host.SignUpAsync("c5genb04", "c5genbshow4");

        var ticket = await TicketOfAsync(host, player);
        var refused = await Assert.ThrowsAnyAsync<Exception>(() =>
            ConnectC5Async(host, $"?token={ticket}&tableId=77784&gameId=lctp_baucua_77784"));
        Assert.Contains("404", refused.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// The eight ids of the clients' tables (MessageCardGameHandler.ts, Go88 T642:198-205, Hitclub T643:196-203) name the lanes' eight tables
    /// on a generation-B host, each the game its bundle is (docs/cong/THIET-KE-C5-DOI-B.md §1): the lanes as registered, none left out.
    /// </summary>
    [Fact]
    public async Task The_generation_b_c5_ids_name_the_eight_tables_the_lanes_serve()
    {
        await using var host = await HostAsync(
            settings: new Dictionary<string, string> { [Portal.ConfigurationKey] = "hitclub" },
            services: services => services.AddSingleton<IPortalStampReader>(new NamedPortalStamp("hitclub")));
        var dialect = host.Services.GetRequiredService<IC5Dialect>();
        var games = host.Services.GetRequiredService<C5LiveGames>().ByWireGameId;

        var tables = new Dictionary<string, short>
        {
            ["lctp_baucua_77784"] = 323,
            ["lctp_xocdia_77786"] = 321,
            ["lctp_baccarat_77779"] = 328,
            ["lctp_baccarat_77778"] = 324,
            ["lctp_dragontiger_314"] = 320,
            ["lctp_sicbo_77783"] = 322,
            ["lctp_sicbo_77782"] = 327,
            ["lctp_roulette_77886"] = 435,
        };
        foreach (var (id, gameId) in tables)
        {
            Assert.True(dialect.WireGameIdOf(id) is { } wire && games.TryGetValue(wire, out var game) && game.GameId == gameId, $"{id} is not game {gameId}.");
        }

        // A lane's own id is no id of this wire (Roulette's is the client's already). Xóc Đĩa Jackpot 329, which had none, left with V736.
        foreach (var game in games.Values.Where(game => !game.WireGameId.StartsWith("lctp_", StringComparison.Ordinal)))
        {
            Assert.Null(dialect.WireGameIdOf(game.WireGameId));
        }

        Assert.DoesNotContain(games.Values, game => game.GameId == 329);
    }

    /// <summary>
    /// The eight tables the api's profile hands the generation-B bundles in <c>c5Config</c> (C7a; docs/cong/THIET-KE-C5-DOI-B.md §2.10) are
    /// this host's: each page id the dialect's, naming the table's game; each chat room the one its lane registered for that game, whose
    /// rule is the balance the page asks before a line — more than it. Every id of the dialect is among them: no table left out.
    /// </summary>
    [Fact]
    public async Task The_c5_tables_the_generation_b_profile_names_are_the_hosts_pages_rooms_and_chat_balance()
    {
        await using var host = await HostAsync(
            settings: new Dictionary<string, string> { [Portal.ConfigurationKey] = "hitclub" },
            services: services => services.AddSingleton<IPortalStampReader>(new NamedPortalStamp("hitclub")));
        var dialect = host.Services.GetRequiredService<IC5Dialect>();
        var games = host.Services.GetRequiredService<C5LiveGames>().ByWireGameId;
        var chat = host.Services.GetRequiredService<ILivestreamChat>();

        Assert.Equal(8, C5GenerationBTables.All.Count);
        Assert.Equal(SimmsJsonC5Dialect.WireGameIds.Keys.Order(StringComparer.Ordinal), C5GenerationBTables.All.Select(table => table.PageId).Order(StringComparer.Ordinal));
        Assert.Equal(8, C5GenerationBTables.All.Select(table => table.ConfigKey).Distinct(StringComparer.Ordinal).Count());
        foreach (var table in C5GenerationBTables.All)
        {
            Assert.True(
                dialect.WireGameIdOf(table.PageId) is { } wire && games.TryGetValue(wire, out var game) && game.GameId == table.GameId,
                $"{table.PageId} is not game {table.GameId}.");
            var room = chat.RoomOfC5(table.ChatRoom);
            Assert.NotNull(room);
            Assert.True(room.GameId == table.GameId, $"{table.ChatRoom} is not the room of game {table.GameId}.");
            Assert.Equal(C5GenerationBTables.BalanceToChat + 1, room.Rules.LeastBalance);
        }
    }

    /// <summary>
    /// <see cref="C5HostAsync"/> on a generation-B host: the portal a hitclub one (its client's wire), this test's game on Bầu Cua's table,
    /// and <paramref name="room"/> its chat room, if given.
    /// </summary>
    private Task<GameHostOverDatabase> C5GenerationBHostAsync(LivestreamChatRoom? room = null) => HostAsync(
        settings: new Dictionary<string, string> { [Portal.ConfigurationKey] = "hitclub" },
        services: services =>
        {
            services.AddSingleton<IPortalStampReader>(new NamedPortalStamp("hitclub"));
            services.WithoutTheLanesGames();
            services.AddSingleton(TimeProvider.System);
            services.AddSingleton<ILiveRulesCatalog>(new LiveWorld.TestCatalog(new LiveWorld.TestRules(0, EchoGame.Id)));
            services.AddSingleton<IC5LiveGame>(new EchoGame());
            if (room is not null)
            {
                services.AddSingleton(room);
            }
        });
}
