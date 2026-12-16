using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;
using Npgsql;
using Platform.Infrastructure.Games.Keno.TwentyOfEighty;
using Platform.Ledger.Tests.Outbox;

namespace Platform.Ledger.Tests.Keno.TwentyOfEighty;

/// <summary>
/// The line of a Keno 2415 close whose levers the database refused (<see cref="KenoTwentyOfEightyRoundStore.LeverLines"/>; the lead's
/// review of 16/12): a close tried again each second after a failure writes its first line at once, then one a minute with the count held
/// back, as the house fund's lines do. No database: the clock is a fake one.
/// </summary>
public sealed class KenoTwentyOfEightyLeverLinesTests
{
    private static PostgresException Refused() =>
        new("permission denied for table result_control", "ERROR", "ERROR", PostgresErrorCodes.InsufficientPrivilege);

    [Fact]
    public void A_close_refused_its_levers_each_second_for_two_minutes_writes_three_warnings_each_with_the_count_held_back()
    {
        var time = new FakeTimeProvider(new DateTimeOffset(2026, 12, 16, 0, 0, 0, TimeSpan.Zero));
        var logger = new RecordingLogger<KenoTwentyOfEightyRoundStore>();
        var lines = new KenoTwentyOfEightyRoundStore.LeverLines(logger);
        var refused = Refused();

        // The close of round 7 tried again each second, each time refused its levers: at 0 s, 1 s, … 120 s.
        for (var close = 0; close <= 120; close++)
        {
            lines.Write(time, refused, 7);
            time.Advance(TimeSpan.FromSeconds(1));
        }

        var written = logger.Records;
        Assert.Equal(3, written.Count);
        Assert.All(written, line =>
        {
            Assert.Equal(LogLevel.Warning, line.Level);
            Assert.Same(refused, line.Exception);
            Assert.StartsWith("Keno 2415 round 7: the database refused its levers (42501)", line.Message, StringComparison.Ordinal);
        });
        // At 0 s nothing was held back; at 60 s and at 120 s, the 59 closes between.
        Assert.EndsWith("; 0 more since the last line", written[0].Message, StringComparison.Ordinal);
        Assert.EndsWith("; 59 more since the last line", written[1].Message, StringComparison.Ordinal);
        Assert.EndsWith("; 59 more since the last line", written[2].Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_round_refused_its_levers_a_round_after_the_last_line_is_written_at_once()
    {
        var time = new FakeTimeProvider(new DateTimeOffset(2026, 12, 16, 0, 0, 0, TimeSpan.Zero));
        var logger = new RecordingLogger<KenoTwentyOfEightyRoundStore>();
        var lines = new KenoTwentyOfEightyRoundStore.LeverLines(logger);

        lines.Write(time, Refused(), 7);
        time.Advance(TimeSpan.FromSeconds(73));
        lines.Write(time, Refused(), 8);

        Assert.Equal(2, logger.Records.Count);
        Assert.StartsWith("Keno 2415 round 8:", logger.Records[1].Message, StringComparison.Ordinal);
        Assert.EndsWith("; 0 more since the last line", logger.Records[1].Message, StringComparison.Ordinal);
    }
}
