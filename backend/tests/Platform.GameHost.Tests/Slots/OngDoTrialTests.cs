using System.Text.Json.Nodes;
using Games.Slots;
using Games.Slots.Cc30;
using Games.Slots.OngDo;
using Platform.GameHost.Games.Slots.Cc30;
using Platform.GameHost.Games.Slots.OngDo;
using Platform.Infrastructure.Games.Slots.Cc30;

namespace Platform.GameHost.Tests.Slots;

/// <summary>
/// Ông Đồ's trial play (docs/THIET-KE-SLOT-CC30.md §16.2 OD8; HOP-DONG §18.7): the recorded sessions ARE trial play — the old
/// server's — so one <see cref="Cc30SlotTrial"/> started where the old server's trial stood must answer each frame as it did, trial
/// keys and all. It starts from the client's own trial ribbons otherwise, and carries each level's ribbon from spin to spin and
/// through a free game, in its memory alone.
/// </summary>
public sealed class OngDoTrialTests
{
    [Fact]
    public void The_recorded_sessions_played_on_one_trial_are_framed_as_the_old_server_framed_them()
    {
        // Where the old server's trial stood: "70" as the client's trial ribbon, "80" as its tutorial had it (session 0's abro).
        var trial = new Cc30SlotTrial(new OngDoGame(), new OngDoFrames(), OngDoRecording.UserId, Carries((7, OngDoRecording.Seventy), (8, OngDoRecording.Eighty)));
        long clock = 1_641_807_863_474;
        var framed = 0;
        for (var session = 0; session < 3; session++)
        {
            var recorded = OngDoRecording.Sessions[session];
            var paid = recorded[0];
            var random = new Exactly(OngDoRecording.PaidDraws(paid));
            var frame = Played(trial.Spin(paid["bId"]!.GetValue<string>(), paid["cId"]!.GetValue<string>(), random, clock, clock + 2));
            Assert.Equal(OngDoRecording.PaidDraws(paid).Length, random.Taken);
            AssertFramed(paid, frame, $"session {session} frame 1", session == 2);
            framed++;

            // The free spins drawn up to frame 7, whose Wild on reel 1 no draw makes (§18.2): the session waits for its next.
            for (var at = 1; at < Math.Min(recorded.Count, 7); at++)
            {
                clock += 1_000;
                var draws = FreeDraws(recorded[at]);
                var free = Played(trial.Advance(PlayCommand.FreeSpin, 0, recorded[at]["cId"]!.GetValue<string>(), new Exactly(draws), clock, clock + 2));
                AssertFramed(recorded[at], free, $"session {session} frame {at + 1}", scripted: true);
                framed++;
            }

            clock += 1_000;
        }

        Assert.Equal(1 + 1 + 7, framed);
        Assert.Equal(Cc30SlotRefusal.SessionOpen, trial.Spin("80", "c-x", new Exactly([]), 0, 0).Refusal);
    }

    [Fact]
    public void Trial_play_starts_from_the_clients_trial_ribbons_and_each_level_carries_its_own()
    {
        var trial = new Cc30SlotTrial(new OngDoGame(), new OngDoFrames(), OngDoRecording.UserId);
        var plain = OngDoRecording.Sessions[0][0];

        // "80" first: the client's trial ribbon of "80" (Config9932.ts:193) slid one cell, F entering.
        var eighty = Played(trial.Spin("80", "c-1", new Exactly(Draws(plain, "F")), 0, 0));
        Assert.Equal("Y100;Z100;U100;Y300;Y100;V100;F", eighty["bro"]!.GetValue<string>());
        Assert.Contains("70:Z100;F;T100;X200;Y500;Z200;U200,80:Y100;Z100;U100;Y300;Y100;V100;F", eighty["abro"]!.GetValue<string>(), StringComparison.Ordinal);
        Assert.True(eighty["isTrialMode"]!.GetValue<bool>());

        // "70", then "80" again: each slides its own.
        var seventy = Played(trial.Spin("70", "c-2", new Exactly(Draws(plain, "Z100")), 0, 0));
        Assert.Equal("F;T100;X200;Y500;Z200;U200;Z100", seventy["bro"]!.GetValue<string>());
        var again = Played(trial.Spin("80", "c-3", new Exactly(Draws(plain, "G")), 0, 0));
        Assert.Equal("Z100;U100;Y300;Y100;V100;F;G", again["bro"]!.GetValue<string>());
        Assert.EndsWith(",70:F;T100;X200;Y500;Z200;U200;Z100,80:Z100;U100;Y300;Y100;V100;F;G", again["abro"]!.GetValue<string>(), StringComparison.Ordinal);
        Assert.Equal(16, again["trialJpl"]!.AsArray().Count);
    }

    [Fact]
    public void A_trial_free_game_leaves_its_level_the_fresh_ribbon_it_ends_with()
    {
        // Session 2's paid spin, its level where the old server had it: the gold over reel 3 opens ten free spins.
        var trial = new Cc30SlotTrial(new OngDoGame(), new OngDoFrames(), OngDoRecording.UserId, Carries((8, "T100;X200;Y100;Z200;G;Z100;T200")));
        var opened = Played(trial.Spin("80", "c-1", new Exactly(OngDoRecording.PaidDraws(OngDoRecording.Sessions[2][0])), 0, 0));
        Assert.Equal(10, opened["fg"]!.GetValue<int>());

        var random = new CryptoRandomSource();
        JsonObject last;
        var spins = 0;
        do
        {
            last = Played(trial.Advance(PlayCommand.FreeSpin, 0, $"f-{++spins}", random, 0, 0));
            Assert.True(spins < 300, "A free game ends.");
        }
        while (last["isF"]!.GetValue<string>() == "F");

        var fresh = last["nxbro"]!.GetValue<string>();
        Assert.EndsWith($",80:{fresh}", last["abro"]!.GetValue<string>(), StringComparison.Ordinal);

        // The level's next trial spin slides the fresh ribbon.
        var next = Played(trial.Spin("80", "c-2", new Exactly(Draws(OngDoRecording.Sessions[0][0], "H")), 0, 0));
        Assert.Equal(string.Join(';', fresh.Split(';').Skip(1).Append("H")), next["bro"]!.GetValue<string>());
    }

    /// <summary>The draws of the recorded paid spin <paramref name="frame"/>'s cells with <paramref name="entering"/> entering the ribbon.</summary>
    private static int[] Draws(JsonObject frame, string entering)
    {
        var copy = frame.DeepClone().AsObject();
        var roll = BonusRoll.Parse(copy["bro"]!.GetValue<string>());
        copy["bro"] = new BonusRoll([.. roll.Cells.Take(BonusRoll.Length - 1), BonusCell.Parse(entering)]).ToString();
        copy.Remove("nxbro");
        return OngDoRecording.PaidDraws(copy);
    }

    /// <summary>A recorded free spin's draws: its entering cell, then each reel's cells, chance and row, every reel open.</summary>
    private static int[] FreeDraws(JsonObject frame) => OngDoRecording.FreeDraws(frame);

    private static Cc30SlotCarries Carries(params (int Level, string Roll)[] levels) =>
        new(levels.ToDictionary(level => level.Level, level => OngDoGame.Write(new OngDoCarry(BonusRoll.Parse(level.Roll), null))));

    private static JsonObject Played(Cc30SlotTrialAnswer answer)
    {
        Assert.Null(answer.Refusal);
        return Assert.IsType<JsonObject>(answer.Frame);
    }

    /// <summary>
    /// The trial's frame against the recorded one, trial keys and all: <c>pbro</c> aside, the old server's "snT" entry of <c>trialJpl</c>
    /// aside (no client class reads it), and while <paramref name="scripted"/> the recorded <c>abro</c>'s "80" (the tutorial's own).
    /// </summary>
    private static void AssertFramed(JsonObject recorded, JsonObject ours, string where, bool scripted)
    {
        var expected = recorded.DeepClone().AsObject();
        expected.Remove("pbro");
        foreach (var key in new[] { "trialJpl", "trialJplWin" })
        {
            if (expected[key] is JsonArray pools)
            {
                expected[key] = new JsonArray([.. pools.Where(pool => !pool!.GetValue<string>().StartsWith("snT;", StringComparison.Ordinal)).Select(pool => pool!.DeepClone())]);
            }
        }

        if (scripted && expected["abro"] is { } abro && ours["abro"] is { } told)
        {
            Assert.Equal(abro.GetValue<string>().Split(',').Where(level => !level.StartsWith("80:", StringComparison.Ordinal)), told.GetValue<string>().Split(',').Where(level => !level.StartsWith("80:", StringComparison.Ordinal)));
            expected["abro"] = told.GetValue<string>();
        }

        NaTraRecording.AssertFramed(expected, ours, where, trial: true, OngDoRecording.UserId);
    }
}
