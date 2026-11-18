using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Games.Slots;
using Games.Slots.Cc30;
using Games.Slots.Frankenstein;
using Platform.GameHost.Games.Slots.Frankenstein;
using Platform.Infrastructure.Games.Slots.Cc30;
using static Games.Slots.Frankenstein.FrankensteinSymbol;

namespace Platform.GameHost.Tests.Slots;

/// <summary>
/// Golden frames (docs/THIET-KE-SLOT-CC30-RESPIN.md §10.2 step E): the one session the old server played for Frankenstein's tutorial
/// (TutorialData9765.json, copied byte for byte), played again through <see cref="FrankensteinGame"/> from its recorded grids and framed
/// by <see cref="FrankensteinFrames"/> — which must write every key the old server wrote, with the same value, and no other, save: the
/// trial's and the tutorial's own keys, the operator's promotion (<c>pro</c>, which the family never gives), and <c>uId</c>, which
/// every frame of the family carries. Two values are compared by what the client reads of them: the lines in any order, a pool's
/// amount as a number ("7500100.0" is 7,500,100).
/// </summary>
public sealed class FrankensteinFramesTests
{
    private const string Sha256 = "537858f276d258b6d31a014a5dab50c2c8336718966d3a6d5e75909a90adbb7d";
    private const string UserId = "frankenstein_tutorial";

    private static readonly FrankensteinFrames Frames = new();

    private static readonly byte[] Bytes = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Slots", "TutorialData9765.json"));

    private static readonly JsonObject[] Recorded =
        [.. JsonNode.Parse(Bytes)!.AsArray()[0]!.AsArray().Select(frame => frame!["9765"]!["data"]!.AsObject())];

    private static readonly CoinBet Bet = FrankensteinGame.Ladder.Of("40")!.Value;

    // Keys no server step sends: the trial's (bt, rt, isTrialMode, wallet, trialJpl), the tutorial's, and the promotion.
    private static readonly HashSet<string> NotSent = new(StringComparer.Ordinal) { "bt", "rt", "isTrialMode", "wallet", "trialJpl", "trialJplWin", "isFinishedTutorial", "pro" };

    [Fact]
    public void The_recording_is_the_clients_own_file_byte_for_byte()
    {
        Assert.Equal(Sha256, Convert.ToHexStringLower(SHA256.HashData(Bytes)));
        Assert.Equal(18, Recorded.Length);
    }

    [Fact]
    public void The_recorded_session_is_framed_key_for_key_as_the_old_server_framed_it()
    {
        var publicId = Guid.Parse(Recorded[0]["id"]!.GetValue<string>());
        var paid = Recorded[0];
        var step = FrankensteinGame.PaidSpin(Bet, Grid(paid), [new FrankensteinMega(2, 1, true)], OutcomeSource.Drawn, null);
        long sessionWon = step.Won;
        AssertFramed(paid, Frames.Step(Played(publicId, paid, PlayCommand.NormalSpin, step, sessionWon, 0), UserId), "v 1");

        for (var at = 1; at < Recorded.Length; at++)
        {
            var frame = Recorded[at];
            var session = FrankensteinGame.Read(step.State);
            var command = step.Next ?? throw new InvalidOperationException($"v {at + 1} follows the session's end.");
            step = command == PlayCommand.Respin
                ? FrankensteinGame.Respun(Bet, session, Grid(frame))
                : FrankensteinGame.FreeSpun(Bet, session, Grid(frame), jackpotChain: false);
            var jackpot = step.Pop is null ? 0 : frame["jpAmt"]!.GetValue<long>();
            sessionWon += step.Won + jackpot;
            AssertFramed(frame, Frames.Step(Played(publicId, frame, command, step, sessionWon, jackpot), UserId), $"v {at + 1}");
        }

        Assert.Equal(8_408_100, sessionWon);
    }

    [Fact]
    public void The_join_tells_the_ten_totals_keyed_1_to_9_then_a_and_the_big_wins_and_no_currency()
    {
        var extend = Frames.Extend(Cc30SlotCarries.None);
        Assert.Equal("1;1000,2;2000,3;5000,4;10000,5;20000,6;50000,7;100000,8;200000,9;500000,a;1000000", extend["mb"]!.GetValue<string>());
        Assert.Equal("bw:20;50;80", extend["ed"]!.GetValue<string>());
        Assert.Equal(["ed", "mb"], extend.Select(entry => entry.Key).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void A_cut_mega_pin_is_told_in_hbi_and_a_paid_spin_that_opens_nothing_ends_at_mode_1()
    {
        var grid = Columns([Jack, Queen, MegaPin], [MiniPin, Queen, MegaPin], [MiniPin, Ace, King], [MiniPin, Dna, Potion], [MiniPin, Brain, Scientist]);
        var step = FrankensteinGame.PaidSpin(Bet, grid, [new FrankensteinMega(0, 2, false)], OutcomeSource.Drawn, null);
        var frame = Frames.Step(Played(Guid.NewGuid(), null, PlayCommand.NormalSpin, step, step.Won, 0, version: 1), UserId);
        Assert.Equal(["2,5"], frame["hBi"]!.AsArray().Select(entry => entry!.GetValue<string>()));
        Assert.Null(frame["fBi"]);
        Assert.Equal((1, 1, "T", 50_000L), (frame["s"]!.GetValue<int>(), frame["nm"]!.GetValue<int>(), frame["isF"]!.GetValue<string>(), frame["icAmt"]!.GetValue<long>()));
        Assert.Null(frame["fm"]);
        Assert.Null(frame["opt"]);
    }

    /// <summary>
    /// The big win of a free spin is told where the free spin ends: a trigger paying 20 total bets in lines holds the grid (no big win
    /// yet), its chain ends on its five pins with nothing more — that frame, paying nothing itself, tells BIG on the spin's 20 total bets.
    /// </summary>
    [Fact]
    public void The_big_win_of_a_free_spin_is_told_where_its_chain_ends_even_when_the_end_pays_nothing()
    {
        // Wilds but on row 2 of reels 1 and 2 and on reel 5, which hold the five pins: ten lines of four Wilds, 40 line bets each.
        var grid = Columns([Wild, Wild, MiniPin], [Wild, Wild, MiniPin], [Wild, Wild, Wild], [Wild, Wild, Wild], [MiniPin, MiniPin, MiniPin]);
        var session = new FrankensteinSession(4, FrankensteinPhase.FreeGame, grid, [], new FrankensteinFree(5, 10, 5, 0, 0, null), 0, 0, false);
        var trigger = FrankensteinGame.FreeSpun(Bet, session, grid, false);
        Assert.Equal((PlayCommand.Respin, 200_000L), (trigger.Next!.Value, trigger.Won));
        var held = Frames.Step(Played(Guid.NewGuid(), null, PlayCommand.FreeSpin, trigger, trigger.Won, 0, version: 7), UserId);
        Assert.Null(held["wt"]);

        var end = FrankensteinGame.Respun(Bet, FrankensteinGame.Read(trigger.State), grid);
        Assert.Equal(0, end.Won);
        var told = Frames.Step(Played(Guid.NewGuid(), null, PlayCommand.Respin, end, trigger.Won, 0, version: 8), UserId);
        Assert.Equal(("BIG", 200_000L, 200_000L), (told["wt"]!.GetValue<string>(), told["bwa"]!.GetValue<long>(), told["cfa"]!.GetValue<long>()));
        Assert.Null(told["wa"]);
    }

    [Fact]
    public void A_session_resumes_at_the_free_game_it_waits_for_or_at_the_respin_of_its_chain()
    {
        var publicId = Guid.NewGuid();
        var paid = FrankensteinGame.PaidSpin(Bet, Grid(Recorded[0]), [new FrankensteinMega(2, 1, true)], OutcomeSource.Drawn, null);

        // Before its first free spin: the paid spin's grid with its Mega pin, the free game's ten spins, no path yet.
        var waiting = Frames.Resume(new Cc30OpenSession(1, publicId, 4, 0, 1, PlayCommand.FreeSpin, paid.State, 0), UserId);
        Assert.Equal((1, 2, 10, 10, 10, "40"), (waiting["s"]!.GetValue<int>(), waiting["nm"]!.GetValue<int>(), waiting["fg"]!.GetValue<int>(), waiting["fRe"]!.GetValue<int>(), waiting["fta"]!.GetValue<int>(), waiting["bId"]!.GetValue<string>()));
        Assert.Equal(["7,8,10,11"], waiting["fBi"]!.AsArray().Select(entry => entry!.GetValue<string>()));
        Assert.Null(waiting["fm"]);

        // A chain whose free spin waits for its first respin (TD[3]): mode 2 by "1:2", next 8, the cells to respin.
        var first = FrankensteinGame.FreeSpun(Bet, FrankensteinGame.Read(paid.State), Grid(Recorded[1]), false);
        var second = FrankensteinGame.FreeSpun(Bet, FrankensteinGame.Read(first.State), Grid(Recorded[2]), false);
        var held = FrankensteinGame.FreeSpun(Bet, FrankensteinGame.Read(second.State), Grid(Recorded[3]), false);
        var atTheTrigger = Frames.Resume(new Cc30OpenSession(1, publicId, 4, 0, 4, PlayCommand.Respin, held.State, 50_000), UserId);
        Assert.Equal((2, "1:2", 8, 1, 1, 7, 50_000L), (atTheTrigger["s"]!.GetValue<int>(), atTheTrigger["fm"]!.GetValue<string>(), atTheTrigger["nm"]!.GetValue<int>(),
            atTheTrigger["rRe"]!.GetValue<int>(), atTheTrigger["rta"]!.GetValue<int>(), atTheTrigger["fRe"]!.GetValue<int>(), atTheTrigger["wat"]!.GetValue<long>()));
        Assert.Equal(Recorded[3]["rSi"]!.ToJsonString(), atTheTrigger["rSi"]!.ToJsonString());
        Assert.Null(atTheTrigger["fBi"]);
        Assert.Null(atTheTrigger["nIr"]);

        // After a respin of it (TD[4]): mode 8 by "1:2:8".
        var respun = FrankensteinGame.Respun(Bet, FrankensteinGame.Read(held.State), Grid(Recorded[4]));
        var inTheChain = Frames.Resume(new Cc30OpenSession(1, publicId, 4, 0, 5, PlayCommand.Respin, respun.State, 50_000), UserId);
        Assert.Equal((8, "1:2:8", 8, 2), (inTheChain["s"]!.GetValue<int>(), inTheChain["fm"]!.GetValue<string>(), inTheChain["nm"]!.GetValue<int>(), inTheChain["rta"]!.GetValue<int>()));
        Assert.Equal(Recorded[4]["mx"]!.ToJsonString(), inTheChain["mx"]!.ToJsonString());
        Assert.Equal(Recorded[4]["rSi"]!.ToJsonString(), inTheChain["rSi"]!.ToJsonString());
    }

    [Fact]
    public void The_history_lists_the_steps_by_mode_and_every_detail_carries_its_meta_data_and_its_lines()
    {
        var publicId = Guid.NewGuid();
        var paid = FrankensteinGame.PaidSpin(Bet, Grid(Recorded[0]), [new FrankensteinMega(2, 1, true)], OutcomeSource.Drawn, null);
        var steps = new List<Cc30SlotPlayed> { Played(publicId, Recorded[0], PlayCommand.NormalSpin, paid, 0, 0) };
        var step = paid;
        long won = 0;
        for (var at = 1; at <= 5; at++)
        {
            var command = step.Next!.Value;
            step = command == PlayCommand.Respin
                ? FrankensteinGame.Respun(Bet, FrankensteinGame.Read(step.State), Grid(Recorded[at]))
                : FrankensteinGame.FreeSpun(Bet, FrankensteinGame.Read(step.State), Grid(Recorded[at]), false);
            won += step.Won;
            steps.Add(Played(publicId, Recorded[at], command, step, won, 0));
        }

        var session = new Cc30SessionRecord(publicId, FrankensteinGame.Gid, Bet.TotalBet, won, false, steps);
        Assert.Equal(["0:normal", "1:free", "2:free", "3:free", "4:respin", "5:respin"], Frames.HistoryScroll(session).Select(entry => entry!.GetValue<string>()));
        var summary = Frames.HistorySummary(session);
        Assert.Equal((0L, 150_000L, 10_000L, 500L), (summary["totalNormalWinAmount"]!.GetValue<long>(), summary["totalFreeWinAmount"]!.GetValue<long>(),
            summary["totalBetAmount"]!.GetValue<long>(), summary["betDenom"]!.GetValue<long>()));
        Assert.Null(summary["selectedOption"]);

        var cash = Frames.HistoryStep(session, 5, UserId)!;
        Assert.Equal(("respin", 100_000L, 100_000L), (cash["mode"]!.GetValue<string>(), cash["result"]!["metaDataDetail"]!["icAmt"]!.GetValue<long>(), cash["winAmount"]!.GetValue<long>()));
        Assert.Empty(cash["paylines"]!.AsArray());
        var opening = Frames.HistoryStep(session, 0, UserId)!;
        Assert.Equal(["7,8,10,11"], opening["result"]!["metaDataDetail"]!["fBi"]!.AsArray().Select(entry => entry!.GetValue<string>()));
        Assert.Equal([3, 3, 3, 3, 3], opening["matrixFormat"]!.AsArray().Select(entry => entry!.GetValue<int>()));
        Assert.Equal(["1;5;50000.0000;2"], Frames.HistoryStep(session, 1, UserId)!["paylines"]!.AsArray().Select(entry => entry!.GetValue<string>()));
        Assert.NotNull(Frames.HistoryStep(session, 2, UserId)!["result"]!["metaDataDetail"]);
        Assert.Null(Frames.HistoryStep(session, 6, UserId));
    }

    private static Cc30SlotPlayed Played(
        Guid publicId, JsonObject? frame, PlayCommand command, Cc30SlotStep step, long sessionWon, long jackpotWon, int? version = null, bool? finished = null) =>
        new(
            1,
            publicId,
            FrankensteinGame.Gid,
            Bet.BetLevel,
            Bet.ExtraLevel,
            version ?? frame!["v"]!.GetValue<int>(),
            frame?["cId"]!.GetValue<string>() ?? "9765---" + Guid.NewGuid().ToString("D"),
            command,
            step.Shown,
            step.Won,
            step.Pop?.Tier,
            jackpotWon,
            step.Pop?.Boost ?? 0,
            sessionWon,
            finished ?? step.Next is null);

    private static void AssertFramed(JsonObject recorded, JsonObject ours, string where)
    {
        var expected = recorded.Select(entry => entry.Key).Where(key => !NotSent.Contains(key)).Append("uId").Order(StringComparer.Ordinal).ToList();
        var actual = ours.Select(entry => entry.Key).Order(StringComparer.Ordinal).ToList();
        Assert.True(expected.SequenceEqual(actual), $"{where}: keys {string.Join(',', actual)}, recorded {string.Join(',', expected)}");
        Assert.Equal(UserId, ours["uId"]!.GetValue<string>());
        foreach (var key in expected.Where(key => key != "uId"))
        {
            var want = recorded[key]!;
            var got = ours[key]!;
            var same = key switch
            {
                "pl" => Strings(want).Order(StringComparer.Ordinal).SequenceEqual(Strings(got).Order(StringComparer.Ordinal)),
                "jp" => Strings(want).Select(Pool).SequenceEqual(Strings(got).Select(Pool)),
                _ => JsonNode.DeepEquals(want, got),
            };
            Assert.True(same, $"{where}: {key} is {got.ToJsonString()}, recorded {want.ToJsonString()}");
        }
    }

    private static IEnumerable<string> Strings(JsonNode list) => list.AsArray().Select(item => item!.GetValue<string>());

    private static (string Key, decimal Amount) Pool(string entry) =>
        (entry.Split(';')[0], decimal.Parse(entry.Split(';')[1], NumberStyles.Float, CultureInfo.InvariantCulture));

    private static FrankensteinSymbol[] Grid(JsonObject frame) => [.. frame["mx"]!.AsArray().Select(cell => FrankensteinSymbols.Of(cell!.GetValue<string>()))];

    private static FrankensteinSymbol[] Columns(params FrankensteinSymbol[][] reels) => [.. reels.SelectMany(reel => reel)];
}
