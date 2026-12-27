using Games.Slots.Cc30;
using Platform.GameHost.Games.Slots.Cc30;
using Platform.GameHost.Games.Slots.Witcher;

namespace Platform.GameHost.Tests.Slots;

/// <summary>
/// What every version's frames write of a bet level (docs/cong/go88/THIET-KE-SLOT-WITCHER.md §4): the client keys a level by the first
/// character of its mb entry (Director.js:325-331), and a pool by "&lt;prefix&gt;&lt;key&gt;_&lt;TIER&gt;" (T322/Jackpot.js:108, :253-258) — the
/// tenth level's key is "a", not "10", which the client would read as a second level 1.
/// </summary>
public sealed class Cc30SlotFrameTests
{
    [Fact]
    public void A_tenth_level_is_written_a_in_mb_and_in_a_pools_key()
    {
        long[] totals = [1_500, 3_000, 6_000, 15_000, 30_000, 60_000, 150_000, 300_000, 600_000, 1_500_000];
        Assert.Equal(
            "1;1500,2;3000,3;6000,4;15000,5;30000,6;60000,7;150000,8;300000,9;600000,a;1500000",
            Cc30SlotFrame.Ladder(totals));
        Assert.Equal("9801_a_GRAND", Cc30SlotFrame.PoolKey("9801_", 10, JackpotTier.Grand));
        Assert.Equal("9801_9_GRAND", Cc30SlotFrame.PoolKey("9801_", 9, JackpotTier.Grand));
    }

    [Fact]
    public void The_witchers_one_pool_is_keyed_by_its_prefix_and_tier_with_no_bet_level()
    {
        Assert.Equal("TWITCHER_JP_", WitcherFrames.Prefix);
        // The Witcher leaves the bet level OUT: its client reads jackpotData[JP_NAMES[0]], the bare tier (T553/Jackpot9985.js:20-31),
        // so every bet level asks the one pool by the one key.
        Assert.Equal("TWITCHER_JP_GRAND", WitcherFrames.PoolKey);
        var frames = new WitcherFrames();
        Assert.Equal("TWITCHER_JP_GRAND", ((ICc30SlotFrames)frames).PoolKeyOf(1, JackpotTier.Grand));
        Assert.Equal("TWITCHER_JP_GRAND", ((ICc30SlotFrames)frames).PoolKeyOf(5, JackpotTier.Grand));
    }
}
