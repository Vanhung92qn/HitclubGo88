using System.Text.Json.Nodes;
using Games.Slots;
using Games.Slots.BiNgo;
using Games.Slots.Cc30;
using Platform.GameHost.Games.Slots.BiNgo;
using Platform.GameHost.Games.Slots.Cc30;
using Platform.Infrastructure.Games.Slots.Cc30;

namespace Platform.GameHost.Tests.Slots;

/// <summary>
/// Bí Ngô's trial play (docs/THIET-KE-SLOT-CC30-RESPIN.md R6; HOP-DONG §2.8): the client plays its recorded session back itself, then
/// sends ngt, rgt and fgt (gameStateSlot.ts:217, 327, 998-1001), answered by a <see cref="Cc30SlotTrial"/> in the socket's memory —
/// every frame with the trial's keys and its ten pools ("9801_a_GRAND" among them), respins and free spins as the real game plays
/// them, each level's moon from 0 (DataStore9801.ts:126-129) carried from trial spin to trial spin.
/// </summary>
public sealed class BiNgoTrialTests
{
    private const string UserId = "bingo_trial";

    [Fact]
    public void A_trial_spin_whose_wilds_are_held_respins_on_rgt_and_every_frame_carries_the_trials_keys()
    {
        var trial = new Cc30SlotTrial(new BiNgoGame(), new BiNgoFrames(), UserId);
        var random = new CryptoRandomSource();
        Assert.Equal(Cc30SlotRefusal.NoSession, trial.Advance(PlayCommand.Respin, 0, "r-0", random, 0, 0).Refusal);
        var respins = 0;
        for (var spin = 0; spin < 400 && respins < 5; spin++)
        {
            var frame = Played(trial.Spin("a0", $"n-{spin}", random, 0, 0));
            Assert.True(frame["isTrialMode"]!.GetValue<bool>());
            var pools = frame["trialJpl"]!.AsArray().Select(pool => pool!.GetValue<string>()).ToList();
            Assert.Equal(10, pools.Count);
            Assert.Contains(pools, pool => pool.StartsWith("9801_a_GRAND;", StringComparison.Ordinal));
            while (frame["isF"]!.GetValue<string>() == "F")
            {
                if (frame["rg"] is not null)
                {
                    Assert.Equal(Cc30SlotRefusal.OutOfTurn, trial.Advance(PlayCommand.FreeSpin, 0, $"x-{spin}", random, 0, 0).Refusal);
                    frame = Played(trial.Advance(PlayCommand.Respin, 0, $"r-{spin}-{respins++}", random, 0, 0));
                    Assert.Equal((8, 81), (frame["s"]!.GetValue<int>(), frame["ss"]!.GetValue<int>()));
                }
                else
                {
                    frame = Played(trial.Advance(PlayCommand.FreeSpin, 0, $"f-{spin}-{Guid.NewGuid():N}", random, 0, 0));
                }

                Assert.True(frame["isTrialMode"]!.GetValue<bool>());
            }
        }

        Assert.True(respins >= 5, "Five respins in 400 trial spins of chains 1 in 9.");
    }

    [Fact]
    public void Each_level_carries_its_own_moon_from_0_through_trial_play_and_a_full_one_opens_the_free_game()
    {
        var trial = new Cc30SlotTrial(new BiNgoGame(), new BiNgoFrames(), UserId);
        var random = new CryptoRandomSource();
        var moon = 0;
        var opened = false;
        for (var spin = 0; spin < 5_000 && !opened; spin++)
        {
            var frame = Played(trial.Spin("70", $"n-{spin}", random, 0, 0));
            var steps = 0;
            while (true)
            {
                var told = frame["tFp"]!.GetValue<int>();
                Assert.True(told >= moon || frame["fg"] is not null || told == BiNgoGame.FullMoon, "The moon never goes back but through the free game.");
                if (frame["fg"] is not null && frame["s"]!.GetValue<int>() != 2)
                {
                    Assert.Equal((8, 8, 4), (frame["fg"]!.GetValue<int>(), frame["fRe"]!.GetValue<int>(), told));
                    opened = true;
                }

                moon = told == BiNgoGame.FullMoon ? 0 : told;
                if (frame["isF"]!.GetValue<string>() == "T")
                {
                    break;
                }

                var command = frame["rg"] is not null ? PlayCommand.Respin : PlayCommand.FreeSpin;
                frame = Played(trial.Advance(command, 0, $"s-{spin}-{++steps}", random, 0, 0));
            }

            // Another level never played in trial starts at 0, whatever "70" carries.
            if (spin == 0)
            {
                var other = Played(trial.Spin("10", "other", random, 0, 0));
                Assert.True(other["tFp"]!.GetValue<int>() <= 2);
                while (other["isF"]!.GetValue<string>() == "F")
                {
                    other = Played(trial.Advance(other["rg"] is not null ? PlayCommand.Respin : PlayCommand.FreeSpin, 0, $"o-{Guid.NewGuid():N}", random, 0, 0));
                }
            }
        }

        Assert.True(opened, "No free game in 5,000 trial spins of a game that opens one 1 in 123.");
    }

    private static JsonObject Played(Cc30SlotTrialAnswer answer)
    {
        Assert.Null(answer.Refusal);
        return Assert.IsType<JsonObject>(answer.Frame);
    }
}
