using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Games.Slots;
using Games.Slots.Cc30;
using Games.Slots.Witcher;
using Platform.GameHost.Games.Slots.Cc30;
using Platform.GameHost.Games.Slots.Witcher;
using Platform.Infrastructure.Games.Slots.Cc30;

namespace Platform.GameHost.Tests.Slots;

/// <summary>
/// Golden frames (docs/cong/go88/HOP-DONG-WITCHER.md §5): the five sessions the vendor's server played for The Witcher's tutorial
/// (ktek_slot_9985/_frompack/TutorialDataSpin9985.json, copied byte for byte), played again through <see cref="WitcherGame"/> from
/// their recorded grids and framed by <see cref="WitcherFrames"/> — which must write every key that server wrote, with the same
/// value, and no other, save: the trial's own keys (<c>trialJpl</c>, <c>trialJplWin</c>, <c>updateTrialBet</c>) and the tutorial's
/// (<c>isFinishedTutorial</c>). The two pool keys left out are read on their own below — leaving them unread is what hid this
/// version's ONE jackpot key until a browser run found it. Two keys are told apart on purpose and checked for themselves: <c>betId</c>, which the recording
/// writes in the client's trial ladder (Config9985.js STEPS) while the server sends its own in <c>mBet</c>, and <c>isTrialMode</c>,
/// false on every live frame. A pay line is compared in any order.
/// </summary>
public sealed class WitcherFramesTests
{
    private const string Sha256 = "e6bb5bfd787ed05ff6130e7b5d5eff031ca9f036e13886acca48c24d0c160edf";
    private const string UserId = "user167";

    private static readonly WitcherFrames Frames = new();

    private static readonly byte[] Bytes = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Slots", "TutorialDataSpin9985.json"));

    /// <summary>The recording: five sessions, each a list of the frames the server pushed.</summary>
    private static readonly JsonObject[][] Recorded =
        [.. JsonNode.Parse(Bytes)!.AsArray().Select(session =>
            session!.AsArray().Select(frame => frame!["9985"]!["data"]!.AsObject()).ToArray())];

    /// <summary>The recording's trial keys to this ladder's: "60" is 30,000, which the server keys 4; "50" is 100,000 on both.</summary>
    private static readonly Dictionary<string, string> Bets = new(StringComparer.Ordinal) { ["60"] = "40", ["50"] = "50" };

    // Keys no live step sends: the trial's and the tutorial's.
    private static readonly HashSet<string> NotSent = new(StringComparer.Ordinal) { "trialJpl", "trialJplWin", "updateTrialBet", "isFinishedTutorial" };

    [Fact]
    public void The_recording_is_the_clients_own_file_byte_for_byte()
    {
        Assert.Equal(Sha256, Convert.ToHexStringLower(SHA256.HashData(Bytes)));
        Assert.Equal([1, 1, 1, 1, 9], Recorded.Select(session => session.Length));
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
        var bet = WitcherGame.Ladder.Of(Bets[paid["betId"]!.GetValue<string>()])!.Value;
        var publicId = Guid.Parse(paid["id"]!.GetValue<string>());

        var spin = WitcherSpin.Read(Grid(paid, "normalGameMatrix"), Swords(paid));
        var step = WitcherGame.Opened(bet, spin, OutcomeSource.Drawn);
        var jackpot = paid["winJackpotAmount"]?.GetValue<long>() ?? 0;
        Assert.Equal(jackpot > 0, spin.PopsJackpot);
        var sessionWon = checked(step.Won + jackpot);
        AssertFramed(paid, Frames.Step(Played(publicId, paid, bet, PlayCommand.NormalSpin, step, sessionWon, jackpot), UserId), $"session {at} v 1");

        var session = WitcherGame.Read(step.State);
        for (var version = 1; version < recorded.Length; version++)
        {
            var frame = recorded[version];
            var free = WitcherFreeSpin.Read(Grid(frame, "freeGameMatrix"), session.Multiplier, session.Bar, session.FreeLeft - 1);
            step = WitcherGame.FreeSpun(session, free);
            session = WitcherGame.Read(step.State);
            sessionWon = checked(sessionWon + step.Won);
            AssertFramed(frame, Frames.Step(Played(publicId, frame, bet, PlayCommand.FreeSpin, step, sessionWon, 0), UserId), $"session {at} v {version + 1}");
        }

        Assert.Equal(recorded[^1]["isFinished"]!.GetValue<bool>(), session.Phase == WitcherPhase.Finished);
    }

    /// <summary>
    /// 🔴 The pool keys the vendor's own server wrote, in the two keys the comparison above leaves out: every entry of
    /// <c>trialJpl</c> and <c>trialJplWin</c> is "TWITCHER_JP_GRAND;&lt;amount&gt;", ONE entry a frame — no bet level in the key, and
    /// the same key at every bet (sessions 0 and 1 are staked at level 4, the other three at level 5). That is one pool for the whole
    /// version (<see cref="WitcherGame.PoolLevel"/>), and it is what the client reads: Jackpot9985.renderJackpot takes
    /// jackpotData[JP_NAMES[0]], the bare tier (T553/Jackpot9985.js:20-31). Found by e2e/genb-witcher-flow.mjs, 2026-12-27: the
    /// levelled keys left the game's jackpot label at 0.
    ///
    /// The amounts say the same again: one pool carried from session to session, each spin feeding 1 % of what IT staked —
    /// 50,000,300 · 50,000,600 · popped for 50,001,600 and back to its seed · 50,001,000 · 50,002,000.
    /// </summary>
    [Fact]
    public void The_recorded_trial_pools_name_one_key_with_no_bet_level()
    {
        var entries = Recorded
            .SelectMany(session => session)
            .SelectMany(frame => TrialPools.Where(frame.ContainsKey).SelectMany(key => frame[key]!.AsArray().Select(entry => (Key: key, Entry: entry!.GetValue<string>()))))
            .ToList();
        Assert.Equal(14, entries.Count);
        Assert.Equal(13, entries.Count(entry => entry.Key == "trialJpl"));
        Assert.All(entries, entry => Assert.StartsWith(WitcherFrames.PoolKey + ";", entry.Entry, StringComparison.Ordinal));

        // One entry a frame: the version has one pool, not one a bet level.
        Assert.All(Recorded.SelectMany(session => session), frame => Assert.Single(frame["trialJpl"]!.AsArray()));
        Assert.Equal(
            ["50000300", "50000600", "50000000", "50001600", "50001000", "50002000"],
            entries.Select(entry => entry.Entry[(WitcherFrames.PoolKey.Length + 1)..]).Distinct().ToList());
    }

    private static readonly string[] TrialPools = ["trialJpl", "trialJplWin"];

    /// <summary>The join's extendData: the five bet levels alone, keyed 1 to 5, and no carry — the Witcher keeps nothing between sessions.</summary>
    [Fact]
    public void The_join_tells_the_five_bets_keyed_one_to_five_and_nothing_else()
    {
        var extend = ((ICc30SlotFrames)Frames).Extend(new Cc30SlotCarries(new Dictionary<int, string>()));
        Assert.Equal(["mBet"], extend.Select(entry => entry.Key));
        Assert.Equal("1;1000,2;5000,3;10000,4;30000,5;100000", extend["mBet"]!.GetValue<string>());
    }

    /// <summary>An open session resumed: the paid grid, the free spins left and the last free grid, as the client reads them.</summary>
    [Fact]
    public void An_open_session_is_resumed_from_its_paid_grid_its_free_spins_left_and_its_last_free_grid()
    {
        var recorded = Recorded[4];
        var bet = WitcherGame.Ladder.Of(Bets[recorded[0]["betId"]!.GetValue<string>()])!.Value;
        var publicId = Guid.Parse(recorded[0]["id"]!.GetValue<string>());
        var spin = WitcherSpin.Read(Grid(recorded[0], "normalGameMatrix"), Swords(recorded[0]));
        var step = WitcherGame.Opened(bet, spin, OutcomeSource.Drawn);
        var session = WitcherGame.Read(step.State);
        var free = WitcherFreeSpin.Read(Grid(recorded[1], "freeGameMatrix"), session.Multiplier, session.Bar, session.FreeLeft - 1);
        step = WitcherGame.FreeSpun(session, free);

        var resumed = Frames.Resume(new Cc30OpenSession(1, publicId, bet.BetLevel, bet.ExtraLevel, 2, PlayCommand.FreeSpin, step.State, step.Won), UserId);

        Assert.Equal(recorded[1]["normalGameMatrix"]!.ToJsonString(), resumed["normalGameMatrix"]!.ToJsonString());
        Assert.Equal(recorded[1]["freeGameMatrix"]!.ToJsonString(), resumed["freeGameMatrix"]!.ToJsonString());
        Assert.Equal((8, 7), (resumed["freeGameTotal"]!.GetValue<int>(), resumed["freeGameRemain"]!.GetValue<int>()));
        Assert.Equal(recorded[1]["winAmount"]!.GetValue<long>(), resumed["winAmount"]!.GetValue<long>());
        Assert.Equal(recorded[1]["extend"]!.ToJsonString(), resumed["extend"]!.ToJsonString());
        Assert.False(resumed["isFinished"]!.GetValue<bool>());
        Assert.Null(resumed["commandId"]);

        // The free spin it stands on, as its step told it: one result, or the client's formatData throws and the scene stays dead.
        var stood = Assert.Single(resumed["lastEvent"]!.AsObject());
        Assert.Equal("freeGameResult", stood.Key);
        var told = recorded[1]["lastEvent"]!["freeGameResult"]!.AsObject();
        Assert.Equal(told.Select(entry => entry.Key).Order(StringComparer.Ordinal), stood.Value!.AsObject().Select(entry => entry.Key).Order(StringComparer.Ordinal));
        Assert.Equal(told["matrix"]!.ToJsonString(), stood.Value!["matrix"]!.ToJsonString());
    }

    /// <summary>
    /// A session whose free spins have not begun is resumed on its paid spin: the one result of its <c>lastEvent</c>, with what the ways
    /// paid and neither the free spins it opened nor a jackpot, which the client has already played.
    /// </summary>
    [Fact]
    public void An_open_session_with_no_free_spin_played_is_resumed_on_its_paid_spin()
    {
        var paid = Recorded[4][0];
        var bet = WitcherGame.Ladder.Of(Bets[paid["betId"]!.GetValue<string>()])!.Value;
        var step = WitcherGame.Opened(bet, WitcherSpin.Read(Grid(paid, "normalGameMatrix"), Swords(paid)), OutcomeSource.Drawn);

        var resumed = Frames.Resume(
            new Cc30OpenSession(1, Guid.Parse(paid["id"]!.GetValue<string>()), bet.BetLevel, bet.ExtraLevel, 1, PlayCommand.NormalSpin, step.State, step.Won),
            UserId);

        var stood = Assert.Single(resumed["lastEvent"]!.AsObject());
        Assert.Equal("normalGameResult", stood.Key);
        Assert.Equal(paid["normalGameMatrix"]!.ToJsonString(), stood.Value!["matrix"]!.ToJsonString());
        Assert.Equal(paid["normalGameWinAmount"]?.GetValue<long>(), stood.Value!["winAmount"]?.GetValue<long>());
        Assert.Null(stood.Value!["freeGame"]);
        Assert.Null(stood.Value!["jpInfo"]);
    }

    private static Cc30SlotPlayed Played(Guid publicId, JsonObject frame, CoinBet bet, PlayCommand command, Cc30SlotStep step, long sessionWon, long jackpotWon) =>
        new(
            1,
            publicId,
            WitcherGame.Gid,
            bet.BetLevel,
            bet.ExtraLevel,
            frame["version"]!.GetValue<int>(),
            frame["commandId"]!.GetValue<string>(),
            command,
            step.Shown,
            step.Won,
            step.Pop?.Tier,
            jackpotWon,
            step.Pop?.Boost ?? 0,
            sessionWon,
            frame["isFinished"]!.GetValue<bool>());

    private static void AssertFramed(JsonObject recorded, JsonObject ours, string where)
    {
        var expected = recorded.Select(entry => entry.Key).Where(key => !NotSent.Contains(key)).Order(StringComparer.Ordinal).ToList();
        var actual = ours.Select(entry => entry.Key).Order(StringComparer.Ordinal).ToList();
        Assert.True(expected.SequenceEqual(actual), $"{where}: keys {string.Join(',', actual)}, recorded {string.Join(',', expected)}");
        Assert.Equal(UserId, ours["userId"]!.GetValue<string>());
        Assert.False(ours["isTrialMode"]!.GetValue<bool>(), $"{where}: a live frame is no trial");
        Assert.Equal(Bets[recorded["betId"]!.GetValue<string>()], ours["betId"]!.GetValue<string>());
        foreach (var key in expected.Where(key => key is not ("betId" or "isTrialMode")))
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

    /// <summary>The step's own event: its keys and values, its pay lines in any order.</summary>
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
            && left.All(entry => entry.Key == "payLines"
                ? Lines(entry.Value!).SequenceEqual(Lines(right[entry.Key]!))
                : JsonNode.DeepEquals(entry.Value, right[entry.Key]));
    }

    private static IEnumerable<string> Lines(JsonNode list) =>
        list.AsArray().Select(line => line!.GetValue<string>()).Order(StringComparer.Ordinal);

    /// <summary>The names the frames carry back to the symbols they stand for: WitcherSymbols.NameOf read the other way.</summary>
    private static readonly Dictionary<string, short> Symbols = Enumerable.Range(WitcherSymbols.Ciri, WitcherSymbols.Magic)
        .ToDictionary(symbol => WitcherSymbols.NameOf((short)symbol), symbol => (short)symbol, StringComparer.Ordinal);

    private static short[] Grid(JsonObject frame, string key) =>
        [.. frame[key]!.AsArray().Select(cell => Symbols[cell!.GetValue<string>()])];

    private static int[] Swords(JsonObject frame) =>
        [.. (frame["extend"]!["subSym1"]?.AsArray() ?? []).Select(cell => cell!.GetValue<int>())];
}
