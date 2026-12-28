using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Games.Slots;
using Games.Slots.Cc30;
using Games.Slots.NguLong;
using Platform.GameHost.Games.Slots.Cc30;
using Platform.GameHost.Games.Slots.NguLong;
using Platform.Infrastructure.Games.Slots.Cc30;
using static Games.Slots.NguLong.NguLongSymbols;

namespace Platform.GameHost.Tests.Slots;

/// <summary>
/// Golden frames (docs/cong/go88/HOP-DONG-NGU-LONG.md §5): the four sessions the vendor's server played for Ngũ Long's tutorial
/// (ktek_slot_9987/_frompack/TutorialData9987.json, copied byte for byte), played again through <see cref="NguLongGame"/> from their
/// recorded boards and framed by <see cref="NguLongFrames"/> — which must write every key that server wrote, with the same value, and
/// no other, save the keys no live step sends: the trial's (<c>trialJpl</c>, <c>trialJplWin</c>, <c>wallet</c>, <c>rt</c>) and the
/// tutorial's (<c>enableOption</c>, <c>isFinishedTutorial</c>). <c>isTrialMode</c> is told apart and checked for itself: false on
/// every live frame. A pay line is compared in any order.
///
/// The fourth session is the whole machine: a paid spin of three Scatters, a pick of Kim Long (ten spins), its ten free spins — the
/// eighth of them a retrigger — then a pick of Lục Long (six more) and its six, the last popping the GRAND.
/// </summary>
public sealed class NguLongFramesTests
{
    private const string Sha256 = "04197758f305f0be1b3da3833d74950bbc6cf7ebf5fa6a011ba7e41ae174e3ea";
    private const string UserId = "bot_user2000";

    private static readonly NguLongFrames Frames = new();

    private static readonly byte[] Bytes = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Slots", "TutorialData9987.json"));

    /// <summary>The recording: four sessions, each a list of the frames the server pushed.</summary>
    private static readonly JsonObject[][] Recorded =
        [.. JsonNode.Parse(Bytes)!.AsArray().Select(session =>
            session!.AsArray().Select(frame => frame!["9987"]!["data"]!.AsObject()).ToArray())];

    /// <summary>Keys no live step sends: the trial's own and the tutorial's.</summary>
    /// <summary>The last entry of every recorded <c>trialJpl</c>: the server's clock, not a pool ("snT;1604567930027").</summary>
    private const string Stamp = "snT";

    private static readonly HashSet<string> NotSent =
        new(StringComparer.Ordinal) { "trialJpl", "trialJplWin", "wallet", "rt", "enableOption", "isFinishedTutorial" };

    [Fact]
    public void The_recording_is_the_clients_own_file_byte_for_byte()
    {
        Assert.Equal(Sha256, Convert.ToHexStringLower(SHA256.HashData(Bytes)));
        Assert.Equal([1, 1, 1, 19], Recorded.Select(session => session.Length));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void A_recorded_session_is_framed_key_for_key_as_the_vendors_server_framed_it(int at)
    {
        var recorded = Recorded[at];
        var paid = recorded[0];

        // The recording's betId is this ladder's own, two characters: the bet level's key then the extra level (CoinBet.Id).
        var bet = NguLongGame.Ladder.Of(paid["betId"]!.GetValue<string>())!.Value;
        var publicId = Guid.Parse(paid["id"]!.GetValue<string>());

        var spin = NguLongSpin.Read(false, Grid(paid, "normalGameMatrix", free: false), Multiplier(paid), Marks(paid, "subSym", free: false));
        var step = NguLongGame.Opened(bet, spin, OutcomeSource.Drawn);
        var session = NguLongGame.Read(step.State);
        var sessionWon = Framed(at, paid, bet, publicId, PlayCommand.NormalSpin, step, 0);

        for (var version = 1; version < recorded.Length; version++)
        {
            var frame = recorded[version];
            var command = CommandOf(frame);
            step = command switch
            {
                // A plain dragon is the pick itself: no draw is made, which is why a source that refuses to draw gets through.
                PlayCommand.FreeSpinOption => NguLongGame.Picked(session, frame["lastEvent"]!["freeSpinOptionResult"]!["fgoi"]!.GetValue<int>(), Never.Source)!,
                _ => NguLongGame.FreeSpun(
                    session,
                    NguLongSpin.Read(true, Grid(frame, "freeGameMatrix", free: true), Multiplier(frame), Marks(frame, "fSubSym", free: true))),
            };
            session = NguLongGame.Read(step.State);
            sessionWon = Framed(at, frame, bet, publicId, command, step, sessionWon);
        }

        Assert.Equal(recorded[^1]["isFinished"]!.GetValue<bool>(), session.Phase == NguLongPhase.Finished);
    }

    /// <summary>
    /// 🔴 The pools the vendor's server fed, in the two keys the comparison above leaves out, say the pools are the EXTRA bet's:
    /// sessions 0 and 1 are staked "41" — bet level 4, extra level 1 — and moved FDRAGON_JP_1_GRAND and _1_MAJOR; sessions 2 and 3
    /// are staked "52" and moved FDRAGON_JP_2_*. The level in the key follows the SECOND character of betId, not the first, at two
    /// different bet levels, which is <see cref="NguLongGame.PoolBet"/>. The amounts say the share each takes: on a 50,000 bet the
    /// GRAND took 500 and the MAJOR 250 (100 and 50 parts of ten thousand), and on a 500,000 bet 5,000 and 2,500.
    /// </summary>
    [Fact]
    public void The_recorded_trial_pools_are_keyed_by_the_extra_bet_and_fed_one_and_a_half_percent()
    {
        var moved = new List<(string Bet, string Key, long By)>();
        var held = new Dictionary<string, long>(StringComparer.Ordinal);
        foreach (var session in Recorded)
        {
            foreach (var frame in session)
            {
                var betId = frame["betId"]!.GetValue<string>();
                foreach (var entry in frame["trialJpl"]!.AsArray())
                {
                    var text = entry!.GetValue<string>().Split(';');
                    if (text[0] == Stamp)
                    {
                        continue;
                    }

                    var amount = (long)decimal.Parse(text[1], System.Globalization.CultureInfo.InvariantCulture);
                    if (held.TryGetValue(text[0], out var before) && amount != before)
                    {
                        moved.Add((betId, text[0], amount - before));
                    }

                    held[text[0]] = amount;
                }
            }
        }

        Assert.NotEmpty(moved);
        Assert.All(moved, entry => Assert.StartsWith(NguLongFrames.Prefix + entry.Bet[1] + "_", entry.Key, StringComparison.Ordinal));
        Assert.Equal(
            [("41", "FDRAGON_JP_1_GRAND", 500L), ("41", "FDRAGON_JP_1_MAJOR", 250L),
             ("52", "FDRAGON_JP_2_GRAND", 5_000L), ("52", "FDRAGON_JP_2_MAJOR", 2_500L)],
            moved.Where(entry => entry.By > 0).Distinct().OrderBy(entry => entry.Bet, StringComparer.Ordinal).ThenBy(entry => entry.Key, StringComparer.Ordinal).ToList());
    }

    /// <summary>The join's extendData: two ladders, one entry a level, keyed 1 to 5 — the client keys an entry by the FIRST character
    /// of its key (Director9987.js:63-81), so a ladder of all twenty-five bets would leave five entries standing and lose the rest.
    /// <c>mBet</c> is Config9987.js STEPS, <c>eBet</c> its EXTRA_BET_STEPS; the client reads the second on every spin click
    /// (MainGameWriter9987.js:508-513), so a join without it throws there. Ngũ Long carries nothing between sessions.</summary>
    [Fact]
    public void The_join_tells_the_five_bet_levels_and_the_five_extra_levels_keyed_one_to_five_and_nothing_else()
    {
        var extend = ((ICc30SlotFrames)Frames).Extend(new Cc30SlotCarries(new Dictionary<int, string>()));
        Assert.Equal(["mBet", "eBet"], extend.Select(entry => entry.Key));
        Assert.Equal("1;250,2;2500,3;10000,4;50000,5;250000", extend["mBet"]!.GetValue<string>());
        Assert.Equal("1;1,2;2,3;4,4;6,5;10", extend["eBet"]!.GetValue<string>());
    }

    /// <summary>An open session resumed: the paid board, the free spins left, the dragon in play and the last free board.</summary>
    [Fact]
    public void An_open_session_is_resumed_from_its_boards_its_spins_left_and_its_dragon()
    {
        var recorded = Recorded[3];
        var bet = NguLongGame.Ladder.Of(recorded[0]["betId"]!.GetValue<string>())!.Value;
        var publicId = Guid.Parse(recorded[0]["id"]!.GetValue<string>());
        var step = NguLongGame.Opened(
            bet,
            NguLongSpin.Read(false, Grid(recorded[0], "normalGameMatrix", free: false), Multiplier(recorded[0]), Marks(recorded[0], "subSym", free: false)),
            OutcomeSource.Drawn);
        step = NguLongGame.Picked(NguLongGame.Read(step.State), 6, Never.Source)!;
        step = NguLongGame.FreeSpun(
            NguLongGame.Read(step.State),
            NguLongSpin.Read(true, Grid(recorded[2], "freeGameMatrix", free: true), Multiplier(recorded[2]), Marks(recorded[2], "fSubSym", free: true)));

        var resumed = Frames.Resume(
            new Cc30OpenSession(1, publicId, bet.BetLevel, bet.ExtraLevel, 3, PlayCommand.FreeSpin, step.State, step.Won),
            UserId);

        Assert.Equal(recorded[2]["normalGameMatrix"]!.ToJsonString(), resumed["normalGameMatrix"]!.ToJsonString());
        Assert.Equal(recorded[2]["freeGameMatrix"]!.ToJsonString(), resumed["freeGameMatrix"]!.ToJsonString());
        Assert.Equal((10, 9), (resumed["freeGameTotal"]!.GetValue<int>(), resumed["freeGameRemain"]!.GetValue<int>()));
        Assert.Equal(recorded[2]["extend"]!.ToJsonString(), resumed["extend"]!.ToJsonString());
        Assert.False(resumed["isFinished"]!.GetValue<bool>());
        Assert.Null(resumed["commandId"]);

        // The free spin it stands on, as its step told it: one result, or the client's formatData throws and the scene stays dead.
        var stood = Assert.Single(resumed["lastEvent"]!.AsObject());
        Assert.Equal("freeGameResult", stood.Key);
        var told = recorded[2]["lastEvent"]!["freeGameResult"]!.AsObject();
        Assert.Equal(told.Select(entry => entry.Key).Order(StringComparer.Ordinal), stood.Value!.AsObject().Select(entry => entry.Key).Order(StringComparer.Ordinal));
        Assert.Equal(told["matrix"]!.ToJsonString(), stood.Value!["matrix"]!.ToJsonString());
    }

    /// <summary>
    /// A session that still owes its dragon is resumed on its paid spin: the one result of its <c>lastEvent</c>. The choice is told by
    /// <c>extend.fsor</c> alone, never by a <c>freeSpinOptionResult</c>, which is the answer to a pick nobody has made.
    /// </summary>
    [Fact]
    public void An_open_session_that_owes_its_dragon_is_resumed_on_its_paid_spin()
    {
        var paid = Recorded[3][0];
        var bet = NguLongGame.Ladder.Of(paid["betId"]!.GetValue<string>())!.Value;
        var step = NguLongGame.Opened(
            bet,
            NguLongSpin.Read(false, Grid(paid, "normalGameMatrix", free: false), Multiplier(paid), Marks(paid, "subSym", free: false)),
            OutcomeSource.Drawn);

        var resumed = Frames.Resume(
            new Cc30OpenSession(1, Guid.Parse(paid["id"]!.GetValue<string>()), bet.BetLevel, bet.ExtraLevel, 1, PlayCommand.NormalSpin, step.State, step.Won),
            UserId);

        Assert.Equal(1, resumed["extend"]!["fsor"]!.GetValue<int>());
        var stood = Assert.Single(resumed["lastEvent"]!.AsObject());
        Assert.Equal("normalGameResult", stood.Key);
        Assert.Equal(paid["normalGameMatrix"]!.ToJsonString(), stood.Value!["matrix"]!.ToJsonString());
        Assert.Equal(paid["normalGameWinAmount"]?.GetValue<long>(), stood.Value!["wAmt"]?.GetValue<long>());
        Assert.Null(stood.Value!["jpInfo"]);
    }

    /// <summary>Frames the step and gives back the session's running total, the pool of a pop counted in.</summary>
    private static long Framed(int at, JsonObject recorded, CoinBet bet, Guid publicId, PlayCommand command, Cc30SlotStep step, long before)
    {
        var jackpot = recorded["winJackpotAmount"]?.GetValue<long>() ?? 0;
        var tier = NguLongGame.ReadShown(step.Shown).Spin?.Pops;
        Assert.Equal(jackpot > 0, tier is not null);
        var sessionWon = checked(before + step.Won + jackpot);
        var played = new Cc30SlotPlayed(
            1,
            publicId,
            NguLongGame.Gid,
            bet.BetLevel,
            bet.ExtraLevel,
            recorded["version"]!.GetValue<int>(),
            recorded["commandId"]!.GetValue<string>(),
            command,
            step.Shown,
            step.Won,
            tier,
            jackpot,
            0,
            sessionWon,
            recorded["isFinished"]!.GetValue<bool>());
        AssertFramed(recorded, Frames.Step(played, UserId), publicId, $"session {at} v {played.Version}");
        return sessionWon;
    }

    private static void AssertFramed(JsonObject recorded, JsonObject ours, Guid publicId, string where)
    {
        var expected = recorded.Select(entry => entry.Key).Where(key => !NotSent.Contains(key)).Order(StringComparer.Ordinal).ToList();
        var actual = ours.Select(entry => entry.Key).Order(StringComparer.Ordinal).ToList();
        Assert.True(expected.SequenceEqual(actual), $"{where}: keys {string.Join(',', actual)}, recorded {string.Join(',', expected)}");
        Assert.Equal(UserId, ours["userId"]!.GetValue<string>());
        Assert.False(ours["isTrialMode"]!.GetValue<bool>(), $"{where}: a live frame is no trial");

        // 🔴 The canned file is not one capture: every frame of all four sessions carries the SAME commandId, and session 3 changes
        // its id at version 2 while its version keeps counting 1, 2, 3 ... 19 and isFinished stays false — one session by every other
        // sign. So the id is checked for itself, against the session being replayed, not against the recording's two.
        Assert.Equal(publicId.ToString("D"), ours["id"]!.GetValue<string>());
        Assert.True(Guid.TryParse(recorded["id"]!.GetValue<string>(), out _), $"{where}: the recording's id is a guid");
        foreach (var key in expected.Where(key => key is not ("isTrialMode" or "id")))
        {
            var want = recorded[key]!;
            var got = ours[key]!;
            var same = key switch
            {
                "normalGamePayLines" or "freeGamePayLines" => Lines(want).SequenceEqual(Lines(got)),
                "lastEvent" => Event(want, got),
                _ => JsonNode.DeepEquals(want, got),
            };
            Assert.True(same, $"{where}: {key} is {got.ToJsonString()}, recorded {want.ToJsonString()}");
        }
    }

    /// <summary>The step's own event: its one result, key for key, its pay lines in any order.</summary>
    private static bool Event(JsonNode want, JsonNode got)
    {
        var theirs = want.AsObject().Single(entry => entry.Key != "commandId");
        var mine = got.AsObject().Single(entry => entry.Key != "commandId");
        if (theirs.Key != mine.Key || !JsonNode.DeepEquals(want["commandId"], got["commandId"]))
        {
            return false;
        }

        var left = theirs.Value!.AsObject();
        var right = mine.Value!.AsObject();
        return left.Select(entry => entry.Key).Order(StringComparer.Ordinal).SequenceEqual(right.Select(entry => entry.Key).Order(StringComparer.Ordinal))
            && left.All(entry => entry.Key == "pLines"
                ? Lines(entry.Value!).SequenceEqual(Lines(right[entry.Key]!))
                : JsonNode.DeepEquals(entry.Value, right[entry.Key]));
    }

    private static IEnumerable<string> Lines(JsonNode list) =>
        list.AsArray().Select(line => line!.GetValue<string>()).Order(StringComparer.Ordinal);

    /// <summary>Which command the frame is of: the one result its lastEvent carries.</summary>
    private static PlayCommand CommandOf(JsonObject frame) =>
        frame["lastEvent"]!.AsObject().Single(entry => entry.Key != "commandId").Key switch
        {
            "normalGameResult" => PlayCommand.NormalSpin,
            "freeSpinOptionResult" => PlayCommand.FreeSpinOption,
            "freeGameResult" => PlayCommand.FreeSpin,
            var other => throw new InvalidOperationException($"The recording has no command for {other}."),
        };

    /// <summary>
    /// The multiplier the spin's wild carried: <c>nwm</c> where a way took it, else 1. A wild that no way took is never told (the
    /// client would have nothing to show it on), so the recording cannot say what it was and 1 frames the same.
    /// </summary>
    private static int Multiplier(JsonObject frame) =>
        frame["lastEvent"]!.AsObject().Single(entry => entry.Key != "commandId").Value!["nwm"]?.GetValue<int>() ?? 1;

    /// <summary>The names the frames carry back to the symbols they stand for: NguLongSymbols.NameOf read the other way.</summary>
    private static readonly Dictionary<string, short> Symbols = Enumerable.Range(Phoenix, Wild)
        .ToDictionary(symbol => NameOf((short)symbol), symbol => (short)symbol, StringComparer.Ordinal);

    /// <summary>
    /// A recorded board as the rules hold it: the wire PACKS the cells reel by reel (eighteen on a free board of [3, 4, 4, 4, 3]),
    /// the rules keep a rectangle of the tallest reel's rows with 0 where a reel has no cell.
    /// </summary>
    private static short[] Grid(JsonObject frame, string key, bool free)
    {
        var packed = frame[key]!.AsArray().Select(cell => Symbols[cell!.GetValue<string>()]).ToArray();
        var reelRows = free ? FreeReelRows : NguLongSpin.PaidReelRows;
        var rows = free ? FreeRows : Rows;
        var cells = new short[Reels * rows];
        var read = 0;
        for (var reel = 0; reel < Reels; reel++)
        {
            for (var row = 0; row < reelRows[reel]; row++)
            {
                cells[(reel * rows) + row] = packed[read++];
            }
        }

        Assert.Equal(packed.Length, read);
        return cells;
    }

    /// <summary>Where the jackpot symbol landed, read back from the packed cells the wire names (<c>subSym</c>, <c>fSubSym</c>).</summary>
    private static int[] Marks(JsonObject frame, string key, bool free)
    {
        var reelRows = free ? FreeReelRows : NguLongSpin.PaidReelRows;
        var rows = free ? FreeRows : Rows;
        var rectangle = new List<int>();
        var at = 0;
        for (var reel = 0; reel < Reels; reel++)
        {
            for (var row = 0; row < reelRows[reel]; row++)
            {
                rectangle.Add((reel * rows) + row);
                at++;
            }
        }

        Assert.Equal(rectangle.Count, at);
        return [.. (frame["extend"]![key]?.AsArray() ?? []).Select(cell => rectangle[cell!.GetValue<int>()])];
    }

    /// <summary>A source that refuses to draw: what the replay of a recorded session must never need.</summary>
    private sealed class Never : IRandomSource
    {
        public static IRandomSource Source { get; } = new Never();

        public int NextBelow(int exclusiveMax) =>
            throw new InvalidOperationException("A recorded session is replayed from its own boards: nothing here is drawn.");
    }
}
