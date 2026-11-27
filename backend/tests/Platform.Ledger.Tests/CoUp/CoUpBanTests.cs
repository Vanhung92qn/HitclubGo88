using Platform.Infrastructure.Games.CoUp;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.CoUp;

/// <summary>
/// Part B2 of docs/THIET-KE-CHI-TIET-NGUOI-CHOI.md (§4.5) on real PostgreSQL: a Cờ Úp round opens with no command once both confirmed — or
/// both play again — so a player the admin banned meanwhile is read in the start's own transaction: nothing taken of anyone, the banned one
/// sent away (<see cref="CoUpLeave.Banned"/>), the other waiting again.
/// </summary>
public sealed class CoUpBanTests(PostgresFixture fixture)
{
    private const long Held = 10 * CoUpWorld.Stake;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_round_to_open_with_a_player_banned_from_the_game_takes_nothing_and_sends_that_player_away()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CoUpWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(Ct);
        var (table, first, second) = await world.PairedAsync(Held, Ct);
        await world.AsOwnerAsync(
            $"INSERT INTO identity.player_restriction (player_id, what, game_id, until, reason, set_by) VALUES ({second.Id}, 2, 402, NULL, 'kiểm tra', 1)", Ct);

        Assert.Equal(CoUpStart.ShortOfMoney, await world.Store.StartRoundAsync(lease, table, Ct));
        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM game.coup_round"));
        Assert.Equal((Held, Held), (await world.BalanceAsync(first, Ct), await world.BalanceAsync(second, Ct)));
        Assert.Equal(CoUpLeave.Banned, await world.LeftAsync(second));
        Assert.Null(await world.LeftAsync(first));
        Assert.Equal((short)CoUpPhase.Waiting, await world.PhaseAsync(table));
    }
}
