using System.Text.Json;
using Games.Volta;
using Platform.GameHost.Games.Volta;
using Platform.GameHost.Games.Volta.Balance;
using Platform.Infrastructure.Games.Live.Money;
using Platform.Infrastructure.Games.Volta;

namespace Platform.GameHost.Tests.Volta;

/// <summary>
/// The 325 page's frames and REST bodies (docs/HOP-DONG-VOLTA.md §7–§9) read back the way the page reads them: which match is shown and in
/// which status — "Active" only while our round takes bets, so the page's own lock (4 s before the start it is told) falls on our close —, the
/// positional match, the strip, the provider's jackpot (display only), the player's payout, the bet socket's frames, and every REST body's keys.
/// </summary>
public sealed class VoltaBalanceFramesTests
{
    private static readonly DateTimeOffset Start = new(2026, 11, 18, 3, 12, 4, TimeSpan.Zero);

    private const string HeadToHead = """{"1":"Manchester City","2":"Paris Saint Germain","3":"https://logo.example/h.png","4":"https://logo.example/a.png","5":["W","L"],"6":["L","W"]}""";

    private static VoltaMatchRow Row(long eventId, DateTimeOffset start, string? video = "https://clip.example/1.m3u8") =>
        new(325, eventId, "Manchester City", "Paris Saint Germain", start, null, null, null, video, null, null, HeadToHead, start.AddSeconds(-25));

    private static LiveBetRoundRecord Round(long session, LiveBetRoundStatus status = LiveBetRoundStatus.Open) =>
        new(77, 325, session, status, Start.AddSeconds(-24), Start.AddSeconds(-3), Start, null, null, null, null, null);

    private static LiveTableRead Table(LiveBetRoundRecord? round, LiveDealerRound? dealer = null) =>
        new(325, dealer, round, new Dictionary<short, long> { [1] = 50_000, [2] = 20_000 }, 2, new Dictionary<short, int> { [1] = 1, [2] = 1 });

    private static LiveDealerRound Decided(long session, string raw) =>
        new(session, true, Start, "Manchester City – Paris Saint Germain", raw, Start.AddSeconds(16), Start.AddSeconds(-25));

    private static VoltaBalanceMatchShown Shown(LiveTableRead table, DateTimeOffset now, string? video = "https://clip.example/1.m3u8") =>
        VoltaBalanceMatches.Current([Row(537025, Start, video)], table, [], VoltaSideTotals.None, now)!;

    private static JsonElement MatchOf(string frame)
    {
        using var document = JsonDocument.Parse(frame);
        Assert.Equal(1, document.RootElement.GetProperty("1").GetInt32());
        return Assert.Single(document.RootElement.GetProperty("3").EnumerateArray()).Clone();
    }

    [Fact]
    public void While_our_round_takes_bets_the_match_is_active_its_start_a_lock_two_whole_seconds_before_our_close_plus_the_pages_four_seconds()
    {
        var shown = Shown(Table(Round(537025)), Start.AddSeconds(-20));
        var match = MatchOf(VoltaBalanceFrames.Session(shown, Start.AddSeconds(-20)));

        Assert.Equal(37, match.GetArrayLength());
        // Our close is start − 3 s (03:12:01); the page's lock ("|now − start| − 4 ≤ 0") on the whole second 2 s before it (03:11:59) + 4 s.
        Assert.Equal("2026-11-18T03:12:03Z", match[0].GetString());
        Assert.False(match[1].GetBoolean());
        Assert.Equal(("Manchester City", "Paris Saint Germain"), (match[2].GetString(), match[3].GetString()));
        Assert.Equal(JsonValueKind.Null, match[7].ValueKind);
        Assert.Equal(537025, match[8].GetInt64());
        Assert.Equal(JsonValueKind.Null, match[22].ValueKind);
        Assert.Equal([50_000L, 20_000L, 1L, 1L], match[24].EnumerateArray().Select(value => value.GetInt64()));
        Assert.Equal(JsonValueKind.Null, match[25].ValueKind);
        Assert.Equal("Active", match[34].GetString());
        Assert.Equal("Manchester City", match[35].GetProperty("1").GetString());
        Assert.Equal(2, match[35].GetProperty("5").GetArrayLength());
        Assert.Equal("2026-11-18T03:11:44Z", match[36].GetString());
    }

    /// <summary>
    /// The page's own countdown (r001/JVoltaController.ts:313-324, 443-446) run on the start we tell it: the server's clock floored to whole
    /// seconds, a lock on the first "Active" frame counting ≤ 0, "Active" told once a second until our close (the socket's timer, any phase).
    /// For every close (on a whole second or between) and every phase of the timer the page locks before our close, and not more than 3 s
    /// before it.
    /// </summary>
    [Fact]
    public void The_pages_countdown_locks_its_buttons_on_an_active_frame_before_our_close_whatever_the_timers_phase()
    {
        var checkedRuns = 0;
        foreach (var closeMs in new[] { 0, 1, 300, 500, 700, 999 })
        {
            var close = Start.AddSeconds(-3).AddMilliseconds(closeMs);
            var startTold = VoltaBalanceMatches.ShownStartOf(close);
            // The page parses the start to seconds (r003/JVoltaSocket.ts:159).
            var start = startTold.ToUnixTimeMilliseconds() / 1000.0;
            for (var phaseMs = 0; phaseMs < 1000; phaseMs += 25)
            {
                DateTimeOffset? locked = null;
                for (var tick = close.AddSeconds(-10).AddMilliseconds(phaseMs); tick < close; tick = tick.AddSeconds(1))
                {
                    var serverNow = Math.Floor(tick.ToUnixTimeMilliseconds() / 1000.0);
                    if (Math.Abs(serverNow - start) - VoltaBalanceMatches.ClientLock.TotalSeconds <= 0)
                    {
                        locked = tick;
                        break;
                    }
                }

                Assert.NotNull(locked);
                Assert.InRange(close - locked.Value, TimeSpan.FromMilliseconds(1), TimeSpan.FromSeconds(3));
                checkedRuns++;
            }
        }

        Assert.Equal(6 * 40, checkedRuns);
    }

    [Fact]
    public void Past_our_close_it_is_finished_from_the_start_it_plays_with_its_clip_and_with_a_result_it_is_settled()
    {
        // Past our close, before the start: no bet would be taken — never "Active".
        var closed = Shown(Table(Round(537025, LiveBetRoundStatus.Closed)), Start.AddSeconds(-2));
        Assert.Equal((VoltaBalanceStatus.Finished, false, (string?)null), (closed.Status, closed.IsLive, closed.VideoLink));

        // Still "Open" in the money's read past its close: the clock decides.
        Assert.Equal(VoltaBalanceStatus.Finished, Shown(Table(Round(537025)), Start.AddSeconds(-3)).Status);

        var playing = Shown(Table(Round(537025, LiveBetRoundStatus.Closed)), Start.AddSeconds(5));
        Assert.Equal((VoltaBalanceStatus.Finished, true, "https://clip.example/1.m3u8"), (playing.Status, playing.IsLive, playing.VideoLink));
        Assert.Equal("https://clip.example/1.m3u8", MatchOf(VoltaBalanceFrames.Session(playing, Start.AddSeconds(5)))[22].GetString());

        var settled = Shown(Table(Round(537025, LiveBetRoundStatus.Settled), Decided(537025, "Manchester City\tParis Saint Germain\t1\t0")), Start.AddSeconds(20));
        Assert.Equal((VoltaBalanceStatus.Settled, false), (settled.Status, settled.IsLive));
        var match = MatchOf(VoltaBalanceFrames.Session(settled, Start.AddSeconds(20)));
        Assert.Equal("Settled", match[34].GetString());
        Assert.Equal(1, match[25].GetInt32());
        Assert.Equal(JsonValueKind.String, match[28].ValueKind);
    }

    /// <summary>
    /// "Settled" is the page's one ask for its balance (r001/JVoltaController.ts:378-387): with a round of ours on the match it waits for our
    /// money — the Dealer's result in the mirror before our settlement's COMMIT is still "Finished", and so is a round frozen for its refund.
    /// A match with no round of ours is settled on its result alone.
    /// </summary>
    [Fact]
    public void The_match_is_settled_only_once_our_money_is_the_dealers_result_alone_does_not_settle_it()
    {
        const string raw = "Manchester City	Paris Saint Germain	1	0";
        var resultFirst = Shown(Table(Round(537025, LiveBetRoundStatus.Closed), Decided(537025, raw)), Start.AddSeconds(20));
        Assert.Equal((VoltaBalanceStatus.Finished, VoltaGate.Home), (resultFirst.Status, resultFirst.Match.Winner));
        var told = MatchOf(VoltaBalanceFrames.Session(resultFirst, Start.AddSeconds(20)));
        Assert.Equal(("Finished", JsonValueKind.Null), (told[34].GetString(), told[25].ValueKind));

        var frozen = Shown(Table(Round(537025, LiveBetRoundStatus.Voiding)), Start.AddSeconds(700));
        Assert.Equal((VoltaBalanceStatus.Finished, false), (frozen.Status, frozen.Refunded));

        Assert.Equal(VoltaBalanceStatus.Settled, Shown(Table(Round(537025, LiveBetRoundStatus.Settled), Decided(537025, raw)), Start.AddSeconds(20)).Status);
        Assert.Equal(VoltaBalanceStatus.Settled, Shown(Table(Round(537024, LiveBetRoundStatus.Settled), Decided(537025, raw)), Start.AddSeconds(20)).Status);
    }

    [Fact]
    public void A_refunded_round_is_settled_with_no_winner_and_a_match_with_no_round_of_ours_is_never_active()
    {
        var refunded = Shown(Table(Round(537025, LiveBetRoundStatus.Voided)), Start.AddSeconds(30));
        Assert.Equal((VoltaBalanceStatus.Settled, false, true), (refunded.Status, refunded.IsLive, refunded.Refunded));
        Assert.Equal(0, MatchOf(VoltaBalanceFrames.Session(refunded, Start.AddSeconds(30)))[25].GetInt32());

        // Our round is on another match: this one is told its own start and is never open for bets; nobody's money is on it.
        var other = Shown(Table(Round(537024)), Start.AddSeconds(-20));
        Assert.Equal(VoltaBalanceStatus.Finished, other.Status);
        Assert.Equal(Start, other.Match.ShownStart);
        Assert.Equal(VoltaSideTotals.None, other.Match.Totals);
    }

    [Fact]
    public void The_strip_is_newest_first_at_most_fifty_with_its_counts()
    {
        var results = Enumerable.Range(0, 60).Select(i => VoltaResult.TryRead(i % 3 == 0 ? "A\tB\t1\t0" : "A\tB\t0\t1")!).ToList();

        using var frame = JsonDocument.Parse(VoltaBalanceFrames.Strip(results));
        Assert.Equal(3, frame.RootElement.GetProperty("1").GetInt32());
        var strip = frame.RootElement.GetProperty("3");
        var cells = strip.GetProperty("winTeams").EnumerateArray().Select(cell => cell.GetString()).ToList();
        Assert.Equal(50, cells.Count);
        Assert.Equal(["H", "A", "A", "H"], cells.Take(4));
        Assert.Equal((17, 33), (strip.GetProperty("homeWinCount").GetInt32(), strip.GetProperty("awayWinCount").GetInt32()));
        Assert.Equal((34, 66), (strip.GetProperty("homePercentage").GetInt32(), strip.GetProperty("awayPercentage").GetInt32()));
    }

    [Fact]
    public void The_jackpot_is_the_providers_as_the_feed_saw_it_and_before_any_a_fixed_set_that_never_spells_volta()
    {
        var seen = new VoltaFeedRow(325, null, Start, 649_397_790, "5,2,5,3,2", false, Start);
        using (var frame = JsonDocument.Parse(VoltaBalanceFrames.Jackpot(VoltaBalanceJackpot.Of(seen, 537025))))
        {
            Assert.Equal(4, frame.RootElement.GetProperty("1").GetInt32());
            var jackpot = frame.RootElement.GetProperty("3");
            Assert.Equal(649_397_790, jackpot.GetProperty("2").GetInt64());
            Assert.False(jackpot.GetProperty("3").GetBoolean());
            Assert.Equal([5, 2, 5, 3, 2], jackpot.GetProperty("4").EnumerateArray().Select(slot => slot.GetInt32()));
        }

        // No sighting, or one the reels cannot be read from: five reels from the match, each 1–5, never V O L T A, the same every time.
        foreach (var feed in new VoltaFeedRow?[] { null, seen with { JackpotSlots = "9,9,9,9,9" } })
        {
            for (var eventId = 537_000L; eventId < 540_125; eventId++)
            {
                var fixedSet = VoltaBalanceJackpot.Of(feed, eventId);
                Assert.False(fixedSet.Won);
                Assert.Equal(5, fixedSet.Slots.Count);
                Assert.All(fixedSet.Slots, slot => Assert.InRange(slot, 1, 5));
                Assert.NotEqual(VoltaBalanceJackpot.Word, fixedSet.Slots);
                Assert.Equal(fixedSet.Slots, VoltaBalanceJackpot.Of(feed, eventId).Slots);
            }
        }
    }

    [Fact]
    public void The_payout_tells_the_player_what_its_round_gave_back()
    {
        using var frame = JsonDocument.Parse(VoltaBalanceFrames.Payout(98_000, 537025));
        Assert.Equal(99, frame.RootElement.GetProperty("1").GetInt32());
        Assert.Equal((98_000L, 0L, 537025L), (frame.RootElement.GetProperty("3").GetProperty("0").GetInt64(),
            frame.RootElement.GetProperty("3").GetProperty("1").GetInt64(), frame.RootElement.GetProperty("3").GetProperty("2").GetInt64()));
    }

    [Theory]
    [InlineData("""{"cmd":1,"d":{"o":"h","a":50000,"t":"32-abc","m":537025}}""", VoltaGate.Home, 50_000, 537025)]
    [InlineData("""{"cmd":1,"d":{"o":"a","a":1000,"t":"32-abc","m":0}}""", VoltaGate.Away, 1_000, 0)]
    public void A_bet_of_the_bet_socket_is_read_its_side_amount_and_match(string text, VoltaGate side, long amount, long eventId) =>
        Assert.Equal(new VoltaBalanceUp.Bet(side, amount, eventId), VoltaBalanceFrames.ReadUp(text));

    [Theory]
    [InlineData("""{"cmd":1,"d":{"o":"x","a":50000,"m":1}}""")]
    [InlineData("""{"cmd":1,"d":{"o":"h","a":0,"m":1}}""")]
    [InlineData("""{"cmd":1,"d":{"o":"h","a":1.5,"m":1}}""")]
    [InlineData("""{"cmd":1,"d":{"o":"h","a":"50000","m":1}}""")]
    [InlineData("""{"cmd":1,"d":{"o":"h","a":50000,"m":"537025"}}""")]
    [InlineData("""{"cmd":"1","d":{"o":"h","a":50000,"m":1}}""")]
    [InlineData("""{"cmd":0,"d":{"n":"4"}}""")]
    [InlineData("""{"cmd":2,"d":{}}""")]
    [InlineData("""[0,1]""")]
    [InlineData("ping_1")]
    public void Anything_else_on_the_bet_socket_is_no_bet(string text) =>
        Assert.True(VoltaBalanceFrames.ReadUp(text) is not VoltaBalanceUp.Bet);

    [Fact]
    public void A_ping_is_answered_cmd_zero_and_a_bet_with_its_side_status_stake_and_winning_at_one_ninety_six()
    {
        Assert.Equal(new VoltaBalanceUp.Ping(4), VoltaBalanceFrames.ReadUp("""{"cmd":0,"d":{"n":4}}"""));
        using (var pong = JsonDocument.Parse(VoltaBalanceFrames.Pong(4)))
        {
            Assert.Equal((0, 4L), (pong.RootElement.GetProperty("cmd").GetInt32(), pong.RootElement.GetProperty("d").GetProperty("n").GetInt64()));
        }

        using var taken = JsonDocument.Parse(VoltaBalanceFrames.BetAnswer(VoltaGate.Home, VoltaBalanceFrames.Taken, 50_000));
        Assert.Equal((1, 200), (taken.RootElement.GetProperty("cmd").GetInt32(), taken.RootElement.GetProperty("c").GetInt32()));
        var data = taken.RootElement.GetProperty("d");
        Assert.Equal(("h", "Active", 50_000L, 98_000L), (data.GetProperty("outcome").GetString(), data.GetProperty("status").GetString(),
            data.GetProperty("stake").GetInt64(), data.GetProperty("winning").GetInt64()));

        using var declined = JsonDocument.Parse(VoltaBalanceFrames.BetAnswer(VoltaGate.Away, VoltaBalanceFrames.Declined, 1_000));
        Assert.Equal(("a", "Declined", 0L), (declined.RootElement.GetProperty("d").GetProperty("outcome").GetString(),
            declined.RootElement.GetProperty("d").GetProperty("status").GetString(), declined.RootElement.GetProperty("d").GetProperty("winning").GetInt64()));
        using var maintenance = JsonDocument.Parse(VoltaBalanceFrames.Maintenance());
        Assert.Equal(418, maintenance.RootElement.GetProperty("c").GetInt32());
    }

    [Fact]
    public void The_settings_point_at_our_two_sockets_and_let_a_side_reach_exactly_fifty_million()
    {
        using var settings = JsonDocument.Parse(VoltaBalanceBodies.Settings(VoltaBalanceUrls.On("game.example")).ToJsonString());
        Assert.Equal("wss://game.example/ws/volta-s", settings.RootElement.GetProperty("4")[0].GetString());
        Assert.Equal("wss://game.example/ws/volta-s-bet", settings.RootElement.GetProperty("7").GetString());
        // The page refuses a click that would bring a side AT the maximum: one chip above the rules' 50 000 000.
        Assert.Equal(50_001_000, settings.RootElement.GetProperty("6").GetInt64());
        Assert.Equal(418, JsonDocument.Parse(VoltaBalanceBodies.Maintenance().ToJsonString()).RootElement.GetProperty("errorCode").GetInt32());
    }

    [Theory]
    [InlineData(10_049_000, "10049.000")]
    [InlineData(1_234_567, "1234.567")]
    [InlineData(1_000, "1.000")]
    [InlineData(0, "0.000")]
    public void One_user_body_reads_right_both_ways_the_page_reads_it(long coins, string thousands)
    {
        using var user = JsonDocument.Parse(VoltaBalanceBodies.User(42, "voltaS01", coins).ToJsonString());
        Assert.Equal(("voltaS01", thousands, "42"), (user.RootElement.GetProperty("1").GetString(), user.RootElement.GetProperty("3").GetString(),
            user.RootElement.GetProperty("5").GetString()));

        // /user/?token= (JVoltaHttpManager.getInfo): every "." stripped, then / 1000 — the balance in thousands.
        Assert.Equal(coins / 1000m, decimal.Parse(thousands.Replace(".", "", StringComparison.Ordinal), System.Globalization.CultureInfo.InvariantCulture) / 1000m);
        // /user?token=, /user/balance (JVoltaHttp): Number("3") — the balance in thousands; the label is 1000 × it.
        Assert.Equal((decimal)coins, decimal.Parse(thousands, System.Globalization.CultureInfo.InvariantCulture) * 1000m);
    }

    [Fact]
    public void The_players_stakes_are_one_row_zeros_without_a_position()
    {
        var none = VoltaBalanceBodies.PlayerStatistics(null).Single()!;
        Assert.Equal(0, (long)none["homeStake"]!);
        var some = VoltaBalanceBodies.PlayerStatistics(new Dictionary<short, long> { [2] = 50_000 }).Single()!;
        Assert.Equal((0L, 50_000L, 98_000L), ((long)some["homeStake"]!, (long)some["awayStake"]!, (long)some["awayWinning"]!));
    }

    [Fact]
    public void The_bet_history_keys_each_round_by_position_and_names_it_won_lost_or_refunded()
    {
        var at = Start.AddMinutes(-5);
        LivePlayerRound Round(long session, LiveBetRoundStatus status, short gate, long stake, long? returned, string? raw) =>
            new(session, session, status, null, at, at.AddMinutes(1), new Dictionary<short, long> { [gate] = stake }, stake, returned, 0, raw);
        var rounds = new LivePlayerRounds(7,
        [
            Round(537025, LiveBetRoundStatus.Settled, 1, 50_000, 98_000, "Manchester City\tParis Saint Germain\t1\t0"),
            Round(537024, LiveBetRoundStatus.Settled, 2, 20_000, 0, "Bayern Munchen\tInter Milan\t1\t0"),
            Round(537023, LiveBetRoundStatus.Voided, 1, 10_000, 10_000, null),
        ]);

        using var history = JsonDocument.Parse(VoltaBalanceBodies.BetHistory(rounds).ToJsonString());
        var root = history.RootElement;
        Assert.Equal((10_000L, 80_000L, 98_000L, 7L), (root.GetProperty("1").GetInt64(), root.GetProperty("2").GetInt64(), root.GetProperty("3").GetInt64(), root.GetProperty("4").GetInt64()));
        var bets = root.GetProperty("5").EnumerateArray().ToList();
        Assert.Equal(("Won", "Home", 1, 98_000L), (bets[0].GetProperty("13").GetString(), bets[0].GetProperty("8").GetString(), bets[0].GetProperty("7").GetInt32(), bets[0].GetProperty("12").GetInt64()));
        Assert.Equal(("Manchester City", "Paris Saint Germain", 537025L), (bets[0].GetProperty("3").GetString(), bets[0].GetProperty("4").GetString(), bets[0].GetProperty("1").GetInt64()));
        Assert.Equal(("Lost", "Away", 0L), (bets[1].GetProperty("13").GetString(), bets[1].GetProperty("8").GetString(), bets[1].GetProperty("12").GetInt64()));
        Assert.Equal(("Refunded", 10_000L, 0L, 0), (bets[2].GetProperty("13").GetString(), bets[2].GetProperty("10").GetInt64(), bets[2].GetProperty("12").GetInt64(), bets[2].GetProperty("7").GetInt32()));
    }

    [Fact]
    public void The_jackpot_has_no_pops_and_the_ranking_says_success()
    {
        Assert.Equal("""{"1":[]}""", VoltaBalanceBodies.JackpotHistory().ToJsonString());
        Assert.Equal("""{"3":[]}""", VoltaBalanceBodies.JackpotWinners().ToJsonString());
        Assert.Equal("""{"message":"Success","data":[{"displayName":"an","total":49000}]}""", VoltaBalanceBodies.Ranking([("an", 49_000L)]).ToJsonString());
    }
}
