using Npgsql;
using Platform.Infrastructure.Outbox;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.Outbox;

/// <summary>
/// The outbox's pruning on real PostgreSQL, as the runtime role prunes (V015_outbox_prune.sql, <see cref="OutboxPruner"/>):
/// delivered messages past the retention go, in bounded batches; nothing else ever does — a message not yet delivered, one
/// delivered within the retention, one the relay is marking in a transaction still open — and the runtime role cannot
/// delete a message any other way.
/// </summary>
public sealed class OutboxPrunerTests(PostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Delivered_messages_past_the_retention_go_in_batches_and_nothing_else_ever_does()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        // Three delivered two days ago, one delivered an hour ago, one never delivered (two days old), one failing.
        await ExecuteAsync(db.Admin, """
            INSERT INTO outbox.message (topic, payload, created_at, processed_at, attempts) VALUES
                ('old.delivered', '{}', now() - interval '2 days', now() - interval '2 days', 0),
                ('old.delivered', '{}', now() - interval '2 days', now() - interval '2 days', 0),
                ('old.delivered', '{}', now() - interval '2 days', now() - interval '2 days', 0),
                ('recent.delivered', '{}', now() - interval '1 hour', now() - interval '1 hour', 0),
                ('old.pending', '{}', now() - interval '2 days', NULL, 0),
                ('old.failing', '{}', now() - interval '2 days', NULL, 4),
                ('being.marked', '{}', now() - interval '2 days', NULL, 0)
            """);

        // The relay marks one delivered, in a transaction still open: to every other reader it is still pending.
        await using var relay = await db.App.OpenConnectionAsync(Ct);
        await using var marking = await relay.BeginTransactionAsync(Ct);
        await using (var mark = new NpgsqlCommand(
            "UPDATE outbox.message SET processed_at = now() - interval '2 days' WHERE topic = 'being.marked' AND processed_at IS NULL", relay, marking))
        {
            Assert.Equal(1, await mark.ExecuteNonQueryAsync(Ct));
        }

        // Two at a time: two calls, then one that deletes fewer and ends the prune.
        var deleted = await new OutboxPruner(db.App).PruneAsync(TimeSpan.FromHours(24), batch: 2, Ct);
        await marking.RollbackAsync(Ct);

        Assert.Equal(3, deleted);
        var left = await db.ScalarAsync<string[]>("SELECT array_agg(topic ORDER BY id) FROM outbox.message");
        Assert.Equal(["recent.delivered", "old.pending", "old.failing", "being.marked"], left);
    }

    [Fact]
    public async Task The_runtime_role_cannot_delete_a_message_any_other_way()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await ExecuteAsync(db.Admin, "INSERT INTO outbox.message (topic, payload, processed_at) VALUES ('t', '{}', now() - interval '2 days')");

        var refused = await Assert.ThrowsAsync<PostgresException>(() => ExecuteAsync(db.App, "DELETE FROM outbox.message"));

        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, refused.SqlState);
        Assert.Equal(1L, await db.ScalarAsync<long>("SELECT count(*) FROM outbox.message"));
    }

    [Theory]
    [InlineData("59 minutes", 10)]
    [InlineData("24 hours", 0)]
    [InlineData("24 hours", 10_001)]
    public async Task A_retention_under_an_hour_or_a_batch_out_of_bounds_is_refused_by_the_database(string retention, int batch)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await ExecuteAsync(db.Admin, "INSERT INTO outbox.message (topic, payload, processed_at) VALUES ('t', '{}', now() - interval '2 days')");

        var refused = await Assert.ThrowsAsync<PostgresException>(
            () => ExecuteAsync(db.App, $"SELECT outbox.prune_delivered(interval '{retention}', {batch})"));

        Assert.Equal(PostgresErrorCodes.InvalidParameterValue, refused.SqlState);
        Assert.Equal(1L, await db.ScalarAsync<long>("SELECT count(*) FROM outbox.message"));
    }

    [Fact]
    public void The_workers_settings_hold_the_databases_bounds()
    {
        new OutboxPruneOptions().Validate();
        Assert.Throws<InvalidOperationException>(() => new OutboxPruneOptions { Retention = TimeSpan.FromMinutes(59) }.Validate());
        Assert.Throws<InvalidOperationException>(() => new OutboxPruneOptions { BatchSize = 10_001 }.Validate());
        Assert.Throws<InvalidOperationException>(() => new OutboxPruneOptions { Every = TimeSpan.Zero }.Validate());
    }

    private static async Task ExecuteAsync(NpgsqlDataSource dataSource, string sql)
    {
        await using var command = dataSource.CreateCommand(sql);
        await command.ExecuteNonQueryAsync(Ct);
    }
}
