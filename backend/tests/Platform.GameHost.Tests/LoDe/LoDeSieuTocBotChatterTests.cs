using System.Globalization;
using System.Text.RegularExpressions;
using Games.LoDe;
using Microsoft.Extensions.Configuration;
using Platform.Core.Time;
using Platform.GameHost.Games.Bots;
using Platform.GameHost.Games.LoDe;
using Platform.GameHost.Games.LoDe.SieuToc;
using Platform.Infrastructure.Games.Crowd;
using Platform.Infrastructure.Games.LoDe;
using Platform.Ledger.Tests.LoDe;

namespace Platform.GameHost.Tests.LoDe;

/// <summary>
/// The crowd's names in Lô Đề Nhanh's chat room (docs/THIET-KE-LO-DE.md §18): only the names the bot layer gives game 303 as
/// its guests at the moment talk, the room gets at most its lines a minute however many there are, and nobody talks with the
/// chat off. Ten simulated minutes of the evening, every second a tick, every stream's draws shown at their time.
/// </summary>
public sealed class LoDeSieuTocBotChatterTests
{
    private const short Game = LoDeSieuTocOptions.GameId;

    private static readonly BusinessCalendar Calendar = BusinessCalendar.FromTimeZoneId(BusinessCalendar.DefaultTimeZoneId);

    private static readonly IReadOnlyList<LoDeCrowdName> Crowd =
        [.. Enumerable.Range(0, 3_000).Select(i => new LoDeCrowdName(5_000 + i, "crowd" + i.ToString(CultureInfo.InvariantCulture), DateTimeOffset.UnixEpoch))];

    private static readonly CrowdUses Uses = CrowdUses.From(new ConfigurationBuilder()
        .AddInMemoryCollection(new Dictionary<string, string?>
        {
            [CrowdUses.ReserveKey] = "3000",
            [$"{CrowdUses.UsesKey}:{Game}:Guests:Size"] = "60",
            [$"{CrowdUses.UsesKey}:{Game}:Guests:StayMinutes"] = "15",
        })
        .Build());

    // 21:00 in Hồ Chí Minh City: the evening's peak, the room fullest.
    private static readonly DateTimeOffset Evening = new(2026, 10, 29, 14, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Only_the_names_in_the_room_talk_within_the_rooms_lines_a_minute()
    {
        var told = Run(chat: true, perMinute: 10, TimeSpan.FromMinutes(10));

        Assert.True(told.Count >= 40, $"{told.Count} lines in ten minutes");
        // The bucket: ten a minute and a burst of five, however many names there are.
        Assert.True(told.Count <= (10 * 10) + 5, $"{told.Count} lines in ten minutes");
        for (var from = Evening; from < Evening.AddMinutes(9); from = from.AddSeconds(30))
        {
            var minute = told.Count(line => line.At >= from && line.At < from.AddMinutes(1));
            Assert.True(minute <= 10 + 5, $"{minute} lines in the minute from {from:HH:mm:ss}");
        }

        // Each line's speaker is one of 303's guests at that moment, by CrowdNames — a name in one place at a time.
        var identities = Crowd.Select(name => new CrowdIdentity(name.PlayerId, name.CreatedAt)).ToList();
        var names = Crowd.ToDictionary(name => name.PlayerId, name => name.DisplayName);
        Assert.All(told, line =>
        {
            var inRoom = CrowdNames.InUse(identities, Game, CrowdUseKind.Guests, line.At, Uses, Calendar).Select(identity => names[identity.Id]);
            Assert.Contains(line.FromUser, inRoom);
        });
        Assert.All(told, line => Assert.InRange(line.Text.Length, 1, LoDeChatComposer.MaxLength));
    }

    [Fact]
    public void Nobody_talks_with_the_chat_off_or_with_no_line_a_minute()
    {
        Assert.Empty(Run(chat: false, perMinute: 10, TimeSpan.FromMinutes(5)));
        Assert.Empty(Run(chat: true, perMinute: 0, TimeSpan.FromMinutes(5)));
    }

    [Fact]
    public void A_shown_draw_is_read_by_the_room_its_numbers_the_sheets()
    {
        var told = Run(chat: true, perMinute: 60, TimeSpan.FromMinutes(10));
        var sheet = LoDeWorld.North28Oct2026;
        var special = sheet.Special;

        // The readings only a result line makes, each with what the sheet the draws were shown with says.
        (string Pattern, string Expected)[] readings =
        [
            (@"đề về (\d{2})", special[^2..]),
            (@"đb về (\d{2})", special[^2..]),
            (@"đặc biệt (\d{5})", special),
            (@"giải nhất (\d{5})", sheet.NumbersOf(Prize.First)[0]),
            (@"đầu (\d) đuôi (\d)", $"{special[^2]}{special[^1]}"),
        ];
        var read = 0;
        foreach (var (_, _, text) in told)
        {
            foreach (var (pattern, expected) in readings)
            {
                if (Regex.Match(text.ToLowerInvariant(), pattern) is { Success: true } match)
                {
                    Assert.Equal(expected, string.Concat(match.Groups.Values.Skip(1).Select(group => group.Value)));
                    read++;
                }
            }
        }

        Assert.True(read > 0, "no line read a sheet in ten minutes");
    }

    // The chatter over `length` from the evening's peak: a tick every second, each stream's draw shown at its close + the
    // reveal with the 28 October sheet, every line told recorded with its time.
    private static List<(DateTimeOffset At, string FromUser, string Text)> Run(bool chat, int perMinute, TimeSpan length)
    {
        var options = LoDeSieuTocBotOptions.FromConfiguration(new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                [LoDeSieuTocBotOptions.ChatEnabledKey] = chat ? "true" : "false",
                [LoDeSieuTocBotOptions.ChatPerMinuteKey] = perMinute.ToString(CultureInfo.InvariantCulture),
            })
            .Build());
        var game = LoDeSieuTocOptions.Production;
        var told = new List<(DateTimeOffset At, string FromUser, string Text)>();
        var now = Evening;
        var chatter = new LoDeSieuTocBotChatter((fromUser, text) => told.Add((now, fromUser, text)), options, game, Calendar, Uses, new Random(303));
        chatter.Know(Crowd);
        for (; now < Evening + length; now = now.AddSeconds(1))
        {
            foreach (var stream in game.Streams)
            {
                var shown = stream.Schedule.Previous(Calendar, stream.Schedule.OpenAt(Calendar, now));
                if (shown.ClosesAt + game.Reveal == now)
                {
                    chatter.Revealed(stream, shown.Key, LoDeWorld.North28Oct2026, now);
                }
            }

            chatter.Tick(now);
        }

        return told;
    }
}
