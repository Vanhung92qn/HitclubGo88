using Platform.Infrastructure.Games.Poker;
using Platform.Ledger.Tests.Infrastructure;
using static Platform.Ledger.Tests.Poker.PokerWorld;

namespace Platform.Ledger.Tests.Poker;

/// <summary>
/// Part B2 of docs/THIET-KE-CHI-TIET-NGUOI-CHOI.md (§4.5) on real PostgreSQL: Poker AOF deals its next hand with no command of anyone, so a
/// person the admin banned from it is ended between hands (a leave after the hand, its stack back to the wallet the way a sitting's always
/// is) and — the driver's read being a moment older than a ban — dealt no hand by the deal's own transaction. A ban of another game takes
/// nobody out.
/// </summary>
public sealed class PokerBanTests(PostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_person_banned_from_poker_is_ended_between_hands_and_dealt_no_hand()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(Ct);
        var table = await world.TableAsync(cancellationToken: Ct);
        var ann = await world.SeatedAsync(table, 10_000, 1, Ct);
        var bob = await world.SeatedAsync(table, 10_000, 2, Ct);
        var cho = await world.SeatedAsync(table, 10_000, 3, Ct);
        await world.AsOwnerAsync(
            $"INSERT INTO identity.player_restriction (player_id, what, game_id, until, reason, set_by) VALUES ({cho.Id}, 2, {GameId}, NULL, 'kiểm tra', 1), ({bob.Id}, 2, {GameId + 1}, NULL, 'kiểm tra', 1)");
        var choSeat = await db.ScalarAsync<long>($"SELECT id FROM game.poker_seat WHERE player_id = {cho.Id} AND left_at IS NULL");

        // Between hands: Cho's sitting is due to end, as a leave after the hand; Bob's ban of another game is nothing here.
        Assert.Equal([(choSeat, PokerLeft.LeftTable)], await world.Store.SittingsDueToEndAsync(table, Ct));

        // The deal, even before the driver ended it: Ann and Bob only.
        var hand = await world.DealAsync(lease, table, 0, "2♣ 7♦", "3♣ 8♦");
        var row = await world.Store.ReadHandAsync(hand, Ct);
        Assert.Equal([ann.Id, bob.Id], row!.Seats.Select(seat => seat.PlayerId).Order());
        Assert.Null(row.SeatOfPlayer(cho.Id));
    }
}
