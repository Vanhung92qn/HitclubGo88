using System.Text.Json.Nodes;
using Games.Slots;
using Games.Slots.Cc30;
using Games.Slots.Frankenstein;
using Platform.GameHost.Games.Slots.Cc30;
using Platform.GameHost.Games.Slots.Frankenstein;
using Platform.Infrastructure.Games.Slots.Cc30;

namespace Platform.GameHost.Tests.Slots;

/// <summary>
/// Frankenstein's trial play (docs/THIET-KE-SLOT-CC30-RESPIN.md R6; HOP-DONG §3.9.2): the client plays its recorded session back itself,
/// then sends ngt, fgt and rgt (SL:7577-7590, 7632-7640, 7726-7734), answered by a <see cref="Cc30SlotTrial"/> in the socket's memory —
/// every frame with the trial's keys and its ten pools ("9765_a_GRAND" among them), the free game and its respins as the real game
/// plays them, by the next mode each frame tells.
/// </summary>
public sealed class FrankensteinTrialTests
{
    private const string UserId = "frankenstein_trial";

    [Fact]
    public void A_trial_free_game_respins_on_rgt_and_every_frame_carries_the_trials_keys()
    {
        var trial = new Cc30SlotTrial(new FrankensteinGame(), new FrankensteinFrames(), UserId);
        var random = new CryptoRandomSource();
        Assert.Equal(Cc30SlotRefusal.NoSession, trial.Advance(PlayCommand.Respin, 0, "r-0", random, 0, 0).Refusal);
        var games = 0;
        var respins = 0;
        for (var spin = 0; spin < 3_000 && respins < 5; spin++)
        {
            // The client's trial bet "40" (DEFAULT_TRIAL_BET_ID, FR:r001/GameConfig97652.ts:27).
            var frame = Played(trial.Spin("40", $"n-{spin}", random, 0, 0));
            Assert.True(frame["isTrialMode"]!.GetValue<bool>());
            var pools = frame["trialJpl"]!.AsArray().Select(pool => pool!.GetValue<string>()).ToList();
            Assert.Equal(10, pools.Count);
            Assert.Contains(pools, pool => pool.StartsWith("9765_a_GRAND;", StringComparison.Ordinal));
            games += frame["fg"] is null ? 0 : 1;
            var steps = 0;
            while (frame["isF"]!.GetValue<string>() == "F")
            {
                if (frame["nm"]!.GetValue<int>() == 8)
                {
                    Assert.Equal(Cc30SlotRefusal.OutOfTurn, trial.Advance(PlayCommand.FreeSpin, 0, $"x-{spin}-{steps}", random, 0, 0).Refusal);
                    frame = Played(trial.Advance(PlayCommand.Respin, 0, $"r-{spin}-{respins++}", random, 0, 0));
                    Assert.Equal((8, "1:2:8"), (frame["s"]!.GetValue<int>(), frame["fm"]!.GetValue<string>()));
                    Assert.NotNull(frame["nIr"]);
                }
                else
                {
                    Assert.Equal(Cc30SlotRefusal.OutOfTurn, trial.Advance(PlayCommand.Respin, 0, $"y-{spin}-{steps}", random, 0, 0).Refusal);
                    frame = Played(trial.Advance(PlayCommand.FreeSpin, 0, $"f-{spin}-{++steps}", random, 0, 0));
                    Assert.Equal(2, frame["s"]!.GetValue<int>());
                }

                Assert.True(frame["isTrialMode"]!.GetValue<bool>());
            }

            Assert.Equal(1, frame["nm"]!.GetValue<int>());
        }

        Assert.True(respins >= 5, $"Five respins in 3,000 trial spins of a free game 1 in 147 ({games} free games).");
    }

    private static JsonObject Played(Cc30SlotTrialAnswer answer)
    {
        Assert.Null(answer.Refusal);
        return Assert.IsType<JsonObject>(answer.Frame);
    }
}
