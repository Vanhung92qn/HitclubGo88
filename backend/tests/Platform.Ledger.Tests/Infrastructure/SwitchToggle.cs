using Platform.Infrastructure.Games;

namespace Platform.Ledger.Tests.Infrastructure;

/// <summary>
/// A game's switch opened or closed by <see cref="GameSwitchStore.ToggleAsync"/> alone, in a transaction of its own: the statement the
/// worker's <see cref="GameSwitchStore.SetAsync"/> and the admin panel both run, reaching no table but game.game_switch. A seed on a
/// schema stopped before the newest migration (a migration test's) opens its games with this, never with SetAsync: SetAsync also reads
/// the game's status, and that statement names the round table of every game — one added by a later migration (Keno 2415's, V690) is
/// not there yet, and the seed fails 42P01.
/// </summary>
internal static class SwitchToggle
{
    public static async Task SetAsync(TestDatabase db, short game, bool open, string by, string? note, CancellationToken cancellationToken)
    {
        await using var connection = await db.App.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        Assert.NotNull(await GameSwitchStore.ToggleAsync(connection, transaction, game, open, by, note, cancellationToken));
        await transaction.CommitAsync(cancellationToken);
    }
}
