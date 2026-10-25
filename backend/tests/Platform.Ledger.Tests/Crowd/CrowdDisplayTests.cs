using Games.TaiXiu;
using Platform.Infrastructure.Games.Crowd;

namespace Platform.Ledger.Tests.Crowd;

/// <summary>
/// How a round's crowd is shown (P7c §6.2): a chunk's bet becomes the shares stored with it, at its place and time; its
/// refund is spread from the last share back, adding up to the bet's exactly; and a chunk that does not add up to its bet —
/// or a pool's bet without its chunk — is never shown at all.
/// </summary>
public sealed class CrowdDisplayTests
{
    private static readonly DateTimeOffset Early = new(2026, 10, 14, 1, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset Late = Early.AddSeconds(3);

    [Theory]
    [InlineData(new long[] { 50, 20, 30 }, 40, new long[] { 0, 10, 30 })]
    [InlineData(new long[] { 50, 20, 30 }, 0, new long[] { 0, 0, 0 })]
    [InlineData(new long[] { 50, 20, 30 }, 100, new long[] { 50, 20, 30 })]
    [InlineData(new long[] { 50, 20, 30 }, 51, new long[] { 1, 20, 30 })]
    [InlineData(new long[] { 70 }, 25, new long[] { 25 })]
    public void A_chunks_refund_goes_to_its_last_shares_first(long[] amounts, long refund, long[] expected)
    {
        Assert.Equal(expected, CrowdDisplay.RefundShares(amounts, refund));
    }

    [Fact]
    public void Spread_over_any_shares_the_refund_adds_up_and_at_most_one_share_is_refunded_in_part()
    {
        var random = new Random(23);
        for (var i = 0; i < 5_000; i++)
        {
            var amounts = Enumerable.Range(0, 1 + random.Next(80)).Select(_ => 1_000L * (1 + random.Next(500))).ToArray();
            var refund = random.NextInt64(0, amounts.Sum() + 1);

            var refunds = CrowdDisplay.RefundShares(amounts, refund);

            Assert.Equal(refund, refunds.Sum());
            Assert.True(refunds.Zip(amounts).Count(p => p.First > 0 && p.First < p.Second) <= 1);
            // From the last back: once a share is not refunded whole, no earlier one is refunded at all.
            var notWhole = amounts.Length - 1;
            while (notWhole >= 0 && refunds[notWhole] == amounts[notWhole])
            {
                notWhole--;
            }

            Assert.All(refunds.Take(Math.Max(0, notWhole)), r => Assert.Equal(0, r));
        }
    }

    [Fact]
    public void A_chunk_is_shown_as_its_shares_at_its_bets_place_and_time()
    {
        var person = Bet(Side.Tai, "nguoithat1", 30_000, 0, Early);
        var chunk = Bet(Side.Tai, "quytai0001", 70_000, 25_000, Late, byCrowd: true);
        var other = Bet(Side.Xiu, "nguoithat2", 45_000, 0, Late);

        var rows = CrowdDisplay.Expand(1, [person, chunk, other], new Dictionary<Guid, StoredChunk>
        {
            [chunk.RequestId] = new(["anhtuan88", "be_meo", "anhtuan88"], [50_000, 10_000, 10_000]),
        });

        Assert.Equal(
            [
                "1 nguoithat1 30000 0 0",
                "1 anhtuan88 50000 5000 3",
                "1 be_meo 10000 10000 3",
                "1 anhtuan88 10000 10000 3",
                "2 nguoithat2 45000 0 3",
            ],
            rows.Select(r => $"{(int)r.Side} {r.DisplayName} {r.Amount} {r.Refund} {(r.PlacedAt - Early).TotalSeconds}"));
        Assert.DoesNotContain("quytai0001", rows.Select(r => r.DisplayName)); // the pool's own name is never shown
    }

    [Fact]
    public void A_crowd_that_does_not_add_up_is_not_shown()
    {
        var chunk = Bet(Side.Xiu, "quyxiu0001", 70_000, 0, Late, byCrowd: true);

        Assert.Throws<CrowdDisplayException>(() => CrowdDisplay.Expand(1, [chunk], new Dictionary<Guid, StoredChunk>
        {
            [chunk.RequestId] = new(["a1b2c3"], [69_000]), // the shares are not the bet
        }));
        Assert.Throws<CrowdDisplayException>(() => CrowdDisplay.Expand(1, [chunk], new Dictionary<Guid, StoredChunk>
        {
            [chunk.RequestId] = new(["a1b2c3"], [35_000, 35_000]), // a share without its name (an identity gone)
        }));
        Assert.Throws<CrowdDisplayException>(() => CrowdDisplay.Expand(1, [chunk], new Dictionary<Guid, StoredChunk>())); // no chunk
    }

    private static ReadBet Bet(Side side, string name, long amount, long refund, DateTimeOffset at, bool byCrowd = false) =>
        new(side, name, amount, refund, at, Guid.NewGuid(), byCrowd);
}
