using System.Diagnostics.Metrics;
using System.Text.Json.Nodes;
using Platform.Core.Identity;
using Platform.Core.Ledger;
using Platform.GameHost.Games.TienLen;
using Platform.GameHost.Realtime;
using Platform.GameHost.Tables;
using Platform.GameHost.Tests.TienLen;
using Platform.Infrastructure.Tables;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.Tables;
using Platform.Ledger.Tests.TaiXiu;
using Platform.Protocol;
using Platform.Protocol.Tables;
using Platform.Protocol.TienLen;
using static Platform.GameHost.Tests.TienLen.TestCards;

namespace Platform.GameHost.Tests.Tables;

/// <summary>
/// THE REAL TABLE OVER THE REAL STORE (step P6.2a): one <see cref="TableActor"/> of the real Tiến Lên game whose money
/// is <see cref="CardTableStore"/> on PostgreSQL — real players, real logins, the ledger. The frame's own tests script
/// <see cref="FakeTableStore"/> and cannot be pointed at a database as they are (that is the slice's, P6.L); these few
/// rounds are the same table through the same seam with nothing faked below it: a round held, played and settled with
/// its chop money; a seat the hold refuses; a round voided by a stop.
/// </summary>
public sealed class TableActorOnPostgresTests(PostgresFixture fixture)
{
    private const long Stake = 1_000;
    private const long Funds = 5_000_000;

    /// <summary>Tiến Lên's rake: 2 % of what the winner collects for the cards left.</summary>
    private const int Rate = 200;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>
    /// The round of <see cref="TienLenTableRunTests.A_chop_that_ends_a_round_at_a_real_table_is_told_by_no_251_and_paid_in_the_rounds_one_settlement"/>,
    /// move for move — there against the fake store, here against the ledger: the same settlement, and every number a
    /// socket reads in its 252 is a balance the database holds.
    /// </summary>
    [Fact]
    public async Task A_round_of_Tien_Len_is_held_played_and_settled_on_the_ledger_and_the_result_tells_the_balances_the_database_holds()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var real = await RealTable.OpenAsync(db, places: 4);
        var (first, second, third) = (await real.SitAsync(), await real.SitAsync(), await real.SitAsync());
        var coins = await real.Cards.CoinsAsync();
        await real.AdvanceAsync(TablePolicy.Default.SnapshotQuiet);
        await real.SayAsync(second, TableWire.Ready);
        await real.SayAsync(third, TableWire.Ready);
        real.Dealing.Plan(DealOf(
            firstSeat: 0,
            "3c 4c 5c 6c 7c 8c 9c 10c Jc 3s 9s 10s Qs",
            "3h 4h 5h 6h 7h 8h 9h 10h Jh Ks Kc Kd Kh",
            "4d 5d 6d 7d 8d 9d 10d Jd Qd 2h 6s 7s 8s"));

        await real.SayAsync(first, TableWire.Ready);

        // Dealt: the hold is on the ledger — 100 stakes a seat, out of the main account into the seat's table stack.
        var round = await real.Cards.Db.ScalarAsync<long>("SELECT id FROM game.card_round");
        Assert.Equal((CardRoundStatus.Playing, 3, 100 * Stake, Rate), await HeldAsync(real, round));
        foreach (var seat in new[] { first, second, third })
        {
            Assert.Equal((Funds - (100 * Stake), 100 * Stake), (await real.Cards.MainAsync(seat.Player), await real.Cards.StackAsync(seat.Player)));
            Assert.Single(seat.Watch.Of(TienLenWire.Deal));
        }

        (RealSeat Seat, string? Cards)[] moves =
        [
            (first, "3c 4c 5c 6c 7c 8c 9c 10c Jc"), (second, "3h 4h 5h 6h 7h 8h 9h 10h Jh"), (third, "4d 5d 6d 7d 8d 9d 10d Jd Qd"),
            (first, null), (second, null), (third, "2h"), (first, null), (second, "Ks Kc Kd Kh"),
        ];
        foreach (var (seat, cards) in moves)
        {
            await real.SayAsync(seat, cards is null ? TienLenWire.Pass : TienLenWire.Play, cards is null ? Pass() : Play(cards));
        }

        // Settled: the third seat owes its three cards and the two, the first its four cards; the second collects the
        // seven cards less the rake — taken from them alone — and the six of the chop on top.
        var settled = (await real.Cards.RoundAsync(round))!;
        Assert.Equal((CardRoundStatus.Settled, 7_000L, 140L, true), (settled.Status, settled.Collected, settled.Rake, settled.Ended));
        Assert.Equal(
            ((Funds - 4_000, 0L), (Funds + 12_860, 0L), (Funds - 9_000, 0L)),
            (await MoneyAsync(real, first), await MoneyAsync(real, second), await MoneyAsync(real, third)));
        Assert.Equal(140, await real.Cards.HouseRakeAsync());
        Assert.Equal(coins, await real.Cards.CoinsAsync());
        Assert.Equal([TransactionKind.TableHold, TransactionKind.Settle], await real.Cards.TransactionsOfAsync(round));
        Assert.Equal(
            $"0:-4000:0:{Funds - 4_000},1:12860:140:{Funds + 12_860},2:-9000:0:{Funds - 9_000}",
            await real.Cards.Db.ScalarAsync<string>(
                $"SELECT string_agg(seat || ':' || net || ':' || rake || ':' || balance_after, ',' ORDER BY seat) FROM game.card_round_seat WHERE round_id = {round}"));
        Assert.True(await real.Cards.Db.ScalarAsync<bool>($"SELECT octet_length(record) > 0 AND record_format >= 1 FROM game.card_round WHERE id = {round}"));

        // What each socket read: the nets of the settlement and the balances it wrote.
        foreach (var seat in new[] { first, second, third })
        {
            Assert.Equal(
                $$"""{"cmd":252,"fP":{"uid":"{{second.Player.Id}}","dCs":{{Wire("Ks Kc Kd Kh")}},"m":{{Funds + 12_860}},"mX":12860},"ps":[{"uid":"{{first.Player.Id}}","m":{{Funds - 4_000}},"mX":-4000,"cs":{{Wire("3s 9s 10s Qs")}}},{"uid":"{{third.Player.Id}}","m":{{Funds - 9_000}},"mX":-9000,"cs":{{Wire("6s 7s 8s")}}}]}""",
                Assert.Single(seat.Watch.Of(TienLenWire.Finish)).ToJsonString());
        }

        Assert.Empty(real.Log.Errors);
        Assert.Equal(0, await real.Cards.CountAsync("game.player_notice"));
    }

    /// <summary>
    /// A seat that lost elsewhere since it sat down: the hold is refused for it — on the ledger's own read, in the hold's
    /// transaction — nobody is debited, the seat is stood up with its words, and the others are dealt under a NEW round
    /// id (the refused one is spent: its refusal is remembered). Then the host stops: the round is voided, every hold is
    /// back, and each seat has the words to read.
    /// </summary>
    [Fact]
    public async Task A_seat_the_hold_refuses_is_stood_up_the_rest_are_dealt_under_a_new_round_id_and_a_stop_voids_their_round_on_the_ledger()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var real = await RealTable.OpenAsync(db, places: 4);
        var (owner, poor, third) = (await real.SitAsync(), await real.SitAsync(funds: (100 * Stake) - 1), await real.SitAsync());
        var coins = await real.Cards.CoinsAsync();
        await real.AdvanceAsync(TablePolicy.Default.SnapshotQuiet);
        await real.SayAsync(poor, TableWire.Ready);
        await real.SayAsync(third, TableWire.Ready);
        real.Dealing.Plan(DealWith(firstSeat: 0, (0, "3s 4s"), (2, "5s 6s")));

        await real.SayAsync(owner, TableWire.Ready);
        await real.Writes.WrittenAsync();

        // Two ids were spent: the first is refused for good, the second holds the round of the two seats that can pay.
        Assert.Equal(
            "refused,held",
            await real.Cards.Db.ScalarAsync<string>("SELECT string_agg(CASE WHEN applied THEN 'held' ELSE 'refused' END, ',' ORDER BY round_id) FROM game.card_hold_answer"));
        var round = await real.Cards.Db.ScalarAsync<long>("SELECT id FROM game.card_round");
        Assert.Equal((CardRoundStatus.Playing, 2, 100 * Stake, Rate), await HeldAsync(real, round));
        Assert.Equal(((100 * Stake) - 1, 0L), await MoneyAsync(real, poor));
        Assert.Equal(TableWords.CannotCoverNextRound, poor.LeaveWords);
        Assert.Empty(poor.Watch.Of(TienLenWire.Deal));
        Assert.Equal(0, await real.Cards.CountAsync($"game.card_seat WHERE player_id = {poor.Player.Id} AND left_at IS NULL"));
        Assert.Single(owner.Watch.Of(TienLenWire.Deal));
        Assert.Single(third.Watch.Of(TienLenWire.Deal));
        Assert.Equal((Funds - (100 * Stake), 100 * Stake), await MoneyAsync(real, third));

        real.Table.Post(new Stop());
        await real.DrainAsync();
        await real.Writes.WrittenAsync();

        var voided = (await real.Cards.RoundAsync(round))!;
        Assert.Equal((CardRoundStatus.Voided, VoidReason.Stop, true), (voided.Status, voided.Reason, voided.Ended));
        Assert.Equal(((Funds, 0L), (Funds, 0L)), (await MoneyAsync(real, owner), await MoneyAsync(real, third)));
        Assert.Equal(coins, await real.Cards.CoinsAsync());
        Assert.Equal([TransactionKind.TableHold, TransactionKind.VoidRefund], await real.Cards.TransactionsOfAsync(round));
        Assert.Equal([TableWords.RoundVoidedByFault], await real.Cards.NoticesAsync(owner.Player));
        Assert.Equal([TableWords.RoundVoidedByFault], await real.Cards.NoticesAsync(third.Player));
        Assert.Empty(await real.Cards.NoticesAsync(poor.Player));
        Assert.True(real.Table.Glance.Closed);
        Assert.Equal((0L, 0L), (await real.Cards.CountAsync("game.card_seat WHERE left_at IS NULL"), await real.Cards.CountAsync("game.card_table WHERE status = 1")));
        Assert.Empty(real.Log.Errors);
    }

    private static async Task<(CardRoundStatus Status, int Dealt, long Hold, int RakeBasisPoints)> HeldAsync(RealTable real, long round)
    {
        var row = (await real.Cards.RoundAsync(round))!;
        return (row.Status, row.Dealt, row.Hold, row.RakeBasisPoints);
    }

    private static async Task<(long Main, long Stack)> MoneyAsync(RealTable real, RealSeat seat) =>
        (await real.Cards.MainAsync(seat.Player), await real.Cards.StackAsync(seat.Player));

    /// <summary>A player at the real table: the account it plays with, its binding, and what its socket was told.</summary>
    private sealed record RealSeat(TestPlayer Player, RoomBinding Binding, RecordingWatch Watch)
    {
        /// <summary>The words of the leave frame the socket read last, or null when it read none.</summary>
        public string? LeaveWords => Watch.Frames.LastOrDefault(frame => (long)frame[0]! == TableWire.LeaveRoomResponse) is { } frame ? (string)frame[5]! : null;
    }

    /// <summary>
    /// What a table hands the registry writer, written to the real store when the test lets the writer run — in the
    /// order it was handed over. (The writer itself is step P6.4b's.)
    /// </summary>
    private sealed class WritesToTheStore(ISeatRegistry store) : IRegistryWrites
    {
        private readonly Lock _lock = new();
        private readonly Queue<Func<Task>> _handed = new();

        public void SeatEnded(long seatRowId) => Hand(async () => Assert.IsType<StoreAnswer<bool>.Done>(await store.EndSeatAsync(seatRowId, CancellationToken.None)));

        public void SeatMayExist(SeatKey seat) => throw new InvalidOperationException("No seating of these tests loses its answer.");

        public void TableClosed(long tableId) => Hand(async () => Assert.IsType<StoreAnswer<bool>.Done>(await store.CloseTableAsync(tableId, CancellationToken.None)));

        public void Reported(TableReport report) => Hand(async () => Assert.IsType<StoreAnswer<long>.Done>(await store.RecordReportAsync(report, CancellationToken.None)));

        /// <summary>The writer catches up with everything handed over so far.</summary>
        public async Task WrittenAsync()
        {
            while (true)
            {
                Func<Task>? write;
                lock (_lock)
                {
                    if (!_handed.TryDequeue(out write))
                    {
                        return;
                    }
                }

                await write();
            }
        }

        private void Hand(Func<Task> write)
        {
            lock (_lock)
            {
                _handed.Enqueue(write);
            }
        }
    }

    /// <summary>
    /// One table of Tiến Lên on the host that holds slot 1 of a database of its own: the frame's parts as
    /// <see cref="TableWorld"/> puts them together, with the real store where that one has the fake. The table's clock
    /// is the test's; the database's is its own.
    /// </summary>
    private sealed class RealTable : IAsyncDisposable
    {
        private readonly CancellationTokenSource _stop = new();
        private readonly OwnMeters _meters = new();
        private readonly TableClock _clock;

        private RealTable(CardTableWorld cards, long tableId, int places)
        {
            Cards = cards;
            Writes = new WritesToTheStore(cards.Store);
            _clock = new TableClock(Time);
            Ids = new RoundIdPool(cards.Store, RetryJitter.None, Time, Log);
            var services = new TableServices(cards.Store, Ids, _clock, Dealing, Writes, RetryJitter.None, Time, TablePolicy.Default, new TableMetrics(_meters), Log)
            {
                Wire = global::Platform.Protocol.Tables.TableWireKind.Sunwin,
                ChatLine = Platform.GameHost.Games.TaiXiu.TaiXiuChatCommand.Line,
            };
            Table = new TableActor(new TableIdentity(tableId, new TienLenGame(global::Games.TienLen.TienLenVariants.LightBombsGameId), Stake, places, cards.Host), services, (_, _) => { });
        }

        public StagedClock Time { get; } = new(new DateTimeOffset(2026, 10, 10, 9, 0, 0, TimeSpan.Zero));

        public CardTableWorld Cards { get; }

        public WritesToTheStore Writes { get; }

        public RoundIdPool Ids { get; }

        public DealingSource Dealing { get; } = new();

        public RecordingLogger Log { get; } = new();

        public TableActor Table { get; }

        public static async Task<RealTable> OpenAsync(TestDatabase db, int places)
        {
            var cards = await CardTableWorld.CreateAsync(db);
            var real = new RealTable(cards, await cards.TableAsync(seats: places, stake: Stake), places);
            _ = real.Ids.RunAsync(real._stop.Token);
            await StagedClock.InRealTimeAsync(() => real.Ids.Left >= RoundIdPool.Block, () => "The pool of round ids was never filled from the database's sequence.");
            return real;
        }

        /// <summary>A new player sits down as a join does it: a reservation, the seat's row in the database, the confirmation.</summary>
        public async Task<RealSeat> SitAsync(long funds = Funds)
        {
            var player = await Cards.PlayerAsync(funds);
            var reserve = new TableAsk<Reservation>();
            Assert.Equal(Delivery.Taken, Table.TryPost(new Reserve(player.Id, reserve)));
            await DrainAsync();
            var reservation = (await reserve.WithinAsync(TimeSpan.Zero, Time, Ct)).Answer!;
            var seated = Assert.IsType<Seating.Seated>(await Cards.Store.SeatAsync(Cards.Host, new SeatKey(Table.TableId, reservation.Seat, player.Id), Ct));
            var standing = Assert.IsType<StoreAnswer<PlayerStanding>.Done>(await Cards.Store.ReadStandingAsync(player.Id, Ct)).Value;
            Assert.Equal(seated.SeatRowId, standing.Seat!.Id);
            var watch = new RecordingWatch(Time);
            var confirm = new TableAsk<RoomJoin.Joined>();
            var session = new Session(player.Id, player.LoginId, "user" + player.Id, "player" + player.Id);
            Assert.Equal(Delivery.Taken, Table.TryPost(new Confirm(reservation.Id, seated.SeatRowId, session, standing.Balances, watch, confirm)));
            await DrainAsync();
            return new RealSeat(player, (await confirm.WithinAsync(TimeSpan.Zero, Time, Ct)).Answer!.Binding, watch);
        }

        /// <summary>A room command from the seat's socket, as the gateway hands it over; the table takes its turns until nothing waits.</summary>
        public async Task SayAsync(RealSeat seat, long command, JsonObject? body = null)
        {
            body ??= [];
            body["cmd"] = command;
            var decoded = (JsonObject)WireCodec.DecodeMessagePack(WireCodec.EncodeMessagePack(body))!;
            Assert.Equal(Delivery.Taken, Table.TryPost(new RoomCommandReceived(seat.Binding, command, decoded)));
            await DrainAsync();
        }

        public async Task AdvanceAsync(TimeSpan by)
        {
            Time.Advance(by);
            _clock.FireDue();
            await DrainAsync();
        }

        public ValueTask DrainAsync() => Table.DrainAsync(_stop.Token);

        public async ValueTask DisposeAsync()
        {
            await _stop.CancelAsync();
            _stop.Dispose();
            _meters.Dispose();
        }

        private sealed class OwnMeters : IMeterFactory
        {
            private readonly List<Meter> _meters = [];

            public Meter Create(MeterOptions options)
            {
                var meter = new Meter(options);
                _meters.Add(meter);
                return meter;
            }

            public void Dispose()
            {
                foreach (var meter in _meters)
                {
                    meter.Dispose();
                }
            }
        }
    }
}
