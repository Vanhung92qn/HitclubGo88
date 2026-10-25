namespace Platform.Infrastructure.Games.TaiXiu;

/// <summary>
/// Tài Xỉu's chat as the game host uses it (cmd 1011): a line written, and the newest lines read by every host's narrator.
/// An interface for the socket tests without a database, as <see cref="ITaiXiuRoundStore"/>.
/// </summary>
public interface ITaiXiuChat
{
    /// <summary>Writes a line of <paramref name="playerId"/>: 1 to 50 characters, as typed.</summary>
    Task PostAsync(long playerId, string body, CancellationToken cancellationToken);

    /// <summary>
    /// The game's newest <paramref name="count"/> lines, oldest first, with their writers' names as they are now: what a
    /// narrator that starts takes for the chat's history.
    /// </summary>
    Task<ChatRead> ReadNewestAsync(int count, CancellationToken cancellationToken);

    /// <summary>
    /// The lines a narrator has not read: those with an id above <paramref name="after"/> that are not among
    /// <paramref name="seen"/> — a line becomes visible when its INSERT commits, not in the order of the ids: one under
    /// an id below lines already read is found here. At most <paramref name="limit"/> of them — the oldest, or, with
    /// <paramref name="newest"/>, the newest (a narrator too far behind skips ahead) — oldest first in the answer, with
    /// how many more there are (<see cref="ChatRead.Behind"/>).
    /// </summary>
    Task<ChatRead> ReadUnseenAsync(long after, IReadOnlyList<long> seen, int limit, bool newest, CancellationToken cancellationToken);
}
