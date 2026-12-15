using System.Text.Json.Nodes;
using Platform.GameHost.Realtime;
using Platform.Protocol.XocDia.SevenGates;

namespace Platform.GameHost.Games.XocDia.SevenGates;

/// <summary>
/// Who a socket's list shows of a table and how many are in the room (docs/cong/go88/HOP-DONG-XOC-DIA.md §4, §11): the table's people —
/// its players on this host and the guests of its virtual table — richest first. A socket's list is the <see cref="Listed"/> richest
/// OTHERS — the client adds its own player itself when the list leaves it out (XocDiaController.ts:392-399) — of whom the client seats
/// the seven richest beside itself; the count of everyone (<c>tTU</c>) it shows past its seats. Immutable: the narrator replaces it.
/// Copied from Sunwin's classic seating (XocDiaClassicSeating, commit bde4baa9): its 1105 is a 206 here.
/// </summary>
internal sealed class XocDiaSevenGatesSeating
{
    /// <summary>The others a list shows: the client hides past its 15th person (XocDiaController.ts:349), its own one of them.</summary>
    public const int Listed = 14;

    private readonly XocDiaPerson[] _people;
    private readonly XocDiaPerson[] _guests;

    /// <param name="people">Each player once.</param>
    public XocDiaSevenGatesSeating(IEnumerable<XocDiaPerson> people)
        : this(people, [], 0)
    {
    }

    /// <param name="people">Each player once.</param>
    /// <param name="guests">The guests a list may show, each once: the <see cref="Listed"/> richest of them are kept.</param>
    /// <param name="guestCount">Every guest at the table, listed or not.</param>
    public XocDiaSevenGatesSeating(IEnumerable<XocDiaPerson> people, IEnumerable<XocDiaPerson> guests, int guestCount)
    {
        ArgumentNullException.ThrowIfNull(people);
        ArgumentNullException.ThrowIfNull(guests);
        _people = [.. people.Order(XocDiaPerson.Richest)];
        _guests = [.. guests.Order(XocDiaPerson.Richest).Take(Listed)];
        GuestCount = Math.Max(guestCount, _guests.Length);
    }

    public static XocDiaSevenGatesSeating Empty { get; } = new([]);

    /// <summary>The table's players on this host, richest first.</summary>
    public IReadOnlyList<XocDiaPerson> People => _people;

    /// <summary>The guests a list may show, richest first.</summary>
    public IReadOnlyList<XocDiaPerson> Guests => _guests;

    /// <summary>Every guest at the table.</summary>
    public int GuestCount { get; }

    /// <summary>Everyone at the table on this host — its players and its guests: <c>tTU</c>.</summary>
    public int Count => _people.Length + GuestCount;

    /// <summary>Everyone in the room as <paramref name="self"/>'s page counts it: itself among them, though the narrator has not yet seated it.</summary>
    public int CountWith(long self) => Count + (_people.Any(person => person.PlayerId == self) ? 0 : 1);

    /// <summary>The others <paramref name="self"/>'s list shows, richest first: players and guests alike.</summary>
    public IReadOnlyList<XocDiaPerson> ListOf(long self) =>
        [.. _people.Where(person => person.PlayerId != self).Concat(_guests).Order(XocDiaPerson.Richest).Take(Listed)];

    /// <summary>
    /// The players' list (915): everyone the room lists — its players and the guests a list may show —, <paramref name="self"/>
    /// first, then the richest, as the client sorts its popup (PopupUserBauCuaMoreNew.ts:171-173).
    /// </summary>
    public IReadOnlyList<XocDiaPerson> Everyone(long self) =>
        [.. _people.Where(person => person.PlayerId == self).Concat(_people.Where(person => person.PlayerId != self).Concat(_guests).Order(XocDiaPerson.Richest))];

    /// <summary>The guests in the table's eight seats — its eight richest, a player or a guest alike: those who speak.</summary>
    public IReadOnlyList<long> SeatedGuests()
    {
        var guests = _guests.Select(guest => guest.PlayerId).ToHashSet();
        return [.. _people.Concat(_guests).Order(XocDiaPerson.Richest).Take(XocDiaSevenGatesWire.SeatsShown).Select(person => person.PlayerId).Where(guests.Contains)];
    }

    /// <summary>
    /// The frames that take <paramref name="self"/>'s list and count from this seating to <paramref name="next"/>: a 200 that drops
    /// each one its list loses (<c>t</c> 2), then a 200 for each one it gains (<c>t</c> 1) — the client adds a person without looking
    /// for it, so a list never gains one it holds — and a 206 with the room's count when it changes.
    /// </summary>
    public List<JsonArray> ChangesTo(XocDiaSevenGatesSeating next, long self)
    {
        ArgumentNullException.ThrowIfNull(next);
        var before = ListOf(self).Select(person => person.PlayerId).ToHashSet();
        var after = next.ListOf(self);
        var kept = after.Select(person => person.PlayerId).ToHashSet();
        var frames = new List<JsonArray>();
        foreach (var gone in before.Where(playerId => !kept.Contains(playerId)).Order())
        {
            frames.Add(XocDiaSevenGatesFrames.PlayerLeft(gone));
        }

        foreach (var come in after.Where(person => !before.Contains(person.PlayerId)))
        {
            frames.Add(XocDiaSevenGatesFrames.PlayerJoined(new XocDiaSevenGatesPerson(come.PlayerId, come.DisplayName, come.Money, Avatars.UrlFor(come.PlayerId))));
        }

        if (next.CountWith(self) != CountWith(self))
        {
            frames.Add(XocDiaSevenGatesFrames.PeopleCounted(next.CountWith(self)));
        }

        return frames;
    }
}
