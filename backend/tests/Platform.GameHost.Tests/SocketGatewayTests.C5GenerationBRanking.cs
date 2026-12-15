using System.Globalization;
using System.Net;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Platform.Core.Identity;
using Platform.GameHost.Games.Live.C5;
using Platform.Infrastructure.Games.Live.Money;
using Platform.Infrastructure.Hosting;
using Platform.Ledger.Tests.Live.Money;

namespace Platform.GameHost.Tests;

/// <summary>
/// C6b (docs/cong/THIET-KE-C5-DOI-B.md §2.9, Q4–Q6): the C5 tables' two ranking tabs on a generation-B host, at the routes the portal's door
/// sends here (C5GenerationBRanking), this test's game on Bầu Cua's table — its page <c>lctp_baucua_77784</c>.
/// </summary>
public sealed partial class SocketGatewayTests
{
    private const string BauCuaPage = "lctp_baucua_77784";

    /// <summary>Vietnam's offset: fixed, so the test reads the business day and week without the host's calendar.</summary>
    private static readonly TimeSpan Vietnam = TimeSpan.FromHours(7);

    /// <summary>
    /// "Tổng thắng": the real winners of the rounds settled in the business day, or in the week from Monday 00:00 in Vietnam, with the lane's
    /// racers — the day's as they stand, the week's each name's days summed —, most first, in the api's body. A round settled the second
    /// before Monday 00:00 is last week's: never shown.
    /// </summary>
    [Fact]
    public async Task The_generation_b_c5_ranking_is_the_days_or_the_weeks_real_winners_and_racers_the_week_from_monday_in_vietnam()
    {
        await NotAtMidnightAsync();
        await using var host = await C5GenerationBRankingHostAsync(new DayRacers(EchoGame.Id));
        var world = await LiveWorld.CreateAsync(host.Db, Ct, game: EchoGame.Id);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var alice = await world.Players.PlayerAsync(1_000_000, Ct);
        var bob = await world.Players.PlayerAsync(1_000_000, Ct);
        var carol = await world.Players.PlayerAsync(1_000_000, Ct);
        // A pays 1.95: Alice +9 500 now; Bob +19 000 on Monday 00:00:01; Carol +38 000 on the Sunday before, 23:59:59.
        foreach (var (player, session, amount) in new[] { (alice, 1L, 10_000L), (bob, 2L, 20_000L), (carol, 3L, 40_000L) })
        {
            var round = await world.OpenAsync(lease, session, Ct);
            Assert.All((await world.BetAsync(round.Id, Ct, LiveWorld.Request(player, (LiveWorld.A, amount)))).Answers.Values,
                answer => Assert.Equal(LiveBetFate.Taken, answer.Fate));
            await world.CloseAndSettleOnAsync(lease, round, "A", Ct);
        }

        var today = DateOnly.FromDateTime(DateTimeOffset.UtcNow.ToOffset(Vietnam).DateTime);
        var monday = today;
        while (monday.DayOfWeek != DayOfWeek.Monday)
        {
            monday = monday.AddDays(-1);
        }

        var mondayStart = new DateTimeOffset(monday.ToDateTime(TimeOnly.MinValue), Vietnam);
        await SettleAtAsync(host, 2, mondayStart.AddSeconds(1));
        await SettleAtAsync(host, 3, mondayStart.AddSeconds(-1));
        var names = new Dictionary<long, string>();
        foreach (var player in new[] { alice, bob, carol })
        {
            names[player.Id] = await host.Db.ScalarAsync<string>($"SELECT display_name FROM identity.player WHERE id = {player.Id}");
        }

        var reader = await host.SignUpAsync("c5rank01", "c5reader1");
        using var client = host.Server.CreateClient();
        client.DefaultRequestHeaders.Add(C5GenerationBRanking.SessionHeader, reader.Tokens.RefreshToken);

        // The day: Alice, Bob only when today is that Monday; the day's racers as they stand.
        var day = new List<(string Uid, string Name, long Won)> { (Uid(alice.Id), names[alice.Id], 9_500) };
        if (today == monday)
        {
            day.Add((Uid(bob.Id), names[bob.Id], 19_000));
        }

        day.AddRange(DayRacers.Of(today).Where(DayRacers.Shown).Select(racer => ("", racer.DisplayName, racer.Amount)));
        await AssertRankingAsync(client, $"/api/history/ranking/top/{BauCuaPage}/daily/win", day);

        // The week: Alice and Bob, never Carol; each racer's days Monday to today summed (one name runs every day).
        var week = new List<(string Uid, string Name, long Won)> { (Uid(alice.Id), names[alice.Id], 9_500), (Uid(bob.Id), names[bob.Id], 19_000) };
        var days = new List<DateOnly>();
        for (var d = monday; d <= today; d = d.AddDays(1))
        {
            days.Add(d);
        }

        week.AddRange(days.SelectMany(DayRacers.Of).Where(DayRacers.Shown)
            .GroupBy(racer => racer.DisplayName)
            .Select(racers => ("", racers.Key, racers.Sum(racer => racer.Amount))));
        Assert.Contains(week, row => row.Name == DayRacers.EveryDay && row.Won == DayRacers.EveryDayWon * days.Count);
        await AssertRankingAsync(client, $"/api/history/ranking/top/{BauCuaPage}/weekly/win", week);
    }

    /// <summary>
    /// Both tabs ask for the session: none, or one the server does not know, is the api's answer, <c>code 401</c> in a 200. With one: the
    /// jackpot tab is the empty list at all eight tables, even where "Tổng thắng" has a row; a page not a C5 table's, a table this host does
    /// not serve, or a period the popup never asks, the empty list.
    /// </summary>
    [Fact]
    public async Task The_generation_b_c5_ranking_asks_for_the_session_and_its_jackpot_tab_is_the_empty_list_at_the_eight_tables()
    {
        await using var host = await C5GenerationBRankingHostAsync(null);
        var world = await LiveWorld.CreateAsync(host.Db, Ct, game: EchoGame.Id);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var alice = await world.Players.PlayerAsync(100_000, Ct);
        var round = await world.OpenAsync(lease, 1, Ct);
        Assert.All((await world.BetAsync(round.Id, Ct, LiveWorld.Request(alice, (LiveWorld.A, 10_000)))).Answers.Values,
            answer => Assert.Equal(LiveBetFate.Taken, answer.Fate));
        await world.CloseAndSettleOnAsync(lease, round, "A", Ct);
        var wins = $"/api/history/ranking/top/{BauCuaPage}/daily/win";
        var ended = $$"""{"status":"FAIL","code":401,"message":{{JsonSerializer.Serialize(IdentityMessages.SessionEnded)}}}""";
        const string Empty = """{"status":"OK","code":200,"message":"","data":[]}""";

        using var anonymous = host.Server.CreateClient();
        Assert.Equal(ended, await BodyAsync(anonymous, wins, HttpStatusCode.OK));
        Assert.Equal(ended, await BodyAsync(anonymous, $"/api/history/ranking/top-jp/{BauCuaPage}/weekly", HttpStatusCode.OK));
        using var stranger = host.Server.CreateClient();
        stranger.DefaultRequestHeaders.Add(C5GenerationBRanking.SessionHeader, "not-a-session");
        Assert.Equal(ended, await BodyAsync(stranger, wins, HttpStatusCode.OK));

        var reader = await host.SignUpAsync("c5rank02", "c5reader2");
        using var client = host.Server.CreateClient();
        client.DefaultRequestHeaders.Add(C5GenerationBRanking.SessionHeader, reader.Tokens.RefreshToken);
        // The table has a winner on "Tổng thắng" (the jackpot tab's empty list is its own, not a table with nothing).
        Assert.Single(JsonDocument.Parse(await BodyAsync(client, wins, HttpStatusCode.OK)).RootElement.GetProperty("data").EnumerateArray());
        foreach (var page in new[]
                 {
                     "lctp_dragontiger_314", "lctp_xocdia_77786", "lctp_sicbo_77783", BauCuaPage, "lctp_baccarat_77778", "lctp_sicbo_77782",
                     "lctp_baccarat_77779", "lctp_roulette_77886",
                 })
        {
            foreach (var period in new[] { "daily", "weekly" })
            {
                Assert.Equal(Empty, await BodyAsync(client, $"/api/history/ranking/top-jp/{page}/{period}", HttpStatusCode.OK));
            }
        }

        // Not a C5 table's page; a table this host does not serve (no game at its wire); a period the popup never asks.
        foreach (var path in new[]
                 {
                     "/api/history/ranking/top/vgmn_100/daily/win", "/api/history/ranking/top/lctp_sicbo_77783/daily/win",
                     $"/api/history/ranking/top/{BauCuaPage}/monthly/win",
                 })
        {
            Assert.Equal(Empty, await BodyAsync(client, path, HttpStatusCode.OK));
        }
    }

    /// <summary>The ranking at <paramref name="path"/>: the api's body, its rows exactly <paramref name="expected"/> most first (equal by name), ten at most.</summary>
    private static async Task AssertRankingAsync(HttpClient client, string path, List<(string Uid, string Name, long Won)> expected)
    {
        using var answer = await client.GetAsync(new Uri(path, UriKind.Relative), Ct);
        Assert.Equal(HttpStatusCode.OK, answer.StatusCode);
        Assert.Equal("no-store", answer.Headers.CacheControl?.ToString());
        using var body = JsonDocument.Parse(await answer.Content.ReadAsStringAsync(Ct));
        var root = body.RootElement;
        Assert.Equal(["status", "code", "message", "data"], root.EnumerateObject().Select(p => p.Name));
        Assert.Equal("OK", root.GetProperty("status").GetString());
        Assert.Equal(200, root.GetProperty("code").GetInt32());
        Assert.Equal("", root.GetProperty("message").GetString());
        var rows = root.GetProperty("data").EnumerateArray().ToList();
        Assert.All(rows, row => Assert.Equal(["uid", "username", "fullname", "game_winlost"], row.EnumerateObject().Select(p => p.Name)));
        Assert.All(rows, row => Assert.Equal(row.GetProperty("username").GetString(), row.GetProperty("fullname").GetString()));
        Assert.Equal(
            expected.OrderByDescending(row => row.Won).ThenBy(row => row.Name, StringComparer.Ordinal).Take(C5Ranking.Rows).ToList(),
            rows.Select(row => (row.GetProperty("uid").GetString()!, row.GetProperty("username").GetString()!, row.GetProperty("game_winlost").GetInt64())).ToList());
    }

    private static string Uid(long playerId) => playerId.ToString(CultureInfo.InvariantCulture);

    private static async Task<string> BodyAsync(HttpClient client, string path, HttpStatusCode status)
    {
        using var answer = await client.GetAsync(new Uri(path, UriKind.Relative), Ct);
        Assert.Equal(status, answer.StatusCode);
        return await answer.Content.ReadAsStringAsync(Ct);
    }

    /// <summary>Moves a settled round of this test's game (by its Dealer session) to <paramref name="settledAt"/>, as the owner with the triggers off.</summary>
    private static async Task SettleAtAsync(GameHostOverDatabase host, long session, DateTimeOffset settledAt)
    {
        await using var connection = await host.Db.Admin.OpenConnectionAsync(Ct);
        await using var transaction = await connection.BeginTransactionAsync(Ct);
        await using (var replica = new Npgsql.NpgsqlCommand("SET LOCAL session_replication_role = replica", connection, transaction))
        {
            await replica.ExecuteNonQueryAsync(Ct);
        }

        await using (var move = new Npgsql.NpgsqlCommand(
                         $"""
                          UPDATE game.live_bet_round
                             SET opens_at = opens_at - (settled_at - $1), closes_at = closes_at - (settled_at - $1),
                                 dealer_closes_at = dealer_closes_at - (settled_at - $1), settled_at = $1
                           WHERE game_id = {EchoGame.Id} AND session_id = {session} AND settled_at IS NOT NULL
                          """,
                         connection,
                         transaction))
        {
            move.Parameters.AddWithValue(settledAt.ToUniversalTime());
            Assert.Equal(1, await move.ExecuteNonQueryAsync(Ct));
        }

        await transaction.CommitAsync(Ct);
    }

    /// <summary>Not within ten seconds of midnight in Vietnam: a round settled now is today's when the ranking is read.</summary>
    private static async Task NotAtMidnightAsync()
    {
        var left = TimeSpan.FromDays(1) - DateTimeOffset.UtcNow.ToOffset(Vietnam).TimeOfDay;
        if (left < TimeSpan.FromSeconds(10))
        {
            await Task.Delay(left + TimeSpan.FromSeconds(1), Ct);
        }
    }

    /// <summary>
    /// <see cref="C5GenerationBHostAsync"/> with this test's rules on Bầu Cua's table and, if given, a lane's racers there; the host's calendar
    /// and clock the real ones.
    /// </summary>
    private Task<GameHostOverDatabase> C5GenerationBRankingHostAsync(IC5VirtualRacers? racers) => HostAsync(
        settings: new Dictionary<string, string> { [Portal.ConfigurationKey] = "hitclub" },
        services: services =>
        {
            services.AddSingleton<IPortalStampReader>(new NamedPortalStamp("hitclub"));
            services.WithoutTheLanesGames();
            services.AddSingleton(TimeProvider.System);
            services.AddSingleton<ILiveRulesCatalog>(new LiveWorld.TestCatalog(new LiveWorld.TestRules(0, EchoGame.Id)));
            services.AddSingleton<IC5LiveGame>(new EchoGame());
            if (racers is not null)
            {
                services.AddSingleton(racers);
            }
        });

    /// <summary>
    /// A lane's racers by the day: one name every day (<see cref="EveryDay"/>), one of the day's own, and two that cannot be shown (no name,
    /// nothing won).
    /// </summary>
    private sealed class DayRacers(short gameId) : IC5VirtualRacers
    {
        public const string EveryDay = "duaweek";
        public const long EveryDayWon = 7_000;

        public short GameId => gameId;

        public static IReadOnlyList<C5Racer> Of(DateOnly day) =>
        [
            new(EveryDay, EveryDayWon), new(string.Create(CultureInfo.InvariantCulture, $"dua{day:yyyyMMdd}"), 500 + ((int)day.DayOfWeek * 10)), new(" ", 50_000), new("duazero", 0),
        ];

        public static bool Shown(C5Racer racer) => !string.IsNullOrWhiteSpace(racer.DisplayName) && racer.Amount > 0;

        public IReadOnlyList<C5Racer> RacersOf(DateOnly businessDay, DateTimeOffset now) => Of(businessDay);
    }
}
