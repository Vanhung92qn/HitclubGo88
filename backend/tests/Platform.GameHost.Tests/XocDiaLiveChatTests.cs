using Games.XocDia.Live;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Platform.Core.Time;
using Platform.GameHost.Games.Live.Chat;
using Platform.GameHost.Games.Live.Shell;
using Platform.GameHost.Games.XocDia.Live;
using Platform.Infrastructure.Games.Live.Chat;
using Platform.Infrastructure.Games.Live.Money;
using Platform.Protocol.XocDia.Live;

namespace Platform.GameHost.Tests;

/// <summary>
/// Xóc Đĩa Live's tip, chat and bot chat, pure (docs/THIET-KE-XOC-DIA-LIVE.md §9.3, §9.4): the room's lines as the page shows them, the
/// game's words for a refusal, the ranking, the gifts a tip may be, and the guests' talk — a call only of a gate shown, only while its round
/// takes bets; a reaction only once the result is told; never over the minute's ceiling.
/// </summary>
public sealed class XocDiaLiveChatTests
{
    private static readonly DateTimeOffset At = DateTimeOffset.FromUnixTimeMilliseconds(1_762_966_626_832);

    [Fact]
    public void The_rooms_lines_read_as_the_page_shows_them()
    {
        Assert.Equal(new XocDiaLiveChatLine("CHAT", "An", "chẵn đi", null, 0), XocDiaLiveNarrator.LineOf(Line(LivestreamChatKind.Line, "An", "chẵn đi")));
        Assert.Equal(new XocDiaLiveChatLine("CHAT", "Bình", "lẻ thôi", null, 0), XocDiaLiveNarrator.LineOf(Line(LivestreamChatKind.Told, "Bình", "lẻ thôi")));
        Assert.Equal(new XocDiaLiveChatLine("TIP", "An", "", "Ahhri", 10_000),
            XocDiaLiveNarrator.LineOf(Line(LivestreamChatKind.Tip, "An", null) with { TipAmount = 10_000, DealerName = "Ahhri" }));

        // A tip taken while the table knew no dealer still names one: the page writes "<name> đã tip <dealer>".
        Assert.Equal("Dealer", XocDiaLiveNarrator.LineOf(Line(LivestreamChatKind.Tip, "An", null) with { TipAmount = 1_000 })!.DealerName);

        // Nothing the page could show.
        Assert.Null(XocDiaLiveNarrator.LineOf(Line(LivestreamChatKind.Tip, "An", null)));
        Assert.Null(XocDiaLiveNarrator.LineOf(Line(LivestreamChatKind.Line, "An", "  ")));
        Assert.Null(XocDiaLiveNarrator.LineOf(Line(LivestreamChatKind.Line, " ", "chẵn")));
    }

    /// <summary>XDLiveStreamChatItem.ts:116, 121 build a RichText of the name and the line: no bracket of a player's reaches it.</summary>
    [Fact]
    public void A_players_brackets_never_reach_the_pages_rich_text()
    {
        var frame = XocDiaLiveFrames.Chat(new XocDiaLiveChatLine("CHAT", "<b>An</b>", "<color=#ff0000>x</color>", null, 0));
        var body = frame[1]!.AsObject();
        Assert.Equal(("‹b›An‹/b›", "‹color=#ff0000›x‹/color›"), (body["dn"]!.GetValue<string>(), body["mgs"]!.GetValue<string>()));
        var tip = XocDiaLiveFrames.Chat(new XocDiaLiveChatLine("TIP", "An", "", "<i>Ahhri</i>", 1_000))[1]!.AsObject();
        Assert.Equal("‹i›Ahhri‹/i›", tip["dN"]!.GetValue<string>());
        Assert.Equal("‹x›", XocDiaLiveFrames.Top("TIP", [new(1, "<x>", 1_000)])[1]!["d"]![0]!["dN"]!.GetValue<string>());
    }

    /// <summary>r004/XocDiaLiveStreamTipRankView.ts:36-47 — r, dN, m.</summary>
    [Fact]
    public void The_tip_ranking_spells_what_the_page_reads_ranked_from_one()
    {
        var rows = XocDiaLiveTopCommand.RowsOf([new LiveTipper(7, "An", 50_000), new LiveTipper(8, "Bình", 10_000)]);
        Assert.Equal([new XocDiaLiveTopRow(1, "An", 50_000), new XocDiaLiveTopRow(2, "Bình", 10_000)], rows);
        Assert.Equal("""[5,{"cmd":1960,"t":"TIP","d":[{"r":1,"dN":"An","m":50000}],"gid":306}]""",
            System.Text.Encoding.UTF8.GetString(Platform.Protocol.WireCodec.EncodeJson(XocDiaLiveFrames.Top("TIP", rows.Take(1).ToList()))));
    }

    /// <summary>The tip popup's gifts (prefab_xocdialive.prefab, XDLiveStream_TipItemView tipAmount) and the lobby's "Tip Dealer 10k".</summary>
    [Fact]
    public void A_tip_is_one_of_the_pages_gifts()
    {
        Assert.Equal([1_000L, 5_000, 10_000, 50_000, 100_000, 500_000, 1_000_000, 10_000_000], XocDiaLiveWire.Tips);
        Assert.All(XocDiaLiveWire.Tips, tip => Assert.InRange(tip, 1, LiveTipStore.MostAmount));
        Assert.Equal((20_000L, 150), (XocDiaLiveGame.ChatRoom.Rules.LeastBalance, XocDiaLiveGame.ChatRoom.Rules.MostLength));
        Assert.Equal(((short)306, (string?)null), (XocDiaLiveGame.ChatRoom.GameId, XocDiaLiveGame.ChatRoom.C5RoomId));
    }

    [Theory]
    [InlineData((int)LivestreamChatRefusal.TooLong, "Tin nhắn quá dài!")]
    [InlineData((int)LivestreamChatRefusal.LongWord, "Tin nhắn quá dài!")]
    [InlineData((int)LivestreamChatRefusal.TooFast, "Bạn không thể spam chat")]
    [InlineData((int)LivestreamChatRefusal.InsufficientBalance, "Số dư của bạn phải trên 20.000 để có thể chat")]
    [InlineData((int)LivestreamChatRefusal.Unavailable, "Hệ thống bận, vui lòng thử lại!")]
    [InlineData((int)LivestreamChatRefusal.NoRoom, "Chat đang tạm khoá!")]
    [InlineData((int)LivestreamChatRefusal.Empty, null)]
    public void A_refused_line_says_the_games_words(int refusal, string? words) =>
        Assert.Equal(words, XocDiaLiveChatCommand.WordsOf((LivestreamChatRefusal)refusal));

    [Theory]
    [InlineData(LiveTipRefusal.InsufficientFunds, "Số dư của bạn không đủ!")]
    [InlineData(LiveTipRefusal.SessionEnded, "Phiên đăng nhập đã kết thúc!")]
    [InlineData(LiveTipRefusal.GameClosed, "Trò chơi đang bảo trì!")]
    [InlineData(LiveTipRefusal.Malformed, "Cược không hợp lệ")]
    [InlineData(null, "Cược không hợp lệ")]
    public void A_refused_tip_says_the_games_words(LiveTipRefusal? refusal, string words) =>
        Assert.Equal(words, XocDiaLiveTipCommand.WordsOf(refusal));

    [Fact]
    public void The_guests_talk_only_with_the_table_and_within_a_sane_ceiling()
    {
        Assert.False(Options(("Enabled", "false"), ("ChatEnabled", "true")).ChatEnabled);
        var on = Options(("Enabled", "true"), ("ChatEnabled", "true"));
        Assert.Equal((true, XocDiaLiveBotOptions.DefaultChatPerMinute), (on.ChatEnabled, on.ChatPerMinute));
        Assert.Equal(6, Options(("Enabled", "true"), ("ChatEnabled", "true"), ("ChatPerMinute", "6")).ChatPerMinute);
        Assert.Throws<InvalidOperationException>(() => Options(("Enabled", "true"), ("ChatPerMinute", "601")));
        Assert.Throws<InvalidOperationException>(() => Options(("Enabled", "true"), ("ChatPerMinute", "-1")));

        // The tips' own pace: tunable, not a switch.
        Assert.Equal(XocDiaLiveBotOptions.DefaultTipEverySeconds, on.TipEverySeconds);
        Assert.Equal(15, XocDiaLiveBotOptions.DefaultTipEverySeconds);
        Assert.Equal(10, Options(("Enabled", "true"), ("TipEverySeconds", "10")).TipEverySeconds);
        Assert.Throws<InvalidOperationException>(() => Options(("Enabled", "true"), ("TipEverySeconds", "0")));
        Assert.Throws<InvalidOperationException>(() => Options(("Enabled", "true"), ("TipEverySeconds", "3601")));
    }

    [Fact]
    public void A_guest_calls_only_a_gate_it_was_shown_on_and_only_while_its_round_takes_bets()
    {
        var (time, chatter) = Chatter(perMinute: 600);
        var guests = Guests(300);
        var round = Round(7, guests, XocDiaLiveGate.Even);

        Assert.Empty(chatter.Look(round, TimeSpan.FromSeconds(2), guests, XocDiaLiveCau.None));
        time.Advance(TimeSpan.FromSeconds(2));
        var calls = chatter.Look(round, TimeSpan.FromSeconds(4), guests, XocDiaLiveCau.None);
        Assert.InRange(calls.Count, 1, XocDiaLiveBotChatter.MaxBurst);
        Assert.All(calls, line => Assert.Contains("chẵn", line.Text, StringComparison.OrdinalIgnoreCase));
        Assert.All(calls, line => Assert.DoesNotContain("lẻ", line.Text, StringComparison.OrdinalIgnoreCase));
        Assert.All(calls, line => Assert.Contains(guests, guest => guest.DisplayName == line.DisplayName));

        // Calls of a round that closed before they were due are never said.
        var (closedTime, closed) = Chatter(perMinute: 600);
        Assert.Empty(closed.Look(round, TimeSpan.FromSeconds(2), guests, XocDiaLiveCau.None));
        closedTime.Advance(TimeSpan.FromSeconds(2));
        Assert.Empty(closed.Look(null, TimeSpan.Zero, guests, XocDiaLiveCau.None));
    }

    [Fact]
    public void A_guest_says_how_it_did_only_once_the_result_is_told()
    {
        var (time, chatter) = Chatter(perMinute: 600);
        var guests = Guests(300);
        var round = Round(7, guests, XocDiaLiveGate.Odd);
        time.Advance(TimeSpan.FromSeconds(4));
        Assert.Empty(chatter.Look(null, TimeSpan.Zero, guests, XocDiaLiveCau.None));

        // Four red: Chẵn — every guest of the round on Lẻ lost.
        chatter.Finished(round, reds: 4);
        time.Advance(TimeSpan.FromSeconds(4));
        var lost = chatter.Look(null, TimeSpan.Zero, guests, XocDiaLiveCau.None);
        Assert.InRange(lost.Count, 1, XocDiaLiveBotChatter.MaxBurst);
        Assert.All(lost, line => Assert.Contains(line.Text.Split(' ')[0].ToLowerInvariant(), Lost));

        // Guests who are gone say nothing.
        var (goneTime, gone) = Chatter(perMinute: 600);
        gone.Finished(round, reds: 3);
        goneTime.Advance(TimeSpan.FromSeconds(4));
        Assert.Empty(gone.Look(null, TimeSpan.Zero, [], XocDiaLiveCau.None));
    }

    [Fact]
    public void The_table_never_talks_over_its_ceiling_nor_when_off()
    {
        var (time, chatter) = Chatter(perMinute: 6);
        var guests = Guests(300);
        var round = Round(7, guests, XocDiaLiveGate.Even);
        chatter.Finished(round, reds: 2);
        time.Advance(TimeSpan.FromSeconds(4));
        Assert.Equal(5, chatter.Look(null, TimeSpan.Zero, guests, XocDiaLiveCau.None).Count);
        time.Advance(TimeSpan.FromSeconds(1));
        Assert.Empty(chatter.Look(null, TimeSpan.Zero, guests, XocDiaLiveCau.None));
        // 12 s on, the next idle line is surely due (6–12 s after the first look) and the budget holds one: one CHAT line. A tip may come too
        // (12–18 s after the first look) — tips are outside the chat budget (XocDiaLiveChatHumanTests).
        time.Advance(TimeSpan.FromSeconds(12));
        Assert.Single(chatter.Look(null, TimeSpan.Zero, guests, XocDiaLiveCau.None), line => line.TipAmount == 0);

        var off = new XocDiaLiveBotChatter(new XocDiaLiveBotOptions { Enabled = true }, time, new LiveChatClock(time, Calendar), NullLogger.Instance, new Random(1));
        off.Finished(round, reds: 2);
        time.Advance(TimeSpan.FromSeconds(30));
        Assert.Empty(off.Look(round, TimeSpan.FromSeconds(10), guests, XocDiaLiveCau.None));
    }

    private static readonly HashSet<string> Lost = [.. XocDiaLiveChatComposer.LostWords.Concat(XocDiaLiveChatComposer.LostSlang).Select(word => word.Split(' ')[0])];

    private static LivestreamChatLine Line(LivestreamChatKind kind, string sender, string? text) =>
        new(kind == LivestreamChatKind.Told ? null : 1, 306, kind, sender, text, null, null, At);

    private static XocDiaLiveBotOptions Options(params (string Key, string Value)[] values) =>
        XocDiaLiveBotOptions.From(new ConfigurationBuilder()
            .AddInMemoryCollection(values.Select(value => new KeyValuePair<string, string?>(XocDiaLiveBotOptions.Section + ":" + value.Key, value.Value)))
            .Build());

    private static readonly BusinessCalendar Calendar = BusinessCalendar.FromTimeZoneId(BusinessCalendar.DefaultTimeZoneId);

    private static (FakeTimeProvider Time, XocDiaLiveBotChatter Chatter) Chatter(int perMinute)
    {
        var time = new FakeTimeProvider(At);
        var options = new XocDiaLiveBotOptions { Enabled = true, ChatEnabled = true, ChatPerMinute = perMinute };
        return (time, new XocDiaLiveBotChatter(options, time, new LiveChatClock(time, Calendar), NullLogger.Instance, new Random(1)));
    }

    private static List<XocDiaLiveGuest> Guests(int count) => [.. Enumerable.Range(1, count).Select(id => new XocDiaLiveGuest(1_000 + id, "Khách " + id))];

    /// <summary>Every guest one chip on <paramref name="gate"/>, a second in.</summary>
    private static XocDiaLiveVirtualRound Round(long sessionId, IReadOnlyList<XocDiaLiveGuest> guests, XocDiaLiveGate gate) =>
        new(sessionId, TimeSpan.FromSeconds(40), [.. guests.Select(guest => new XocDiaLiveGuestBet(guest.PlayerId, guest.DisplayName, gate, 10_000, TimeSpan.FromSeconds(1)))]);
}
