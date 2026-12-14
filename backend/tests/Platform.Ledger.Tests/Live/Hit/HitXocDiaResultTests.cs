using System.Globalization;
using System.Text.Json;
using Games.XocDia.LiveSevenGates;
using Microsoft.Extensions.Logging.Abstractions;
using Platform.Infrastructure.Games.Live;
using Platform.Infrastructure.Games.Live.Hit;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.Live.Money;

namespace Platform.Ledger.Tests.Live.Hit;

/// <summary>
/// What the HITCLUB feed stores of a Xóc Đĩa Live round (docs/cong/THIET-KE-LIVE-DOI-B.md §7, measurement 1, 2026-12-14): the upstream's
/// <c>d1</c> counts the WHITE coins, and the stored result is the red ones, 4 − <c>d1</c> — the count the rules of 306 and 2306 read. The
/// rounds are the measurement's own: the coins counted on the dealer table's video (gid 1311 on the monitor) for five rounds, and two rounds
/// of <c>d1</c> 2 (two of each colour) as its control. Before, <c>d1</c> was stored as it came: a plate of four whites read "4 Đỏ".
/// </summary>
public sealed class HitXocDiaResultTests(PostgresFixture fixture)
{
    private const short Game = XocDiaLiveSevenGatesRules.Gid;

    private static readonly HitGame XocDia = HitGame.XocDia(Game, "https://hit.test");

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData(1022340, 4, 0)]
    [InlineData(1022334, 3, 1)]
    [InlineData(1022336, 1, 3)]
    [InlineData(1022337, 1, 3)]
    [InlineData(1022338, 1, 3)]
    [InlineData(1022333, 2, 2)]
    [InlineData(1022330, 2, 2)]
    public void A_result_frame_and_its_history_entry_store_the_red_coins_the_video_showed(long sid, int d1, int redsSeen)
    {
        using var result = JsonDocument.Parse($$"""{"cmd":14006,"sid":{{sid}},"d1":{{d1}},"d2":0,"d3":0}""");
        using var entry = JsonDocument.Parse($$"""{"d1":{{d1}},"sid":{{sid}}}""");
        var reds = redsSeen.ToString(CultureInfo.InvariantCulture);

        Assert.Equal(reds, HitResultParser.ResultRaw(XocDia, result.RootElement));
        Assert.Equal(reds, HitResultParser.ResultRaw(XocDia, entry.RootElement));
    }

    [Theory]
    [InlineData("""{"cmd":14006,"sid":1,"d1":5}""")]
    [InlineData("""{"cmd":14006,"sid":1,"d1":-1}""")]
    [InlineData("""{"cmd":14006,"sid":1,"d1":"1"}""")]
    [InlineData("""{"cmd":14006,"sid":1}""")]
    public void A_d1_that_is_no_count_of_four_coins_stores_nothing(string frame)
    {
        using var body = JsonDocument.Parse(frame);

        Assert.Null(HitResultParser.ResultRaw(XocDia, body.RootElement));
    }

    [Fact]
    public void Tai_Xiu_still_stores_its_three_dice_as_they_come()
    {
        using var body = JsonDocument.Parse("""{"cmd":15006,"sid":1,"d1":2,"d2":3,"d3":6}""");

        Assert.Equal("236", HitResultParser.ResultRaw(HitGame.TaiXiu(2305, "https://hit.test"), body.RootElement));
    }

    [Fact]
    public async Task The_feed_writes_the_measured_rounds_as_their_red_coins_and_the_rules_word_them_as_the_video_showed()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await LiveWorld.CreateAsync(db, Ct, game: Game);
        await using var upstream = await FakeLiveUpstream.StartAsync(async (socket, ready, ct) =>
        {
            var sending = await HitUpstream.HandshakeAsync(socket, ct);
            ready();
            // The answer to the subscribe with three settled rounds in its history road, then a result frame of a fourth.
            await FakeLiveUpstream.SendAsync(
                sending,
                socket,
                """[5,{"cmd":14000,"sid":1022341,"gS":2,"rmT":20000,"tFB":30000,"htr":[{"d1":4,"sid":1022340},{"d1":3,"sid":1022334},{"d1":2,"sid":1022333}]}]""",
                ct);
            await FakeLiveUpstream.SendAsync(sending, socket, """[5,{"cmd":14006,"sid":1022336,"d1":1,"d2":0,"d3":0}]""", ct);
            await HitUpstream.HoldAsync(socket, ct);
        });

        var feed = new HitFeedClient(world.Mirror, SunwinProxy.From(null), TimeProvider.System, NullLogger<HitFeedClient>.Instance);
        using var stop = new CancellationTokenSource();
        var running = feed.RunAsync(XocDia, HitUpstream.Seeds(Game, upstream), stop.Token);
        try
        {
            var settled = $"SELECT count(*) FROM game.live_round WHERE game_id = {Game} AND result_raw IS NOT NULL";
            for (var waited = TimeSpan.Zero; await db.ScalarAsync<long>(settled) < 4; waited += TimeSpan.FromMilliseconds(100))
            {
                Assert.True(waited < TimeSpan.FromSeconds(20), $"{await db.ScalarAsync<long>(settled)} of 4 rounds settled in 20 s");
                await Task.Delay(100, Ct);
            }

            var rules = new XocDiaLiveSevenGatesRules();
            foreach (var (sid, words) in new[]
            {
                (1022340L, "Chẵn/4 Trắng"),
                (1022334L, "Lẻ/1 Đỏ - 3 Trắng"),
                (1022333L, "Chẵn/2 Đỏ - 2 Trắng"),
                (1022336L, "Lẻ/3 Đỏ - 1 Trắng"),
            })
            {
                var raw = await db.ScalarAsync<string>($"SELECT result_raw FROM game.live_round WHERE game_id = {Game} AND session_id = {sid}");
                Assert.Equal(words, rules.ResultWords(raw));
            }

            // The plate of four whites pays the 4 Trắng gate, never the 4 Đỏ one.
            var fourWhites = rules.Returns(await db.ScalarAsync<string>($"SELECT result_raw FROM game.live_round WHERE game_id = {Game} AND session_id = 1022340"))!;
            Assert.Equal(XocDiaLiveSevenGatesRules.FourReturnBp, fourWhites[(short)XocDiaLiveSevenGate.FourWhite]);
            Assert.Equal(0, fourWhites[(short)XocDiaLiveSevenGate.FourRed]);
        }
        finally
        {
            await stop.CancelAsync();
            try
            {
                await running.WaitAsync(TimeSpan.FromSeconds(10), Ct);
            }
            catch (OperationCanceledException)
            {
                // The feed ends with its cancellation.
            }
        }
    }
}
