using System.Globalization;
using System.Text.Json.Nodes;
using Games.Slots;
using Games.Slots.Cc30;
using Games.Slots.TayDu;
using Platform.GameHost.Games.Slots.Cc30;
using Platform.GameHost.Games.Slots.TayDu;
using Platform.Infrastructure.Games.Slots.Cc30;

namespace Platform.GameHost.Tests.Slots;

/// <summary>
/// Tây Du's trial play (docs/HOP-DONG-SLOT-CC30-WAYS.md §3.9; the family's Cc30SlotTrial): the client plays its three recorded sessions back
/// itself, then sends ngt, fgt and mgt — no fot — answered in the socket's memory: every frame with the trial's keys and its 18 pools
/// ("9956_6_GRAND" among them), Tiệc Bàn Đào and the free game as the real game plays them, a pop paying the trial pool alone and bringing it
/// back to its seed.
/// </summary>
public sealed class TayDuTrialTests
{
    private const string UserId = "taydu_trial";

    [Fact]
    public void Trial_spins_play_tiec_ban_dao_and_the_free_game_out_with_the_trials_keys_and_its_18_pools()
    {
        var trial = new Cc30SlotTrial(new TayDuGame(), new TayDuFrames(), UserId);
        var random = new CryptoRandomSource();
        Assert.Equal(Cc30SlotRefusal.NoSession, trial.Advance(PlayCommand.FreeSpin, 0, "f-0", random, 0, 0).Refusal);
        var free = 0;
        var pops = 0;
        for (var spin = 0; spin < 20_000 && (free < 2 || pops < 2); spin++)
        {
            var frame = Played(trial.Spin("50", $"n-{spin}", random, 0, 0));
            Assert.True(frame["isTrialMode"]!.GetValue<bool>());
            var pools = Pools(frame);
            Assert.Equal(18, pools.Count);
            Assert.True(pools.ContainsKey("9956_6_GRAND"));
            free += frame["fg"] is null ? 0 : 1;
            var steps = 0;
            while (frame["isF"]!.GetValue<string>() == "F")
            {
                var peaches = frame["jp"] is null && (frame["s"]!.GetValue<int>() == 4 || (frame["s"]!.GetValue<int>() == 1 && frame["bg"] is not null));
                if (peaches)
                {
                    Assert.Equal(Cc30SlotRefusal.OutOfTurn, trial.Advance(PlayCommand.FreeSpin, 0, $"x-{spin}-{steps}", random, 0, 0).Refusal);
                    var board = frame["bMx"]?.AsArray().Select(cell => cell!.GetValue<int>()).ToList() ?? [.. new int[9]];
                    frame = Played(trial.Advance(PlayCommand.MiniGame, board.IndexOf(0) + 1, $"m-{spin}-{++steps}", random, 0, 0));
                    if (frame["jp"] is { } jp)
                    {
                        pops++;

                        // The pool paid as it stood, then back to its seed: what the next frame's trialJpl tells; nothing paid on top.
                        var key = jp.AsArray()[0]!.GetValue<string>().Split(';')[0];
                        Assert.Equal(Seed(key), Pools(frame)[key]);
                        Assert.Null(frame["wa"]);
                    }
                }
                else
                {
                    frame = Played(trial.Advance(PlayCommand.FreeSpin, 0, $"f-{spin}-{++steps}", random, 0, 0));
                    Assert.Equal(2, frame["s"]!.GetValue<int>());
                    Assert.NotNull(frame["mul"]);
                }

                Assert.True(frame["isTrialMode"]!.GetValue<bool>());
                Assert.True(steps < 40, "A trial session ends.");
            }
        }

        Assert.True(free >= 2 && pops >= 2, $"Free games {free}, pops {pops} in the trial run.");
    }

    private static Dictionary<string, long> Pools(JsonObject frame) =>
        frame["trialJpl"]!.AsArray().Select(pool => pool!.GetValue<string>().Split(';'))
            .Where(parts => parts[0].StartsWith("9956_", StringComparison.Ordinal))
            .ToDictionary(parts => parts[0], parts => (long)decimal.Parse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture));

    private static JackpotTier TierOf(string key) => Enum.Parse<JackpotTier>(key.Split('_')[2], ignoreCase: true);

    // A pool of "50": its seed, so many coins of 1,000.
    private static long Seed(string key) => TayDuGame.Pools.Seed(TierOf(key), TayDuGame.Ladder.Of("50")!.Value);

    private static JsonObject Played(Cc30SlotTrialAnswer answer)
    {
        Assert.Null(answer.Refusal);
        return Assert.IsType<JsonObject>(answer.Frame);
    }
}
