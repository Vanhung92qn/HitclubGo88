using System.Text.RegularExpressions;
using Games.LoDe;
using Platform.GameHost.Games.Bots;
using Platform.GameHost.Games.LoDe;
using Platform.GameHost.Games.LoDe.Md5;
using Platform.Infrastructure.Games.LoDe;
using Platform.Infrastructure.Games.LoDe.Md5;

namespace Platform.GameHost.Tests.LoDe;

/// <summary>
/// What Siêu Tốc MD5's guests say (docs/cong/go88/HOP-DONG-LO-DE.md §9): every line the page shows — its box's length, never the digits it
/// takes for a telephone number —, every number of a line about a sheet on that sheet, and a room that talks within its lines a minute and
/// repeats none.
/// </summary>
public sealed class LoDeMd5GuestTalkTests
{
    private static readonly DateTimeOffset Start = new(2026, 12, 27, 13, 0, 0, TimeSpan.Zero);

    [Fact]
    public void A_line_fits_the_page_and_the_numbers_it_reads_are_the_sheets()
    {
        var random = new Random(2303);
        var said = 0;
        for (var i = 0; i < 6_000; i++)
        {
            var sheet = Sheet(random);
            var call = LoDeChatComposer.DrawCall(random);
            var outcome = LoDeChatComposer.OutcomeOf(call, sheet);
            var tag = (i % 3) switch { 0 => "3p", _ => "" };
            foreach (var topic in new[] { LoDeMd5Topic.Call, outcome.Won ? LoDeMd5Topic.Won : LoDeMd5Topic.Lost, LoDeMd5Topic.Sheet, LoDeMd5Topic.Idle })
            {
                if (LoDeMd5GuestLines.Say(topic, new LoDeMd5Told(call, outcome, sheet), tag, i, lateNight: i % 2 == 0, random) is not { } line)
                {
                    // Four digits of a play, and the stream's: no room for them.
                    Assert.True(tag.Length > 0 && topic != LoDeMd5Topic.Idle, topic.ToString());
                    continue;
                }

                said++;
                Assert.InRange(line.Length, 1, 40);
                Assert.True(line.Count(char.IsAsciiDigit) <= 4, line);
                Assert.DoesNotMatch(@"[{}|]", line);
                if (topic is LoDeMd5Topic.Sheet or LoDeMd5Topic.Lost)
                {
                    // Whatever it names, but the guest's own play, came out.
                    Assert.All(
                        Regex.Matches(line, @"\b\d\d\b").Select(match => match.Value).Where(number => topic == LoDeMd5Topic.Sheet || !call.Numbers.Contains(number)),
                        number => Assert.True(sheet.Numbers.Any(drawn => drawn.EndsWith(number, StringComparison.Ordinal)), $"{line}: {number} did not come out"));
                }
            }
        }

        Assert.True(said > 20_000, $"{said} lines");
    }

    [Fact]
    public void The_room_talks_within_its_lines_a_minute_and_repeats_none()
    {
        var random = new Random(845);
        var talk = new LoDeMd5GuestTalk(random);
        IReadOnlyList<LoDeCrowdName> guests = [.. Enumerable.Range(1, 60).Select(id => new LoDeCrowdName(id, $"khach{id}", Start.AddDays(-9)))];
        var draws = new Dictionary<string, List<LoDeMd5Draw>> { ["1"] = [], ["3"] = [], ["5"] = [] };
        var said = new List<(DateTimeOffset At, long Guest, string Line)>();
        for (var second = 0; second < 40 * 60; second++)
        {
            var now = Start.AddSeconds(second);
            var streams = new List<LoDeMd5StreamView>();
            foreach (var (stream, settled) in draws)
            {
                var period = TimeSpan.FromMinutes(Minutes(stream));
                var opened = Start + (period * (int)((now - Start) / period));
                var id = (opened - Start).Ticks / TimeSpan.TicksPerMinute * 10 + Minutes(stream);
                if (now == opened && second > 0)
                {
                    settled.Insert(0, new LoDeMd5Draw(Draw(id - (Minutes(stream) * 10), stream, opened, Sheet(random)), "key", "md5"));
                }

                streams.Add(new LoDeMd5StreamView(stream, new LoDeMd5Draw(Draw(id, stream, opened + period, sheet: null), null, "md5"), [.. settled.Take(5)]));
            }

            foreach (var (guest, line) in talk.Look(new LoDeMd5Board(now, streams), now, guests, perMinute: 5, lateNight: false))
            {
                said.Add((now, guest.PlayerId, line));
            }
        }

        Assert.InRange(said.Count, 40 * 3, (40 * 5) + 5);
        Assert.All(
            said.GroupBy(line => ChatHand.KeyOf(line.Line)),
            same => Assert.All(same.Zip(same.Skip(1)), pair => Assert.True(pair.Second.At - pair.First.At >= LoDeMd5GuestTalk.Remembered, pair.Second.Line)));

        // Nobody on sale, nothing new shown: silence.
        IReadOnlyList<LoDeMd5StreamView> closed = [.. draws.Select(stream => new LoDeMd5StreamView(stream.Key, null, [.. stream.Value.Take(5)]))];
        var late = Start.AddHours(1);
        Assert.Empty(Enumerable.Range(0, 600).SelectMany(second => talk.Look(new LoDeMd5Board(late, closed), late.AddSeconds(second), guests, 5, false)));
    }

    // "1", "3", "5": the stream's name is its minutes.
    private static int Minutes(string stream) => stream[0] - '0';

    private static LoDeDrawRecord Draw(long id, string stream, DateTimeOffset closesAt, PrizeSheet? sheet) => new(
        id, 2303, stream, $"k{id}", new DateOnly(2026, 12, 27), Region.North, sheet is null ? LoDeDrawStatus.Open : LoDeDrawStatus.Settled,
        closesAt.AddMinutes(-Minutes(stream)), closesAt, closesAt, null, null, null, sheet, null, null);

    private static PrizeSheet Sheet(Random random) => new(
        SheetLayout.North,
        [.. SheetLayout.North.Tiers.SelectMany(tier => Enumerable.Range(0, tier.Count).Select(_ => string.Concat(Enumerable.Range(0, tier.Digits).Select(_ => random.Next(10)))))]);
}
