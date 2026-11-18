using System.Globalization;
using Games.TaiXiu.C5Jackpot;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Platform.Core.Identity;
using Platform.Core.Live;
using Platform.Core.Time;
using Platform.GameHost.Games.Live.Shell;
using Platform.GameHost.Games.TaiXiu.C5Jackpot;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Bots;
using Platform.Infrastructure.Games.Crowd;
using Platform.Infrastructure.Games.Live.Money;
using Platform.Infrastructure.Games.TaiXiu.C5Jackpot;

namespace Platform.GameHost.Tests;

/// <summary>
/// 🔴 What Tài Xỉu Jackpot's virtual table tells the core's close of the guests it showed (ILiveShownStakes, owner 2026-11-18: a Sunwin pop on the
/// round is shared among our players and the guests shown, by stake, as 305/306): every chip the page was shown by the close, one line a guest and
/// gate; nobody while off or hidden; "not known" for a round this host never drew or drew before it knew its crowd; drawn on every host as the round
/// opens, a page or not — the host holding the lease may have none. Pure: no database.
/// </summary>
public sealed class TaiXiuC5JackpotShownStakesTests
{
    private static readonly BusinessCalendar Vietnam = BusinessCalendar.FromTimeZoneId(BusinessCalendar.DefaultTimeZoneId);

    // 20:00 in Vietnam: the evening's full table.
    private static readonly DateTimeOffset Opens = new(2026, 11, 18, 13, 0, 0, TimeSpan.Zero);

    [Fact]
    public void The_close_is_told_on_each_gate_every_guest_chip_the_page_was_shown_by_it()
    {
        var table = Table(new TestBotKnobs(), out _);
        var round = Round(id: 7, sessionId: 553_720);

        // The page's path: a page open as the round takes bets, then at our close.
        var plan = table.PlanOf(round)!;
        var (shown, players) = table.ShownAt(round with { Status = LiveBetRoundStatus.Closed }, round.ClosesAt);
        var told = table.AtClose(round.SessionId)!;

        Assert.Equal(TaiXiuC5JackpotRules.Gid, table.GameId);
        Assert.NotEmpty(told);
        Assert.True(told.Count >= 20, $"only {told.Count} lines: the table showed too few guests to prove anything");
        Assert.Equal(
            shown.OrderBy(gate => gate.Key).Select(gate => (gate.Key, gate.Value)),
            told.GroupBy(line => line.Gate).OrderBy(gate => gate.Key).Select(gate => (gate.Key, gate.Sum(line => line.Amount))));
        Assert.All(players, gate => Assert.Equal(gate.Value, told.Count(line => line.Gate == gate.Key)));
        Assert.Equal(told.Count, told.Select(line => (line.GuestId, line.Gate)).Distinct().Count());
        var names = table.GuestsOf(round).ToDictionary(guest => guest.PlayerId, guest => guest.DisplayName);
        Assert.All(told, line =>
        {
            Assert.Equal(names[line.GuestId], line.Name);
            Assert.Contains(line.Gate, TaiXiuC5JackpotWire.Gates);
            Assert.True(line.Amount > 0);
        });
        Assert.Equal(plan.Bets.Sum(bet => bet.Amount), told.Sum(line => line.Amount));
    }

    [Fact]
    public void The_close_is_told_nobody_while_the_table_is_off_or_the_round_was_drawn_hidden()
    {
        var off = new TaiXiuC5JackpotVirtualTable(
            new TaiXiuC5JackpotCrowd(new TaiXiuC5JackpotBotOptions { Enabled = false }, Uses(), Vietnam), new TestBotKnobs());
        Assert.Null(off.PlanOf(Round()));
        Assert.Empty(off.AtClose(553_720)!);

        // Drawn while the bot settings hide the game's bots: a plan with no guest, known — our players share a pop of it.
        var knobs = new TestBotKnobs();
        var table = Table(knobs, out _);
        knobs.InForce[TaiXiuC5JackpotRules.Gid] = TestBotKnobs.Seed(TaiXiuC5JackpotRules.Gid) with { Visible = false };
        var hidden = Round(id: 7, sessionId: 553_720);
        Assert.Empty(table.PlanOf(hidden)!.Bets);
        Assert.Empty(table.AtClose(hidden.SessionId)!);

        // Drawn once: shown again mid-round, the round stays as the page saw it; the next one has its guests.
        knobs.InForce[TaiXiuC5JackpotRules.Gid] = TestBotKnobs.Seed(TaiXiuC5JackpotRules.Gid);
        Assert.Empty(table.PlanOf(hidden)!.Bets);
        Assert.Empty(table.AtClose(hidden.SessionId)!);
        Assert.NotEmpty(table.PlanOf(Round(id: 8, sessionId: 553_721))!.Bets);
        Assert.NotEmpty(table.AtClose(553_721)!);
    }

    [Fact]
    public void A_round_this_host_never_drew_or_drew_before_it_knew_its_crowd_is_not_known()
    {
        var table = Table(new TestBotKnobs(), out _);
        table.PlanOf(Round(id: 7, sessionId: 553_720));
        Assert.Null(table.AtClose(553_799));

        // Remembered for its last rounds only.
        for (var id = 8L; id < 8 + TaiXiuC5JackpotVirtualTable.PlansKept; id++)
        {
            table.PlanOf(Round(id: id, sessionId: 553_720 + id));
        }

        Assert.Null(table.AtClose(553_720));
        Assert.NotNull(table.AtClose(553_720 + 8 + TaiXiuC5JackpotVirtualTable.PlansKept - 1));

        // The crowd's names never read yet (a host just started): it shows nobody, and cannot say nobody was shown.
        var unread = new TaiXiuC5JackpotVirtualTable(
            new TaiXiuC5JackpotCrowd(new TaiXiuC5JackpotBotOptions { Enabled = true }, Uses(), Vietnam), new TestBotKnobs());
        Assert.Empty(unread.PlanOf(Round())!.Bets);
        Assert.Null(unread.AtClose(553_720));

        // The bot layer's settings not read yet: likewise.
        var unsettled = new TaiXiuC5JackpotCrowd(new TaiXiuC5JackpotBotOptions { Enabled = true }, CrowdUses.Unknown, Vietnam);
        unsettled.Know(Names());
        var early = new TaiXiuC5JackpotVirtualTable(unsettled, new TestBotKnobs());
        Assert.Empty(early.PlanOf(Round())!.Bets);
        Assert.Null(early.AtClose(553_720));
    }

    [Fact]
    public void The_follower_draws_our_open_round_with_no_page_and_the_close_is_told_what_a_page_elsewhere_was_shown()
    {
        // The host holding the lease: no page, no chat — only the follower looks at the table.
        var lease = Table(new TestBotKnobs(), out var crowd);
        var round = Round(id: 7, sessionId: 553_720);
        var desk = new TableDesk(round);
        var follower = new TaiXiuC5JackpotGuestFollower(crowd, desk, lease, TimeProvider.System, NullLogger<TaiXiuC5JackpotGuestFollower>.Instance);

        Assert.Null(lease.AtClose(round.SessionId));
        follower.Follow();
        var told = lease.AtClose(round.SessionId)!;

        // Another host, whose page drew the round itself: the same chips.
        var page = Table(new TestBotKnobs(), out _);
        page.PlanOf(round);
        Assert.NotEmpty(told);
        Assert.Equal(page.AtClose(round.SessionId), told);

        // A round no longer taking bets is not drawn by the follower: what a page never saw open is not what it was shown.
        var closed = Table(new TestBotKnobs(), out var later);
        new TaiXiuC5JackpotGuestFollower(later, new TableDesk(round with { Status = LiveBetRoundStatus.Closed }), closed, TimeProvider.System,
            NullLogger<TaiXiuC5JackpotGuestFollower>.Instance).Follow();
        Assert.Null(closed.AtClose(round.SessionId));
    }

    private static TaiXiuC5JackpotVirtualTable Table(TestBotKnobs knobs, out TaiXiuC5JackpotCrowd crowd)
    {
        crowd = new TaiXiuC5JackpotCrowd(new TaiXiuC5JackpotBotOptions { Enabled = true }, Uses(), Vietnam);
        crowd.Know(Names());
        return new TaiXiuC5JackpotVirtualTable(crowd, knobs);
    }

    private static CrowdUses Uses() => CrowdUses.From(new ConfigurationBuilder()
        .AddInMemoryCollection(new Dictionary<string, string?>
        {
            [CrowdUses.ReserveKey] = "400",
            [$"{CrowdUses.UsesKey}:327:Guests:Size"] = "60",
            [$"{CrowdUses.UsesKey}:327:Guests:StayMinutes"] = CrowdNames.StintMinutes.ToString(CultureInfo.InvariantCulture),
        })
        .Build());

    private static List<TaiXiuC5JackpotCrowdName> Names() =>
        [.. Enumerable.Range(1, 1_000).Select(i => new TaiXiuC5JackpotCrowdName(5_000 + i, "khách " + i.ToString(CultureInfo.InvariantCulture), DateTimeOffset.UnixEpoch))];

    private static LiveBetRoundRecord Round(long id = 7, long sessionId = 553_720) =>
        new(id, TaiXiuC5JackpotRules.Gid, sessionId, LiveBetRoundStatus.Open, Opens, Opens.AddSeconds(17), Opens.AddSeconds(19), null, null, null, null, null);

    /// <summary>A desk that knows one table — the game's, with <paramref name="round"/> as ours — and nothing else.</summary>
    private sealed class TableDesk(LiveBetRoundRecord round) : ILiveBetDesk
    {
        public LiveTableView? TableOf(short gameId) => gameId == TaiXiuC5JackpotRules.Gid
            ? new LiveTableView(1, new LiveTableRead(gameId, null, round, new Dictionary<short, long>(), 0, new Dictionary<short, int>()), [])
            : null;

        public Task<LiveTableView> WaitForChangeAsync(short gameId, long sinceVersion, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<LiveDeskAnswer> BetAsync(short gameId, long playerId, long loginId, IReadOnlyList<LiveBetLine> lines, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<LiveRequestFate> ReadRequestAsync(short gameId, long playerId, long roundId, Guid requestId, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<LivePlayerStanding> StandingAsync(long roundId, long playerId, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<LivePlayerRounds> ReadPlayerRoundsAsync(short gameId, long playerId, int skip, int limit, bool inPlayToo, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<LiveTipAnswer> TipAsync(short gameId, Session session, long amount, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<IReadOnlyList<LiveTipper>> ReadTopTippersAsync(short gameId, int count, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<LiveRoundBets?> ReadRoundBetsAsync(short gameId, long sessionId, int limit, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<IReadOnlyList<LiveWinner>> ReadTopWinnersAsync(short gameId, int count, CancellationToken cancellationToken) => throw new NotSupportedException();
    }
}
