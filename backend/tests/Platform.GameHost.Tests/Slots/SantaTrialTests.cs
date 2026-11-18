using System.Globalization;
using System.Text.Json.Nodes;
using Games.Slots;
using Games.Slots.Cc30;
using Games.Slots.Santa;
using Platform.GameHost.Games.Slots.Cc30;
using Platform.GameHost.Games.Slots.Santa;
using Platform.Infrastructure.Games.Slots.Cc30;

namespace Platform.GameHost.Tests.Slots;

/// <summary>
/// Santa's trial play (docs/THIET-KE-SLOT-CC30-CASCADE.md C7, SA2; HOP-DONG-SLOT-CC30-CASCADE §3.14): the client plays its recorded session
/// back itself, then sends ngt, rgt and fgt — a bought free game too, which its trial screen can send (UIM:393-395) — answered by a
/// <see cref="Cc30SlotTrial"/> in the socket's memory: every frame with the trial's keys and the ten pools, tumbles on rgt and spins on fgt
/// as the real game plays them, each paid trial spin feeding its pool 1% of what it cost, a bought one 1% of its price.
/// </summary>
public sealed class SantaTrialTests
{
    private const string UserId = "santa_trial";

    [Fact]
    public void A_trial_session_tumbles_on_rgt_spins_on_fgt_is_bought_too_and_every_frame_carries_the_trials_keys_and_its_ten_pools()
    {
        var trial = new Cc30SlotTrial(new SantaGame(), new SantaFrames(), UserId);
        var random = new CryptoRandomSource();
        Assert.Equal(Cc30SlotRefusal.NoSession, trial.Advance(PlayCommand.Respin, 0, "r-0", random, 0, 0).Refusal);
        var (tumbles, spins) = (0, 0);
        long? level4 = null;
        for (var session = 0; session < 80; session++)
        {
            // TRIAL_BET "4" (Config9780.ts:41-55): 10,000 a spin; every eighth session the free game bought for 1,000,000.
            var bought = session % 8 == 7;
            var frame = Played(trial.Spin(bought ? "41" : "40", $"n-{session}", random, 0, 0));
            var pools = Pools(frame);
            Assert.Equal(10, pools.Count);
            Assert.Equal(500_000_000L, pools["9780_a_GRAND"]);
            var pool = pools["9780_4_GRAND"];
            Assert.True(pool >= 5_000_000);
            if (level4 is { } before)
            {
                Assert.Equal(before + (bought ? 10_000 : 100), pool);
            }

            if (bought)
            {
                Assert.Equal(3, frame["mx"]!.AsArray().Count(cell => cell!.GetValue<string>() == "A"));
            }

            var step = 0;
            while (frame["isF"]!.GetValue<string>() == "F")
            {
                var (command, other) = frame["rRe"] is not null ? (PlayCommand.Respin, PlayCommand.FreeSpin) : (PlayCommand.FreeSpin, PlayCommand.Respin);
                Assert.Equal(Cc30SlotRefusal.OutOfTurn, trial.Advance(other, 0, $"x-{session}-{step}", random, 0, 0).Refusal);
                Assert.Equal(Cc30SlotRefusal.SessionOpen, trial.Spin("40", $"o-{session}-{step}", random, 0, 0).Refusal);
                frame = Played(trial.Advance(command, 0, $"s-{session}-{step++}", random, 0, 0));
                Assert.Equal(command == PlayCommand.Respin ? 8 : 2, frame["s"]!.GetValue<int>());
                tumbles += command == PlayCommand.Respin ? 1 : 0;
                spins += command == PlayCommand.FreeSpin ? 1 : 0;
            }

            level4 = Pools(frame)["9780_4_GRAND"];
        }

        // Ten bought free games of 8 spins and more; a tumble every few paid spins.
        Assert.True(spins >= 80, $"{spins} free spins");
        Assert.True(tumbles >= 20, $"{tumbles} tumbles");
    }

    private static JsonObject Played(Cc30SlotTrialAnswer answer)
    {
        Assert.Null(answer.Refusal);
        var frame = answer.Frame!;
        Assert.True(frame["isTrialMode"]!.GetValue<bool>());
        return frame;
    }

    private static Dictionary<string, long> Pools(JsonObject frame) =>
        frame["trialJpl"]!.AsArray().Select(pool => pool!.GetValue<string>()).Where(pool => pool.StartsWith("9780_", StringComparison.Ordinal))
            .ToDictionary(pool => pool.Split(';')[0], pool => long.Parse(pool.Split(';')[1], CultureInfo.InvariantCulture));
}
