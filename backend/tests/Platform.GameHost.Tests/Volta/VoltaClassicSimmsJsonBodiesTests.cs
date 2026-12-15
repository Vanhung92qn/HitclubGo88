using System.Globalization;
using System.Text.Json;
using Games.Volta;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Primitives;
using Platform.GameHost.Games.Volta.Classic;
using Platform.Infrastructure.Games.Live.Money;
using Platform.Infrastructure.Games.Volta;

namespace Platform.GameHost.Tests.Volta;

/// <summary>
/// The 313 REST bodies each wire writes where the two pages read them apart (docs/cong/THIET-KE-VOLTA-DOI-B.md §2, §5 W3, W5–W7; step V3), read
/// back as the pages read them. Generation B: the balance a string with dotted thousands; the strip's percents before its counts; both histories
/// parsed twice, paged by <c>index</c> × <c>size</c> with <c>"0"</c> the count to page through; the bets in play listed "Active", the refunded
/// not listed. Sunwin: as before (its bytes are pinned by SocketGatewayTests.VoltaSunwinWire).
/// </summary>
public sealed class VoltaClassicSimmsJsonBodiesTests
{
    private static readonly DateTimeOffset Start = new(2026, 11, 18, 3, 12, 45, TimeSpan.Zero);
    private static readonly VoltaClassicSimmsJsonWire GenerationB = new VoltaClassicSimmsJsonWire(null!);
    private static readonly VoltaClassicSunwinWire Sunwin = new VoltaClassicSunwinWire(null!);
    private static readonly short Home = VoltaGates.IdOf(VoltaGate.Home);
    private static readonly short Away = VoltaGates.IdOf(VoltaGate.Away);

    [Fact]
    public void A_generation_b_balance_is_a_string_with_dotted_thousands_that_the_page_reads_back_as_its_number()
    {
        foreach (var (coins, written) in new[]
                 {
                     (0L, "0"), (999L, "999"), (1_000L, "1.000"), (9_979_400L, "9.979.400"), (9_007_199_254_740_991L, "9.007.199.254.740.991"),
                 })
        {
            using var user = JsonDocument.Parse(GenerationB.User(7, "show", coins).ToJsonString());
            var balance = user.RootElement.GetProperty("balance");
            Assert.Equal(JsonValueKind.String, balance.ValueKind);
            Assert.Equal(written, balance.GetString());

            // The page's reading (T751/VoUserInfo.ts:47-52): a dot ⇒ every dot stripped, then parseInt; none ⇒ the string as it is.
            Assert.Equal(coins, written.IndexOf('.', StringComparison.Ordinal) > 0 ? long.Parse(written.Replace(".", "", StringComparison.Ordinal), CultureInfo.InvariantCulture) : long.Parse(written, CultureInfo.InvariantCulture));
            Assert.Equal(("7", "show"), (user.RootElement.GetProperty("uid").GetString(), user.RootElement.GetProperty("cust_login").GetString()));
        }

        using var sunwin = JsonDocument.Parse(Sunwin.User(7, "show", 9_979_400).ToJsonString());
        Assert.Equal(9_979_400, sunwin.RootElement.GetProperty("balance").GetInt64());
    }

    [Fact]
    public void A_generation_b_strip_tells_the_percents_before_the_counts_sunwins_the_counts_before_the_percents()
    {
        // Newest first: Away, Home, Home ⇒ the list oldest first H, H, A; Home won 2 (67 %), Away 1 (33 %).
        VoltaResult[] results = [Result(0, homeWon: false), Result(1, homeWon: true), Result(2, homeWon: true)];
        using var generationB = Twice(GenerationB.Statistics(results));
        using var sunwin = Twice(Sunwin.Statistics(results));
        Assert.Equal(["H", "H", "A"], generationB.RootElement[0].EnumerateArray().Select(letter => letter.GetString()));
        Assert.Equal([67, 33, 2, 1], Enumerable.Range(1, 4).Select(at => generationB.RootElement[at].GetInt32()));
        Assert.Equal(["H", "H", "A"], sunwin.RootElement[0].EnumerateArray().Select(letter => letter.GetString()));
        Assert.Equal([2, 1, 67, 33], Enumerable.Range(1, 4).Select(at => sunwin.RootElement[at].GetInt32()));
    }

    [Fact]
    public void A_generation_b_match_history_is_paged_with_the_count_to_page_through_and_the_league_sunwins_is_the_newest_fifty()
    {
        // Twelve decided, newest first; the board no longer holds the match of the fourth.
        var decided = Enumerable.Range(0, 12)
            .Select(i => (Result(i, homeWon: i % 2 == 0), i == 3 ? null : Match(i)))
            .ToList();
        using var second = Twice(GenerationB.History(decided, new VoltaClassicPage(1, 5)));
        Assert.Equal(11, second.RootElement.GetProperty("0").GetInt32());
        Assert.Equal([6, 7, 8, 9, 10], second.RootElement.GetProperty("1").EnumerateArray().Select(row => TeamOf(row[2])));
        var row = second.RootElement.GetProperty("1")[0];
        Assert.Equal((VoltaClassicFrames.Iso(Start.AddMinutes(-6)), "Volta League", "Home 6", "md5_6", "code_6"),
            (row[0].GetString(), row[1].GetString(), row[11].GetString(), row[13].GetProperty("h").GetString(), row[13].GetProperty("r").GetString()));

        using var third = Twice(GenerationB.History(decided, new VoltaClassicPage(2, 5)));
        Assert.Equal([11], third.RootElement.GetProperty("1").EnumerateArray().Select(row => TeamOf(row[2])));
        using var past = Twice(GenerationB.History(decided, new VoltaClassicPage(3, 5)));
        Assert.Equal((11, 0), (past.RootElement.GetProperty("0").GetInt32(), past.RootElement.GetProperty("1").GetArrayLength()));

        // Sunwin's: no count, no page — the newest 50, the one without its match too (no start).
        using var sunwin = Twice(Sunwin.History(decided, new VoltaClassicPage(1, 5)));
        Assert.False(sunwin.RootElement.TryGetProperty("0", out _));
        Assert.Equal(12, sunwin.RootElement.GetProperty("1").GetArrayLength());
        Assert.Equal((JsonValueKind.Null, ""), (sunwin.RootElement.GetProperty("1")[3][1].ValueKind, sunwin.RootElement.GetProperty("1")[3][0].GetString()));
    }

    [Fact]
    public void A_generation_b_bet_history_lists_the_rounds_in_play_active_and_leaves_the_refunded_out_of_its_rows_and_its_count()
    {
        LivePlayerRound[] newestFirst =
        [
            Round(8, LiveBetRoundStatus.Open, Away, 20_000, sessionOf: 8),
            Round(7, LiveBetRoundStatus.Voiding, Away, 10_000),
            Round(6, LiveBetRoundStatus.Closed, Home, 15_000, sessionOf: 99),
            Round(5, LiveBetRoundStatus.Voided, Away, 10_000, returned: 10_000),
            Round(4, LiveBetRoundStatus.Settled, Away, 10_000, returned: 19_800, raw: Raw(4, homeWon: false)),
            Round(3, LiveBetRoundStatus.Settled, Away, 10_000, returned: 0, raw: Raw(3, homeWon: true)),
            Round(2, LiveBetRoundStatus.Settled, Home, 10_000, returned: 19_800, raw: Raw(2, homeWon: true)),
            Round(1, LiveBetRoundStatus.Settled, Home, 10_000, returned: 0, raw: Raw(1, homeWon: false)),
            Round(0, LiveBetRoundStatus.Settled, Away, 10_000, returned: 19_800, raw: Raw(0, homeWon: false)),
        ];
        VoltaMatchRow[] matches = [Match(8)];

        using var first = Twice(VoltaClassicSimmsJsonBodies.BetReporting(newestFirst, matches, new VoltaClassicPage(0, 5)));
        using var second = Twice(VoltaClassicSimmsJsonBodies.BetReporting(newestFirst, matches, new VoltaClassicPage(1, 5)));
        Assert.Equal((7, 7), (first.RootElement.GetProperty("0").GetInt32(), second.RootElement.GetProperty("0").GetInt32()));
        Assert.Equal(["8", "6", "4", "3", "2"], first.RootElement.GetProperty("1").EnumerateArray().Select(row => row[0].GetString()));
        Assert.Equal(["1", "0"], second.RootElement.GetProperty("1").EnumerateArray().Select(row => row[0].GetString()));

        var rows = first.RootElement.GetProperty("1");
        Assert.Equal(("Active", "Volta League", "Home 8 vs Away 8", "Away", 20_000L, JsonValueKind.Null),
            (rows[0][12].GetString(), rows[0][3].GetString(), rows[0][4].GetString(), rows[0][5].GetString(), rows[0][9].GetInt64(), rows[0][13].ValueKind));
        Assert.Equal(("Active", "", "Home"), (rows[1][12].GetString(), rows[1][4].GetString(), rows[1][5].GetString()));
        Assert.Equal(("Settled", "Volta League", "Home 4 vs Away 4", 19_800L, "0:1"),
            (rows[2][12].GetString(), rows[2][3].GetString(), rows[2][4].GetString(), rows[2][13].GetInt64(), rows[2][14].GetString()));
        Assert.Equal(VoltaClassicFrames.Iso(Start.AddMinutes(-8)), rows[0][1].GetString());
        Assert.EndsWith("Z", rows[2][1].GetString(), StringComparison.Ordinal);

        // At most 50 listed, however many there are.
        var many = Enumerable.Range(0, 60).Select(i => Round(i, LiveBetRoundStatus.Settled, Away, 1_000, returned: 1_980, raw: Raw(i, homeWon: false))).Reverse().ToList();
        using var capped = Twice(VoltaClassicSimmsJsonBodies.BetReporting(many, [], new VoltaClassicPage(9, 5)));
        Assert.Equal((50, 5), (capped.RootElement.GetProperty("0").GetInt32(), capped.RootElement.GetProperty("1").GetArrayLength()));
        Assert.Equal("14", capped.RootElement.GetProperty("1")[0][0].GetString());
    }

    [Fact]
    public void A_generation_b_page_reads_its_index_and_size_and_falls_back_to_the_first_page_of_the_whole_list()
    {
        Assert.Equal(new VoltaClassicPage(1, 5), VoltaClassicPage.Of(Query(("index", "1"), ("size", "5")), 50));
        Assert.Equal(new VoltaClassicPage(0, 50), VoltaClassicPage.Of(Query(), 50));
        Assert.Equal(new VoltaClassicPage(0, 50), VoltaClassicPage.Of(Query(("index", "-1"), ("size", "0")), 50));
        Assert.Equal(new VoltaClassicPage(0, 50), VoltaClassicPage.Of(Query(("index", "x"), ("size", "500")), 50));
        Assert.Empty(new VoltaClassicPage(int.MaxValue, 50).Of(Enumerable.Range(0, 10).ToList()));
    }

    private static VoltaResult Result(int match, bool homeWon) => VoltaResult.TryRead(Raw(match, homeWon))!;

    private static string Raw(int match, bool homeWon) => homeWon ? $"Home {match}\tAway {match}\t1\t0" : $"Home {match}\tAway {match}\t0\t1";

    private static VoltaMatchRow Match(int match) =>
        new(313, 1000 + match, $"Home {match}", $"Away {match}", Start.AddMinutes(-match), null, null, null, null, $"md5_{match}", $"code_{match}", null, Start);

    private static LivePlayerRound Round(
        int id, LiveBetRoundStatus status, short gate, long stake, long? returned = null, string? raw = null, int? sessionOf = null) =>
        new(id, 1000 + (sessionOf ?? id), status, status == LiveBetRoundStatus.Voided ? LiveVoidReason.NoResultInTime : null, Start.AddMinutes(-id),
            null, new Dictionary<short, long> { [gate] = stake }, stake, returned, returned is null ? null : 0, raw);

    private static int TeamOf(JsonElement home) => int.Parse(home.GetString()!["Home ".Length..], CultureInfo.InvariantCulture);

    private static JsonDocument Twice(string body)
    {
        using var once = JsonDocument.Parse(body);
        return JsonDocument.Parse(once.RootElement.GetString()!);
    }

    private static QueryCollection Query(params (string Key, string Value)[] pairs) =>
        new(pairs.ToDictionary(pair => pair.Key, pair => new StringValues(pair.Value)));
}
