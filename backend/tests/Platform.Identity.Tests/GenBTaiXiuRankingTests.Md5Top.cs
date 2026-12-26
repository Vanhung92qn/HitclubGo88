using System.Globalization;
using System.Text;
using System.Text.Json;
using Platform.Core.Time;
using Platform.Infrastructure.Bots;
using Platform.Infrastructure.Games.Crowd;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Identity.Tests;

/// <summary>
/// Tài Xỉu MD5's "Tổng thắng" with its virtual top (Phiếu B M4; HOP-DONG-TAI-XIU-MD5.md §8): through the real API on a real database with a
/// crowd and the bot settings giving 2100 a top. The real players by their real nets ranked among the day's (or the week's) racers, cut to 20;
/// Tài Xỉu 100's ranking without a racer; the top off, the real players alone once the API reads the settings again (every 60 s, not sooner);
/// a read that fails, the real players alone — never an empty board — until a read 10 s on succeeds.
/// </summary>
public sealed partial class GenBTaiXiuRankingTests
{
    /// <summary>The crowd's names laid: many more than the top races a day, so a day has its 20.</summary>
    private const int CrowdSize = 6_000;

    private const long FirstCrowdId = 600_001;

    [Fact]
    public async Task Md5s_wins_tab_ranks_its_real_players_by_their_nets_among_its_racers_cut_to_twenty_and_tai_xius_has_no_racer()
    {
        var now = EveningOfToday();
        var bounds = Bounds.Of(now);
        var clock = new MovableClock(now);
        await using var api = await ApiAsync(clock);
        var client = api.CreateClient();
        await LayCrowdAsync(api.Db);
        await LayTopVersionAsync(api.Db, topOn: true);

        var daily = await RacersAsync(api.Db, now, Calendar.BusinessDayOf(now));
        var weekly = await RacersAsync(api.Db, now, BusinessCalendar.WeekStartOf(Calendar.BusinessDayOf(now)));
        Assert.Equal(20, daily.Count);
        Assert.All(daily, racer => Assert.True(IsCrowd(racer.PlayerId), $"{racer.PlayerId} is no crowd name"));

        // A between the day's second and third racers; B far below the twentieth (cut off by the racers); C lost; D won at Tài Xỉu 100 only.
        var a = await SignUpAsync(api, "rankmt01", "rankshowt1");
        var b = await SignUpAsync(api, "rankmt02", "rankshowt2");
        var c = await SignUpAsync(api, "rankmt03", "rankshowt3");
        var d = await SignUpAsync(api, "rankmt04", "rankshowt4");
        var aNet = daily[1].Won - 1_000;
        Round[] rounds =
        [
            new(a.PlayerId, bounds.Midday, aNet, Md5),
            new(b.PlayerId, bounds.Midday, 1_000, Md5),
            new(c.PlayerId, bounds.Midday, -800, Md5),
            new(d.PlayerId, bounds.Midday, 9_000),
        ];
        await LayRoundsAsync(api.Db, rounds);
        var names = new Dictionary<long, string> { [a.PlayerId] = "rankshowt1", [b.PlayerId] = "rankshowt2", [c.PlayerId] = "rankshowt3", [d.PlayerId] = "rankshowt4" };

        var (day, dayRaw) = await RankingAsync(client, a.Session, "top/vgmn_101/daily/win");
        var (week, weekRaw) = await RankingAsync(client, a.Session, "top/vgmn_101/weekly/win");
        var (classic, classicRaw) = await RankingAsync(client, a.Session, "top/vgmn_100/daily/win");

        var expectedDay = Mixed(Expected(rounds, bounds.DayStart, bounds.NextDayStart, names, Md5), daily);
        AssertRanking(day, expectedDay);
        AssertRanking(week, Mixed(Expected(rounds, bounds.WeekStart, bounds.NextWeekStart, names, Md5), weekly));
        AssertRanking(classic, Expected(rounds, bounds.DayStart, bounds.NextDayStart, names));

        // Whatever day it is: 20 rows; A third, by its real net; B under the twentieth racer, so not shown; every other row a racer of the crowd.
        Assert.Equal(20, expectedDay.Length);
        Assert.Equal((a.PlayerId, "rankshowt1", aNet), expectedDay[2]);
        Assert.DoesNotContain(expectedDay, row => row.PlayerId == b.PlayerId);
        Assert.Equal(19, expectedDay.Count(row => IsCrowd(row.PlayerId)));
        Assert.DoesNotContain(Expected(rounds, bounds.DayStart, bounds.NextDayStart, names), row => IsCrowd(row.PlayerId));
        AssertNoLoginName([dayRaw, weekRaw, classicRaw], "rankmt01", "rankmt02", "rankmt03", "rankmt04");
    }

    [Fact]
    public async Task Md5s_top_turned_off_leaves_its_real_players_once_the_api_reads_the_settings_again_and_not_sooner()
    {
        var now = EveningOfToday();
        var bounds = Bounds.Of(now);
        var clock = new MovableClock(now);
        await using var api = await ApiAsync(clock);
        var client = api.CreateClient();
        await LayCrowdAsync(api.Db);
        await LayTopVersionAsync(api.Db, topOn: true);
        var a = await SignUpAsync(api, "rankmo01", "rankshowo1");
        Round[] rounds = [new(a.PlayerId, bounds.Midday, 2_000, Md5)];
        await LayRoundsAsync(api.Db, rounds);
        var names = new Dictionary<long, string> { [a.PlayerId] = "rankshowo1" };
        var real = Expected(rounds, bounds.DayStart, bounds.NextDayStart, names, Md5);

        var expectedOn = Mixed(real, await RacersAsync(api.Db, now, Calendar.BusinessDayOf(now)));
        Assert.Equal(20, expectedOn.Length);
        var (on, _) = await RankingAsync(client, a.Session, "top/vgmn_101/daily/win");
        AssertRanking(on, expectedOn);

        // The owner turns the top off (a version in force at once): the API still knows the last read for its 60 s, then reads it.
        await LayTopVersionAsync(api.Db, topOn: false);
        var (cached, _) = await RankingAsync(client, a.Session, "top/vgmn_101/daily/win");
        AssertRanking(cached, expectedOn);

        clock.Advance(RacersReadEvery + TimeSpan.FromSeconds(1));
        var (off, _) = await RankingAsync(client, a.Session, "top/vgmn_101/daily/win");
        AssertRanking(off, real);
        Assert.Single(real);
    }

    [Fact]
    public async Task A_version_the_game_hosts_refuse_is_never_the_apis_either()
    {
        var now = EveningOfToday();
        var bounds = Bounds.Of(now);
        var clock = new MovableClock(now);
        await using var api = await ApiAsync(clock);
        var client = api.CreateClient();
        await LayCrowdAsync(api.Db);
        await LayTopVersionAsync(api.Db, topOn: true);
        var a = await SignUpAsync(api, "rankmr01", "rankshowr1");
        Round[] rounds = [new(a.PlayerId, bounds.Midday, 4_000, Md5)];
        await LayRoundsAsync(api.Db, rounds);
        var real = Expected(rounds, bounds.DayStart, bounds.NextDayStart, new Dictionary<long, string> { [a.PlayerId] = "rankshowr1" }, Md5);
        var expected = Mixed(real, await RacersAsync(api.Db, now, Calendar.BusinessDayOf(now)));

        // The top off, in a version that breaks a rule (3,000 guests on 2,000 names): every host refuses it whole (BotSettingsCache), so does
        // the API — read again, it still ranks the racers of the version before.
        await LayTopVersionAsync(api.Db, topOn: false, guests: 3_000);
        clock.Advance(RacersReadEvery + TimeSpan.FromSeconds(1));
        var (after, _) = await RankingAsync(client, a.Session, "top/vgmn_101/daily/win");
        Assert.Equal(20, expected.Length);
        AssertRanking(after, Mixed(real, await RacersAsync(api.Db, clock.GetUtcNow(), Calendar.BusinessDayOf(now))));
    }

    [Fact]
    public async Task A_read_that_fails_shows_md5s_real_players_alone_never_an_empty_board_and_the_next_ask_ten_seconds_on_reads_again()
    {
        var now = EveningOfToday();
        var bounds = Bounds.Of(now);
        var clock = new MovableClock(now);
        await using var api = await ApiAsync(clock);
        var client = api.CreateClient();
        await LayCrowdAsync(api.Db);
        await LayTopVersionAsync(api.Db, topOn: true);
        var a = await SignUpAsync(api, "rankmf01", "rankshowf1");
        Round[] rounds = [new(a.PlayerId, bounds.Midday, 3_000, Md5)];
        await LayRoundsAsync(api.Db, rounds);
        var real = Expected(rounds, bounds.DayStart, bounds.NextDayStart, new Dictionary<long, string> { [a.PlayerId] = "rankshowf1" }, Md5);
        var racers = await RacersAsync(api.Db, now, Calendar.BusinessDayOf(now));

        // The API's role may not read the settings: the read fails, the board is the real player's.
        await OwnerAsync(api.Db, "REVOKE SELECT ON game.bot_settings_version FROM platform_app");
        var (failed, _) = await RankingAsync(client, a.Session, "top/vgmn_101/daily/win");
        AssertRanking(failed, real);
        Assert.Single(real);

        // Readable again: within 10 s the API does not read again; past them it does.
        await OwnerAsync(api.Db, "GRANT SELECT ON game.bot_settings_version TO platform_app");
        var (soon, _) = await RankingAsync(client, a.Session, "top/vgmn_101/daily/win");
        AssertRanking(soon, real);
        clock.Advance(TimeSpan.FromSeconds(11));
        var (again, _) = await RankingAsync(client, a.Session, "top/vgmn_101/daily/win");
        AssertRanking(again, Mixed(real, await RacersAsync(api.Db, clock.GetUtcNow(), Calendar.BusinessDayOf(now))));
        Assert.Equal(racers.Select(racer => racer.PlayerId).Order(), (await RacersAsync(api.Db, clock.GetUtcNow(), Calendar.BusinessDayOf(now))).Select(racer => racer.PlayerId).Order());
    }

    /// <summary>RankingRacers.RereadEvery: how long the API keeps a good read.</summary>
    private static readonly TimeSpan RacersReadEvery = TimeSpan.FromSeconds(60);

    /// <summary>
    /// The real rows and the racers as the API must rank them: together by amount, ties by the lower id, 20 at most (the racers being crowd
    /// names, no real player is among them).
    /// </summary>
    private static (long PlayerId, string DisplayName, long Net)[] Mixed(
        (long PlayerId, string DisplayName, long Net)[] real, IReadOnlyList<CrowdTopWinner> racers) =>
        [.. real.Concat(racers.Select(racer => (racer.PlayerId, racer.DisplayName, Net: racer.Won)))
            .OrderByDescending(row => row.Net)
            .ThenBy(row => row.PlayerId)
            .Take(20)];

    /// <summary>
    /// A game's virtual top (MD5's when not said) from <paramref name="first"/> to <paramref name="last"/> (today when not said) at
    /// <paramref name="now"/>, worked out here from the database as a game host reads it: the crowd's names; the versions not cancelled and
    /// holding every rule.
    /// </summary>
    private static async Task<IReadOnlyList<CrowdTopWinner>> RacersAsync(
        TestDatabase db, DateTimeOffset now, DateOnly first, short gameId = Md5, DateOnly? last = null,
        CrowdTopBoard board = CrowdTopBoard.Wins)
    {
        var names = await new CrowdNameStore(db.App).ReadAsync(Ct);
        Assert.Equal(CrowdSize, names.Count);
        var read = await new BotSettingsStore(db.App).ReadAsync(0, TimeSpan.FromDays(3650), Ct);
        var settings = new BotSettingsHistory(read.Versions
            .Where(version => !read.Cancelled.Contains(version.Version) && version.Problems().Count == 0));
        return CrowdTop.Over(
            gameId, first, last ?? Calendar.BusinessDayOf(now), now, day => CrowdTop.DayOf(gameId, board, day, names, settings, Calendar),
            settings, Calendar);
    }

    private static bool IsCrowd(long playerId) => playerId >= FirstCrowdId && playerId < FirstCrowdId + CrowdSize;

    /// <summary>
    /// 20:00 in Vietnam of the business day the tests run in: whatever the hour they run at, the racers stand well apart and the rows laid
    /// around the day's bounds stay the day's and the week's.
    /// </summary>
    private static DateTimeOffset EveningOfToday() => Calendar.StartOf(Calendar.BusinessDayOf(TimeProvider.System.GetUtcNow())).AddHours(20);

    /// <summary>The crowd's names (kind 3: a player row and nothing else), made a month ago.</summary>
    private static async Task LayCrowdAsync(TestDatabase db)
    {
        const string Alphabet = "23456789abcdefghjkmnpqrstuvwxyz";
        var sql = new StringBuilder(
            "INSERT INTO identity.player (id, kind, username, display_name, password_hash, invite_code, referral_path, created_at) VALUES ");
        for (var i = 0; i < CrowdSize; i++)
        {
            var id = FirstCrowdId + i;
            var code = new char[8];
            var value = id;
            for (var c = 7; c >= 0; c--)
            {
                code[c] = Alphabet[(int)(value % Alphabet.Length)];
                value /= Alphabet.Length;
            }

            sql.Append(CultureInfo.InvariantCulture, $"{(i > 0 ? ", " : "")}({id}, 3, 'crowdmd{i}', 'duatop{i}', repeat('h', 20), '{new string(code)}', '{id}', now() - interval '30 days')");
        }

        await OwnerAsync(db, sql.ToString());
    }

    /// <summary>
    /// A version of the bot settings in force since ten days back (by nobody, as a migration's): every game of the newest kept but taking no
    /// name, 2100 with 100 guests for 20 minutes, the racing games (2100 alone when not said) with 20 racers, their tops on or off, the leader at
    /// 200–800 million — sized for 2,000 names, so it holds every rule.
    /// </summary>
    private static Task LayTopVersionAsync(TestDatabase db, bool topOn, int guests = 100) => LayVersionAsync(db, topOn, guests, "2100");

    private static Task LayVersionAsync(TestDatabase db, bool topOn, int guests, string racing) =>
        OwnerAsync(db, $"""
            WITH newest AS (SELECT max(version) AS v FROM game.bot_settings_version),
                 made AS (INSERT INTO game.bot_settings_version (version, base_version, effective_at, reserve, created_by, note)
                          SELECT v + 1, v, now() - interval '10 days', 2000, NULL, 'the tests: virtual tops' FROM newest RETURNING version)
            INSERT INTO game.bot_game_settings
            SELECT made.version, g.game_id, g.visible, 0, g.seats_stay,
                   CASE WHEN g.game_id = 2100 THEN {guests} ELSE 0 END, CASE WHEN g.game_id = 2100 THEN 20 ELSE g.guests_stay END, g.day_permille,
                   CASE WHEN g.game_id IN ({racing}) THEN 20 ELSE 0 END, g.per_desk_most, g.bet_percent, g.audience_peak, g.chat_on, g.chat_per_hour,
                   g.icon_permille, g.talk_unwatched, g.history_lines, g.tip_every_seconds, g.tips_per_minute,
                   CASE WHEN g.game_id IN ({racing}) THEN {(topOn ? "true" : "false")} ELSE g.top_on END,
                   CASE WHEN g.game_id IN ({racing}) THEN 200000000 ELSE g.leader_least END, CASE WHEN g.game_id IN ({racing}) THEN 800000000 ELSE g.leader_most END
              FROM made, newest, game.bot_game_settings AS g
             WHERE g.version = newest.v
            """);

    private static async Task OwnerAsync(TestDatabase db, string sql)
    {
        await using var command = db.Admin.CreateCommand(sql);
        await command.ExecuteNonQueryAsync(Ct);
    }

    /// <summary>The API's clock, held at one instant until a test moves it on.</summary>
    private sealed class MovableClock(DateTimeOffset start) : TimeProvider
    {
        private DateTimeOffset _now = start;

        public void Advance(TimeSpan by) => _now += by;

        public override DateTimeOffset GetUtcNow() => _now;
    }
}
