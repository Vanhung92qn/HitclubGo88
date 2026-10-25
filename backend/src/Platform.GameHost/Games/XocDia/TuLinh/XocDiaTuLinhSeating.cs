using System.Text.Json.Nodes;
using Platform.GameHost.Realtime;
using Platform.Protocol.XocDia.TuLinh;

namespace Platform.GameHost.Games.XocDia.TuLinh;

/// <summary>
/// Who a zone's list shows of its room, and what tells it a change (docs/THIET-KE-XOC-DIA.md §4.12). The client keeps a list of
/// the room's people — its snapshot's <c>ps</c> and every 200 since — richest first, seats the eight richest others, puts the
/// rest of its list in its players' popup, and counts everyone else by <c>ruc</c> (XocDiaTuLinhGameView.ts:824-866, 1584-1590,
/// 1707-1775; XocDiaTuLinhUserOnlinePopup.ts). A zone's list is the <see cref="Listed"/> richest of the room's other players on
/// this host and its richest guests, a player or a guest alike (owner, 2026-10-14: "ai nhiều tiền ngồi" —
/// docs/THIET-KE-BOT-CHUNG.md §3.1): the eight seats, and a page of the popup standing behind them — so that a seat left empty
/// is taken at once by the next richest, and the popup opens on people (owner, 2026-10-16: "ghế không được trống, có người ra
/// có người khác thế liền"). Everyone else, and the audience, is in its <c>ruc</c>.
/// </summary>
/// <param name="People">The room's players on this host.</param>
/// <param name="Guests">The guests a list may show: the richest of the room's, <see cref="Listed"/> at the most.</param>
/// <param name="GuestCount">Every guest of the room.</param>
/// <param name="Audience">The room's audience: a count only.</param>
internal sealed record XocDiaTuLinhSeating(IReadOnlyList<XocDiaPerson> People, IReadOnlyList<XocDiaPerson> Guests, int GuestCount, int Audience)
{
    /// <summary>The seats the client shows beside the player's own: eight (XocDiaTuLinhGameView.ts:1729-1775).</summary>
    public const int Seats = 8;

    /// <summary>
    /// The rows a page of the client's players' popup holds: what it shows of its list beyond the seats, before it asks for the
    /// hidden users' pages (1106; XocDiaTuLinhUserOnlinePopup.ts:53-112).
    /// </summary>
    public const int PopupPage = 6;

    /// <summary>
    /// The others a zone's list shows: the eight seated and one page of the popup standing. A page, not more: the popup asks for
    /// its first page of hidden users with <c>S</c> = 6 once its list fills one page, and 12 when its list is empty
    /// (XocDiaTuLinhUserOnlinePopup.ts:71-85) — one page of the list keeps every hidden user on a page it asks for.
    /// </summary>
    public const int Listed = Seats + PopupPage;

    public static readonly XocDiaTuLinhSeating Empty = new([], [], 0, 0);

    /// <summary>
    /// The others the list of <paramref name="self"/>'s zone shows: the <see cref="Listed"/> richest of the room's other players
    /// and its guests, richest first (ties: the lower id).
    /// </summary>
    public IReadOnlyList<XocDiaPerson> ListOf(long self) =>
        [.. People.Where(person => person.PlayerId != self).Concat(Guests).OrderBy(person => person, Richest).Take(Listed)];

    /// <summary>
    /// The guests in the room's seats — the <see cref="Seats"/> richest of its players and its listed guests — by id: the guests
    /// that talk (owner, 2026-10-15: only the seated guests chat).
    /// </summary>
    public IReadOnlyList<long> SeatedGuests()
    {
        var guests = Guests.Select(guest => guest.PlayerId).ToHashSet();
        return [.. People.Concat(Guests).OrderBy(person => person, Richest).Take(Seats).Select(person => person.PlayerId).Where(guests.Contains)];
    }

    /// <summary>The room's people <paramref name="self"/>'s list does not show, and the audience: its <c>ruc</c>.</summary>
    public long HiddenOf(long self)
    {
        var others = People.Count(person => person.PlayerId != self) + GuestCount;
        return others - ListOf(self).Count + Audience;
    }

    /// <summary>Everyone in the room: what the table list counts (<c>rmC</c>).</summary>
    public long Count => People.Count + GuestCount + Audience;

    /// <summary>The richest first; of two as rich, the lower id: the order the places are given in.</summary>
    public static IComparer<XocDiaPerson> Richest => XocDiaPerson.Richest;

    /// <summary>Who comes into <paramref name="self"/>'s list from this to <paramref name="next"/>: whose money its 200 must carry.</summary>
    public IEnumerable<XocDiaPerson> Arriving(XocDiaTuLinhSeating next, long self)
    {
        ArgumentNullException.ThrowIfNull(next);
        var was = ListOf(self);
        return next.ListOf(self).Where(person => !was.Any(other => other.PlayerId == person.PlayerId));
    }

    /// <summary>
    /// What tells <paramref name="self"/>'s zone the room as <paramref name="next"/> shows it, after this: 200 for each who leaves
    /// its list and each who comes in — with its money now, <paramref name="moneyOf"/> — and 1105 when its hidden users change,
    /// or whatever they are when <paramref name="hiddenAgain"/>: the client drops them from the count it shows as it takes its
    /// room in (its showFull, GV:1228-1254, 1771), and only a 1105, a 200 or a 904 puts them back.
    /// </summary>
    public List<JsonArray> ChangesTo(XocDiaTuLinhSeating next, long self, Func<long, long> moneyOf, bool hiddenAgain = false)
    {
        ArgumentNullException.ThrowIfNull(next);
        ArgumentNullException.ThrowIfNull(moneyOf);
        var was = ListOf(self);
        var now = next.ListOf(self);
        var frames = new List<JsonArray>();
        foreach (var left in was.Where(person => !now.Any(other => other.PlayerId == person.PlayerId)))
        {
            frames.Add(XocDiaTuLinhFrames.PlayerLeft(XocDiaTuLinhPlugins.Uid(left.PlayerId)));
        }

        foreach (var came in Arriving(next, self))
        {
            frames.Add(XocDiaTuLinhFrames.PlayerJoined(
                new XocDiaTuLinhShownPlayer(XocDiaTuLinhPlugins.Uid(came.PlayerId), came.DisplayName, moneyOf(came.PlayerId), Avatars.UrlFor(came.PlayerId), [])));
        }

        if (hiddenAgain || next.HiddenOf(self) != HiddenOf(self))
        {
            frames.Add(XocDiaTuLinhFrames.HiddenUsers(next.HiddenOf(self)));
        }

        return frames;
    }
}
