using Microsoft.Extensions.Options;
using Npgsql;
using Platform.Infrastructure.Outbox;

namespace Platform.Ledger.Tests.Outbox;

/// <summary>Backoff arithmetic and start-up refusals of the relay. Pure: no database needed.</summary>
public sealed class OutboxRelayConfigurationTests
{
    [Theory]
    [InlineData(1, 1)]
    [InlineData(2, 2)]
    [InlineData(3, 4)]
    [InlineData(9, 256)]
    [InlineData(10, 300)]
    [InlineData(1_000, 300)]
    [InlineData(int.MaxValue, 300)]
    public void Retry_delay_doubles_per_failure_up_to_the_cap(int failedAttempts, int expectedSeconds)
    {
        var options = new OutboxRelayOptions(); // 1 s base, 5 min cap

        Assert.Equal(TimeSpan.FromSeconds(expectedSeconds), options.RetryDelay(failedAttempts));
    }

    [Fact]
    public void Retry_delay_never_overflows_even_with_a_huge_base()
    {
        var options = new OutboxRelayOptions { RetryBaseDelay = TimeSpan.FromDays(1), RetryMaxDelay = TimeSpan.FromDays(3) };

        Assert.Equal(TimeSpan.FromDays(2), options.RetryDelay(2));
        Assert.Equal(TimeSpan.FromDays(3), options.RetryDelay(3));
        Assert.Equal(TimeSpan.FromDays(3), options.RetryDelay(64));
        Assert.Equal(TimeSpan.FromDays(3), options.RetryDelay(int.MaxValue));
    }

    [Fact]
    public void Retry_delay_is_defined_only_after_a_failure()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new OutboxRelayOptions().RetryDelay(0));
    }

    [Theory]
    [InlineData(0, 5_000, 1_000, 300_000)]
    [InlineData(1_001, 5_000, 1_000, 300_000)]
    [InlineData(100, 0, 1_000, 300_000)]
    [InlineData(100, 5, 1_000, 300_000)]
    [InlineData(100, 5_000, 0, 300_000)]
    [InlineData(100, 5_000, 1_000, 999)]
    public void Out_of_range_settings_stop_the_relay_at_construction(int batchSize, int pollMs, int baseMs, int maxMs)
    {
        var options = new OutboxRelayOptions
        {
            BatchSize = batchSize,
            PollInterval = TimeSpan.FromMilliseconds(pollMs),
            RetryBaseDelay = TimeSpan.FromMilliseconds(baseMs),
            RetryMaxDelay = TimeSpan.FromMilliseconds(maxMs),
        };

        Assert.Throws<InvalidOperationException>(() => CreateRelay(options, []));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(12_001)]
    public void Handler_timeout_must_keep_a_claim_transaction_below_the_runtime_role_timeouts(int handlerTimeoutMs)
    {
        var options = new OutboxRelayOptions { HandlerTimeout = TimeSpan.FromMilliseconds(handlerTimeoutMs) };

        Assert.Throws<InvalidOperationException>(() => CreateRelay(options, []));
    }

    [Fact]
    public void Two_handlers_for_one_topic_stop_the_relay_at_construction()
    {
        var error = Assert.Throws<InvalidOperationException>(
            () => CreateRelay(new OutboxRelayOptions(), [new TestHandler("same.topic"), new TestHandler("same.topic")]));

        Assert.Contains("same.topic", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Handler_without_a_topic_stops_the_relay_at_construction()
    {
        Assert.Throws<InvalidOperationException>(() => CreateRelay(new OutboxRelayOptions(), [new TestHandler(" ")]));
    }

    private static void CreateRelay(OutboxRelayOptions options, IOutboxHandler[] handlers)
    {
        // Creating a data source opens no connection.
        using var dataSource = NpgsqlDataSource.Create("Host=unused.invalid");
        using var relay = new OutboxRelay(
            dataSource,
            handlers,
            Options.Create(options),
            TimeProvider.System,
            new RecordingLogger<OutboxRelay>());
    }
}
