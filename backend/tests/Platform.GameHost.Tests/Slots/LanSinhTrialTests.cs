using System.Globalization;
using System.Text.Json.Nodes;
using Games.Slots;
using Games.Slots.Cc30;
using Games.Slots.LanSinh;
using Platform.GameHost.Games.Slots.Cc30;
using Platform.GameHost.Games.Slots.LanSinh;
using Platform.Infrastructure.Games.Slots.Cc30;

namespace Platform.GameHost.Tests.Slots;

/// <summary>
/// Lân Sinh's trial play (docs/HOP-DONG-SLOT-CC30-WAYS.md §2.11; the family's Cc30SlotTrial): the client plays its recorded session back
/// itself, then sends ngt, fgt and mgt, answered in the socket's memory — every frame with the trial's keys and its 40 pools ("9738_a_GRAND"
/// among them), Lì Xì and free spins as the real game plays them, a pop paying the trial pool and bringing it back to its seed.
/// </summary>
public sealed class LanSinhTrialTests
{
    private const string UserId = "lansinh_trial";

    [Fact]
    public void Trial_spins_play_li_xi_and_free_spins_out_with_the_trials_keys_and_its_40_pools()
    {
        var trial = new Cc30SlotTrial(new LanSinhGame(), new LanSinhFrames(), UserId);
        var random = new CryptoRandomSource();
        Assert.Equal(Cc30SlotRefusal.NoSession, trial.Advance(PlayCommand.MiniGame, 0, "m-0", random, 0, 0).Refusal);
        var free = 0;
        var pops = 0;
        for (var spin = 0; spin < 30_000 && (free < 3 || pops < 1); spin++)
        {
            var frame = Played(trial.Spin("50", $"n-{spin}", random, 0, 0));
            Assert.True(frame["isTrialMode"]!.GetValue<bool>());
            var pools = Pools(frame);
            Assert.Equal(40, pools.Count);
            Assert.True(pools.ContainsKey("9738_a_GRAND"));
            free += frame["fg"] is null ? 0 : 1;
            var steps = 0;
            while (frame["isF"]!.GetValue<string>() == "F")
            {
                if (frame["bRe"] is not null)
                {
                    Assert.Equal(Cc30SlotRefusal.OutOfTurn, trial.Advance(PlayCommand.FreeSpin, 0, $"x-{spin}-{steps}", random, 0, 0).Refusal);
                    var closed = frame["lrea"]!.AsArray().Select(cell => cell!.GetValue<int>()).ToList();
                    frame = Played(trial.Advance(PlayCommand.MiniGame, closed[^1], $"m-{spin}-{++steps}", random, 0, 0));
                    if (frame["jp"] is { } jp)
                    {
                        pops++;
                        // The pool paid as it stood, then back to its seed: what the next frame's trialJpl tells.
                        var key = jp.AsArray()[0]!.GetValue<string>().Split(';')[0];
                        Assert.Equal(Seed(key), Pools(frame)[key]);
                        Assert.Equal(frame["jpAmt"]!.GetValue<long>() + (2L * LuckyEnvelopes.ExtraOf(TierOf(key)) * 1_000), frame["wa"]!.GetValue<long>());
                    }
                }
                else
                {
                    frame = Played(trial.Advance(PlayCommand.FreeSpin, 0, $"f-{spin}-{++steps}", random, 0, 0));
                }

                Assert.True(frame["isTrialMode"]!.GetValue<bool>());
                Assert.True(steps < 500, "A trial session ends.");
            }
        }

        Assert.True(free >= 3 && pops >= 1, $"Free games {free}, pops {pops} in the trial run.");
    }

    private static Dictionary<string, long> Pools(JsonObject frame) =>
        frame["trialJpl"]!.AsArray().Select(pool => pool!.GetValue<string>().Split(';'))
            .ToDictionary(parts => parts[0], parts => (long)decimal.Parse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture));

    private static JackpotTier TierOf(string key) => Enum.Parse<JackpotTier>(key.Split('_')[2], ignoreCase: true);

    // A pool of "50": its seed, so many coins of 1,000.
    private static long Seed(string key) => LanSinhGame.Pools.Seed(TierOf(key), LanSinhGame.Ladder.Of("50")!.Value);

    private static JsonObject Played(Cc30SlotTrialAnswer answer)
    {
        Assert.Null(answer.Refusal);
        return Assert.IsType<JsonObject>(answer.Frame);
    }
}
