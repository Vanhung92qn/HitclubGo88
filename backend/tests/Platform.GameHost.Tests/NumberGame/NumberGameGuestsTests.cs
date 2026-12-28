using System.Globalization;
using Games.NumberGame;
using Platform.GameHost.Games.Bots;
using Platform.GameHost.Games.NumberGame;
using Platform.Infrastructure.Games.Crowd;
using Platform.Infrastructure.Games.NumberGame;

namespace Platform.GameHost.Tests.NumberGame;

/// <summary>
/// Number Game 609's guests (docs/cong/go88/HOP-DONG-NUMBER-GAME.md §6, §8): every ticket they are shown placing is one the client
/// itself could have written — a gate off its own bet popups, never a ball the round has drawn, a round thousand of coins, inside the
/// window it is for and no more than the board holds —, and every line they say fits the room's box and names what came out.
/// </summary>
public sealed class NumberGameGuestsTests
{
    private static readonly DateTimeOffset Start = new(2026, 12, 27, 13, 0, 0, TimeSpan.Zero);

    // The labels the three bet popups write for a gate that is not a single ball (PDN:521-756, PDS:462-696, PDM:287-413).
    private static readonly HashSet<string> Words =
        ["Tài", "Xỉu", "Chẵn", "Lẻ", "Blue", "Red", "High", "Low", "Banh thứ 2", "Banh thứ 3"];

    // How many balls a range of the popups covers (PDN:521-756 "1~5"…, PDS:462-696, PDM:287-413).
    private static readonly int[] BlockWidths = [5, 15, 25, 20, 10];

    [Fact]
    public void A_ticket_is_one_the_client_could_have_written()
    {
        var bets = new NumberGameGuestBets(new Random(609));
        var guests = Guests(40);
        var seen = 0;
        var colours = 0;
        var warriors = 0;
        foreach (var table in NumberGameTable.All)
        {
            for (var round = 0; round < 60; round++)
            {
                for (short segment = 1; segment <= NumberGameGame.Segments; segment++)
                {
                    var opens = Start.AddMinutes(round).AddSeconds(segment * 30);
                    var drawn = Drawn(table, segment, round);
                    var state = Round(table, (round * 10) + segment, segment, opens, drawn);
                    var window = state.Open!;
                    // The window is looked at as the host does: when it opens, and every second until it closes.
                    for (var at = opens; at <= window.ClosesAt; at = at.AddSeconds(1))
                    {
                        foreach (var bet in bets.Look([state], guests, betPercent: 100, at))
                        {
                            seen++;
                            Assert.Equal(table.TableId, bet.TableId);
                            Assert.InRange(bet.At, opens, window.ClosesAt - NumberGameGuestBets.EndsBefore);
                            Assert.True(bet.At <= at, $"{bet.At} told at {at}");
                            Assert.Equal(0, bet.Amount % 1_000);
                            Assert.InRange(bet.Amount, 10_000, 1_000_000);
                            Assert.Contains(guests, guest => guest.PlayerId == bet.Guest.PlayerId);
                            if (int.TryParse(bet.Label, NumberStyles.None, CultureInfo.InvariantCulture, out var ball))
                            {
                                Assert.InRange(ball, 1, table.Board.Balls);
                                Assert.DoesNotContain(ball, drawn);
                            }
                            else if (!Words.Contains(bet.Label))
                            {
                                // The only labels left are the popups' ranges, and they are blocks of the board.
                                var parts = bet.Label.Split('~');
                                Assert.Equal(2, parts.Length);
                                var first = int.Parse(parts[0], CultureInfo.InvariantCulture);
                                var last = int.Parse(parts[1], CultureInfo.InvariantCulture);
                                Assert.InRange(first, 1, table.Board.Balls);
                                Assert.InRange(last, first, table.Board.Balls);
                                Assert.Contains(last - first + 1, BlockWidths);
                            }

                            if (bet.Label is "Blue" or "Red")
                            {
                                colours++;
                                Assert.Equal(NumberGameVariant.Supper, table.Variant);
                            }

                            if (bet.Label.StartsWith("Banh thứ", StringComparison.Ordinal))
                            {
                                warriors++;
                                Assert.Equal(1, segment);
                            }

                            if (bet.Label is "High" or "Low")
                            {
                                Assert.NotEqual(NumberGameVariant.Mini, table.Variant);
                                Assert.True(segment > 1, "High/Low is the gate of the second and third windows");
                            }
                        }
                    }
                }
            }
        }

        Assert.True(seen > 2_000, $"{seen} tickets");
        Assert.True(colours > 0 && warriors > 0, $"{colours} colours, {warriors} warriors");
    }

    [Fact]
    public void A_window_shows_no_more_tickets_than_the_board_holds()
    {
        var bets = new NumberGameGuestBets(new Random(1));
        var guests = Guests(200);
        var table = NumberGameTable.All[0];
        for (var round = 0; round < 40; round++)
        {
            var opens = Start.AddMinutes(round);
            var state = Round(table, round + 1, segment: 1, opens, []);
            var window = state.Open!;
            var told = 0;
            for (var at = opens; at <= window.ClosesAt.AddSeconds(2); at = at.AddSeconds(1))
            {
                told += bets.Look([state], guests, betPercent: 100, at).Count;
            }

            Assert.InRange(told, 1, NumberGameGuestBets.MostAWindow);
        }
    }

    [Fact]
    public void Nothing_is_told_without_guests_or_without_a_window()
    {
        var bets = new NumberGameGuestBets(new Random(2));
        var table = NumberGameTable.All[0];
        var state = Round(table, 1, segment: 1, Start, []);
        Assert.Empty(bets.Look([state], [], betPercent: 100, Start.AddSeconds(5)));
        Assert.Empty(bets.Look([null], Guests(10), betPercent: 100, Start.AddSeconds(5)));
        Assert.Empty(bets.Look([state], Guests(10), betPercent: 0, Start.AddSeconds(5)));
    }

    [Fact]
    public void A_line_fits_the_rooms_box_and_says_what_came_out()
    {
        var talk = new NumberGameGuestTalk(new Random(609));
        var guests = Guests(30);
        var table = NumberGameTable.All[0];
        var said = 0;
        var at = Start;
        for (var round = 0; round < 400; round++)
        {
            for (short segment = 1; segment <= NumberGameGame.Segments; segment++)
            {
                var state = Round(table, (round * 10) + segment, segment, at, Drawn(table, segment, round));
                for (var tick = 0; tick < 20; tick++)
                {
                    at = at.AddSeconds(1);
                    foreach (var (guest, line) in talk.Look([state], guests, perMinute: 6, at))
                    {
                        said++;
                        Assert.InRange(line.Length, 1, 40);
                        Assert.DoesNotContain('{', line);
                        Assert.DoesNotContain('}', line);
                        Assert.Contains(guests, one => one.PlayerId == guest.PlayerId);
                    }
                }
            }
        }

        Assert.True(said > 200, $"{said} lines");
    }

    /// <summary>
    /// The guests type as people do (the owner, 2026-12-26; the chat was found empty, then would have been ten sentences in one voice): a
    /// line of every topic is filled whole, fits the page's box, and comes in many wordings and more than one hand; what it names is what it
    /// was given.
    /// </summary>
    [Fact]
    public void The_guests_say_a_thing_in_many_words_and_each_in_a_hand_of_its_own()
    {
        var random = new Random(609);
        var told = new NumberGameGuestTold("mini 2", "tài", Ball: 33, Over: true, Odd: true);
        foreach (var topic in Enum.GetValues<NumberGameGuestTopic>())
        {
            var lines = Enumerable.Range(1, 600).Select(guest => NumberGameGuestLines.Say(topic, told, guest, random)).ToList();
            Assert.All(lines, line => Assert.InRange(Assert.IsType<string>(line).Length, 1, NumberGameGuestLines.MostLength));
            Assert.DoesNotContain(lines, line => line!.IndexOfAny(['{', '}', '(', '|']) >= 0 && !line.Contains(":(", StringComparison.Ordinal) && !line.Contains("=(", StringComparison.Ordinal));
            Assert.InRange(lines.Select(line => ChatHand.KeyOf(line!)).Distinct().Count(), 150, 600);
            // Some with Vietnamese marks, some without.
            Assert.InRange(lines.Count(line => line!.All(char.IsAscii)), 100, 500);
        }

        var balls = Enumerable.Range(1, 600).Select(guest => NumberGameGuestLines.Say(NumberGameGuestTopic.Ball, told, guest, random)!).ToList();
        Assert.All(balls, line => Assert.Matches("(?i)33|t[àa]i", line));
        Assert.InRange(balls.Count(line => line.Contains("mini 2", StringComparison.OrdinalIgnoreCase)), 250, 600);
        var single = Enumerable.Range(1, 200).Select(guest => NumberGameGuestLines.Say(NumberGameGuestTopic.Call, told with { Gate = "23" }, guest, random)!).ToList();
        Assert.All(single, line => Assert.Contains("23", line, StringComparison.Ordinal));
    }

    /// <summary>
    /// Six tables bring ten balls out a minute: read out one by one they would fill the room. Its plays and idle words are still heard.
    /// </summary>
    [Fact]
    public void Six_tables_balls_do_not_drown_the_rest_of_the_talk()
    {
        var talk = new NumberGameGuestTalk(new Random(12));
        var guests = Guests(120);
        var said = new List<string>();
        for (var second = 0; second < 3_600; second++)
        {
            var at = Start.AddSeconds(second);
            var tables = NumberGameTable.All.Select(table =>
            {
                var cycle = (int)table.Schedule.Cycle.TotalSeconds;
                var into = second % cycle;
                var length = (int)table.Schedule.Segment.TotalSeconds;
                var segment = (short)Math.Min(NumberGameGame.Segments, (into / length) + 1);
                var opens = at.AddSeconds(-into + ((segment - 1) * length));
                return (NumberGameRoundState?)Round(table, (second / cycle) + 1, segment, opens, Drawn(table, segment, second / cycle));
            }).ToList();
            said.AddRange(talk.Look(tables, guests, perMinute: 10, at).Select(line => ChatHand.KeyOf(line.Line)));
        }

        // Near the ten a minute it is given, and of the balls — by their numbers — not much more than half.
        Assert.InRange(said.Count, 300, 610);
        Assert.InRange(said.Count(line => line.Any(char.IsAsciiDigit)) / (double)said.Count, 0.15, 0.65);
    }

    [Fact]
    public void The_room_says_no_line_twice_and_keeps_within_its_lines_a_minute()
    {
        var talk = new NumberGameGuestTalk(new Random(901));
        var guests = Guests(30);
        var table = NumberGameTable.All[0];
        var said = new List<(DateTimeOffset At, string Line)>();
        var at = Start;
        for (var round = 0; round < 200; round++)
        {
            var state = Round(table, round + 1, segment: 1, at, []);
            for (var tick = 0; tick < 35; tick++)
            {
                at = at.AddSeconds(1);
                said.AddRange(talk.Look([state], guests, perMinute: 6, at).Select(line => (at, line.Line)));
            }
        }

        Assert.True(said.Count > 100, $"{said.Count} lines");
        foreach (var (moment, line) in said)
        {
            Assert.DoesNotContain(said, other => other.Line == line && other.At != moment
                && other.At > moment - NumberGameGuestTalk.Remembered && other.At < moment);
        }

        // Six a minute, measured over every minute of the run: a burst of a look is allowed, a room that shouts is not.
        for (var minute = Start; minute < at; minute = minute.AddMinutes(1))
        {
            var inMinute = said.Count(line => line.At >= minute && line.At < minute.AddMinutes(1));
            Assert.InRange(inMinute, 0, 12);
        }
    }

    private static IReadOnlyList<CrowdName> Guests(int many) =>
        [.. Enumerable.Range(1, many).Select(i => new CrowdName(1_000 + i, $"guest{i:000}", Start.AddDays(-i)))];

    private static int[] Drawn(NumberGameTable table, short segment, int round) =>
        [.. Enumerable.Range(0, segment - 1).Select(i => (((round * 7) + (i * 13)) % (table.Board.Balls - 1)) + 1).Distinct()];

    private static NumberGameRoundState Round(NumberGameTable table, long roundId, short segment, DateTimeOffset opens, int[] drawn)
    {
        var window = table.Schedule.Segment;
        var segments = new List<NumberGameSegmentRecord>();
        for (short one = 1; one <= NumberGameGame.Segments; one++)
        {
            var opensAt = opens.Add(window * (one - segment));
            var status = one < segment ? NumberGameSegmentStatus.Settled
                : one == segment ? NumberGameSegmentStatus.Open
                : NumberGameSegmentStatus.Pending;
            short? ball = one < segment && one - 1 < drawn.Length ? (short)drawn[one - 1] : null;
            segments.Add(new NumberGameSegmentRecord(
                (roundId * 10) + one, roundId, table.TableId, one, status, opensAt, opensAt + window, ball, Steered: false,
                ClosedAt: ball is null ? null : opensAt + window, SettledAt: ball is null ? null : opensAt + window));
        }

        var round = new NumberGameRoundRecord(
            roundId, table.TableId, roundId, NumberGameRoundStatus.Running, opens.Add(window * (1 - segment)),
            (short)window.TotalSeconds, opens.Add(window * (NumberGameGame.Segments - segment + 1)), SettledAt: null, VoidedAt: null);
        return new NumberGameRoundState(round, segments);
    }
}
