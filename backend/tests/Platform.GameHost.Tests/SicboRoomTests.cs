using Games.Sicbo;
using Microsoft.Extensions.Configuration;
using Platform.Core.Ledger;
using Platform.Core.Time;
using Platform.GameHost.Games.Bots;
using Platform.GameHost.Games.Cc30;
using Platform.GameHost.Games.Sicbo;
using Platform.Infrastructure.Games.Sicbo;
using Platform.Protocol.Cc30;
using Platform.Protocol.Sicbo;
using Platform.Infrastructure.Games.Crowd;

namespace Platform.GameHost.Tests;

/// <summary>
/// Who sits and who counts at the Sicbo table (owner, 2026-10-13: every Sicbo bot is display-only — the virtual table's
/// guests; 2026-10-14: "người với bot như nhau, ai nhiều tiền thì được ngồi ghế" — the seven richest sit, a player or a
/// guest alike, the richest first, chosen each round; a player who joins among the seven richest sits at once). The players
/// with a socket are seated the same way: SicboGatewayTests.
/// </summary>
public sealed class SicboRoomTests
{
    private static readonly BusinessCalendar Calendar = BusinessCalendar.FromTimeZoneId(BusinessCalendar.DefaultTimeZoneId);

    /// <summary>22:00 in Vietnam: the audience near its peak.</summary>
    private static readonly DateTimeOffset Evening = new(2026, 10, 12, 15, 0, 0, TimeSpan.Zero);

    [Fact]
    public void A_round_seats_the_seven_richest_guests_the_richest_first()
    {
        var room = new SicboRoom(new Cc30Clock(TimeProvider.System), SicboVariants.TaiPhuGameId);

        room.Seat([Guest(1, 50), Guest(2, 900), Guest(3, 10), Guest(5, 300), Guest(4, 300), Guest(6, 700), Guest(7, 20), Guest(8, 600), Guest(9, 5)]);

        // By money, whatever order they come in; equal money, the lower id first.
        var seats = room.Seats();
        Assert.Equal([2L, 6, 8, 4, 5, 1, 7], seats.Select(seat => seat.PlayerId));
        Assert.Equal(new Cc30TableSeat(2, "bot2name", SicboRoom.AvatarOf(2), 900), seats[0]);
        Assert.Equal((0, 9), (room.PlayerCount, room.GuestCount));
    }

    [Fact]
    public void A_guests_money_is_the_virtual_tables_and_no_balance_of_the_bus_touches_it()
    {
        var room = new SicboRoom(new Cc30Clock(TimeProvider.System), SicboVariants.TaiPhuGameId);
        room.Join(100, "player100", Money(100, 50));
        room.Seat([Guest(1, 70_000_000), Guest(2, 30_000_000)]);

        // A guest is a real bot: its real wallet may move in Tài Xỉu, and the bus says so. The table keeps the virtual money.
        Assert.False(room.Offer(new PlayerBalances(1, 5_000_000_000, 9, 0, 1)));
        Assert.Equal(70_000_000, room.Seats().Single(seat => seat.PlayerId == 1).Money);
        Assert.Equal(70_000_000, room.Everybody().Single(seat => seat.PlayerId == 1).Money);

        // The virtual table moves it; a player's balance still comes from the bus, and the virtual table never moves it.
        room.Show(1, 69_950_000);
        room.Show(100, 1);
        Assert.True(room.Offer(new PlayerBalances(100, 75, 2, 0, 1)));
        Assert.Equal([69_950_000L, 30_000_000, 75], room.Seats().Select(seat => seat.Money));

        // The next round's guests are the virtual table's anew: one gone is shown nowhere and moved no more.
        room.Seat([Guest(2, 30_000_000)]);
        room.Show(1, 1);
        Assert.Equal([2L, 100], room.Seats().Select(seat => seat.PlayerId));
        Assert.Equal([2L], room.Guests().Select(guest => guest.PlayerId));
    }

    [Fact]
    public void With_the_virtual_table_on_the_crowd_knows_the_roster_and_counts_the_audience()
    {
        var crowd = Crowd(enabled: true);
        crowd.Know([new SicboBot(11, "bot11name"), new SicboBot(12, "bot12name")]);

        Assert.Equal([11L, 12], crowd.Roster.Select(bot => bot.PlayerId));
        Assert.Equal(BotAudience.Count(SicboVariants.TaiPhuGameId, Evening, Calendar.TimeZone), crowd.Audience(Evening));
        Assert.True(crowd.Audience(Evening) > 500);
    }

    [Fact]
    public void With_the_virtual_table_off_the_table_is_its_sockets_alone()
    {
        var crowd = Crowd(enabled: false);
        crowd.Know([new SicboBot(11, "bot11name")]);

        Assert.Empty(crowd.Roster);
        Assert.Equal(0, crowd.Audience(Evening));
    }

    [Fact]
    public void The_seven_richest_sit_a_player_or_a_guest_alike()
    {
        var room = new SicboRoom(new Cc30Clock(TimeProvider.System), SicboVariants.TaiPhuGameId);
        room.Join(100, "player100", Money(100, 50));
        room.Join(101, "player101", Money(101, 900));
        room.Join(102, "player102", Money(102, 100_000_005));

        room.Seat([.. Enumerable.Range(1, 9).Select(id => Guest(id, 100_000_000 + id))]);

        // A player poorer than the guests stands (owner's web test, 2026-10-14: a player with little money sat over bots); one
        // with more sits among them by its money — equal to guest 5's, after it: the lower id first.
        Assert.Equal([9L, 8, 7, 6, 5, 102, 4], room.Seats().Select(seat => seat.PlayerId));
        Assert.Equal(3, room.Everybody().Count(seat => seat.PlayerId is 100 or 101 or 102));
    }

    [Fact]
    public void The_virtual_table_learns_how_many_guests_sit_and_the_most_a_standing_player_holds()
    {
        var room = new SicboRoom(new Cc30Clock(TimeProvider.System), SicboVariants.TaiPhuGameId);
        room.Join(100, "player100", Money(100, 50_000_000));
        room.Join(101, "player101", Money(101, 1_000));
        Cc30Guest[] guests =
            [Guest(1, 80_000_000), Guest(2, 60_000_000), Guest(3, 40_000_000), Guest(4, 30_000_000), Guest(5, 20_000_000), Guest(6, 10_000_000), Guest(7, 5_000_000), Guest(8, 1_000_000)];

        // 80, 60, the player's 50, 40, 30, 20 and 10 million sit: six guests; player 101 stands with 1,000.
        Assert.Equal((6, 1_000L), room.SeatsFor(guests));
        room.Seat(guests);
        Assert.Equal([1L, 2, 100, 3, 4, 5, 6], room.Seats().Select(seat => seat.PlayerId));

        // No player standing: 0.
        room.Leave(101);
        Assert.Equal((6, 0L), room.SeatsFor(guests));
    }

    [Fact]
    public void A_player_who_joins_among_the_seven_richest_sits_at_once_in_an_empty_seat_or_a_poorer_guests()
    {
        var room = new SicboRoom(new Cc30Clock(TimeProvider.System), SicboVariants.TaiPhuGameId);
        room.Seat([.. Enumerable.Range(1, 7).Select(id => Guest(id, id * 1_000))]);
        Assert.Equal([7L, 6, 5, 4, 3, 2, 1], room.Seats().Select(seat => seat.PlayerId));

        // Poorer than every guest: it stands. Richer than the poorest seated guests: it takes their seats, the poorest's first.
        room.Join(200, "player200", Money(200, 10));
        room.Join(201, "player201", Money(201, 6_500));
        room.Join(202, "player202", Money(202, 100_000));
        Assert.Equal([7L, 6, 5, 4, 3, 202, 201], room.Seats().Select(seat => seat.PlayerId));

        // A seated player who leaves leaves an empty seat: a player joining takes it only among the seven richest.
        room.Leave(201);
        Assert.Equal([7L, 6, 5, 4, 3, 202], room.Seats().Select(seat => seat.PlayerId));
        room.Join(203, "player203", Money(203, 500));
        Assert.Equal([7L, 6, 5, 4, 3, 202], room.Seats().Select(seat => seat.PlayerId));
        room.Join(204, "player204", Money(204, 3_500));
        Assert.Equal([7L, 6, 5, 4, 3, 202, 204], room.Seats().Select(seat => seat.PlayerId));
        room.Join(205, "player205", Money(205, 50_000));
        Assert.Equal([7L, 6, 5, 4, 205, 202, 204], room.Seats().Select(seat => seat.PlayerId));

        // The next round: everybody by money.
        room.Seat([.. Enumerable.Range(1, 7).Select(id => Guest(id, id * 1_000))]);
        Assert.Equal([202L, 205, 7, 6, 5, 4, 204], room.Seats().Select(seat => seat.PlayerId));
    }

    [Fact]
    public void A_seated_player_keeps_its_seat_through_the_round_and_a_richer_one_sits_from_the_next()
    {
        var room = new SicboRoom(new Cc30Clock(TimeProvider.System), SicboVariants.TaiPhuGameId);
        foreach (var id in Enumerable.Range(101, 7))
        {
            room.Join(id, $"player{id}", Money(id, id * 10));
        }

        room.Seat([]);
        Assert.Equal([107L, 106, 105, 104, 103, 102, 101], room.Seats().Select(seat => seat.PlayerId));

        // Every seat a player's: nobody is stood up in the middle of a round.
        room.Join(200, "player200", Money(200, 1_000_000));
        Assert.DoesNotContain(200L, room.Seats().Select(seat => seat.PlayerId));
        room.Seat([]);
        Assert.Equal([200L, 107, 106, 105, 104, 103, 102], room.Seats().Select(seat => seat.PlayerId));
    }

    [Fact]
    public void Everybody_at_the_table_is_listed_the_richest_first_players_and_guests()
    {
        var room = new SicboRoom(new Cc30Clock(TimeProvider.System), SicboVariants.TaiPhuGameId);
        room.Join(100, "player100", Money(100, 700));
        room.Seat([Guest(1, 50), Guest(2, 900), Guest(3, 700)]);

        Assert.Equal(
            [new Cc30TableSeat(2, "bot2name", SicboRoom.AvatarOf(2), 900), new Cc30TableSeat(3, "bot3name", SicboRoom.AvatarOf(3), 700),
             new Cc30TableSeat(100, "player100", SicboRoom.AvatarOf(100), 700), new Cc30TableSeat(1, "bot1name", SicboRoom.AvatarOf(1), 50)],
            room.Everybody());
    }

    private static PlayerBalances Money(long id, long gold) => new(id, gold, 1, 0, 1);

    private static Cc30Guest Guest(long id, long money) => new(id, $"bot{id}name", money);

    private static SicboCrowd Crowd(bool enabled)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { [SicboBotOptions.EnabledKey] = enabled ? "true" : "false" })
            .Build();
        return new SicboCrowd(SicboVariants.TaiPhuGameId, SicboBotOptions.FromConfiguration(configuration), Calendar, CrowdUses.None);
    }
}
