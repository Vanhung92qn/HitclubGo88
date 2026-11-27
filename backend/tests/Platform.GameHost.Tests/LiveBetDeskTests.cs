using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Npgsql;
using NpgsqlTypes;
using Platform.Core.Identity;
using Platform.Core.Ledger;
using Platform.Core.Time;
using Platform.Core.Live;
using Platform.GameHost.Games.Live;
using Platform.GameHost.Games.Live.Chat;
using Platform.GameHost.Games.Live.Shell;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games.Live.Chat;
using Platform.Infrastructure.Games.Live.Money;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.Live.Money;
using Platform.Ledger.Tests.TaiXiu;
using static Platform.Ledger.Tests.Live.Money.LiveWorld;

namespace Platform.GameHost.Tests;

/// <summary>
/// The betting desk and the tables the live lanes use (docs/THIET-KE-LIVE.md §6.1), on real PostgreSQL: a table is read in one statement
/// and seen changing by whoever waits on it; a bet at the desk lands on the round of ours now open, through the bet writer; what a player
/// holds and what the round paid them reads back; with no round open the desk sends nothing.
/// </summary>
public sealed class LiveBetDeskTests(PostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_bet_at_the_desk_lands_on_the_open_round_and_the_table_shows_it_to_the_settlement()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await LiveWorld.CreateAsync(db, Ct);
        var alice = await world.Players.PlayerAsync(100_000, Ct);
        var tables = new LiveTables(world.Store, world.Catalog, TimeProvider.System, NullLogger<LiveTables>.Instance);
        await using var writer = new LiveBetWriter(world.Store, RetryJitter.None, TimeProvider.System, NullLogger<LiveBetWriter>.Instance);
        await writer.StartAsync(Ct);
        var desk = new LiveBetDesk(
            tables, writer, world.Store, new LiveTipStore(db.App, db.Ledger, TimeProvider.System), new CountingChat(),
            BusinessCalendar.FromTimeZoneId(BusinessCalendar.DefaultTimeZoneId), TimeProvider.System, NullLogger<LiveBetDesk>.Instance);
        Assert.Equal(GameId, Assert.Single(tables.Games));

        // No round of ours yet: nothing is sent.
        await tables.ReadAllAsync(Ct);
        var unsent = await desk.BetAsync(GameId, alice.Id, alice.LoginId, [new LiveBetLine(A, 10_000)], Ct);
        Assert.True(unsent.NoRound);
        Assert.NotEqual(Guid.Empty, unsent.RequestId);

        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, 7, Ct);
        await tables.ReadAllAsync(Ct);
        var opened = desk.TableOf(GameId)!;
        Assert.Equal((round.Id, LiveBetRoundStatus.Open, 7L, false), (opened.Table.Round!.Id, opened.Table.Round.Status, opened.Table.Dealer!.SessionId, opened.Table.Dealer.ResultIn));

        var answer = await desk.BetAsync(GameId, alice.Id, alice.LoginId, [new LiveBetLine(A, 6_000), new LiveBetLine(Tie, 1_000)], Ct);
        Assert.Equal(round.Id, answer.RoundId);
        Assert.Equal(LiveBetFate.Taken, answer.Placement.Answer!.Fate);
        // The answer names the request as the writer sent it (live-core-12): the round holds it under that id, and it reads taken.
        Assert.Equal(answer.RequestId, await db.ScalarAsync<Guid>("SELECT DISTINCT request_id FROM game.live_bet"));
        Assert.Equal(LiveRequestFate.Taken, await desk.ReadRequestAsync(GameId, alice.Id, round.Id, answer.RequestId, Ct));
        Assert.Equal(LiveRequestFate.Unknown, await desk.ReadRequestAsync(GameId, alice.Id, round.Id, unsent.RequestId, Ct));

        // A watcher of the table sees the change, the totals in it.
        var waiting = desk.WaitForChangeAsync(GameId, opened.Version, Ct);
        await tables.ReadAllAsync(Ct);
        var bet = await waiting;
        Assert.True(bet.Version > opened.Version);
        Assert.Equal((6_000L, 1_000L), (bet.Table.Totals[A], bet.Table.Totals[Tie]));
        Assert.Equal(7_000, (await desk.StandingAsync(round.Id, alice.Id, Ct)).Stake);

        await world.CloseAndSettleOnAsync(lease, round, "A", Ct);
        await tables.ReadAllAsync(Ct);
        var settled = desk.TableOf(GameId)!;
        Assert.Equal(LiveBetRoundStatus.Settled, settled.Table.Round!.Status);
        Assert.Equal((7L, "A"), (settled.Results[0].SessionId, settled.Results[0].ResultRaw));
        Assert.Equal(11_700, (await desk.StandingAsync(round.Id, alice.Id, Ct)).Returned);
        Assert.Equal(100_000 - 7_000 + 11_700, await world.BalanceAsync(alice.Main, Ct));

        // Read again with nothing changed: the same view, the same version.
        await tables.ReadAllAsync(Ct);
        Assert.Equal(settled.Version, desk.TableOf(GameId)!.Version);
    }

    /// <summary>
    /// A tip at the desk (live-core-3): taken with the tipper's balance after it; a second tip of the same player while the first is on its
    /// way is busy, nothing sent; an amount no tip may be, or a game whose table this host does not read, refused before any database work.
    /// </summary>
    /// <summary>
    /// Gate G5 (part B2 of docs/THIET-KE-CHI-TIET-NGUOI-CHOI.md): every Live page's bet and tip comes through the desk, so a person the admin
    /// banned from the game is refused there — the ban's words, nothing sent to the writer, no coin moved — and another bets as before.
    /// </summary>
    [Fact]
    public async Task A_bet_and_a_tip_of_a_person_banned_from_the_game_are_refused_at_the_desk_and_move_nothing()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await LiveWorld.CreateAsync(db, Ct);
        var (alice, bob) = (await world.Players.PlayerAsync(100_000, Ct), await world.Players.PlayerAsync(100_000, Ct));
        var store = new FakeRestrictionStore();
        store.Ban(alice.Id, GameId);
        var time = new FakeTimeProvider(DateTimeOffset.UtcNow);
        var restrictions = new PlayerRestrictions(
            store, new DatabaseWork(null!, time, new DatabaseGate(RealtimeMetrics.Unread, time)), null!, time, NullLogger<PlayerRestrictions>.Instance, []);
        await restrictions.ReadAsync(Ct);
        var tables = new LiveTables(world.Store, world.Catalog, TimeProvider.System, NullLogger<LiveTables>.Instance);
        await using var writer = new LiveBetWriter(world.Store, RetryJitter.None, TimeProvider.System, NullLogger<LiveBetWriter>.Instance);
        await writer.StartAsync(Ct);
        var desk = new LiveBetDesk(
            tables, writer, world.Store, new LiveTipStore(db.App, db.Ledger, TimeProvider.System), new CountingChat(),
            BusinessCalendar.FromTimeZoneId(BusinessCalendar.DefaultTimeZoneId), TimeProvider.System, NullLogger<LiveBetDesk>.Instance, restrictions);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, 7, Ct);
        await tables.ReadAllAsync(Ct);

        var refused = await desk.BetAsync(GameId, alice.Id, alice.LoginId, [new LiveBetLine(A, 6_000)], Ct);
        Assert.Equal(IdentityMessages.GameBanned, refused.Banned);
        Assert.True(refused.NoRound);
        var tip = await desk.TipAsync(GameId, new Session(alice.Id, alice.LoginId, $"user{alice.Id}", $"name{alice.Id}"), 10_000, Ct);
        Assert.Equal((LiveTipFate.Refused, IdentityMessages.GameBanned), (tip.Fate, tip.Banned));
        Assert.Equal(100_000, await world.BalanceAsync(alice.Main, Ct));

        var taken = await desk.BetAsync(GameId, bob.Id, bob.LoginId, [new LiveBetLine(A, 6_000)], Ct);
        Assert.Equal((round.Id, LiveBetFate.Taken, (string?)null), (taken.RoundId, taken.Placement.Answer!.Fate, taken.Banned));
        Assert.Equal(bob.Id, await db.ScalarAsync<long>("SELECT DISTINCT player_id FROM game.live_bet"));
    }

    [Fact]
    public async Task A_tip_at_the_desk_is_taken_once_at_a_time_a_player_and_refused_when_it_cannot_be_one()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await LiveWorld.CreateAsync(db, Ct);
        var alice = await world.Players.PlayerAsync(100_000, Ct);
        var chat = new CountingChat();
        var (tables, desk) = Desk(db, world, TimeProvider.System, chat);
        var session = new Session(alice.Id, alice.LoginId, $"user{alice.Id}", $"name{alice.Id}");

        // Before the table's first read the game is none of this host's: nothing to tip.
        Assert.Equal(LiveTipAnswer.Refused(LiveTipRefusal.GameClosed), await desk.TipAsync(GameId, session, 10_000, Ct));
        await tables.ReadAllAsync(Ct);

        // The first is on its way as soon as it is asked (its player marked before any await): the second, meanwhile, is busy.
        var first = desk.TipAsync(GameId, session, 10_000, Ct);
        Assert.Equal(LiveTipAnswer.Busy, await desk.TipAsync(GameId, session, 5_000, Ct));
        var taken = await first;
        Assert.Equal((LiveTipFate.Taken, (long?)90_000), (taken.Fate, taken.Balance));
        Assert.Equal(LiveTipFate.Taken, (await desk.TipAsync(GameId, session, 5_000, Ct)).Fate);
        Assert.Equal(85_000, await world.BalanceAsync(alice.Main, Ct));

        Assert.Equal(LiveTipAnswer.Refused(LiveTipRefusal.Malformed), await desk.TipAsync(GameId, session, 0, Ct));
        Assert.Equal(LiveTipAnswer.Refused(LiveTipRefusal.Malformed), await desk.TipAsync(GameId, session, LiveTipStore.MostAmount + 1, Ct));
        Assert.Equal(LiveTipAnswer.Refused(LiveTipRefusal.GameClosed), await desk.TipAsync(305, session, 10_000, Ct));
        Assert.Equal(85_000, await world.BalanceAsync(alice.Main, Ct));

        // Woken after each COMMIT of a taken tip — its chat line to be told — and by nothing else.
        Assert.Equal(2, chat.Wakes);
    }

    /// <summary>
    /// A tip whose COMMIT went through and whose answer was lost (review of live-core-3, M1): the desk asks again with the SAME order — its
    /// key finds the tip applied — and answers it taken, the player charged once. A desk that built a new order for its next attempt would
    /// charge twice and say nothing.
    /// </summary>
    [Fact]
    public async Task A_tip_whose_commit_answer_was_lost_is_asked_again_as_the_same_order_and_charged_once()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await LiveWorld.CreateAsync(db, Ct);
        var alice = await world.Players.PlayerAsync(100_000, Ct);
        var lost = new AnswerLostOnce(new LiveTipStore(db.App, db.Ledger, TimeProvider.System));
        var (tables, desk) = Desk(db, world, TimeProvider.System, new CountingChat(), lost);
        await tables.ReadAllAsync(Ct);

        var answer = await desk.TipAsync(GameId, new Session(alice.Id, alice.LoginId, $"user{alice.Id}", $"name{alice.Id}"), 10_000, Ct);

        Assert.Equal((LiveTipFate.Taken, (long?)90_000), (answer.Fate, answer.Balance));
        Assert.Equal(2, lost.Orders.Count);
        Assert.Equal(lost.Orders[0], lost.Orders[1]);
        Assert.Equal(90_000, await world.BalanceAsync(alice.Main, Ct));
        Assert.Equal(1, await db.ScalarAsync<long>("SELECT count(*) FROM game.live_tip"));
    }

    /// <summary>The desk's ranking is today's business day in Việt Nam — 00:00 there is 17:00 UTC — not the UTC day (CLAUDE.md rule 14).</summary>
    [Fact]
    public async Task The_desks_top_tippers_are_those_of_the_business_day_in_viet_nam()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await LiveWorld.CreateAsync(db, Ct);
        var dave = await world.Players.PlayerAsync(100_000, Ct);
        var erin = await world.Players.PlayerAsync(100_000, Ct);
        var tips = new LiveTipStore(db.App, db.Ledger, TimeProvider.System);
        // 00:05 of 13 November in Việt Nam: 17:05 UTC of the 12th.
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 11, 12, 17, 5, 0, TimeSpan.Zero));
        var (_, desk) = Desk(db, world, clock);
        await TipAtAsync(db, tips, dave, 30_000, new DateTimeOffset(2026, 11, 12, 16, 59, 0, TimeSpan.Zero));
        await TipAtAsync(db, tips, erin, 10_000, new DateTimeOffset(2026, 11, 12, 17, 1, 0, TimeSpan.Zero));

        Assert.Equal([(erin.Id, 10_000L)], (await desk.ReadTopTippersAsync(GameId, 10, Ct)).Select(t => (t.PlayerId, t.Amount)));
    }

    /// <summary>
    /// A bet whose caller stops waiting once it is handed over (review of live-core-12): the desk throws an OperationCanceledException that
    /// names the request — and the request, still taken by the writer, reads taken by that name.
    /// </summary>
    [Fact]
    public async Task A_bet_not_waited_for_names_its_request_and_the_request_reads_taken_once_written()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await LiveWorld.CreateAsync(db, Ct);
        var alice = await world.Players.PlayerAsync(100_000, Ct);
        var (tables, desk, writer) = DeskWithWriter(db, world);
        await using var running = writer;
        await writer.StartAsync(Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, 7, Ct);
        await tables.ReadAllAsync(Ct);

        using var stop = new CancellationTokenSource();
        await stop.CancelAsync();
        var canceled = await Assert.ThrowsAsync<LiveBetCanceledException>(
            () => desk.BetAsync(GameId, alice.Id, alice.LoginId, [new LiveBetLine(A, 6_000)], stop.Token));

        Assert.Equal(round.Id, canceled.RoundId);
        for (var waited = 0; await desk.ReadRequestAsync(GameId, alice.Id, round.Id, canceled.RequestId, Ct) != LiveRequestFate.Taken; waited++)
        {
            Assert.True(waited < 200, "The handed-over request was never written.");
            await Task.Delay(50, Ct);
        }

        Assert.Equal(100_000 - 6_000, await world.BalanceAsync(alice.Main, Ct));
    }

    private static (LiveTables Tables, LiveBetDesk Desk) Desk(TestDatabase db, LiveWorld world, TimeProvider time) => Desk(db, world, time, new CountingChat());

    private static (LiveTables Tables, LiveBetDesk Desk, LiveBetWriter Writer) DeskWithWriter(TestDatabase db, LiveWorld world)
    {
        var tables = new LiveTables(world.Store, world.Catalog, TimeProvider.System, NullLogger<LiveTables>.Instance);
        var writer = new LiveBetWriter(world.Store, RetryJitter.None, TimeProvider.System, NullLogger<LiveBetWriter>.Instance);
        return (tables, new LiveBetDesk(
            tables, writer, world.Store, new LiveTipStore(db.App, db.Ledger, TimeProvider.System), new CountingChat(),
            BusinessCalendar.FromTimeZoneId(BusinessCalendar.DefaultTimeZoneId), TimeProvider.System, NullLogger<LiveBetDesk>.Instance), writer);
    }

    private static (LiveTables Tables, LiveBetDesk Desk) Desk(TestDatabase db, LiveWorld world, TimeProvider time, CountingChat chat, ILiveTipStore? tips = null)
    {
        var tables = new LiveTables(world.Store, world.Catalog, TimeProvider.System, NullLogger<LiveTables>.Instance);
        var writer = new LiveBetWriter(world.Store, RetryJitter.None, TimeProvider.System, NullLogger<LiveBetWriter>.Instance);
        return (tables, new LiveBetDesk(
            tables, writer, world.Store, tips ?? new LiveTipStore(db.App, db.Ledger, TimeProvider.System), chat,
            BusinessCalendar.FromTimeZoneId(BusinessCalendar.DefaultTimeZoneId), time, NullLogger<LiveBetDesk>.Instance));
    }

    /// <summary>A tip taken, then moved in time as the owner (the runtime role cannot).</summary>
    private static async Task TipAtAsync(TestDatabase db, LiveTipStore tips, TestPlayer player, long amount, DateTimeOffset at)
    {
        var order = new LiveTipOrder(Guid.NewGuid(), await tips.NextTipIdAsync(Ct), GameId, player.Id, player.LoginId, $"name{player.Id}", amount, null, null);
        Assert.NotNull((await tips.TipAsync(order, Ct)).Taken);
        await using var move = db.Admin.CreateCommand("UPDATE game.live_tip SET tipped_at = $1 WHERE id = $2");
        move.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.TimestampTz, Value = at });
        move.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = order.TipId });
        Assert.Equal(1, await move.ExecuteNonQueryAsync(Ct));
    }

    /// <summary>The tips' store, the answer of its first tip lost after its COMMIT — as a connection that broke while the answer came back.</summary>
    private sealed class AnswerLostOnce(ILiveTipStore store) : ILiveTipStore
    {
        public List<LiveTipOrder> Orders { get; } = [];

        public Task<long> NextTipIdAsync(CancellationToken cancellationToken) => store.NextTipIdAsync(cancellationToken);

        public async Task<LiveTipResult> TipAsync(LiveTipOrder order, CancellationToken cancellationToken)
        {
            Orders.Add(order);
            var result = await store.TipAsync(order, cancellationToken);
            return Orders.Count > 1
                ? result
                : throw new LedgerOutcomeUnknownException(
                    IdempotencyKey.From($"live:tip:{order.RequestId:N}"), new TimeoutException("The COMMIT's answer was lost."));
        }

        public Task<IReadOnlyList<LiveTipper>> ReadTopTippersAsync(short gameId, DateTimeOffset from, DateTimeOffset until, int count, CancellationToken cancellationToken) =>
            store.ReadTopTippersAsync(gameId, from, until, count, cancellationToken);
    }

    /// <summary>A chat with no room, counting its wakes: what the desk asks of the chat after a tip's COMMIT.</summary>
    private sealed class CountingChat : ILivestreamChat
    {
        public int Wakes { get; private set; }

        public LivestreamChatRoom? RoomOf(short gameId) => null;

        public LivestreamChatRoom? RoomOfC5(string roomId) => null;

        public Task<LivestreamChatRefusal?> SayAsync(short gameId, Session session, string? written, CancellationToken cancellationToken) =>
            Task.FromResult<LivestreamChatRefusal?>(LivestreamChatRefusal.NoRoom);

        public void Tell(short gameId, string senderName, string text)
        {
        }

        public Task<IReadOnlyList<LivestreamChatLine>> RecentAsync(short gameId, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<LivestreamChatLine>>([]);

        public IDisposable Listen(short gameId, ILivestreamChatListener listener) => throw new InvalidOperationException("No room to listen to.");

        public void Wake() => Wakes++;
    }
}
