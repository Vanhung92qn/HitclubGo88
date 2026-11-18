using System.Text.Json.Nodes;
using Games.Slots;
using Games.Slots.Cc30;
using Games.Slots.Momotaro;
using Platform.GameHost.Games.Slots.Cc30;
using Platform.GameHost.Games.Slots.Momotaro;
using Platform.Infrastructure.Games.Slots.Cc30;

namespace Platform.GameHost.Tests.Slots;

/// <summary>
/// Momotaro's trial play (docs/HOP-DONG-SLOT-CC30-RESPIN.md §4.9.2): the client plays its recorded session back itself, then sends ngt, fgt
/// and rgt (GSS:462-531, 998-1006), answered by a <see cref="Cc30SlotTrial"/> in the socket's memory — every frame with the trial's keys and
/// its ten pools ("9812_9_GRAND" among them), a dog's respin on rgt and the free game on fgt as the real game plays them.
/// </summary>
public sealed class MomotaroTrialTests
{
    private const string UserId = "momotaro_trial";

    [Fact]
    public void A_trial_dog_respins_on_rgt_and_every_frame_carries_the_trials_keys()
    {
        var trial = new Cc30SlotTrial(new MomotaroGame(), new MomotaroFrames(), UserId);
        var random = new CryptoRandomSource();
        Assert.Equal(Cc30SlotRefusal.NoSession, trial.Advance(PlayCommand.Respin, 0, "r-0", random, 0, 0).Refusal);
        var respins = 0;
        for (var spin = 0; spin < 500 && respins < 5; spin++)
        {
            // The client's trial bet "90" (TRIAL_BET "9", MOCFG:61).
            var frame = Played(trial.Spin("90", $"n-{spin}", random, 0, 0));
            Assert.True(frame["isTrialMode"]!.GetValue<bool>());
            var pools = frame["trialJpl"]!.AsArray().Select(pool => pool!.GetValue<string>()).ToList();
            Assert.Equal(10, pools.Count);
            Assert.Contains(pools, pool => pool.StartsWith("9812_9_GRAND;", StringComparison.Ordinal));
            var steps = 0;
            while (frame["isF"]!.GetValue<string>() == "F")
            {
                if (frame["rRe"] is not null)
                {
                    Assert.Equal(Cc30SlotRefusal.OutOfTurn, trial.Advance(PlayCommand.FreeSpin, 0, $"x-{spin}-{steps}", random, 0, 0).Refusal);
                    var free = frame["s"]!.GetValue<int>() == 2;
                    frame = Played(trial.Advance(PlayCommand.Respin, 0, $"r-{spin}-{respins++}", random, 0, 0));
                    Assert.Equal((8, free ? 82 : 81), (frame["s"]!.GetValue<int>(), frame["ss"]!.GetValue<int>()));
                }
                else
                {
                    Assert.Equal(Cc30SlotRefusal.OutOfTurn, trial.Advance(PlayCommand.Respin, 0, $"y-{spin}-{steps}", random, 0, 0).Refusal);
                    frame = Played(trial.Advance(PlayCommand.FreeSpin, 0, $"f-{spin}-{++steps}", random, 0, 0));
                    Assert.Equal(2, frame["s"]!.GetValue<int>());
                    Assert.NotNull(frame["oKH"]!.GetValue<string>());
                }

                Assert.True(frame["isTrialMode"]!.GetValue<bool>());
                Assert.True(steps < 300, "A trial session ends.");
            }
        }

        Assert.True(respins >= 5, "Five respins in 500 trial spins of a dog 1 in 10.");
    }

    private static JsonObject Played(Cc30SlotTrialAnswer answer)
    {
        Assert.Null(answer.Refusal);
        return Assert.IsType<JsonObject>(answer.Frame);
    }
}
