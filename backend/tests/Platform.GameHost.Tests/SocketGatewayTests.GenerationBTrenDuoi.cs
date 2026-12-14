using System.Globalization;
using System.Text.Json.Nodes;
using Games.TrenDuoi;
using Microsoft.Extensions.DependencyInjection;
using Platform.Core.Ledger;
using Platform.GameHost.Games.TrenDuoi;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.TrenDuoi;
using Platform.Infrastructure.Hosting;

namespace Platform.GameHost.Tests;

/// <summary>
/// Pha 3 step 5 on the real database (docs/cong/go88/THIET-KE-SOCKET-MINI.md §3.4; HOP-DONG-TREN-DUOI.md): Trên Dưới on a generation-B
/// host, framed as its client writes them — the type <c>"6"</c> as text, every other field a number (UDR:19-49) — and read as CTG reads
/// them, every field Sunwin's: 1500 with <c>Js</c> (CTG:231 sorts it unguarded), 1501, 1502, 1503, each move of the wallet a 317 on the
/// card socket (HDTD §5). The time running out is the game's guess, pushed to the socket that holds the session; a move of a session
/// that ended is answered with the game and no <c>ss</c>, as Sunwin's (the owner's choice (c), HDTD §4.2: the client is patched to go
/// back to its start on it).
/// </summary>
public sealed partial class SocketGatewayTests
{
    [Fact]
    public async Task A_generation_b_tren_duoi_session_is_started_guessed_and_stopped_as_its_client_writes_it_and_each_move_of_the_wallet_is_a_317()
    {
        var (host, cards) = await GenerationBTrenDuoiHostAsync();
        await using var _ = host;
        await host.StartBusAsync();
        var player = await host.SignUpAsync("genbtd01", "genbtdshow1");
        using var card = await GenerationBCardAsync(host, player);
        await using var consumer = await host.StartLedgerConsumerAsync();
        using var mini = await GenerationBMiniAsync(host, player);

        // CTN:59-69, UDR:19-24: the window opens. HDTD §3.1: Js always — the five stakes the toggles index (CTG:505-512) —, no session.
        await SendTextAsync(mini, TrenDuoiText(1500));
        Assert.Equal($$"""[5,{"cmd":1500,"Js":{{Jars}}}]""", await ReceiveTextAsync(mini));

        // UDR:25-32: PLAY with Js[toggle].b. HDTD §3.2: every field CTG:250-256 reads; the stake leaves the wallet, told by 317.
        cards.Next(NineOfSpades, TenOfSpades);
        await SendTextAsync(mini, TrenDuoiText(1501, """ "aid":1,"b":1000 """));
        var started = await ReceiveTextAsync(mini);
        var sid = JsonNode.Parse(started)![1]!["sid"]!.GetValue<long>();
        Assert.Equal($$"""[5,{"cmd":1501,"iid":{{NineOfSpades}},"crd":1000,"b":1000,"aid":1,"sid":{{sid}},"up":2350,"down":1679}]""", started);
        Assert.Equal(Grant - 1_000, await host.Db.Ledger.FindBalanceAsync(AccountKind.PlayerMain, player.PlayerId, Ct));
        Assert.Equal(await BalancesPushedAsync(host, player.PlayerId), await ReceiveTextAsync(card));

        // UDR:33-42: an arrow, udr 1 Trên. HDTD §3.3: every field CTG:258-271 reads. The wallet does not move: no 317 (the next one is
        // the stop's, below).
        await SendTextAsync(mini, TrenDuoiText(1502, $$""" "aid":1,"b":1000,"sid":{{sid}},"udr":1 """));
        var up = Paytable.Paid(2_350, new Card(TenOfSpades), Direction.Up);
        var down = Paytable.Paid(2_350, new Card(TenOfSpades), Direction.Down);
        Assert.Equal(
            $$"""[5,{"cmd":1502,"iid":{{TenOfSpades}},"crd":2350,"b":1000,"aid":1,"sid":{{sid}},"up":{{up}},"down":{{down}},"iF":false,"iJ":false,"ng":false}]""",
            await ReceiveTextAsync(mini));

        // UDR:43-49: LƯỢT MỚI. HDTD §3.4: crd, the client's "+crd" (CTG:273-279); the credit back in the wallet, told by 317.
        await SendTextAsync(mini, TrenDuoiText(1503, $$""" "sid":{{sid}} """));
        Assert.Equal("""[5,{"cmd":1503,"crd":2350}]""", await ReceiveTextAsync(mini));
        Assert.Equal(Grant - 1_000 + 2_350, await host.Db.Ledger.FindBalanceAsync(AccountKind.PlayerMain, player.PlayerId, Ct));
        Assert.Equal(await BalancesPushedAsync(host, player.PlayerId), await ReceiveTextAsync(card));

        // A click on the arrows of the session that ended: the game as it stands, no session in it (HDTD §4.1).
        await SendTextAsync(mini, TrenDuoiText(1502, $$""" "aid":1,"b":1000,"sid":{{sid}},"udr":1 """));
        AssertTheGameWithNoSession(await ReceiveTextAsync(mini));
        Assert.Equal(Grant - 1_000 + 2_350, await host.Db.Ledger.FindBalanceAsync(AccountKind.PlayerMain, player.PlayerId, Ct));
    }

    [Fact]
    public async Task A_generation_b_tren_duoi_session_whose_time_runs_out_is_guessed_by_the_game_and_a_move_of_it_after_it_ended_is_answered_with_no_session()
    {
        var (host, cards) = await GenerationBTrenDuoiHostAsync();
        await using var _ = host;
        var player = await host.SignUpAsync("genbtd02", "genbtdshow2");
        using var mini = await GenerationBMiniAsync(host, player);

        // SessionRules.AutoDirection: on a nine both guesses can be made, and the scripted source draws Trên; the eight loses it.
        cards.Next(NineOfSpades, EightOfSpades);
        await SendTextAsync(mini, TrenDuoiText(1501, """ "aid":1,"b":1000 """));
        var sid = JsonNode.Parse(await ReceiveTextAsync(mini))![1]!["sid"]!.GetValue<long>();
        await new TrenDuoiWorldHelper(host.Db).MakeDueAsync(sid, Ct);

        // HDTD §4.1: the game's guess is pushed to the socket that holds the session, and read as a guess of its own (CTG:258-271): lost.
        Assert.Equal(
            $$"""[5,{"cmd":1502,"iid":{{EightOfSpades}},"crd":0,"b":1000,"aid":1,"sid":{{sid}},"up":0,"down":0,"iF":true,"iJ":false,"ng":false}]""",
            await ReceiveTextAsync(mini));
        Assert.True(await host.Db.ScalarAsync<bool>($"SELECT auto FROM game.trenduoi_step WHERE session_id = {sid} AND step = 1"));

        // HDTD §4.2's case: the socket comes back — its client sends no 1500 then (§2) — and the player clicks Trên on the nine it still
        // draws. The game, no session: the patched client goes back to its start (the owner's choice (c)).
        using var back = await GenerationBMiniAsync(host, player);
        await SendTextAsync(back, TrenDuoiText(1502, $$""" "aid":1,"b":1000,"sid":{{sid}},"udr":1 """));
        AssertTheGameWithNoSession(await ReceiveTextAsync(back));

        // The socket that was told the loss: the same.
        await SendTextAsync(mini, TrenDuoiText(1502, $$""" "aid":1,"b":1000,"sid":{{sid}},"udr":-1 """));
        AssertTheGameWithNoSession(await ReceiveTextAsync(mini));
        Assert.Equal(1, await host.Db.ScalarAsync<int>($"SELECT step FROM game.trenduoi_session WHERE id = {sid}"));
        Assert.Equal(Grant - 1_000, await host.Db.Ledger.FindBalanceAsync(AccountKind.PlayerMain, player.PlayerId, Ct));
    }

    /// <summary>A generation-B host (as <see cref="GenerationBHostAsync"/>) with Trên Dưới's cards scripted and its game open.</summary>
    private async Task<(GameHostOverDatabase Host, ScriptedCards Cards)> GenerationBTrenDuoiHostAsync()
    {
        var cards = new ScriptedCards();
        var host = await HostAsync(
            settings: new Dictionary<string, string> { [Portal.ConfigurationKey] = "hitclub" },
            services: services =>
            {
                services.AddSingleton<IPortalStampReader>(new NamedPortalStamp("hitclub"));
                services.AddSingleton<IRandomSource>(cards);
                services.AddSingleton(new TrenDuoiOptions { Quiet = TimeSpan.Zero });
                // No 1504 between the frames a test spells out.
                services.AddSingleton(new TrenDuoiTimings { JarTurn = TimeSpan.FromHours(1) });
            });
        Assert.NotNull(await new GameSwitchStore(host.Db.App).SetAsync(TrenDuoiOptions.GameId, open: true, "the tests", "open for the tests", Ct));
        return (host, cards);
    }

    /// <summary>A minigame frame of Trên Dưới as the generation-B client writes it: the type as text, cmd a number (UDR:19-49).</summary>
    private static string TrenDuoiText(long command, string? fields = null) =>
        $$"""["6","MiniGame","updownPlugin",{"cmd":{{command.ToString(CultureInfo.InvariantCulture)}}{{(string.IsNullOrWhiteSpace(fields) ? "" : "," + fields.Trim())}}}]""";

    /// <summary>1500 with no session (HDTD §3.1): <c>cmd</c> and the five jars, sorted by stake as the client sorts them, nothing else.</summary>
    private static void AssertTheGameWithNoSession(string frame)
    {
        var shown = JsonNode.Parse(frame)!.AsArray();
        Assert.Equal(5, shown[0]!.GetValue<int>());
        var body = shown[1]!.AsObject();
        Assert.Equal(["cmd", "Js"], body.Select(field => field.Key));
        Assert.Equal(1500, body["cmd"]!.GetValue<long>());
        Assert.Equal("1000,10000,50000,100000,500000", string.Join(',', body["Js"]!.AsArray().Select(jar => jar!["b"]!.GetValue<long>())));
    }
}
