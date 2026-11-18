using System.Text.Json;
using Games.Volta;
using Platform.Core.Time;
using Platform.GameHost.Games.Volta.Classic;
using Platform.Infrastructure.Games.Live.Money;
using Platform.Infrastructure.Games.Volta;

namespace Platform.GameHost.Tests.Volta;

/// <summary>
/// The 313 page's REST bodies (docs/HOP-DONG-VOLTA.md §3, §5), read back as the page reads them: exact field names and types; the four
/// bodies the page parses twice really are a JSON string of JSON; the result code only once the match is decided; the bet history in
/// Vietnam time with settled rounds only; a refused bet without a ticket; a bet of unknown fate never "Declined".
/// </summary>
public sealed class VoltaClassicBodiesTests
{
    private static readonly DateTimeOffset Start = new(2026, 11, 18, 3, 12, 45, TimeSpan.Zero);

    private static JsonElement Parsed(string body)
    {
        using var outer = JsonDocument.Parse(body);
        Assert.Equal(JsonValueKind.String, outer.RootElement.ValueKind); // the first JSON.parse gives a string…
        return JsonDocument.Parse(outer.RootElement.GetString()!).RootElement.Clone(); // …the second, the body.
    }

    private static JsonElement Parsed(System.Text.Json.Nodes.JsonNode body) => JsonDocument.Parse(body.ToJsonString()).RootElement.Clone();

    private static VoltaResult Result(string home, string away, VoltaGate winner) => VoltaResult.Of(home, away, winner);

    private static VoltaMatchRow Row(string? resultCode) =>
        new(313, 406258, "Portugal", "England", Start, Start.AddSeconds(37), "https://logo.example/h.png", null, null,
            "6AD3C6BACCC2CD9C4BDF6206CD7C918C", resultCode, null, Start.AddSeconds(-35));

    [Fact]
    public void The_setting_points_the_page_at_this_host_and_polls_no_balance()
    {
        var setting = Parsed(VoltaClassicBodies.Setting(VoltaClassicUrls.On("game.example")));

        var domains = setting.GetProperty("domains");
        Assert.Equal("https://game.example/volta", domains.GetProperty("expose").GetString());
        Assert.Equal("https://game.example/volta", domains.GetProperty("betting").GetString());
        Assert.Equal("wss://game.example/ws/volta", domains.GetProperty("socket").GetString());
        Assert.Equal("https://game.example/volta/player", domains.GetProperty("urlVideoJS").GetString());
        // The page asks its balance itself: the lobby's cmd 310 never reaches its label.
        Assert.True(setting.GetProperty("updateBalance").GetProperty("refeshWithAPI").GetBoolean());
        Assert.Equal(5, setting.GetProperty("updateBalance").GetProperty("timeRefeshBalance").GetInt32());
        Assert.Equal(418, Parsed(VoltaClassicBodies.Maintenance()).GetProperty("errorCode").GetInt32());
        var sb = Parsed(VoltaClassicBodies.SbConfig());
        Assert.Equal(JsonValueKind.Object, sb.GetProperty("team").ValueKind);
    }

    [Fact]
    public void The_user_has_its_balance_in_whole_coins_and_its_name_as_the_chat_marks_it()
    {
        var user = Parsed(VoltaClassicBodies.User(42, "alice", 1_234_567));

        Assert.Equal(1_234_567, user.GetProperty("balance").GetInt64());
        Assert.Equal(("alice", "alice"), (user.GetProperty("displayName").GetString(), user.GetProperty("cust_login").GetString()));
        Assert.Equal("42", user.GetProperty("uid").GetString());
    }

    [Fact]
    public void The_results_strip_is_parsed_twice_oldest_first_with_its_counts()
    {
        var newestFirst = new[] { Result("A", "B", VoltaGate.Away), Result("C", "D", VoltaGate.Home), Result("E", "F", VoltaGate.Home) };

        var body = Parsed(VoltaClassicBodies.Statistics(newestFirst));

        Assert.Equal(["H", "H", "A"], body[0].EnumerateArray().Select(letter => letter.GetString()));
        Assert.Equal((2, 1, 67, 33), (body[1].GetInt32(), body[2].GetInt32(), body[3].GetInt32(), body[4].GetInt32()));
    }

    [Fact]
    public void A_matchs_statistics_give_its_hash_before_the_result_and_its_code_only_with_it()
    {
        var newestFirst = new[]
        {
            Result("Portugal", "Spain", VoltaGate.Home),
            Result("Italy", "England", VoltaGate.Home),
            Result("Portugal", "England", VoltaGate.Away),
        };

        var before = Parsed(VoltaClassicBodies.MatchStatistics(Row("_{0,1}_"), decided: false, newestFirst));
        Assert.Equal("6AD3C6BACCC2CD9C4BDF6206CD7C918C", before.GetProperty("h").GetString());
        Assert.Equal("", before.GetProperty("r").GetString());

        var after = Parsed(VoltaClassicBodies.MatchStatistics(Row("_{0,1}_"), decided: true, newestFirst));
        Assert.Equal("_{0,1}_", after.GetProperty("r").GetString());
        var m = after.GetProperty("m");
        Assert.Equal(["W", "L"], m.GetProperty("0").EnumerateArray().Select(letter => letter.GetString()));
        Assert.Equal(["L", "W"], m.GetProperty("1").EnumerateArray().Select(letter => letter.GetString()));
        Assert.Equal(("Portugal", "England"), (m.GetProperty("6").GetString(), m.GetProperty("7").GetString()));
        Assert.Equal("https://logo.example/h.png", after.GetProperty("1").GetString());
        Assert.Equal(JsonValueKind.Object, Parsed(VoltaClassicBodies.MatchStatistics(null, true, newestFirst)).ValueKind);
    }

    [Fact]
    public void The_players_stakes_on_a_match_are_its_three_cells()
    {
        var body = Parsed(VoltaClassicBodies.PlayerStatistics(406258, new Dictionary<short, long> { [2] = 50_000 }));

        Assert.Equal((406258L, 0L, 50_000L), (body[1].GetInt64(), body[3].GetInt64(), body[4].GetInt64()));
        Assert.Equal((0L, 0L), (Parsed(VoltaClassicBodies.PlayerStatistics(7, null))[3].GetInt64(), Parsed(VoltaClassicBodies.PlayerStatistics(7, null))[4].GetInt64()));
    }

    [Fact]
    public void The_history_names_the_winner_by_name_newest_first()
    {
        var body = Parsed(VoltaClassicBodies.History([(Result("Portugal", "England", VoltaGate.Away), Row("_{0,1}_")), (Result("C", "D", VoltaGate.Home), null)]));

        var rows = body.GetProperty("1");
        Assert.Equal(2, rows.GetArrayLength());
        var first = rows[0];
        Assert.Equal("2026-11-18T03:12:45Z", first[0].GetString());
        Assert.Equal(("Portugal", "England", "England"), (first[2].GetString(), first[3].GetString(), first[11].GetString()));
        Assert.Equal("_{0,1}_", first[13].GetProperty("r").GetString());
        Assert.Equal("C", rows[1][11].GetString());
    }

    [Fact]
    public void The_bet_history_lists_settled_rounds_in_vietnam_time_and_nothing_refunded_or_in_play()
    {
        var calendar = BusinessCalendar.FromTimeZoneId(BusinessCalendar.DefaultTimeZoneId);
        var placed = new DateTimeOffset(2026, 11, 18, 3, 12, 20, TimeSpan.Zero);
        var rounds = new[]
        {
            new LivePlayerRound(91, 406258, LiveBetRoundStatus.Settled, null, placed, placed.AddMinutes(1), new Dictionary<short, long> { [2] = 50_000 }, 50_000, 99_000, 0, "Portugal\tEngland\t0\t1"),
            new LivePlayerRound(90, 406257, LiveBetRoundStatus.Voided, LiveVoidReason.NoResultInTime, placed, placed.AddMinutes(11), new Dictionary<short, long> { [1] = 1_000 }, 1_000, 1_000, 0, null),
            new LivePlayerRound(92, 406259, LiveBetRoundStatus.Open, null, placed, null, new Dictionary<short, long> { [1] = 1_000 }, 1_000, null, null, null),
        };

        var rows = Parsed(VoltaClassicBodies.BetReporting(rounds, calendar)).GetProperty("1");

        var row = Assert.Single(rows.EnumerateArray());
        Assert.Equal(33, row.GetArrayLength());
        Assert.Equal("2026-11-18T10:12:20", row[1].GetString());
        Assert.Equal("Portugal vs England", row[4].GetString());
        Assert.Equal("Away", row[5].GetString());
        Assert.Equal(50_000, row[9].GetInt64());
        Assert.Equal("Settled", row[12].GetString());
        Assert.Equal(99_000, row[13].GetInt64());
        Assert.Equal("0:1", row[14].GetString());
        Assert.Equal(406258, row[30].GetInt64());
    }

    [Fact]
    public void A_taken_bet_has_its_ticket_and_winnings_a_refused_one_no_ticket_and_an_unknown_one_is_never_declined()
    {
        var ticket = VoltaClassicTickets.Of(91, Guid.Parse("0f8fad5b-d9cb-469f-a165-70867728950e"));

        var taken = Parsed(VoltaClassicBodies.BetTaken(ticket, 50_000));
        Assert.Equal(ticket, taken.GetProperty("ticketId").GetString());
        Assert.Equal("Active", taken.GetProperty("status").GetString());
        Assert.Equal((50_000L, 99_000L), (taken.GetProperty("selections")[0].GetProperty("stake").GetInt64(), taken.GetProperty("selections")[0].GetProperty("winnings").GetInt64()));
        Assert.False(Parsed(VoltaClassicBodies.BetRefused()).TryGetProperty("ticketId", out _));
        var pending = Parsed(VoltaClassicBodies.BetPending(ticket, 50_000));
        Assert.NotEqual("Declined", pending.GetProperty("status").GetString());
        Assert.NotEqual("Active", pending.GetProperty("status").GetString());
        Assert.Equal(("Active", "Declined", "Pending"), (VoltaClassicBodies.TicketStatus(true), VoltaClassicBodies.TicketStatus(false), VoltaClassicBodies.TicketStatus(null)));
    }

    [Theory]
    [InlineData("91-0f8fad5bd9cb469fa16570867728950e", true)]
    [InlineData("", false)]
    [InlineData("91", false)]
    [InlineData("-0f8fad5bd9cb469fa16570867728950e", false)]
    [InlineData("0-0f8fad5bd9cb469fa16570867728950e", false)]
    [InlineData("x-0f8fad5bd9cb469fa16570867728950e", false)]
    [InlineData("91-0f8fad5b-d9cb-469f-a165-70867728950e", false)]
    [InlineData("91-nothex", false)]
    public void A_ticket_reads_back_to_its_round_and_request(string ticket, bool reads)
    {
        Assert.Equal(reads, VoltaClassicTickets.TryRead(ticket, out var round, out var request));
        if (reads)
        {
            Assert.Equal(ticket, VoltaClassicTickets.Of(round, request));
        }
    }

    [Fact]
    public void The_live_link_and_the_ranking_have_the_fields_the_page_reads()
    {
        var link = Parsed(VoltaClassicBodies.LiveLink("https://clip.example/x.m3u8"));
        Assert.Equal(("https://clip.example/x.m3u8", 4), (link.GetProperty("h5Link").GetString(), link.GetProperty("type").GetInt32()));
        Assert.Equal("", Parsed(VoltaClassicBodies.LiveLink(null)).GetProperty("h5Link").GetString());

        var ranking = Parsed(VoltaClassicBodies.Ranking([("alice", 1_000_000), ("bob", 5)]));
        Assert.Equal("Success", ranking.GetProperty("message").GetString());
        Assert.Equal(("alice", 1_000_000L), (ranking.GetProperty("data")[0].GetProperty("name").GetString(), ranking.GetProperty("data")[0].GetProperty("score").GetInt64()));
    }
}
