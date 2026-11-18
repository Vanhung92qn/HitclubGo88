using Games.Slots.Cc30;
using Platform.GameHost.Games.Slots.Cc30;

namespace Platform.GameHost.Tests.Slots;

/// <summary>
/// What every version's frames write of a bet level (docs/THIET-KE-SLOT-CC30-RESPIN.md §4 L2): the client keys a level by the first
/// character of its mb entry (Director.ts:404-416), and a pool by "&lt;service&gt;_&lt;key&gt;_&lt;TYPE&gt;" (Jackpot.ts:117-120) — the
/// tenth is "a" in both (Bí Ngô's DEFAULT_TRIAL_JACKPOT "9801_a_GRAND", Config9801.ts:44-55).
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
        Assert.Equal("9801_a_GRAND", Cc30SlotFrame.PoolKey("9801", 10, JackpotTier.Grand));
        Assert.Equal("9801_9_GRAND", Cc30SlotFrame.PoolKey("9801", 9, JackpotTier.Grand));
    }
}
