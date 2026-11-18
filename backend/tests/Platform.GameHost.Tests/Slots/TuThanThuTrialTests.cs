using System.Globalization;
using System.Text.Json.Nodes;
using Games.Slots;
using Games.Slots.Cc30;
using Games.Slots.TuThanThu;
using Platform.GameHost.Games.Slots.Cc30;
using Platform.GameHost.Games.Slots.TuThanThu;
using Platform.Infrastructure.Games.Slots.Cc30;

namespace Platform.GameHost.Tests.Slots;

/// <summary>
/// Tứ Thần Thú's trial play (docs/THIET-KE-SLOT-CC30-CASCADE.md C7; HOP-DONG-SLOT-CC30-CASCADE §2.11): the client plays its three recorded
/// sessions back itself, then sends ngt and fgt, answered by a <see cref="Cc30SlotTrial"/> in the socket's memory — every frame with the
/// trial's keys and its eight pools, a chain stepped fgt by fgt as the real game plays it, each paid trial spin feeding its pool 1%.
/// </summary>
public sealed class TuThanThuTrialTests
{
    private const string UserId = "tuthan_trial";

    [Fact]
    public void A_trial_chain_steps_on_fgt_and_every_frame_carries_the_trials_keys_and_its_eight_pools()
    {
        var trial = new Cc30SlotTrial(new TuThanThuGame(), new TuThanThuFrames(), UserId);
        var random = new CryptoRandomSource();
        Assert.Equal(Cc30SlotRefusal.NoSession, trial.Advance(PlayCommand.FreeSpin, 0, "f-0", random, 0, 0).Refusal);
        var chains = 0;
        long? level3 = null;
        for (var spin = 0; spin < 60; spin++)
        {
            // TRIAL_BET "3" (Config9948.ts:57-59): 10,000 a spin.
            var frame = Played(trial.Spin("30", $"n-{spin}", random, 0, 0));
            var pools = Pools(frame);
            Assert.Equal(8, pools.Count);
            Assert.Equal(500_000_000L, pools["9966_8_GRAND"]);
            var pool = pools["9966_3_GRAND"];
            Assert.True(pool >= 10_000_000);
            if (level3 is { } before && frame["jp"] is null)
            {
                Assert.Equal(before + 100, pool);
            }

            var steps = 0;
            while (frame["isF"]!.GetValue<string>() == "F")
            {
                Assert.Equal(Cc30SlotRefusal.OutOfTurn, trial.Advance(PlayCommand.Respin, 0, $"r-{spin}-{steps}", random, 0, 0).Refusal);
                frame = Played(trial.Advance(PlayCommand.FreeSpin, 0, $"f-{spin}-{steps++}", random, 0, 0));
                Assert.True(frame["isTrialMode"]!.GetValue<bool>());
                Assert.Equal(2, frame["s"]!.GetValue<int>());
            }

            chains += steps > 0 ? 1 : 0;
            level3 = Pools(frame)["9966_3_GRAND"];
        }

        Assert.True(chains >= 10, $"{chains} chains in 60 trial spins of a chain 1 in 1.7.");
    }

    private static JsonObject Played(Cc30SlotTrialAnswer answer)
    {
        Assert.Null(answer.Refusal);
        var frame = answer.Frame!;
        Assert.True(frame["isTrialMode"]!.GetValue<bool>());
        return frame;
    }

    private static Dictionary<string, long> Pools(JsonObject frame) =>
        frame["trialJpl"]!.AsArray().Select(pool => pool!.GetValue<string>()).Where(pool => pool.StartsWith("9966_", StringComparison.Ordinal))
            .ToDictionary(pool => pool.Split(';')[0], pool => long.Parse(pool.Split(';')[1], CultureInfo.InvariantCulture));
}
