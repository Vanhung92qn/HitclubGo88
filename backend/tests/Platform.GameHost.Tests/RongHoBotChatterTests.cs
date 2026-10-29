using System.Globalization;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Platform.GameHost.Games.RongHo;
using Platform.Infrastructure.Games.RongHo;

namespace Platform.GameHost.Tests;

/// <summary>
/// The pace of the guests' chat at Rồng Hổ's virtual table (<see cref="RongHoBotChatter"/>), lively as Xóc Đĩa's and Sicbo's (the
/// owner, 2026-10-29: "sôi như Xóc Đĩa/Baccarat"), driven as its narrator drives it — a tick every 250 ms, a telling of the bets
/// every 400 ms of the betting (901), the payment once the round is paid (908), a round every 32 s — on a fake clock, with a
/// seeded random source. What the table was told is what the ticks returned.
/// </summary>
public sealed class RongHoBotChatterTests
{
    private static readonly TimeSpan TickEvery = TimeSpan.FromMilliseconds(250);
    private static readonly TimeSpan RoundLength = TimeSpan.FromSeconds(32);
    private static readonly TimeSpan BetsFrom = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan BetsUntil = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan BetsEvery = TimeSpan.FromMilliseconds(400);
    private static readonly TimeSpan PaidAt = TimeSpan.FromSeconds(29);

    /// <summary>22:00 in Vietnam.</summary>
    private static readonly DateTimeOffset Evening = new(2026, 10, 29, 15, 0, 0, TimeSpan.Zero);

    /// <summary>
    /// A table as production seats it — some forty guests, eighteen of them betting a round and winning or losing — is heard
    /// within seconds of a player coming, and every minute after: the owner's "vào bàn là thấy chat ngay".
    /// </summary>
    [Fact]
    public void A_watched_table_is_heard_within_seconds_and_every_minute_after()
    {
        var table = new Table(guests: 40);
        Assert.Equal(RongHoBotOptions.DefaultChatPerMinute, table.Options.ChatPerMinute);
        var bettors = table.Guests.Take(18).ToList();
        for (var gn = 1; gn <= 20; gn++)
        {
            table.Round(gn, bettors);
        }

        Assert.Contains(table.Told, line => line.At - Evening < TimeSpan.FromSeconds(10));
        var minutes = (int)(20 * RoundLength / TimeSpan.FromMinutes(1));
        for (var minute = 0; minute < minutes; minute++)
        {
            var from = Evening.AddMinutes(minute);
            Assert.True(table.Told.Count(line => line.At >= from && line.At < from.AddMinutes(1)) >= 3, $"minute {minute} heard fewer than three lines");
        }
    }

    /// <summary>However many guests want to speak, no minute hears more than the table's lines a minute and its burst.</summary>
    [Fact]
    public void However_many_guests_want_to_speak_no_minute_hears_more_than_its_lines_and_the_burst()
    {
        var table = new Table(guests: 3_000);
        for (var gn = 1; gn <= 20; gn++)
        {
            table.Round(gn, table.Guests);
        }

        var perMinute = table.Options.ChatPerMinute;
        foreach (var line in table.Told)
        {
            var inTheMinute = table.Told.Count(other => other.At >= line.At && other.At < line.At.AddMinutes(1));
            Assert.True(inTheMinute <= perMinute + RongHoBotChatter.MaxBurst, $"{inTheMinute} lines in the minute from {line.At:HH:mm:ss}");
        }

        // And the budget was all said: far more was asked for.
        var minutes = 20 * RoundLength / TimeSpan.FromMinutes(1);
        Assert.InRange(table.Told.Count, (int)(minutes * perMinute), (int)(minutes * perMinute) + RongHoBotChatter.MaxBurst);
    }

    /// <summary>The ceiling is set in minutes now (<c>RongHo:Bots:ChatPerMinute</c>); 0 silences the table.</summary>
    [Fact]
    public void A_ceiling_of_zero_lines_a_minute_silences_the_table()
    {
        var table = new Table(guests: 40, perMinute: 0);
        for (var gn = 1; gn <= 3; gn++)
        {
            table.Round(gn, table.Guests);
        }

        Assert.Empty(table.Told);
    }

    private sealed record Said(DateTimeOffset At, long PlayerId, string Text);

    /// <summary>One host's Rồng Hổ table: its guests (guest N is "guestN"), every one at the table and watched, the chatter.</summary>
    private sealed class Table
    {
        public Table(int guests, int? perMinute = null)
        {
            Options = RongHoBotOptions.FromConfiguration(new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    [RongHoBotOptions.EnabledKey] = "true",
                    [RongHoBotOptions.ChatEnabledKey] = "true",
                    [RongHoBotOptions.ChatPerMinuteKey] = perMinute?.ToString(CultureInfo.InvariantCulture),
                })
                .Build());
            Clock = new FakeTimeProvider(Evening);
            Guests = [.. Enumerable.Range(1, guests).Select(id => new RongHoBot(id, $"guest{id}"))];
            Chatter = new RongHoBotChatter(Options, RongHoChatVoice.Production, Clock, NullLogger.Instance, new Random(7));
        }

        public RongHoBotOptions Options { get; }

        public FakeTimeProvider Clock { get; }

        public IReadOnlyList<RongHoBot> Guests { get; }

        public RongHoBotChatter Chatter { get; }

        public List<Said> Told { get; } = [];

        /// <summary>
        /// One round as the narrator tells it: <paramref name="bettors"/> bet Rồng or Hổ by their id at each 901, and win or lose
        /// a thousand by it at the 908.
        /// </summary>
        public void Round(long gn, IReadOnlyList<RongHoBot> bettors)
        {
            var bets = bettors.Select(guest => new RongHoGuestBets(guest.PlayerId, new Dictionary<int, long> { [1 + (int)(guest.PlayerId % 2)] = 10_000 })).ToList();
            var results = bettors.Select(guest => new RongHoGuestResult(guest.PlayerId, guest.PlayerId % 3 == 0 ? -1_000 : 1_000)).ToList();
            var lastBets = TimeSpan.MinValue;
            for (var at = TimeSpan.Zero; at < RoundLength; at += TickEvery)
            {
                if (at >= BetsFrom && at <= BetsUntil && (lastBets == TimeSpan.MinValue || at - lastBets >= BetsEvery))
                {
                    Chatter.Betting(gn, bets);
                    lastBets = at;
                }

                if (at == PaidAt)
                {
                    Chatter.Paid(gn, results);
                }

                foreach (var line in Chatter.Tick(gn, Guests, anyViewer: true))
                {
                    Told.Add(new Said(Clock.GetUtcNow(), line.PlayerId, line.Text));
                }

                Clock.Advance(TickEvery);
            }
        }
    }
}
