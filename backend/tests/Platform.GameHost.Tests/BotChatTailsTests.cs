using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Platform.GameHost.Games.Bots;
using Platform.Infrastructure.Bots;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.GameHost.Tests;

/// <summary>
/// The bot chat rooms' last lines kept across a deploy (V443; docs/THIET-KE-QUAN-LY-BOT.md §7.2): a line once, by time, the newest
/// kept; two hosts merging the same room both land; a host writes a room only when it has a new line, and reads back the last hour.
/// </summary>
public sealed class BotChatTailsTests(PostgresFixture fixture)
{
    private static readonly DateTimeOffset T0 = new(2026, 11, 18, 10, 0, 0, TimeSpan.Zero);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static ChatTailLine Line(string origin, int second, string text = "x") =>
        new(origin, T0.AddSeconds(second), new JsonObject { ["n"] = "Name", ["m"] = text });

    [Fact]
    public void A_merge_keeps_a_line_once_by_time_and_only_the_newest()
    {
        var kept = new[] { Line("a:1", 1), Line("a:2", 3) };
        var news = new[] { Line("a:2", 3), Line("b:1", 2), Line("b:2", 4) };
        Assert.Equal(["a:1", "b:1", "a:2", "b:2"], ChatTailStore.Merge(kept, news, 10).Select(line => line.Origin));
        Assert.Equal(["a:2", "b:2"], ChatTailStore.Merge(kept, news, 2).Select(line => line.Origin));
    }

    [Fact]
    public async Task Two_hosts_merging_one_room_both_land()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var store = new ChatTailStore(db.App);
        await Task.WhenAll(
            store.MergeAsync(9, "1", [Line("blue:1", 1), Line("blue:2", 3)], 50, Ct),
            store.MergeAsync(9, "1", [Line("green:1", 2), Line("green:2", 4)], 50, Ct));
        await store.MergeAsync(9, "1", [Line("blue:2", 3), Line("blue:3", 5)], 50, Ct);

        var lines = await store.ReadAsync(9, "1", Ct);
        Assert.Equal(["blue:1", "green:1", "blue:2", "green:2", "blue:3"], lines.Select(line => line.Origin));
        Assert.Equal("Name", lines[0].Body["n"]!.GetValue<string>());
        Assert.Empty(await store.ReadAsync(9, "2", Ct));
        Assert.Equal(1L, await db.ScalarAsync<long>("SELECT count(*) FROM game.bot_chat_tail"));
    }

    [Fact]
    public async Task A_merge_waits_for_another_hosts_merge_and_keeps_its_lines()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var store = new ChatTailStore(db.App);
        await store.MergeAsync(9, "1", [Line("blue:1", 1)], 50, Ct);

        // Another host's merge, caught in the middle: it holds the room's row.
        await using var other = await db.App.OpenConnectionAsync(Ct);
        await using var transaction = await other.BeginTransactionAsync(Ct);
        await using (var hold = new Npgsql.NpgsqlCommand("SELECT lines FROM game.bot_chat_tail WHERE game_id = 9 AND room = '1' FOR UPDATE", other, transaction))
        {
            await hold.ExecuteNonQueryAsync(Ct);
        }

        var merge = store.MergeAsync(9, "1", [Line("green:1", 2)], 50, Ct);
        // This merge waits on the row — whether it would read it first or not.
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (await db.ScalarAsync<long>("SELECT count(*) FROM pg_stat_activity WHERE datname = current_database() AND wait_event_type = 'Lock'") == 0)
        {
            Assert.True(DateTime.UtcNow < deadline, "the merge never waited on the room's row");
            await Task.Delay(20, Ct);
        }

        var red = "[{\"o\":\"red:1\",\"t\":" + T0.AddSeconds(3).ToUnixTimeMilliseconds().ToString(System.Globalization.CultureInfo.InvariantCulture) + ",\"b\":{\"m\":\"x\"}}]";
        await using (var write = new Npgsql.NpgsqlCommand(
            "UPDATE game.bot_chat_tail SET lines = lines || '" + red + "'::jsonb WHERE game_id = 9 AND room = '1'", other, transaction))
        {
            await write.ExecuteNonQueryAsync(Ct);
        }

        await transaction.CommitAsync(Ct);
        await merge;

        Assert.Equal(["blue:1", "green:1", "red:1"], (await store.ReadAsync(9, "1", Ct)).Select(line => line.Origin));
    }

    [Fact]
    public async Task A_host_writes_a_room_when_it_has_a_new_line_and_reads_back_the_last_hour()
    {
        var store = new Store();
        var time = new FakeTimeProvider(T0.AddMinutes(30));
        var tails = new BotChatTails(store, time, NullLogger<BotChatTails>.Instance, "host");
        Assert.StartsWith("host:", tails.NextOrigin(), StringComparison.Ordinal);

        var room = new List<ChatTailLine> { Line("host:1", 0) };
        tails.Track(16, "", () => [.. room]);
        await tails.WriteAsync(Ct);
        await tails.WriteAsync(Ct);
        Assert.Single(store.Merges);

        room.Add(Line("host:2", 10));
        await tails.WriteAsync(Ct);
        Assert.Equal(2, store.Merges.Count);

        store.Kept = [Line("old:1", -3_700), Line("new:1", 0)];
        Assert.Equal(["new:1"], (await tails.ReadBackAsync(16, "", Ct)).Select(line => line.Origin));
    }

    private sealed class Store : IChatTailStore
    {
        public List<IReadOnlyList<ChatTailLine>> Merges { get; } = [];

        public IReadOnlyList<ChatTailLine> Kept { get; set; } = [];

        public Task<IReadOnlyList<ChatTailLine>> ReadAsync(short gameId, string room, CancellationToken cancellationToken) => Task.FromResult(Kept);

        public Task MergeAsync(short gameId, string room, IReadOnlyList<ChatTailLine> lines, int keep, CancellationToken cancellationToken)
        {
            Merges.Add(lines);
            return Task.CompletedTask;
        }
    }
}
