using System.Text;
using Platform.Core.Cluster;
using Platform.Core.Identity;
using Platform.Core.Ledger;
using Platform.Infrastructure.Cluster;

namespace Platform.Ledger.Tests.Cluster;

/// <summary>
/// The bus's payloads (docs/THIET-KE-P4.md §4.4): versioned JSON under PostgreSQL's 8,000-byte NOTIFY limit, several events
/// each, a long login.ended split, order kept; what this build cannot read is refused, a kind it does not know skipped.
/// </summary>
public sealed class ClusterEventCodecTests
{
    [Fact]
    public void Events_come_back_as_they_were_sent_in_one_payload()
    {
        ClusterEvent[] events = [new LoginsEnded([7, 9], LoginEnd.Replaced), new PlayerLocked(42), new LoginsEnded([11], LoginEnd.SignedOut)];

        var payload = Assert.Single(ClusterEventCodec.Pack(events)).Text;

        Assert.True(ClusterEventCodec.TryUnpack(payload, out var back, out var problem), problem);
        Assert.Equal(3, back.Count);
        var first = Assert.IsType<LoginsEnded>(back[0]);
        Assert.Equal([7L, 9L], first.LoginIds);
        Assert.Equal(LoginEnd.Replaced, first.Reason);
        Assert.Equal(42, Assert.IsType<PlayerLocked>(back[1]).PlayerId);
        Assert.Equal(LoginEnd.SignedOut, Assert.IsType<LoginsEnded>(back[2]).Reason);
        // The wire, written out: the names are a contract between builds deployed side by side.
        Assert.StartsWith("""{"v":1,"e":[{"t":"login.ended","ids":[7,9],"r":3},{"t":"player.locked","p":42}""", payload, StringComparison.Ordinal);
    }

    [Fact]
    public void A_player_restricted_comes_back_as_it_was_sent()
    {
        ClusterEvent[] events = [new PlayerRestricted(42), new PlayerLocked(7)];

        var payload = Assert.Single(ClusterEventCodec.Pack(events)).Text;

        Assert.True(ClusterEventCodec.TryUnpack(payload, out var back, out var problem), problem);
        Assert.Equal(events, back);
        // The wire, written out (part B2 of docs/THIET-KE-CHI-TIET-NGUOI-CHOI.md §4.4).
        Assert.Equal("""{"v":1,"e":[{"t":"player.restricted","p":42},{"t":"player.locked","p":7}]}""", payload);
    }

    [Fact]
    public void A_players_badges_and_a_news_item_published_come_back_as_they_were_sent()
    {
        ClusterEvent[] events = [new PlayerInboxChanged(42, UnreadMail: 3, NewNews: true), new LobbyNewsPublished(), new PlayerInboxChanged(7, UnreadMail: 0, NewNews: false)];

        var payload = Assert.Single(ClusterEventCodec.Pack(events)).Text;

        Assert.True(ClusterEventCodec.TryUnpack(payload, out var back, out var problem), problem);
        Assert.Equal(events, back);
        // The wire, written out (docs/HOP-DONG-TAI-KHOAN-SANH.md §3.4).
        Assert.Equal("""{"v":1,"e":[{"t":"player.inbox","p":42,"u":3,"n":1},{"t":"lobby.news"},{"t":"player.inbox","p":7,"u":0,"n":0}]}""", payload);
    }

    [Fact]
    public void A_login_ended_too_long_for_one_payload_is_split_and_every_payload_stays_under_8000_bytes()
    {
        var ids = Enumerable.Range(0, 3000).Select(i => long.MaxValue - i).ToArray();

        var payloads = ClusterEventCodec.Pack([new LoginsEnded(ids, LoginEnd.Locked)]).Select(p => p.Text).ToList();

        Assert.True(payloads.Count > 1);
        Assert.All(payloads, p => Assert.InRange(Encoding.UTF8.GetByteCount(p), 1, 7900));
        var back = payloads.SelectMany(p => ClusterEventCodec.TryUnpack(p, out var events, out _) ? events : []).ToList();
        Assert.Equal(ids, back.Cast<LoginsEnded>().SelectMany(e => e.LoginIds));
        Assert.All(back.Cast<LoginsEnded>(), e => Assert.Equal(LoginEnd.Locked, e.Reason));
    }

    [Fact]
    public void Many_small_events_share_payloads_in_order_each_under_the_limit()
    {
        var events = Enumerable.Range(1, 2000).Select(i => (ClusterEvent)new PlayerLocked(i)).ToArray();

        var payloads = ClusterEventCodec.Pack(events).Select(p => p.Text).ToList();

        Assert.InRange(payloads.Count, 2, 20);
        Assert.All(payloads, p => Assert.True(Encoding.UTF8.GetByteCount(p) <= 7900));
        var back = payloads.SelectMany(p => ClusterEventCodec.TryUnpack(p, out var e, out _) ? e : []).Cast<PlayerLocked>().Select(e => e.PlayerId);
        Assert.Equal(Enumerable.Range(1, 2000).Select(i => (long)i), back);
    }

    [Fact]
    public void Each_payload_and_each_checked_event_count_their_events_as_the_receivers_do()
    {
        // Review P4.6 round 2 (F3): a payload that failed counted 1 among the events dropped, for up to 256 events in it.
        var ids = Enumerable.Range(0, 3000).Select(i => long.MaxValue - i).ToArray();
        ClusterEvent[] events = [new PlayerLocked(1), new LoginsEnded(ids, LoginEnd.Locked), new PlayerLocked(2)];

        var payloads = ClusterEventCodec.Pack(events);

        Assert.All(payloads, p => Assert.Equal(ClusterEventCodec.TryUnpack(p.Text, out var back, out _) ? back.Count : -1, p.Events));
        var pieces = ClusterEventCodec.Check(new LoginsEnded(ids, LoginEnd.Locked));
        Assert.True(pieces > 1, "a login.ended of 3,000 ids travels in pieces");
        Assert.Equal(2 + pieces, payloads.Sum(p => p.Events));
        Assert.Equal(1, ClusterEventCodec.Check(new PlayerLocked(3)));
    }

    [Theory]
    [InlineData("""{"v":2,"e":[]}""")]
    [InlineData("""{"e":[]}""")]
    [InlineData("""{"v":1}""")]
    [InlineData("""{"v":1,"e":[{"t":"login.ended","ids":["x"],"r":1}]}""")]
    [InlineData("not json")]
    public void A_payload_this_build_cannot_read_is_refused(string payload) =>
        Assert.False(ClusterEventCodec.TryUnpack(payload, out _, out _));

    [Fact]
    public void A_login_ended_of_a_reason_this_build_does_not_know_is_read_with_reason_unknown_and_the_events_beside_it_too()
    {
        // Review P4.6 round 5 (B5-1): a newer release's reason made the whole payload unreadable — the balances and the other
        // ends beside it lost. No receiver acts on the reason: the database decides (docs/THIET-KE-P4.md §4.5.3).
        const string Payload = """{"v":1,"e":[{"t":"player.locked","p":5},{"t":"login.ended","ids":[1],"r":3},{"t":"login.ended","ids":[2,3],"r":99}]}""";

        Assert.True(ClusterEventCodec.TryUnpack(Payload, out var events, out var problem), problem);

        Assert.Equal(3, events.Count);
        var unknown = Assert.IsType<LoginsEnded>(events[2]);
        Assert.Equal(LoginEnd.Unknown, unknown.Reason);
        Assert.Equal(new long[] { 2, 3 }, unknown.LoginIds);
        Assert.Equal(LoginEnd.Replaced, Assert.IsType<LoginsEnded>(events[1]).Reason);
    }

    [Fact]
    public void An_event_of_a_kind_this_build_does_not_know_is_skipped_and_the_rest_read() =>
        Assert.True(ClusterEventCodec.TryUnpack("""{"v":1,"e":[{"t":"table.opened","id":3},{"t":"player.locked","p":5}]}""", out var events, out _)
                    && Assert.IsType<PlayerLocked>(Assert.Single(events)).PlayerId == 5);

    [Fact]
    public void Balances_and_ticker_lines_come_back_as_sent_and_vietnamese_text_stays_unescaped()
    {
        ClusterEvent[] events =
        [
            new PlayerBalancesChanged(new PlayerBalances(42, Gold: 10_000_000, GoldSeq: 7, Safe: 5, SafeSeq: 2)),
            new LobbyTickerChanged(["Chào mừng", "Xu ảo miễn phí"]),
        ];

        var payload = Assert.Single(ClusterEventCodec.Pack(events)).Text;

        Assert.True(ClusterEventCodec.TryUnpack(payload, out var back, out var problem), problem);
        Assert.Equal(new PlayerBalances(42, 10_000_000, 7, 5, 2), Assert.IsType<PlayerBalancesChanged>(back[0]).Balances);
        Assert.Equal(["Chào mừng", "Xu ảo miễn phí"], Assert.IsType<LobbyTickerChanged>(back[1]).Lines);
        // The wire, written out: a contract between builds deployed side by side; UTF-8, not \u escapes six bytes long.
        Assert.Equal(
            """{"v":1,"e":[{"t":"player.balance","p":42,"g":10000000,"gs":7,"s":5,"ss":2},{"t":"lobby.ticker","lines":["Chào mừng","Xu ảo miễn phí"]}]}""",
            payload);
    }

    [Fact]
    public void A_ticker_too_long_for_one_payload_is_refused_when_published_never_split()
    {
        // 103 bytes a line with its quotes and comma: 79 lines pass 7,900 bytes, 70 do not.
        var lines = Enumerable.Repeat(new string('x', 100), 79).ToArray();

        Assert.Throws<ArgumentException>(() => ClusterEventCodec.Check(new LobbyTickerChanged(lines)));
        ClusterEventCodec.Check(new LobbyTickerChanged([.. lines.Take(70)]));
        Assert.Single(ClusterEventCodec.Pack([new LobbyTickerChanged([.. lines.Take(70)])]));
    }

    [Theory]
    [InlineData("""{"v":1,"e":[{"t":"player.balance","p":1,"g":2,"gs":3,"s":4}]}""")]
    [InlineData("""{"v":1,"e":[{"t":"player.balance","p":1,"g":"2","gs":3,"s":4,"ss":5}]}""")]
    [InlineData("""{"v":1,"e":[{"t":"lobby.ticker","lines":[null]}]}""")]
    [InlineData("""{"v":1,"e":[{"t":"lobby.ticker"}]}""")]
    public void A_balance_or_ticker_this_build_cannot_read_is_refused_whole(string payload) =>
        Assert.False(ClusterEventCodec.TryUnpack(payload, out _, out _));
}
