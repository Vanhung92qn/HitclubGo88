using System.Globalization;
using System.Text.Json.Nodes;
using Games.BauCua;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Platform.Core.Identity;
using Platform.Core.Ledger;
using Platform.Core.Time;
using Platform.GameHost.Games.BauCua;
using Platform.GameHost.Games.BauCua.LocThu;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.BauCua;
using Platform.Protocol.BauCua;
using Platform.Protocol.BauCua.LocThu;

namespace Platform.GameHost.Tests;

/// <summary>
/// Bầu Cua Lộc Thú end to end on the Dual socket (docs/HOP-DONG-DUAL.md, docs/HOP-DONG-BAU-CUA.md): the real game host — its
/// gateway, driver, narrator and bet writer — a real database and ledger, real frames. Rounds run on a short schedule of
/// their own (the game's is 35 s), paced by the database's clock: the host's clock is moved ahead so its driver never waits
/// on it, and the database refuses every transition before its time.
/// </summary>
public sealed partial class SocketGatewayTests
{
    private static readonly BauCuaOptions QuickRounds = new(
        BauCuaLocThuOptions.Production.GameId,
        new RoundSchedule(
            start: TimeSpan.FromMilliseconds(500),
            betting: TimeSpan.FromSeconds(4),
            locked: TimeSpan.FromMilliseconds(500),
            reveal: TimeSpan.FromMilliseconds(1_500),
            finish: TimeSpan.FromMilliseconds(500)),
        MinimumStake: 1_000,
        GateLimits.Default,
        Reels: ReelLayout.Two);

    [Theory]
    [MemberData(nameof(BothCodecs))]
    public async Task A_round_is_played_on_the_dual_socket_from_its_start_to_its_payment(bool json)
    {
        await using var host = await BauCuaHostAsync();
        var player = await host.SignUpAsync("baucua001", "baucuashow1");
        await using var dual = await DualAsync(host, player, json);
        await JoinAsync(dual);

        var round = await NextRoundAsync(host, dual);
        await dual.SendAsync(SelfBet(gate: 0, amount: 10_000));
        var taken = await ReceiveUntilAsync(dual, BauCuaLocThuWire.SelfBet);
        Assert.Equal($$"""{"cmd":900,"eid":0,"b":10000,"m":{{Grant - 10_000}},"teb":0,"gid":16}""", taken.ToJsonString());

        // The bets told within a second: every gate's total, and the seated bettor's chip.
        var told = await ReceiveUntilAsync(dual, BauCuaLocThuWire.OthersBet);
        Assert.Equal("""[{"eid":0,"v":10000},{"eid":1,"v":0},{"eid":2,"v":0},{"eid":3,"v":0},{"eid":4,"v":0},{"eid":5,"v":0}]""", told["ets"]!.ToJsonString());
        Assert.Equal(
            $$"""[{"uid":"{{player.PlayerId}}","dn":"baucuashow1","m":{{Grant - 10_000}},"b":[{"eid":0,"v":10000}]}]""",
            told["ps"]!.ToJsonString());

        // The result at the reveal: the dice the round was opened with, and the slot machine's two reels of the round.
        var dice = await DiceOfAsync(host, round.Id);
        var finished = await ReceiveUntilAsync(dual, BauCuaLocThuWire.FinishGame);
        var faces = $$"""{"d1":{{(int)dice.First}},"d2":{{(int)dice.Second}},"d3":{{(int)dice.Third}}}""";
        var reels = await ReelsOfAsync(host, round.Id);
        Assert.Equal($$"""{"cmd":907,"rt":{{faces}},"dice":{"d1":{{(int)reels.First}},"d2":{{(int)reels.Second}}},"gid":16}""", finished.ToJsonString());

        // The payment once settled: the gold the ledger holds after it, and what the round gave back.
        var returned = 10_000L * Paytable.ReturnMultiple(Animal.Deer, dice);
        var paid = await ReceiveUntilAsync(dual, BauCuaLocThuWire.PayMoney);
        var gold = await host.Db.Ledger.FindBalanceAsync(AccountKind.PlayerMain, player.PlayerId, Ct);
        Assert.Equal(Grant - 10_000 + returned, gold);
        Assert.Equal($$"""[{"dn":"baucuashow1","m":{{gold}},"wm":{{returned}}}]""", paid["ps"]!.ToJsonString());
        // Every gate that won — the dice's animals — and the player's chips flown back from its own (Deer) when it won.
        var winning = Gates.Winning(dice).Select(gate => gate == 0 ? $$"""{"eid":0,"wns":["{{player.PlayerId}}"]}""" : $$"""{"eid":{{gate}},"wns":[]}""");
        Assert.Equal($"[{string.Join(',', winning)}]", paid["ew"]!.ToJsonString());
    }

    [Fact]
    public async Task A_socket_joining_again_is_given_only_the_results_it_was_not_given_and_a_new_socket_all_of_them()
    {
        await using var host = await BauCuaHostAsync();
        var player = await host.SignUpAsync("baucua002", "baucuashow2");
        await using var dual = await DualAsync(host, player, json: true);
        await JoinAsync(dual);
        var round = await NextRoundAsync(host, dual);
        await ReceiveUntilAsync(dual, BauCuaLocThuWire.FinishGame);
        var dice = await DiceOfAsync(host, round.Id);
        var shown = $"{(int)dice.First},{(int)dice.Second},{(int)dice.Third}";

        // The same socket: the client appends every result it is given to its soi cầu and never clears it. Its slot machine
        // stops on the reels of the round last shown.
        var again = await JoinAsync(dual);
        Assert.Equal("[]", again["gr"]!.ToJsonString());
        var reels = await ReelsOfAsync(host, round.Id);
        Assert.Equal($"[{(int)reels.First},{(int)reels.Second}]", again["dices"]!.ToJsonString());

        // Another socket of the player — another page: everything.
        await using var other = await DualAsync(host, player, json: true);
        var first = await JoinAsync(other);
        Assert.Equal(shown, first["gr"]!.AsArray()[^1]!.GetValue<string>());
    }

    [Fact]
    public async Task A_watcher_who_did_not_bet_is_shown_the_bettors_chips_and_payment_and_none_of_its_own()
    {
        await using var host = await BauCuaHostAsync();
        var bettor = await host.SignUpAsync("baucua003", "baucuashow3");
        var watcher = await host.SignUpAsync("baucua004", "baucuashow4");
        await using var betting = await DualAsync(host, bettor, json: true);
        await using var watching = await DualAsync(host, watcher, json: false);
        await JoinAsync(betting);
        await JoinAsync(watching);

        await NextRoundAsync(host, betting);
        // The watcher's own stream to the same start: what its join was answered with (a 901 of totals alone, when it joined
        // during betting) is behind it.
        await ReceiveUntilAsync(watching, BauCuaLocThuWire.StartGame);
        await betting.SendAsync(SelfBet(gate: 3, amount: 25_000));
        await ReceiveUntilAsync(betting, BauCuaLocThuWire.SelfBet);

        var told = await ReceiveUntilAsync(watching, BauCuaLocThuWire.OthersBet);
        Assert.Contains($$"""{"uid":"{{bettor.PlayerId}}","dn":"baucuashow3","m":{{Grant - 25_000}},"b":[{"eid":3,"v":25000}]}""", told["ps"]!.ToJsonString(), StringComparison.Ordinal);
        var paid = await ReceiveUntilAsync(watching, BauCuaLocThuWire.PayMoney);
        Assert.Contains("baucuashow3", paid["ps"]!.ToJsonString(), StringComparison.Ordinal);
        Assert.DoesNotContain("baucuashow4", paid["ps"]!.ToJsonString(), StringComparison.Ordinal);
        Assert.Equal(Grant, await host.Db.Ledger.FindBalanceAsync(AccountKind.PlayerMain, watcher.PlayerId, Ct));
    }

    [Fact]
    public async Task Each_refused_bau_cua_bet_is_answered_with_its_reason_and_moves_nothing()
    {
        await using var host = await BauCuaHostAsync();
        var player = await host.SignUpAsync("baucua005", "baucuashow5");
        await using var dual = await DualAsync(host, player, json: true);
        await JoinAsync(dual);
        await NextRoundAsync(host, dual);

        Assert.Equal("Số dư không đủ.", await BauCuaRefusalAsync(dual, SelfBet(gate: 1, amount: Grant + 1)));
        Assert.Equal("Mức cược tối thiểu là 1.000.", await BauCuaRefusalAsync(dual, SelfBet(gate: 1, amount: 999)));
        Assert.Equal("Mức cược tối đa mỗi cửa là 100.000.000.", await BauCuaRefusalAsync(dual, SelfBet(gate: 1, amount: 100_000_001)));
        Assert.Equal("Cược không hợp lệ", await BauCuaRefusalAsync(dual, SelfBet(gate: 6, amount: 1_000)));
        Assert.Equal("Cược không hợp lệ", await BauCuaRefusalAsync(dual, SelfBet(gate: 1, amount: 0)));
        Assert.Equal("Cược không hợp lệ", await BauCuaRefusalAsync(dual, BetMulti((2, 1_000), (2, 1_000))));

        Assert.Equal(Grant, await host.Db.Ledger.FindBalanceAsync(AccountKind.PlayerMain, player.PlayerId, Ct));
        Assert.Equal(0, await host.Db.ScalarAsync<long>("SELECT count(*) FROM game.baucua_bet"));
    }

    [Fact]
    public async Task A_rebet_is_taken_whole_then_shown_in_the_history_and_the_side_requests_are_answered()
    {
        await using var host = await BauCuaHostAsync();
        var player = await host.SignUpAsync("baucua006", "baucuashow6");
        await using var dual = await DualAsync(host, player, json: true);
        await JoinAsync(dual);
        var round = await NextRoundAsync(host, dual);

        await dual.SendAsync(BetMulti((0, 20_000), (4, 10_000)));
        var taken = await ReceiveUntilAsync(dual, 1953);
        Assert.Equal($$"""{"cmd":1953,"m":{{Grant - 30_000}},"bs":[{"eid":0,"b":20000},{"eid":4,"b":10000}],"gid":16}""", taken.ToJsonString());
        await ReceiveUntilAsync(dual, BauCuaLocThuWire.PayMoney);

        var dice = await DiceOfAsync(host, round.Id);
        var net = (20_000L * Paytable.ReturnMultiple(Animal.Deer, dice)) + (10_000L * Paytable.ReturnMultiple(Animal.Crab, dice)) - 30_000;
        await dual.SendAsync(Frame(6, "ShakeDisk", "BauCuaPlugin", new JsonObject { ["cmd"] = 1954, ["limit"] = 6, ["skip"] = 0 }));
        var history = await ReceiveUntilAsync(dual, 1954);
        Assert.Equal(1, history["count"]!.GetValue<long>());
        var item = history["items"]!.AsArray().Single()!;
        Assert.Equal("""[{"eid":0,"v":20000},{"eid":4,"v":10000}]""", item["bs"]!.ToJsonString());
        Assert.Equal(net, item["wm"]!.GetValue<long>());
        Assert.Equal($"{(int)dice.First},{(int)dice.Second},{(int)dice.Third}", item["rs"]!.GetValue<string>());

        await dual.SendAsync(Frame(6, "ShakeDisk", "BauCuaPlugin", new JsonObject { ["cmd"] = 1960, ["t"] = "BET" }));
        var top = await ReceiveUntilAsync(dual, 1960);
        Assert.Equal(net > 0 ? 1 : 0, top["d"]!.AsArray().Count);
        await dual.SendAsync(Frame(6, "ShakeDisk", "BauCuaPlugin", new JsonObject { ["cmd"] = 1963, ["limit"] = 5, ["skip"] = 0 }));
        Assert.Equal("""{"cmd":1963,"items":[],"count":0,"gid":16}""", (await ReceiveUntilAsync(dual, 1963)).ToJsonString());
    }

    [Fact]
    public async Task A_chat_line_is_told_to_every_socket_at_the_table_its_writers_too_and_none_it_cannot_show_or_from_outside_it()
    {
        await using var host = await BauCuaHostAsync();
        var writer = await host.SignUpAsync("baucua007", "baucuashow7");
        var reader = await host.SignUpAsync("baucua008", "baucuashow8");
        var outsider = await host.SignUpAsync("baucua009", "baucuashow9");
        await using var writing = await DualAsync(host, writer, json: true);
        await using var reading = await DualAsync(host, reader, json: false);
        await using var outside = await DualAsync(host, outsider, json: true);
        await JoinAsync(writing);
        await JoinAsync(reading);

        // Its blanks trimmed, to both — the client shows its own line only when it comes back.
        await writing.SendAsync(BauCuaChat("  chào cả nhà  "));
        foreach (var socket in new[] { writing, reading })
        {
            var told = await ReceiveUntilAsync(socket, 102);
            Assert.Equal(writer.PlayerId.ToString(CultureInfo.InvariantCulture), told["uid"]!.GetValue<string>());
            Assert.Equal("chào cả nhà", told["mgs"]!.GetValue<string>());
            Assert.Equal(16, told["gid"]!.GetValue<long>());
        }

        // Dropped without a word: a line the box would show as nothing, one longer than the box, one from a socket that
        // never joined the table. The next line told is the one after them.
        await writing.SendAsync(BauCuaChat("\u200B"));
        await writing.SendAsync(BauCuaChat(new string('a', BauCuaLocThuChatCommand.MaxLength + 1)));
        await outside.SendAsync(BauCuaChat("from outside"));
        await reading.SendAsync(BauCuaChat("e_3"));
        foreach (var socket in new[] { writing, reading })
        {
            var told = await ReceiveUntilAsync(socket, 102);
            Assert.Equal(reader.PlayerId.ToString(CultureInfo.InvariantCulture), told["uid"]!.GetValue<string>());
            Assert.Equal("e_3", told["mgs"]!.GetValue<string>());
        }
    }

    /// <summary>
    /// The virtual table on (docs/THIET-KE-BAU-CUA.md §4.11; docs/THIET-KE-BOT-CHUNG.md §3.1): the guests — the crowd's names the
    /// bot layer gives game 16, with money of the table's own — are listed at the table, their chips fly beside the player's
    /// and the round pays them by its own dice; the database holds the player's rows alone: no bet, no position, no ledger
    /// entry of a guest (server-b6's condition: zero guest rows).
    /// </summary>
    [Fact]
    public async Task The_virtual_table_shows_its_guests_and_the_database_holds_only_the_players_own()
    {
        await using var host = await BauCuaHostAsync(virtualTable: true, crowd: SmallCrowd);
        // Before the host starts: the crowd's names are read at the first round it narrates.
        var bots = await CrowdNamesAsync(host, "bcguest", SmallCrowdNames);

        var botGold = new Dictionary<long, long?>();
        foreach (var bot in bots)
        {
            botGold[bot] = await host.Db.Ledger.FindBalanceAsync(AccountKind.PlayerMain, bot, Ct);
        }

        var player = await host.SignUpAsync("baucua010", "baucuashow10");
        await using var dual = await DualAsync(host, player, json: true);
        var guestIds = bots.Select(bot => bot.ToString(CultureInfo.InvariantCulture)).ToHashSet();

        // The table lists every one at it — the player and the guests —, no count of others hidden (ruc 0).
        var table = await JoinAsync(dual);
        var listed = table["ps"]!.AsArray().Select(entry => entry!["uid"]!.GetValue<string>()).ToList();
        Assert.Contains(player.PlayerId.ToString(CultureInfo.InvariantCulture), listed);
        Assert.Contains(listed, guestIds.Contains);
        Assert.Equal(0, table["ruc"]!.GetValue<long>());

        // A round: the guests' chips fly beside the player's, and the gates' totals hold both.
        var round = await NextRoundAsync(host, dual);
        await dual.SendAsync(SelfBet(gate: 0, amount: 10_000));
        var guestChips = 0;
        long told = 0;
        while (true)
        {
            var frame = await dual.ReceiveAsync();
            var body = frame.Count > 1 ? frame[1] as JsonObject : null;
            var cmd = body?["cmd"]?.GetValue<long>();
            if (cmd == BauCuaLocThuWire.OthersBet)
            {
                guestChips += body!["ps"]!.AsArray().Count(entry => guestIds.Contains(entry!["uid"]!.GetValue<string>()));
                told = body["ets"]!.AsArray().Sum(entry => entry!["v"]!.GetValue<long>());
            }
            else if (cmd == BauCuaLocThuWire.FinishGame)
            {
                break;
            }
        }

        Assert.True(guestChips > 0, "no guest's chips flew");
        Assert.True(told > 10_000, $"the gates hold {told}: the player's 10,000 alone");

        // Paid: the player its real gold, by the ledger.
        var paid = await ReceiveUntilAsync(dual, BauCuaLocThuWire.PayMoney);
        var gold = await host.Db.Ledger.FindBalanceAsync(AccountKind.PlayerMain, player.PlayerId, Ct);
        Assert.Contains($$"""{"dn":"baucuashow10","m":{{gold}},""", paid["ps"]!.ToJsonString(), StringComparison.Ordinal);

        // The database: the player's rows alone.
        var botList = string.Join(',', bots);
        Assert.Equal(0, await host.Db.ScalarAsync<long>($"SELECT count(*) FROM game.baucua_bet WHERE player_id IN ({botList})"));
        Assert.Equal(0, await host.Db.ScalarAsync<long>($"SELECT count(*) FROM game.baucua_round_player WHERE player_id IN ({botList})"));
        Assert.Equal(1, await host.Db.ScalarAsync<long>($"SELECT count(*) FROM game.baucua_round_player WHERE round_id = {round.Id}"));
        foreach (var bot in bots)
        {
            Assert.Equal(botGold[bot], await host.Db.Ledger.FindBalanceAsync(AccountKind.PlayerMain, bot, Ct));
        }
    }

    /// <summary>
    /// The guests talk (owner, 2026-10-15: bot chat, sparse): the narrator hands the chatter the guests' chips of each
    /// OTHERS_BET and tells what it says as a line of the table — under the guest's own id, to the player watching. The chatter
    /// here takes every chance its draws give (its pace is its own tests'), so a guest's first chips bring a call at once.
    /// </summary>
    [Fact]
    public async Task A_guest_of_the_virtual_table_talks_to_the_player_at_the_table_under_its_own_id()
    {
        await using var host = await BauCuaHostAsync(virtualTable: true, botChat: true, crowd: SmallCrowd);
        // Before the host starts: the crowd's names are read at the first round it narrates.
        var guestIds = (await CrowdNamesAsync(host, "bctalk", SmallCrowdNames)).Select(id => id.ToString(CultureInfo.InvariantCulture)).ToHashSet();

        var player = await host.SignUpAsync("baucua012", "baucuashow12");
        await using var dual = await DualAsync(host, player, json: true);
        await JoinAsync(dual);

        // The player says nothing: a line is a guest's, a moment after its first chips — in whichever round is on. (Not the
        // next round's: the table's first lines spend the burst its ceiling allows, and the next come minutes later.)
        var line = await ReceiveUntilAsync(dual, 102);
        Assert.Contains(line["uid"]!.GetValue<string>(), guestIds);
        Assert.False(string.IsNullOrWhiteSpace(line["mgs"]!.GetValue<string>()));
        Assert.Equal(16, line["gid"]!.GetValue<long>());
    }

    /// <summary>
    /// The virtual top's switch (docs/THIET-KE-BAU-CUA.md §4.11; the owner's rule as Sicbo's d2e0c04): on, the day's top shows
    /// the crowd's racers — the names the bot layer gives game 16's top for the day — beside the real winners; off — the
    /// virtual table still on —, the real winners alone. The racers' amounts follow the day's audience: in the business day's
    /// first minutes they have nothing to show yet. One name and a top of one: it races every day.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task The_virtual_top_shows_the_crowds_racers_only_with_its_own_switch_on(bool virtualTop)
    {
        var oneRacer = new Dictionary<string, string> { ["Crowd:Reserve"] = "1", ["Crowd:Uses:16:Racers:Size"] = "1" };
        await using var host = await BauCuaHostAsync(virtualTable: true, virtualTop: virtualTop, crowd: oneRacer);
        await CrowdNamesAsync(host, "bccrowd", 1);

        var player = await host.SignUpAsync("baucua011", "baucuashow11");
        await using var dual = await DualAsync(host, player, json: true);
        await JoinAsync(dual);
        await dual.SendAsync(Frame(6, "ShakeDisk", "BauCuaPlugin", new JsonObject { ["cmd"] = 1960, ["t"] = "BET" }));
        var top = (await ReceiveUntilAsync(dual, 1960))["d"]!.ToJsonString();

        if (!virtualTop)
        {
            Assert.DoesNotContain("bccrowdshow01", top, StringComparison.Ordinal);
            return;
        }

        // On: the racers show once the day has some audience behind it. The host's own clock (the top asks it, and it runs
        // ahead of the wall's); in the day's first minutes a racer may or may not have a thousand to show — nothing to check.
        var calendar = host.Services.GetRequiredService<BusinessCalendar>();
        var now = host.Clock.GetUtcNow();
        var day = calendar.BusinessDayOf(now);
        if (BauCuaLocThuVirtualTop.DayShare(calendar.StartOf(day), calendar.StartOf(day.AddDays(1)), now, calendar.TimeZone) > 0.01)
        {
            Assert.Contains("bccrowdshow01", top, StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// A host of a fresh database with Bầu Cua's switch open and its quick rounds — the switch set before the host starts, so
    /// its driver opens the first round at once — and its clock moved ahead: the database paces the rounds.
    /// </summary>
    /// <param name="virtualTable">Bầu Cua's virtual table on: off by default.</param>
    /// <param name="virtualTop">The virtual top on, with the table: off by default.</param>
    /// <param name="botChat">The guests' chat on, with the table, taking every chance its draws give: off by default.</param>
    /// <param name="crowd">How the bot layer splits the crowd's names (Crowd:*): none by default.</param>
    private async Task<GameHostOverDatabase> BauCuaHostAsync(
        bool virtualTable = false, bool virtualTop = false, bool botChat = false, IReadOnlyDictionary<string, string>? crowd = null)
    {
        Dictionary<string, string>? settings = virtualTable
            ? new Dictionary<string, string>
            {
                [BauCuaBotOptions.EnabledKey] = "true",
                [BauCuaBotOptions.VirtualTopEnabledKey] = virtualTop ? "true" : "false",
                [BauCuaBotOptions.ChatEnabledKey] = botChat ? "true" : "false",
            }
            : null;
        foreach (var (key, value) in crowd ?? new Dictionary<string, string>())
        {
            settings ??= [];
            settings[key] = value;
        }

        var host = await HostAsync(settings: settings, services: services =>
        {
            // In place of the host's own, under its key (the last registration is the one resolved).
            services.AddKeyedSingleton(BauCuaLocThuOptions.GameId, QuickRounds);
            if (botChat)
            {
                // In place of the host's own, under its key (the last registration is the one resolved).
                services.AddKeyedSingleton(BauCuaLocThuOptions.GameId, (provider, _) => new BauCuaBotChatter(
                    provider.GetRequiredKeyedService<BauCuaBotOptions>(BauCuaLocThuOptions.GameId),
                    BauCuaLocThuOptions.ChatVoice,
                    provider.GetRequiredService<TimeProvider>(),
                    provider.GetRequiredService<ILogger<BauCuaBotChatter>>(),
                    new EveryChance()));
            }
        });
        Assert.NotNull(await new GameSwitchStore(host.Db.App).SetAsync(BauCuaLocThuOptions.Production.GameId, open: true, "the tests", "open for the tests", Ct));
        host.Clock.Advance(TimeSpan.FromMinutes(2));
        return host;
    }

    /// <summary>The crowd's names these tests give game 16: as many as the reserve, so a few sit and a few stand at any hour.</summary>
    private const int SmallCrowdNames = 40;

    /// <summary>
    /// Game 16's seats and guests over <see cref="SmallCrowdNames"/> names (docs/THIET-KE-BOT-CHUNG.md §2.1): ~6 for the seats,
    /// ~12 × the hour's fullness standing, each for a whole stint.
    /// </summary>
    private static readonly IReadOnlyDictionary<string, string> SmallCrowd = new Dictionary<string, string>
    {
        ["Crowd:Reserve"] = SmallCrowdNames.ToString(CultureInfo.InvariantCulture),
        ["Crowd:Uses:16:Seats:Size"] = "6",
        ["Crowd:Uses:16:Seats:StayMinutes"] = "20",
        ["Crowd:Uses:16:Guests:Size"] = "12",
        ["Crowd:Uses:16:Guests:StayMinutes"] = "20",
    };

    /// <summary>
    /// <paramref name="count"/> of the crowd's names (kind 3), made as production's are not — players signed up, then made the
    /// crowd's — named "{prefix}show01" on: their ids.
    /// </summary>
    private static async Task<List<long>> CrowdNamesAsync(GameHostOverDatabase host, string prefix, int count)
    {
        var ids = new List<long>(count);
        for (var i = 1; i <= count; i++)
        {
            ids.Add((await host.SignUpAsync($"{prefix}{i:00}", $"{prefix}show{i:00}")).PlayerId);
        }

        await using var kind = host.Db.Admin.CreateCommand($"UPDATE identity.player SET kind = 3 WHERE id IN ({string.Join(',', ids)})");
        await kind.ExecuteNonQueryAsync(Ct);
        return ids;
    }

    private static async Task<TestSocket> DualAsync(GameHostOverDatabase host, SignedIn player, bool json)
    {
        var dual = await host.ConnectAsync("dual", player.Tokens.WsToken, json);
        await dual.SendAsync(Frame(1, "ShakeDisk", "", "", new JsonObject
        {
            ["info"] = """{"username":"x"}""",
            ["signature"] = player.Tokens.Signature,
            ["pid"] = 4,
            ["subi"] = true,
            ["slom"] = false,
        }));
        Assert.Equal("""[1,true]""", (await dual.ReceiveAsync()).ToJsonString());
        return dual;
    }

    /// <summary>1950: answered 1950, then the table (202) — returned.</summary>
    private static async Task<JsonObject> JoinAsync(TestSocket dual)
    {
        await dual.SendAsync(Frame(6, "ShakeDisk", "BauCuaPlugin", new JsonObject { ["cmd"] = 1950 }));
        Assert.Equal("""[5,{"cmd":1950,"gid":16}]""", (await dual.ReceiveAsync()).ToJsonString());
        return await ReceiveUntilAsync(dual, 202);
    }

    /// <summary>The next round's START_GAME on <paramref name="dual"/>, then its betting begun: the round, as the host reads it.</summary>
    private static async Task<BauCuaRoundRecord> NextRoundAsync(GameHostOverDatabase host, TestSocket dual)
    {
        await ReceiveUntilAsync(dual, BauCuaLocThuWire.StartGame);
        var view = host.Services.GetRequiredKeyedService<BauCuaRoundView>(BauCuaLocThuOptions.GameId);
        var round = view.Current ?? throw new InvalidOperationException("The host shows no round.");
        while (view.DatabaseNow is not { } now || now < round.Times.Betting)
        {
            await Task.Delay(50, Ct);
        }

        return round;
    }

    /// <summary>The body of the next frame of command <paramref name="cmd"/>, the frames before it passed over.</summary>
    private static async Task<JsonObject> ReceiveUntilAsync(TestSocket socket, long cmd)
    {
        for (var frames = 0; frames < 64; frames++)
        {
            var frame = await socket.ReceiveAsync();
            if (frame.Count > 1 && frame[1] is JsonObject body && body["cmd"]?.GetValue<long>() == cmd)
            {
                return body;
            }
        }

        throw new InvalidOperationException($"No frame of cmd {cmd} among the next 64.");
    }

    // The slot reels the round was drawn with (V032): what its reveal and the tables after it show.
    private static async Task<BauCuaReels> ReelsOfAsync(GameHostOverDatabase host, long roundId) =>
        (await host.Services.GetRequiredKeyedService<IBauCuaRoundStore>(BauCuaLocThuOptions.GameId).ReadRoundAsync(roundId, Ct))!.Reels
        ?? throw new InvalidOperationException($"Round {roundId} has no reels.");

    private static async Task<Dice> DiceOfAsync(GameHostOverDatabase host, long roundId) =>
        (await host.Services.GetRequiredKeyedService<IBauCuaRoundStore>(BauCuaLocThuOptions.GameId).ReadRoundAsync(roundId, Ct))!.Dice;

    private static JsonArray SelfBet(int gate, long amount) =>
        Frame(6, "ShakeDisk", "BauCuaPlugin", new JsonObject { ["cmd"] = 900, ["eid"] = gate, ["v"] = amount });

    private static JsonArray BauCuaChat(string line) =>
        Frame(6, "ShakeDisk", "BauCuaPlugin", new JsonObject { ["cmd"] = 102, ["mgs"] = line });

    private static JsonArray BetMulti(params (int Gate, long Amount)[] stakes)
    {
        var list = new JsonArray();
        foreach (var (gate, amount) in stakes)
        {
            list.Add(new JsonObject { ["eid"] = gate, ["b"] = amount });
        }

        return Frame(6, "ShakeDisk", "BauCuaPlugin", new JsonObject { ["cmd"] = 1953, ["bs"] = list });
    }

    private static async Task<string> BauCuaRefusalAsync(TestSocket socket, JsonArray bet)
    {
        await socket.SendAsync(bet);
        var refusal = await ReceiveUntilAsync(socket, 1);
        Assert.Equal(16, refusal["gid"]!.GetValue<long>());
        return refusal["mgs"]!.GetValue<string>();
    }

    /// <summary>Draws that are always the least: every chance taken, every choice the first, every delay the shortest.</summary>
    private sealed class EveryChance : Random
    {
        protected override double Sample() => 0;
    }
}
