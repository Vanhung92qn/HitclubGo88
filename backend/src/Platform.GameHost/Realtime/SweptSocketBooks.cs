using Platform.Core.Identity;

namespace Platform.GameHost.Realtime;

/// <summary>
/// A book of sockets the login sweep checks besides <see cref="SocketRegistry"/> (docs/THIET-KE-CHI-TIET-NGUOI-CHOI.md §3.5, part B1): Bắn Cá's,
/// cc30's, the C5 and Volta pages', Lô Đề's chat, Lô Đề Siêu Tốc MD5's pages. Each heard only the bus's events (login.ended, player.locked) —
/// MD5's pages not even those —, and the bus may drop one: a socket whose login ended unseen stayed open. The sweep now asks the database about their logins too, every
/// <see cref="RealtimeOptions.SweepInterval"/>, and ends the ones that ended — each book telling its sockets as it tells them on an event.
/// </summary>
internal interface ISweptSocketBook
{
    /// <summary>The logins of its sockets logged in (never 0: a chat socket before its login is no one's yet), a snapshot taken under its lock.</summary>
    long[] LoginIds();

    /// <summary>The sockets of those logins told the login ended, as the book tells it, and closed (closing twice does nothing).</summary>
    void EndLogins(IReadOnlySet<long> loginIds, LoginEnd reason);
}
