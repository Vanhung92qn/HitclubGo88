using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Platform.GameHost.Games.Bots;
using Platform.Infrastructure.Bots;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.GameHost.Tests;

/// <summary>
/// What the virtual tables show, written for the admin pages (V975): a room's row written over when it changes and only then, a newer
/// round's row never replaced by an older one's, a write that fails tried again.
/// </summary>
public sealed class VirtualTablesShownTests(PostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static VirtualTableShown Shown(long round, int people, params (int Gate, long Stake, int People)[] gates) =>
        new(round, people, [.. gates.Select(gate => new VirtualGateShown(gate.Gate, gate.Stake, gate.People))]);

    private static VirtualTablesShown Writer(IVirtualTableStore store) => new(store, new FakeTimeProvider(), NullLogger<VirtualTablesShown>.Instance);

    [Fact]
    public async Task A_room_is_one_row_written_over_and_an_older_round_never_replaces_a_newer()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var store = new VirtualTableStore(db.App);
        await store.WriteAsync([new(2009, "9", Shown(10, 40, (2, 5_000_000, 3))), new(2009, "6", Shown(11, 7))], Ct);
        await store.WriteAsync([new(2009, "9", Shown(12, 41, (2, 6_000_000, 4), (5, 1_000, 0)))], Ct);
        await store.WriteAsync([new(2009, "9", Shown(10, 1))], Ct);

        Assert.Equal(
            """2009/6 11 7 [] | 2009/9 12 41 [{"gate": 2, "stake": 6000000, "people": 4}, {"gate": 5, "stake": 1000, "people": 0}]""",
            await db.ScalarAsync<string>(
                "SELECT string_agg(format('%s/%s %s %s %s', game_id, room, round_id, people, gates), ' | ' ORDER BY room) FROM game.virtual_table_shown"));
    }

    [Fact]
    public async Task A_room_is_written_when_it_changed_alone_and_again_after_a_write_that_failed()
    {
        var store = new Store();
        var writer = Writer(store);
        VirtualTableShown? now = null;
        writer.Track(2009, "9", () => now);
        await writer.WriteAsync(Ct);
        Assert.Empty(store.Writes);

        now = Shown(1, 5, (2, 1_000, 1));
        await writer.WriteAsync(Ct);
        now = Shown(1, 5, (2, 1_000, 1));
        await writer.WriteAsync(Ct);
        Assert.Single(store.Writes);

        now = Shown(1, 5, (2, 2_000, 1));
        store.Fails = true;
        await writer.WriteAsync(Ct);
        store.Fails = false;
        await writer.WriteAsync(Ct);
        Assert.Equal([1_000L, 2_000L], store.Writes.Select(rooms => Assert.Single(rooms).Shown.Gates[0].Stake));
    }

    private sealed class Store : IVirtualTableStore
    {
        public List<IReadOnlyList<VirtualRoomShown>> Writes { get; } = [];

        public bool Fails { get; set; }

        public Task WriteAsync(IReadOnlyList<VirtualRoomShown> rooms, CancellationToken cancellationToken)
        {
            if (Fails)
            {
                throw new TimeoutException("The database is away.");
            }

            Writes.Add(rooms);
            return Task.CompletedTask;
        }
    }
}
