using Platform.Protocol.Tables;

namespace Platform.GameHost.Tables;

// What a seat that only WATCHES a round sees of it (the owner, 2026-11-02: "vào giữa ván phải thấy bài trên bàn"): NOT one of
// the frozen seams. Until then a seat that was not dealt in read the table's plain snapshot, in which a game has no say and
// no card has a place (docs/THIET-KE-P6.md §5.10, S3): a page that came in mid-round showed an empty table — no card backs,
// nothing played — and drew none of the plays told after it either, having no backs to play them from. A game whose round
// implements this gives its own snapshot to such a seat; a game that does not keeps the plain one.

/// <summary>
/// A round that shows itself to a seat that only watches it: every seat's card backs, what lies on the table, whose turn and
/// how much of it is left — what EVERYBODY at the table may see, and nothing more. Never a card a seat holds unseen: the
/// frame is a <see cref="TableFrame"/>, which holds no seat's view of the round (docs/THIET-KE-P6.md §5.4).
/// </summary>
internal interface IWatchedRound
{
    /// <summary>
    /// The snapshot (202) of the round in progress for <paramref name="watcherId"/>, a player seated at the table and NOT dealt
    /// in: the table as the frame draws it — <paramref name="table"/>, its phase "playing", the watcher's own row in it — and
    /// the round as everybody sees it. Null: the round has none to give now, and the watcher reads the table's plain snapshot.
    /// Pure; the frame turns it into bytes at once, and a snapshot that cannot be built is told as the plain one.
    /// </summary>
    /// <param name="clockLeft">What is left of the clock the round last asked for; zero when none runs.</param>
    TableFrame? WatchOf(long watcherId, TableSnapshot table, TimeSpan clockLeft);
}
