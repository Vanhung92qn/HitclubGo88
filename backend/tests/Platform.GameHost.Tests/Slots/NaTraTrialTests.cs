using System.Text.Json.Nodes;
using Games.Slots.Cc30;
using Games.Slots.NaTra;
using Platform.GameHost.Games.Slots.Cc30;
using Platform.GameHost.Games.Slots.NaTra;
using Platform.Infrastructure.Games.Slots.Cc30;

namespace Platform.GameHost.Tests.Slots;

/// <summary>
/// Trial play (docs/THIET-KE-SLOT-CC30.md Q7; docs/HOP-DONG-SLOT-CC30.md §12): the five recorded sessions ARE trial play — the
/// old server's — so one <see cref="Cc30SlotTrial"/>, played them in order with their draws, must answer each frame as the old
/// server did, trial keys and all: its 28 pools seeded and fed from the first spin on, and three of them popped.
/// </summary>
public sealed class NaTraTrialTests
{
    [Fact]
    public void The_recorded_sessions_played_on_one_trial_are_framed_as_the_old_server_framed_them()
    {
        var trial = NewTrial();
        var ids = new List<string>();
        long clock = 1_633_939_225_952;
        var framed = 0;
        foreach (var recorded in NaTraRecording.Steps())
        {
            var random = new Exactly(recorded.Draws);
            var frame = Played(recorded.Command == PlayCommand.NormalSpin
                ? trial.Spin(recorded.BetId, recorded.CommandId, random, clock, clock + 2)
                : trial.Advance(recorded.Command, recorded.Argument, recorded.CommandId, random, clock, clock + 2));
            Assert.Equal(recorded.Draws.Length, random.Taken);
            NaTraRecording.AssertFramed(recorded.Frame, frame, $"session {recorded.Session} frame {recorded.At + 1}", trial: true);
            Assert.Equal((clock, clock + 2), (frame["bt"]!.GetValue<long>(), frame["rt"]!.GetValue<long>()));
            Assert.True(frame["isTrialMode"]!.GetValue<bool>());
            if (recorded.At == 0)
            {
                ids.Add(frame["id"]!.GetValue<string>());
            }

            Assert.Equal(ids[^1], frame["id"]!.GetValue<string>());
            clock += 1_000;
            framed++;
        }

        Assert.Equal(28, framed);
        Assert.Equal(5, ids.Distinct(StringComparer.Ordinal).Count());
    }

    [Fact]
    public void A_trial_command_sent_again_is_answered_as_it_was_and_draws_nothing()
    {
        var trial = NewTrial();
        var picks = Session(2);
        var spin = Played(trial.Spin("55", picks[0].CommandId, new Exactly(picks[0].Draws), 1, 2));
        var first = Played(trial.Advance(PlayCommand.MiniGame, picks[1].Argument, picks[1].CommandId, new Exactly(picks[1].Draws), 3, 4));
        Played(trial.Advance(PlayCommand.MiniGame, picks[2].Argument, picks[2].CommandId, new Exactly(picks[2].Draws), 5, 6));

        // A pick sent again after the next: answered as it was, nothing drawn; and the spin, the session's id, its pools.
        Assert.True(JsonNode.DeepEquals(first, Played(trial.Advance(PlayCommand.MiniGame, 0, picks[1].CommandId, new Exactly([]), 7, 8))));
        Assert.True(JsonNode.DeepEquals(spin, Played(trial.Spin("11", picks[0].CommandId, new Exactly([]), 9, 10))));
        Assert.Equal(spin["id"]!.GetValue<string>(), first["id"]!.GetValue<string>());

        // The session goes on where it stood: the next pick is version 4.
        Assert.Equal(4, Played(trial.Advance(PlayCommand.MiniGame, picks[3].Argument, picks[3].CommandId, new Exactly(picks[3].Draws), 11, 12))["v"]!.GetValue<int>());
    }

    [Fact]
    public void A_trial_spin_waits_for_its_session_and_a_step_for_its_turn()
    {
        var trial = NewTrial();
        var picks = Session(2);
        Assert.Equal(Cc30SlotRefusal.NoSession, trial.Advance(PlayCommand.FreeSpin, 0, "c-1", new Exactly([]), 0, 0).Refusal);
        Assert.Equal(Cc30SlotRefusal.InvalidBet, trial.Spin("58", "c-2", new Exactly([]), 0, 0).Refusal);

        Played(trial.Spin("55", picks[0].CommandId, new Exactly(picks[0].Draws), 0, 0));
        Assert.Equal(Cc30SlotRefusal.SessionOpen, trial.Spin("55", "c-3", new Exactly([]), 0, 0).Refusal);
        Assert.Equal(Cc30SlotRefusal.OutOfTurn, trial.Advance(PlayCommand.FreeSpin, 0, "c-4", new Exactly([]), 0, 0).Refusal);
        Assert.Equal(Cc30SlotRefusal.OutOfTurn, trial.Advance(PlayCommand.FreeSpinOption, 1, "c-5", new Exactly([]), 0, 0).Refusal);
        Assert.Equal(Cc30SlotRefusal.OutOfTurn, trial.Advance(PlayCommand.MiniGame, 15, "c-6", new Exactly([]), 0, 0).Refusal);

        // Refused, nothing moved: the pick the session waits for is its version 2.
        Assert.Equal(2, Played(trial.Advance(PlayCommand.MiniGame, picks[1].Argument, picks[1].CommandId, new Exactly(picks[1].Draws), 0, 0))["v"]!.GetValue<int>());
    }

    [Fact]
    public void A_trial_pool_of_a_bet_level_is_fed_by_its_spins_only()
    {
        var trial = NewTrial();
        var plain = Session(1)[0];
        var at55 = Played(trial.Spin("55", "c-1", new Exactly(plain.Draws), 0, 0));
        var at15 = Played(trial.Spin("15", "c-2", new Exactly(plain.Draws), 0, 0));

        // 220,000 a spin at 55: MINI 0.5% (1,100) on 500,000; 2,200 at 15: MINI 11 on 5,000. Every other pool at its seed.
        Assert.Equal(500_000 + 1_100, Pool(at55, "9929_5_MINI"));
        Assert.Equal(5_000, Pool(at55, "9929_1_MINI"));
        Assert.Equal(500_000 + 1_100, Pool(at15, "9929_5_MINI"));
        Assert.Equal(5_000 + 11, Pool(at15, "9929_1_MINI"));
        Assert.Equal(5_000_000_000, Pool(at15, "9929_7_GRAND"));
        Assert.Equal(28, at15["trialJpl"]!.AsArray().Count);
    }

    private static Cc30SlotTrial NewTrial() => new(new NaTraGame(), new NaTraFrames(), NaTraRecording.UserId);

    private static List<RecordedStep> Session(int session) => [.. NaTraRecording.Steps().Where(step => step.Session == session)];

    private static JsonObject Played(Cc30SlotTrialAnswer answer)
    {
        Assert.Null(answer.Refusal);
        return Assert.IsType<JsonObject>(answer.Frame);
    }

    private static long Pool(JsonObject frame, string key) =>
        long.Parse(frame["trialJpl"]!.AsArray().Select(entry => entry!.GetValue<string>()).Single(entry => entry.StartsWith(key + ";", StringComparison.Ordinal)).Split(';')[1], System.Globalization.CultureInfo.InvariantCulture);
}
