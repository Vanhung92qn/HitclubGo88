using Games.XiDach;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Platform.GameHost.Games.XiDach;
using Platform.GameHost.Games.XiDach.AutoDrawTo21;
using Platform.Infrastructure.Games.XiDach;

namespace Platform.GameHost.Tests.XiDach;

/// <summary>
/// The guests' chat and the virtual top (docs/THIET-KE-XI-HOANG-GIA.md §19.3, the owner's Q29): silent while off, only seated guests speak, the
/// host's budget holds whatever the tables, lines fit the chat box and say no win of a loss; the top's leader ends the day at 300 M–1 B.
/// </summary>
public sealed class XiDachBotChatterTests
{
    private const string Bots = XiDachAutoDrawTo21Hosting.BotsSection;

    private static readonly DateTimeOffset T0 = new(2026, 11, 7, 13, 0, 0, TimeSpan.Zero);

    private static XiDachBotOptions Options(bool enabled, bool chat, int perMinute = 20) =>
        XiDachBotOptions.FromConfiguration(
            new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    [$"{Bots}:Enabled"] = enabled ? "true" : "false",
                    [$"{Bots}:ChatEnabled"] = chat ? "true" : "false",
                    [$"{Bots}:ChatPerMinute"] = perMinute.ToString(System.Globalization.CultureInfo.InvariantCulture),
                })
                .Build(),
            Bots);

    /// <summary>A public table taking bets, its guests seated and each guest's bet shown since <paramref name="opens"/>.</summary>
    private static XiDachTableRead Table(long tableId, long roundId, DateTimeOffset opens, params long[] guests)
    {
        var betting = opens + XiDachTimings.AutoDrawTo21.Start;
        var round = new XiDachRoundRow(
            roundId, tableId, roundId, XiDachRoundStatus.Betting, 1_000, 200_000, 1_000, 20_000,
            opens, betting, betting + XiDachTimings.AutoDrawTo21.Betting, null, null, null, null, null, null, null, null, [], false, [], [], [])
        {
            GuestBets = [.. guests.Select(guest => new XiDachGuestBet(guest, 2_000, betting))],
        };
        return new XiDachTableRead(
            opens,
            new XiDachTableRow(tableId, XiDachVariants.AutoDrawTo21GameId, 1_000, 2_000, 200_000, 1_000, 20_000, 5, false, 1),
            [new XiDachSeatRow(1, opens, opens, 0)],
            round,
            guests.ToDictionary(guest => guest, guest => $"khach{guest}"))
        {
            Guests = [.. guests.Select(guest => new XiDachGuestRow(guest, opens, 10_000_000))],
        };
    }

    [Fact]
    public void Off_the_guests_say_nothing_and_a_guest_that_left_never_speaks()
    {
        var off = new XiDachBotChatter(Options(enabled: true, chat: false), XiDachVariants.AutoDrawTo21GameId, TimeProvider.System, NullLogger.Instance, new Random(1));
        off.Saw(Table(7, 1, T0, 101, 102), T0.AddSeconds(5));
        Assert.Empty(off.Due(7, T0.AddMinutes(1)));

        // Every line over a hundred rounds is a seated guest's: the one that left after the first round never speaks again.
        var on = new XiDachBotChatter(Options(enabled: true, chat: true, perMinute: 600), XiDachVariants.AutoDrawTo21GameId, TimeProvider.System, NullLogger.Instance, new Random(2));
        var speakers = new List<long>();
        for (var round = 1; round <= 100; round++)
        {
            var opens = T0.AddMinutes(round);
            on.Saw(round == 1 ? Table(7, round, opens, 101, 102) : Table(7, round, opens, 101), opens.AddSeconds(5));
            for (var second = 5; second < 50; second += 5)
            {
                var said = on.Due(7, opens.AddSeconds(second)).Select(line => line.GuestId);
                if (round > 1)
                {
                    speakers.AddRange(said);
                }
            }
        }

        Assert.NotEmpty(speakers);
        Assert.All(speakers, speaker => Assert.Equal(101, speaker));
    }

    [Fact]
    public void The_host_says_at_most_its_lines_a_minute_whatever_its_tables()
    {
        var chatter = new XiDachBotChatter(Options(enabled: true, chat: true, perMinute: 20), XiDachVariants.AutoDrawTo21GameId, TimeProvider.System, NullLogger.Instance, new Random(3));
        var lines = new List<(DateTimeOffset At, XiDachGuestLine Line)>();
        for (var minute = 0; minute < 10; minute++)
        {
            var opens = T0.AddMinutes(minute);
            for (var table = 1; table <= 10; table++)
            {
                chatter.Saw(Table(table, (minute * 100) + table, opens, table * 10, (table * 10) + 1, (table * 10) + 2), opens.AddSeconds(5));
            }

            for (var second = 0; second < 60; second += 2)
            {
                for (var table = 1; table <= 10; table++)
                {
                    lines.AddRange(chatter.Due(table, opens.AddSeconds(second)).Select(line => (opens.AddSeconds(second), line)));
                }
            }
        }

        // A burst of five at most, then twenty a minute: in any minute no more than 25.
        Assert.True(lines.Count > 20);
        foreach (var (at, _) in lines)
        {
            Assert.InRange(lines.Count(other => other.At >= at && other.At < at.AddMinutes(1)), 1, 25);
        }

        Assert.All(lines, line => Assert.InRange(line.Line.Text.Length, 1, XiDachChatComposer.MaxLength));
    }

    [Fact]
    public void A_guests_words_fit_the_chat_box_and_name_a_hand_only_as_it_did()
    {
        var random = new Random(4);
        for (var draw = 0; draw < 2_000; draw++)
        {
            Assert.InRange(XiDachChatComposer.Call(random).Length, 1, XiDachChatComposer.MaxLength);
            Assert.InRange(XiDachChatComposer.Idle(random).Length, 1, XiDachChatComposer.MaxLength);
            var won = XiDachChatComposer.Result(HandResult.Win, HandKind.Point, underage: false, random);
            var lost = XiDachChatComposer.Result(HandResult.Lose, HandKind.Point, underage: false, random);
            Assert.True(XiDachChatComposer.WonWords.Any(word => won.StartsWith(word, StringComparison.Ordinal)), won);
            Assert.True(XiDachChatComposer.LostWords.Any(word => lost.StartsWith(word, StringComparison.Ordinal)), lost);
        }

        var natural = Enumerable.Range(0, 200).Select(_ => XiDachChatComposer.Result(HandResult.Win, HandKind.Blackjack, underage: false, random)).ToList();
        Assert.Contains(natural, line => line.StartsWith("xì dách", StringComparison.Ordinal));
        var busted = Enumerable.Range(0, 200).Select(_ => XiDachChatComposer.Result(HandResult.Lose, HandKind.Busted, underage: false, random)).ToList();
        Assert.Contains(busted, line => line.StartsWith("quắc", StringComparison.Ordinal));
        Assert.DoesNotContain(busted, line => line.StartsWith("xì", StringComparison.Ordinal));
    }

    [Fact]
    public void A_guests_reaction_is_to_how_its_own_hand_did()
    {
        // Two guests a round, a hundred rounds: 101's K♥ 9♥ (19) wins and 102's K♦ 7♦ (17) loses against the dealer's K♣ 8♣ (18), each
        // checked at the dealer's two cards. The results are keyed by the guest: each reacts to its own hand, never to the other's.
        var chatter = new XiDachBotChatter(Options(enabled: true, chat: true, perMinute: 600), XiDachVariants.AutoDrawTo21GameId, TimeProvider.System, NullLogger.Instance, new Random(5));
        var said = new List<XiDachGuestLine>();
        for (var round = 1; round <= 100; round++)
        {
            var opens = T0.AddMinutes(round);
            var finishAt = opens.AddSeconds(40);
            var table = Table(7, round, opens, 101, 102);
            var settled = table.Round! with
            {
                Status = XiDachRoundStatus.Settled,
                FinishAt = finishAt,
                DealerCards = [Card.Parse("KH"), Card.Parse("8H")],
                Hands =
                [
                    new XiDachHandRow(101, [Card.Parse("KC"), Card.Parse("9C")], true, false, 2),
                    new XiDachHandRow(102, [Card.Parse("KR"), Card.Parse("7R")], true, false, 2),
                ],
            };
            chatter.Saw(table with { Round = settled }, finishAt);
            for (var second = 0; second < 20; second++)
            {
                said.AddRange(chatter.Due(7, finishAt.AddSeconds(second)));
            }
        }

        static bool Won(XiDachGuestLine line) => XiDachChatComposer.WonWords.Any(word => line.Text.StartsWith(word, StringComparison.Ordinal));
        static bool Lost(XiDachGuestLine line) => XiDachChatComposer.LostWords.Any(word => line.Text.StartsWith(word, StringComparison.Ordinal));
        Assert.Contains(said, line => line.GuestId == 101 && Won(line));
        Assert.Contains(said, line => line.GuestId == 102 && Lost(line));
        Assert.DoesNotContain(said, line => (line.GuestId == 101 && Lost(line)) || (line.GuestId == 102 && Won(line)));
    }

    [Fact]
    public void The_virtual_tops_leader_ends_the_day_at_three_hundred_million_to_a_billion_and_the_day_goes_by_its_shape()
    {
        var day = new DateOnly(2026, 11, 7);
        var names = Enumerable.Range(1, 40).Select(id => new XiDachCrowdName(id, $"dua{id:00}", T0)).ToList();
        var racers = XiDachVirtualTop.RacersOf(day, names, 20);
        Assert.InRange(racers.Count, 1, XiDachVirtualTop.Racers);

        var end = XiDachVirtualTop.Standings(day, racers, 1, 1_439);
        Assert.InRange(end[0].Net, (long)(XiDachVirtualTop.LeastLeaderTotal * 0.97), (long)(XiDachVirtualTop.MostLeaderTotal * 1.03));
        Assert.Equal(end.OrderByDescending(winner => winner.Net).Select(winner => winner.PlayerId), end.Select(winner => winner.PlayerId));
        Assert.All(end, winner => Assert.Equal(0, winner.Net % XiDachVirtualTop.Unit));
        Assert.Empty(XiDachVirtualTop.Standings(day, racers, 0, 0));

        var zone = TimeZoneInfo.FindSystemTimeZoneById("Asia/Ho_Chi_Minh");
        var start = new DateTimeOffset(2026, 11, 7, 0, 0, 0, TimeSpan.FromHours(7));
        var shares = Enumerable.Range(0, 25).Select(hour => XiDachVirtualTop.DayShare(start, start.AddDays(1), start.AddHours(hour), zone)).ToList();
        Assert.Equal(0, shares[0]);
        Assert.Equal(1, shares[24]);
        Assert.Equal(shares.Order(), shares);
    }
}
