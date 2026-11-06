using System.Globalization;
using System.Text.Json.Nodes;
using Games.Slots;
using Games.Slots.Cc30;
using Games.Slots.NaTra;
using Platform.GameHost.Games.Slots.NaTra;
using Platform.Infrastructure.Games.Slots.Cc30;

namespace Platform.GameHost.Tests.Slots;

/// <summary>
/// Golden frames (docs/THIET-KE-SLOT-CC30.md §8): the five sessions the old server played for Na Tra's tutorial, each frame read
/// for what it drew (the cells, the Scatters' coins, the reveals, the fires that landed), played again through
/// <see cref="NaTraGame"/> with exactly those draws, and framed by <see cref="NaTraFrames"/> — which must write every key the
/// old server wrote, with the same value, and no other. The old server wrote a pool's amount the way Java prints a double
/// ("1.00000132E9"): those are compared as numbers.
/// </summary>
public sealed class NaTraFramesTests
{
    private const string UserId = "bo_user1";
    private static readonly CoinBet Bet = NaTraGame.Ladder.Of("55")!.Value;
    private static readonly NaTraLevel Level = NaTraLevel.Of(5)!;

    public static TheoryData<int> Sessions => [0, 1, 2, 3, 4];

    [Theory]
    [MemberData(nameof(Sessions))]
    public void A_recorded_session_is_framed_key_for_key_as_the_old_server_framed_it(int session)
    {
        var recorded = JsonNode.Parse(NaTraRecordedFrames.Json)!.AsArray()[session]!.AsArray().Select(frame => frame!.AsObject()).ToList();
        var game = new NaTraGame();
        var frames = new NaTraFrames();
        long sessionWon = 0;
        string? state = null;
        TopUpState? board = null;
        short[]? cells = null;
        for (var at = 0; at < recorded.Count; at++)
        {
            var frame = recorded[at];
            var commandId = frame["cId"]!.GetValue<string>();
            var stateKind = frame["s"]!.GetValue<int>();
            Cc30SlotStep step;
            PlayCommand command;
            if (at == 0)
            {
                command = PlayCommand.NormalSpin;
                step = Play(Spin(frame, recorded), random => game.Spin(Bet, Cc30SlotLevers.None, random));
            }
            else if (stateKind == 3)
            {
                command = PlayCommand.FreeSpinOption;
                step = Play([], random => game.Advance(state!, command, frame["opt"]!.GetValue<int>(), random)!);
                board = NaTraGame.Read(step.State).TopUp;
            }
            else if (stateKind == 2 && frame["opt"]!.GetValue<int>() == 1)
            {
                command = PlayCommand.FreeSpin;
                step = Play(FreeSpin(frame), random => game.Advance(state!, command, 0, random)!);
            }
            else if (stateKind == 2)
            {
                command = PlayCommand.FreeSpin;
                step = Play(TopUpSpin(frame, board!), random => game.Advance(state!, command, 0, random)!);
                board = NaTraGame.Read(step.State).TopUp;
            }
            else
            {
                command = PlayCommand.MiniGame;
                var opened = frame["bMx"]!.AsArray().Select(value => (short)value!.GetValue<int>()).ToArray();
                var cell = Enumerable.Range(0, 15).Single(index => opened[index] != 0 && (cells is null || cells[index] == 0));
                cells = opened;
                step = Play([], random => game.Advance(state!, command, cell, random)!);
            }

            // The pool as the old server held it then: what its frame says was paid, less what the house added.
            long jackpotWon = 0;
            if (step.Pop is { } pop)
            {
                var recordedPop = Number(frame["jp"]!.AsArray()[^1]!.GetValue<string>().Split(';')[1]);
                jackpotWon = checked((long)recordedPop - pop.Boost);
            }

            sessionWon += step.Won + jackpotWon + (step.Pop?.Boost ?? 0);
            var played = new Cc30SlotPlayed(
                1, Guid.NewGuid(), NaTraGame.Gid, Bet.BetLevel, Bet.ExtraLevel, at + 1, commandId, command, step.Shown,
                step.Won, step.Pop?.Tier, jackpotWon, step.Pop?.Boost ?? 0, sessionWon, step.Next is null);
            AssertSame(frame, frames.Step(played, UserId), $"session {session} frame {at + 1}");
            state = step.State;
        }

        Assert.Equal(NaTraPhase.Finished, NaTraGame.Read(state!).Phase);
    }

    [Fact]
    public void The_join_offers_the_clients_bets()
    {
        var extend = new NaTraFrames().Extend();
        // Config9929.ts:27-43 BETS and EXTRA_BETS, as the join must name them (DIR:318-327).
        Assert.Equal("1;25,2;125,3;250,4;1250,5;2500,6;12500,7;25000", extend["mb"]!.GetValue<string>());
        Assert.Equal("1;8,2;18,3;38,4;68,5;88", extend["eb"]!.GetValue<string>());
    }

    /// <summary>Every key of the recorded frame, the same value; no key the recording does not have. The id is a session's, ours another.</summary>
    private static void AssertSame(JsonObject recorded, JsonObject ours, string where)
    {
        var expected = recorded.Select(entry => entry.Key).Where(key => key is not ("id" or "uId")).Order().ToList();
        var actual = ours.Select(entry => entry.Key).Where(key => key is not ("id" or "uId")).Order().ToList();
        Assert.True(expected.SequenceEqual(actual), $"{where}: keys {string.Join(',', actual)}, recorded {string.Join(',', expected)}");
        Assert.Equal(UserId, ours["uId"]!.GetValue<string>());
        Assert.True(Guid.TryParse(ours["id"]!.GetValue<string>(), out _), $"{where}: id");
        foreach (var key in expected)
        {
            var want = recorded[key]!;
            var got = ours[key]!;
            var same = key switch
            {
                // A step's ways: the client reads them one by one, in no order of its own (SlotUtils.ts:94-108).
                "pl" => want.AsArray().Select(line => line!.GetValue<string>()).Order().SequenceEqual(got.AsArray().Select(line => line!.GetValue<string>()).Order()),
                "jp" => SameAmounts(want.AsArray()[^1]!.GetValue<string>().Split(';')[1], got.AsArray()[^1]!.GetValue<string>().Split(';')[1])
                        && want.AsArray()[^1]!.GetValue<string>().Split(';')[0] == got.AsArray()[^1]!.GetValue<string>().Split(';')[0],
                "eba" => SameAmounts(want.GetValue<string>(), got.GetValue<string>()),
                _ => JsonNode.DeepEquals(want, got),
            };
            Assert.True(same, $"{where}: {key} is {got.ToJsonString()}, recorded {want.ToJsonString()}");
        }
    }

    private static bool SameAmounts(string want, string got)
    {
        var wanted = want.Split(';').Select(Number).ToList();
        var gotten = got.Split(';').Select(Number).ToList();
        return wanted.SequenceEqual(gotten);
    }

    private static decimal Number(string text) => decimal.Parse(text, NumberStyles.Float, CultureInfo.InvariantCulture);

    // ---------------------------------------------------------------------------------------------------------------------
    // What a recorded frame drew, as the draws the rules make (level 5's tables)
    // ---------------------------------------------------------------------------------------------------------------------

    private static int[] Spin(JsonObject frame, List<JsonObject> recorded)
    {
        var draws = new List<int>();
        var matrix = Symbols(frame["mx"]!);
        for (var at = 0; at < matrix.Length; at++)
        {
            draws.Add(IndexOf(at / 3 is 0 or 4 ? Level.Edge : Level.Middle, matrix[at]));
        }

        var scatters = frame["s0"]?.AsArray().Select(cell => cell!.GetValue<string>().Split(';')).ToList() ?? [];
        foreach (var scatter in scatters)
        {
            draws.Add(IndexOf(Level.ScatterValues, short.Parse(scatter[1], CultureInfo.InvariantCulture)));
        }

        if (matrix.Contains(NaTraSymbols.Wild) && scatters.Count < NaTraSpin.ScattersForOption)
        {
            var opens = frame["bg"] is not null;
            draws.Add(opens ? 0 : 999_999);
            if (opens)
            {
                // The board as the picks revealed it, its last pick's pool the winner; the values left after it in any order.
                var reveals = recorded.Skip(1).Select(pick => (short)pick["bv"]!.GetValue<int>()).ToList();
                var winner = Enum.Parse<JackpotTier>(recorded[^1]["jp"]!.AsArray()[^1]!.GetValue<string>().Split(';')[0].Split('_')[2], ignoreCase: true);
                draws.Add(IndexOf(Level.PickWinners, (short)winner));
                var rest = Level.PickBoard.ToList();
                foreach (var value in reveals)
                {
                    rest.Remove(value);
                }

                draws.AddRange(Shuffle(Level.PickBoard, [.. reveals, .. rest]));
            }
        }

        return [.. draws];
    }

    private static int[] FreeSpin(JsonObject frame)
    {
        var matrix = Symbols(frame["mx"]!);
        var draws = matrix.Select(symbol => IndexOf(Level.Free, symbol)).ToList();
        var spirits = matrix.Count(symbol => symbol == NaTraSymbols.Spirit);
        if (frame["jp"] is not null)
        {
            draws.Add(0);
        }
        else
        {
            draws.AddRange(Enumerable.Repeat(999_999, spirits));
        }

        return [.. draws];
    }

    private static int[] TopUpSpin(JsonObject frame, TopUpState before)
    {
        var greens = Cells(frame["s1"]).Except(before.Greens.Select(fire => fire.Index)).ToHashSet();
        var blues = Cells(frame["s2"]).Except(before.Blues.Select(fire => fire.Index)).ToHashSet();
        var mx = frame["mx"]!.AsArray().Select(cell => cell!.GetValue<string>()).ToArray();
        var draws = new List<int>();
        for (var cell = 0; cell < 15; cell++)
        {
            if (before.Holds(cell))
            {
                continue;
            }

            var landing = greens.Contains(cell) ? TopUpLanding.Green
                : blues.Contains(cell) ? TopUpLanding.Blue
                : mx[cell] == "J" ? TopUpLanding.PlusSpin
                : TopUpLanding.Nothing;
            draws.Add(IndexOf(Level.TopUpCell, (short)landing));
        }

        return [.. draws];
    }

    private static IEnumerable<int> Cells(JsonNode? list) =>
        list?.AsArray().Select(cell => int.Parse(cell!.GetValue<string>().Split(';')[0], CultureInfo.InvariantCulture)) ?? [];

    private static short[] Symbols(JsonNode mx) =>
        [.. mx.AsArray().Select(name => NaTraSymbols.Parse(name!.GetValue<string>()) ?? throw new ArgumentException(name!.GetValue<string>()))];

    private static int IndexOf(WeightedSymbols table, short symbol)
    {
        var at = 0;
        foreach (var (candidate, weight) in table.Weights)
        {
            if (candidate == symbol)
            {
                return at;
            }

            at += weight;
        }

        throw new ArgumentException($"The table holds no {symbol}.", nameof(symbol));
    }

    // The draws of a Fisher–Yates shuffle (from the last place down) that turn start into target.
    private static List<int> Shuffle(IReadOnlyList<short> start, short[] target)
    {
        var values = start.ToArray();
        var draws = new List<int>();
        for (var at = values.Length - 1; at > 0; at--)
        {
            var other = Array.IndexOf(values, target[at], 0, at + 1);
            draws.Add(other);
            (values[at], values[other]) = (values[other], values[at]);
        }

        return draws;
    }

    private static Cc30SlotStep Play(int[] draws, Func<IRandomSource, Cc30SlotStep> play)
    {
        var random = new Exactly(draws);
        var step = play(random);
        Assert.Equal(draws.Length, random.Taken);
        return step;
    }

    private sealed class Exactly(int[] draws) : IRandomSource
    {
        public int Taken { get; private set; }

        public int NextBelow(int exclusiveMax)
        {
            Assert.True(Taken < draws.Length, "The rules drew more than the frame holds.");
            var draw = draws[Taken++];
            Assert.InRange(draw, 0, exclusiveMax - 1);
            return draw;
        }
    }
}
