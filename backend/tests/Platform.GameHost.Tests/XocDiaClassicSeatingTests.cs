using Platform.GameHost.Games.XocDia;
using Platform.GameHost.Games.XocDia.Classic;

namespace Platform.GameHost.Tests;

/// <summary>
/// Who a socket's list shows of a classic table (<see cref="XocDiaClassicSeating"/>): the fourteen richest others — players and
/// the virtual table's guests alike — the rest counted; the guests among the eight richest are those who speak; with no guest, the
/// lists are the players' as before.
/// </summary>
public sealed class XocDiaClassicSeatingTests
{
    [Fact]
    public void With_no_guest_a_list_is_the_fourteen_richest_other_players_and_the_rest_counted()
    {
        List<XocDiaPerson> players = [.. Enumerable.Range(1, 20).Select(id => new XocDiaPerson(id, $"p{id}", id * 1_000L))];
        var seating = new XocDiaClassicSeating(players);

        var list = seating.ListOf(20);
        Assert.Equal(XocDiaClassicSeating.Listed, list.Count);
        Assert.Equal(Enumerable.Range(6, 14).Reverse().Select(id => (long)id), list.Select(person => person.PlayerId));
        Assert.Equal(5, seating.HiddenOf(20));
        Assert.Equal(6, seating.HiddenOf(99));
        Assert.Empty(seating.SeatedGuests());
        Assert.Equal(20, seating.Count);
    }

    [Fact]
    public void Guests_are_listed_among_the_players_by_their_money_and_the_unlisted_ones_counted()
    {
        List<XocDiaPerson> players = [new(1, "me", 5_000), new(2, "rich", 900_000), new(3, "poor", 200)];
        List<XocDiaPerson> guests = [.. Enumerable.Range(0, 20).Select(i => new XocDiaPerson(7_000 + i, $"g{i}", 10_000L + (i * 50_000)))];
        var seating = new XocDiaClassicSeating(players, guests, guestCount: 35);

        // The fourteen richest of the 14 guests kept and the two other players: player 2 among them, player 3 not.
        var list = seating.ListOf(1);
        Assert.Equal(XocDiaClassicSeating.Listed, list.Count);
        Assert.Equal(list.OrderByDescending(person => person.Money).Select(person => person.PlayerId), list.Select(person => person.PlayerId));
        Assert.Contains(list, person => person.PlayerId == 2);
        Assert.DoesNotContain(list, person => person.PlayerId == 3);
        Assert.Equal(XocDiaClassicSeating.Listed, seating.Guests.Count);

        // Counted: the other players and every guest, less who is listed.
        Assert.Equal(2 + 35 - XocDiaClassicSeating.Listed, seating.HiddenOf(1));

        // The eight richest sit: player 2 and seven guests — those seven speak.
        var seated = seating.SeatedGuests();
        Assert.Equal(7, seated.Count);
        Assert.All(seated, id => Assert.InRange(id, 7_000, 7_019));
        Assert.Equal(38, seating.Count);
    }

    [Fact]
    public void A_guest_coming_into_a_list_is_told_with_its_money_and_the_count_changes_with_it()
    {
        var before = new XocDiaClassicSeating([new XocDiaPerson(1, "me", 5_000)], [new XocDiaPerson(7_000, "g0", 50_000)], guestCount: 1);
        var after = new XocDiaClassicSeating(
            [new XocDiaPerson(1, "me", 5_000)], [.. Enumerable.Range(0, 16).Select(i => new XocDiaPerson(7_000 + i, $"g{i}", 50_000L - i))], guestCount: 16);

        var frames = before.ChangesTo(after, 1).Select(frame => frame.ToJsonString()).ToList();

        // Fourteen listed of sixteen: the one it held stays, thirteen come (each with its money), and two are counted.
        Assert.Equal(13, frames.Count(frame => frame.Contains("\"t\":1", StringComparison.Ordinal)));
        Assert.Contains(frames, frame => frame.Contains("\"uid\":\"7013\"", StringComparison.Ordinal) && frame.Contains("\"m\":49987", StringComparison.Ordinal));
        Assert.DoesNotContain(frames, frame => frame.Contains("\"t\":2", StringComparison.Ordinal));
        Assert.Contains(frames, frame => frame.Contains("\"cmd\":1105", StringComparison.Ordinal) && frame.Contains("\"ruc\":2", StringComparison.Ordinal));
    }
}
