using Platform.Infrastructure.Games.XiDach;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.XiDach;

/// <summary>
/// How a host of the code before V501 opens a round: both of its ways differ from this code's in one write only — the open's bump moved
/// the table's seq and did not name the round (<c>latest_round_id</c>; diff 48827d51). So the old open is this code's open with that one
/// write put back as it was, as the owner with the triggers off: the rows the old code leaves. During a deploy such a host drives on after
/// the migration until it gives the lease up, and its "Ván mới" needs no lease at all (docs/THIET-KE-VONG-DOI-DU-LIEU.md §12).
/// </summary>
internal static class XiDachBeforeV501
{
    /// <summary>The driver's open of the old code, under its lease.</summary>
    public static async Task<long> OpenAsync(XiDachWorld world, XiDachLease lease, long tableId, CancellationToken cancellationToken)
    {
        var before = await LatestAsync(world.Db, tableId);
        var round = await world.Store.OpenAsync(lease, tableId, cancellationToken) ?? throw new InvalidOperationException("The round did not open.");
        await UnnameAsync(world, tableId, before, cancellationToken);
        return round;
    }

    /// <summary>"Ván mới" of the old code: the owner of a solo table opens its next round, no lease asked.</summary>
    public static async Task<long> OpenNextSoloAsync(XiDachWorld world, long tableId, long playerId, CancellationToken cancellationToken)
    {
        var before = await LatestAsync(world.Db, tableId);
        var round = await world.Store.OpenNextSoloAsync(tableId, playerId, cancellationToken) ?? throw new InvalidOperationException("The round did not open.");
        await UnnameAsync(world, tableId, before, cancellationToken);
        return round;
    }

    /// <summary>The round the table names (<c>latest_round_id</c>), read as the owner.</summary>
    public static async Task<long?> LatestAsync(TestDatabase db, long tableId)
    {
        await using var command = db.Admin.CreateCommand($"SELECT latest_round_id FROM game.xidach_table WHERE id = {tableId}");
        return await command.ExecuteScalarAsync() is long id ? id : null;
    }

    private static Task UnnameAsync(XiDachWorld world, long tableId, long? before, CancellationToken cancellationToken) =>
        world.AsOwnerAsync($"UPDATE game.xidach_table SET latest_round_id = {before?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "NULL"} WHERE id = {tableId}", cancellationToken);
}
