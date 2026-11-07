using System.Globalization;
using System.Text.Json.Nodes;
using Games.BanCa;
using Microsoft.Extensions.Configuration;
using Platform.Core.Time;
using Platform.GameHost.Games.BanCa;
using Platform.GameHost.Games.Bots;
using Platform.Infrastructure.Games.BanCa;
using Platform.Infrastructure.Games.Crowd;
using Platform.Protocol.BanCa;

namespace Platform.GameHost.Tests.BanCa;

/// <summary>
/// Bắn Cá's guests (docs/THIET-KE-BAN-CA.md §12): crowd names at a desk's free seats while real players shoot there, up to the
/// desk's most, a name in one place at a time; their shots and catches told as a player's, plain fish only, their money in memory;
/// a real player's seat sends the guest there away first; nobody real left, every guest leaves; no line for game 400, none comes.
/// </summary>
public sealed class BanCaGuestTableTests
{
    private static readonly BusinessCalendar Calendar = BusinessCalendar.FromTimeZoneId(BusinessCalendar.DefaultTimeZoneId);
    private static readonly DateTimeOffset Now = new(2026, 11, 7, 13, 0, 0, TimeSpan.Zero);
    private static readonly RoomRules Rules = global::Games.BanCa.Rooms.Defaults[0];

    [Fact]
    public void Guests_sit_at_free_seats_while_people_play_one_place_a_name_and_all_leave_when_nobody_is_left()
    {
        var crowd = Crowd(Uses(BanCaGame.GameId), mostPerDesk: 2);
        var table = new BanCaGuestTable(crowd, new Random(1));
        var other = new BanCaGuestTable(crowd, new Random(2));

        // Seat 0 is a real player's: the guests take 1 and 2, the desk's most.
        var turn = table.Turn(0, Now, peopleHere: true, new HashSet<short> { 0 }, Rules, () => []);
        var entered = turn.Frames.Where(frame => Id(frame) == BanCaWire.GamePlayerEnter).Select(frame => frame["content"]!).ToList();
        Assert.Equal([1L, 2L], entered.Select(guest => guest["staId"]!.GetValue<long>()));
        Assert.All(entered, guest =>
        {
            var id = guest["uid"]!.GetValue<long>();
            var money = guest["wl"]!.GetValue<long>();
            Assert.Equal(BanCaCrowd.SeatMoney(id), money);
            Assert.InRange(money, BotSeats.MinSeatMoney, BotSeats.MaxSeatMoney);
            Assert.Equal(0, money % 1_000);
            Assert.Contains(guest["bmul"]!.GetValue<long>(), Rules.Bets.Take(3));
        });
        Assert.Equal(2, table.Guests.Count);

        // Another desk of this host never seats the same names.
        other.Turn(0, Now, peopleHere: true, new HashSet<short>(), Rules, () => []);
        Assert.Equal(2, other.Guests.Count);
        Assert.Empty(table.Guests.Select(guest => guest.Name.Id).Intersect(other.Guests.Select(guest => guest.Name.Id)));

        // Nobody real left: every guest leaves (2008), and its name is free for another desk.
        var left = table.Turn(100, Now, peopleHere: false, new HashSet<short>(), Rules, () => []);
        Assert.Equal([1L, 2L], left.Frames.Where(frame => Id(frame) == BanCaWire.GameExit).Select(frame => frame["content"]!["staId"]!.GetValue<long>()).Order());
        Assert.Empty(table.Guests);
        Assert.NotNull(crowd.Take(Now));
    }

    [Fact]
    public void A_real_player_sitting_sends_the_guest_at_that_seat_away_first_and_no_guest_sits_at_a_players_seat()
    {
        var crowd = Crowd(Uses(BanCaGame.GameId), mostPerDesk: 3);
        var table = new BanCaGuestTable(crowd, new Random(3));
        table.Turn(0, Now, peopleHere: true, new HashSet<short> { 3 }, Rules, () => []);
        Assert.Equal([0, 1, 2], table.Guests.Select(guest => (int)guest.Seat).Order());

        var gone = table.Vacate(1);
        Assert.Equal((BanCaWire.GameExit, 1L), (Id(gone!), gone!["content"]!["staId"]!.GetValue<long>()));
        Assert.Null(table.Vacate(1));

        // The player holds seats 1 and 3 now: the guests stay at 0 and 2, none comes to 1.
        var turn = table.Turn(100, Now, peopleHere: true, new HashSet<short> { 1, 3 }, Rules, () => []);
        Assert.DoesNotContain(turn.Frames, frame => Id(frame) == BanCaWire.GamePlayerEnter);
        Assert.Equal([0, 2], table.Guests.Select(guest => (int)guest.Seat).Order());
    }

    [Fact]
    public void A_guest_shoots_on_its_rhythm_and_its_bullets_catch_only_plain_fish_on_the_screen_its_money_in_memory()
    {
        var crowd = Crowd(Uses(BanCaGame.GameId), mostPerDesk: 2);
        var table = new BanCaGuestTable(crowd, new Random(4));
        var plain = FishKinds.All.Where(kind => SpecialFish.Blastable(kind.Kind)).Select(kind => kind.Kind).Take(4).ToList();
        var fish = Enumerable.Range(1, 2_000).Select(id => ((long)id, plain[id % plain.Count])).ToList();
        var special = (FishId: 9_999L, Kind: FishKinds.BombFish);
        var dead = new HashSet<long>();
        var frames = new List<JsonObject>();
        for (long hostNow = 0; hostNow <= 120_000; hostNow += 100)
        {
            var turn = table.Turn(hostNow, Now, peopleHere: true, new HashSet<short>(), Rules, () => [.. fish.Where(f => !dead.Contains(f.Item1)).Take(30), special]);
            Assert.All(turn.Killed, id => Assert.True(dead.Add(id)));
            frames.AddRange(turn.Frames);
        }

        Assert.Equal(2, table.Guests.Count);
        foreach (var guest in table.Guests)
        {
            var mine = frames.Where(frame => Id(frame) != BanCaWire.GamePlayerEnter && frame["content"]!["staId"]!.GetValue<long>() == guest.Seat).ToList();
            var shots = mine.Where(frame => Id(frame) == BanCaWire.GameFire).Select(frame => frame["content"]!).ToList();
            var catches = mine.Where(frame => Id(frame) == BanCaWire.GameCatchFish).Select(frame => frame["content"]!).ToList();

            // A shot every 350–1 400 ms, at its level; its bullet ids one after another.
            Assert.InRange(shots.Count, 120_000 / BanCaGuest.MostGapMs - 1, (120_000 / BanCaGuest.LeastGapMs) + 1);
            Assert.All(shots, shot => Assert.Equal((guest.Bet, -1L), (shot["bmul"]!.GetValue<long>(), shot["lfid"]!.GetValue<long>())));
            Assert.Equal(shots.Select(shot => shot["bid"]!.GetValue<long>()).Order(), shots.Select(shot => shot["bid"]!.GetValue<long>()));
            Assert.Equal(shots.Count, shots.Select(shot => shot["bid"]!.GetValue<long>()).Distinct().Count());

            // Plain fish only, each once, at a multiple of its kind; the money as the shots and catches say.
            Assert.NotEmpty(catches);
            Assert.All(catches, caught =>
            {
                var id = caught["fid"]!.GetValue<long>();
                Assert.NotEqual(special.FishId, id);
                var kind = fish.Single(f => f.Item1 == id).Item2;
                Assert.Contains(caught["grw"]!.GetValue<long>() / guest.Bet, FishKinds.Of(kind).MultiplierValues.Select(value => (long)value));
                Assert.Equal(0, caught["grw"]!.GetValue<long>() % guest.Bet);
            });
            Assert.Equal(guest.Name.Money - (shots.Count * guest.Bet) + catches.Sum(caught => caught["grw"]!.GetValue<long>()), guest.Money);

            // Every money it tells (2007, 2037) is its money then: a shot spent, a catch paid.
            var money = guest.Name.Money;
            foreach (var frame in mine)
            {
                var content = frame["content"]!;
                switch (Id(frame))
                {
                    case BanCaWire.GameFire:
                        money -= guest.Bet;
                        break;
                    case BanCaWire.GameCatchFish:
                        money += content["grw"]!.GetValue<long>();
                        Assert.Equal(money, content["wl"]!.GetValue<long>());
                        break;
                    case BanCaWire.GameWallet:
                        Assert.Equal(money, content["wl"]!.GetValue<long>());
                        break;
                }
            }

            // Its money told to the others every 5 s.
            Assert.InRange(mine.Count(frame => Id(frame) == BanCaWire.GameWallet), (120_000 / BanCaGuestTable.WalletEveryMs) - 1, 120_000 / BanCaGuestTable.WalletEveryMs);
        }

        Assert.Equal(frames.Count(frame => Id(frame) == BanCaWire.GameCatchFish), dead.Count);
    }

    [Fact]
    public void A_guest_short_of_a_bullet_stops_shooting()
    {
        var guest = new BanCaGuest(new BanCaGuestName(7, "seven", 1_000), 2, 600, 0, new Random(5));
        Assert.NotNull(guest.Shoot(0));
        Assert.Equal(400, guest.Money);
        Assert.Null(guest.Shoot(500));
        Assert.Equal(400, guest.Money);
        guest.Won(1_200);
        Assert.NotNull(guest.Shoot(1_000));
        Assert.Equal(1_000, guest.Money);
    }

    [Fact]
    public void No_guest_comes_without_the_crowds_line_for_the_game_or_while_switched_off()
    {
        var elsewhere = Crowd(Uses(420), mostPerDesk: 2);
        Assert.False(elsewhere.Enabled);
        Assert.Empty(new BanCaGuestTable(elsewhere, new Random(6)).Turn(0, Now, peopleHere: true, new HashSet<short>(), Rules, () => []).Frames);

        var off = new BanCaCrowd(BanCaBotOptions.Off, Uses(BanCaGame.GameId), Calendar);
        off.Know(Names(40));
        Assert.False(off.Enabled);
        Assert.Null(off.Take(Now));
        Assert.Empty(new BanCaGuestTable(off, new Random(7)).Turn(0, Now, peopleHere: true, new HashSet<short>(), Rules, () => []).Frames);
    }

    [Fact]
    public void A_guests_money_is_even_in_the_logarithm_over_the_seat_band_in_whole_thousands()
    {
        var money = Enumerable.Range(1, 10_000).Select(id => BanCaCrowd.SeatMoney(id)).ToList();
        Assert.All(money, value => Assert.InRange(value, BotSeats.MinSeatMoney, BotSeats.MaxSeatMoney));
        Assert.All(money, value => Assert.Equal(0, value % 1_000));
        Assert.InRange(money.Order().ElementAt(money.Count / 2), 55_000_000, 72_000_000);
        Assert.Equal(money, Enumerable.Range(1, 10_000).Select(id => BanCaCrowd.SeatMoney(id)));
    }

    private static long Id(JsonObject frame) => frame["requestId"]!.GetValue<long>();

    private static BanCaCrowd Crowd(CrowdUses uses, int mostPerDesk)
    {
        var crowd = new BanCaCrowd(new BanCaBotOptions(true, mostPerDesk), uses, Calendar);
        crowd.Know(Names(40));
        return crowd;
    }

    private static List<(CrowdIdentity Identity, string Name)> Names(int count) =>
        [.. Enumerable.Range(1, count).Select(i => (new CrowdIdentity(500 + i, DateTimeOffset.UnixEpoch), "name" + i.ToString(CultureInfo.InvariantCulture)))];

    private static CrowdUses Uses(long gameId) => CrowdUses.From(new ConfigurationBuilder()
        .AddInMemoryCollection(new Dictionary<string, string?>
        {
            [CrowdUses.ReserveKey] = "40",
            [$"{CrowdUses.UsesKey}:{gameId}:Seats:Size"] = "24",
            [$"{CrowdUses.UsesKey}:{gameId}:Seats:StayMinutes"] = CrowdNames.StintMinutes.ToString(CultureInfo.InvariantCulture),
        })
        .Build());
}
