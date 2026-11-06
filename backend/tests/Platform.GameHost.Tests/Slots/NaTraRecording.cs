using System.Globalization;
using System.Text.Json.Nodes;
using Games.Slots;
using Games.Slots.Cc30;
using Games.Slots.NaTra;

namespace Platform.GameHost.Tests.Slots;

/// <summary>A recorded step and what it drew: its command and argument, and the draws the rules make to play it again.</summary>
internal sealed record RecordedStep(int Session, int At, JsonObject Frame, PlayCommand Command, int Argument, int[] Draws)
{
    public string CommandId => Frame["cId"]!.GetValue<string>();

    public string BetId => Frame["bId"]!.GetValue<string>();
}

/// <summary>
/// Na Tra's tutorial (cc30-natra-9929/scripts/tutorial/TutorialData9929.json: player bo_user1, 2021-10-11), copied byte for byte
/// as Slots/TutorialData9929.json — CI has no client repository. The five sessions the old server played in trial play, every
/// frame as it sent it: a paid frame is the same frame without the trial's keys (docs/HOP-DONG-SLOT-CC30.md §12), and the
/// tutorial's own keys are no server's.
/// </summary>
internal static class NaTraRecording
{
    /// <summary>The client's file's SHA-256 (<c>sha256sum</c> in the client repository).</summary>
    public const string Sha256 = "aad68963b15ee85565de63a4d772d9b000e6c290d2014ce4e5ea4f5e6e5ae9f6";

    public const string UserId = "bo_user1";

    /// <summary>The keys only a trial step's frame carries.</summary>
    public static readonly IReadOnlySet<string> TrialKeys =
        new HashSet<string>(StringComparer.Ordinal) { "bt", "rt", "isTrialMode", "wallet", "trialJpl", "trialJplWin" };

    /// <summary>
    /// The tutorial's own keys, which no server step sends: <c>enableOption</c> locks the choice to the one the tutorial teaches
    /// (FreespinOption9929.ts:150-159), <c>isFinishedTutorial</c> ends the tutorial (TutorialMgr.ts:433).
    /// </summary>
    public static readonly IReadOnlySet<string> TutorialKeys =
        new HashSet<string>(StringComparer.Ordinal) { "enableOption", "isFinishedTutorial" };

    private static readonly NaTraLevel Level = NaTraLevel.Of(5)!;

    public static byte[] Bytes => File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Slots", "TutorialData9929.json"));

    /// <summary>Each session's frames in order: what the file holds under the service, each its <c>data</c>.</summary>
    public static IReadOnlyList<IReadOnlyList<JsonObject>> Sessions { get; } =
    [
        .. JsonNode.Parse(Bytes)!.AsArray().Select(session =>
            (IReadOnlyList<JsonObject>)[.. session!.AsArray().Select(step => step!["9929"]!["data"]!.AsObject())]),
    ];

    /// <summary>
    /// Every recorded step in order, and what it drew, read off its frame — the cells, the Scatters' coins, the reveals, the fires
    /// that landed — as the draws of level 5's tables (a pick's bag index is the weight before the symbol; a shuffle's, the place
    /// it takes the value from), and checked by playing the steps again through the rules, whose board a Luyện Công spin reads.
    /// </summary>
    public static IEnumerable<RecordedStep> Steps()
    {
        var game = new NaTraGame();
        for (var session = 0; session < Sessions.Count; session++)
        {
            var recorded = Sessions[session];
            string? state = null;
            short[]? cells = null;
            for (var at = 0; at < recorded.Count; at++)
            {
                var frame = recorded[at];
                var stateKind = frame["s"]!.GetValue<int>();
                var command = PlayCommand.FreeSpin;
                var argument = 0;
                int[] draws = [];
                if (at == 0)
                {
                    command = PlayCommand.NormalSpin;
                    draws = Spin(frame, recorded);
                }
                else if (stateKind == 3)
                {
                    command = PlayCommand.FreeSpinOption;
                    argument = frame["opt"]!.GetValue<int>();
                }
                else if (stateKind == 2 && frame["opt"]!.GetValue<int>() == 1)
                {
                    draws = FreeSpin(frame);
                }
                else if (stateKind == 2)
                {
                    draws = TopUpSpin(frame, NaTraGame.Read(state!).TopUp!);
                }
                else
                {
                    // A pick: the cell its board shows open that the board before did not.
                    command = PlayCommand.MiniGame;
                    var opened = frame["bMx"]!.AsArray().Select(value => (short)value!.GetValue<int>()).ToArray();
                    var before = cells;
                    argument = Enumerable.Range(0, 15).Single(index => opened[index] != 0 && (before is null || before[index] == 0));
                    cells = opened;
                }

                var random = new Exactly(draws);
                var step = at == 0
                    ? game.Spin(NaTraGame.Ladder.Of(frame["bId"]!.GetValue<string>())!.Value, Cc30SlotLevers.None, random)
                    : game.Advance(state!, command, argument, random);
                Assert.NotNull(step);
                Assert.Equal(draws.Length, random.Taken);
                state = step.State;
                yield return new RecordedStep(session, at, frame, command, argument, draws);
            }

            Assert.Equal(NaTraPhase.Finished, NaTraGame.Read(state!).Phase);
        }
    }

    /// <summary>
    /// Every key the recorded frame has that a frame of this kind carries, the same value; no key the recording does not have.
    /// What cannot be the same is held to its shape: a session's id is ours, the old server's moments (<c>bt</c>, <c>rt</c>) are
    /// not ours, and the trial wallet is the client's (an empty one, as most recorded frames tell). Pools and jackpots are compared
    /// as numbers: the old server wrote some of them the way Java prints a double ("1.00000132E9").
    /// </summary>
    public static void AssertFramed(JsonObject recorded, JsonObject ours, string where, bool trial, string userId = UserId)
    {
        var expected = recorded.Select(entry => entry.Key)
            .Where(key => !TutorialKeys.Contains(key) && (trial || !TrialKeys.Contains(key)))
            .Order(StringComparer.Ordinal)
            .ToList();
        var actual = ours.Select(entry => entry.Key).Order(StringComparer.Ordinal).ToList();
        Assert.True(expected.SequenceEqual(actual), $"{where}: keys {string.Join(',', actual)}, recorded {string.Join(',', expected)}");
        Assert.Equal(userId, ours["uId"]!.GetValue<string>());
        Assert.True(Guid.TryParse(ours["id"]!.GetValue<string>(), out _), $"{where}: id");
        foreach (var key in expected.Where(key => key is not ("id" or "uId")))
        {
            var want = recorded[key]!;
            var got = ours[key]!;
            var same = key switch
            {
                // A step's ways: the client reads them one by one, in no order of its own (SlotUtils.ts:94-108).
                "pl" => Strings(want).Order(StringComparer.Ordinal).SequenceEqual(Strings(got).Order(StringComparer.Ordinal)),
                "jp" or "trialJplWin" => SameEntries(want, got),
                // Every pool: the client reads them into a map (TutorialMgr.ts:451-457).
                "trialJpl" => Pools(want).OrderBy(pool => pool.Key, StringComparer.Ordinal).SequenceEqual(Pools(got).OrderBy(pool => pool.Key, StringComparer.Ordinal)),
                "eba" => SameAmounts(want.GetValue<string>(), got.GetValue<string>()),
                "bt" or "rt" => got is JsonValue clock && clock.TryGetValue<long>(out _),
                "wallet" => got is JsonArray { Count: 0 },
                _ => JsonNode.DeepEquals(want, got),
            };
            Assert.True(same, $"{where}: {key} is {got.ToJsonString()}, recorded {want.ToJsonString()}");
        }

        if (trial)
        {
            // The client reads isT as isTrialMode too, key by key in order (U2:292-298): the later one stands, and must be true.
            var keys = ours.Select(entry => entry.Key).ToList();
            Assert.True(keys.IndexOf("isTrialMode") > keys.IndexOf("isT"), $"{where}: isTrialMode before isT");
        }
    }

    private static IEnumerable<string> Strings(JsonNode list) => list.AsArray().Select(item => item!.GetValue<string>());

    private static bool SameEntries(JsonNode want, JsonNode got) =>
        Pools(want).SequenceEqual(Pools(got));

    private static IEnumerable<KeyValuePair<string, decimal>> Pools(JsonNode list) =>
        Strings(list).Select(entry => entry.Split(';')).Select(parts => KeyValuePair.Create(parts[0], Number(parts[1])));

    private static bool SameAmounts(string want, string got) =>
        want.Split(';').Select(Number).SequenceEqual(got.Split(';').Select(Number));

    private static decimal Number(string text) => decimal.Parse(text, NumberStyles.Float, CultureInfo.InvariantCulture);

    // -----------------------------------------------------------------------------------------------------------------------------
    // What a recorded frame drew, as the draws the rules make (level 5's tables)
    // -----------------------------------------------------------------------------------------------------------------------------

    private static int[] Spin(JsonObject frame, IReadOnlyList<JsonObject> recorded)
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
}

/// <summary>Exactly these draws, in order: one more, or one out of range, fails the test.</summary>
internal sealed class Exactly(IReadOnlyList<int> draws) : IRandomSource
{
    public int Taken { get; private set; }

    public int NextBelow(int exclusiveMax)
    {
        Assert.True(Taken < draws.Count, "The rules drew more than the recording holds.");
        var draw = draws[Taken++];
        Assert.InRange(draw, 0, exclusiveMax - 1);
        return draw;
    }
}
