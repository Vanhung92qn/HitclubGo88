using System.Diagnostics.Metrics;
using System.Text.Json.Nodes;
using Platform.Core.Identity;
using Platform.Core.Ledger;
using Platform.GameHost.Realtime;
using Platform.GameHost.Tables;
using Platform.Infrastructure.Tables;
using Platform.Ledger.Tests.Correctness;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.Tables;
using Platform.Ledger.Tests.TaiXiu;
using Platform.Protocol;
using Platform.Protocol.Tables;

namespace Platform.GameHost.Tests.Tables;

/// <summary>
/// THE TABLE STACK THROUGH THE REAL TABLE OVER THE REAL STORE (docs/THIET-KE-VI-BAN.md; p6-framework-2): one
/// <see cref="TableActor"/> of a game of the table stack — the low-card game, counting down and buying in as Liêng does —
/// whose money is <see cref="CardTableStore"/> on PostgreSQL, nothing faked below the seam: chips bought with 699, a deal
/// that posts nothing, a settlement between the stacks, a seat that leaves and has its chips cashed out by its sitting's
/// end, and the ledger reconciled after it all.
/// </summary>
public sealed class TableStackOnPostgresTests(PostgresFixture fixture)
{
    private const long Stake = 500;
    private const long Funds = 1_000_000;
    private const long StartBetting = 708;

    private static readonly TimeSpan CountdownFor = TimeSpan.FromSeconds(15);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Chips_bought_dealt_settled_between_the_stacks_and_cashed_out_at_the_end_of_a_sitting_are_what_the_ledger_holds()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var real = await StackTable.OpenAsync(db);
        var (first, second) = (await real.SitAsync(), await real.SitAsync());
        var coins = await real.Cards.CoinsAsync();
        await real.AdvanceAsync(TablePolicy.Default.SnapshotQuiet);

        // T1: each buys chips; the table is told each seat's chips after the COMMIT, as the ledger holds them.
        await real.SayAsync(first, TableWire.BuyIn, new JsonObject { ["m"] = 10_000 });
        await real.SayAsync(second, TableWire.BuyIn, new JsonObject { ["m"] = 5_000 });
        Assert.Equal((Funds - 10_000, 10_000L), await MoneyAsync(real, first));
        Assert.Equal((Funds - 5_000, 5_000L), await MoneyAsync(real, second));
        Assert.Equal([10_000L, 5_000L], first.Watch.Of(TableWire.BuyIn).Select(frame => (long)frame["m"]!));

        // T2: ready, the countdown runs out, the deal — no posting; the round holds each seat's chips.
        await real.SayAsync(first, TableWire.Ready);
        await real.SayAsync(second, TableWire.Ready);
        var before = await LedgerProbe.SnapshotAsync(db, Ct);
        await real.AdvanceAsync(CountdownFor);
        var round = await real.Cards.Db.ScalarAsync<long>("SELECT id FROM game.card_round");
        LedgerProbe.AssertUnchanged(before, await LedgerProbe.SnapshotAsync(db, Ct));
        Assert.Equal((short)CardMoneyModel.TableStack, await real.Cards.Db.ScalarAsync<short>($"SELECT money_model FROM game.card_round WHERE id = {round}"));
        Assert.Equal(
            "0:10000,1:5000",
            await real.Cards.Db.ScalarAsync<string>($"SELECT string_agg(seat || ':' || hold, ',' ORDER BY seat) FROM game.card_round_seat WHERE round_id = {round}"));

        // T3: the table's clock ends the round — the lowest card pays the other a stake, between the stacks.
        await real.AdvanceAsync(LowCardPays.TableClock);
        var settled = (await real.Cards.RoundAsync(round))!;
        Assert.Equal((CardRoundStatus.Settled, Stake, 0L), (settled.Status, settled.Collected, settled.Rake));
        Assert.Equal(15_000L, (await MoneyAsync(real, first)).Stack + (await MoneyAsync(real, second)).Stack);
        Assert.Equal((Funds - 10_000, Funds - 5_000), ((await MoneyAsync(real, first)).Main, (await MoneyAsync(real, second)).Main));
        Assert.Equal(
            [TransactionKind.Settle],
            await KindsAsync(real, LedgerReferenceKind.TableStackRound, round));

        // T4: the second seat leaves once the result is shown; its sitting's end cashes its chips out, whole.
        await real.AdvanceAsync(LowCardPays.ResultPhaseOf(1));
        var secondChips = (await MoneyAsync(real, second)).Stack;
        var secondRow = await real.Cards.Db.ScalarAsync<long>($"SELECT id FROM game.card_seat WHERE player_id = {second.Player.Id}");
        var leave = new TableAsk<LeaveAnswer>();
        Assert.Equal(Delivery.Taken, real.Table.TryPost(new Leave(second.Session, second.Binding, leave)));
        await real.DrainAsync();
        await real.Writes.WrittenAsync();

        Assert.Equal((Funds - 5_000 + secondChips, 0L), await MoneyAsync(real, second));
        Assert.Equal([TransactionKind.TableBuyIn, TransactionKind.TableCashOut], await KindsAsync(real, LedgerReferenceKind.CardSeat, secondRow));
        Assert.Equal(coins, await real.Cards.CoinsAsync());
        Assert.Empty(real.Log.Errors);
        await LedgerProbe.AssertReconciledAsync(db, (await LedgerProbe.SnapshotAsync(db, Ct)).Transactions, Ct);
    }

    private static async Task<(long Main, long Stack)> MoneyAsync(StackTable real, StackSeat seat) =>
        (await real.Cards.MainAsync(seat.Player), await real.Cards.StackAsync(seat.Player));

    private static async Task<TransactionKind[]> KindsAsync(StackTable real, short referenceKind, long id)
    {
        var kinds = await real.Cards.Db.ScalarAsync<string?>(
            $"SELECT string_agg(kind::text, ',' ORDER BY id) FROM ledger.transaction WHERE reference_kind = {referenceKind} AND reference_id = {id}");
        return kinds is null ? [] : [.. kinds.Split(',').Select(kind => (TransactionKind)short.Parse(kind, System.Globalization.CultureInfo.InvariantCulture))];
    }

    /// <summary>A player at the real table: the account it plays with, its socket's session and binding, and what it was told.</summary>
    private sealed record StackSeat(TestPlayer Player, Session Session, RoomBinding Binding, RecordingWatch Watch);

    /// <summary>What a table hands the registry writer, written to the real store when the test lets the writer run, in order.</summary>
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
    /// One two-seat table of the low-card game AT A TABLE OF THE TABLE STACK on the host that holds slot 1 of a database of
    /// its own: the game's rows written as its own migration would (its switch open, its <c>card_game</c> row of money
    /// model 2), the frame's parts as <see cref="TableWorld"/> puts them together, the real store below them.
    /// </summary>
    private sealed class StackTable : IAsyncDisposable
    {
        private readonly CancellationTokenSource _stop = new();
        private readonly OwnMeters _meters = new();
        private readonly TableClock _clock;

        private StackTable(CardTableWorld cards, ITableGame game, long tableId)
        {
            Cards = cards;
            Writes = new WritesToTheStore(cards.Store);
            _clock = new TableClock(Time);
            Ids = new RoundIdPool(cards.Store, RetryJitter.None, Time, Log);
            var services = new TableServices(cards.Store, Ids, _clock, new ScriptedRandom(7, 3, 11, 5), Writes, RetryJitter.None, Time, TablePolicy.Default, new TableMetrics(_meters), Log)
            {
                Wire = global::Platform.Protocol.Tables.TableWireKind.Sunwin,
                ChatLine = Platform.GameHost.Games.TaiXiu.TaiXiuChatCommand.Line,
            };
            Table = new TableActor(new TableIdentity(tableId, game, Stake, 2, cards.Host), services, (_, _) => { });
        }

        public StagedClock Time { get; } = new(new DateTimeOffset(2026, 10, 27, 9, 0, 0, TimeSpan.Zero));

        public CardTableWorld Cards { get; }

        public WritesToTheStore Writes { get; }

        public RoundIdPool Ids { get; }

        public RecordingLogger Log { get; } = new();

        public TableActor Table { get; }

        public static async Task<StackTable> OpenAsync(TestDatabase db)
        {
            var cards = await CardTableWorld.CreateAsync(db);
            await cards.AsOwnerAsync(
                $"""
                INSERT INTO game.game_switch (game_id, open, changed_at, changed_by) VALUES ({LowCardPays.Id}, true, now(), 'the tests');
                INSERT INTO game.card_game (game_id, money_model) VALUES ({LowCardPays.Id}, {(short)CardMoneyModel.TableStack});
                """);
            var faults = new ToyFaults
            {
                RulesAs = rules => rules with
                {
                    Start = new StartPolicy.ReadyThenCountdown(StartBetting, CountdownFor),
                    BuyIn = new BuyInRules(LeastStakes: 10, MostStakes: 100),
                },
            };
            var real = new StackTable(cards, new LowCardPays(faults), await cards.TableAsync(seats: 2, stake: Stake, game: LowCardPays.Id));
            _ = real.Ids.RunAsync(real._stop.Token);
            await StagedClock.InRealTimeAsync(() => real.Ids.Left >= RoundIdPool.Block, () => "The pool of round ids was never filled from the database's sequence.");
            return real;
        }

        /// <summary>A new player sits down as a join does it: a reservation, the seat's row in the database, the confirmation.</summary>
        public async Task<StackSeat> SitAsync()
        {
            var player = await Cards.PlayerAsync(Funds);
            var reserve = new TableAsk<Reservation>();
            Assert.Equal(Delivery.Taken, Table.TryPost(new Reserve(player.Id, reserve)));
            await DrainAsync();
            var reservation = (await reserve.WithinAsync(TimeSpan.Zero, Time, Ct)).Answer!;
            var seated = Assert.IsType<Seating.Seated>(await Cards.Store.SeatAsync(Cards.Host, new SeatKey(Table.TableId, reservation.Seat, player.Id), Ct));
            var standing = Assert.IsType<StoreAnswer<PlayerStanding>.Done>(await Cards.Store.ReadStandingAsync(player.Id, Ct)).Value;
            var watch = new RecordingWatch(Time);
            var confirm = new TableAsk<RoomJoin.Joined>();
            var session = new Session(player.Id, player.LoginId, "user" + player.Id, "player" + player.Id);
            Assert.Equal(Delivery.Taken, Table.TryPost(new Confirm(reservation.Id, seated.SeatRowId, session, standing.Balances, watch, confirm)));
            await DrainAsync();
            return new StackSeat(player, session, (await confirm.WithinAsync(TimeSpan.Zero, Time, Ct)).Answer!.Binding, watch);
        }

        /// <summary>A room command from the seat's socket, as the gateway hands it over; the table takes its turns until nothing waits.</summary>
        public async Task SayAsync(StackSeat seat, long command, JsonObject? body = null)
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
