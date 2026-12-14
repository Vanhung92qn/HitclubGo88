using System.Text.Json.Nodes;
using Games.TaiXiu;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using Platform.Core.Identity;
using Platform.Core.Ledger;
using Platform.GameHost.Games.TaiXiu;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.TaiXiu;
using Platform.Ledger.Tests.TaiXiu;
using Platform.Protocol.TaiXiu;
using Platform.GameHost.Games.TaiXiu.Classic;
using Platform.Protocol.TaiXiu.Classic;
using Games.TaiXiu.Classic;

namespace Platform.GameHost.Tests;

/// <summary>
/// Tài Xỉu's bet end to end (docs/THIET-KE-P5.md §4.5, §4.10): the real game host, a real database, real frames in both
/// codecs. The host's own driver opens the round; its view learns it by reading the database.
/// </summary>
public sealed partial class SocketGatewayTests
{
    private const long MinimumStake = 1_000;

    [Theory]
    [MemberData(nameof(BothCodecs))]
    public async Task A_bet_is_answered_after_its_commit_with_the_totals_and_its_stake_is_in_the_round(bool json)
    {
        await using var host = await HostAsync();
        var round = await OpenTaiXiuRoundAsync(host);
        var player = await host.SignUpAsync("bettor001", "bettorshow1");
        await using var mini = await MiniGameAsync(host, player, json);

        await mini.SendAsync(TaiXiuBet(round.Sid, TaiXiuClassicWire.Tai, 30_000));
        Assert.Equal("""[5,{"cmd":1000,"aid":1,"eid":1,"tB":30000,"tEB":30000,"tU":1}]""", (await mini.ReceiveAsync()).ToJsonString());
        await mini.SendAsync(TaiXiuBet(round.Sid, TaiXiuClassicWire.Tai, 20_000));
        Assert.Equal("""[5,{"cmd":1000,"aid":1,"eid":1,"tB":50000,"tEB":50000,"tU":1}]""", (await mini.ReceiveAsync()).ToJsonString());

        Assert.Equal(Grant - 50_000, await host.Db.Ledger.FindBalanceAsync(AccountKind.PlayerMain, player.PlayerId, Ct));
        Assert.Equal(50_000, await host.Db.Ledger.FindBalanceAsync(AccountKind.RoundEscrow, round.Id, Ct));
    }

    [Fact]
    public async Task Each_refused_bet_is_answered_with_its_reason_and_moves_nothing()
    {
        await using var host = await HostAsync();
        var round = await OpenTaiXiuRoundAsync(host);
        var player = await host.SignUpAsync("bettor002", "bettorshow2");
        await using var mini = await MiniGameAsync(host, player, json: false);
        await mini.SendAsync(TaiXiuBet(round.Sid, TaiXiuClassicWire.Xiu, 1_000));
        Assert.Equal(1000, (await mini.ReceiveAsync())[1]!["cmd"]!.GetValue<long>());

        Assert.Equal("Mỗi phiên chỉ được đặt một cửa.", await RefusalAsync(mini, TaiXiuBet(round.Sid, TaiXiuClassicWire.Tai, 1_000)));
        Assert.Equal("Số dư không đủ.", await RefusalAsync(mini, TaiXiuBet(round.Sid, TaiXiuClassicWire.Xiu, Grant)));
        Assert.Equal("Mức cược tối thiểu là 1.000.", await RefusalAsync(mini, TaiXiuBet(round.Sid, TaiXiuClassicWire.Xiu, 999)));
        Assert.Equal("Đã hết thời gian đặt cược.", await RefusalAsync(mini, TaiXiuBet(round.Sid + 1, TaiXiuClassicWire.Xiu, 1_000)));
        Assert.Equal("Bet không hợp lệ!", await RefusalAsync(mini, TaiXiuBet(round.Sid, 3, 1_000)));
        Assert.Equal("Bet không hợp lệ!", await RefusalAsync(mini, TaiXiuBet(round.Sid, TaiXiuClassicWire.Xiu, 0)));

        Assert.Equal(Grant - 1_000, await host.Db.Ledger.FindBalanceAsync(AccountKind.PlayerMain, player.PlayerId, Ct));
        Assert.Equal(1, await host.Db.ScalarAsync<long>("SELECT count(*) FROM game.bet"));
    }

    [Fact]
    public async Task Bets_over_the_budget_are_answered_too_fast_never_dropped()
    {
        await using var host = await HostAsync();
        var round = await OpenTaiXiuRoundAsync(host);
        var player = await host.SignUpAsync("bettor003", "bettorshow3");
        await using var mini = await MiniGameAsync(host, player, json: false);

        // Ten at once (refused in memory: a session number nobody bets on — nothing slows them), then the eleventh.
        for (var i = 0; i < TaiXiuClassicCommands.Bets.Burst; i++)
        {
            await mini.SendAsync(TaiXiuBet(round.Sid + 1, TaiXiuClassicWire.Tai, 1_000));
        }

        await mini.SendAsync(TaiXiuBet(round.Sid + 1, TaiXiuClassicWire.Tai, 1_000));
        for (var i = 0; i < TaiXiuClassicCommands.Bets.Burst; i++)
        {
            Assert.Equal("Đã hết thời gian đặt cược.", Message(await mini.ReceiveAsync()));
        }

        Assert.Equal("Thao tác quá nhanh, vui lòng thử lại.", Message(await mini.ReceiveAsync()));
    }

    [Fact]
    public async Task A_bet_from_a_minigame_zone_not_logged_in_is_answered_busy()
    {
        await using var host = await HostAsync();
        var round = await OpenTaiXiuRoundAsync(host);
        var player = await host.SignUpAsync("bettor004", "bettorshow4");
        await using var mini = await host.ConnectAsync("minigame", player.Tokens.WsToken, json: false);

        await mini.SendAsync(TaiXiuBet(round.Sid, TaiXiuClassicWire.Tai, 1_000));

        Assert.Equal("Hệ thống đang bận, vui lòng thử lại.", Message(await mini.ReceiveAsync()));
        Assert.Equal(0, await host.Db.ScalarAsync<long>("SELECT count(*) FROM game.bet"));
    }

    /// <summary>
    /// 1005 end to end (docs/THIET-KE-P5.md §4.9): the snapshot, the totals as they change, the player's own bet in the next
    /// snapshot — over the host's own narrator, reading what the host's driver and the bets wrote.
    /// </summary>
    [Theory]
    [MemberData(nameof(BothCodecs))]
    public async Task A_subscribed_zone_gets_its_snapshot_then_the_totals_as_they_change_and_its_own_bet_in_the_next(bool json)
    {
        await using var host = await HostAsync();
        var round = await OpenTaiXiuRoundAsync(host);
        var player = await host.SignUpAsync("watcher01", "watchershow1");
        await using var mini = await MiniGameAsync(host, player, json);

        var snapshot = await SubscribeAsync(mini);
        Assert.Equal(round.Sid, snapshot["sid"]!.GetValue<long>());
        Assert.Equal(2, snapshot["gS"]!.GetValue<long>());
        Assert.InRange(snapshot["rmT"]!.GetValue<long>(), 1, 50_000);
        Assert.Equal((50_000L, 15_000L), (snapshot["tFB"]!.GetValue<long>(), snapshot["tFP"]!.GetValue<long>()));
        Assert.Equal("""[]""", snapshot["htr"]!.ToJsonString());
        Assert.Equal("""[{"aid":1,"B":{"tB":0,"tU":0},"S":{"tB":0,"tU":0}}]""", snapshot["gi"]!.ToJsonString());
        Assert.Equal("""[]""", snapshot["cH"]!.ToJsonString());

        await mini.SendAsync(TaiXiuBet(round.Sid, TaiXiuClassicWire.Tai, 30_000));
        Assert.Equal(1000, (await mini.ReceiveAsync())[1]!["cmd"]!.GetValue<long>());
        // The narrator reads the totals once a second of the host's clock.
        host.Clock.Advance(TaiXiuNarrator.TotalsInterval);
        Assert.Equal("""[5,{"cmd":1008,"gi":[{"aid":1,"B":{"tB":30000,"tU":1},"S":{"tB":0,"tU":0}}]}]""", (await mini.ReceiveAsync()).ToJsonString());

        var again = await SubscribeAsync(mini);
        Assert.Equal("""[{"aid":1,"B":{"tB":30000,"tU":1},"S":{"tB":0,"tU":0},"b":{"eid":1,"v":30000}}]""", again["gi"]!.ToJsonString());
    }

    /// <summary>
    /// A zone watches once however often it sends 1005 (the client sends one at every LogIn and when the window first
    /// opens), and stops at its LogOut — nothing more is told to it (docs/THIET-KE-P5.md §4.9).
    /// </summary>
    [Fact]
    public async Task A_zone_watches_once_however_often_it_subscribes_and_is_told_nothing_after_its_logout()
    {
        await using var host = await HostAsync();
        var round = await OpenTaiXiuRoundAsync(host);
        var narrator = host.Services.GetRequiredService<TaiXiuNarrator>();
        var player = await host.SignUpAsync("watcher02", "watchershow2");
        var other = await host.SignUpAsync("watcher03", "watchershow3");
        await using var mini = await MiniGameAsync(host, player, json: false);
        await using var otherMini = await MiniGameAsync(host, other, json: false);

        await SubscribeAsync(mini);
        await SubscribeAsync(mini);
        Assert.Equal(1, narrator.Watching);
        await mini.SendAsync(Frame(2, "MiniGame"));
        Assert.Equal("""[2,true,0]""", (await mini.ReceiveAsync()).ToJsonString());
        Assert.Equal(0, narrator.Watching);

        // Totals that change, read: a zone still watching would have its 1008 queued before the answer to its next LogIn.
        await otherMini.SendAsync(TaiXiuBet(round.Sid, TaiXiuClassicWire.Xiu, 2_000));
        Assert.Equal(1000, (await otherMini.ReceiveAsync())[1]!["cmd"]!.GetValue<long>());
        host.Clock.Advance(TaiXiuNarrator.TotalsInterval);
        await Task.Delay(TaiXiuRoundView.PollInterval * 4, Ct);
        await mini.SendAsync(LogIn("MiniGame", player.Tokens.Signature));
        Assert.Equal("""[1,true]""", (await mini.ReceiveAsync()).ToJsonString());
    }

    /// <summary>
    /// 1007 and 1009 end to end (§4.9, E9): a finished round shows in its session detail and in each player's history, with
    /// the numbers its close stored; a running one does not; and both always answer — over the budget, and from a zone
    /// not logged in, with an empty answer (V14).
    /// </summary>
    [Theory]
    [MemberData(nameof(BothCodecs))]
    public async Task A_finished_round_is_in_its_session_detail_and_its_players_history_and_both_always_answer(bool json)
    {
        // The players' budgets on a clock that stands: nothing refills while the host serves — however slowly.
        var budgetClock = new FakeTimeProvider();
        await using var host = await HostAsync(budgetClock: budgetClock);
        var round = await OpenTaiXiuRoundAsync(host);
        var tai = await host.SignUpAsync("history01", "historyshow1");
        var xiu = await host.SignUpAsync("history02", "historyshow2");
        await using var mini = await MiniGameAsync(host, tai, json);
        await using var other = await MiniGameAsync(host, xiu, json: !json);

        Assert.Equal("""[5,{"cmd":1007,"ended":false}]""", (await RequestAsync(mini, SessionDetail(round.Sid))).ToJsonString());
        Assert.Equal(1000, (await RequestAsync(mini, TaiXiuBet(round.Sid, TaiXiuClassicWire.Tai, 30_000)))[1]!["cmd"]!.GetValue<long>());
        Assert.Equal(1000, (await RequestAsync(other, TaiXiuBet(round.Sid, TaiXiuClassicWire.Xiu, 20_000)))[1]!["cmd"]!.GetValue<long>());
        var played = await PlayOutAsync(host, round);
        var dice = played.Dice!.Value;
        var stored = (await new TaiXiuWorld(host.Db).Store.ReadPositionsAsync(round.Id, Ct)).Single(position => position.PlayerId == tai.PlayerId);

        var detail = (JsonObject)(await RequestAsync(mini, SessionDetail(round.Sid)))[1]!;
        var bets = detail["bs"]!.AsArray().Select(bet => $"{bet!["dn"]} {bet["eid"]} {bet["b"]} {bet["rf"]}").ToList();
        detail.Remove("bs");
        Assert.Equal(
            $$"""{"cmd":1007,"ended":true,"sid":{{round.Sid}},"d1":{{dice.First}},"d2":{{dice.Second}},"d3":{{dice.Third}},"st":{{played.OpensAt.ToUnixTimeMilliseconds()}}}""",
            detail.ToJsonString());
        // Balancing gave back the 10,000 of Tài's 30,000 that Xỉu's 20,000 did not match.
        Assert.Equal(["historyshow1 1 30000 10000", "historyshow2 2 20000 0"], bets);

        var history = (JsonObject)(await RequestAsync(mini, BetHistory()))[1]!;
        var item = (JsonObject)Assert.Single(history["items"]!.AsArray())!;
        Assert.True(item["crt"]!.GetValue<long>() > 0);
        item.Remove("crt");
        Assert.Equal(
            $$"""{"sid":{{round.Sid}},"eid":1,"d1":{{dice.First}},"d2":{{dice.Second}},"d3":{{dice.Third}},"b":30000,"rf":{{stored.Refund}},"po":{{stored.Payout}}}""",
            item.ToJsonString());

        // Another asset than the one the client knows: answered, empty.
        Assert.Equal("""[5,{"cmd":1007,"ended":false}]""", (await RequestAsync(mini, SessionDetail(round.Sid, asset: 2))).ToJsonString());
        Assert.Equal("""[5,{"cmd":1009,"aid":1,"items":[]}]""", (await RequestAsync(mini, BetHistory(asset: 2))).ToJsonString());

        // Over the shared budget (5 at once), on a socket of the player who asked nothing yet (the budget is the player's,
        // N-7): the sixth is answered, empty.
        await using var eager = await MiniGameAsync(host, xiu, json);
        for (var i = 0; i < TaiXiuClassicCommands.Queries.Burst + 1; i++)
        {
            await eager.SendAsync(SessionDetail(round.Sid));
        }

        for (var i = 0; i < TaiXiuClassicCommands.Queries.Burst; i++)
        {
            Assert.True((await eager.ReceiveAsync())[1]!["ended"]!.GetValue<bool>());
        }

        Assert.Equal("""[5,{"cmd":1007,"ended":false}]""", (await eager.ReceiveAsync()).ToJsonString());

        // One request more once its 250 ms have passed — the number written out — and one only.
        budgetClock.Advance(TimeSpan.FromMilliseconds(250));
        Assert.True((await RequestAsync(eager, SessionDetail(round.Sid)))[1]!["ended"]!.GetValue<bool>());
        Assert.Equal("""[5,{"cmd":1007,"ended":false}]""", (await RequestAsync(eager, SessionDetail(round.Sid))).ToJsonString());

        // A zone not logged in: answered, empty.
        await using var anonymous = await host.ConnectAsync("minigame", tai.Tokens.WsToken, json: false);
        Assert.Equal("""[5,{"cmd":1007,"ended":false}]""", (await RequestAsync(anonymous, SessionDetail(round.Sid))).ToJsonString());
        Assert.Equal("""[5,{"cmd":1009,"aid":1,"items":[]}]""", (await RequestAsync(anonymous, BetHistory())).ToJsonString());
    }

    /// <summary>1011 end to end (§4.9, E8-g): a line comes back to every zone watching, the writer's too; too long or too fast is refused.</summary>
    [Fact]
    public async Task A_chat_line_comes_back_to_every_zone_watching_and_too_long_or_too_fast_is_refused()
    {
        await using var host = await HostAsync();
        await OpenTaiXiuRoundAsync(host);
        var writer = await host.SignUpAsync("chatter01", "chattershow1");
        var reader = await host.SignUpAsync("chatter02", "chattershow2");
        await using var mini = await MiniGameAsync(host, writer, json: true);
        await using var other = await MiniGameAsync(host, reader, json: false);
        await SubscribeAsync(mini);
        await SubscribeAsync(other);

        // Written with a tab between the words, as a pasted text may be: stored and told with a space (NR-5).
        await mini.SendAsync(Chat("tài	đi"));

        const string Line = """[5,{"cmd":1011,"fu":"chattershow1","mgs":"tài đi"}]""";
        Assert.Equal(Line, (await mini.ReceiveAsync()).ToJsonString(Unescaped));
        Assert.Equal(Line, (await other.ReceiveAsync()).ToJsonString(Unescaped));
        Assert.Equal("Tin nhắn tối đa 50 ký tự.", Message(await RequestAsync(mini, Chat(new string('x', TaiXiuChatCommand.MaxLength + 1)))));
        Assert.Equal("Bạn gửi tin quá nhanh.", Message(await RequestAsync(mini, Chat("nữa"))));

        // A blank line is dropped without a word: the answer to the next request is the next frame.
        await other.SendAsync(Chat("   "));
        Assert.Equal("""[5,{"cmd":1007,"ended":false}]""", (await RequestAsync(other, SessionDetail(0))).ToJsonString());
        Assert.Equal(1, await host.Db.ScalarAsync<long>("SELECT count(*) FROM game.chat_message"));
    }

    /// <summary>
    /// Review P5.6, N-1: the chat budget was each socket's, and a login may hold 16 sockets — 16 budgets for one player. It
    /// is the player's: two lines written on one socket leave none for its other socket.
    /// </summary>
    [Fact]
    public async Task The_chat_budget_is_the_players_over_every_socket_it_holds()
    {
        await using var host = await HostAsync();
        await OpenTaiXiuRoundAsync(host);
        var writer = await host.SignUpAsync("chatter11", "chattershow11");
        await using var first = await MiniGameAsync(host, writer, json: false);
        await using var second = await MiniGameAsync(host, writer, json: true);

        await first.SendAsync(Chat("một"));
        await first.SendAsync(Chat("hai"));
        // Both written: the answer to the next request of that socket comes after them.
        Assert.Equal("""[5,{"cmd":1007,"ended":false}]""", (await RequestAsync(first, SessionDetail(0))).ToJsonString());

        await second.SendAsync(Chat("ba"));
        await second.SendAsync(SessionDetail(0));
        Assert.Equal("Bạn gửi tin quá nhanh.", Message(await second.ReceiveAsync()));
        Assert.Equal("""[5,{"cmd":1007,"ended":false}]""", (await second.ReceiveAsync()).ToJsonString());
        Assert.Equal(2, await host.Db.ScalarAsync<long>("SELECT count(*) FROM game.chat_message"));
    }

    /// <summary>
    /// Review P5.6, N-7: 1005 had no budget — a snapshot for every one of the ten frames a second a socket may send. Three
    /// at once, then one every 2 s; over it the request is dropped, and the zone, which already watches, loses nothing.
    /// </summary>
    [Fact]
    public async Task Subscriptions_over_their_budget_are_dropped_and_the_zone_goes_on_watching()
    {
        await using var host = await HostAsync();
        var round = await OpenTaiXiuRoundAsync(host);
        var narrator = host.Services.GetRequiredService<TaiXiuNarrator>();
        var player = await host.SignUpAsync("watcher11", "watchershow11");
        var other = await host.SignUpAsync("watcher12", "watchershow12");
        await using var mini = await MiniGameAsync(host, player, json: false);
        await using var otherMini = await MiniGameAsync(host, other, json: false);
        for (var i = 0; i < 3; i++)
        {
            await SubscribeAsync(mini);
        }

        // The fourth within the two seconds: no snapshot — the next frame is the answer to the request after it.
        await mini.SendAsync(Frame(6, "MiniGame", "taixiuPlugin", new JsonObject { ["cmd"] = 1005 }));
        Assert.Equal("""[5,{"cmd":1007,"ended":false}]""", (await RequestAsync(mini, SessionDetail(0))).ToJsonString());
        Assert.Equal(1, narrator.Watching);

        await otherMini.SendAsync(TaiXiuBet(round.Sid, TaiXiuClassicWire.Xiu, 2_000));
        Assert.Equal(1000, (await otherMini.ReceiveAsync())[1]!["cmd"]!.GetValue<long>());
        host.Clock.Advance(TaiXiuNarrator.TotalsInterval);
        Assert.Equal("""[5,{"cmd":1008,"gi":[{"aid":1,"B":{"tB":0,"tU":0},"S":{"tB":2000,"tU":1}}]}]""", (await mini.ReceiveAsync()).ToJsonString());

        // And nothing was set off by the dropped one: no snapshot follows it a moment later.
        await Task.Delay(TimeSpan.FromSeconds(2), Ct);
        Assert.Equal("""[5,{"cmd":1007,"ended":false}]""", (await RequestAsync(mini, SessionDetail(0))).ToJsonString());
    }

    /// <summary>
    /// "The zone already watches" must hold for the drop to cost nothing: a zone logged in again on a socket that spent its
    /// budget does not watch yet — its 1005, over the budget, still makes it watch, and its snapshot comes a moment later.
    /// </summary>
    [Fact]
    public async Task A_zone_that_does_not_watch_yet_gets_its_snapshot_although_its_socket_spent_the_subscription_budget()
    {
        await using var host = await HostAsync();
        await OpenTaiXiuRoundAsync(host);
        var narrator = host.Services.GetRequiredService<TaiXiuNarrator>();
        var player = await host.SignUpAsync("watcher13", "watchershow13");
        await using var mini = await MiniGameAsync(host, player, json: true);
        for (var i = 0; i < 3; i++)
        {
            await SubscribeAsync(mini);
        }

        await mini.SendAsync(Frame(2, "MiniGame"));
        Assert.Equal("""[2,true,0]""", (await mini.ReceiveAsync()).ToJsonString());
        Assert.Equal(0, narrator.Watching);
        await mini.SendAsync(LogIn("MiniGame", player.Tokens.Signature));
        Assert.Equal("""[1,true]""", (await mini.ReceiveAsync()).ToJsonString());

        await mini.SendAsync(Frame(6, "MiniGame", "taixiuPlugin", new JsonObject { ["cmd"] = 1005 }));

        Assert.Equal(1005, (await mini.ReceiveAsync())[1]!["cmd"]!.GetValue<long>());
        Assert.Equal(1, narrator.Watching);
    }

    /// <summary>
    /// Review P5.6 round 2, NC-7: in the host, the bet writer tells the narrator every bet it takes — where the batch's
    /// outcome is handed out, not in the socket's handler after its await (TaiXiuServiceCollectionExtensions).
    /// </summary>
    [Fact]
    public async Task The_hosts_bet_writer_tells_its_narrator_the_bets_it_takes()
    {
        await using var host = await HostAsync();

        var taken = host.Services.GetRequiredService<BetWriter>().Taken;

        Assert.NotNull(taken);
        Assert.Same(host.Services.GetRequiredService<TaiXiuNarrator>(), taken.Target);
        Assert.Equal(nameof(TaiXiuNarrator.BetTaken), taken.Method.Name);
    }

    /// <summary>
    /// Review P5.6, N-7: the budget of the session detail and the bet history was each socket's — 16 for a login. It is the
    /// player's: what one socket spent is spent for its other sockets, which are still answered — empty (V14).
    /// </summary>
    [Fact]
    public async Task The_query_budget_is_the_players_over_every_socket_it_holds_and_each_request_is_still_answered()
    {
        var budgetClock = new FakeTimeProvider();
        await using var host = await HostAsync(budgetClock: budgetClock);
        var round = await OpenTaiXiuRoundAsync(host);
        var tai = await host.SignUpAsync("history11", "historyshow11");
        var xiu = await host.SignUpAsync("history12", "historyshow12");
        await using var bettor = await MiniGameAsync(host, tai, json: false);
        await using var other = await MiniGameAsync(host, xiu, json: false);
        Assert.Equal(1000, (await RequestAsync(bettor, TaiXiuBet(round.Sid, TaiXiuClassicWire.Tai, 30_000)))[1]!["cmd"]!.GetValue<long>());
        Assert.Equal(1000, (await RequestAsync(other, TaiXiuBet(round.Sid, TaiXiuClassicWire.Xiu, 20_000)))[1]!["cmd"]!.GetValue<long>());
        await PlayOutAsync(host, round);

        // The player's whole budget on one socket, each request answered with the session.
        await using var first = await MiniGameAsync(host, tai, json: false);
        await using var second = await MiniGameAsync(host, tai, json: true);
        for (var i = 0; i < TaiXiuClassicCommands.Queries.Burst; i++)
        {
            Assert.True((await RequestAsync(first, SessionDetail(round.Sid)))[1]!["ended"]!.GetValue<bool>());
        }

        // Its other socket, the bet history this time: under a budget per socket every one of as many again would carry
        // the player's round. Each is over the player's budget — answered, and empty.
        for (var i = 0; i < TaiXiuClassicCommands.Queries.Burst; i++)
        {
            Assert.Equal("""[5,{"cmd":1009,"aid":1,"items":[]}]""", (await RequestAsync(second, BetHistory())).ToJsonString());
        }

        // A quarter second on the budgets' clock — the number written out — and the player has one request again, on
        // whichever socket.
        budgetClock.Advance(TimeSpan.FromMilliseconds(250));
        Assert.Single((await RequestAsync(second, BetHistory()))[1]!["items"]!.AsArray());
        Assert.Equal("""[5,{"cmd":1007,"ended":false}]""", (await RequestAsync(first, SessionDetail(round.Sid))).ToJsonString());
    }

    /// <summary>
    /// Review P5.6, N-2: 1007 served a round as soon as it had dice — while the client still shakes them: "Thống kê" then
    /// ">" showed the result some five seconds before the bowl opened. A round is served once it is SETTLED, which is when
    /// the client reveals it.
    /// </summary>
    [Theory]
    [MemberData(nameof(BothCodecs))]
    public async Task The_session_detail_of_a_round_closed_and_not_yet_settled_says_it_has_not_ended(bool json)
    {
        await using var host = await HostAsync();
        var round = await OpenTaiXiuRoundAsync(host);
        var player = await host.SignUpAsync("peeker01", "peekershow1");
        await using var mini = await MiniGameAsync(host, player, json);
        Assert.Equal(1000, (await RequestAsync(mini, TaiXiuBet(round.Sid, TaiXiuClassicWire.Tai, 30_000)))[1]!["cmd"]!.GetValue<long>());

        // Due in the database: the host's driver closes it at its next turn. The settlement comes RoundDriver.SettleDelay
        // after the close — by the host's clock, which stands until the test moves it, and by the database's.
        var world = new TaiXiuWorld(host.Db);
        await world.MakeDueAsync(round.Id, Ct);
        using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct))
        {
            timeout.CancelAfter(TimeSpan.FromSeconds(15));
            while (await world.Store.ReadRoundAsync(round.Id, timeout.Token) is not { Status: RoundStatus.Closed })
            {
                await Task.Delay(50, timeout.Token);
            }
        }

        Assert.Equal("""[5,{"cmd":1007,"ended":false}]""", (await RequestAsync(mini, SessionDetail(round.Sid))).ToJsonString());

        host.Clock.Advance(TimeSpan.FromMinutes(2));
        using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct))
        {
            timeout.CancelAfter(RoundDriver.SettleDelay + TimeSpan.FromSeconds(15));
            while (await world.Store.ReadRoundAsync(round.Id, timeout.Token) is not { Status: RoundStatus.Settled })
            {
                await Task.Delay(50, timeout.Token);
            }
        }

        var detail = (await RequestAsync(mini, SessionDetail(round.Sid)))[1]!;
        Assert.True(detail["ended"]!.GetValue<bool>());
        Assert.Equal(round.Sid, detail["sid"]!.GetValue<long>());
    }

    /// <summary>
    /// Review P5.6, N-8: a chat line kept its line breaks — one line of 49 of them blanked every player's chat box — and a
    /// NUL, which PostgreSQL refuses, was answered "busy" with an Error line per attempt. Such a line is dropped without a
    /// word, as a blank one is: the client's own input box cannot send it.
    /// </summary>
    [Theory]
    [MemberData(nameof(BothCodecs))]
    public async Task A_chat_line_the_clients_box_cannot_show_as_one_line_is_dropped_without_a_word(bool json)
    {
        await using var host = await HostAsync();
        await OpenTaiXiuRoundAsync(host);
        var writer = await host.SignUpAsync("chatter21", "chattershow21");
        var reader = await host.SignUpAsync("chatter22", "chattershow22");
        await using var mini = await MiniGameAsync(host, writer, json);
        await using var other = await MiniGameAsync(host, reader, json: false);
        await SubscribeAsync(other);

        // Line breaks; a NUL; a line of a byte-order mark alone, which the client trims to nothing. One per player's budget
        // of two at once: the reader writes the third.
        await mini.SendAsync(Chat("a\n\n\nb"));
        await mini.SendAsync(Chat("a" + (char)0 + "b"));
        await other.SendAsync(Chat(((char)0xFEFF).ToString()));

        // Nothing answers them: the next frame of each socket is the answer to its next request — no "busy", no line told.
        Assert.Equal("""[5,{"cmd":1007,"ended":false}]""", (await RequestAsync(mini, SessionDetail(0))).ToJsonString());
        Assert.Equal("""[5,{"cmd":1007,"ended":false}]""", (await RequestAsync(other, SessionDetail(0))).ToJsonString());
        Assert.Equal(0, await host.Db.ScalarAsync<long>("SELECT count(*) FROM game.chat_message"));
    }

    /// <summary>The host's driver drains with it: it hands its round over, or ends it, before the sockets close.</summary>
    [Fact]
    public async Task The_round_driver_is_one_of_the_hosts_drain_participants()
    {
        await using var host = await HostAsync();

        Assert.Contains(host.Services.GetServices<Platform.GameHost.Realtime.IDrainParticipant>(), participant => participant is RoundDriver);
    }

    /// <summary>
    /// A session detail holds EVERY bet of its round (P7c Q5, replacing E9's 2,000 newest): the client adds its rows up into
    /// each side's "Tổng đặt / Tổng hoàn" (TaiXiuSessionAnalyticsView.ts:316-331), so a round of 2,500 bets — more than the
    /// old bound — must come whole, its rows summing to what the round holds on each side, staked and refunded.
    /// </summary>
    [Fact]
    public async Task A_session_detail_holds_every_bet_of_its_round_so_the_clients_totals_are_the_rounds()
    {
        await using var host = await HostAsync();
        var round = await OpenTaiXiuRoundAsync(host);
        var world = new TaiXiuWorld(host.Db);
        // Six players on Tài, four on Xỉu: Tài is the heavier side, and balancing gives some of it back.
        var players = new List<(TestPlayer Player, Side Side)>();
        for (var i = 0; i < 10; i++)
        {
            players.Add((await world.PlayerAsync(10_000_000, Ct), i < 6 ? Side.Tai : Side.Xiu));
        }

        const int BetsEach = 250;
        for (var n = 0; n < BetsEach; n++)
        {
            var bets = players.Select(p => TaiXiuWorld.Bet(p.Player, p.Side, MinimumStake * (1 + (n % 5)))).ToArray();
            await world.Store.PostBetBatchAsync(TaiXiuWorld.Batch(round.Id, bets), Ct);
        }

        await PlayOutAsync(host, round);
        var asker = await host.SignUpAsync("detail01", "detailshow1");
        await using var mini = await MiniGameAsync(host, asker, json: false);

        var rows = (await RequestAsync(mini, SessionDetail(round.Sid)))[1]!["bs"]!.AsArray();

        Assert.Equal(players.Count * BetsEach, rows.Count);
        Assert.True(rows.Count > 2_000);
        foreach (var side in new[] { Side.Tai, Side.Xiu })
        {
            var mine = rows.Where(row => row!["eid"]!.GetValue<long>() == (int)side).ToList();
            Assert.Equal(
                await host.Db.ScalarAsync<long>($"SELECT stake FROM game.round_side WHERE round_id = {round.Id} AND side = {(int)side}"),
                mine.Sum(row => row!["b"]!.GetValue<long>()));
            Assert.Equal(
                await host.Db.ScalarAsync<long>($"SELECT coalesce(sum(refund), 0)::bigint FROM game.bet WHERE round_id = {round.Id} AND side = {(int)side}"),
                mine.Sum(row => row!["rf"]!.GetValue<long>()));
        }

        Assert.True(rows.Sum(row => row!["rf"]!.GetValue<long>()) > 0);
    }

    /// <summary>
    /// The game closed from the operator switch: the running round settles, then the watching zone is told maintenance once
    /// (the error toast the client already shows, cmd 1), and a fresh 1005 while closed is answered the same — no kick, for
    /// the window is a panel inside the lobby.
    /// </summary>
    [Fact]
    public async Task A_closed_game_tells_the_watching_zone_maintenance_and_answers_a_new_subscribe_the_same()
    {
        await using var host = await HostAsync();
        var round = await OpenTaiXiuRoundAsync(host);
        var player = await host.SignUpAsync("maint01", "maintshow1");
        await using var mini = await MiniGameAsync(host, player, json: false);
        await SubscribeAsync(mini);

        Assert.NotNull(await new GameSwitchStore(host.Db.App).SetAsync(TaiXiuClassicGame.GameId, open: false, "the tests", "closed for the tests", Ct));
        await PlayOutAsync(host, round);

        // The watching zone gets the maintenance notice once the settled round's result is out.
        JsonArray frame;
        do
        {
            frame = await mini.ReceiveAsync();
        }
        while (frame[1]!["cmd"]!.GetValue<long>() != 1);
        Assert.Equal(TaiXiuMessages.Maintenance, frame[1]!["mgs"]!.GetValue<string>());

        // A fresh 1005 while closed is answered the maintenance notice, not a snapshot.
        await mini.SendAsync(Frame(6, "MiniGame", "taixiuPlugin", new JsonObject { ["cmd"] = 1005 }));
        Assert.Equal(TaiXiuMessages.Maintenance, Message(await mini.ReceiveAsync()));
    }

    /// <summary>
    /// The round the host's own driver opened when it started (50 s of betting: the production setting), once the host's
    /// view reads it — bets are checked against what the host sees.
    /// </summary>
    private static async Task<RoundRecord> OpenTaiXiuRoundAsync(GameHostOverDatabase host)
    {
        var view = host.Services.GetRequiredService<TaiXiuRoundView>();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(15));
        while (true)
        {
            if (view.Current is { Status: RoundStatus.Open } round)
            {
                Assert.Equal(MinimumStake, round.Parameters.MinimumStake);
                return round;
            }

            await Task.Delay(20, timeout.Token);
        }
    }

    private static async Task<TestSocket> MiniGameAsync(GameHostOverDatabase host, SignedIn player, bool json)
    {
        var mini = await host.ConnectAsync(json ? "minigame-json" : "minigame", player.Tokens.WsToken, json);
        await mini.SendAsync(LogIn("MiniGame", player.Tokens.Signature));
        Assert.Equal("""[1,true]""", (await mini.ReceiveAsync()).ToJsonString());
        return mini;
    }

    /// <summary>
    /// Sends 1005 and returns the snapshot's body. It is the answer — or, when the host's narrator had no round to show yet,
    /// the push that follows its first read.
    /// </summary>
    private static async Task<JsonObject> SubscribeAsync(TestSocket mini)
    {
        await mini.SendAsync(Frame(6, "MiniGame", "taixiuPlugin", new JsonObject { ["cmd"] = 1005 }));
        var frame = await mini.ReceiveAsync();
        Assert.Equal(1005, frame[1]!["cmd"]!.GetValue<long>());
        return (JsonObject)frame[1]!;
    }

    /// <summary>
    /// Plays <paramref name="round"/> out under the host's own driver: due in the database (its times moved back) and in the
    /// host's clock, which the driver steps on — closed, then settled. Returns it as settled. The settlement comes
    /// <see cref="RoundDriver.SettleDelay"/> after the close on the DATABASE's clock, whatever the host's says: that long
    /// is waited, with patience for the rest.
    /// </summary>
    private static async Task<RoundRecord> PlayOutAsync(GameHostOverDatabase host, RoundRecord round)
    {
        var world = new TaiXiuWorld(host.Db);
        await world.MakeDueAsync(round.Id, Ct);
        host.Clock.Advance(TimeSpan.FromMinutes(2));
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        timeout.CancelAfter(RoundDriver.SettleDelay + TimeSpan.FromSeconds(15));
        while (true)
        {
            if (await world.Store.ReadRoundAsync(round.Id, timeout.Token) is { Status: RoundStatus.Settled } settled)
            {
                return settled;
            }

            await Task.Delay(50, timeout.Token);
        }
    }

    /// <summary>Sends a request and returns the next frame: its answer, on a zone that does not watch the game.</summary>
    private static async Task<JsonArray> RequestAsync(TestSocket socket, JsonArray request)
    {
        await socket.SendAsync(request);
        return await socket.ReceiveAsync();
    }

    private static JsonArray SessionDetail(long sid, int asset = 1) =>
        Frame(6, "MiniGame", "taixiuPlugin", new JsonObject { ["cmd"] = 1007, ["sid"] = sid, ["aid"] = asset });

    private static JsonArray BetHistory(int asset = 1) =>
        Frame(6, "MiniGame", "taixiuPlugin", new JsonObject { ["cmd"] = 1009, ["L"] = 500, ["S"] = 0, ["aid"] = asset });

    private static JsonArray Chat(string line) =>
        Frame(6, "MiniGame", "taixiuPlugin", new JsonObject { ["cmd"] = 1011, ["mgs"] = line });

    private static JsonArray TaiXiuBet(long sid, int eid, long amount) =>
        Frame(6, "MiniGame", "taixiuPlugin", new JsonObject { ["cmd"] = 1000, ["b"] = amount, ["aid"] = 1, ["sid"] = sid, ["eid"] = eid });

    private static async Task<string> RefusalAsync(TestSocket socket, JsonArray bet)
    {
        await socket.SendAsync(bet);
        return Message(await socket.ReceiveAsync());
    }

    /// <summary>The text of a [5,{cmd:1,mgs}] error frame.</summary>
    private static string Message(JsonArray frame)
    {
        Assert.Equal(1, frame[1]!["cmd"]!.GetValue<long>());
        return frame[1]!["mgs"]!.GetValue<string>();
    }
}
