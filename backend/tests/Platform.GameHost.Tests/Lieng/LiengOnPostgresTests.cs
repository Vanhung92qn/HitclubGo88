using System.Diagnostics.Metrics;
using System.Text.Json.Nodes;
using Games.Lieng;
using Platform.Core.Identity;
using Platform.Core.Ledger;
using Platform.GameHost.Games.Lieng;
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
using Platform.Protocol.Lieng;
using Platform.Protocol.Tables;

namespace Platform.GameHost.Tests.Lieng;

/// <summary>
/// LIÊNG THROUGH THE REAL TABLE OVER THE REAL STORE (docs/THIET-KE-LIENG.md §6): one <see cref="TableActor"/> of the real
/// <see cref="LiengGame"/> whose money is <see cref="CardTableStore"/> on PostgreSQL, under game 5's own rows as V060 wrote
/// them (its switch, opened here as an operator would; its card game row of money model 2) — nothing faked below the seam.
/// Rounds by the dozen, played at random from what each page reads, with chips bought and topped up between them; after
/// each, the 702 says what the ledger holds; at the end a seat leaves and its chips are cashed out, every round is settled,
/// no coin was made or lost, and the ledger reconciles. And Hitclub's and Go88's version (2005, V604's rows), a round of it bet
/// through its three betting rounds into two side pots.
/// </summary>
public sealed class LiengOnPostgresTests(PostgresFixture fixture)
{
    private const long Stake = 500;
    private const long Funds = 1_000_000;
    private const int Rounds = 24;

    private static readonly TimeSpan Countdown = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan Squeeze = TimeSpan.FromMilliseconds(10_500);
    private static readonly TimeSpan Turn = TimeSpan.FromSeconds(21);
    private static readonly TimeSpan ResultPhase = TimeSpan.FromMilliseconds(8_500);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Rounds_at_a_real_table_settle_between_the_stacks_and_the_ledger_holds_what_every_702_said()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var real = await LiengTable.OpenAsync(db);
        var seats = new List<LiengSeat> { await real.SitAsync(), await real.SitAsync(), await real.SitAsync() };
        var coins = await real.Cards.CoinsAsync();
        await real.AdvanceAsync(TablePolicy.Default.SnapshotQuiet);
        var random = new Random(20261027);
        var settled = 0;

        for (var round = 0; round < Rounds; round++)
        {
            // Chips: a seat short of two stakes buys from ten to sixty; the others now and then top up.
            foreach (var seat in seats)
            {
                if (await real.Cards.StackAsync(seat.Player) < 2 * Stake || random.Next(6) == 0)
                {
                    await real.SayAsync(seat, TableWire.BuyIn, new JsonObject { ["m"] = Stake * (10 + random.Next(50)) });
                }
            }

            foreach (var seat in seats)
            {
                await real.SayAsync(seat, TableWire.Ready);
            }

            // Every seat sat down before this countdown: each reads the round from its deal on.
            var finished = seats[0].Watch.Of(LiengWire.Finish).Count;
            await real.AdvanceAsync(Countdown);
            Assert.True(await real.Cards.CountAsync("game.card_round") == round + 1, $"round {round} was not dealt");
            for (var step = 0; step < 300 && seats[0].Watch.Of(LiengWire.Finish).Count == finished; step++)
            {
                var turns = seats[0].Watch.Of(LiengWire.Turn);
                var turn = turns.Count > 0 ? turns[^1]["tP"]?["uid"]?.GetValue<string>() : null;
                var mover = seats.SingleOrDefault(seat => TableWire.Uid(seat.Player.Id) == turn);
                if (mover is null || random.Next(8) == 0)
                {
                    await real.AdvanceAsync(Turn);
                    continue;
                }

                var (command, body) = random.Next(6) switch
                {
                    0 => (LiengWire.Fold, new JsonObject()),
                    1 or 2 => (LiengWire.Raise, new JsonObject { ["b"] = Stake * (1 + random.Next(6)) }),
                    3 => (LiengWire.Check, new JsonObject()),
                    _ => (LiengWire.Call, new JsonObject()),
                };
                await real.SayAsync(mover, command, body);
            }

            // The 702 says what the ledger holds: each seat's chips, its main balance with them.
            var result = seats[0].Watch.Of(LiengWire.Finish)[^1];
            foreach (var row in result["ps"]!.AsArray().Append(result["fP"]).OfType<JsonObject>())
            {
                var seat = seats.Single(seat => TableWire.Uid(seat.Player.Id) == row["uid"]!.GetValue<string>());
                var (balance, stack) = (await real.Cards.MainAsync(seat.Player), await real.Cards.StackAsync(seat.Player));
                Assert.Equal((stack, balance + stack), ((long)row["m"]!, (long)row["rM"]!));
            }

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

        // Every round the table dealt is settled, each under money model 2, and its record is on its row.
        Assert.Equal(settled, await real.Cards.Db.ScalarAsync<long>("SELECT count(*) FROM game.card_round WHERE status = 2 AND money_model = 2 AND game_id = 5"));
        Assert.Equal(settled, await real.Cards.Db.ScalarAsync<long>("SELECT count(*) FROM game.card_round"));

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

    /// <summary>
    /// A round of 2005 at the real table over the real store: four seats of 10, 20, 40 and 40 stakes check through the first betting
    /// round, call a raise to 10 stakes in the second — the shortest seat all in —, and in the third the next goes all in and a long
    /// seat raises past it: three pots (the main one and two side pots), settled between the stacks, the ledger holding what the 702
    /// said. Whoever is drawn to bet first, the moves are the same: each is chosen by the seat in turn and the betting round.
    /// </summary>
    [Fact]
    public async Task A_round_of_2005_bet_through_three_betting_rounds_into_two_side_pots_settles_between_the_stacks()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var real = await LiengTable.OpenAsync(db, LiengVariants.ThreeBettingRoundsGameId);
        var seats = new List<LiengSeat> { await real.SitAsync(), await real.SitAsync(), await real.SitAsync(), await real.SitAsync() };
        var coins = await real.Cards.CoinsAsync();
        await real.AdvanceAsync(TablePolicy.Default.SnapshotQuiet);
        long[] buyIns = [10 * Stake, 20 * Stake, 40 * Stake, 40 * Stake];
        for (var i = 0; i < seats.Count; i++)
        {
            await real.SayAsync(seats[i], TableWire.BuyIn, new JsonObject { ["m"] = buyIns[i] });
            await real.SayAsync(seats[i], TableWire.Ready);
        }

        await real.AdvanceAsync(Countdown);
        await real.AdvanceAsync(Squeeze);
        var (shortest, middle) = (seats[0], seats[1]);
        var raisedPastTheMiddle = false;
        var moves = 0;
        for (var step = 0; step < 40 && seats[0].Watch.Of(LiengWire.Finish).Count == 0; step++)
        {
            var told = seats[0].Watch.Of(LiengWire.Turn);
            var turn = told[^1]["tP"]!["uid"]!.GetValue<string>();
            var mover = seats.Single(seat => TableWire.Uid(seat.Player.Id) == turn);
            var maxBet = (long?)told[^1]["mb"] ?? Stake;

            // Betting round 1: four checks. 2: a raise to 10 stakes, three calls. 3: the middle seat all in at 20, the first long seat to
            // act takes the table's bet to 30, everybody else calls.
            var (command, body) = moves switch
            {
                < 4 => (LiengWire.Check, new JsonObject()),
                4 => (LiengWire.Raise, new JsonObject { ["b"] = (10 * Stake) - maxBet }),
                < 8 => (LiengWire.Call, new JsonObject()),
                _ when mover == middle && maxBet < 20 * Stake => (LiengWire.Raise, new JsonObject { ["b"] = (20 * Stake) - maxBet }),
                _ when mover != middle && mover != shortest && !raisedPastTheMiddle => (LiengWire.Raise, new JsonObject { ["b"] = (30 * Stake) - maxBet }),
                _ => (LiengWire.Call, new JsonObject()),
            };
            raisedPastTheMiddle |= moves >= 8 && command == LiengWire.Raise && mover != middle;
            await real.SayAsync(mover, command, body);
            Assert.True(
                seats[0].Watch.Of(LiengWire.Turn).Count == told.Count + 1 || seats[0].Watch.Of(LiengWire.Finish).Count == 1,
                $"move {moves} ({command} of {turn}) was not taken: {string.Join(" | ", mover.Watch.Frames.TakeLast(3).Select(frame => frame.ToJsonString()))}");
            moves++;
        }

        // Twelve moves at most and ten at least, all of the seats' own; the round ended at the third betting round's end.
        Assert.InRange(moves, 10, 12);
        var result = Assert.Single(seats[0].Watch.Of(LiengWire.Finish));
        Assert.Equal(3, result["pots"]!.AsArray().Count);
        foreach (var row in result["ps"]!.AsArray().Append(result["fP"]).OfType<JsonObject>())
        {
            var seat = seats.Single(seat => TableWire.Uid(seat.Player.Id) == row["uid"]!.GetValue<string>());
            var (balance, stack) = (await real.Cards.MainAsync(seat.Player), await real.Cards.StackAsync(seat.Player));
            Assert.Equal((stack, balance + stack), ((long)row["m"]!, (long)row["rM"]!));
        }

        // The round is settled under money model 2 as a round of 2005, and its record plays again under 2005's rules alone, to its third
        // betting round, with the bets of the script: 10, 20, 30 and 30 stakes.
        Assert.Equal(1L, await real.Cards.Db.ScalarAsync<long>("SELECT count(*) FROM game.card_round WHERE status = 2 AND money_model = 2 AND game_id = 2005"));
        var bytes = await real.Cards.Db.ScalarAsync<byte[]>("SELECT record FROM game.card_round WHERE game_id = 2005");
        var replayed = LiengRoundTranscript.Decode(bytes, LiengVariants.Of(LiengVariants.ThreeBettingRoundsGameId).Rules).Replay();
        Assert.Equal(3, replayed.BettingRound);
        Assert.Equal([10 * Stake, 20 * Stake, 30 * Stake, 30 * Stake], replayed.Seats.Select(seat => seat.Bet).Order());
        Assert.Equal(3, replayed.Outcome!.Pots.Length);
        Assert.Throws<FormatException>(() => LiengRoundTranscript.Decode(bytes, LiengVariants.Of(LiengVariants.OneBettingRoundGameId).Rules).Replay());

        Assert.Equal(coins, await real.Cards.CoinsAsync());
        Assert.Empty(real.Log.Errors);
        await LedgerProbe.AssertReconciledAsync(db, (await LedgerProbe.SnapshotAsync(db, Ct)).Transactions, Ct);
    }

    /// <summary>A player at the real table: the account it plays with, its socket's session and binding, and what it was told.</summary>
    private sealed record LiengSeat(TestPlayer Player, Session Session, RoomBinding Binding, RecordingWatch Watch);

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

    /// <summary>One five-seat Liêng table on the host that holds slot 1 of a database of its own, its version (5 or 2005) opened by its operator.</summary>
    private sealed class LiengTable : IAsyncDisposable
    {
        private readonly CancellationTokenSource _stop = new();
        private readonly OwnMeters _meters = new();
        private readonly TableClock _clock;

        private LiengTable(CardTableWorld cards, long tableId, int gameId)
        {
            Cards = cards;
            Writes = new WritesToTheStore(cards.Store);
            _clock = new TableClock(Time);
            Ids = new RoundIdPool(cards.Store, RetryJitter.None, Time, Log);
            var services = new TableServices(cards.Store, Ids, _clock, new SeededRandom(20261027), Writes, RetryJitter.None, Time, TablePolicy.Default, new TableMetrics(_meters), Log)
            {
                Wire = global::Platform.Protocol.Tables.TableWireKind.Sunwin,
                ChatLine = Platform.GameHost.Games.TaiXiu.TaiXiuChatCommand.Line,
            };
            Table = new TableActor(new TableIdentity(tableId, new LiengGame(gameId, global::Platform.Protocol.Tables.TableWireKind.Sunwin), Stake, 5, cards.Host), services, (_, _) => { });
        }

        public StagedClock Time { get; } = new(new DateTimeOffset(2026, 10, 27, 9, 0, 0, TimeSpan.Zero));

        public CardTableWorld Cards { get; }

        public WritesToTheStore Writes { get; }

        public RoundIdPool Ids { get; }

        public RecordingLogger Log { get; } = new();

        public TableActor Table { get; }

        public static async Task<LiengTable> OpenAsync(TestDatabase db, int gameId = LiengVariants.OneBettingRoundGameId)
        {
            var cards = await CardTableWorld.CreateAsync(db, open: false);
            Assert.NotNull(await new GameSwitchStore(db.App).SetAsync((short)gameId, open: true, "the operator", null, Ct));
            var real = new LiengTable(cards, await cards.TableAsync(seats: 5, stake: Stake, game: gameId), gameId);
            _ = real.Ids.RunAsync(real._stop.Token);
            await StagedClock.InRealTimeAsync(() => real.Ids.Left >= RoundIdPool.Block, () => "The pool of round ids was never filled from the database's sequence.");
            return real;
        }

        /// <summary>A new player sits down as a join does it: a reservation, the seat's row in the database, the confirmation.</summary>
        public async Task<LiengSeat> SitAsync()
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
            return new LiengSeat(player, session, (await confirm.WithinAsync(TimeSpan.Zero, Time, Ct)).Answer!.Binding, watch);
        }

        /// <summary>A room command from the seat's socket, through the codec as the gateway hands it over; the table takes its turns until nothing waits.</summary>
        public async Task SayAsync(LiengSeat seat, long command, JsonObject? body = null)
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
