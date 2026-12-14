using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net.WebSockets;
using System.Text.Json.Nodes;
using Platform.GameHost.Games.TaiXiu;
using Platform.LoadGen;
using Platform.Protocol;
using Platform.Protocol.TaiXiu;
using Platform.GameHost.Games.TaiXiu.Classic;
using Platform.Protocol.TaiXiu.Classic;

namespace Platform.GameHost.Tests;

/// <summary>
/// The load generator's Tài Xỉu (docs/THIET-KE-P5.md V16). Against the real host: what the generator calls taken must be
/// what the host wrote, bet for bet. Against a server that misbehaves on purpose: every refusal but "betting closed" and
/// every bet left unanswered must come out as a problem — and a refund notice, a socket replaced with bets in flight or a
/// bettor's gold moving must not.
/// </summary>
public sealed partial class LoadGeneratorTests
{
    /// <summary>The round the misbehaving server's 1002 names.</summary>
    private const long MisbehavingRound = 7;

    /// <summary>
    /// Quick, with every second player betting — of three, the first on Tài and the third on Xỉu — at 200 bets a second, as
    /// long as the run lasts (each bettor holds 3 unanswered at most). A hundred bets a second from one bettor is a thousand
    /// times what a run asks of one (a bet in ten seconds): a pick here often finds its three bets still on their way, so
    /// these runs hold skipped picks to no share — the tests of that problem set it. And it is what no player's hands do:
    /// these runs alone lift the pace a run keeps each socket to (<see cref="TaiXiuLoadOptions.BetInterval"/>) — on purpose,
    /// against a server that misbehaves on purpose; the tests of that pace set it.
    /// </summary>
    private static readonly LoadRunOptions Betting = Quick with
    {
        TaiXiu = new TaiXiuLoadOptions
        {
            BetsPerSecond = 200,
            BettorEvery = 2,
            BettingWindow = TimeSpan.FromMinutes(1),
            AnswerPatience = TimeSpan.FromMilliseconds(500),
            SkippedForPendingShare = 1,
            BetInterval = TimeSpan.Zero,
        },
    };

    /// <summary>The share a run holds its skipped picks to unless told otherwise.</summary>
    private static readonly double DefaultSkippedShare = new TaiXiuLoadOptions().SkippedForPendingShare;

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Bettors_bet_on_the_rounds_the_real_host_opens_and_what_the_generator_calls_taken_is_what_the_host_wrote(bool json)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var players = await new Seeder(IdentityOver(db)).SeedAsync(3, 2, Ct);
        // The shortest rounds the host takes, 2 s of bets and the shortest paying time (10 s): a run of 16 s sees at least
        // one open, and every bet in it answered before the end.
        await using var host = new GameHostOver(db, new Dictionary<string, string>
        {
            [TaiXiuOptions.BettingSecondsKey] = "2",
            [TaiXiuOptions.PayingSecondsKey] = TaiXiuOptions.MinimumPayingSeconds.ToString(System.Globalization.CultureInfo.InvariantCulture),
        });
        var options = Betting with
        {
            Json = json,
            FinalHold = TimeSpan.FromSeconds(15),
            // Inside the 2 s of bets; for each of the two bettors, well inside the host's bet budget (10, then 2 a second).
            TaiXiu = Betting.TaiXiu with { BetsPerSecond = 8, BettingWindow = TimeSpan.FromSeconds(1.5), AnswerPatience = TimeSpan.FromSeconds(5) },
        };

        var report = await new LoadRun(options, ConnectorTo(host.Server), TimeProvider.System).RunAsync(players, Ct);

        Assert.Empty(report.Problems());
        var taiXiu = report.Phases.Select(p => p.TaiXiu).ToArray();
        var rounds = taiXiu.Sum(t => t.Rounds);
        Assert.InRange(rounds, 1, 2);
        // Each of the three minigame sockets saw each round's 1002, and each 1003 (one at least for each round seen open) …
        Assert.Equal(3 * rounds, taiXiu.Sum(t => t.NewRoundSpread.Count));
        var results = taiXiu.Sum(t => t.ResultSpread.Count);
        Assert.True(results % 3 == 0 && results >= 3 * rounds, $"{results} arrivals of a 1003 for {rounds} round(s) on three sockets");
        // … and every bet sent was answered: taken, or refused because it reached the host as betting closed.
        var taken = taiXiu.Sum(t => t.Taken);
        var closed = taiXiu.Sum(t => t.Refused.GetValueOrDefault("closed"));
        Assert.True(taken > 0, "no bet was taken");
        Assert.Equal(taiXiu.Sum(t => t.Sent), taken + closed);
        Assert.Equal(taken + closed, taiXiu.Sum(t => t.Confirm.Count));
        // What it calls taken is what the host wrote: bet for bet, đồng for đồng.
        Assert.Equal(taken, await db.ScalarAsync<long>("SELECT count(*) FROM game.bet"));
        Assert.Equal(taiXiu.Sum(t => t.Staked), await db.ScalarAsync<long>("SELECT coalesce(sum(amount), 0)::bigint FROM game.bet"));
        // One side per bettor, as the game requires (a second side would have been refused, a problem above).
        Assert.Equal(2L, await db.ScalarAsync<long>("SELECT count(DISTINCT side) FROM game.bet"));
        // Each stake one of those the report names: a thousand to twenty thousand, in thousands.
        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM game.bet WHERE amount NOT BETWEEN 1000 AND 20000 OR amount % 1000 <> 0"));
        Assert.Equal((1_000L, 20_000L), (report.Settings.TaiXiu.MinStake, report.Settings.TaiXiu.MaxStake));
    }

    /// <summary>
    /// V16 run 2 (2026-10-09): the ramp's first second had 20 bettors in and owed 300 bets — 15 a second from each socket,
    /// where the host gives a socket 10 at once, then one every 500 ms: 391 were refused "too fast", the run's one problem,
    /// and the generator's own. Here the same: a rate far beyond two bettors, against the real host and its real budget.
    /// </summary>
    [Fact]
    public async Task The_few_bettors_of_a_ramp_are_asked_for_no_more_than_a_player_bets_and_the_real_host_refuses_none_too_fast()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var players = await new Seeder(IdentityOver(db)).SeedAsync(3, 2, Ct);
        await using var host = new GameHostOver(db, new Dictionary<string, string>
        {
            [TaiXiuOptions.BettingSecondsKey] = "2",
            [TaiXiuOptions.PayingSecondsKey] = TaiXiuOptions.MinimumPayingSeconds.ToString(System.Globalization.CultureInfo.InvariantCulture),
        });
        var options = Quick with
        {
            FinalHold = TimeSpan.FromSeconds(15),
            // 100 bets a second through each round's 1.5 s, owed by two bettors — and the pace of a socket as every run has it.
            TaiXiu = new TaiXiuLoadOptions { BetsPerSecond = 100, BettorEvery = 2, BettingWindow = TimeSpan.FromSeconds(1.5) },
        };
        var whole = Stopwatch.StartNew();

        var report = await new LoadRun(options, ConnectorTo(host.Server), TimeProvider.System).RunAsync(players, Ct);

        // Not one "too fast" — nor anything else: the picks the two could not take were skipped, and are no sign of a slow host.
        Assert.Empty(report.Problems());
        var taiXiu = report.Phases.Select(p => p.TaiXiu).ToArray();
        Assert.DoesNotContain(taiXiu.SelectMany(t => t.Refused.Keys), reason => reason != "closed");
        var rounds = taiXiu.Sum(t => t.Rounds);
        Assert.InRange(rounds, 1, 2);
        // A socket bets once a second at most, however long this machine took over the run — unpaced, the two sent some
        // hundred and fifty a round — and each of the two did bet.
        var sent = taiXiu.Sum(t => t.Sent);
        Assert.InRange(sent, 2, 2 * (1 + (int)whole.Elapsed.TotalSeconds));
        Assert.True(taiXiu.Sum(t => t.Skipped) > 50 * rounds, $"only {taiXiu.Sum(t => t.Skipped)} picks skipped of the {150 * rounds} the rate owed");
        Assert.Equal(0, taiXiu.Sum(t => t.SkippedPending));
        Assert.Equal(sent - taiXiu.Sum(t => t.Refused.GetValueOrDefault("closed")), await db.ScalarAsync<long>("SELECT count(*) FROM game.bet"));
    }

    [Fact]
    public async Task No_socket_bets_more_often_than_its_pace_however_few_bettors_share_the_rate_and_a_pick_goes_to_whoever_may_bet()
    {
        var bySide = new ConcurrentDictionary<long, int>();
        await using var server = await MisbehavingServer.StartAsync(answerPings: true, closeAfter: null, taiXiu: (_, body) =>
        {
            if (body["cmd"]!.GetValue<long>() == TaiXiuClassicWire.Bet)
            {
                bySide.AddOrUpdate(body["eid"]!.GetValue<long>(), 1, static (_, bets) => bets + 1);
            }

            return Answer(body, bet => [Taken(bet)]);
        });
        // 200 bets a second owed by two bettors, each of which may bet once every 400 ms.
        var pace = TimeSpan.FromMilliseconds(400);
        var options = Betting with { TaiXiu = Betting.TaiXiu with { BetInterval = pace, SkippedForPendingShare = DefaultSkippedShare } };
        var whole = Stopwatch.StartNew();

        var report = await new LoadRun(options, ConnectorTo(server.Server), TimeProvider.System).RunAsync(FakePlayers(3), Ct);

        // However long this machine took over the run, a socket bet once, then once more for each pace that fits in it — and
        // both did, more than once: a pick whose bettor had just bet went to the other, not to nobody.
        var most = 1 + (int)(whole.Elapsed / pace);
        Assert.Equal([(long)TaiXiuClassicWire.Tai, TaiXiuClassicWire.Xiu], bySide.Keys.Order());
        Assert.All(bySide.Values, bets => Assert.InRange(bets, 2, most));
        var taiXiu = report.Phases.Select(p => p.TaiXiu).ToArray();
        Assert.Equal(bySide.Values.Sum(), taiXiu.Sum(t => t.Sent));
        // What the rate owed beyond that was skipped — never sent later, and never taken for a host slow to answer.
        Assert.True(taiXiu.Sum(t => t.Skipped) > 100, $"only {taiXiu.Sum(t => t.Skipped)} picks skipped");
        Assert.Equal(0, taiXiu.Sum(t => t.SkippedPending));
        Assert.Empty(report.Problems());
    }

    /// <summary>
    /// The hold of a real run: a thousand bettors, three hundred bets a second, a pace of a second — at any moment three
    /// bettors in ten bet less than a second ago. A pick that falls on one of them goes to the next that did not: thrown
    /// away, a third of a round's bets would never be sent, and the verdict would say so. Here each bettor may bet ONCE
    /// (a pace no run outlasts): however the picks fall, each finds a bettor that has not bet while one is left.
    /// </summary>
    [Fact]
    public async Task A_pick_that_falls_on_a_bettor_that_just_bet_goes_to_one_that_did_not_while_one_is_left()
    {
        await using var server = await MisbehavingServer.StartAsync(answerPings: true, closeAfter: null, taiXiu: (_, body) =>
            Answer(body, bet => [Taken(bet)]));
        var options = Betting with
        {
            Steps = [20],
            TaiXiu = Betting.TaiXiu with
            {
                BettorEvery = 1, BetsPerSecond = 16, BetInterval = TimeSpan.FromDays(365), SkippedForPendingShare = DefaultSkippedShare,
            },
        };

        var report = await new LoadRun(options, ConnectorTo(server.Server), TimeProvider.System).RunAsync(FakePlayers(20), Ct);

        // Sixteen picks a second for a second and a half and more, on twenty bettors: each bet once — falling at random and
        // thrown away when their bettor had bet, thirty picks would leave four of the twenty without a bet.
        Assert.Empty(report.Problems());
        var taiXiu = report.Phases.Select(p => p.TaiXiu).ToArray();
        Assert.True(taiXiu.Sum(t => t.Sent + t.Skipped) >= 20, $"only {taiXiu.Sum(t => t.Sent + t.Skipped)} picks");
        Assert.Equal(20, taiXiu.Sum(t => t.Sent));
        Assert.Equal(20, taiXiu.Sum(t => t.Taken));
        Assert.Equal(0, taiXiu.Sum(t => t.SkippedPending));
    }

    [Fact]
    public void A_runs_pace_of_a_socket_is_what_a_players_hands_place_and_inside_the_hosts_budget_of_a_socket()
    {
        var pace = new TaiXiuLoadOptions().BetInterval;

        // A second: an amount, then ĐẶT CƯỢC. The host earns a socket a bet every 500 ms (TaiXiuClassicCommands.Bets): a run paced
        // at that or slower never empties the budget — were the host's made tighter than the run's pace, this says so.
        Assert.Equal(TimeSpan.FromSeconds(1), pace);
        Assert.True(pace >= TaiXiuClassicCommands.Bets.Interval, $"a run bets every {pace} on a socket the host gives a bet every {TaiXiuClassicCommands.Bets.Interval}");
        Assert.Throws<ArgumentException>(() => new TaiXiuLoadOptions { BetInterval = TimeSpan.FromMilliseconds(-1) }.Validate());
        new TaiXiuLoadOptions { BetInterval = TimeSpan.Zero }.Validate();
    }

    [Fact]
    public void A_bets_stake_is_one_of_twenty_from_the_least_to_the_most_the_report_names()
    {
        Assert.Equal(20, TaiXiuLoadOptions.Stakes);
        Assert.Equal(
            Enumerable.Range(1, 20).Select(thousands => thousands * 1_000L),
            Enumerable.Range(0, TaiXiuLoadOptions.Stakes).Select(TaiXiuLoadOptions.Stake));
        Assert.Equal((TaiXiuLoadOptions.MinStake, TaiXiuLoadOptions.MaxStake), (TaiXiuLoadOptions.Stake(0), TaiXiuLoadOptions.Stake(TaiXiuLoadOptions.Stakes - 1)));
    }

    [Fact]
    public async Task A_bet_refused_for_any_reason_but_betting_closed_is_a_problem()
    {
        var bets = 0;
        await using var server = await MisbehavingServer.StartAsync(answerPings: true, closeAfter: null, taiXiu: (_, body) =>
            Answer(body, bet => [Refusal(Interlocked.Increment(ref bets) % 2 == 0 ? TaiXiuMessages.BettingClosed : TaiXiuMessages.InsufficientFunds)]));

        var report = await new LoadRun(Betting, ConnectorTo(server.Server), TimeProvider.System).RunAsync(FakePlayers(3), Ct);

        var refused = report.Phases.Where(p => p.Name != "shutdown").Select(p => p.TaiXiu.Refused).ToArray();
        var funds = refused.Sum(r => r.GetValueOrDefault("funds"));
        Assert.True(funds > 0 && refused.Sum(r => r.GetValueOrDefault("closed")) > 0, "the server refused nothing");
        // Betting closed is what a run expects of a bet sent as a round closes: counted, never a problem.
        Assert.Equal(new Dictionary<string, long> { ["taixiu.bet.refused:funds"] = funds }, report.Problems());
    }

    [Fact]
    public async Task A_bet_never_answered_is_a_problem_and_its_bettor_holds_no_more_than_its_limit()
    {
        await using var server = await MisbehavingServer.StartAsync(answerPings: true, closeAfter: null, taiXiu: (_, body) => Answer(body, bet => []));
        var options = Betting with { TaiXiu = Betting.TaiXiu with { SkippedForPendingShare = DefaultSkippedShare } };

        var report = await new LoadRun(options, ConnectorTo(server.Server), TimeProvider.System).RunAsync(FakePlayers(3), Ct);

        // Two bettors, three bets each, sent in the run's first moments: all past their patience at its end. Every later
        // pick found its bettor at its limit: the run bet far less than asked, which is a problem of its own — a host slow
        // to answer must not pass for a light load.
        var taiXiu = report.Phases.Select(p => p.TaiXiu).ToArray();
        // The picks of the MEASURED phases, as the problems are counted (LoadReport.Problems). The scheduler stops with the
        // run's sockets, a moment after the shutdown phase began: a pick it makes in that moment is the shutdown's, and no
        // problem. Summed over every phase, this test failed once in a whole suite on a loaded machine — "skipped 295,
        // expected 299" — and fails every time with the stop held back 300 ms (T-12): it stood on how fast a stop is.
        var measured = report.Phases.Where(p => p.Name != "shutdown").Select(p => p.TaiXiu).ToArray();
        var skipped = measured.Sum(t => t.SkippedPending);
        Assert.True(skipped > 0, "no pick waited for the bets already pending");
        Assert.Equal(measured.Sum(t => t.Skipped), skipped);
        Assert.Equal(new Dictionary<string, long> { ["taixiu.bet.unanswered"] = 6, ["taixiu.bet.skipped"] = skipped }, report.Problems());
        Assert.Equal(6, taiXiu.Sum(t => t.Sent));
        Assert.Equal(0, taiXiu.Sum(t => t.Confirm.Count));
        // Never answered, they are what the host may have taken unknown to the run.
        Assert.Equal(6, report.Phases[^1].TaiXiu.PendingAtEnd);
    }

    [Fact]
    public async Task A_refund_notice_answers_no_bet()
    {
        // Each bet is answered after a notice that a round was refunded (E8-i), as one can come between a bet and its answer.
        await using var server = await MisbehavingServer.StartAsync(answerPings: true, closeAfter: null, taiXiu: (_, body) =>
            Answer(body, bet => [Refusal(TaiXiuMessages.Voided(MisbehavingRound - 1)), Taken(bet)]));

        var report = await new LoadRun(Betting, ConnectorTo(server.Server), TimeProvider.System).RunAsync(FakePlayers(3), Ct);

        // Taken as a refusal ("other"), each notice would have been a problem — and left its bet's own answer unmatched.
        Assert.Empty(report.Problems());
        var taiXiu = report.Phases.Select(p => p.TaiXiu).ToArray();
        var taken = taiXiu.Sum(t => t.Taken);
        Assert.True(taken > 0, "no bet was taken");
        Assert.InRange(taiXiu.Sum(t => t.Notices), taken, taken + 6);
        Assert.Equal(taken, taiXiu.Sum(t => t.Confirm.Count));
    }

    [Fact]
    public async Task A_socket_replaced_with_bets_in_flight_loses_them_and_they_are_never_overdue()
    {
        // The first sockets never answer a bet and are closed after 300 ms; their reconnections answer every one.
        await using var server = await MisbehavingServer.StartAsync(
            answerPings: true, closeAfter: TimeSpan.FromMilliseconds(300), closeFirst: 6, taiXiu: (first, body) =>
                Answer(body, bet => first ? [] : [Taken(bet)]));

        var report = await new LoadRun(Betting with { Reconnect = true, FinalHold = TimeSpan.FromSeconds(2), ReconnectPause = TimeSpan.FromMilliseconds(400), ReconnectSpread = TimeSpan.FromMilliseconds(200) },
            ConnectorTo(server.Server), TimeProvider.System).RunAsync(FakePlayers(3), Ct);

        Assert.Empty(report.Problems());
        var taiXiu = report.Phases.Select(p => p.TaiXiu).ToArray();
        // Each of the two bettors held its three unanswered when its socket was closed.
        Assert.Equal(6, taiXiu.Sum(t => t.Lost));
        Assert.True(taiXiu.Sum(t => t.Taken) > 0, "no bet was taken after the reconnect");
        // The one player who does not bet still had its gold checked; the bettors' never were.
        Assert.Equal(1, report.Phases.Sum(p => p.BalancesKept));
    }

    [Fact]
    public async Task A_bettors_lobby_is_not_held_to_its_first_gold_and_everyone_elses_still_is()
    {
        // Every lobby comes back showing other gold; no round opens, so nobody bets — only who would is known.
        await using var server = await MisbehavingServer.StartAsync(
            answerPings: true, closeAfter: TimeSpan.FromMilliseconds(300), closeFirst: 6, laterGold: MisbehavingServer.Gold - 1);

        var report = await new LoadRun(Reconnecting with { TaiXiu = Betting.TaiXiu }, ConnectorTo(server.Server), TimeProvider.System)
            .RunAsync(FakePlayers(3), Ct);

        Assert.Equal(new Dictionary<string, long> { ["balance.changed"] = 1 }, report.Problems());
    }

    [Fact]
    public async Task Bets_go_to_a_round_only_inside_its_window_and_what_a_closed_window_owed_is_never_sent_later()
    {
        // The first sockets are told round 7 and closed after 300 ms; their reconnections, some 0.4–0.6 s later, round 8.
        await using var server = await MisbehavingServer.StartAsync(
            answerPings: true, closeAfter: TimeSpan.FromMilliseconds(300), closeFirst: 6, taiXiu: (first, body) =>
                Answer(body, bet => [Taken(bet)], first ? MisbehavingRound : MisbehavingRound + 1));
        var window = TimeSpan.FromMilliseconds(200);

        var report = await new LoadRun(
            Betting with
            {
                Reconnect = true,
                FinalHold = TimeSpan.FromSeconds(2),
                ReconnectPause = TimeSpan.FromMilliseconds(400),
                ReconnectSpread = TimeSpan.FromMilliseconds(200),
                TaiXiu = Betting.TaiXiu with { BettingWindow = window },
            },
            ConnectorTo(server.Server), TimeProvider.System).RunAsync(FakePlayers(3), Ct);

        Assert.Empty(report.Problems());
        var taiXiu = report.Phases.Select(p => p.TaiXiu).ToArray();
        Assert.Equal(2, taiXiu.Sum(t => t.Rounds));
        // Every pick, sent or skipped, falls in one of the two windows: 200 bets a second for 200 ms, plus one 20 ms tick
        // at each opening. Sent through the run, or owed from the 0.5 s between the windows, they would be hundreds more.
        var picks = taiXiu.Sum(t => t.Sent + t.Skipped);
        Assert.True(picks > 0, "no bet was picked");
        Assert.True(picks <= 2 * (200 * 0.22) + 8, $"{picks} bets picked in two windows of 200 ms at 200 a second");
    }

    [Fact]
    public async Task A_socket_slow_to_take_its_bets_holds_back_no_other_bettors_bets()
    {
        await using var server = await MisbehavingServer.StartAsync(answerPings: true, closeAfter: null, taiXiu: (_, body) =>
            Answer(body, bet => [Taken(bet)]));
        // The first socket that sends a bet never finishes sending one: its pings and everything else go through.
        var connect = ConnectorTo(server.Server);
        var hung = 0;
        SocketConnector slow = async (pathAndQuery, cancellationToken) => new FailingBetsWebSocket(
            await connect(pathAndQuery, cancellationToken), () => Interlocked.CompareExchange(ref hung, 1, 0) == 0, Hang);

        var report = await new LoadRun(Betting, slow, TimeProvider.System).RunAsync(FakePlayers(3), Ct);

        // Its three bets, hung, are unanswered at the end; the other bettor bet on, about half of 200 a second for 1.5 s.
        Assert.Equal(new Dictionary<string, long> { ["taixiu.bet.unanswered"] = 3 }, report.Problems());
        var taken = report.Phases.Sum(p => p.TaiXiu.Taken);
        Assert.True(taken >= 50, $"only {taken} bets taken beside the hung bettor");
    }

    [Fact]
    public async Task A_bet_whose_send_fails_in_a_way_no_path_expects_is_a_problem()
    {
        await using var server = await MisbehavingServer.StartAsync(answerPings: true, closeAfter: null, taiXiu: (_, body) =>
            Answer(body, bet => [Taken(bet)]));
        var connect = ConnectorTo(server.Server);
        var failing = 0;
        SocketConnector broken = async (pathAndQuery, cancellationToken) => new FailingBetsWebSocket(
            await connect(pathAndQuery, cancellationToken), () => Interlocked.CompareExchange(ref failing, 1, 0) == 0,
            _ => Task.FromException(new InvalidOperationException("Sending failed.")));

        var report = await new LoadRun(Betting, broken, TimeProvider.System).RunAsync(FakePlayers(3), Ct);

        // Its three bets failed as nothing expects — counted, never hidden — and stay unanswered.
        Assert.Equal(
            new Dictionary<string, long> { ["taixiu.bet.failed:InvalidOperationException"] = 3, ["taixiu.bet.unanswered"] = 3 },
            report.Problems());
    }

    [Fact]
    public async Task A_socket_once_observed_hands_every_frame_to_its_observer_and_keeps_none()
    {
        await using var server = await MisbehavingServer.StartAsync(answerPings: true, closeAfter: null, taiXiu: (_, body) => Answer(body, bet => []));
        await using var socket = await SimmsSocket.OpenAsync(ConnectorTo(server.Server), "/ws/minigame", json: false, Ct);
        await socket.SendAsync([1, "MiniGame", "", "", new JsonObject()], Ct);
        Assert.NotNull(await socket.WaitForAsync(f => f[0]!.GetValue<long>() == 1, TimeSpan.FromSeconds(5), Ct));
        var observed = new TaskCompletionSource<ServerFrame>(TaskCreationOptions.RunContinuationsAsynchronously);
        socket.Observe((in ServerFrame frame) => observed.TrySetResult(frame));

        await socket.SendAsync([6, TaiXiuClassicWire.Zone, TaiXiuClassicWire.Plugin, new JsonObject { ["cmd"] = TaiXiuClassicWire.Subscribe }], Ct);

        var frame = await observed.Task.WaitAsync(TimeSpan.FromSeconds(5), Ct);
        Assert.Equal(new ServerFrame(TaiXiuClassicWire.NewRound, MisbehavingRound, null, null, null, null), frame);
        // Kept as well, the frames of 20,000 sockets nobody waits for would pile up for the whole run.
        Assert.Null(await socket.WaitForAsync(_ => true, TimeSpan.FromMilliseconds(300), Ct));
    }

    // --- what real clients do around a round (review P5.6, C-5) ---------------------------------------------------------

    [Fact]
    public async Task Every_lobby_asks_for_its_balance_where_the_client_does_and_each_is_answered()
    {
        // The subscription is answered with a round's whole story — its 1002, its dice, its 1004 — and every bet is taken.
        await using var server = await MisbehavingServer.StartAsync(answerPings: true, closeAfter: null, taiXiu: (_, body) =>
            body["cmd"]!.GetValue<long>() == TaiXiuClassicWire.Subscribe
                ? [TaiXiuClassicFrames.NewRound(MisbehavingRound), TaiXiuClassicFrames.Result(1, 2, 3), TaiXiuClassicFrames.SettlementForWatcher(0)]
                : Answer(body, bet => [Taken(bet)]));
        // Bets for the round's first 300 ms only, and the dice revealed after 100: all of it long over when the run ends.
        var options = Betting with
        {
            TaiXiu = Betting.TaiXiu with { BettingWindow = TimeSpan.FromMilliseconds(300), RevealDelay = TimeSpan.FromMilliseconds(100) },
        };

        var report = await new LoadRun(options, ConnectorTo(server.Server), TimeProvider.System).RunAsync(FakePlayers(3), Ct);

        Assert.Empty(report.Problems());
        var taiXiu = report.Phases.Select(p => p.TaiXiu).ToArray();
        var taken = taiXiu.Sum(t => t.Taken);
        Assert.True(taken > 0, "no bet was taken");
        // Each of the three players' lobbies at its 1002, at its 1004 and when it reveals the dice — nine — and a bettor's
        // once more after each bet taken.
        var sent = taiXiu.Sum(t => t.Refresh.Sent);
        Assert.Equal(9 + taken, sent);
        // On the lobby sockets, as [6,"Simms","channelPlugin",{cmd:310}] …
        Assert.Equal(sent, server.Refreshes);
        // … and each answered — refreshes that wait together share an answer, as the host folds them — and timed.
        Assert.Equal(sent, taiXiu.Sum(t => t.Refresh.Answered));
        Assert.Equal(0, taiXiu.Sum(t => t.Refresh.Unanswered));
        Assert.InRange(taiXiu.Sum(t => t.Refresh.Latency.Count), 3, sent);
        Assert.True(report.Settings.TaiXiu.RefreshMoney);
        // The one player of the three that does not bet: each cmd 310 its lobby got showed the gold of its login — its
        // three refreshes answered by one frame at least, three at most. The bettors' are compared with nothing.
        Assert.InRange(taiXiu.Sum(t => t.Refresh.Kept), 1, 3);
    }

    /// <summary>
    /// A refresh answered in time with a number that is not the player's — another lobby's, or one read before its ask —
    /// passed: the run looked at the frame's cmd alone (review B-3). A player that does not bet keeps its gold, so every
    /// cmd 310 of its lobby must show the gold of its first login.
    /// </summary>
    [Fact]
    public async Task A_refresh_answered_with_a_gold_that_is_not_the_lobbys_own_is_a_problem_for_a_player_that_does_not_bet()
    {
        // Nobody bets: each lobby asks once, at its round's 1002, and is answered at once — with one coin too many.
        await using var server = await MisbehavingServer.StartAsync(
            answerPings: true, closeAfter: null, taiXiu: (_, body) => Answer(body, bet => []),
            refreshBalances: () => new JsonObject { ["gold"] = MisbehavingServer.Gold + 1, ["safe"] = 0 });
        var options = Quick with { TaiXiu = new TaiXiuLoadOptions { AnswerPatience = TimeSpan.FromMilliseconds(500) } };

        var report = await new LoadRun(options, ConnectorTo(server.Server), TimeProvider.System).RunAsync(FakePlayers(3), Ct);

        // Answered, every one — and wrong, every one.
        Assert.Equal(new Dictionary<string, long> { ["refresh.balance.changed"] = 3 }, report.Problems());
        Assert.Equal((3L, 3L, 0L), (report.Phases.Sum(p => p.TaiXiu.Refresh.Sent), report.Phases.Sum(p => p.TaiXiu.Refresh.Answered),
            report.Phases.Sum(p => p.TaiXiu.Refresh.Kept)));
    }

    [Fact]
    public async Task A_refresh_answered_without_a_gold_is_a_problem_too_and_a_bettors_is_compared_with_nothing()
    {
        // Balances with no gold in them: the client's label has nothing to show.
        await using var empty = await MisbehavingServer.StartAsync(
            answerPings: true, closeAfter: null, taiXiu: (_, body) => Answer(body, bet => []),
            refreshBalances: () => new JsonObject { ["safe"] = 0 });
        var asking = Quick with { TaiXiu = new TaiXiuLoadOptions { AnswerPatience = TimeSpan.FromMilliseconds(500) } };

        var report = await new LoadRun(asking, ConnectorTo(empty.Server), TimeProvider.System).RunAsync(FakePlayers(3), Ct);

        Assert.Equal(new Dictionary<string, long> { ["refresh.balance.missing"] = 3 }, report.Problems());

        // Every player bets: its gold moves with its bets, and whatever its refreshes show is its own.
        await using var moving = await MisbehavingServer.StartAsync(
            answerPings: true, closeAfter: null, taiXiu: (_, body) => Answer(body, bet => [Taken(bet)]),
            refreshBalances: () => new JsonObject { ["gold"] = MisbehavingServer.Gold - 20_000, ["safe"] = 0 });
        var betting = Betting with { TaiXiu = Betting.TaiXiu with { BettorEvery = 1, SkippedForPendingShare = 1 } };

        var bets = await new LoadRun(betting, ConnectorTo(moving.Server), TimeProvider.System).RunAsync(FakePlayers(3), Ct);

        Assert.Empty(bets.Problems());
        Assert.True(bets.Phases.Sum(p => p.TaiXiu.Refresh.Answered) > 0, "no refresh was answered");
        Assert.Equal(0, bets.Phases.Sum(p => p.TaiXiu.Refresh.Kept));
    }

    [Fact]
    public async Task A_balance_refresh_nobody_answers_is_a_problem()
    {
        // Nobody bets: each lobby asks once, at its round's 1002, and no cmd 310 ever comes.
        await using var server = await MisbehavingServer.StartAsync(
            answerPings: true, closeAfter: null, answerRefresh: false, taiXiu: (_, body) => Answer(body, bet => []));
        var options = Quick with { TaiXiu = new TaiXiuLoadOptions { AnswerPatience = TimeSpan.FromMilliseconds(500) } };

        var report = await new LoadRun(options, ConnectorTo(server.Server), TimeProvider.System).RunAsync(FakePlayers(3), Ct);

        // Still waiting, past the patience, when the measured run ends: counted then, never hidden.
        Assert.Equal(new Dictionary<string, long> { ["lobby.refresh.unanswered"] = 3 }, report.Problems());
        Assert.Equal(3, server.Refreshes);
        Assert.Equal((3L, 0L), (report.Phases.Sum(p => p.TaiXiu.Refresh.Sent), report.Phases.Sum(p => p.TaiXiu.Refresh.Answered)));
    }

    [Fact]
    public async Task A_lobby_that_asks_again_gives_up_on_the_refreshes_that_waited_past_the_patience()
    {
        // Every bet is taken, so the bettors' lobbies ask all along — and no cmd 310 ever comes.
        await using var server = await MisbehavingServer.StartAsync(
            answerPings: true, closeAfter: null, answerRefresh: false, taiXiu: (_, body) => Answer(body, bet => [Taken(bet)]));

        var report = await new LoadRun(Betting, ConnectorTo(server.Server), TimeProvider.System).RunAsync(FakePlayers(3), Ct);

        // Given up as the lobby asks again 500 ms after the oldest that waits — not only at the run's end, where a refresh
        // sent in its last half second is not overdue yet: of a run of 1.5 s and more, a third at the very least. And none
        // twice: no more unanswered than sent.
        var measured = report.Phases.Where(p => p.Name != "shutdown").ToArray();
        var sent = measured.Sum(p => p.TaiXiu.Refresh.Sent);
        var unanswered = measured.Sum(p => p.TaiXiu.Refresh.Unanswered);
        Assert.True(sent >= 30, $"only {sent} refreshes sent");
        Assert.InRange(unanswered, sent / 3, sent);
        Assert.Equal(new Dictionary<string, long> { ["lobby.refresh.unanswered"] = unanswered }, report.Problems());
        Assert.Equal(0, report.Phases.Sum(p => p.TaiXiu.Refresh.Answered));
    }

    [Fact]
    public async Task A_run_told_not_to_asks_no_lobby_for_its_balance()
    {
        await using var server = await MisbehavingServer.StartAsync(answerPings: true, closeAfter: null, taiXiu: (_, body) => Answer(body, bet => [Taken(bet)]));
        var options = Betting with { TaiXiu = Betting.TaiXiu with { RefreshMoney = false } };

        var report = await new LoadRun(options, ConnectorTo(server.Server), TimeProvider.System).RunAsync(FakePlayers(3), Ct);

        Assert.Empty(report.Problems());
        Assert.True(report.Phases.Sum(p => p.TaiXiu.Taken) > 0, "no bet was taken");
        Assert.Equal(0, report.Phases.Sum(p => p.TaiXiu.Refresh.Sent));
        Assert.Equal(0, server.Refreshes);
        Assert.False(report.Settings.TaiXiu.RefreshMoney);
    }

    [Fact]
    public async Task A_lobby_replaced_takes_the_refreshes_it_waited_for_with_it_and_its_new_socket_is_asked_from_then_on()
    {
        // The first sockets never answer a refresh and are closed after 300 ms — before the patience of 500 ms; their
        // reconnections answer every one.
        await using var server = await MisbehavingServer.StartAsync(
            answerPings: true, closeAfter: TimeSpan.FromMilliseconds(300), closeFirst: 6, answerFirstRefresh: false,
            taiXiu: (_, body) => Answer(body, bet => [Taken(bet)]));

        var report = await new LoadRun(Betting with { Reconnect = true, FinalHold = TimeSpan.FromSeconds(2), ReconnectPause = TimeSpan.FromMilliseconds(400), ReconnectSpread = TimeSpan.FromMilliseconds(200) },
            ConnectorTo(server.Server), TimeProvider.System).RunAsync(FakePlayers(3), Ct);

        // A crash takes the refreshes in flight with the sockets: none is a refresh the host left unanswered.
        Assert.Empty(report.Problems());
        Assert.Equal(0, report.Phases.Sum(p => p.TaiXiu.Refresh.Unanswered));
        Assert.True(report.Phases.Sum(p => p.TaiXiu.Refresh.Answered) > 0, "no refresh was answered after the reconnect");
    }

    [Fact]
    public async Task A_lobby_that_ended_is_asked_nothing_more_and_what_it_waited_for_is_not_left_unanswered()
    {
        // No refresh is ever answered, and the lobby sockets — only they — are closed after 300 ms, before the patience of
        // 500 ms. The minigame sockets bet on, and each bet taken would ask its player's lobby again.
        await using var server = await MisbehavingServer.StartAsync(
            answerPings: true, closeAfter: TimeSpan.FromMilliseconds(300), closeOnly: "cardgame", answerRefresh: false,
            taiXiu: (_, body) => Answer(body, bet => [Taken(bet)]));

        var report = await new LoadRun(Betting, ConnectorTo(server.Server), TimeProvider.System).RunAsync(FakePlayers(3), Ct);

        // The closes are the run's problems; the refreshes that went with the sockets are not the host's silence.
        Assert.Equal(new Dictionary<string, long> { ["closed:1012"] = 3, ["sockets.missing.at.end"] = 3 }, report.Problems());
        Assert.Equal(0, report.Phases.Sum(p => p.TaiXiu.Refresh.Unanswered));
        // Bets went on for more than a second after the lobbies ended; no refresh followed them there.
        var taken = report.Phases.Sum(p => p.TaiXiu.Taken);
        Assert.True(taken >= 50, $"only {taken} bets taken");
        Assert.True(server.Refreshes < taken / 2, $"{server.Refreshes} refreshes for {taken} bets taken, most of them after the lobbies had ended");
    }

    [Fact]
    public async Task Bunched_bets_all_go_in_the_last_stretch_of_the_window_and_are_as_many_as_spread_evenly()
    {
        long opened = 0;
        var arrivals = new ConcurrentBag<TimeSpan>();
        await using var server = await MisbehavingServer.StartAsync(answerPings: true, closeAfter: null, taiXiu: (_, body) =>
        {
            if (body["cmd"]!.GetValue<long>() == TaiXiuClassicWire.Subscribe)
            {
                Interlocked.CompareExchange(ref opened, Stopwatch.GetTimestamp(), 0);
            }
            else if (body["cmd"]!.GetValue<long>() == TaiXiuClassicWire.Bet)
            {
                arrivals.Add(Stopwatch.GetElapsedTime(Interlocked.Read(ref opened)));
            }

            return Answer(body, bet => [Taken(bet)]);
        });
        // A window of 1 s, its bets — 100 a second over it, a hundred in all — in its last 250 ms: 400 a second there.
        var options = Betting with
        {
            FinalHold = TimeSpan.FromSeconds(2),
            TaiXiu = Betting.TaiXiu with { BetsPerSecond = 100, BettingWindow = TimeSpan.FromSeconds(1), BunchLast = TimeSpan.FromMilliseconds(250) },
        };

        var report = await new LoadRun(options, ConnectorTo(server.Server), TimeProvider.System).RunAsync(FakePlayers(3), Ct);

        Assert.Empty(report.Problems());
        Assert.NotEmpty(arrivals);
        // None before the stretch began — 750 ms after the round's 1002, which followed the first subscription by less than
        // the 50 ms left here …
        Assert.True(arrivals.Min() >= TimeSpan.FromMilliseconds(700), $"a bet arrived {arrivals.Min().TotalMilliseconds:F0} ms into the window");
        // … and as many picks as the whole window owes, less what the scheduler's last ticks leave unsent: spread at the
        // window's own rate over the stretch, they would be twenty-five.
        Assert.InRange(report.Phases.Sum(p => p.TaiXiu.Sent + p.TaiXiu.Skipped), 60, 100);
        Assert.Equal(0.25, report.Settings.TaiXiu.BunchSeconds);
    }

    [Fact]
    public async Task A_snapshot_far_larger_than_a_clients_frame_is_read_and_its_round_bet_on_from_where_it_stands()
    {
        // No 1002: each subscription is answered with the snapshot of a round taking bets, 600 ms of its second gone — and
        // a hundred results: some five hundred values, where a client's frame may hold 64 (WireCodec.MaxNodes).
        var snapshot = SnapshotOf(TaiXiuPhase.Betting, results: 100);
        await using var server = await MisbehavingServer.StartAsync(answerPings: true, closeAfter: null, taiXiu: (_, body) =>
            body["cmd"]!.GetValue<long>() == TaiXiuClassicWire.Subscribe ? [TaiXiuClassicFrames.Snapshot(snapshot)] : Answer(body, bet => [Taken(bet)]));
        var options = Betting with { TaiXiu = Betting.TaiXiu with { BetsPerSecond = 100, BettingWindow = TimeSpan.FromSeconds(1) } };

        var report = await new LoadRun(options, ConnectorTo(server.Server), TimeProvider.System).RunAsync(FakePlayers(3), Ct);

        // Read — not dropped as a frame no decoder knows —, one a socket, none of them a second one.
        Assert.Empty(report.Problems());
        var taiXiu = report.Phases.Select(p => p.TaiXiu).ToArray();
        Assert.Equal(3, taiXiu.Sum(t => t.Snapshots));
        Assert.Equal(0, taiXiu.Sum(t => t.Resnapshots));
        Assert.Equal(0, taiXiu.Sum(t => t.Rounds));
        // Bet on at once, as a player who joins half-way bets — for the 400 ms the round has left: at 100 a second, forty
        // picks at most. What the round owed before the run knew of it is not sent after all: that would be a hundred.
        Assert.True(taiXiu.Sum(t => t.Taken) > 0, "no bet went to the round the snapshot showed");
        Assert.InRange(taiXiu.Sum(t => t.Sent + t.Skipped), 15, 40);
    }

    [Fact]
    public async Task A_snapshot_of_a_round_not_taking_bets_is_bet_on_by_nobody_and_one_sent_again_is_counted_apart()
    {
        // Twice to each socket: the second as the narrator sends it in place of the frames a socket fell behind on.
        var snapshot = SnapshotOf(TaiXiuPhase.Result, results: 1);
        await using var server = await MisbehavingServer.StartAsync(answerPings: true, closeAfter: null, taiXiu: (_, body) =>
            body["cmd"]!.GetValue<long>() == TaiXiuClassicWire.Subscribe ? [TaiXiuClassicFrames.Snapshot(snapshot), TaiXiuClassicFrames.Snapshot(snapshot)] : Answer(body, bet => [Taken(bet)]));

        var report = await new LoadRun(Betting, ConnectorTo(server.Server), TimeProvider.System).RunAsync(FakePlayers(3), Ct);

        Assert.Empty(report.Problems());
        Assert.Equal(6, report.Phases.Sum(p => p.TaiXiu.Snapshots));
        Assert.Equal(3, report.Phases.Sum(p => p.TaiXiu.Resnapshots));
        Assert.Equal(0, report.Phases.Sum(p => p.TaiXiu.Sent + p.TaiXiu.Skipped));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_frame_no_decoder_reads_is_a_problem_and_the_socket_reads_on(bool json)
    {
        await using var server = await MisbehavingServer.StartAsync(answerPings: true, closeAfter: null, taiXiu: (_, body) =>
            body["cmd"]!.GetValue<long>() == TaiXiuClassicWire.Subscribe ? [MisbehavingServer.Unreadable, TaiXiuClassicFrames.NewRound(MisbehavingRound)] : []);

        var report = await new LoadRun(Quick with { Json = json }, ConnectorTo(server.Server), TimeProvider.System).RunAsync(FakePlayers(3), Ct);

        // One a minigame socket: what the run could not read, it measured nothing of. The frame after it was read.
        Assert.Equal(new Dictionary<string, long> { ["frame.undecoded"] = 3 }, report.Problems());
        Assert.Equal(1, report.Phases.Sum(p => p.TaiXiu.Rounds));
        Assert.Equal(3, report.Phases.Sum(p => p.TaiXiu.NewRoundSpread.Count));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_socket_nobody_observes_keeps_a_frame_of_the_servers_size_for_whoever_waits_for_it(bool json)
    {
        // The decoder in full, not the observer's shortcut: it too reads frames of the server's size.
        var snapshot = SnapshotOf(TaiXiuPhase.Betting, results: 100);
        await using var server = await MisbehavingServer.StartAsync(answerPings: true, closeAfter: null, taiXiu: (_, _) => [TaiXiuClassicFrames.Snapshot(snapshot)]);
        await using var socket = await SimmsSocket.OpenAsync(ConnectorTo(server.Server), "/ws/minigame", json, Ct);
        await socket.SendAsync([1, "MiniGame", "", "", new JsonObject()], Ct);
        Assert.NotNull(await socket.WaitForAsync(f => f[0]!.GetValue<long>() == 1, TimeSpan.FromSeconds(5), Ct));

        await socket.SendAsync([6, TaiXiuClassicWire.Zone, TaiXiuClassicWire.Plugin, new JsonObject { ["cmd"] = TaiXiuClassicWire.Subscribe }], Ct);

        var frame = await socket.WaitForAsync(f => f[0]!.GetValue<long>() == 5, TimeSpan.FromSeconds(5), Ct);
        Assert.NotNull(frame);
        Assert.Equal(100, frame[1]!["htr"]!.AsArray().Count);
        Assert.Equal(0, socket.Undecoded);
    }

    [Fact]
    public async Task Picks_that_fall_on_a_socket_that_ended_are_skipped_and_say_nothing_of_the_hosts_answers()
    {
        // Every bet is taken; the minigame sockets — only they — are closed after 300 ms, and nothing reconnects. A run
        // that holds its picks skipped for pending bets to a quarter of all picks.
        await using var server = await MisbehavingServer.StartAsync(
            answerPings: true, closeAfter: TimeSpan.FromMilliseconds(300), closeOnly: "minigame", taiXiu: (_, body) => Answer(body, bet => [Taken(bet)]));
        var options = Betting with { TaiXiu = Betting.TaiXiu with { SkippedForPendingShare = 0.25 } };

        var report = await new LoadRun(options, ConnectorTo(server.Server), TimeProvider.System).RunAsync(FakePlayers(3), Ct);

        // Four picks in five found their bettor's socket gone: skipped, and no sign of a host slow to answer.
        var problems = report.Problems();
        Assert.Equal(3, problems.GetValueOrDefault("closed:1012"));
        Assert.False(problems.ContainsKey("taixiu.bet.skipped"), string.Join(", ", problems));
        var taiXiu = report.Phases.Select(p => p.TaiXiu).ToArray();
        Assert.True(taiXiu.Sum(t => t.Skipped) > 100, $"only {taiXiu.Sum(t => t.Skipped)} picks skipped");
        Assert.True(taiXiu.Sum(t => t.Skipped) > 2 * taiXiu.Sum(t => t.Sent), "most picks should have found their socket gone");
    }

    [Fact]
    public async Task A_bet_answered_after_the_patience_is_a_problem_when_its_answer_comes()
    {
        // Every answer of Tài Xỉu's waits 300 ms; a bet may wait 200.
        await using var server = await MisbehavingServer.StartAsync(
            answerPings: true, closeAfter: null, taiXiuDelay: TimeSpan.FromMilliseconds(300), taiXiu: (_, body) => Answer(body, bet => [Taken(bet)]));
        var options = Betting with
        {
            FinalHold = TimeSpan.FromSeconds(2.5),
            TaiXiu = Betting.TaiXiu with { BetsPerSecond = 20, AnswerPatience = TimeSpan.FromMilliseconds(200) },
        };

        var report = await new LoadRun(options, ConnectorTo(server.Server), TimeProvider.System).RunAsync(FakePlayers(3), Ct);

        // Told as it happens, bet by bet — not only by the bets still waiting when the run ends: a host that answers every
        // bet, late, leaves none unanswered to tell of it.
        var problems = report.Problems();
        var confirmed = report.Phases.Where(p => p.Name != "shutdown").Sum(p => p.TaiXiu.Confirm.Count);
        Assert.True(confirmed > 0, "no bet was answered");
        Assert.InRange(problems.GetValueOrDefault("taixiu.bet.late"), confirmed - 1, confirmed + 1);
        Assert.All(problems.Keys, problem => Assert.True(problem is "taixiu.bet.late" or "taixiu.bet.unanswered", problem));
        // Late, they are answers all the same.
        Assert.True(report.Phases.Sum(p => p.TaiXiu.Taken) > 0, "no late bet was counted taken");
    }

    [Theory]
    [InlineData(10, false)] // of 1,000 picks: one in a hundred, no more
    [InlineData(11, true)]
    public void Picks_skipped_for_bets_still_pending_are_a_problem_past_one_in_a_hundred(int skippedPending, bool problem)
    {
        var now = DateTimeOffset.UtcNow;
        var hold = new PhaseStats("hold-3", now);
        for (var bet = 0; bet < 1_000 - skippedPending; bet++)
        {
            hold.TaiXiu.Sent();
        }

        for (var pick = 0; pick < skippedPending; pick++)
        {
            hold.TaiXiu.Skipped(pending: true);
        }

        hold.End(now, sockets: 6, players: 3, reconnecting: 0);

        var problems = new LoadReport(now, now, SettingsHolding(DefaultSkippedShare), [hold.ToReport()], new Dictionary<long, long>(), CutShort: false).Problems();

        Assert.Equal(problem ? new Dictionary<string, long> { ["taixiu.bet.skipped"] = skippedPending } : [], problems);
        Assert.Equal(0.01, DefaultSkippedShare);
    }

    [Fact]
    public void Picks_skipped_because_their_socket_had_ended_are_no_sign_of_a_slow_host()
    {
        var now = DateTimeOffset.UtcNow;
        var hold = new PhaseStats("hold-3", now);
        hold.TaiXiu.Sent();
        for (var pick = 0; pick < 500; pick++)
        {
            hold.TaiXiu.Skipped(pending: false);
        }

        hold.End(now, sockets: 6, players: 3, reconnecting: 0);

        var report = new LoadReport(now, now, SettingsHolding(DefaultSkippedShare), [hold.ToReport()], new Dictionary<long, long>(), CutShort: false);

        Assert.Empty(report.Problems());
        Assert.Equal((500L, 0L), (report.Phases[0].TaiXiu.Skipped, report.Phases[0].TaiXiu.SkippedPending));
    }

    [Fact]
    public async Task Chat_lines_come_back_to_every_socket_watching_and_stay_within_the_hosts_budget_of_a_socket()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var players = await new Seeder(IdentityOver(db)).SeedAsync(3, 2, Ct);
        await using var host = new GameHostOver(db, new Dictionary<string, string>
        {
            [TaiXiuOptions.BettingSecondsKey] = "2",
            [TaiXiuOptions.PayingSecondsKey] = TaiXiuOptions.MinimumPayingSeconds.ToString(System.Globalization.CultureInfo.InvariantCulture),
        });
        // Twenty lines a second asked of two bettors' sockets, each allowed a line 3 s after it logged in and one every 3 s
        // from then: in a hold of 4 s, one each.
        var options = Betting with
        {
            FinalHold = TimeSpan.FromSeconds(4),
            TaiXiu = new TaiXiuLoadOptions { BetsPerSecond = 2, BettorEvery = 2, BettingWindow = TimeSpan.FromSeconds(1.5), ChatPerSecond = 20 },
        };

        var report = await new LoadRun(options, ConnectorTo(host.Server), TimeProvider.System).RunAsync(players, Ct);

        // No line refused "too fast": the run kept to the budget by itself, and skipped the picks that found no socket free.
        Assert.Empty(report.Problems());
        var chat = report.Phases.Select(p => p.TaiXiu.Chat).ToArray();
        var sent = chat.Sum(c => c.Sent);
        Assert.Equal(2, sent);
        Assert.True(chat.Sum(c => c.Skipped) > 20, "no pick was skipped for the budget");
        Assert.Equal(0, chat.Sum(c => c.Refused));
        // Each line the host wrote down was told to each of the three sockets watching — its writer's among them.
        Assert.Equal(sent, await db.ScalarAsync<long>("SELECT count(*) FROM game.chat_message"));
        Assert.Equal(3 * sent, chat.Sum(c => c.Received));
        Assert.Equal(20, report.Settings.TaiXiu.ChatPerSecond);
    }

    [Fact]
    public async Task The_refusal_of_a_chat_line_answers_no_bet_and_is_a_problem()
    {
        await using var server = await MisbehavingServer.StartAsync(answerPings: true, closeAfter: null, taiXiu: (_, body) =>
            body["cmd"]!.GetValue<long>() == TaiXiuClassicWire.Chat ? [Refusal(TaiXiuMessages.ChatTooFast)] : Answer(body, bet => [Taken(bet)]));
        var options = Betting with { TaiXiu = Betting.TaiXiu with { ChatPerSecond = 50, ChatInterval = TimeSpan.FromMilliseconds(100) } };

        var report = await new LoadRun(options, ConnectorTo(server.Server), TimeProvider.System).RunAsync(FakePlayers(3), Ct);

        // Taken as the answer to a bet, each would have been a refusal ("other") — and left that bet's own answer unmatched.
        var measured = report.Phases.Where(p => p.Name != "shutdown").Select(p => p.TaiXiu).ToArray();
        var refused = measured.Sum(t => t.Chat.Refused);
        Assert.True(refused > 0, "no chat line was refused");
        Assert.InRange(refused, measured.Sum(t => t.Chat.Sent) - 2, measured.Sum(t => t.Chat.Sent));
        var problems = report.Problems();
        Assert.Equal("taixiu.chat.refused", Assert.Single(problems.Keys));
        Assert.InRange(problems["taixiu.chat.refused"], refused - 1, refused + 1);
        Assert.Empty(measured.SelectMany(t => t.Refused));
        Assert.InRange(measured.Sum(t => t.Confirm.Count), measured.Sum(t => t.Taken) - 1, measured.Sum(t => t.Taken) + 1);
    }

    [Fact]
    public async Task A_hold_begins_once_every_player_of_its_step_is_in()
    {
        await using var server = await MisbehavingServer.StartAsync(answerPings: true, closeAfter: null);
        var connect = ConnectorTo(server.Server);
        SocketConnector slow = async (pathAndQuery, cancellationToken) =>
        {
            // Every opening takes 300 ms: a player is in 600 ms after it started.
            await Task.Delay(300, cancellationToken);
            return await connect(pathAndQuery, cancellationToken);
        };

        var report = await new LoadRun(Quick, slow, TimeProvider.System).RunAsync(FakePlayers(3), Ct);

        // The three players start within 30 ms; the ramp lasts until the last of them is in, and every login is the ramp's.
        // Begun as the last player started, the hold's first 600 ms were the logins — in its latencies.
        Assert.Empty(report.Problems());
        var ramp = report.Phases[0];
        var hold = report.Phases[1];
        Assert.Equal(("ramp-3", "hold-3"), (ramp.Name, hold.Name));
        // No longer either: not the 10 s a login may take.
        Assert.InRange((ramp.EndedAt - ramp.StartedAt)!.Value, TimeSpan.FromMilliseconds(550), TimeSpan.FromSeconds(5));
        Assert.Equal((6L, 0L), (ramp.LogIn.Count, hold.LogIn.Count));
        Assert.Equal((6L, 3L), (ramp.SocketsAtEnd, ramp.PlayersAtEnd));
    }

    [Fact]
    public void The_generators_reasons_are_read_from_the_hosts_own_words()
    {
        Assert.Equal(TaiXiuMessages.BettingClosed, TaiXiuLoadOptions.BettingClosed);
        Assert.Equal(TaiXiuMessages.ChatTooFast, TaiXiuLoadOptions.ChatTooFast);
        Assert.Equal(TaiXiuMessages.ChatTooLong, TaiXiuLoadOptions.ChatTooLong);
        Assert.Equal("closed", TaiXiuLoad.ReasonOf(TaiXiuMessages.BettingClosed));
        Assert.Equal("too-fast", TaiXiuLoad.ReasonOf(TaiXiuMessages.TooFast));
        Assert.Equal("busy", TaiXiuLoad.ReasonOf(TaiXiuMessages.Busy));
        Assert.Equal("funds", TaiXiuLoad.ReasonOf(TaiXiuMessages.InsufficientFunds));
        Assert.Equal("other-side", TaiXiuLoad.ReasonOf(TaiXiuMessages.OtherSide));
        Assert.Equal("session-ended", TaiXiuLoad.ReasonOf(TaiXiuMessages.SessionEnded));
        Assert.Equal("below-minimum", TaiXiuLoad.ReasonOf(TaiXiuMessages.BelowMinimum(TaiXiuOptions.DefaultMinimumStake)));
        Assert.Equal("other", TaiXiuLoad.ReasonOf(TaiXiuMessages.InvalidBet));
        // The notice of a refunded round is told apart by how it begins; no refusal begins so.
        Assert.StartsWith(TaiXiuLoad.NoticePrefix, TaiXiuMessages.Voided(MisbehavingRound), StringComparison.Ordinal);
        Assert.All(
            new[] { TaiXiuMessages.BettingClosed, TaiXiuMessages.TooFast, TaiXiuMessages.Busy, TaiXiuMessages.InsufficientFunds, TaiXiuMessages.OtherSide, TaiXiuMessages.SessionEnded, TaiXiuMessages.InvalidBet, TaiXiuMessages.BelowMinimum(1) },
            refusal => Assert.False(refusal.StartsWith(TaiXiuLoad.NoticePrefix, StringComparison.Ordinal), refusal));
    }

    /// <summary>
    /// The misbehaving server's Tài Xỉu: a subscription (1005) is answered with the 1002 of <paramref name="sid"/>
    /// (<see cref="MisbehavingRound"/> unless told); a bet with what <paramref name="bet"/> returns for it.
    /// </summary>
    private static IEnumerable<JsonArray> Answer(JsonObject body, Func<JsonObject, IEnumerable<JsonArray>> bet, long sid = MisbehavingRound) =>
        body["cmd"]!.GetValue<long>() switch
        {
            TaiXiuClassicWire.Subscribe => [[5, new JsonObject { ["cmd"] = TaiXiuClassicWire.NewRound, ["sid"] = sid }]],
            TaiXiuClassicWire.Bet => bet(body),
            _ => [],
        };

    private static JsonArray Taken(JsonObject bet) =>
        [5, new JsonObject { ["cmd"] = TaiXiuClassicWire.Bet, ["aid"] = TaiXiuClassicWire.Asset, ["eid"] = bet["eid"]!.GetValue<long>(), ["tB"] = 0, ["tEB"] = 0, ["tU"] = 1 }];

    private static JsonArray Refusal(string message) => [5, new JsonObject { ["cmd"] = TaiXiuClassicWire.Error, ["mgs"] = message }];

    /// <summary>
    /// A 1005 of <see cref="MisbehavingRound"/> in <paramref name="phase"/>, 400 ms left of it — of a betting time of 1 s —
    /// with as many past results as told.
    /// </summary>
    private static TaiXiuSnapshot SnapshotOf(TaiXiuPhase phase, int results) => new(
        MisbehavingRound, phase, RemainingMilliseconds: 400, BettingMilliseconds: 1_000, PayingMilliseconds: 7_000,
        [.. Enumerable.Range(1, results).Select(sid => new TaiXiuPastResult(sid, 1, 2, 3))],
        new TaiXiuSideTotals(0, 0), new TaiXiuSideTotals(0, 0), Own: null, Chat: []);

    /// <summary>The settings of a report whose run held its skipped picks to <paramref name="skippedShare"/> of all picks.</summary>
    private static LoadReportSettings SettingsHolding(double skippedShare) => new(
        [3], RampPerSecond: 100, TimeSpan.Zero, TimeSpan.Zero, Json: false, MiniGame: true, TimeSpan.Zero, Reconnect: false,
        new TaiXiuLoadSettings(
            BetsPerSecond: 100, BettorEvery: 2, Bettors: 2, WindowSeconds: 45, BunchSeconds: 0, RefreshMoney: true, ChatPerSecond: 0, skippedShare,
            TaiXiuLoadOptions.MinStake, TaiXiuLoadOptions.MaxStake));

    /// <summary>A send to a peer that stopped reading: it waits until cancelled.</summary>
    private static Task Hang(CancellationToken cancellationToken) => Task.Delay(Timeout.Infinite, cancellationToken);

    /// <summary>
    /// A real socket whose bets — once <c>claim</c> made it the one (on its first) — never reach the wire: each send is
    /// <c>failure</c> instead. Everything else it sends goes through.
    /// </summary>
    private sealed class FailingBetsWebSocket(WebSocket inner, Func<bool> claim, Func<CancellationToken, Task> failure) : WebSocket
    {
        private int _fails = -1;

        public override WebSocketCloseStatus? CloseStatus => inner.CloseStatus;

        public override string? CloseStatusDescription => inner.CloseStatusDescription;

        public override WebSocketState State => inner.State;

        public override string? SubProtocol => inner.SubProtocol;

        public override void Abort() => inner.Abort();

        public override Task CloseAsync(WebSocketCloseStatus closeStatus, string? statusDescription, CancellationToken cancellationToken) =>
            inner.CloseAsync(closeStatus, statusDescription, cancellationToken);

        public override Task CloseOutputAsync(WebSocketCloseStatus closeStatus, string? statusDescription, CancellationToken cancellationToken) =>
            inner.CloseOutputAsync(closeStatus, statusDescription, cancellationToken);

        public override void Dispose() => inner.Dispose();

        public override Task<WebSocketReceiveResult> ReceiveAsync(ArraySegment<byte> buffer, CancellationToken cancellationToken) =>
            inner.ReceiveAsync(buffer, cancellationToken);

        public override ValueTask<ValueWebSocketReceiveResult> ReceiveAsync(Memory<byte> buffer, CancellationToken cancellationToken) =>
            inner.ReceiveAsync(buffer, cancellationToken);

        public override Task SendAsync(ArraySegment<byte> buffer, WebSocketMessageType messageType, bool endOfMessage, CancellationToken cancellationToken) =>
            Fails(buffer, messageType) ? failure(cancellationToken) : inner.SendAsync(buffer, messageType, endOfMessage, cancellationToken);

        public override ValueTask SendAsync(ReadOnlyMemory<byte> buffer, WebSocketMessageType messageType, bool endOfMessage, CancellationToken cancellationToken) =>
            Fails(buffer, messageType) ? new ValueTask(failure(cancellationToken)) : inner.SendAsync(buffer, messageType, endOfMessage, cancellationToken);

        private bool Fails(ReadOnlyMemory<byte> bytes, WebSocketMessageType type)
        {
            var frame = type == WebSocketMessageType.Text ? WireCodec.DecodeJson(bytes) : WireCodec.DecodeMessagePack(bytes);
            var bet = frame is JsonArray { Count: 4 } array && array[2] is JsonValue plugin && plugin.TryGetValue<string>(out var name)
                && name == TaiXiuClassicWire.Plugin && array[3]?["cmd"] is JsonValue cmd && cmd.TryGetValue<long>(out var command) && command == TaiXiuClassicWire.Bet;
            if (bet && Volatile.Read(ref _fails) == -1)
            {
                Volatile.Write(ref _fails, claim() ? 1 : 0);
            }

            return bet && Volatile.Read(ref _fails) == 1;
        }
    }
}
