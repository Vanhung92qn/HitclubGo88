using System.Text.Json.Nodes;
using Games.Keno.TwentyOfEighty;
using Platform.Core.Time;
using Platform.GameHost.Games.Keno.TwentyOfEighty;
using Platform.Infrastructure.Games.Keno.TwentyOfEighty;

namespace Platform.GameHost.Tests;

/// <summary>A bet of Keno 2415's "Kết quả cược" popup as the page reads it (docs/cong/go88/HOP-DONG-KENO.md §4.6), pure.</summary>
public sealed class KenoTwentyOfEightyBodiesTests
{
    private static readonly BusinessCalendar Calendar = BusinessCalendar.FromTimeZoneId(BusinessCalendar.DefaultTimeZoneId);

    /// <summary>Balls 1 to 20: their sum is 210, so "small" wins and "big" loses.</summary>
    private static readonly TwentyOfEightyDraw SmallWins = TwentyOfEightyDraw.FromOrder(Enumerable.Range(1, 20));

    [Theory]
    [InlineData(KenoTwentyOfEightyRoundStatus.Open, TwentyOfEightyBetType.Small, "1", "0")]
    [InlineData(KenoTwentyOfEightyRoundStatus.Closed, TwentyOfEightyBetType.Small, "1", "0")]
    [InlineData(KenoTwentyOfEightyRoundStatus.Voiding, TwentyOfEightyBetType.Small, "1", "0")]
    [InlineData(KenoTwentyOfEightyRoundStatus.Settled, TwentyOfEightyBetType.Small, "2", "9.5")]
    [InlineData(KenoTwentyOfEightyRoundStatus.Settled, TwentyOfEightyBetType.Big, "3", "-10")]
    [InlineData(KenoTwentyOfEightyRoundStatus.Voided, TwentyOfEightyBetType.Small, "4", "0")]
    public void A_bet_tells_what_became_of_it_and_its_net(KenoTwentyOfEightyRoundStatus round, TwentyOfEightyBetType gate, string status, string net)
    {
        var bet = new KenoTwentyOfEightyBetRecord(7, Guid.Empty, 5, 3, gate, 10_000, 195, new DateTimeOffset(2026, 12, 26, 3, 0, 0, TimeSpan.Zero));
        var line = KenoTwentyOfEightyBodies.BetLine(
            new KenoTwentyOfEightyPlayerBet(bet, 41, round, round == KenoTwentyOfEightyRoundStatus.Settled ? SmallWins : null), Calendar);

        // As the page reads it: the body's text, parsed.
        var told = JsonNode.Parse(line.ToJsonString())!;
        Assert.Equal(status, told["status"]!.GetValue<string>());
        Assert.Equal(decimal.Parse(net, System.Globalization.CultureInfo.InvariantCulture), told["amount_win"]!.GetValue<decimal>());
        Assert.Equal(10m, told["amount"]!.GetValue<decimal>());
    }
}
