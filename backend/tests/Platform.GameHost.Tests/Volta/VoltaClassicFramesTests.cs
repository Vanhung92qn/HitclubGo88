using System.Text.Json;
using Games.Volta;
using Platform.GameHost.Games.Volta;
using Platform.GameHost.Games.Volta.Classic;
using Platform.Infrastructure.Games.Live.Money;
using Platform.Infrastructure.Games.Volta;

namespace Platform.GameHost.Tests.Volta;

/// <summary>
/// The 313 page's match socket frames (docs/HOP-DONG-VOLTA.md §4) read back the way the page reads them (r006/VoltaSocket.ts:63-150): the
/// envelope, the league 2008, every field the page takes by its exact key and type, the winner and finish only with a result, never field
/// "31"; and which match is shown, with its start as shown so the page's own lock falls on our close.
/// </summary>
public sealed class VoltaClassicFramesTests
{
    private static readonly DateTimeOffset Start = new(2026, 11, 18, 3, 12, 45, TimeSpan.Zero);

    private static VoltaMatchRow Row(long eventId, DateTimeOffset start, DateTimeOffset? finish = null) =>
        new(313, eventId, "Portugal", "England", start, finish, "https://logo.example/h.png", "https://logo.example/a.png",
            null, "6ad3c6baccc2cd9c4bdf6206cd7c918c", null, null, start.AddSeconds(-35));

    private static LiveBetRoundRecord OurRound(long session) =>
        new(91, 313, session, LiveBetRoundStatus.Open, Start.AddSeconds(-34), Start.AddSeconds(-3), Start, null, null, null, null, null);

    private static LiveTableRead Table(LiveBetRoundRecord? round, LiveDealerRound? dealer = null) =>
        new(313, dealer, round, new Dictionary<short, long> { [1] = 70_000, [2] = 20_000 }, 3, new Dictionary<short, int> { [1] = 2, [2] = 1 });

    [Fact]
    public void A_match_before_its_start_is_the_one_league_with_every_field_the_page_reads()
    {
        var shown = VoltaMatches.Current([Row(406258, Start)], Table(OurRound(406258)), [], VoltaSideTotals.None, TimeSpan.FromSeconds(2))!;

        using var frame = JsonDocument.Parse(VoltaClassicFrames.Current(shown, Start.AddSeconds(-20)));
        Assert.Equal("current", frame.RootElement.GetProperty("t").GetString());
        // "d" is a STRING holding the leagues (r006/VoltaSocket.ts:70-75: a list is JSON.parse'd and thrown away).
        using var leagues = JsonDocument.Parse(frame.RootElement.GetProperty("d").GetString()!);
        var league = Assert.Single(leagues.RootElement.EnumerateArray());
        Assert.Equal(2008, league.GetProperty("0").GetInt32());
        Assert.Equal("Volta League", league.GetProperty("1").GetString());
        var match = Assert.Single(league.GetProperty("2").EnumerateArray());

        // The start as shown: our close (start − 3 s) less one frame's second + the page's 2-second lock — its buttons go off on a frame
        // before our round stops taking bets.
        Assert.Equal("2026-11-18T03:12:43Z", match.GetProperty("0").GetString());
        Assert.False(match.GetProperty("1").GetBoolean());
        Assert.Equal(("Portugal", "England"), (match.GetProperty("2").GetString(), match.GetProperty("3").GetString()));
        Assert.Equal("1.98*406258h 1.98*406258a", match.GetProperty("7").GetProperty("16")[0].GetString());
        Assert.Equal(JsonValueKind.Number, match.GetProperty("8").ValueKind);
        Assert.Equal(406258, match.GetProperty("8").GetInt64());
        Assert.Equal("https://logo.example/h.png", match.GetProperty("19").GetString());
        Assert.Equal("https://logo.example/a.png", match.GetProperty("20").GetString());
        var totals = match.GetProperty("24");
        Assert.Equal((70_000L, 20_000L, 2, 1), (totals.GetProperty("0").GetInt64(), totals.GetProperty("1").GetInt64(), totals.GetProperty("2").GetInt32(), totals.GetProperty("3").GetInt32()));
        Assert.False(match.TryGetProperty("25", out _));
        Assert.False(match.TryGetProperty("28", out _));
        Assert.False(match.TryGetProperty("31", out _));
    }

    [Fact]
    public void A_decided_match_carries_its_winner_as_a_number_and_its_finish()
    {
        var dealer = new LiveDealerRound(406258, true, Start, "Portugal – England", "Portugal\tEngland\t0\t1", Start.AddSeconds(30), Start.AddSeconds(-35));
        var shown = VoltaMatches.Current([Row(406258, Start, Start.AddSeconds(37))], Table(null, dealer), [], VoltaSideTotals.None, TimeSpan.FromSeconds(2))!;

        using var leagues = JsonDocument.Parse(VoltaClassicFrames.Leagues(shown, Start.AddSeconds(40)).ToJsonString());
        var match = leagues.RootElement[0].GetProperty("2")[0];

        Assert.Equal("2026-11-18T03:12:45Z", match.GetProperty("0").GetString());
        Assert.True(match.GetProperty("1").GetBoolean());
        Assert.Equal(JsonValueKind.Number, match.GetProperty("25").ValueKind);
        Assert.Equal(2, match.GetProperty("25").GetInt32());
        Assert.Equal("2026-11-18T03:13:22Z", match.GetProperty("28").GetString());
    }

    [Fact]
    public void Before_the_feed_saw_a_match_the_league_has_none()
    {
        using var leagues = JsonDocument.Parse(VoltaClassicFrames.Leagues(null, Start).ToJsonString());
        Assert.Empty(leagues.RootElement[0].GetProperty("2").EnumerateArray());
    }

    /// <summary>
    /// The 313 page's own lock (r006/VoltaPopup.ts:299, 1347-1353) run on the start we tell it: on each frame — one a second, any phase —
    /// it counts the start less its clock and locks at 2 s or less. For every close and every phase the lock falls on a frame before our
    /// close, and not more than a second before it.
    /// </summary>
    [Fact]
    public void The_pages_lock_falls_on_a_frame_before_our_close_whatever_the_frames_phase()
    {
        var checkedRuns = 0;
        foreach (var closeMs in new[] { 0, 1, 300, 500, 700, 999 })
        {
            var close = Start.AddSeconds(63).AddMilliseconds(closeMs);
            var told = VoltaMatches.ShownStart(Start.AddSeconds(66), OurRound(406259) with { ClosesAt = close }, TimeSpan.FromSeconds(2));
            for (var phaseMs = 0; phaseMs < 1000; phaseMs += 25)
            {
                var frame = close.AddSeconds(-10).AddMilliseconds(phaseMs);
                while ((told - frame).TotalSeconds > 2)
                {
                    frame = frame.Add(VoltaSocket.Every);
                }

                Assert.InRange(close - frame, TimeSpan.FromMilliseconds(1), TimeSpan.FromSeconds(1));
                checkedRuns++;
            }
        }

        Assert.Equal(6 * 40, checkedRuns);
    }

    [Fact]
    public void The_shown_match_is_the_newest_with_our_money_and_the_guests_only_on_the_round_of_ours_on_it()
    {
        var guests = new VoltaSideTotals(5_000_000, 3_000_000, 40, 31);
        var rows = new[] { Row(406259, Start.AddSeconds(66)), Row(406258, Start) };

        var onIt = VoltaMatches.Current(rows, Table(OurRound(406259) with { ClosesAt = Start.AddSeconds(63) }), [], guests, TimeSpan.FromSeconds(2))!;
        Assert.Equal(406259, onIt.EventId);
        Assert.Equal(new VoltaSideTotals(5_070_000, 3_020_000, 42, 32), onIt.Totals);
        // Our close (63 s) less one frame's second plus the page's 2 s: the page locks on a frame before our close, whatever the phase.
        Assert.Equal(Start.AddSeconds(64), onIt.ShownStart);

        // Our round is on the match before: nobody can bet on the newest — no money, no guest shown on it — and its own start.
        var notOnIt = VoltaMatches.Current(rows, Table(OurRound(406258)), [], guests, TimeSpan.FromSeconds(2))!;
        Assert.Equal(VoltaSideTotals.None, notOnIt.Totals);
        Assert.Equal(Start.AddSeconds(66), notOnIt.ShownStart);
        Assert.Null(VoltaMatches.Current([], Table(null), [], guests, TimeSpan.FromSeconds(2)));
    }

    [Fact]
    public void The_winner_is_the_mirrors_result_and_a_result_the_rules_cannot_read_shows_none()
    {
        var results = new[]
        {
            new LiveResult(406258, "Portugal\tEngland\t1\t0", Start, null),
            new LiveResult(406257, "Barcelona\tBayern Munchen\t1\t1", Start, null),
        };

        Assert.Equal(VoltaGate.Home, VoltaMatches.WinnerOf(406258, Table(null), results));
        Assert.Null(VoltaMatches.WinnerOf(406257, Table(null), results));
        Assert.Null(VoltaMatches.WinnerOf(406259, Table(null), results));
    }

    [Theory]
    [InlineData("ping_7", 7L)]
    [InlineData("ping_123456", 123456L)]
    [InlineData("ping_", null)]
    [InlineData("ping_0", null)]
    [InlineData("ping_-1", null)]
    [InlineData("ping_x", null)]
    [InlineData("{\"pong\":1}", null)]
    public void A_ping_is_answered_with_its_number(string text, long? n)
    {
        Assert.Equal(n, VoltaClassicFrames.PingOf(text));
        if (n is { } number)
        {
            using var pong = JsonDocument.Parse(VoltaClassicFrames.Pong(number));
            Assert.Equal(number, pong.RootElement.GetProperty("pong").GetInt64());
        }
    }
}
