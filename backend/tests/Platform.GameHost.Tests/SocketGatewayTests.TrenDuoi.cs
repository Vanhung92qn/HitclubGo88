using System.Text.Json.Nodes;
using Games.TrenDuoi;
using Microsoft.Extensions.DependencyInjection;
using Platform.Core.Identity;
using Platform.Core.Ledger;
using Platform.GameHost.Games.TrenDuoi;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.TrenDuoi;
using Platform.Protocol.TrenDuoi;

namespace Platform.GameHost.Tests;

/// <summary>
/// Trên Dưới end to end: the real game host pipeline, a real database, the socket spoken as the client speaks it — every frame
/// in BOTH of the client's codecs, spelled out as the client reads it (docs/HOP-DONG-TREN-DUOI.md §5). The cards are scripted;
/// the host's clock is the test's, so the sweep and the narrator turn when the test says.
/// </summary>
public sealed partial class SocketGatewayTests
{
    private const int NineOfSpades = 32;
    private const int TenOfSpades = 36;
    private const int EightOfSpades = 28;
    private const int KingOfSpades = 48;
    private const int AceOfSpades = 0;
    private const int AceOfHearts = 3;
    private const int AceOfClubs = 1;

    private const string Jars = """[{"J":20000,"aid":1,"b":1000},{"J":200000,"aid":1,"b":10000},{"J":1000000,"aid":1,"b":50000},{"J":2000000,"aid":1,"b":100000},{"J":10000000,"aid":1,"b":500000}]""";

    private static JsonArray TrenDuoiFrame(long cmd, Action<JsonObject>? fill = null)
    {
        var body = new JsonObject { ["cmd"] = cmd };
        fill?.Invoke(body);
        return Frame(6, "MiniGame", "updownPlugin", body);
    }

    private static JsonArray Start(long stake) => TrenDuoiFrame(1501, body =>
    {
        body["aid"] = 1;
        body["b"] = stake;
    });

    private static JsonArray GuessFrame(long sid, int udr, long stake = 1_000) => TrenDuoiFrame(1502, body =>
    {
        body["aid"] = 1;
        body["b"] = stake;
        body["sid"] = sid;
        body["udr"] = udr;
    });

    private static JsonArray StopFrame(long sid) => TrenDuoiFrame(1503, body => body["sid"] = sid);

    private async Task<(GameHostOverDatabase Host, ScriptedCards Cards)> TrenDuoiHostAsync(TrenDuoiOptions? options = null, bool open = true, TimeSpan? jarTurn = null)
    {
        var cards = new ScriptedCards();
        var host = await HostAsync(services: services =>
        {
            services.AddSingleton<IRandomSource>(cards);
            services.AddSingleton(options ?? new TrenDuoiOptions { Quiet = TimeSpan.Zero });
            // No 1504 between the frames a test spells out, unless it is the one looking at them.
            services.AddSingleton(new TrenDuoiTimings { JarTurn = jarTurn ?? TimeSpan.FromHours(1) });
        });
        if (open)
        {
            Assert.NotNull(await new GameSwitchStore(host.Db.App).SetAsync(TrenDuoiOptions.GameId, open: true, "the tests", "open for the tests", Ct));
        }

        return (host, cards);
    }

    private static async Task<TestSocket> MiniAsync(GameHostOverDatabase host, SignedIn player, bool json)
    {
        var mini = await host.ConnectAsync(json ? "minigame-json" : "minigame", player.Tokens.WsToken, json);
        await mini.SendAsync(LogIn("MiniGame", player.Tokens.Signature));
        Assert.Equal("""[1,true]""", (await mini.ReceiveAsync()).ToJsonString());
        return mini;
    }

    private static long SessionOf(JsonArray frame) => frame[1]!["sid"]!.GetValue<long>();

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_session_from_the_first_frame_to_the_stop_every_name_as_the_client_reads_it(bool json)
    {
        var (host, cards) = await TrenDuoiHostAsync();
        await using var _ = host;
        var player = await host.SignUpAsync("td0001", "tdshow1");
        await using var mini = await MiniAsync(host, player, json);

        await mini.SendAsync(TrenDuoiFrame(1500));
        Assert.Equal($$"""[5,{"cmd":1500,"Js":{{Jars}}}]""", (await mini.ReceiveAsync()).ToJsonString());

        cards.Next(NineOfSpades, TenOfSpades);
        await mini.SendAsync(Start(1_000));
        var started = await mini.ReceiveAsync();
        var sid = SessionOf(started);
        Assert.Equal($$"""[5,{"cmd":1501,"iid":{{NineOfSpades}},"crd":1000,"b":1000,"aid":1,"sid":{{sid}},"up":2350,"down":1679}]""", started.ToJsonString());
        Assert.Equal(10_000_000 - 1_000, await host.Db.Ledger.FindBalanceAsync(AccountKind.PlayerMain, player.PlayerId, Ct));

        await mini.SendAsync(GuessFrame(sid, 1));
        var up = Paytable.Paid(2_350, new Card(TenOfSpades), Direction.Up);
        var down = Paytable.Paid(2_350, new Card(TenOfSpades), Direction.Down);
        Assert.Equal(
            $$"""[5,{"cmd":1502,"iid":{{TenOfSpades}},"crd":2350,"b":1000,"aid":1,"sid":{{sid}},"up":{{up}},"down":{{down}},"iF":false,"iJ":false,"ng":false}]""",
            (await mini.ReceiveAsync()).ToJsonString());

        await mini.SendAsync(StopFrame(sid));
        Assert.Equal("""[5,{"cmd":1503,"crd":2350}]""", (await mini.ReceiveAsync()).ToJsonString());
        Assert.Equal(10_000_000 - 1_000 + 2_350, await host.Db.Ledger.FindBalanceAsync(AccountKind.PlayerMain, player.PlayerId, Ct));

        // The client asks for the game 3 s after a stop (TrenDuoiGameView.ts:460-463): nothing is open.
        await mini.SendAsync(TrenDuoiFrame(1500));
        var after = await mini.ReceiveAsync();
        Assert.Null(after[1]!["ss"]);
        Assert.Equal(5, after[1]!["Js"]!.AsArray().Count);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_wrong_guess_tells_the_loss_with_the_card_that_lost_and_nothing_left(bool json)
    {
        var (host, cards) = await TrenDuoiHostAsync();
        await using var _ = host;
        var player = await host.SignUpAsync("td0002", "tdshow2");
        await using var mini = await MiniAsync(host, player, json);
        cards.Next(NineOfSpades, EightOfSpades);
        await mini.SendAsync(Start(1_000));
        var sid = SessionOf(await mini.ReceiveAsync());

        await mini.SendAsync(GuessFrame(sid, 1));

        Assert.Equal(
            $$"""[5,{"cmd":1502,"iid":{{EightOfSpades}},"crd":0,"b":1000,"aid":1,"sid":{{sid}},"up":0,"down":0,"iF":true,"iJ":false,"ng":false}]""",
            (await mini.ReceiveAsync()).ToJsonString());
        Assert.Equal(10_000_000 - 1_000, await host.Db.Ledger.FindBalanceAsync(AccountKind.PlayerMain, player.PlayerId, Ct));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task The_third_ace_tells_the_jackpot_and_it_is_in_the_ledger(bool json)
    {
        var (host, cards) = await TrenDuoiHostAsync();
        await using var _ = host;
        var player = await host.SignUpAsync("td0003", "tdshow3");
        await using var mini = await MiniAsync(host, player, json);
        cards.Next(AceOfSpades, AceOfHearts, AceOfClubs);
        await mini.SendAsync(Start(1_000));
        var sid = SessionOf(await mini.ReceiveAsync());

        await mini.SendAsync(GuessFrame(sid, -1));
        Assert.False((await mini.ReceiveAsync())[1]!["iJ"]!.GetValue<bool>());
        await mini.SendAsync(GuessFrame(sid, -1));
        var hit = await mini.ReceiveAsync();

        Assert.True(hit[1]!["iJ"]!.GetValue<bool>());
        Assert.Equal(20_010, hit[1]!["J"]!.GetValue<long>());
        Assert.Equal(10_000_000 - 1_000 + 20_010, await host.Db.Ledger.FindBalanceAsync(AccountKind.PlayerMain, player.PlayerId, Ct));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_socket_that_comes_back_is_shown_the_session_whole_and_the_old_one_only_the_game(bool json)
    {
        var (host, cards) = await TrenDuoiHostAsync();
        await using var _ = host;
        var player = await host.SignUpAsync("td0004", "tdshow4");
        await using var first = await MiniAsync(host, player, json);
        cards.Next(NineOfSpades, TenOfSpades, KingOfSpades);
        await first.SendAsync(Start(1_000));
        var sid = SessionOf(await first.ReceiveAsync());
        await first.SendAsync(GuessFrame(sid, 1));
        await first.ReceiveAsync();

        await using var second = await MiniAsync(host, player, json);
        await second.SendAsync(TrenDuoiFrame(1500));
        var shown = await second.ReceiveAsync();

        var ss = shown[1]!["ss"]!;
        Assert.Equal($"[{NineOfSpades},{TenOfSpades}]", ss["items"]!.ToJsonString());
        Assert.Equal(sid, ss["sid"]!.GetValue<long>());
        Assert.Equal(2_350, ss["crd"]!.GetValue<long>());
        Assert.Equal(1_000, ss["b"]!.GetValue<long>());
        Assert.Equal(Paytable.Paid(2_350, new Card(TenOfSpades), Direction.Up), shown[1]!["up"]!.GetValue<long>());
        Assert.Equal(Paytable.Paid(2_350, new Card(TenOfSpades), Direction.Down), shown[1]!["down"]!.GetValue<long>());
        Assert.InRange(shown[1]!["rmT"]!.GetValue<long>(), 100_000, 120_000);

        // The first tab still draws the ten. Its guess moves nothing: it is shown the game as it stands.
        await first.SendAsync(GuessFrame(sid, 1));
        var told = await first.ReceiveAsync();
        Assert.Equal(1500, told[1]!["cmd"]!.GetValue<long>());
        Assert.Equal(1, await host.Db.ScalarAsync<int>($"SELECT step FROM game.trenduoi_session WHERE id = {sid}"));
        Assert.Equal(2_350, await host.Db.Ledger.FindBalanceAsync(AccountKind.TrenDuoiSessionEscrow, sid, Ct));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_guess_the_card_does_not_allow_is_told_and_the_wheel_stops_with_the_game(bool json)
    {
        var (host, cards) = await TrenDuoiHostAsync();
        await using var _ = host;
        var player = await host.SignUpAsync("td0005", "tdshow5");
        await using var mini = await MiniAsync(host, player, json);
        cards.Next(AceOfSpades, KingOfSpades);
        await mini.SendAsync(Start(1_000));
        var sid = SessionOf(await mini.ReceiveAsync());

        await mini.SendAsync(GuessFrame(sid, 1));

        Assert.Equal(TrenDuoiMessages.NotAllowed, (await mini.ReceiveAsync())[1]!["mgs"]!.GetValue<string>());
        Assert.Equal(1500, (await mini.ReceiveAsync())[1]!["cmd"]!.GetValue<long>());
        Assert.Equal(0, await host.Db.ScalarAsync<int>($"SELECT step FROM game.trenduoi_session WHERE id = {sid}"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task The_game_closed_refuses_a_session_and_still_shows_the_jackpots(bool json)
    {
        var (host, _) = await TrenDuoiHostAsync(open: false);
        await using var _1 = host;
        var player = await host.SignUpAsync("td0006", "tdshow6");
        await using var mini = await MiniAsync(host, player, json);

        await mini.SendAsync(TrenDuoiFrame(1500));
        Assert.Equal(5, (await mini.ReceiveAsync())[1]!["Js"]!.AsArray().Count);

        await mini.SendAsync(Start(1_000));
        var refused = await mini.ReceiveAsync();

        Assert.Equal(1501, refused[1]!["cmd"]!.GetValue<long>());
        Assert.Equal(TrenDuoiMessages.Maintenance, refused[1]!["mgs"]!.GetValue<string>());
        Assert.Equal(10_000_000, await host.Db.Ledger.FindBalanceAsync(AccountKind.PlayerMain, player.PlayerId, Ct));
    }

    [Fact]
    public async Task A_second_start_is_shown_the_session_already_open()
    {
        var (host, cards) = await TrenDuoiHostAsync();
        await using var _ = host;
        var player = await host.SignUpAsync("td0007", "tdshow7");
        await using var mini = await MiniAsync(host, player, json: false);
        cards.Next(NineOfSpades, TenOfSpades);
        await mini.SendAsync(Start(1_000));
        var sid = SessionOf(await mini.ReceiveAsync());

        await mini.SendAsync(Start(10_000));

        var told = await mini.ReceiveAsync();
        Assert.Equal(1500, told[1]!["cmd"]!.GetValue<long>());
        Assert.Equal(sid, told[1]!["ss"]!["sid"]!.GetValue<long>());
        Assert.Equal(10_000_000 - 1_000, await host.Db.Ledger.FindBalanceAsync(AccountKind.PlayerMain, player.PlayerId, Ct));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task When_the_time_runs_out_the_game_guesses_and_the_socket_that_holds_the_session_is_told(bool json)
    {
        var (host, cards) = await TrenDuoiHostAsync();
        await using var _ = host;
        var player = await host.SignUpAsync("td0008", "tdshow8");
        await using var mini = await MiniAsync(host, player, json);
        cards.Next(NineOfSpades, TenOfSpades);
        await mini.SendAsync(Start(1_000));
        var sid = SessionOf(await mini.ReceiveAsync());
        await new TrenDuoiWorldHelper(host.Db).MakeDueAsync(sid, Ct);

        // The sweep's turn moves the session, the narrator's next one tells it: real seconds, inside the socket's patience.
        var told = await mini.ReceiveAsync();

        Assert.Equal(1502, told[1]!["cmd"]!.GetValue<long>());
        Assert.Equal(TenOfSpades, told[1]!["iid"]!.GetValue<long>());
        Assert.Equal(2_350, told[1]!["crd"]!.GetValue<long>());
        Assert.True(await host.Db.ScalarAsync<bool>($"SELECT auto FROM game.trenduoi_step WHERE session_id = {sid} AND step = 1"));

        // A click that crossed the frame on the wire was for the nine: it moves nothing and the client is told the game.
        await mini.SendAsync(GuessFrame(sid, 1));
        Assert.Equal(1500, (await mini.ReceiveAsync())[1]!["cmd"]!.GetValue<long>());
        Assert.Equal(1, await host.Db.ScalarAsync<int>($"SELECT step FROM game.trenduoi_session WHERE id = {sid}"));
    }

    [Fact]
    public async Task At_the_ceiling_the_arrows_lock_and_the_time_running_out_pays_with_a_stop_frame()
    {
        var (host, cards) = await TrenDuoiHostAsync(new TrenDuoiOptions { Quiet = TimeSpan.Zero, MaxCredit = 5_000 });
        await using var _ = host;
        var player = await host.SignUpAsync("td0009", "tdshow9");
        await using var mini = await MiniAsync(host, player, json: false);
        cards.Next(NineOfSpades, TenOfSpades);
        await mini.SendAsync(Start(1_000));
        var sid = SessionOf(await mini.ReceiveAsync());

        await mini.SendAsync(GuessFrame(sid, 1));
        Assert.True((await mini.ReceiveAsync())[1]!["ng"]!.GetValue<bool>());

        await mini.SendAsync(GuessFrame(sid, 1));
        Assert.Equal(TrenDuoiMessages.AtCeiling, (await mini.ReceiveAsync())[1]!["mgs"]!.GetValue<string>());
        Assert.Equal(1500, (await mini.ReceiveAsync())[1]!["cmd"]!.GetValue<long>());

        await new TrenDuoiWorldHelper(host.Db).MakeDueAsync(sid, Ct);
        var told = await mini.ReceiveAsync();

        Assert.Equal("""[5,{"cmd":1503,"crd":2350}]""", told.ToJsonString());
        Assert.Equal(10_000_000 - 1_000 + 2_350, await host.Db.Ledger.FindBalanceAsync(AccountKind.PlayerMain, player.PlayerId, Ct));
    }

    [Fact]
    public async Task The_jars_are_told_when_they_change()
    {
        var (host, cards) = await TrenDuoiHostAsync(jarTurn: TimeSpan.FromMilliseconds(100));
        await using var _ = host;
        var player = await host.SignUpAsync("td0010", "tdshow10");
        await using var mini = await MiniAsync(host, player, json: false);
        await mini.SendAsync(TrenDuoiFrame(1500));
        await mini.ReceiveAsync();
        cards.Next(NineOfSpades, TenOfSpades);
        await mini.SendAsync(Start(1_000));
        await mini.ReceiveAsync();

        var jar = await mini.ReceiveAsync();

        Assert.Equal(1504, jar[1]!["cmd"]!.GetValue<long>());
        Assert.Equal(20_010, jar[1]!["Js"]![0]!["J"]!.GetValue<long>());
        Assert.Equal(1_000, jar[1]!["Js"]![0]!["b"]!.GetValue<long>());
    }

    [Fact]
    public async Task The_next_card_is_on_no_frame_before_it_is_revealed()
    {
        var (host, cards) = await TrenDuoiHostAsync();
        await using var _ = host;
        var player = await host.SignUpAsync("td0011", "tdshow11");
        await using var mini = await MiniAsync(host, player, json: false);
        // A next card no frame could show by chance: every stake, credit and id here reads differently from "iid":51.
        cards.Next(NineOfSpades, 51);
        await mini.SendAsync(Start(1_000));
        var started = await mini.ReceiveAsync();
        var sid = SessionOf(started);
        await mini.SendAsync(TrenDuoiFrame(1500));
        var shown = await mini.ReceiveAsync();

        Assert.Equal(NineOfSpades, started[1]!["iid"]!.GetValue<long>());
        Assert.Equal($"[{NineOfSpades}]", shown[1]!["ss"]!["items"]!.ToJsonString());
        Assert.DoesNotContain("next", started.ToJsonString(), StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("next", shown.ToJsonString(), StringComparison.OrdinalIgnoreCase);

        await mini.SendAsync(GuessFrame(sid, 1));
        Assert.Equal(51, (await mini.ReceiveAsync())[1]!["iid"]!.GetValue<long>());
    }

    /// <summary>Cards in the order given, then 9♠ for ever; the game's guess always up when it has the choice.</summary>
    private sealed class ScriptedCards : IRandomSource
    {
        private readonly Queue<int> _cards = new();

        public void Next(params int[] cards)
        {
            lock (_cards)
            {
                foreach (var card in cards)
                {
                    _cards.Enqueue(card);
                }
            }
        }

        public int NextBelow(int exclusiveMax)
        {
            lock (_cards)
            {
                return exclusiveMax == Card.Kinds ? (_cards.TryDequeue(out var card) ? card : NineOfSpades) : exclusiveMax - 1;
            }
        }
    }

    /// <summary>The owner's write past the triggers, as the store's tests make a session due.</summary>
    private sealed class TrenDuoiWorldHelper(Platform.Ledger.Tests.Infrastructure.TestDatabase db)
    {
        public async Task MakeDueAsync(long sessionId, CancellationToken cancellationToken)
        {
            await using var connection = await db.Admin.OpenConnectionAsync(cancellationToken);
            await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
            await using (var replica = new Npgsql.NpgsqlCommand("SET LOCAL session_replication_role = replica", connection, transaction))
            {
                await replica.ExecuteNonQueryAsync(cancellationToken);
            }

            await using (var update = new Npgsql.NpgsqlCommand($"UPDATE game.trenduoi_session SET deadline_at = now() - interval '1 minute' WHERE id = {sessionId}", connection, transaction))
            {
                Assert.Equal(1, await update.ExecuteNonQueryAsync(cancellationToken));
            }

            await transaction.CommitAsync(cancellationToken);
        }
    }
}
