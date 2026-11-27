using System.Collections.Concurrent;
using Platform.Infrastructure.Identity;

namespace Platform.GameHost.Tests;

/// <summary>
/// The admin's game bans for a test host without a database (part B2 of docs/THIET-KE-CHI-TIET-NGUOI-CHOI.md): none unless a test bans
/// someone. Without it the host's reader never answers and every gate refuses as busy — closed, as it must be in production.
/// </summary>
internal sealed class FakeRestrictionStore : IPlayerRestrictionStore
{
    private readonly ConcurrentDictionary<(long, short), DateTimeOffset?> _bans = new();

    /// <summary>Whether a read fails, as a database away would.</summary>
    public bool Failing { get; set; }

    public void Ban(long playerId, short gameId, DateTimeOffset? until = null) => _bans[(playerId, gameId)] = until;

    public void Lift(long playerId, short gameId) => _bans.TryRemove((playerId, gameId), out _);

    public Task<IReadOnlyList<GameBan>> ReadGameBansAsync(CancellationToken cancellationToken) =>
        Failing
            ? Task.FromException<IReadOnlyList<GameBan>>(new TimeoutException("the database did not answer"))
            : Task.FromResult<IReadOnlyList<GameBan>>([.. _bans.Select(ban => new GameBan(ban.Key.Item1, ban.Key.Item2, ban.Value))]);
}
