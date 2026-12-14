using Microsoft.Extensions.Logging.Abstractions;
using Platform.Infrastructure.Games.HouseFund;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.TaiXiu;

/// <summary>
/// The worker's pass over the house fund moves (<see cref="HouseFundMoveService"/>, V581; the lane's M3d, on the lead's conditions of
/// 2026-12-14): a thin loop over <see cref="HouseFundStore.MoveAsync"/>, which writes the transfer and answers the move in one ledger
/// transaction. On real PostgreSQL, through the runtime role; the moves written as the admin writes them.
/// </summary>
public sealed class HouseFundMoveServiceTests(PostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Two_passes_at_once_over_the_same_waiting_moves_move_each_once()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = new TaiXiuMd5World(db);
        await world.StartAsync(fund: 0, Ct);
        // Two workers' passes, each with its own store: both read the same moves waiting.
        var first = Service(world.Funds);
        var second = Service(new HouseFundStore(db.App, db.Ledger, NullLogger<HouseFundStore>.Instance));

        long expected = 0;
        var moves = new List<long>();
        for (var race = 0; race < 5; race++)
        {
            foreach (var amount in new long[] { 3_000_000, 2_000_000, -1_500_000 })
            {
                moves.Add(await world.WriteMoveAsync(amount, Ct));
                expected += amount;
            }

            var answered = await Task.WhenAll(first.PassAsync(Ct), second.PassAsync(Ct));

            // Each move answered once; a pass that read it before the other answered it finds it applied, and counts it too.
            Assert.InRange(answered.Sum(), 3, 6);
            Assert.Equal(expected, await world.FundAsync(Ct));
        }

        Assert.Empty(await world.Funds.ReadWaitingAsync(10, Ct));
        Assert.Equal(moves.Count, await db.ScalarAsync<long>(
            $"SELECT count(*) FROM game.house_fund_move WHERE status = {(short)HouseFundMoveStatus.Done} AND id IN ({string.Join(", ", moves)})"));
        // One transfer per move, under the move's own key: nothing else moved the fund.
        Assert.Equal(moves.Count, await db.ScalarAsync<long>(
            $"SELECT count(*) FROM ledger.transaction WHERE idempotency_key IN ({string.Join(", ", moves.Select(id => $"'{HouseFundStore.KeyOf(id).Value}'"))})"));
        await AssertCleanAsync(world);
    }

    [Fact]
    public async Task A_pass_that_read_a_move_another_pass_answered_finds_it_applied_and_moves_nothing()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = new TaiXiuMd5World(db);
        await world.StartAsync(fund: 0, Ct);
        var service = Service(world.Funds);
        var id = await world.WriteMoveAsync(5_000_000, Ct);

        // A slow pass reads the move; another pass carries it out meanwhile, and the one after finds nothing waiting.
        var read = await world.Funds.ReadWaitingAsync(HouseFundMoveService.MostPerPass, Ct);
        Assert.Equal(1, await service.PassAsync(Ct));
        Assert.Equal(0, await service.PassAsync(Ct));

        // The slow pass goes on: the same key, found applied (replayed), counted as done; the fund holds what the one transfer moved.
        Assert.Equal(1, await service.CarryOutAsync(read, Ct));
        Assert.Equal(5_000_000, await world.FundAsync(Ct));
        Assert.Equal(1L, await db.ScalarAsync<long>($"SELECT count(*) FROM ledger.transaction WHERE idempotency_key = '{HouseFundStore.KeyOf(id).Value}'"));
        Assert.Equal(5_000_000L, await db.ScalarAsync<long>($"SELECT fund_after FROM game.house_fund_move WHERE id = {id} AND status = {(short)HouseFundMoveStatus.Done}"));
        await AssertCleanAsync(world);
    }

    [Fact]
    public async Task A_refused_move_does_not_hold_back_the_moves_after_it()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = new TaiXiuMd5World(db);
        await world.StartAsync(fund: 0, Ct);
        var service = Service(world.Funds);

        // The fund holds 0: taking 1 out is refused; the move after it fills the fund.
        var refused = await world.WriteMoveAsync(-1, Ct);
        var filled = await world.WriteMoveAsync(2_000_000, Ct);

        Assert.Equal(2, await service.PassAsync(Ct));
        Assert.Equal((short)HouseFundMoveStatus.Refused, await db.ScalarAsync<short>($"SELECT status FROM game.house_fund_move WHERE id = {refused}"));
        Assert.Equal((short)HouseFundMoveStatus.Done, await db.ScalarAsync<short>($"SELECT status FROM game.house_fund_move WHERE id = {filled}"));
        Assert.Equal(2_000_000, await world.FundAsync(Ct));
        await AssertCleanAsync(world);
    }

    [Fact]
    public async Task A_move_that_fails_in_a_way_the_store_does_not_name_stops_the_pass_and_waits_with_those_after_it()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = new TaiXiuMd5World(db);
        await world.StartAsync(fund: 0, Ct);
        var service = Service(world.Funds);
        var first = await world.WriteMoveAsync(1_000_000, Ct);
        var second = await world.WriteMoveAsync(2_000_000, Ct);

        // A bug upstream: the fund's account no longer the game's, so the store cannot find the fund (it never plays without one).
        await world.CorruptAsync($"UPDATE ledger.account SET owner_id = 2101 WHERE kind = 75 AND owner_id = {TaiXiuMd5World.GameId}", Ct);
        await Assert.ThrowsAsync<InvalidOperationException>(() => service.PassAsync(Ct));
        Assert.Equal(2L, await db.ScalarAsync<long>(
            $"SELECT count(*) FROM game.house_fund_move WHERE status = {(short)HouseFundMoveStatus.Waiting} AND id IN ({first}, {second})"));

        // Mended: the next pass carries both out, under the same keys.
        await world.CorruptAsync($"UPDATE ledger.account SET owner_id = {TaiXiuMd5World.GameId} WHERE kind = 75 AND owner_id = 2101", Ct);
        Assert.Equal(2, await service.PassAsync(Ct));
        Assert.Equal(3_000_000, await world.FundAsync(Ct));
        await AssertCleanAsync(world);
    }

    private static HouseFundMoveService Service(HouseFundStore store) =>
        new(store, NullLogger<HouseFundMoveService>.Instance, TimeProvider.System);

    private static async Task AssertCleanAsync(TaiXiuMd5World world)
    {
        var report = await world.ReconcileAsync(Ct);
        Assert.True(report.IsClean, string.Join("; ", report.Violations.Select(v => $"{v.Check} {v.Subject}: {v.Detail}")));
    }
}
