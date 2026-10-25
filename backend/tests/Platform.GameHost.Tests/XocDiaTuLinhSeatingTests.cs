using Platform.GameHost.Games.XocDia;
using Platform.GameHost.Games.XocDia.TuLinh;

namespace Platform.GameHost.Tests;

/// <summary>
/// What a zone's list shows of its room (<see cref="XocDiaTuLinhSeating"/>): the fourteen richest of the room's other players and its
/// guests — the eight the client seats and a page of its players' popup standing behind them — a player or a guest alike (owner,
/// 2026-10-14), a poorer player standing; everyone else and the audience as hidden users; and from one list to the next, a 200
/// for each who leaves or comes, with its money, and a 1105 when the hidden users change, or when they are told again — nothing
/// when nothing does.
/// </summary>
public sealed class XocDiaTuLinhSeatingTests
{
    private const long Me = 7;

    [Fact]
    public void A_list_shows_the_eight_seats_and_a_page_standing_the_richest_others_a_player_or_a_guest_alike()
    {
        // Guests 101–116 hold 20 down to 5 million; player 3 50 million, player 11 one million, me more than anyone.
        var seating = new XocDiaTuLinhSeating([Person(3, 50_000_000), Person(Me, 999_000_000), Person(11, 1_000_000)], Guests(16), GuestCount: 25, Audience: 900);

        Assert.Equal(14, XocDiaTuLinhSeating.Listed);
        Assert.Equal([3L, .. Enumerable.Range(101, 13).Select(id => (long)id)], seating.ListOf(Me).Select(person => person.PlayerId));
        // The other players (2) and the guests (25) less the fourteen listed, and the audience.
        Assert.Equal(2 + 25 - 14 + 900, seating.HiddenOf(Me));
        Assert.Equal(3 + 25 + 900, seating.Count);
        // Player 11's list: me first, the richest of all.
        Assert.Equal([Me, 3, .. Enumerable.Range(101, 12).Select(id => (long)id)], seating.ListOf(11).Select(person => person.PlayerId));
    }

    [Fact]
    public void A_player_poorer_than_the_guests_stands_and_a_richer_one_sits()
    {
        // Twelve players of a million each — player 5 of a hundred million — and eight guests of 20 down to 13 million.
        List<XocDiaPerson> people = [.. Enumerable.Range(1, 12).Select(id => Person(id, id == 5 ? 100_000_000 : 1_000_000))];
        var seating = new XocDiaTuLinhSeating(people, Guests(8), GuestCount: 8, Audience: 0);

        // Seated: player 5 and the seven richest guests; standing in the list: the eighth guest, then the players of a million.
        Assert.Equal([5L, 101, 102, 103, 104, 105, 106, 107, 108, 1, 2, 3, 4, 6], seating.ListOf(Me).Select(person => person.PlayerId));
        Assert.Equal(11 + 8 - 14, seating.HiddenOf(Me));
        Assert.Equal([101L, 102, 103, 104, 105, 106, 107], seating.SeatedGuests());
    }

    /// <summary>
    /// A seat left empty is taken at once (owner, 2026-10-16: "có người ra có người khác thế liền"): a seated player leaves, and the
    /// zone's list still holds fourteen — the next richest, standing in it already, takes the seat in the client, and one more
    /// comes into the list behind them.
    /// </summary>
    [Fact]
    public void A_seat_left_empty_is_taken_at_once_by_the_next_richest()
    {
        var rich = Person(3, 50_000_000);
        var before = new XocDiaTuLinhSeating([Person(Me, 1_000), rich], Guests(16), GuestCount: 40, Audience: 100);
        var after = before with { People = [Person(Me, 1_000)] };

        var frames = before.ChangesTo(after, Me, id => id * 1_000).Select(frame => frame.ToJsonString()).ToList();

        Assert.Equal(XocDiaTuLinhSeating.Listed, after.ListOf(Me).Count);
        // The eight seats after: the eight richest guests — the eighth stood in the list before, the 14th comes into it.
        Assert.Equal([.. Enumerable.Range(101, 8).Select(id => (long)id)], after.ListOf(Me).Take(XocDiaTuLinhSeating.Seats).Select(person => person.PlayerId));
        Assert.Equal(
            [
                """[5,{"cmd":200,"t":2,"p":{"uid":"3"},"gid":14}]""",
                $$"""[5,{"cmd":200,"t":1,"p":{"uid":"114","dn":"guest114","m":114000,"a":"{{Avatar(114)}}"},"gid":14}]""",
                """[5,{"cmd":1105,"ruc":126,"gid":14}]""",
            ],
            frames);
    }

    [Fact]
    public void Of_two_as_rich_the_lower_id_sits_first()
    {
        var seating = new XocDiaTuLinhSeating([Person(40, 5_000_000), Person(30, 5_000_000)], [Person(20, 5_000_000), Person(10, 5_000_000)], GuestCount: 2, Audience: 0);

        Assert.Equal([10L, 20, 30, 40], seating.ListOf(Me).Select(person => person.PlayerId));
    }

    /// <summary>
    /// From one list to the next, each zone is told what changes of ITS list: whoever left it, whoever came with its money now and
    /// avatar — the richest first — and its hidden users when they changed; the zone's own player is never in its own list.
    /// </summary>
    [Fact]
    public void Each_zone_is_told_who_left_its_list_who_came_and_its_hidden_users()
    {
        var before = new XocDiaTuLinhSeating([Person(Me, 1_000)], Guests(3), GuestCount: 3, Audience: 10);
        var after = new XocDiaTuLinhSeating([Person(Me, 1_000), Person(9, 30_000_000)], [.. Guests(3).Skip(1), Guest(104, 5_000_000)], GuestCount: 3, Audience: 12);

        var frames = before.ChangesTo(after, Me, id => id * 1_000).Select(frame => frame.ToJsonString()).ToList();

        Assert.Equal(
            [
                """[5,{"cmd":200,"t":2,"p":{"uid":"101"},"gid":14}]""",
                $$"""[5,{"cmd":200,"t":1,"p":{"uid":"9","dn":"name9","m":9000,"a":"{{Avatar(9)}}"},"gid":14}]""",
                $$"""[5,{"cmd":200,"t":1,"p":{"uid":"104","dn":"guest104","m":104000,"a":"{{Avatar(104)}}"},"gid":14}]""",
                """[5,{"cmd":1105,"ruc":12,"gid":14}]""",
            ],
            frames);
        Assert.Equal([9L, 104], before.Arriving(after, Me).Select(person => person.PlayerId));
    }

    [Fact]
    public void Nothing_changed_tells_nothing()
    {
        var seating = new XocDiaTuLinhSeating([Person(Me, 1_000), Person(9, 2_000)], Guests(4), GuestCount: 6, Audience: 30);

        Assert.Empty(seating.ChangesTo(seating with { }, Me, _ => 0));
        Assert.Empty(seating.ChangesTo(seating, 9, _ => 0));
    }

    /// <summary>
    /// Told again, the hidden users come whatever they are — the client drops them from the count it shows as it takes its room
    /// in (GV:1228-1254, 1771) — and nothing else: the list is as it was.
    /// </summary>
    [Fact]
    public void Told_again_the_hidden_users_come_unchanged_and_nothing_else()
    {
        var seating = new XocDiaTuLinhSeating([Person(Me, 1_000), Person(9, 2_000)], Guests(16), GuestCount: 30, Audience: 300);

        Assert.Equal(
            ["""[5,{"cmd":1105,"ruc":317,"gid":14}]"""],
            seating.ChangesTo(seating with { }, Me, _ => 0, hiddenAgain: true).Select(frame => frame.ToJsonString()));
    }

    private static string Avatar(long id) => Platform.GameHost.Realtime.Avatars.UrlFor(id);

    private static XocDiaPerson Person(long id, long money) => new(id, $"name{id}", money);

    /// <summary>Guests 101, 102, … holding 20 million, 19 million, … — the richest first.</summary>
    private static List<XocDiaPerson> Guests(int count) => [.. Enumerable.Range(0, count).Select(i => Guest(101 + i, (20 - i) * 1_000_000L))];

    private static XocDiaPerson Guest(long id, long money) => new(id, $"guest{id}", money);
}
