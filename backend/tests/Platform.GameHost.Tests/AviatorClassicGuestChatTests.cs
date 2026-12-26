using Games.Aviator;
using Platform.GameHost.Games.Aviator.Classic;
using Platform.GameHost.Games.Bots;
using Platform.Infrastructure.Games.Aviator;

namespace Platform.GameHost.Tests;

/// <summary>
/// What the guests of Classic's virtual table say (docs/cong/go88/HOP-DONG-AVIATOR.md §5.8): lines the client shows, of what the players have
/// been told alone, no line twice within ten minutes, no guest twice within forty seconds, and no more a minute than the settings allow.
/// </summary>
public sealed class AviatorClassicGuestChatTests
{
    private static readonly DateTimeOffset Start = new(2026, 12, 26, 13, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Every_line_is_whole_fits_the_clients_box_and_has_too_few_digits_to_be_hidden()
    {
        var random = new Random(2506);
        var none = 0;
        for (var i = 0; i < 20_000; i++)
        {
            var talk = (AviatorClassicTalk)(i % Enum.GetValues<AviatorClassicTalk>().Length);
            var told = new AviatorClassicTold(random.Next(1, 5_001) * 1_000L, random.Next(100, 100_000), random.NextInt64(1_000, 500_000_000));
            var line = AviatorClassicChatLines.Say(talk, told, i, jackpot: true, lateNight: true, random);
            if (line is null)
            {
                none++;
                continue;
            }

            Assert.InRange(line.Length, 1, AviatorClassicChatLines.MostLength);
            Assert.DoesNotContain(line, letter => letter is '{' or '}' or '|');
            Assert.Equal(line.Trim(), line);
            // CheckContentChatInvalid.ts: seven of them hide the line, and its writer for ten minutes.
            Assert.InRange(line.Count(char.IsAsciiDigit), 0, 6);
        }

        Assert.InRange(none, 0, 20);
    }

    [Fact]
    public void The_guests_talk_of_what_was_told_at_the_rate_given_and_repeat_neither_a_line_nor_themselves()
    {
        const double PerMinute = 15;
        var guests = Enumerable.Range(1, 120).Select(id => new AviatorClassicGuest(id, $"guest{id}")).ToList();
        var talk = new AviatorClassicGuestTalk(new Random(7));
        var said = new List<(DateTimeOffset At, long PlayerId, string Bare)>();
        for (var tick = 0; tick < 40 * 60 * 2; tick++)
        {
            var now = Start.AddMilliseconds(500 * tick);
            // Rounds of 32 s: 9 s on the ground, a flight to ×3.00 (18.3 s), then its end.
            var (gn, ms) = Math.DivRem(500L * tick, 32_000);
            var flown = ms - 9_000;
            var settled = flown >= 18_000;
            var bets = guests.Select(guest => Bet(guest, gn, ms, settled)).OfType<AviatorBetRow>().ToList();
            var round = new AviatorRoundView(
                gn + 1, gn + 1, settled ? AviatorRoundStatus.Settled : flown >= 0 ? AviatorRoundStatus.Closed : AviatorRoundStatus.Open,
                now.AddMilliseconds(-ms), now.AddMilliseconds(8_000 - ms), now.AddMilliseconds(9_000 - ms), 1_000, 3_000, 0,
                flown >= 0 ? now.AddMilliseconds(-flown) : null, settled ? 18_000 : null, settled ? 300 : null, settled ? now : null, null, now);
            var seen = new AviatorClassicSeen(round, flown >= 0 && !settled ? 100 + (int)(flown / 90) : null, bets, []);
            foreach (var (playerId, line) in talk.Look(new AviatorClassicRoom(seen, guests, _ => 200, true, false), PerMinute, now))
            {
                var bare = ChatHand.KeyOf(line);
                Assert.DoesNotContain(said, before => before.Bare == bare && now - before.At < AviatorClassicChatMemory.Kept);
                Assert.DoesNotContain(said, before => before.PlayerId == playerId && now - before.At < AviatorClassicGuestTalk.GuestRests - TimeSpan.FromSeconds(5));
                said.Add((now, playerId, bare));
            }
        }

        // Forty minutes: a room that talks, and no more than it is given (the first burst besides).
        Assert.InRange(said.Count, 40 * 8, (40 * PerMinute) + 5);
    }

    [Fact]
    public void A_bet_that_is_nobodys_guest_and_a_flight_that_ended_are_not_talked_of()
    {
        var talk = new AviatorClassicGuestTalk(new Random(1));
        AviatorClassicGuest[] nobody = [];
        for (var tick = 0; tick < 400; tick++)
        {
            var now = Start.AddMilliseconds(500 * tick);
            // A player's own bet (its id above zero), lost.
            AviatorBetRow[] bets = [new AviatorBetRow(5, 77, "player", 1, 1_000_000, AviatorBetStatus.Lost, null, null, Auto: false)];
            var round = new AviatorRoundView(
                tick + 1, tick + 1, AviatorRoundStatus.Settled, now, now, now, 1_000, 3_000, 0, now, 0, 100, now, null, now);
            Assert.Empty(talk.Look(new AviatorClassicRoom(new AviatorClassicSeen(round, null, bets, []), nobody, _ => null, true, false), 60, now));
        }
    }

    [Theory]
    [InlineData(137, 140)]
    [InlineData(200, 200)]
    [InlineData(210, 250)]
    [InlineData(1_180, 1_200)]
    [InlineData(25_050, 26_000)]
    public void A_target_is_said_as_a_round_number(int target, int said) => Assert.Equal(said, AviatorClassicGuestTalk.Aim(target));

    private static AviatorBetRow? Bet(AviatorClassicGuest guest, long gn, long ms, bool settled)
    {
        // Down within the first seven seconds; half of them leave during the flight, the others lose at its end.
        var random = new Random((int)((gn * 1_000) + guest.PlayerId));
        if (random.Next(2) == 0 || ms < random.Next(7_000))
        {
            return null;
        }

        var target = random.Next(105, 500);
        var left = ms >= 9_000 && target < Math.Min(300, 100 + ((ms - 9_000) / 90));
        return new AviatorBetRow(
            -guest.PlayerId, guest.PlayerId, guest.DisplayName, 1, 100_000,
            left ? AviatorBetStatus.CashedOut : settled ? AviatorBetStatus.Lost : AviatorBetStatus.Open,
            left ? target : null, left ? 1_000L * target : null, Auto: false);
    }
}
