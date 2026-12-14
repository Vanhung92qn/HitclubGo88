using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;
using Platform.Infrastructure.Games.HouseFund;
using Platform.Ledger.Tests.Outbox;

namespace Platform.Ledger.Tests.TaiXiu;

/// <summary>
/// The line of a house fund pass that stopped (<see cref="HouseFundMoveService.FailureLines"/>; the lead's review of M3d, 2026-12-14): a
/// move that fails at every pass writes its first line at once, then one a minute with the count held back, as SicboDriver's lines do.
/// No database: the clock is a fake one.
/// </summary>
public sealed class HouseFundMoveFailureLinesTests
{
    [Fact]
    public void A_move_that_fails_at_every_pass_for_two_minutes_writes_three_lines_each_with_the_count_held_back()
    {
        var time = new FakeTimeProvider(new DateTimeOffset(2026, 12, 14, 0, 0, 0, TimeSpan.Zero));
        var logger = new RecordingLogger<HouseFundMoveService>();
        var lines = new HouseFundMoveService.FailureLines(time, logger);
        var failure = new InvalidOperationException("the move's fund account has another owner");

        // A pass a second, each stopped by the same failure: at 0 s, 1 s, … 120 s.
        for (var pass = 0; pass <= 120; pass++)
        {
            lines.Write(failure);
            time.Advance(HouseFundMoveService.Period);
        }

        var written = logger.Records;
        Assert.Equal(3, written.Count);
        Assert.All(written, line =>
        {
            Assert.Equal(LogLevel.Error, line.Level);
            Assert.Same(failure, line.Exception);
        });
        // At 0 s nothing was held back; at 60 s and at 120 s, the 59 passes between.
        Assert.EndsWith("; 0 more since the last line", written[0].Message, StringComparison.Ordinal);
        Assert.EndsWith("; 59 more since the last line", written[1].Message, StringComparison.Ordinal);
        Assert.EndsWith("; 59 more since the last line", written[2].Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_pass_that_fails_a_minute_after_the_last_line_is_written_at_once()
    {
        var time = new FakeTimeProvider(new DateTimeOffset(2026, 12, 14, 0, 0, 0, TimeSpan.Zero));
        var logger = new RecordingLogger<HouseFundMoveService>();
        var lines = new HouseFundMoveService.FailureLines(time, logger);

        lines.Write(new InvalidOperationException("first"));
        time.Advance(HouseFundMoveService.FailureLines.Window);
        lines.Write(new InvalidOperationException("a minute later, another"));

        Assert.Equal(2, logger.Records.Count);
        Assert.EndsWith("; 0 more since the last line", logger.Records[1].Message, StringComparison.Ordinal);
    }
}
