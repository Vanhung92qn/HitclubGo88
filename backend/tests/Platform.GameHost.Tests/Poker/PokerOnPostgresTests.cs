using System.Diagnostics.Metrics;
using System.Text.Json.Nodes;
using Platform.Core.Identity;
using Platform.Core.Ledger;
using Platform.GameHost.Games.Poker;
using Platform.GameHost.Realtime;
using Platform.GameHost.Tables;
using Platform.GameHost.Tests.Tables;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Tables;
using Platform.Ledger.Tests.Correctness;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.Tables;
using Platform.Ledger.Tests.TaiXiu;
using Platform.Protocol;
using Platform.Protocol.Poker;
using Platform.Protocol.Tables;

namespace Platform.GameHost.Tests.Poker;

/// <summary>
/// POKER THROUGH THE REAL TABLE OVER THE REAL STORE (docs/THIET-KE-POKER.md §7 B6): one <see cref="TableActor"/> of the real
/// <see cref="PokerGame"/> whose money is <see cref="CardTableStore"/> on PostgreSQL, under game 6's own rows as V110 wrote
/// them (its switch, opened here as an operator would; its card game row of money model 2) — nothing faked below the seam.
/// Rounds by the dozen, played at random from what each page reads, with chips bought and topped up between them — stacks
/// of different sizes, so that seats go all in for less and the pots split into side pots; after each, the 752 says what the
/// ledger holds; at the end a seat leaves and its chips are cashed out, every round is settled, no coin was made or lost, and
/// the ledger reconciles.
/// </summary>
public sealed class PokerOnPostgresTests(PostgresFixture fixture)
{
    private const long Stake = 500;
    private const long Funds = 1_000_000;
    private const int Rounds = 24;

    private static readonly TimeSpan Countdown = TimeSpan.FromSeconds(15);

    /// <summary>Longer than any clock of a round at a table of five: the deal's animation and the 20 s bar with its margin.</summary>
    private static readonly TimeSpan Turn = TimeSpan.FromSeconds(24);
    private static readonly TimeSpan ResultPhase = TimeSpan.FromMilliseconds(8_500);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Rounds_at_a_real_table_settle_between_the_stacks_and_the_ledger_holds_what_every_752_said()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var real = await PokerTable.OpenAsync(db);
        var seats = new List<PokerSeat> { await real.SitAsync(), await real.SitAsync(), await real.SitAsync() };
        var coins = await real.Cards.CoinsAsync();
        await real.AdvanceAsync(TablePolicy.Default.SnapshotQuiet);
        var random = new Random(20261029);
        var settled = 0;
        var showdowns = 0;
        var sidePots = 0;

        for (var round = 0; round < Rounds; round++)
        {
            // Chips: a seat short of the big blind buys from forty to a hundred and twenty stakes; the others now and then top up.
            foreach (var seat in seats)
            {
                if (await real.Cards.StackAsync(seat.Player) < 2 * Stake || random.Next(6) == 0)
                {
                    await real.SayAsync(seat, TableWire.BuyIn, new JsonObject { ["m"] = Stake * (40 + random.Next(80)) });
                }
            }

            foreach (var seat in seats)
            {
                await real.SayAsync(seat, TableWire.Ready);
            }

            // Every seat sat down before this countdown: each reads the round from its deal on.
            var finished = seats[0].Watch.Of(PokerWire.Finish).Count;
            await real.AdvanceAsync(Countdown);
            Assert.True(await real.Cards.CountAsync("game.card_round") == round + 1, $"round {round} was not dealt");
            for (var step = 0; step < 400 && seats[0].Watch.Of(PokerWire.Finish).Count == finished; step++)
            {
                // The seat to act, as the last 750 / 751 / 753 told it; none while the board runs out.
                var told = seats[0].Watch.Frames.LastOrDefault(frame => frame[1]?["cmd"]?.GetValue<long>() is PokerWire.Deal or PokerWire.Turn or PokerWire.NewStreet);
                var turn = told?[1]?["tP"]?["uid"]?.GetValue<string>();
                var mover = seats.SingleOrDefault(seat => TableWire.Uid(seat.Player.Id) == turn);
                if (mover is null || random.Next(8) == 0)
                {
                    await real.AdvanceAsync(Turn);
                    continue;
                }

                var (command, body) = random.Next(7) switch
                {
                    0 => (PokerWire.Fold, new JsonObject()),
                    1 or 2 => (PokerWire.Raise, new JsonObject { ["b"] = Stake * (1 + random.Next(12)) }),
                    3 => (PokerWire.Raise, new JsonObject { ["b"] = Stake * (20 + random.Next(100)) }),
                    4 => (PokerWire.Check, new JsonObject()),
                    _ => (PokerWire.Call, new JsonObject()),
                };
                await real.SayAsync(mover, command, body);
            }

            // The 752 says what the ledger holds: each seat's chips, its main balance with them.
            var result = seats[0].Watch.Of(PokerWire.Finish)[^1];
            foreach (var row in result["ps"]!.AsArray().Append(result["fP"]).OfType<JsonObject>())
            {
                var seat = seats.Single(seat => TableWire.Uid(seat.Player.Id) == row["uid"]!.GetValue<string>());
                var (balance, stack) = (await real.Cards.MainAsync(seat.Player), await real.Cards.StackAsync(seat.Player));
                Assert.Equal((stack, balance + stack), ((long)row["m"]!, (long)row["rM"]!));
            }

            showdowns += result["ps"]!.AsArray().Append(result["fP"]).OfType<JsonObject>().Any(row => row["rh"] is not null) ? 1 : 0;
            sidePots += result["pots"]!.AsArray().Count > 1 ? 1 : 0;
            settled++;
            await real.AdvanceAsync(ResultPhase);

            // A seat the machine played a whole round for is taken away: another sits down in its place.
            for (var i = 0; i < seats.Count; i++)
            {
                if (!real.Table.Glance.Seated.Contains(seats[i].Player.Id))
                {
                    await real.Writes.WrittenAsync();
                    seats[i] = await real.SitAsync();
                    coins += Funds;
                    await real.AdvanceAsync(TablePolicy.Default.SnapshotQuiet);
                }
            }
        }

        // Every round the table dealt is settled, each under money model 2, and its record is on its row; the run saw hands
        // shown and pots split into side pots — through the real ledger.
        Assert.Equal(settled, await real.Cards.Db.ScalarAsync<long>("SELECT count(*) FROM game.card_round WHERE status = 2 AND money_model = 2 AND game_id = 6"));
        Assert.Equal(settled, await real.Cards.Db.ScalarAsync<long>("SELECT count(*) FROM game.card_round"));
        Assert.True(showdowns > 0 && sidePots > 0, $"{showdowns} showdowns and {sidePots} rounds with side pots in {settled}");

        // A seat leaves: its sitting's end cashes its chips out, whole.
        var leaving = seats[^1];
        var chips = await real.Cards.StackAsync(leaving.Player);
        var main = await real.Cards.MainAsync(leaving.Player);
        var leave = new TableAsk<LeaveAnswer>();
        Assert.Equal(Delivery.Taken, real.Table.TryPost(new Leave(leaving.Session, leaving.Binding, leave)));
        await real.DrainAsync();
        await real.Writes.WrittenAsync();
        Assert.Equal((main + chips, 0L), (await real.Cards.MainAsync(leaving.Player), await real.Cards.StackAsync(leaving.Player)));

        Assert.Equal(coins, await real.Cards.CoinsAsync());
        Assert.Empty(real.Log.Errors);
        await LedgerProbe.AssertReconciledAsync(db, (await LedgerProbe.SnapshotAsync(db, Ct)).Transactions, Ct);
    }

    /// <summary>A player at the real table: the account it plays with, its socket's session and binding, and what it was told.</summary>
    private sealed record PokerSeat(TestPlayer Player, Session Session, RoomBinding Binding, RecordingWatch Watch);

    /// <summary>What a table hands the registry writer, written to the real store when the test lets the writer run, in order.</summary>
    private sealed class WritesToTheStore(ISeatRegistry store) : IRegistryWrites
    {
        private readonly Lock _lock = new();
        private readonly Queue<Func<Task>> _handed = new();

        public void SeatEnded(long seatRowId) => Hand(async () => Assert.IsType<StoreAnswer<bool>.Done>(await store.EndSeatAsync(seatRowId, CancellationToken.None)));

        public void SeatMayExist(SeatKey seat) => throw new InvalidOperationException("No seating of these tests loses its answer.");

        public void TableClosed(long tableId) => Hand(async () => Assert.IsType<StoreAnswer<bool>.Done>(await store.CloseTableAsync(tableId, CancellationToken.None)));

        public void Reported(TableReport report) => Hand(async () => Assert.IsType<StoreAnswer<long>.Done>(await store.RecordReportAsync(report, CancellationToken.None)));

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

    /// <summary>One five-seat Poker table on the host that holds slot 1 of a database of its own, game 6 opened by its operator.</summary>
    private sealed class PokerTable : IAsyncDisposable
    {
        private readonly CancellationTokenSource _stop = new();
        private readonly OwnMeters _meters = new();
        private readonly TableClock _clock;

        private PokerTable(CardTableWorld cards, long tableId)
        {
            Cards = cards;
            Writes = new WritesToTheStore(cards.Store);
            _clock = new TableClock(Time);
            Ids = new RoundIdPool(cards.Store, RetryJitter.None, Time, Log);
            var services = new TableServices(cards.Store, Ids, _clock, new SeededDraws(20261029), Writes, RetryJitter.None, Time, TablePolicy.Default, new TableMetrics(_meters), Log)
            {
                Wire = global::Platform.Protocol.Tables.TableWireKind.Sunwin,
                ChatLine = Platform.GameHost.Games.TaiXiu.TaiXiuChatCommand.Line,
            };
            Table = new TableActor(new TableIdentity(tableId, new PokerGame(TableWireKind.Sunwin), Stake, 5, cards.Host), services, (_, _) => { });
        }

        public StagedClock Time { get; } = new(new DateTimeOffset(2026, 10, 29, 9, 0, 0, TimeSpan.Zero));

        public CardTableWorld Cards { get; }

        public WritesToTheStore Writes { get; }

        public RoundIdPool Ids { get; }

        public RecordingLogger Log { get; } = new();

        public TableActor Table { get; }

        public static async Task<PokerTable> OpenAsync(TestDatabase db)
        {
            var cards = await CardTableWorld.CreateAsync(db, open: false);
            Assert.NotNull(await new GameSwitchStore(db.App).SetAsync(PokerWire.GameId, open: true, "the operator", null, Ct));
            var real = new PokerTable(cards, await cards.TableAsync(seats: 5, stake: Stake, game: PokerWire.GameId));
            _ = real.Ids.RunAsync(real._stop.Token);
            await StagedClock.InRealTimeAsync(() => real.Ids.Left >= RoundIdPool.Block, () => "The pool of round ids was never filled from the database's sequence.");
            return real;
        }

        /// <summary>A new player sits down as a join does it: a reservation, the seat's row in the database, the confirmation.</summary>
        public async Task<PokerSeat> SitAsync()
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
            return new PokerSeat(player, session, (await confirm.WithinAsync(TimeSpan.Zero, Time, Ct)).Answer!.Binding, watch);
        }

        /// <summary>A room command from the seat's socket, through the codec as the gateway hands it over; the table takes its turns until nothing waits.</summary>
        public async Task SayAsync(PokerSeat seat, long command, JsonObject? body = null)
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
