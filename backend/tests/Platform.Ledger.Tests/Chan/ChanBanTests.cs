using Games.Chan;
using Platform.Infrastructure.Games.Chan;
using Platform.Ledger.Tests.Infrastructure;
using static Platform.Ledger.Tests.Chan.ChanWorld;

namespace Platform.Ledger.Tests.Chan;

/// <summary>
/// Part B2 of docs/THIET-KE-CHI-TIET-NGUOI-CHOI.md (§4.5) on real PostgreSQL: Chắn's owner deals every seat that is ready — a mark a player
/// may have set before the admin banned it from the game — so the start reads the ban: refused, nothing held, the banned player's mark taken
/// back (the table's rule for a seat not ready sends it away in time); a ban of another game takes nobody out.
/// </summary>
public sealed class ChanBanTests(PostgresFixture fixture)
{
    private const long Funds = 1_000_000;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_start_with_a_ready_player_banned_from_the_game_holds_nothing_and_takes_the_mark_back()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CreateAsync(db, Ct);
        var group = await world.GroupAsync(2, WinRule.Free, 2, 1000, Ct);
        var (owner, table) = await world.SeatedAsync(group.Id, Funds, Ct);
        var (other, _) = await world.SeatedAsync(group.Id, Funds, Ct);
        Assert.True((await world.Store.ReadyAsync(other.Id, Ct)).Done);
        var seq = await db.ScalarAsync<long>($"SELECT seq::bigint FROM game.chan_table WHERE id = {table}");
        await db.ScalarAsync<object>(
            $"INSERT INTO identity.player_restriction (player_id, what, game_id, until, reason, set_by) VALUES ({other.Id}, 2, {GameId}, NULL, 'kiểm tra', 1), ({owner.Id}, 2, {GameId + 1}, NULL, 'kiểm tra', 1)");

        var (answer, roundId) = await world.Store.StartAsync(table, owner.Id, new CryptoRandomSource(), Ct);

        Assert.Equal(ChanRefusal.CannotStart, answer.Refusal);
        Assert.Null(roundId);
        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM game.chan_round"));
        Assert.Equal((Funds, Funds), (await world.BalanceAsync(owner, Ct), await world.BalanceAsync(other, Ct)));
        Assert.All((await world.Store.ReadTableAsync(table, Ct))!.Seats.Where(seat => seat.PlayerId == other.Id), seat => Assert.False(seat.Ready));

        // The mark taken back is a change of the table: its seq moves, and the clients are told the seat is not ready.
        Assert.Equal(seq + 1, await db.ScalarAsync<long>($"SELECT seq::bigint FROM game.chan_table WHERE id = {table}"));
    }
}
