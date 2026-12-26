using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Platform.Api.Dialects.SimmsJson;
using Platform.Core.Identity;
using Platform.Core.Time;
using Platform.Infrastructure.Hosting;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Identity.Tests;

/// <summary>
/// Tài Xỉu's ranking on the generation-B clients (Pha 3, C7c; docs/cong/go88/HOP-DONG-TAI-XIU.md §6) through the real API of a hitclub
/// portal, on a real database: <c>GET {rankingConfig.urlRanking}top/vgmn_100/{daily|weekly}/win</c> and
/// <c>top-jp/vgmn_100/{daily|weekly}</c>, the session in X-TOKEN, as T611/PopupXepHangGame sends them. The day and the week are the
/// business ones: rows laid at each bound's first second and at the second before it. Every key as ItemPoint reads it, every number against
/// the rows written, and a player named by its display name alone.
/// </summary>
public sealed partial class GenBTaiXiuRankingTests(PostgresFixture fixture)
{
    private const string Password = "secret123";

    /// <summary>More rounds than one read of the net winnings takes (TaiXiuRankingWeek.RoundsPerRead, 1,000): the sum spans reads.</summary>
    private const int ManyRounds = 1_050;

    private static readonly BusinessCalendar Calendar = BusinessCalendar.FromTimeZoneId(BusinessCalendar.DefaultTimeZoneId);

    /// <summary>A reply written again with nothing escaped that need not be: what a login name would read as.</summary>
    private static readonly JsonSerializerOptions Unescaped = new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_wins_tab_is_each_players_net_of_the_business_day_or_week_by_display_name_the_most_first_above_zero_only()
    {
        // The API's clock is held at the real now: a pinned date would be a time bomb against the database's own (the rows are laid
        // around the bounds of today and of this week, whatever day it is).
        var now = TimeProvider.System.GetUtcNow();
        var bounds = Bounds.Of(now);
        await using var api = await ApiAsync(new HeldClock(now));
        var client = api.CreateClient();
        var a = await SignUpAsync(api, "rankwin01", "rankshoww1");
        var b = await SignUpAsync(api, "rankwin02", "rankshoww2");
        var c = await SignUpAsync(api, "rankwin03", "rankshoww3");
        var d = await SignUpAsync(api, "rankwin04", "rankshoww4");
        var e = await SignUpAsync(api, "rankwin05", "rankshoww5");
        var f = await SignUpAsync(api, "rankwin06", "rankshoww6");
        var g = await SignUpAsync(api, "rankwin07", "rankshoww7");
        var h = await SignUpAsync(api, "rankwin08", "rankshoww8");

        // One round each, settled at:
        Round[] rounds =
        [
            new(a.PlayerId, bounds.WeekStart, 1_000), // the week's first second (Monday 00:00 in Vietnam, Sunday 17:00 UTC)
            new(b.PlayerId, bounds.WeekStart.AddSeconds(-1), 5_000), // the last second of the week before (Sunday 23:59:59)
            new(c.PlayerId, bounds.NextWeekStart, 7_000), // the next week's first second
            new(a.PlayerId, bounds.Midday, 500),
            new(d.PlayerId, bounds.Midday, -300), // a loss: no row
            new(e.PlayerId, bounds.Midday, 0), // even: no row
            new(f.PlayerId, bounds.DayStart.AddSeconds(-1), 2_000), // yesterday's last second: this week's, unless today is a Monday
            new(g.PlayerId, bounds.DayStart, 500), // today's first second
            new(c.PlayerId, bounds.NextDayStart, 9_000), // tomorrow's first second: in no board before tomorrow
        ];
        // And H's 1,050 rounds of +10 today: a ranking read in one go of 1,000 rounds would show 10,000.
        Round[] many = [.. Enumerable.Repeat(new Round(h.PlayerId, bounds.Midday, 10), ManyRounds)];
        await LayRoundsAsync(api.Db, [.. rounds, .. many]);
        var names = new Dictionary<long, string>
        {
            [a.PlayerId] = "rankshoww1", [b.PlayerId] = "rankshoww2", [c.PlayerId] = "rankshoww3", [d.PlayerId] = "rankshoww4",
            [e.PlayerId] = "rankshoww5", [f.PlayerId] = "rankshoww6", [g.PlayerId] = "rankshoww7", [h.PlayerId] = "rankshoww8",
        };
        var raws = new List<string>();

        var (daily, dailyRaw) = await RankingAsync(client, a.Session, "top/vgmn_100/daily/win");
        var (weekly, weeklyRaw) = await RankingAsync(client, a.Session, "top/vgmn_100/weekly/win");
        raws.AddRange([dailyRaw, weeklyRaw]);

        var expectedDaily = Expected([.. rounds, .. many], bounds.DayStart, bounds.NextDayStart, names);
        var expectedWeekly = Expected([.. rounds, .. many], bounds.WeekStart, bounds.NextDayStart, names);
        AssertRanking(daily, expectedDaily);
        AssertRanking(weekly, expectedWeekly);
        // What the bounds must have done, whatever day it is: H's 10,500 summed over two reads; A's week holds its first second; B's
        // last second of the week before and C's next week are in neither; D's loss and E's even day are not rows.
        Assert.Contains((h.PlayerId, "rankshoww8", 10_500L), expectedDaily);
        Assert.Contains(expectedWeekly, row => row.PlayerId == a.PlayerId && row.Net >= 1_500);
        Assert.Contains(expectedDaily, row => row.PlayerId == g.PlayerId);
        Assert.DoesNotContain(expectedWeekly, row => row.PlayerId == b.PlayerId || row.PlayerId == c.PlayerId || row.PlayerId == d.PlayerId || row.PlayerId == e.PlayerId);
        Assert.DoesNotContain(expectedDaily, row => row.PlayerId == b.PlayerId || row.PlayerId == c.PlayerId || row.PlayerId == f.PlayerId);

        // A round settled since is in the next ask, day and week: the boards in memory add it (none of the rounds above read again).
        await LayRoundsAsync(api.Db, [new(d.PlayerId, now, 20_000)], firstSid: 50_000);
        var (after, afterRaw) = await RankingAsync(client, a.Session, "top/vgmn_100/daily/win");
        var (afterWeek, afterWeekRaw) = await RankingAsync(client, a.Session, "top/vgmn_100/weekly/win");
        raws.AddRange([afterRaw, afterWeekRaw]);
        Round[] all = [.. rounds, .. many, new(d.PlayerId, now, 20_000)];
        AssertRanking(after, Expected(all, bounds.DayStart, bounds.NextDayStart, names));
        AssertRanking(afterWeek, Expected(all, bounds.WeekStart, bounds.NextDayStart, names));

        // What the client never asks, or a game served elsewhere: an empty list. (vgmn_101 is Tài Xỉu MD5's, served since the lane's M3c:
        // its own test below.)
        foreach (var path in new[] { "top/vgmn_100/monthly/win", "top/vgmn_206/weekly/win", "top/vgmn_199/weekly/win", "top-jp/vgmn_206/daily" })
        {
            var (empty, emptyRaw) = await RankingAsync(client, a.Session, path);
            raws.Add(emptyRaw);
            AssertRanking(empty);
        }

        AssertNoLoginName(raws, "rankwin01", "rankwin02", "rankwin03", "rankwin04", "rankwin05", "rankwin06", "rankwin07", "rankwin08");
    }

    [Fact]
    public async Task The_jackpot_tab_is_what_each_name_took_of_the_pops_of_the_business_day_or_week_the_most_first()
    {
        var now = TimeProvider.System.GetUtcNow();
        var bounds = Bounds.Of(now);
        await using var api = await ApiAsync(new HeldClock(now));
        var client = api.CreateClient();
        var a = await SignUpAsync(api, "rankjp01", "rankshowj1");
        var b = await SignUpAsync(api, "rankjp02", "rankshowj2");
        var harness = await SignUpAsync(api, "e2e000000777", "rankshowj9");
        await using (var mark = api.Db.Admin.CreateCommand($"UPDATE identity.player SET is_test_account = true WHERE id = {harness.PlayerId}"))
        {
            Assert.Equal(1, await mark.ExecuteNonQueryAsync(Ct));
        }

        // Pops decided at the bounds, each shared: A and a name of the crowd (no account) at the week's first second; B at the second
        // before it; A at the next week's first second; A, B and the harness's account today; B yesterday's last second; A a pop of
        // another game (Bầu Cua's 16) today; and an ask cancelled today, which paid nothing.
        Pop[] pops =
        [
            new(100, bounds.WeekStart, 2, [(a.PlayerId, "rankshowj1", 1_000), (900_000_001, "mottenday", 3_000)]),
            new(100, bounds.WeekStart.AddSeconds(-1), 2, [(b.PlayerId, "rankshowj2", 50_000)]),
            new(100, bounds.NextWeekStart, 2, [(a.PlayerId, "rankshowj1", 70_000)]),
            new(100, bounds.Midday, 2, [(a.PlayerId, "rankshowj1", 400), (b.PlayerId, "rankshowj2", 600), (harness.PlayerId, "rankshowj9", 90_000)]),
            new(100, bounds.DayStart.AddSeconds(-1), 2, [(b.PlayerId, "rankshowj2", 2_000)]),
            new(16, bounds.Midday, 2, [(a.PlayerId, "rankshowj1", 80_000)]),
            new(100, bounds.Midday, 3, []),
        ];
        await LayPopsAsync(api.Db, pops);
        var raws = new List<string>();

        var (daily, dailyRaw) = await RankingAsync(client, a.Session, "top-jp/vgmn_100/daily");
        var (weekly, weeklyRaw) = await RankingAsync(client, a.Session, "top-jp/vgmn_100/weekly");
        raws.AddRange([dailyRaw, weeklyRaw]);

        var expectedDaily = ExpectedShares(pops, bounds.DayStart, bounds.NextDayStart, harness.PlayerId);
        var expectedWeekly = ExpectedShares(pops, bounds.WeekStart, bounds.NextWeekStart, harness.PlayerId);
        AssertRanking(daily, expectedDaily);
        AssertRanking(weekly, expectedWeekly);
        // What the bounds must have done, whatever day it is. Today: B 600, A 400 at least — the harness's 90,000 in nobody's ranking,
        // Bầu Cua's pop not Tài Xỉu's, the cancelled ask nothing. This week: the crowd name's 3,000 and A's 1,400 from the first second on;
        // B's 600, and its 2,000 of yesterday's last second unless today is a Monday; nothing of the week before or of the next.
        Assert.Contains((b.PlayerId, "rankshowj2", 600L), expectedDaily);
        Assert.Contains((900_000_001L, "mottenday", 3_000L), expectedWeekly);
        Assert.Contains((a.PlayerId, "rankshowj1", 1_400L), expectedWeekly);
        Assert.Contains((b.PlayerId, "rankshowj2", bounds.DayStart == bounds.WeekStart ? 600L : 2_600L), expectedWeekly);
        Assert.Equal(3, expectedWeekly.Length);

        AssertNoLoginName(raws, "rankjp01", "rankjp02", "e2e000000777");
    }

    /// <summary>
    /// Tài Xỉu MD5's ranking (<c>top/vgmn_101/…</c>; HOP-DONG-TAI-XIU-MD5.md §8, the lane's M3c): "Tổng thắng" from the rounds of 2100 alone,
    /// as Tài Xỉu's from 100's — neither version's rounds count in the other's. No jackpot: its jackpot tab is empty.
    /// </summary>
    [Fact]
    public async Task Tai_xiu_md5_s_wins_tab_is_its_own_rounds_nets_and_its_jackpot_tab_is_empty()
    {
        var now = TimeProvider.System.GetUtcNow();
        var bounds = Bounds.Of(now);
        await using var api = await ApiAsync(new HeldClock(now));
        var client = api.CreateClient();
        var a = await SignUpAsync(api, "rankmd01", "rankshowm1");
        var b = await SignUpAsync(api, "rankmd02", "rankshowm2");
        var c = await SignUpAsync(api, "rankmd03", "rankshowm3");
        var d = await SignUpAsync(api, "rankmd04", "rankshowm4");
        var e = await SignUpAsync(api, "rankmd05", "rankshowm5");

        Round[] rounds =
        [
            new(a.PlayerId, bounds.Midday, 5_000, Md5),
            new(b.PlayerId, bounds.Midday, 3_000, Md5),
            new(b.PlayerId, bounds.Midday, -1_000, Md5),
            new(c.PlayerId, bounds.Midday, -800, Md5), // a loss: no row
            new(e.PlayerId, bounds.DayStart.AddSeconds(-1), 4_000, Md5), // yesterday's last second: this week's, unless today is a Monday
            new(a.PlayerId, bounds.Midday, 50_000), // Tài Xỉu 100's
            new(d.PlayerId, bounds.Midday, 7_000), // Tài Xỉu 100's
        ];
        await LayRoundsAsync(api.Db, rounds);
        var names = new Dictionary<long, string>
        {
            [a.PlayerId] = "rankshowm1", [b.PlayerId] = "rankshowm2", [c.PlayerId] = "rankshowm3", [d.PlayerId] = "rankshowm4",
            [e.PlayerId] = "rankshowm5",
        };
        var raws = new List<string>();

        var (daily, dailyRaw) = await RankingAsync(client, a.Session, "top/vgmn_101/daily/win");
        var (weekly, weeklyRaw) = await RankingAsync(client, a.Session, "top/vgmn_101/weekly/win");
        var (classic, classicRaw) = await RankingAsync(client, a.Session, "top/vgmn_100/daily/win");
        var (jackpots, jackpotsRaw) = await RankingAsync(client, a.Session, "top-jp/vgmn_101/weekly");
        raws.AddRange([dailyRaw, weeklyRaw, classicRaw, jackpotsRaw]);

        var expectedDaily = Expected(rounds, bounds.DayStart, bounds.NextDayStart, names, Md5);
        AssertRanking(daily, expectedDaily);
        AssertRanking(weekly, Expected(rounds, bounds.WeekStart, bounds.NextWeekStart, names, Md5));
        AssertRanking(classic, Expected(rounds, bounds.DayStart, bounds.NextDayStart, names));
        AssertRanking(jackpots);
        // Whatever day it is: A's 5,000 of MD5 alone (its 50,000 is 100's), B's two rounds summed, C's loss not a row.
        Assert.Equal([(a.PlayerId, "rankshowm1", 5_000L), (b.PlayerId, "rankshowm2", 2_000L)], expectedDaily);

        AssertNoLoginName(raws, "rankmd01", "rankmd02", "rankmd03", "rankmd04", "rankmd05");
    }

    [Fact]
    public async Task The_ranking_without_a_session_is_a_401_with_no_row()
    {
        await using var api = await ApiAsync(null);
        var client = api.CreateClient();

        foreach (var path in new[] { "top/vgmn_100/daily/win", "top-jp/vgmn_100/weekly" })
        {
            foreach (var session in new[] { null, "not-a-session" })
            {
                var (reply, _) = await RankingAsync(client, session, path);
                var root = reply.RootElement;
                AssertKeys(root, "status", "code", "message");
                Assert.Equal(401, root.GetProperty("code").GetInt32());
            }
        }
    }

    [Fact]
    public async Task The_profile_names_the_ranking_root_and_each_tab_answers_under_it()
    {
        await using var api = await ApiAsync(null);
        var client = api.CreateClient();
        var me = await SignUpAsync(api, "rankprof01", "rankshowp1");

        using var profile = await ReadAsync(await client.GetAsync(new Uri("/8go88?key=1765600000000", UriKind.Relative), Ct));
        var ranking = profile.RootElement.GetProperty("rankingConfig");
        AssertKeys(ranking, "urlRanking");
        var root = new Uri(ranking.GetProperty("urlRanking").GetString()!);
        // The client appends to it (PXH:417-425): the root ends with its slash.
        Assert.EndsWith("/", root.AbsolutePath, StringComparison.Ordinal);

        foreach (var tab in new[] { "top/vgmn_100/weekly/win", "top/vgmn_100/daily/win", "top-jp/vgmn_100/weekly", "top-jp/vgmn_100/daily" })
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(root.AbsolutePath + tab, UriKind.Relative));
            request.Headers.TryAddWithoutValidation("X-TOKEN", me.Session);
            using var reply = await ReadAsync(await client.SendAsync(request, Ct));
            AssertRanking(reply);
        }
    }

    /// <summary>A ranking of exactly these rows, in this order: every key as ItemPoint reads it, and no <c>date</c>, <c>next</c>, <c>prev</c> or <c>event</c>.</summary>
    private static void AssertRanking(JsonDocument reply, params (long PlayerId, string DisplayName, long Net)[] expected)
    {
        var root = reply.RootElement;
        AssertKeys(root, "status", "code", "message", "data");
        Assert.Equal("OK", root.GetProperty("status").GetString());
        Assert.Equal(200, root.GetProperty("code").GetInt32());
        var rows = root.GetProperty("data").EnumerateArray().ToList();
        Assert.Equal(expected.Length, rows.Count);
        for (var i = 0; i < rows.Count; i++)
        {
            AssertKeys(rows[i], "uid", "username", "fullname", "game_winlost");
            Assert.Equal(expected[i].PlayerId.ToString(CultureInfo.InvariantCulture), rows[i].GetProperty("uid").GetString());
            Assert.Equal(expected[i].DisplayName, rows[i].GetProperty("username").GetString());
            Assert.Equal(expected[i].DisplayName, rows[i].GetProperty("fullname").GetString());
            Assert.Equal(expected[i].Net, rows[i].GetProperty("game_winlost").GetInt64());
        }
    }

    /// <summary>
    /// What the wins tab must show of <paramref name="rounds"/> between the bounds: each player's nets summed, above 0, the most first, ties by
    /// the lower id, 20 at most.
    /// </summary>
    private static (long PlayerId, string DisplayName, long Net)[] Expected(
        IEnumerable<Round> rounds, DateTimeOffset from, DateTimeOffset until, Dictionary<long, string> names, short game = Classic) =>
        [.. rounds.Where(round => round.GameId == game && round.SettledAt >= from && round.SettledAt < until)
            .GroupBy(round => round.PlayerId)
            .Select(player => (PlayerId: player.Key, DisplayName: names[player.Key], Net: player.Sum(round => round.Net)))
            .Where(row => row.Net > 0)
            .OrderByDescending(row => row.Net)
            .ThenBy(row => row.PlayerId)
            .Take(20)];

    /// <summary>
    /// What the jackpot tab must show of <paramref name="pops"/> decided between the bounds: Tài Xỉu's popped ones, each name's shares
    /// summed — but the harness's account —, above 0, the most first, ties by the lower id.
    /// </summary>
    private static (long PlayerId, string DisplayName, long Net)[] ExpectedShares(
        IEnumerable<Pop> pops, DateTimeOffset from, DateTimeOffset until, long harness) =>
        [.. pops.Where(pop => pop.GameId == 100 && pop.Status == 2 && pop.DecidedAt >= from && pop.DecidedAt < until)
            .SelectMany(pop => pop.Shares)
            .Where(share => share.PlayerId != harness)
            .GroupBy(share => (share.PlayerId, share.Name))
            .Select(name => (name.Key.PlayerId, DisplayName: name.Key.Name, Net: name.Sum(share => share.Won)))
            .Where(row => row.Net > 0)
            .OrderByDescending(row => row.Net)
            .ThenBy(row => row.PlayerId)
            .Take(20)];

    /// <summary>
    /// 🔴 No login name at any byte of any reply: the ranking is every player's, so a player is its display name alone. Each reply is searched
    /// as it came, and JSON-unescaped; the list is not empty, so the search saw them.
    /// </summary>
    private static void AssertNoLoginName(IReadOnlyList<string> raws, params string[] usernames)
    {
        Assert.NotEmpty(raws);
        foreach (var raw in raws)
        {
            var unescaped = JsonSerializer.Serialize(JsonDocument.Parse(raw).RootElement, Unescaped);
            foreach (var username in usernames)
            {
                Assert.DoesNotContain(username, raw, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain(username, unescaped, StringComparison.OrdinalIgnoreCase);
            }
        }
    }

    /// <summary>As PopupXepHangGame.requestRanking sends it: urlRanking, then the tab's path; GET, the session in X-TOKEN when there is one.</summary>
    private static async Task<(JsonDocument Reply, string Raw)> RankingAsync(HttpClient client, string? session, string tab)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri("/api/history/ranking/" + tab, UriKind.Relative));
        if (session is not null)
        {
            request.Headers.TryAddWithoutValidation("X-TOKEN", session);
        }

        return await ReadRawAsync(await client.SendAsync(request, Ct));
    }

    /// <summary>
    /// Tài Xỉu rounds laid as they ended — one player each, a stake of 1,000, its net in the payout —, in one transaction with the triggers
    /// off (as GenBBetHistoryTests lays them): a position is only ever inserted into an open round, and these are past.
    /// </summary>
    private static async Task LayRoundsAsync(TestDatabase db, IReadOnlyList<Round> rounds, int firstSid = 10_000)
    {
        var sql = new StringBuilder();
        for (var i = 0; i < rounds.Count; i++)
        {
            var (id, settled, opens) = (firstSid + i, Text(rounds[i].SettledAt), Text(rounds[i].SettledAt.AddSeconds(-60)));
            var closes = Text(rounds[i].SettledAt.AddSeconds(-10));
            sql.Append(CultureInfo.InvariantCulture, $"""
                INSERT INTO game.round (id, game_id, sid, status, bet_ms, pay_ms, rake_bp, min_stake, opens_at, closes_at, closed_at, settled_at,
                                        die1, die2, die3, matched) OVERRIDING SYSTEM VALUE
                VALUES ({id}, {rounds[i].GameId}, {id}, 3, 50000, 10000, 100, 1000, '{opens}', '{closes}', '{closes}', '{settled}', 1, 2, 3, 0);
                INSERT INTO game.round_player (round_id, player_id, side, stake, bets, refund, payout, rake, placed_at)
                VALUES ({id}, {rounds[i].PlayerId}, 1, 1000, 1, 0, {1_000 + rounds[i].Net}, 0, '{opens}');

                """);
        }

        await ReplicaAsync(db, sql.ToString());
    }

    /// <summary>Pops laid as they were decided, with their shares (wallet: every name with an account).</summary>
    private static async Task LayPopsAsync(TestDatabase db, IReadOnlyList<Pop> pops)
    {
        var sql = new StringBuilder();
        for (var i = 0; i < pops.Count; i++)
        {
            var (id, pop) = (20_000 + i, pops[i]);
            var (asked, decided) = (Text(pop.DecidedAt.AddSeconds(-20)), Text(pop.DecidedAt));
            var outcome = pop.Status == 2
                ? $"NULL, {pop.Shares.Sum(share => share.Won)}, ARRAY[6, 6, 6]::smallint[]"
                : "'cancelled by the tests', NULL, NULL";
            sql.Append(CultureInfo.InvariantCulture, $"""
                INSERT INTO game.jackpot_pop (id, game_id, round_id, gn, gate, asked_at, asked_by, status, decided_at, reason, amount, results)
                OVERRIDING SYSTEM VALUE
                VALUES ({id}, {pop.GameId}, {id}, {id}, 1, '{asked}', 'the tests', {pop.Status}, '{decided}', {outcome});

                """);
            foreach (var (player, name, won) in pop.Shares)
            {
                sql.Append(CultureInfo.InvariantCulture, $"""
                    INSERT INTO game.jackpot_share (pop_id, player_id, display_name, stake, won, wallet)
                    VALUES ({id}, {player}, '{name}', 1000, {won}, {player < 900_000_000});

                    """);
            }
        }

        await ReplicaAsync(db, sql.ToString());
    }

    private static async Task ReplicaAsync(TestDatabase db, string sql)
    {
        await using var connection = await db.Admin.OpenConnectionAsync(Ct);
        await using var transaction = await connection.BeginTransactionAsync(Ct);
        await using (var replica = new NpgsqlCommand("SET LOCAL session_replication_role = replica", connection, transaction))
        {
            await replica.ExecuteNonQueryAsync(Ct);
        }

        await using (var command = new NpgsqlCommand(sql, connection, transaction))
        {
            await command.ExecuteNonQueryAsync(Ct);
        }

        await transaction.CommitAsync(Ct);
    }

    private static string Text(DateTimeOffset at) => at.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ss.ffffffZ", CultureInfo.InvariantCulture);

    private async Task<ApiOverDatabase> ApiAsync(TimeProvider? clock) =>
        new(
            await fixture.CreateDatabaseAsync(),
            null,
            new Dictionary<string, string?> { [Portal.ConfigurationKey] = "hitclub", ["Identity:RegistrationOpen"] = "false" },
            s =>
            {
                s.AddSingleton<IPortalStampReader>(new HitclubStamp());
                // The tests lay rounds of days gone by after the API started: a day its warm-up had read would be closed by then.
                Assert.True(s.Remove(s.Single(service => service.ImplementationType == typeof(RankingWarmup))));
                if (clock is not null)
                {
                    s.AddSingleton(clock);
                }
            });

    /// <summary>A player and its session: what login hands the client as <c>session_id</c>, the login's refresh token.</summary>
    private static async Task<(long PlayerId, string Session)> SignUpAsync(ApiOverDatabase api, string username, string displayName)
    {
        var signedUp = await api.Services.GetRequiredService<IIdentityService>()
            .SignUpAsync(new SignupRequest(username, Password, displayName, null, new ClientInfo(null, null, null, null)), Ct);
        var signedIn = signedUp.Value ?? throw new InvalidOperationException(signedUp.Error!.Message);
        return (signedIn.PlayerId, signedIn.Tokens.RefreshToken);
    }

    /// <summary>Exactly these keys, spelled exactly so: a renamed or extra key fails here, not in the client.</summary>
    private static void AssertKeys(JsonElement element, params string[] keys) =>
        Assert.Equal(keys.Order(StringComparer.Ordinal), element.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal));

    private static async Task<JsonDocument> ReadAsync(HttpResponseMessage response) => (await ReadRawAsync(response)).Reply;

    private static async Task<(JsonDocument Reply, string Raw)> ReadRawAsync(HttpResponseMessage response)
    {
        using (response)
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal("no-store", response.Headers.CacheControl?.ToString());
            Assert.Equal("application/json; charset=utf-8", response.Content.Headers.ContentType?.ToString());
            var raw = await response.Content.ReadAsStringAsync(Ct);
            return (JsonDocument.Parse(raw), raw);
        }
    }

    /// <summary>A Tài Xỉu round of one player: when it was settled, and what the player won or lost in it.</summary>
    /// <summary>Tài Xỉu 100 and Tài Xỉu MD5: the games whose rounds are laid.</summary>
    private const short Classic = 100;
    private const short Md5 = 2100;

    private sealed record Round(long PlayerId, DateTimeOffset SettledAt, long Net, short GameId = Classic);

    /// <summary>A pop of <paramref name="GameId"/> decided at <paramref name="DecidedAt"/>: popped (2) with its shares, or cancelled (3).</summary>
    private sealed record Pop(short GameId, DateTimeOffset DecidedAt, short Status, (long PlayerId, string Name, long Won)[] Shares);

    /// <summary>
    /// The business bounds around <c>now</c>: today's and this week's starts, the next ones, and an instant of today before now.
    /// </summary>
    private sealed record Bounds(DateTimeOffset DayStart, DateTimeOffset NextDayStart, DateTimeOffset WeekStart, DateTimeOffset NextWeekStart, DateTimeOffset Midday)
    {
        public static Bounds Of(DateTimeOffset now)
        {
            var today = Calendar.BusinessDayOf(now);
            var monday = BusinessCalendar.WeekStartOf(today);
            var start = Calendar.StartOf(today);
            return new(start, Calendar.StartOf(today.AddDays(1)), Calendar.StartOf(monday), Calendar.StartOf(monday.AddDays(7)), start + ((now - start) / 2));
        }
    }

    /// <summary>The API's clock, held at one instant: the business day and week it is in do not move while the test lays its rows.</summary>
    private sealed class HeldClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private sealed class HitclubStamp : IPortalStampReader
    {
        public Task<string?> ReadAsync(CancellationToken cancellationToken) => Task.FromResult<string?>("hitclub");
    }
}
