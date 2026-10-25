using Platform.Infrastructure.Lobby;

namespace Platform.GameHost.Tests;

/// <summary>
/// The lobbies' badges for a host whose database is a fake: every player has no mail and no news new to it, so a LogIn's read
/// after its reply sends nothing more — and never reaches for a database the host does not have.
/// </summary>
internal sealed class NoLobbyBadges : ILobbyBadges
{
    public Task<IReadOnlyDictionary<long, InboxBadge>> ReadAsync(IReadOnlyCollection<long> playerIds, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyDictionary<long, InboxBadge>>(playerIds.Distinct().ToDictionary(player => player, _ => default(InboxBadge)));
}
