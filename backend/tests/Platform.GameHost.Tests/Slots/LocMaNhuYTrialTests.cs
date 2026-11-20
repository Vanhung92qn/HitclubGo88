using System.Text.Json.Nodes;
using Games.Slots;
using Games.Slots.Cc30;
using Games.Slots.LocMaNhuY;
using Platform.GameHost.Games.Slots.Cc30;
using Platform.GameHost.Games.Slots.LocMaNhuY;
using Platform.Infrastructure.Games.Slots.Cc30;

namespace Platform.GameHost.Tests.Slots;

/// <summary>
/// Lộc Mã Như Ý's trial play (HOP-DONG-LOC-MA-NHU-Y.md §4.3): the client plays its recorded session back itself, then sends ngt and fgt,
/// answered by a <see cref="Cc30SlotTrial"/> in the socket's memory — every frame with the trial's keys and its ten pools, the Horses of a
/// level walking from one trial spin to the next as the real game's do, and the free game by the next mode each frame tells.
/// </summary>
public sealed class LocMaNhuYTrialTests
{
    private const string UserId = "locmanhuy_trial";

    [Fact]
    public void Trial_spins_walk_the_levels_horses_and_play_their_free_games_with_the_trials_keys()
    {
        var trial = new Cc30SlotTrial(new LocMaNhuYGame(), new LocMaNhuYFrames(), UserId);
        var random = new CryptoRandomSource();
        Assert.Equal(Cc30SlotRefusal.NoSession, trial.Advance(PlayCommand.FreeSpin, 0, "f-0", random, 0, 0).Refusal);
        var games = 0;
        var walked = 0;
        JsonObject? before = null;
        for (var spin = 0; spin < 2_000 && (games < 3 || walked < 20); spin++)
        {
            // The client's trial bet "70" (DEFAULT_TRIAL_BET_ID, LM:r001/GameConfig9756.ts:95).
            var frame = Played(trial.Spin("70", $"n-{spin}", random, 0, 0));
            Assert.True(frame["isTrialMode"]!.GetValue<bool>());
            var pools = frame["trialJpl"]!.AsArray().Select(pool => pool!.GetValue<string>()).ToList();
            Assert.Equal(10, pools.Count);
            Assert.Contains(pools, pool => pool.StartsWith("9756_a_GRAND;", StringComparison.Ordinal));

            // A Horse of the trial spin before stands one reel left (or two, or none: the left cell decides), or it left.
            if (before is not null && Horses(before).Any(column => column > 0) && before["sSm"]![0]!.GetValue<string>() == "E")
            {
                var now = Horses((JsonObject)(frame["mx0"] is { } grid ? new JsonObject { ["mx"] = grid.DeepClone() } : frame));
                Assert.Equal(Horses(before).Where(column => column > 0).Select(column => column - 1), now);
                walked++;
            }

            before = frame;
            games += frame["fg"] is null ? 0 : 1;
            while (frame["isF"]!.GetValue<string>() == "F")
            {
                Assert.Equal(2, frame["nm"]!.GetValue<int>());
                frame = Played(trial.Advance(PlayCommand.FreeSpin, 0, $"f-{spin}-{frame["v"]}", random, 0, 0));
                Assert.Equal(2, frame["s"]!.GetValue<int>());
                Assert.True(frame["isTrialMode"]!.GetValue<bool>());
            }

            Assert.Equal(1, frame["nm"]!.GetValue<int>());
        }

        Assert.True(games >= 3 && walked >= 20, $"{games} trial free games, {walked} walks seen.");
    }

    // The reels whose three cells are a Horse.
    private static IEnumerable<int> Horses(JsonObject frame)
    {
        var grid = frame["mx"]!.AsArray().Select(cell => cell!.GetValue<string>()).ToList();
        return Enumerable.Range(0, LocMaNhuYSymbols.Columns).Where(column => grid[column * 3].StartsWith('K'));
    }

    private static JsonObject Played(Cc30SlotTrialAnswer answer)
    {
        Assert.Null(answer.Refusal);
        return Assert.IsType<JsonObject>(answer.Frame);
    }
}
