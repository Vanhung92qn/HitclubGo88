using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Games.Slots.Cc30;
using Games.Slots.OngDo;
using Platform.GameHost.Games.Slots.OngDo;
using Platform.Infrastructure.Games.Slots.Cc30;

namespace Platform.GameHost.Tests.Slots;

/// <summary>
/// Golden frames (docs/THIET-KE-SLOT-CC30.md §16.4 step E): the three sessions the old server played for Ông Đồ's tutorial
/// (<see cref="OngDoRecording"/>), played again through <see cref="OngDoGame"/> and framed by <see cref="OngDoFrames"/> — which must
/// write every key the old server wrote but the trial's own and <c>pbro</c> (no client class reads it, §18.3), with the same value, and
/// no other. One recorded value is not the rules': session 2's <c>abro</c> tells another ribbon for "80" while the free game plays — the
/// tutorial's script; the client reads <c>bro</c> there, and the server tells the level's ribbon as it stands.
/// </summary>
public sealed class OngDoFramesTests
{
    private static readonly OngDoGame Game = new();
    private static readonly OngDoFrames Frames = new();

    public static TheoryData<int> Sessions => [0, 1, 2];

    [Fact]
    public void The_recording_is_the_clients_own_file_byte_for_byte()
    {
        Assert.Equal(OngDoRecording.Sha256, Convert.ToHexStringLower(SHA256.HashData(OngDoRecording.Bytes)));
        Assert.Equal([1, 1, 11], OngDoRecording.Sessions.Select(session => session.Count));
    }

    [Theory]
    [MemberData(nameof(Sessions))]
    public void A_recorded_session_is_framed_key_for_key_as_the_old_server_framed_it(int session)
    {
        var recorded = OngDoRecording.Sessions[session];
        var paid = recorded[0];
        var bet = OngDoGame.Ladder.Of(paid["bId"]!.GetValue<string>())!.Value;
        var carries = new Dictionary<int, string>
        {
            [8] = OngDoGame.Write(new OngDoCarry(BonusRoll.Parse(OngDoRecording.Eighty))),
        };
        if (session == 0)
        {
            carries[7] = OngDoGame.Write(new OngDoCarry(BonusRoll.Parse(OngDoRecording.Seventy)));
        }
        else
        {
            // Session 0 left "70" so; session 1 left "80" as session 2 found it.
            carries[7] = OngDoGame.Write(new OngDoCarry(BonusRoll.Parse("F;T100;X200;Y500;Z200;U200;Z100")));
            carries[8] = OngDoGame.Write(new OngDoCarry(BonusRoll.Parse(session == 1 ? OngDoRecording.Eighty : "T100;X200;Y100;Z200;G;Z100;T200")));
        }

        var random = new Exactly(OngDoRecording.PaidDraws(paid));
        var step = Game.Spin(bet, new Cc30SlotCarries(carries), Cc30SlotLevers.None, random);
        Assert.Equal(OngDoRecording.PaidDraws(paid).Length, random.Taken);
        long sessionWon = step.Won;
        AssertFramed(paid, Frames.Step(Played(bet, paid, step, 1, sessionWon, 0), OngDoRecording.UserId), $"session {session} frame 1", session == 2);

        var state = step.State;
        for (var at = 1; at < recorded.Count; at++)
        {
            var frame = recorded[at];
            var before = OngDoGame.Read(state);
            var entering = BonusRoll.Parse(frame["bro"]!.GetValue<string>())[BonusRoll.Length - 1];
            var played = FreeGame.Play(before.Free!, entering, OngDoRecording.Matrix(frame));
            var last = at == recorded.Count - 1;
            var draws = last ? OngDoRecording.RibbonDraws(frame["nxbro"]!.GetValue<string>()) : [];
            var free = OngDoGame.Played(before, played, new Exactly(draws));

            // The pool as the old server held it then: what its frame says was paid.
            var jackpotWon = free.Pop is null ? 0 : (long)decimal.Parse(frame["jp"]!.AsArray()[^1]!.GetValue<string>().Split(';')[1], NumberStyles.Float, CultureInfo.InvariantCulture);
            sessionWon += free.Won + jackpotWon;
            AssertFramed(frame, Frames.Step(Played(bet, frame, free, at + 1, sessionWon, jackpotWon), OngDoRecording.UserId), $"session {session} frame {at + 1}", !last);
            state = free.State;
        }

        Assert.Equal(OngDoPhase.Finished, OngDoGame.Read(state).Phase);
    }

    [Fact]
    public void The_join_offers_the_totals_and_every_levels_ribbon()
    {
        var carries = new Cc30SlotCarries(new Dictionary<int, string> { [3] = OngDoGame.Write(new OngDoCarry(BonusRoll.Parse("F;T100;X200;Y500;Z200;U200;Z100"))) });
        var extend = Frames.Extend(carries);

        // Config9932.ts:28-37 BETS by their totals; no eb (EXTRA_BETS {0: 1} stays the client's).
        Assert.Equal("1;1000,2;5000,3;10000,4;25000,5;50000,6;100000,7;250000,8;1000000", extend["mb"]!.GetValue<string>());
        Assert.Null(extend["eb"]);
        Assert.Equal(
            "10:X100;T100;T100;U100;U100;U100;U300,20:X100;T100;T100;U100;U100;U100;U300,30:F;T100;X200;Y500;Z200;U200;Z100,"
            + "40:X100;T100;T100;U100;U100;U100;U300,50:X100;T100;T100;U100;U100;U100;U300,60:X100;T100;T100;U100;U100;U100;U300,"
            + "70:X100;T100;T100;U100;U100;U100;U300,80:X100;T100;T100;U100;U100;U100;U300",
            extend["ed"]!.GetValue<string>());
        Assert.DoesNotContain("#", extend["ed"]!.GetValue<string>(), StringComparison.Ordinal);
    }

    [Fact]
    public void A_free_game_resumed_tells_where_it_stands_and_every_levels_paid_ribbon_under_the_long_key()
    {
        // Session 2: the paid spin that opens the free game, then its first free spin.
        var recorded = OngDoRecording.Sessions[2];
        var bet = OngDoGame.Ladder.Of("80")!.Value;
        var carries = new Cc30SlotCarries(new Dictionary<int, string> { [8] = OngDoGame.Write(new OngDoCarry(BonusRoll.Parse("T100;X200;Y100;Z200;G;Z100;T200"))) });
        var opened = Game.Spin(bet, carries, Cc30SlotLevers.None, new Exactly(OngDoRecording.PaidDraws(recorded[0])));

        // Resumed before any free spin: the paid spin's cells (nMx), every free spin still to play (fRe, which the client's resume script
        // needs to enter the free game: NormalGameWriter9932.ts:24-125), the free ribbon in nxbro to flip to, the paid one in bro.
        var atOnce = Frames.Resume(new Cc30OpenSession(1, Guid.NewGuid(), 8, 0, 1, PlayCommand.FreeSpin, opened.State, 0), OngDoRecording.UserId);
        Assert.Equal((2, 10, 10, "Z1000;Y400;Z500;G;Z400;T500;X400", "X200;Y100;Z200;G;Z100;T200;X100"),
            (atOnce["s"]!.GetValue<int>(), atOnce["fRe"]!.GetValue<int>(), atOnce["fta"]!.GetValue<int>(), atOnce["nxbro"]!.GetValue<string>(), atOnce["bro"]!.GetValue<string>()));
        Assert.Equal(recorded[0]["mx"]!.ToJsonString(), atOnce["nMx"]!.ToJsonString());
        Assert.Null(atOnce["fMx"]);
        Assert.Null(atOnce["nLn"]);
        Assert.Null(atOnce["mx"]);
        Assert.Null(atOnce["fg"]);
        Assert.Null(atOnce["cId"]);

        var first = OngDoGame.Played(OngDoGame.Read(opened.State), FreeGame.Play(OngDoGame.Read(opened.State).Free!, BonusCell.Parse("V1000"), OngDoRecording.Matrix(recorded[1])), new Exactly([]));
        var midway = Frames.Resume(new Cc30OpenSession(1, Guid.NewGuid(), 8, 0, 2, PlayCommand.FreeSpin, first.State, 12_000_000), OngDoRecording.UserId);
        Assert.Equal((2, 9, 10, 12_000_000L, 12_000_000L, "Y400;Z500;G;Z400;T500;X400;V1000"),
            (midway["s"]!.GetValue<int>(), midway["fRe"]!.GetValue<int>(), midway["fta"]!.GetValue<int>(), midway["fa"]!.GetValue<long>(), midway["wat"]!.GetValue<long>(), midway["bro"]!.GetValue<string>()));
        Assert.Null(midway["nxbro"]);
        Assert.Equal(recorded[0]["mx"]!.ToJsonString(), midway["nMx"]!.ToJsonString());    // the paid spin's, still
        Assert.Equal(recorded[1]["mx"]!.ToJsonString(), midway["fMx"]!.ToJsonString());    // the last free spin's

        // The long key, every level as abro: what the client keeps of every level on a resume (Director9932.ts:40-44).
        foreach (var frame in new[] { atOnce, midway })
        {
            Assert.Null(frame["normalBonusRoll"]);
            Assert.Null(frame["nbro"]);
            Assert.Equal(frame["abro"]!.GetValue<string>(), frame[OngDoFrames.NormalBonusRolls]!.GetValue<string>());
            Assert.StartsWith("10:X100;T100;T100;U100;U100;U100;U300,", frame[OngDoFrames.NormalBonusRolls]!.GetValue<string>(), StringComparison.Ordinal);
            Assert.EndsWith(",80:X200;Y100;Z200;G;Z100;T200;X100", frame[OngDoFrames.NormalBonusRolls]!.GetValue<string>(), StringComparison.Ordinal);
        }
    }

    [Fact]
    public void The_history_tells_each_step_with_its_ribbon_at_a_coin_a_credit()
    {
        var recorded = OngDoRecording.Sessions[1];
        var bet = OngDoGame.Ladder.Of("80")!.Value;
        var carries = new Cc30SlotCarries(new Dictionary<int, string> { [8] = OngDoGame.Write(new OngDoCarry(BonusRoll.Parse(OngDoRecording.Eighty))) });
        var step = Game.Spin(bet, carries, Cc30SlotLevers.None, new Exactly(OngDoRecording.PaidDraws(recorded[0])));
        var played = Played(bet, recorded[0], step, 1, step.Won, 0);
        var session = new Cc30SessionRecord(played.PublicId, OngDoGame.Gid, bet.TotalBet, step.Won, true, [played]);

        Assert.Equal(["0:normal:0:0:0:0"], Frames.HistoryScroll(session).Select(entry => entry!.GetValue<string>()));
        var summary = Frames.HistorySummary(session);
        Assert.Equal((2_000_000L, 2_000_000L, 0L, 0), (summary["totalWinAmount"]!.GetValue<long>(), summary["totalNormalWinAmount"]!.GetValue<long>(), summary["totalFreeWinAmount"]!.GetValue<long>(), summary["jpInfo"]!.AsArray().Count));
        var item = Frames.HistoryStep(session, 0, OngDoRecording.UserId)!;
        Assert.Equal(("normal", "T100;X200;Y100;Z200;G;Z100;T200", 20_000L, 2_000_000L), (item["mode"]!.GetValue<string>(), item["result"]!["bonusRoll"]!.GetValue<string>(), item["betDenom"]!.GetValue<long>(), item["winAmount"]!.GetValue<long>()));
        Assert.Equal(recorded[0]["mx"]!.ToJsonString(), item["matrixResult"]!.ToJsonString());
        Assert.Null(Frames.HistoryStep(session, 1, OngDoRecording.UserId));
    }

    private static Cc30SlotPlayed Played(CoinBet bet, JsonObject frame, Cc30SlotStep step, int version, long sessionWon, long jackpotWon) =>
        new(
            1, Guid.NewGuid(), OngDoGame.Gid, bet.BetLevel, bet.ExtraLevel, version, frame["cId"]!.GetValue<string>(), version == 1 ? PlayCommand.NormalSpin : PlayCommand.FreeSpin,
            step.Shown, step.Won, step.Pop?.Tier, jackpotWon, step.Pop?.Boost ?? 0, sessionWon, step.Next is null);

    /// <summary>
    /// <see cref="NaTraRecording.AssertFramed"/> for Ông Đồ: the recording's keys but <c>pbro</c>; while <paramref name="scripted"/>, the
    /// recorded <c>abro</c>'s "80" is the tutorial's own and every other level must match.
    /// </summary>
    private static void AssertFramed(JsonObject recorded, JsonObject ours, string where, bool scripted)
    {
        var expected = recorded.DeepClone().AsObject();
        expected.Remove("pbro");
        if (scripted && expected["abro"] is { } abro && ours["abro"] is { } told)
        {
            Assert.Equal(Levels(abro.GetValue<string>()).Where(level => !level.StartsWith("80:", StringComparison.Ordinal)), Levels(told.GetValue<string>()).Where(level => !level.StartsWith("80:", StringComparison.Ordinal)));
            expected["abro"] = told.GetValue<string>();
        }

        NaTraRecording.AssertFramed(expected, ours, where, trial: false, OngDoRecording.UserId);
    }

    private static string[] Levels(string abro) => abro.Split(',');
}
