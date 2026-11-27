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

    // Chat bans by (player, game, or 0 for everywhere).
    private readonly ConcurrentDictionary<(long, short), DateTimeOffset?> _chats = new();

    /// <summary>Whether a read fails, as a database away would.</summary>
    public bool Failing { get; set; }

    public void Ban(long playerId, short gameId, DateTimeOffset? until = null) => _bans[(playerId, gameId)] = until;

    public void Lift(long playerId, short gameId) => _bans.TryRemove((playerId, gameId), out _);

    /// <summary>The person's chat closed in a game, or everywhere (<paramref name="gameId"/> null; part B3).</summary>
    public void Mute(long playerId, short? gameId = null, DateTimeOffset? until = null) => _chats[(playerId, gameId ?? 0)] = until;

    public void Unmute(long playerId, short? gameId = null) => _chats.TryRemove((playerId, gameId ?? 0), out _);

    public Task<InForceRestrictions> ReadInForceAsync(CancellationToken cancellationToken) =>
        Failing
            ? Task.FromException<InForceRestrictions>(new TimeoutException("the database did not answer"))
            : Task.FromResult(new InForceRestrictions(
                [.. _bans.Select(ban => new GameBan(ban.Key.Item1, ban.Key.Item2, ban.Value))],
                [.. _chats.Select(ban => new ChatBan(ban.Key.Item1, ban.Key.Item2 == 0 ? null : ban.Key.Item2, ban.Value))]));
}
