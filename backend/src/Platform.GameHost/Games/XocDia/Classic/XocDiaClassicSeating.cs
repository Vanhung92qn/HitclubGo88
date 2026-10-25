using System.Text.Json.Nodes;
using Platform.GameHost.Realtime;
using Platform.Protocol.XocDia.Classic;

namespace Platform.GameHost.Games.XocDia.Classic;

/// <summary>
/// Who a socket's list shows of a table and who it only counts (docs/HOP-DONG-XOC-DIA.md §11.6): the table's people — its players
/// on this host and the guests of its virtual table — richest first. A socket's list is the <see cref="Listed"/> richest OTHERS —
/// its own player the client shows in its own place, found by its display name (XocDiaFullScreenGameView.ts:993) — of whom the
/// client seats the eight richest itself and keeps the rest in its players' popup; the others beyond them it is told the count of
/// (<c>ruc</c>). Immutable: the narrator replaces it.
/// </summary>
internal sealed class XocDiaClassicSeating
{
    /// <summary>The others a list shows: eight seats and six more in the popup, as Tứ Linh's list.</summary>
    public const int Listed = 14;

    private readonly XocDiaPerson[] _people;
    private readonly XocDiaPerson[] _guests;

    /// <param name="people">Each player once.</param>
    public XocDiaClassicSeating(IEnumerable<XocDiaPerson> people)
        : this(people, [], 0)
    {
    }

    /// <param name="people">Each player once.</param>
    /// <param name="guests">The guests a list may show, each once: the <see cref="Listed"/> richest of them are kept.</param>
    /// <param name="guestCount">Every guest at the table, listed or not.</param>
    public XocDiaClassicSeating(IEnumerable<XocDiaPerson> people, IEnumerable<XocDiaPerson> guests, int guestCount)
    {
        ArgumentNullException.ThrowIfNull(people);
        ArgumentNullException.ThrowIfNull(guests);
        _people = [.. people.Order(XocDiaPerson.Richest)];
        _guests = [.. guests.Order(XocDiaPerson.Richest).Take(Listed)];
        GuestCount = Math.Max(guestCount, _guests.Length);
    }

    public static XocDiaClassicSeating Empty { get; } = new([]);

    /// <summary>The table's players on this host, richest first.</summary>
    public IReadOnlyList<XocDiaPerson> People => _people;

    /// <summary>The guests a list may show, richest first.</summary>
    public IReadOnlyList<XocDiaPerson> Guests => _guests;

    /// <summary>Every guest at the table.</summary>
    public int GuestCount { get; }

    /// <summary>Everyone at the table on this host: its players and its guests.</summary>
    public int Count => _people.Length + GuestCount;

    /// <summary>The others <paramref name="self"/>'s list shows, richest first: players and guests alike.</summary>
    public IReadOnlyList<XocDiaPerson> ListOf(long self) =>
        [.. _people.Where(person => person.PlayerId != self).Concat(_guests).Order(XocDiaPerson.Richest).Take(Listed)];

    /// <summary>The others at the table <paramref name="self"/>'s list does not show: its <c>ruc</c>.</summary>
    public long HiddenOf(long self) => Math.Max(0, _people.Count(person => person.PlayerId != self) + GuestCount - ListOf(self).Count);

    /// <summary>The guests in the table's eight seats — its eight richest, a player or a guest alike: those who speak.</summary>
    public IReadOnlyList<long> SeatedGuests()
    {
        var guests = _guests.Select(guest => guest.PlayerId).ToHashSet();
        return [.. _people.Concat(_guests).Order(XocDiaPerson.Richest).Take(XocDiaClassicWire.SeatsShown).Select(person => person.PlayerId).Where(guests.Contains)];
    }

    /// <summary>
    /// The frames that take <paramref name="self"/>'s list and count from this seating to <paramref name="next"/>: a 200 that
    /// drops each one its list loses (<c>t</c> 2), then a 200 for each one it gains (<c>t</c> 1) — the client adds a player
    /// without looking for it, so a list never gains one it holds — and a 1105 when its count changes.
    /// </summary>
    public List<JsonArray> ChangesTo(XocDiaClassicSeating next, long self)
    {
        ArgumentNullException.ThrowIfNull(next);
        var before = ListOf(self).Select(person => person.PlayerId).ToHashSet();
        var after = next.ListOf(self);
        var kept = after.Select(person => person.PlayerId).ToHashSet();
        var frames = new List<JsonArray>();
        foreach (var gone in before.Where(playerId => !kept.Contains(playerId)).Order())
        {
            frames.Add(XocDiaClassicFrames.PlayerLeft(gone));
        }

        foreach (var come in after.Where(person => !before.Contains(person.PlayerId)))
        {
            frames.Add(XocDiaClassicFrames.PlayerJoined(come.PlayerId, come.DisplayName, come.Money, Avatars.UrlFor(come.PlayerId)));
        }

        if (next.HiddenOf(self) != HiddenOf(self))
        {
            frames.Add(XocDiaClassicFrames.HiddenPlayers(next.HiddenOf(self)));
        }

        return frames;
    }
}
