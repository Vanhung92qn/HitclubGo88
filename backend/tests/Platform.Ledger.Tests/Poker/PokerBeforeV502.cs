using Platform.Infrastructure.Games.Poker;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.Poker;

/// <summary>
/// How a host of the code before V502 deals a hand: its deal differs from this code's in one write only — the table's update moved
/// dealt, button and seq and did not name the hand (<c>latest_hand_id</c>; diff aef0738d). So the old deal is this code's deal with that
/// one write put back as it was, as the owner with the triggers off: the rows the old code leaves. During a deploy such a host drives on
/// after the migration until it gives the lease up (docs/THIET-KE-VONG-DOI-DU-LIEU.md §12).
/// </summary>
internal static class PokerBeforeV502
{
    /// <summary>The old code's deal under its lease, the holes as given (<see cref="PokerWorld.DealAsync(PokerLease, long, int, string[])"/>).</summary>
    public static async Task<long> DealAsync(PokerWorld world, PokerLease lease, long tableId, int buttonIndex, params string[] holes)
    {
        var before = await LatestAsync(world.Db, tableId);
        var hand = await world.DealAsync(lease, tableId, buttonIndex, holes);
        await world.AsOwnerAsync(
            $"UPDATE game.poker_table SET latest_hand_id = {before?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "NULL"} WHERE id = {tableId}");
        return hand;
    }

    /// <summary>The hand the table names (<c>latest_hand_id</c>), read as the owner.</summary>
    public static async Task<long?> LatestAsync(TestDatabase db, long tableId)
    {
        await using var command = db.Admin.CreateCommand($"SELECT latest_hand_id FROM game.poker_table WHERE id = {tableId}");
        return await command.ExecuteScalarAsync() is long id ? id : null;
    }
}
