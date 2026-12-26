using System.Net.WebSockets;
using System.Text.Json.Nodes;
using Games.Plinko;
using Microsoft.Extensions.Logging.Abstractions;
using Platform.Core.Ledger;
using Platform.GameHost.Games.Plinko;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games.Plinko;
using Platform.Protocol.Plinko;

namespace Platform.GameHost.Tests;

/// <summary>
/// Plinko on the wire (docs/cong/go88/HOP-DONG-PLINKO.md §2, §3): the names the generation-B client reads, character for character;
/// the order the frames of a spin go out in; and the rule that holds the money together at the edge — one order is one key, however
/// many attempts it takes.
/// </summary>
public sealed class PlinkoWireTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>
    /// 🔴 CLAUDE.md rule 10: an attempt whose outcome is not known is asked AGAIN WITH THE SAME KEY. A request id made inside the
    /// loop would be a new key each time — the spin would be free to pay twice.
    /// </summary>
    [Fact]
    public async Task Every_attempt_of_one_order_carries_the_same_spin_id_and_request_id()
    {
        var ids = 0;
        var asked = new List<(long Spin, Guid Request)>();
        var (result, words) = await PlinkoAttempts.RunAsync(
            Request(),
            TimeProvider.System,
            () => Task.FromResult<long>(Interlocked.Increment(ref ids)),
            (spinId, requestId) =>
            {
                asked.Add((spinId, requestId));
                return asked.Count < PlinkoSpinCommand.Attempts
                    ? throw new LedgerOutcomeUnknownException(IdempotencyKey.From($"pk:spin:{requestId:N}"), new TimeoutException())
                    : Task.FromResult(PlinkoSpinResult.Refused(PlinkoRefusal.GameClosed));
            },
            Ct);

        Assert.Equal(PlinkoSpinCommand.Attempts, asked.Count);
        Assert.Single(asked.Select(a => a.Spin).Distinct());
        Assert.Single(asked.Select(a => a.Request).Distinct());
        Assert.NotEqual(Guid.Empty, asked[0].Request);
        Assert.Equal(1, ids);
        Assert.Null(words);
        Assert.Equal(PlinkoRefusal.GameClosed, result!.Refusal);
    }

    /// <summary>An outcome no attempt could settle says so, and says nothing of the key: the player's history tells.</summary>
    [Fact]
    public async Task An_outcome_no_attempt_settles_is_told_as_busy_and_nothing_is_read_back()
    {
        var asked = new List<Guid>();
        var (result, words) = await PlinkoAttempts.RunAsync<PlinkoSpinResult>(
            Request(),
            TimeProvider.System,
            () => Task.FromResult(7L),
            (_, requestId) =>
            {
                asked.Add(requestId);
                throw new LedgerOutcomeUnknownException(IdempotencyKey.From($"pk:spin:{requestId:N}"), new TimeoutException());
            },
            Ct);

        Assert.Equal(PlinkoSpinCommand.Attempts, asked.Count);
        Assert.Single(asked.Distinct());
        Assert.Null(result);
        Assert.Equal(PlinkoMessages.Busy, words);
    }

    /// <summary>A spin id that cannot even be taken: nothing was attempted, and no key exists to ask again with.</summary>
    [Fact]
    public async Task An_order_whose_spin_id_cannot_be_taken_attempts_nothing()
    {
        var attempts = 0;
        var (result, words) = await PlinkoAttempts.RunAsync<PlinkoSpinResult>(
            Request(),
            TimeProvider.System,
            () => throw new TimeoutException("no connection"),
            (_, _) =>
            {
                attempts++;
                return Task.FromResult(PlinkoSpinResult.Refused(PlinkoRefusal.InvalidBet));
            },
            Ct);

        Assert.Equal(0, attempts);
        Assert.Null(result);
        Assert.Equal(PlinkoMessages.Busy, words);
    }

    [Theory]
    [InlineData(100, 10, 1, true)]
    [InlineData(10_000, 60, 1, true)]
    [InlineData(100, 10, 2, false)]     // another asset: no request of this scene
    [InlineData(300, 10, 1, false)]     // a bet level the game does not offer
    [InlineData(100, 11, 1, false)]     // a ball count it does not offer
    [InlineData(100, 0, 1, false)]
    public void A_spin_is_read_only_at_a_bet_level_and_a_ball_count_the_game_offers(long bet, int balls, int asset, bool read)
    {
        // Parsed from text, as a frame off the socket is: a JsonValue made from a CLR int is not the same thing to read back.
        var body = JsonNode.Parse($$"""{"cmd":{{PlinkoWire.Spin}},"b":{{bet}},"nB":{{balls}},"aid":{{asset}},"gid":{{PlinkoWire.ClientGameId}}}""")!.AsObject();

        Assert.Equal(read, PlinkoSpinCommand.TryRead(body, out var stake, out var count));
        if (read)
        {
            Assert.Equal(bet, stake);
            Assert.Equal(balls, count);
        }
    }

    [Fact]
    public void A_frame_of_another_game_is_no_request_of_this_scene()
    {
        Assert.False(PlinkoSubscribeCommand.Names(JsonNode.Parse("""{"cmd":1902,"gid":204}""")!.AsObject()));
        Assert.False(PlinkoSubscribeCommand.Names(JsonNode.Parse("""{"cmd":1902}""")!.AsObject()));
        Assert.True(PlinkoSubscribeCommand.Names(JsonNode.Parse("""{"cmd":1902,"gid":270}""")!.AsObject()));
    }

    /// <summary>1902's names, character for character (PlinkoController.ts:264-268, 324-334).</summary>
    [Fact]
    public void The_subscribe_frame_names_the_board_the_meters_and_the_jackpots()
    {
        var frame = PlinkoFrames.Subscribed(new PlinkoSubscribed(
            Board.Multipliers,
            [new PlinkoMeterShown(100, 4_690, Meter.Total)],
            [new PlinkoJackpotShown(100, 512_345)],
            ShowTutorial: true));

        Assert.Equal(
            """[5,{"cmd":1902,"sid":0,"iF":true,"aBn":[0,0.2,0.5,2,6,25,150,1000],"bs":[{"b":100,"cP":4690,"tP":35000}],"Js":[{"b":100,"J":512345}]}]""",
            frame.ToJsonString());
    }

    /// <summary>1901's names (PlinkoController.ts:269-279, 519-542), and the bar charge as a fraction of one (PlinkoCommon.ts:264-292).</summary>
    [Fact]
    public void A_spin_frame_names_every_ball_the_wheel_and_the_total()
    {
        var frame = PlinkoFrames.Spun(new PlinkoSpun(
            12_345,
            [new PlinkoBallShown(0.2m, 0m, 20, 0), new PlinkoBallShown(0m, 0.2m, 0, 134)],
            HasWheel: true,
            WheelMultiplier: 2m,
            WheelWon: 200,
            HasFirstRound: false,
            HasSecondRound: false,
            TotalWon: 220));

        Assert.Equal(
            """[5,{"cmd":1901,"sid":12345,"iLw":true,"mLw":2,"wALw":200,"wMn1":false,"wMn2":false,"tWA":220,"rs":[{"bn":0.2,"sP":0,"wA":20,"p":0},{"bn":0,"sP":0.2,"wA":0,"p":134}]}]""",
            frame.ToJsonString());
    }

    /// <summary>1908's two rounds live under the string keys "1" and "2" (PlinkoMiniGameData.ts:21, 47), and cLv counts from one.</summary>
    [Fact]
    public void The_mini_game_frame_keys_its_rounds_one_and_two()
    {
        var level = new PlinkoLevelShown(1, 40, HasWheel: false, WheelMultiplier: 0, WheelWon: 0, MeterTotal: Meter.Total, Won: 900, Jackpot: false, JackpotWon: 0);
        var one = PlinkoFrames.MiniGame(7, [level], null);
        var two = PlinkoFrames.MiniGame(7, [level], [level with { Level = 2, Balls = 80 }]);

        Assert.Equal(
            """[5,{"cmd":1908,"sid":7,"1":[{"sid":7,"cLv":1,"nLv":0,"iLw":false,"mLw":0,"wALw":0,"tP":35000,"tWA":900,"iJ":false,"jpM":0,"nB":40}]}]""",
            one.ToJsonString());
        Assert.Contains(""""2":[{"sid":7,"cLv":2,"nLv":0"""", two.ToJsonString(), StringComparison.Ordinal);
        // The level before the last names the next (nLv): the client draws the ladder from it.
        Assert.Contains("""{"sid":7,"cLv":1,"nLv":0""", one.ToJsonString(), StringComparison.Ordinal);
    }

    /// <summary>1907's names (PlinkoMiniGameData.ts:77-92).</summary>
    [Fact]
    public void A_mini_game_ball_frame_names_its_round_its_level_and_its_balls() =>
        Assert.Equal(
            """[5,{"cmd":1907,"id":2,"cLv":3,"rs":[{"wA":50,"p":0,"sP":0.0625,"bn":0.5}]}]""",
            PlinkoFrames.MiniGameBalls(2, 3, [new PlinkoBallShown(0.5m, 0.0625m, 50, 0)]).ToJsonString());

    /// <summary>1304 is the one frame the client reads under a gid (PlinkoController.ts:281).</summary>
    [Fact]
    public void The_jackpot_frame_names_the_game() =>
        Assert.Equal(
            """[5,{"cmd":1304,"gid":270,"Js":[{"b":100,"J":500000},{"b":500,"J":2500000}]}]""",
            PlinkoFrames.Jackpots([new PlinkoJackpotShown(100, 500_000), new PlinkoJackpotShown(500, 2_500_000)]).ToJsonString());

    /// <summary>A refusal comes back on the command that asked it, so the client frees its buttons (PlinkoController.ts:269-275, 293-305).</summary>
    [Fact]
    public void A_refusal_is_told_on_the_command_that_asked()
    {
        // The words are read off the frame, not out of its JSON text: an encoder escapes Vietnamese as it pleases, and the
        // client reads the decoded string either way.
        Assert.Equal((1901L, PlinkoMessages.NotEnoughMoney), Refusal(PlinkoFrames.SpinRefused(PlinkoMessages.NotEnoughMoney)));
        Assert.Equal((1903L, PlinkoMessages.NotEnoughPoints), Refusal(PlinkoFrames.TryRefused(PlinkoMessages.NotEnoughPoints)));
        Assert.Equal((1302L, PlinkoMessages.Maintenance), Refusal(PlinkoFrames.Error(PlinkoMessages.Maintenance)));
    }

    private static (long Cmd, string Words) Refusal(JsonArray frame) =>
        (frame[1]!["cmd"]!.GetValue<long>(), frame[1]!["mgs"]!.GetValue<string>());

    /// <summary>
    /// 🔴 A spin that opened a mini game goes out as 1901, then the 1908, then one 1907 a level — all in the one breath, because the
    /// client drops the balls it already holds and asks for nothing (PlinkoMiniGameController.ts:152-161).
    /// </summary>
    [Fact]
    public void A_spin_that_opened_a_mini_game_sends_its_levels_balls_with_it()
    {
        var visit = PlinkoRules.TryYourLuck(new AlwaysZeroSource(), 100);
        var spin = new PlinkoSpinTaken(99, PlinkoGame.GameId, 100, 0, 0, [], null, 0, visit, 0, 0);

        var frames = PlinkoWires.Spun(spin, [new PlinkoPool(PlinkoGame.GameId, 100, 500_000, true, 500_000)]);

        var commands = frames.Select(frame => (int)frame[1]!["cmd"]!.GetValue<long>()).ToArray();
        var levels = visit.First.Levels.Count + (visit.Second?.Levels.Count ?? 0);
        Assert.Equal([1901, 1908, .. Enumerable.Repeat(1907, levels), 1304], commands);
        // Every level named by the 1908 has its balls in the same breath, and its cLv counts from one.
        var named = frames[1][1]!["1"]!.AsArray().Select(level => (int)level!["cLv"]!.GetValue<long>()).ToArray();
        var sent = frames.Skip(2).Take(visit.First.Levels.Count).Select(frame => (int)frame[1]!["cLv"]!.GetValue<long>()).ToArray();
        Assert.Equal(named, sent);
        Assert.Equal(1, named[0]);
    }

    private static ZoneRequest Request() =>
        new(null, new JsonObject { ["cmd"] = PlinkoWire.Spin }, WebSocketMessageType.Text, null!, NullLogger.Instance, Lobby: null);

    /// <summary>A source of nothing but zero: it makes a mini game take every branch there is, levels and a second round included.</summary>
    private sealed class AlwaysZeroSource : IRandomSource
    {
        public int NextBelow(int exclusiveUpperBound) => 0;
    }
}
