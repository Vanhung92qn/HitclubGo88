using Games.Chan;
using Platform.Infrastructure.Games.Chan;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.Chan;

/// <summary>
/// The adversarial review's round (docs/NHAT-KY.md, step 11): a round its recorded moves no longer replay is still given back from its row
/// (the operator's <c>chan-void</c>), and a command id the database would refuse is a refusal, not a failure the client sends again.
/// </summary>
public sealed class ChanVoidTests(PostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_round_its_moves_no_longer_replay_is_voided_from_its_row_and_a_malformed_command_id_is_refused()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await ChanWorld.CreateAsync(db, Ct);
        var (owner, other, table, round) = await ChanRounds.StartedAsync(world, 2, 1_000, new CryptoRandomSource());
        Assert.True(await world.BalanceAsync(owner, Ct) < ChanRounds.Funds);

        // A command id outside V320's shape: refused, nothing recorded.
        var malformed = await world.Store.MoveAsync(table, owner.Id, "bad:id", new Move.ChooseStock(1), Ct);
        Assert.Equal(ChanMoveOutcome.Refused, malformed.Outcome);
        Assert.Equal(0L, await db.ScalarAsync<long>($"SELECT count(*) FROM game.chan_move WHERE round_id = {round}"));

        // A recorded move the rules refuse (the rules changed under the round): the round cannot be read back any more.
        await using (var broken = db.Admin.CreateCommand(
            $"""
            INSERT INTO game.chan_move (round_id, seq, kind, place, player_id, command_id, move, at_ms)
            SELECT id, 1, 1, 1, {other.Id}, 'broken', 'discard:0', started_ms FROM game.chan_round WHERE id = {round}
            """))
        {
            await broken.ExecuteNonQueryAsync(Ct);
        }

        await Assert.ThrowsAnyAsync<InvalidOperationException>(() => world.Store.ReadTableAsync(table, Ct));

        // The operator's void reads the row alone: every hold back, once.
        Assert.True(await world.Store.VoidAsync(round, Ct));
        Assert.False(await world.Store.VoidAsync(round, Ct));
        Assert.Equal(ChanRounds.Funds, await world.BalanceAsync(owner, Ct));
        Assert.Equal(ChanRounds.Funds, await world.BalanceAsync(other, Ct));
        Assert.Equal(0L, await world.EscrowAsync(round, Ct));
        Assert.Equal(3L, await db.ScalarAsync<long>($"SELECT status::bigint FROM game.chan_round WHERE id = {round}"));
    }
}
