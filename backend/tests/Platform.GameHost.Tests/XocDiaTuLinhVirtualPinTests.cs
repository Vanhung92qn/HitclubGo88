using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Games.XocDia;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Platform.GameHost.Games.XocDia;
using Platform.GameHost.Games.XocDia.TuLinh;
using Platform.Infrastructure.Games.XocDia;

namespace Platform.GameHost.Tests;

/// <summary>
/// Tứ Linh's virtual table pinned to the draw: what it shows for fixed inputs, hashed — every guest's money, every round's plan,
/// every room's guests, a whole table's life and a seeded chatter's lines. The other Tứ Linh tests are statistical and would not
/// see a draw reordered; these see one changed number. Taken on the code as it plays (main f8323703) before the family's virtual
/// pieces are lifted out of it (docs/THIET-KE-XOC-DIA.md §12): the lift must leave every hash as it is.
/// </summary>
public sealed class XocDiaTuLinhVirtualPinTests
{
    private static readonly DateTimeOffset Peak = XocDiaTuLinhGuestsTests.Peak;
    private static readonly TimeSpan RoundLength = TimeSpan.FromSeconds(33);

    [Fact]
    public void Every_guests_money_is_drawn_as_before()
    {
        var text = new StringBuilder();
        foreach (var room in XocDiaTuLinhOptions.AllRooms)
        {
            for (var id = 1L; id <= 2_000; id++)
            {
                text.Append(Line(room, id, XocDiaTuLinhVirtualTable.InitialMoney(room, id), XocDiaTuLinhVirtualTable.SeatNameMoney(room, id)));
            }
        }

        for (var id = 1L; id <= 2_000; id++)
        {
            text.Append(Line(id, XocDiaTuLinhVirtualTable.CandidateMoney(id)));
        }

        Pinned("13a7c16ed66d3770c64b555cf208c4f811cda1e9398952d4cb9aff9f35c64737", text);
    }

    [Fact]
    public void Every_rounds_plan_is_drawn_as_before()
    {
        double[] fullness = [0.05, 0.4, 1.0];
        long[] standing = [0, 2_000_000, 150_000_000];
        var text = new StringBuilder();
        for (var k = 1; k <= 120; k++)
        {
            foreach (var room in XocDiaTuLinhOptions.AllRooms)
            {
                List<XocDiaGuest> guests = [.. Enumerable.Range(0, 30 + (k % 11)).Select(i => new XocDiaGuest(((k * 37) + (i * 13)) % 2_000 + 1, $"g{i}"))];
                guests = [.. guests.DistinctBy(guest => guest.PlayerId)];
                var plan = XocDiaTuLinhVirtualPlan.ForRound(
                    (k * 4L) + (long)room,
                    room,
                    XocDiaTuLinhOptions.Production.Of(room),
                    TimeSpan.FromSeconds(20),
                    XocDiaTuLinhNarrator.BettingEvery,
                    guests,
                    fullness[k % fullness.Length],
                    k % 9,
                    standing[k % standing.Length],
                    id => (id % 3 == 0 ? XocDiaTuLinhVirtualTable.SeatNameMoney(room, id) : XocDiaTuLinhVirtualTable.InitialMoney(room, id)) + (k * 1_000));
                text.Append(Line(plan.RoundId, plan.Frame.Ticks, string.Join(',', plan.Guests.Select(guest => guest.PlayerId))));
                foreach (var frame in plan.Frames)
                {
                    text.Append(Line(Crowd(frame.Crowd), Bets(frame.Guests)));
                }
            }
        }

        Pinned("948d8b4deae95700ebd58f090646a309880fbb6c726a274101a0ee43dcee7ddd", text);
    }

    [Fact]
    public void Every_rooms_guests_are_drawn_as_before()
    {
        var names = XocDiaTuLinhGuestsTests.Identities(3_000);
        var uses = XocDiaTuLinhGuestsTests.UsesOf(3_000);
        var text = new StringBuilder();
        foreach (var start in new[] { Peak, XocDiaTuLinhGuestsTests.Quiet })
        {
            for (var round = 0; round < 150; round++)
            {
                var opens = start + (RoundLength * round);
                foreach (var (room, guests) in XocDiaTuLinhGuests.At(opens, names, uses, XocDiaTuLinhGuestsTests.Calendar).OrderBy(pair => pair.Key))
                {
                    text.Append(Line(opens.ToUnixTimeSeconds(), room, string.Join(',', guests.Candidates), string.Join(',', guests.Standing)));
                }
            }
        }

        Pinned("acc5d7edb34e35a1fedca03c81470ba4179885b521729508faa04929e97afa7f", text);
    }

    [Fact]
    public void A_tables_life_is_shown_as_before()
    {
        var table = new XocDiaTuLinhVirtualTable(XocDiaTuLinhOptions.Production, true, XocDiaTuLinhGuestsTests.UsesOf(3_000), XocDiaTuLinhGuestsTests.Calendar);
        table.Roster([.. XocDiaTuLinhGuestsTests.Identities(3_000).Select(name => new XocDiaCrowdName(name.Id, name.CreatedAt, $"name{name.Id}"))]);
        var text = new StringBuilder();
        for (var k = 0; k < 60; k++)
        {
            var opens = Peak + (RoundLength * k);
            foreach (var room in XocDiaTuLinhOptions.AllRooms)
            {
                var white = ((k * 7) + (int)room) % 5;
                var coins = Enumerable.Range(0, 4).Select(coin => coin < white ? CoinFace.White : CoinFace.Red).ToArray();
                var round = new XocDiaRoundRecord(
                    (k * 4L) + (long)room + 1, (short)room, 1, XocDiaRoundStatus.Open, 1_000, RoundSchedule.Default.TimesFrom(opens), null, null, null,
                    new RoundDraw(new Coins(coins[0], coins[1], coins[2], coins[3]), new string('a', Commitment.KeyLength)));
                List<XocDiaPerson> players = [.. Enumerable.Range(0, k % 4).Select(i => new XocDiaPerson(90_000 + i, $"p{i}", (i + 1) * 7_500_000L * (k % 3 + 1)))];

                // A host that first sees the round some way into its betting, in every other round.
                var seen = k % 2 == 0 ? opens : round.Times.BettingStarts + TimeSpan.FromSeconds(k % 7);
                table.Begin(room, round, seen, players);
                text.Append(Line(round.Id, string.Join(',', table.Guests(room).Select(guest => $"{guest.Guest.PlayerId}:{guest.Money}"))));
                for (var at = round.Times.BettingStarts; at < round.Times.Closes; at += TimeSpan.FromMilliseconds(1_300))
                {
                    var shown = table.Take(room, round, at);
                    text.Append(Line(Crowd(shown.Crowd), Bets(shown.Guests)));
                }

                var last = table.Close(room, round.Id);
                text.Append(Line(Crowd(last.Crowd), Bets(last.Guests)));
                text.Append(Line(Crowd(table.Totals(room, new Dictionary<int, long> { [2] = 5_000, [5] = 12_000 }))));
                text.Append(Line(string.Join(';', table.Stakes(room, round.Id).OrderBy(guest => guest.Key).Select(guest => $"{guest.Key}={Crowd(guest.Value)}"))));
                if (k % 9 == 4)
                {
                    table.Refunded(room, round.Id);
                    text.Append(Line("refunded"));
                }
                else
                {
                    text.Append(Line(string.Join(',', table.Paid(room, round).Select(outcome => $"{outcome.PlayerId}:{outcome.Stake}:{outcome.Returned}"))));
                }

                text.Append(Line(string.Join(',', table.Guests(room).Select(guest => $"{guest.Guest.PlayerId}:{guest.Money}:{table.MoneyOf(room, guest.Guest.PlayerId)}"))));
            }
        }

        Pinned("8a34cd70ecd7f1a265833d89077c3a90d32233b5c1eec140dc92715d4dd3e9ae", text);
    }

    [Fact]
    public void A_seeded_chatter_says_what_it_said()
    {
        var clock = new FakeTimeProvider(Peak);
        var chatter = new XocDiaTuLinhBotChatter(true, 12, clock, NullLogger.Instance, new Random(11));
        var text = new StringBuilder();
        for (var k = 1; k <= 80; k++)
        {
            foreach (var room in XocDiaTuLinhOptions.AllRooms)
            {
                var roundId = (k * 4L) + (long)room;
                List<long> listed = [.. Enumerable.Range(0, 3 + (k % 5)).Select(i => 500L + (i * 3) + (k % 4))];
                List<PlacedBet> clicks = [.. listed.Take(4).Select((guest, i) => new PlacedBet(i + 1, guest, (k + i) % 7, 1_000L * (i + 1)))];
                chatter.Betting(room, roundId, clicks);
                text.Append(Line(Told(chatter.Tick(room, roundId, listed, watched: k % 6 != 0))));
                clock.Advance(TimeSpan.FromMilliseconds(1_700));
                var white = k % 5;
                var coins = new Coins(
                    white > 0 ? CoinFace.White : CoinFace.Red, white > 1 ? CoinFace.White : CoinFace.Red, white > 2 ? CoinFace.White : CoinFace.Red, white > 3 ? CoinFace.White : CoinFace.Red);
                List<PlayerOutcome> outcomes = [.. clicks.Select((click, i) => new PlayerOutcome(click.PlayerId, click.Amount, i % 3 == 0 ? 0 : click.Amount * (i % 3)))];
                var stakes = clicks.ToDictionary(click => click.PlayerId, click => (IReadOnlyDictionary<int, long>)new Dictionary<int, long> { [click.GateId] = click.Amount });
                chatter.Finished(room, roundId, coins, outcomes, stakes);
                for (var tick = 0; tick < 4; tick++)
                {
                    clock.Advance(TimeSpan.FromMilliseconds(900));
                    text.Append(Line(Told(chatter.Tick(room, roundId, listed, watched: true))));
                }
            }
        }

        // Owner 2026-11-17 (live-polish-3 #2, df59dc77): the non-Live chatters' icon share fell to 2/4/2, reordering this seeded
        // chatter's draws — the hash moved. The four pins above (money, plan, guests, a table's life) do not touch the chatter and
        // stay as they were, so the move is the icons' and nothing else's.
        Pinned("87d70bf74b5465aca0438f5f80e13e14d8420786f9c398145c6c9a320106674f", text);
    }

    private static string Told(IEnumerable<XocDiaGuestLine> lines) => string.Join('|', lines.Select(line => $"{line.GuestId}:{line.Text}"));

    private static string Crowd(IReadOnlyDictionary<int, long> crowd) => string.Join(',', crowd.OrderBy(gate => gate.Key).Select(gate => $"{gate.Key}={gate.Value}"));

    private static string Bets(IEnumerable<PlacedBet> bets) => string.Join(',', bets.Select(bet => $"{bet.BetId}/{bet.PlayerId}/{bet.GateId}/{bet.Amount}"));

    private static string Line(params object[] parts) => string.Join(' ', parts.Select(part => Convert.ToString(part, CultureInfo.InvariantCulture))) + "\n";

    private static void Pinned(string pinned, StringBuilder text)
    {
        var drawn = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text.ToString())));
        Assert.True(drawn == pinned, $"pinned {pinned}, drawn {drawn}");
    }
}
