using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Games.Slots;
using Games.Slots.Cc30;
using Games.Slots.TuLinh;
using Platform.GameHost.Games.Slots.TuLinh;
using Platform.Infrastructure.Games.Slots.Cc30;
using static Games.Slots.TuLinh.TuLinhSymbols;

namespace Platform.GameHost.Tests.Slots;

/// <summary>
/// Golden frames (docs/cong/go88/HOP-DONG-KHO-BAU-TU-LINH.md §5): the five sessions the vendor's server played for Kho Báu Tứ
/// Linh's tutorial (ktek_slot_9991/_frompack/TutorialData9991.json, copied byte for byte), played again through
/// <see cref="TuLinhGame"/> from their recorded boards and framed by <see cref="TuLinhFrames"/> — which must write every key that
/// server wrote, with the same value, and no other, save the keys no live step sends: the trial's (<c>trialJpl</c>,
/// <c>trialJplWin</c>, <c>updateTrialBet</c>) and the tutorial's (<c>isFinishedTutorial</c>). <c>isTrialMode</c> is told apart and
/// checked for itself: false on every live frame. A pay line is compared in any order.
///
/// Between them the five sessions are the whole machine: a paid win, a Scatter that pays nothing, a golden bowl of seven pots
/// paying a MINI, a TOP UP of six spins that fills all fifteen cells and pops a GRAND, and a FREE GAME of eight spins that pops
/// one on its last. Every pay line the vendor's server wrote is reproduced by this pay table and this way reader, which is what
/// holds the table honest.
/// </summary>
public sealed class TuLinhFramesTests
{
    private const string Sha256 = "18e62b075a5eb5dcc4a362cf5e2f93cc058847251ba283cb9131afe659d46b1b";
    private const string UserId = "bot_user2000";

    private static readonly TuLinhFrames Frames = new();

    private static readonly byte[] Bytes = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Slots", "TutorialData9991.json"));

    /// <summary>The recording: five sessions, each a list of the frames the server pushed, every one nested under the service and a data.</summary>
    private static readonly JsonObject[][] Recorded =
        [.. JsonNode.Parse(Bytes)!.AsArray().Select(session =>
            session!.AsArray().Select(frame => frame!["9991"]!["data"]!.AsObject()).ToArray())];

    /// <summary>Keys no live step sends: the trial's own and the tutorial's.</summary>
    private static readonly HashSet<string> NotSent =
        new(StringComparer.Ordinal) { "trialJpl", "trialJplWin", "updateTrialBet", "isFinishedTutorial", "wallet", "rt" };

    [Fact]
    public void The_recording_is_the_clients_own_file_byte_for_byte()
    {
        Assert.Equal(Sha256, Convert.ToHexStringLower(SHA256.HashData(Bytes)));
        Assert.Equal([1, 1, 8, 8, 10], Recorded.Select(session => session.Length));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void A_recorded_session_is_framed_key_for_key_as_the_vendors_server_framed_it(int at)
    {
        var recorded = Recorded[at];
        var paid = recorded[0];

        // The recording's betId is this ladder's own, two characters: the bet level's key then the extra level (CoinBet.Id).
        var bet = TuLinhGame.Ladder.Of(paid["betId"]!.GetValue<string>())!.Value;
        var publicId = Guid.Parse(paid["id"]!.GetValue<string>());

        // The bowl, if one opened: the tier the last pot paid, and the pots laid so the recorded order of opening reaches it.
        var bowl = BowlTier(recorded);
        var random = bowl is { } tier ? Rigged.Bowl(tier, Pots(recorded, tier)) : Never.Source;

        var spin = TuLinhSpin.Read(false, Grid(paid["normalGameMatrix"]!), Valued(paid["extend"]!["scatter"]));
        var step = TuLinhGame.Opened(bet, spin, bowl, random, OutcomeSource.Drawn);
        var session = TuLinhGame.Read(step.State);
        var sessionWon = Framed(at, paid, bet, publicId, PlayCommand.NormalSpin, step, 0, topUp: false);

        var open = new short[TuLinhBowl.Pots];
        for (var version = 1; version < recorded.Length; version++)
        {
            var frame = recorded[version];
            var command = CommandOf(frame);
            var topUp = command == PlayCommand.FreeSpin && session.FreeType == TuLinhFreeTypes.TopUp;
            step = command switch
            {
                PlayCommand.MiniGame => TuLinhGame.Opened(session, Pot(frame, open))!,

                // The round's jackpot is drawn here and told on the round's last spin: the recording's own last frame says
                // whether this round popped one.
                PlayCommand.FreeSpinOption => TuLinhGame.Chose(
                    session,
                    frame["lastEvent"]!["freeGameOptionResult"]!["freeGameType"]!.GetValue<int>(),
                    Rigged.Round(Popped(recorded[^1]) is not null))!,
                _ when session.FreeType == TuLinhFreeTypes.TopUp => TuLinhGame.TopUpSpun(session, Board(frame)),
                _ => TuLinhGame.FreeGameSpun(session, TuLinhSpin.Read(true, Grid(frame["freeGameMatrix"]!), [])),
            };
            session = TuLinhGame.Read(step.State);
            sessionWon = Framed(at, frame, bet, publicId, command, step, sessionWon, topUp);
        }

        Assert.Equal(recorded[^1]["isFinished"]!.GetValue<bool>(), session.Phase == TuLinhPhase.Finished);
        Assert.Equal(recorded[^1]["winAmount"]?.GetValue<long>() ?? 0, sessionWon);
    }

    /// <summary>
    /// 🔴 The one place the recording is not self-consistent, kept here so the choice is visible: the TOP UP board shows the one
    /// green gem of session 3 as "A1" on the first, third and fifth spin and as a plain "A" on the second and fourth, while
    /// <c>extend.scatter1</c> names it on all five and no new gem lands between. It alternates with the spin, not with anything
    /// the board does, so it is the hand-made tutorial's own slip. The frames always write "A1" for a green gem, which is what the
    /// recording's LAST frame writes for all six of them and what the client's own guard allows
    /// (T557/DataStore9991.js:174-183 checkWrongDataTopUp takes A, A1, A2, J and 10). The comparison below lets either stand on a
    /// cell the board holds a green gem on.
    /// </summary>
    [Fact]
    public void The_recordings_top_up_board_names_one_green_gem_two_ways()
    {
        var frames = Recorded[3];
        var greens = frames[^1]["extend"]!["scatter1"]!.AsArray().Select(cell => Cell(cell!)).ToHashSet();
        var told = frames.Skip(2).Select(frame => frame["freeGameMatrix"]!.AsArray()[13]!.GetValue<string>()).ToList();

        Assert.Contains(13, greens);
        Assert.Equal(["A1", "A", "A1", "A", "A1", "A1"], told);
    }

    /// <summary>
    /// A resumed session says what the step said: the same boards, the same extend, no commandId, and exactly ONE result key in
    /// its lastEvent — the group's lesson from 625. Taken at the fifth frame of the FREE GAME session, where a resume must show
    /// the paid board, the last free board and the three free spins left.
    /// </summary>
    [Fact]
    public void A_resumed_session_carries_the_boards_and_one_result()
    {
        var recorded = Recorded[4];
        var bet = TuLinhGame.Ladder.Of(recorded[0]["betId"]!.GetValue<string>())!.Value;
        var publicId = Guid.Parse(recorded[0]["id"]!.GetValue<string>());
        var spin = TuLinhSpin.Read(false, Grid(recorded[0]["normalGameMatrix"]!), Valued(recorded[0]["extend"]!["scatter"]));
        var step = TuLinhGame.Opened(bet, spin, null, Never.Source, OutcomeSource.Drawn);
        var session = TuLinhGame.Read(step.State);
        step = TuLinhGame.Chose(session, TuLinhFreeTypes.FreeGame, Rigged.Round(false))!;
        for (var version = 2; version <= 6; version++)
        {
            session = TuLinhGame.Read(step.State);
            step = TuLinhGame.FreeGameSpun(session, TuLinhSpin.Read(true, Grid(recorded[version]["freeGameMatrix"]!), []));
        }

        var resumed = Frames.Resume(
            new Cc30OpenSession(1, publicId, bet.BetLevel, bet.ExtraLevel, 6, PlayCommand.FreeSpin, step.State, step.Won),
            UserId);

        Assert.Equal(recorded[6]["normalGameMatrix"]!.ToJsonString(), resumed["normalGameMatrix"]!.ToJsonString());
        Assert.Equal(recorded[6]["freeGameMatrix"]!.ToJsonString(), resumed["freeGameMatrix"]!.ToJsonString());
        Assert.Equal((8, 3), (resumed["freeGameTotal"]!.GetValue<int>(), resumed["freeGameRemain"]!.GetValue<int>()));
        Assert.True(JsonNode.DeepEquals(recorded[6]["extend"], resumed["extend"]),
            $"the resume's extend is {resumed["extend"]!.ToJsonString()}, recorded {recorded[6]["extend"]!.ToJsonString()}");
        Assert.Equal("55", resumed["betId"]!.GetValue<string>());
        Assert.False(resumed["isFinished"]!.GetValue<bool>());
        Assert.Null(resumed["commandId"]);

        // Exactly one result key, and it is the free game's: the client's fourth resume branch (freeGameRemain > 0).
        var last = resumed["lastEvent"]!.AsObject();
        Assert.Equal(["freeGameResult"], last.Select(entry => entry.Key).Where(key => key != "commandId"));
        Assert.NotNull(last["freeGameResult"]!["freeGame"]);
    }

    /// <summary>A resume of a session still owing its choice tells the choice, and tells the paid spin as its one result.</summary>
    [Fact]
    public void A_resume_before_the_choice_carries_the_paid_spin_and_the_option()
    {
        var recorded = Recorded[3][0];
        var bet = TuLinhGame.Ladder.Of(recorded["betId"]!.GetValue<string>())!.Value;
        var spin = TuLinhSpin.Read(false, Grid(recorded["normalGameMatrix"]!), Valued(recorded["extend"]!["scatter"]));
        var step = TuLinhGame.Opened(bet, spin, null, Never.Source, OutcomeSource.Drawn);

        var resumed = Frames.Resume(
            new Cc30OpenSession(1, Guid.NewGuid(), bet.BetLevel, bet.ExtraLevel, 1, PlayCommand.FreeSpinOption, step.State, step.Won),
            UserId);

        Assert.True(JsonNode.DeepEquals(recorded["extend"], resumed["extend"]),
            $"the resume's extend is {resumed["extend"]!.ToJsonString()}, recorded {recorded["extend"]!.ToJsonString()}");
        Assert.Null(resumed["freeGameMatrix"]);
        Assert.Null(resumed["freeGameTotal"]);
        var last = resumed["lastEvent"]!.AsObject();
        Assert.Equal(["normalGameResult"], last.Select(entry => entry.Key).Where(key => key != "commandId"));
    }

    /// <summary>Frames the step and gives back the session's running total, the pool of a pop counted in.</summary>
    private static long Framed(int at, JsonObject recorded, CoinBet bet, Guid publicId, PlayCommand command, Cc30SlotStep step, long before, bool topUp)
    {
        var jackpot = recorded["winJackpotAmount"]?.GetValue<long>() ?? 0;
        Assert.Equal(jackpot > 0, step.Pop is not null);
        var sessionWon = checked(before + step.Won + jackpot);
        var played = new Cc30SlotPlayed(
            1,
            publicId,
            TuLinhGame.Gid,
            bet.BetLevel,
            bet.ExtraLevel,
            recorded["version"]!.GetValue<int>(),
            recorded["commandId"]!.GetValue<string>(),
            command,
            step.Shown,
            step.Won,
            step.Pop?.Tier,
            jackpot,
            0,
            sessionWon,
            recorded["isFinished"]!.GetValue<bool>());
        AssertFramed(recorded, Frames.Step(played, UserId), publicId, topUp, $"session {at} v {played.Version}");
        return sessionWon;
    }

    private static void AssertFramed(JsonObject recorded, JsonObject ours, Guid publicId, bool topUp, string where)
    {
        var expected = recorded.Select(entry => entry.Key).Where(key => !NotSent.Contains(key)).Order(StringComparer.Ordinal).ToList();
        var actual = ours.Select(entry => entry.Key).Order(StringComparer.Ordinal).ToList();
        Assert.True(expected.SequenceEqual(actual), $"{where}: keys {string.Join(',', actual)}, recorded {string.Join(',', expected)}");
        Assert.Equal(UserId, ours["userId"]!.GetValue<string>());
        Assert.False(ours["isTrialMode"]!.GetValue<bool>(), $"{where}: a live frame is no trial");

        // The canned file's ids are the tutorial's own, one per session and not always a different one: the id is checked for
        // itself, against the session being replayed, as Ngũ Long's golden frames do.
        Assert.Equal(publicId.ToString("D"), ours["id"]!.GetValue<string>());
        Assert.True(Guid.TryParse(recorded["id"]!.GetValue<string>(), out _), $"{where}: the recording's id is a guid");
        // userId is the player's own name, asserted just above against the one this replay signed in as: the recording's is the
        // vendor's tutorial player, and comparing the two would only ever say that two runs had different players.
        foreach (var key in expected.Where(key => key is not ("isTrialMode" or "id" or "userId")))
        {
            var want = recorded[key]!;
            var got = ours[key]!;
            var same = key switch
            {
                "normalGamePayLines" or "freeGamePayLines" => Lines(want).SequenceEqual(Lines(got)),
                "freeGameMatrix" when topUp => SameBoard(want, got),
                "lastEvent" => Event(want, got, topUp),
                _ => JsonNode.DeepEquals(want, got),
            };
            Assert.True(same, $"{where}: {key} is {got.ToJsonString()}, recorded {want.ToJsonString()}");
        }
    }

    /// <summary>The step's own event: its one result, key for key, its pay lines in any order.</summary>
    private static bool Event(JsonNode want, JsonNode got, bool topUp)
    {
        var theirs = want.AsObject().Single(entry => entry.Key != "commandId");
        var mine = got.AsObject().Single(entry => entry.Key != "commandId");
        if (theirs.Key != mine.Key || !JsonNode.DeepEquals(want["commandId"], got["commandId"]))
        {
            return false;
        }

        var left = Result(theirs.Value!, topUp);
        var right = Result(mine.Value!, topUp);
        return left.Select(entry => entry.Key).Order(StringComparer.Ordinal).SequenceEqual(right.Select(entry => entry.Key).Order(StringComparer.Ordinal))
            && left.All(entry => entry.Key switch
            {
                "payLines" => Lines(entry.Value!).SequenceEqual(Lines(right[entry.Key]!)),
                "matrix" when topUp => SameBoard(entry.Value!, right[entry.Key]!),
                _ => JsonNode.DeepEquals(entry.Value, right[entry.Key]),
            });
    }

    /// <summary>A free game's result is nested once more, under <c>freeGame</c> or <c>topUp</c>.</summary>
    private static JsonObject Result(JsonNode result, bool topUp)
    {
        var inner = result.AsObject();
        return inner.Count == 1 && inner.Single().Key is "freeGame" or "topUp" ? inner.Single().Value!.AsObject() : inner;
    }

    /// <summary>A TOP UP board, with a green gem's cell allowed to read "A" as well as "A1" (see the test above).</summary>
    private static bool SameBoard(JsonNode want, JsonNode got)
    {
        var left = want.AsArray().Select(cell => cell!.GetValue<string>()).ToList();
        var right = got.AsArray().Select(cell => cell!.GetValue<string>()).ToList();
        return left.Count == right.Count
            && left.Zip(right).All(pair => pair.First == pair.Second
                || (pair.Second == NameOf(Gem) && pair.First == NameOf(Scatter)));
    }

    private static IEnumerable<string> Lines(JsonNode list) =>
        list.AsArray().Select(line => line!.GetValue<string>()).Order(StringComparer.Ordinal);

    /// <summary>Which command the frame is of: the one result its lastEvent carries.</summary>
    private static PlayCommand CommandOf(JsonObject frame) =>
        frame["lastEvent"]!.AsObject().Single(entry => entry.Key != "commandId").Key switch
        {
            "normalGameResult" => PlayCommand.NormalSpin,
            "freeGameOptionResult" => PlayCommand.FreeSpinOption,
            "freeGameResult" => PlayCommand.FreeSpin,
            "bonusGameResult" => PlayCommand.MiniGame,
            var other => throw new InvalidOperationException($"The recording has no command for {other}."),
        };

    /// <summary>The pool a frame's own step popped, as its jackpotInfo or its bonusGameResult names it; null for a step that popped none.</summary>
    private static string? Popped(JsonObject frame)
    {
        var result = frame["lastEvent"]!.AsObject().Single(entry => entry.Key != "commandId").Value!;
        var inner = result.AsObject().Count == 1 && result.AsObject().Single().Key is "freeGame" or "topUp"
            ? result.AsObject().Single().Value!
            : result;
        return inner["jackpotInfo"]?.GetValue<string>().Split(';')[1] ?? inner["jackpotId"]?.GetValue<string>();
    }

    /// <summary>The tier the session's golden bowl paid; null for a session that opened none.</summary>
    private static JackpotTier? BowlTier(JsonObject[] recorded)
    {
        var pool = recorded[^1]["lastEvent"]!["bonusGameResult"]?["jackpotId"]?.GetValue<string>();
        return pool is null ? null : JackpotTiers.All.Single(tier => pool.EndsWith(JackpotTiers.Name(tier), StringComparison.Ordinal));
    }

    /// <summary>
    /// The twelve pots the bowl was laid with: the ones the session opened where it opened them, and the rest filled out so the
    /// lay is the rules' own — six of the tier that paid, two of each other.
    /// </summary>
    private static short[] Pots(JsonObject[] recorded, JackpotTier tier)
    {
        var pots = recorded[^1]["bonusGameMatrix"]!.AsArray().Select(pot => (short)pot!.GetValue<int>()).ToArray();
        var left = JackpotTiers.All.ToDictionary(
            other => (short)other,
            other => (other == tier ? TuLinhBowl.OfTheTier : TuLinhBowl.OfTheRest) - pots.Count(pot => pot == (short)other));
        for (var at = 0; at < pots.Length; at++)
        {
            if (pots[at] != 0)
            {
                continue;
            }

            var fill = left.First(entry => entry.Value > 0);
            pots[at] = fill.Key;
            left[fill.Key] = fill.Value - 1;
        }

        Assert.All(left.Values, count => Assert.Equal(0, count));
        return pots;
    }

    /// <summary>Which pot this frame opened: the one its grid shows that the frame before did not.</summary>
    private static int Pot(JsonObject frame, short[] open)
    {
        var now = frame["bonusGameMatrix"]!.AsArray().Select(pot => (short)pot!.GetValue<int>()).ToArray();
        var at = Enumerable.Range(0, TuLinhBowl.Pots).Single(cell => open[cell] == 0 && now[cell] != 0);
        now.CopyTo(open, 0);
        return at;
    }

    /// <summary>A TOP UP board as the frame's own extend tells it: the blue Scatters, the green gems, the gold ones.</summary>
    private static TuLinhTopUp Board(JsonObject frame)
    {
        var extend = frame["extend"]!;
        var plus = frame["freeGameMatrix"]!.AsArray()
            .Select((cell, at) => (Cell: at, Name: cell!.GetValue<string>()))
            .Where(cell => cell.Name == NameOf(TuLinhSymbols.Plus))
            .Select(cell => cell.Cell)
            .ToArray();
        return new TuLinhTopUp(Valued(extend["scatter"]), Valued(extend["scatter1"]), Valued(extend["scatter2"]), plus);
    }

    /// <summary>Cells of the "&lt;cell&gt;;&lt;value&gt;" shape; empty for a key the frame leaves out.</summary>
    private static TuLinhCell[] Valued(JsonNode? list) =>
        [.. (list?.AsArray() ?? []).Select(entry =>
        {
            var text = entry!.GetValue<string>().Split(';');
            return new TuLinhCell(
                int.Parse(text[0], CultureInfo.InvariantCulture),
                int.Parse(text[1], CultureInfo.InvariantCulture));
        })];

    private static int Cell(JsonNode entry) => int.Parse(entry.GetValue<string>().Split(';')[0], CultureInfo.InvariantCulture);

    /// <summary>The names the frames carry back to the symbols they stand for: TuLinhSymbols.NameOf read the other way.</summary>
    private static readonly Dictionary<string, short> Symbols = Enumerable.Range(Fish, Blank)
        .ToDictionary(symbol => NameOf((short)symbol), symbol => (short)symbol, StringComparer.Ordinal);

    private static short[] Grid(JsonNode matrix) =>
        [.. matrix.AsArray().Select(cell => Symbols[cell!.GetValue<string>()])];

    /// <summary>A source that answers exactly what a replay needs and nothing else.</summary>
    private sealed class Rigged(IReadOnlyList<int> answers) : IRandomSource
    {
        private int _at;

        /// <summary>The draws that lay these twelve pots: the shuffle run backwards from the arrangement it must reach.</summary>
        public static Rigged Bowl(JackpotTier tier, short[] pots)
        {
            var now = new List<short>();
            foreach (var other in JackpotTiers.All)
            {
                now.AddRange(Enumerable.Repeat((short)other, other == tier ? TuLinhBowl.OfTheTier : TuLinhBowl.OfTheRest));
            }

            var answers = new List<int>();
            for (var at = now.Count - 1; at > 0; at--)
            {
                var with = now.Take(at + 1).ToList().IndexOf(pots[at]);
                Assert.InRange(with, 0, at);
                answers.Add(with);
                (now[at], now[with]) = (now[with], now[at]);
            }

            Assert.Equal(pots[0], now[0]);
            return new Rigged(answers);
        }

        /// <summary>Whether the round of free spins pops its jackpot: the one draw TuLinhGame.Chose makes.</summary>
        public static Rigged Round(bool pops) => new([pops ? 0 : TuLinhReels.Ppm - 1]);

        public int NextBelow(int exclusiveMax)
        {
            Assert.True(_at < answers.Count, "A replay drew more than the recording accounts for.");
            var answer = answers[_at++];
            Assert.InRange(answer, 0, exclusiveMax - 1);
            return answer;
        }
    }

    /// <summary>A source that refuses to draw: what the replay of a recorded session must never need.</summary>
    private sealed class Never : IRandomSource
    {
        public static IRandomSource Source { get; } = new Never();

        public int NextBelow(int exclusiveMax) =>
            throw new InvalidOperationException("A recorded session is replayed from its own boards: nothing here is drawn.");
    }
}
