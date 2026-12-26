using System.Net.WebSockets;
using Platform.GameHost.Realtime.Dialects;
using Platform.Infrastructure.Lobby;
using Platform.Protocol;
using static Platform.GameHost.Realtime.SocketConnection;

namespace Platform.GameHost.Realtime;

/// <summary>
/// The lobby's ticker lines (cmd 104 <c>bcm</c>) as the last <c>lobby.ticker</c> set them: sent after every lobby LogIn, and
/// pushed again to every lobby when they change (docs/THIET-KE-P4.md §4.6) — each lobby's push with ITS bell and news mark
/// (<c>ur</c>, <c>na</c>; docs/HOP-DONG-TAI-KHOAN-SANH.md §3.4): the client takes both from every cmd 104, so a push of the lines
/// with the same zeros for all would put out every bell. Empty until the first event: their source, and reading them at
/// startup, are P8's. The frame is the host's dialect's: one with no such push yet has nothing to push (an empty push).
/// </summary>
internal sealed class TickerBoard(ISocketDialect dialect)
{
    /// <summary>
    /// Bells encoded once and shared, 0 to this many unread mails: a lobby with more is encoded on its own, at its push (rare,
    /// and never every lobby's path).
    /// </summary>
    public const int SharedUnreadAtMost = 20;

    private Snapshot _current = new(dialect, []);

    public IReadOnlyList<string> Lines => Volatile.Read(ref _current).Lines;

    public void Set(IReadOnlyList<string> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);

        // A copy: what a sender holds can never change what the lobbies are sent.
        Volatile.Write(ref _current, new Snapshot(dialect, [.. lines]));
    }

    /// <summary>
    /// The push of the current lines with <paramref name="badge"/>, in one frame type: encoded once for each (frame type, bell,
    /// news mark) up to <see cref="SharedUnreadAtMost"/> unread mails, and shared by every lobby that takes it (§4.8) — each
    /// lobby encoding it in its turn allocated ~335 MiB a change at 20,000 lobbies (review P4.6 round 1, measured). Empty when
    /// the dialect has no such push.
    /// </summary>
    public Outgoing[] Push(WebSocketMessageType codec, InboxBadge badge) => Volatile.Read(ref _current).Push(codec, badge);

    /// <summary>
    /// The lines as they are now, as one object: a lobby holds the one it was last shown, so it can tell a change of the lines from
    /// a bell or news event, which take the same push path (<see cref="Snapshot.Shown"/>).
    /// </summary>
    public Snapshot Current => Volatile.Read(ref _current);

    /// <summary>One set of lines, and its pushes, each made the first time a lobby asks for it.</summary>
    internal sealed class Snapshot(ISocketDialect dialect, IReadOnlyList<string> lines)
    {
        private const int Bells = SharedUnreadAtMost + 1;

        // By (frame type, unread, news mark): 2 × 21 × 2 at most for a set of lines.
        private readonly Outgoing[]?[] _shared = new Outgoing[]?[2 * Bells * 2];

        // The marquee frames of these lines, by frame type: the same bytes for every lobby (no bell in them).
        private readonly Outgoing[]?[] _shown = new Outgoing[]?[2];

        public IReadOnlyList<string> Lines { get; } = lines;

        /// <summary>
        /// The frames that put these lines on the screen of a lobby already logged in, in one frame type: encoded once and shared,
        /// as the push is. Empty on a wire that draws its ticker from the cmd 104 it is sent, and empty for no lines.
        /// </summary>
        public Outgoing[] Shown(WebSocketMessageType codec)
        {
            var at = codec == WebSocketMessageType.Binary ? 0 : 1;
            if (Volatile.Read(ref _shown[at]) is { } shared)
            {
                return shared;
            }

            var frames = dialect.TickerShown(Lines);
            var made = frames.Length == 0 ? [] : Encode(codec, frames);
            return Interlocked.CompareExchange(ref _shown[at], made, null) ?? made;
        }

        public Outgoing[] Push(WebSocketMessageType codec, InboxBadge badge)
        {
            if (badge.UnreadMail is < 0 or > SharedUnreadAtMost)
            {
                return Make(codec, badge);
            }

            var at = (((codec == WebSocketMessageType.Binary ? 0 : Bells) + badge.UnreadMail) * 2) + (badge.NewNews ? 1 : 0);
            // No closure on every lobby's way: one made here was garbage at every push, the encoding cached or not.
            if (Volatile.Read(ref _shared[at]) is { } shared)
            {
                return shared;
            }

            var made = Make(codec, badge);
            return Interlocked.CompareExchange(ref _shared[at], made, null) ?? made;
        }

        private Outgoing[] Make(WebSocketMessageType codec, InboxBadge badge) =>
            dialect.MessagesAndNews(unread: badge.UnreadMail, tickerLines: Lines, newNews: badge.NewNews ? 1 : 0) is { } frame
                ? Encode(codec, frame)
                : [];
    }
}
