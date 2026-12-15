using System.Diagnostics.Metrics;
using System.Text.Json.Nodes;
using Games.XiTo;
using Platform.Core.Identity;
using Platform.Core.Ledger;
using Platform.GameHost.Games.XiTo;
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
using Platform.Protocol.Tables;
using Platform.Protocol.XiTo;

namespace Platform.GameHost.Tests.XiTo;

/// <summary>
/// XÌ TỐ THROUGH THE REAL TABLE OVER THE REAL STORE (docs/THIET-KE-XI-TO.md §7 step 4): one <see cref="TableActor"/> of the
/// real <see cref="XiToGame"/> whose money is <see cref="CardTableStore"/> on PostgreSQL, under game 7's own rows as V120
/// wrote them (its switch, closed, opened here as an operator would; its card game row of money model 2) — nothing faked
/// below the seam. Rounds by the dozen, played at random from what each page reads — the cards chosen or turned up by the
/// machine, four streets of bets — with chips bought and topped up between them, and one round driven to an all-in under
/// two seats that bet on: side pots. After each round the 804 says what the ledger holds; at the end a seat leaves and its
/// chips are cashed out, every round is settled, no coin was made or lost, and the ledger reconciles. And Hitclub's and Go88's
/// version (2007, V607's rows), a round of it opened on the third card, raised above twenty stakes and bet into two side pots.
/// </summary>
public sealed class XiToOnPostgresTests(PostgresFixture fixture)
{
    private const long Stake = 500;
    private const long Funds = 1_000_000;
    private const int Rounds = 20;

    /// <summary>The round before which a short seat sits down with the least buy-in, and which is driven to its all-in.</summary>
    private const int AllInRound = 6;

    private static readonly TimeSpan Countdown = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan RevealPhase = TimeSpan.FromMilliseconds(12_500);
    private static readonly TimeSpan Turn = TimeSpan.FromSeconds(22);
    private static readonly TimeSpan ResultPhase = TimeSpan.FromMilliseconds(8_500);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Rounds_at_a_real_table_settle_between_the_stacks_and_the_ledger_holds_what_every_804_said()
    {
        await using var db = await fixture.CreateDatabaseAsync();

        // Game 7 as V120 left it: its switch closed, its card game row of the table stack.
        Assert.False(await db.ScalarAsync<bool>("SELECT open FROM game.game_switch WHERE game_id = 7"));
        Assert.Equal((short)2, await db.ScalarAsync<short>("SELECT money_model FROM game.card_game WHERE game_id = 7"));

        await using var real = await XiToTable.OpenAsync(db);
        var seats = new List<XiToSeat> { await real.SitAsync(), await real.SitAsync(), await real.SitAsync() };
        var coins = await real.Cards.CoinsAsync();
        await real.AdvanceAsync(TablePolicy.Default.SnapshotQuiet);
        var random = new Random(20261028);
        var settled = 0;
        var sidePots = 0;

        for (var round = 0; round < Rounds; round++)
        {
            var allIn = round == AllInRound;
            if (allIn)
            {
                // A short seat sits down with the least it may buy, ten stakes; the others hold thirty at least.
                await real.Writes.WrittenAsync();
                var shortSeat = await real.SitAsync();
                coins += Funds;
                seats.Add(shortSeat);
                await real.AdvanceAsync(TablePolicy.Default.SnapshotQuiet);
                await real.SayAsync(shortSeat, TableWire.BuyIn, new JsonObject { ["m"] = 10 * Stake });
                Assert.Equal(10 * Stake, await real.Cards.StackAsync(shortSeat.Player));
                foreach (var seat in seats.Where(seat => seat != shortSeat))
                {
                    var chips = await real.Cards.StackAsync(seat.Player);
                    if (chips < 30 * Stake)
                    {
                        await real.SayAsync(seat, TableWire.BuyIn, new JsonObject { ["m"] = 30 * Stake - chips + 10 * Stake });
                    }

                    Assert.True(await real.Cards.StackAsync(seat.Player) >= 30 * Stake, $"seat {seat.Player.Id} could not top up for the all-in round");
                }
            }
            else
            {
                // Chips: a seat short of two stakes buys from ten to sixty; the others now and then top up.
                foreach (var seat in seats)
                {
                    if (await real.Cards.StackAsync(seat.Player) < 2 * Stake || random.Next(6) == 0)
                    {
                        await real.SayAsync(seat, TableWire.BuyIn, new JsonObject { ["m"] = Stake * (10 + random.Next(50)) });
                    }
                }
            }

            foreach (var seat in seats)
            {
                await real.SayAsync(seat, TableWire.Ready);
            }

            // Every seat sat down before this countdown: each reads the round from its deal on.
            var watcher = seats[0];
            var finished = watcher.Watch.Of(XiToWire.Finish).Count;
            await real.AdvanceAsync(Countdown);
            Assert.True(await real.Cards.CountAsync("game.card_round") == round + 1, $"round {round} was not dealt");

            // The cards: each seat turns up one of its own two — now and then one leaves it to the machine.
            foreach (var seat in seats)
            {
                var dealt = seat.Watch.Of(XiToWire.Deal);
                if (dealt.Count > 0 && dealt[^1]["cs"]!.AsArray() is { Count: 2 } two && (allIn || random.Next(4) != 0))
                {
                    await real.SayAsync(seat, XiToWire.Reveal, new JsonObject { ["cs"] = (long)two[random.Next(2)]! });
                }
            }

            if (!watcher.Watch.Frames.Skip(FramesBefore(watcher, finished)).Any(frame => Cmd(frame) == XiToWire.CardsRevealed))
            {
                await real.AdvanceAsync(RevealPhase);
            }

            // The bets, by the seat in turn as the last 802 or 803 named it.
            var aggressor = allIn ? await RichestAsync(real, seats) : null;
            for (var step = 0; step < 400 && watcher.Watch.Of(XiToWire.Finish).Count == finished; step++)
            {
                var turn = watcher.Watch.Frames.LastOrDefault(frame => Cmd(frame) is XiToWire.CardsRevealed or XiToWire.Turn)?[1]?["tP"]?["uid"]?.GetValue<string>();
                var mover = seats.SingleOrDefault(seat => TableWire.Uid(seat.Player.Id) == turn);
                if (allIn)
                {
                    // The richest seat raises twenty stakes — everything when that is more than anybody can answer — and
                    // the others call: the short seat is all in in the first street, the two others bet on above it.
                    if (mover is null)
                    {
                        await real.AdvanceAsync(Turn);
                        continue;
                    }

                    var errors = mover.Watch.Of(TableWire.Error).Count;
                    if (mover == aggressor)
                    {
                        await real.SayAsync(mover, XiToWire.Raise, new JsonObject { ["b"] = 20 * Stake });
                    }

                    if (mover != aggressor || mover.Watch.Of(TableWire.Error).Count > errors)
                    {
                        await real.SayAsync(mover, XiToWire.Call);
                    }

                    continue;
                }

                if (mover is null || random.Next(8) == 0)
                {
                    await real.AdvanceAsync(Turn);
                    continue;
                }

                var (command, body) = random.Next(6) switch
                {
                    0 => (XiToWire.Fold, new JsonObject()),
                    1 or 2 => (XiToWire.Raise, new JsonObject { ["b"] = Stake * (1 + random.Next(6)) }),
                    3 => (XiToWire.Check, new JsonObject()),
                    _ => (XiToWire.Call, new JsonObject()),
                };
                await real.SayAsync(mover, command, body);
            }

            // The 804 says what the ledger holds: each seat's chips, its main balance with them.
            Assert.True(watcher.Watch.Of(XiToWire.Finish).Count == finished + 1, $"round {round} did not end");
            var result = watcher.Watch.Of(XiToWire.Finish)[^1];
            foreach (var row in result["ps"]!.AsArray().Append(result["fP"]).OfType<JsonObject>())
            {
                var seat = seats.Single(seat => TableWire.Uid(seat.Player.Id) == row["uid"]!.GetValue<string>());
                var (balance, stack) = (await real.Cards.MainAsync(seat.Player), await real.Cards.StackAsync(seat.Player));
                Assert.Equal((stack, balance + stack), ((long)row["m"]!, (long)row["rM"]!));
            }

            var pots = result["pots"]!.AsArray().Count;
            if (allIn)
            {
                // The short seat put in its ten stakes and no more; the main pot is what everybody put in up to them, and
                // above it a side pot it does not contest.
                Assert.True(pots >= 2, $"the all-in round ended with {pots} pot(s): {result.ToJsonString()}");
            }

            sidePots += pots >= 2 ? 1 : 0;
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

        // Every round the table dealt is settled, each under money model 2 and game 7, its record on its row.
        Assert.True(sidePots >= 1, "no round ended with a side pot");
        Assert.Equal(settled, await real.Cards.Db.ScalarAsync<long>("SELECT count(*) FROM game.card_round WHERE status = 2 AND money_model = 2 AND game_id = 7"));
        Assert.Equal(settled, await real.Cards.Db.ScalarAsync<long>("SELECT count(*) FROM game.card_round"));

        // The richest seat leaves: its sitting's end cashes its chips out, whole.
        var leaving = await RichestAsync(real, seats);
        var chipsLeft = await real.Cards.StackAsync(leaving.Player);
        var main = await real.Cards.MainAsync(leaving.Player);
        Assert.True(chipsLeft > 0, "the seat that leaves has no chips to take with it: the cash-out proves nothing");
        var leave = new TableAsk<LeaveAnswer>();
        Assert.Equal(Delivery.Taken, real.Table.TryPost(new Leave(leaving.Session, leaving.Binding, leave)));
        await real.DrainAsync();
        await real.Writes.WrittenAsync();
        Assert.Equal((main + chipsLeft, 0L), (await real.Cards.MainAsync(leaving.Player), await real.Cards.StackAsync(leaving.Player)));

        Assert.Equal(coins, await real.Cards.CoinsAsync());
        Assert.Empty(real.Log.Errors);
        await LedgerProbe.AssertReconciledAsync(db, (await LedgerProbe.SnapshotAsync(db, Ct)).Transactions, Ct);
    }

    /// <summary>
    /// A round of 2007 at the real table over the real store: four seats of 10, 20, 40 and 40 stakes turn their cards, and the third card
    /// opens the betting with no move; in that street the first long seat to act raises twenty-one stakes — above Sunwin's cap — and
    /// everybody calls, the two short seats all in; the long seats check through streets 3 and 4. Three pots (the main one and two side
    /// pots), settled between the stacks, the ledger holding what the 804 said. Whoever opens, the moves are the same: each is chosen by
    /// the seat in turn and the street.
    /// </summary>
    [Fact]
    public async Task A_round_of_2007_opened_on_the_third_card_raised_above_twenty_stakes_into_two_side_pots_settles_between_the_stacks()
    {
        await using var db = await fixture.CreateDatabaseAsync();

        // Game 2007 as V607 left it: its switch closed, its card game row of the table stack.
        Assert.False(await db.ScalarAsync<bool>("SELECT open FROM game.game_switch WHERE game_id = 2007"));
        Assert.Equal((short)2, await db.ScalarAsync<short>("SELECT money_model FROM game.card_game WHERE game_id = 2007"));

        await using var real = await XiToTable.OpenAsync(db, XiToVariants.UncappedThreeStreetsGameId);
        var seats = new List<XiToSeat> { await real.SitAsync(), await real.SitAsync(), await real.SitAsync(), await real.SitAsync() };
        var coins = await real.Cards.CoinsAsync();
        await real.AdvanceAsync(TablePolicy.Default.SnapshotQuiet);
        long[] buyIns = [10 * Stake, 20 * Stake, 40 * Stake, 40 * Stake];
        for (var i = 0; i < seats.Count; i++)
        {
            await real.SayAsync(seats[i], TableWire.BuyIn, new JsonObject { ["m"] = buyIns[i] });
            await real.SayAsync(seats[i], TableWire.Ready);
        }

        // The round of 2007 is dealt — its row is on the store, each seat has its two cards — before anything of it is read.
        await real.AdvanceAsync(Countdown);
        Assert.Equal(1L, await real.Cards.Db.ScalarAsync<long>("SELECT count(*) FROM game.card_round WHERE game_id = 2007 AND money_model = 2"));
        foreach (var seat in seats)
        {
            var two = Assert.Single(seat.Watch.Of(XiToWire.Deal))["cs"]!.AsArray();
            Assert.Equal(2, two.Count);
            await real.SayAsync(seat, XiToWire.Reveal, new JsonObject { ["cs"] = (long)two[0]! });
        }

        // The cards turned name nobody to bet; the 803 that deals the third card names no move.
        Assert.Null(Assert.Single(seats[0].Watch.Of(XiToWire.CardsRevealed))["tP"]);
        var opened = Assert.Single(seats[0].Watch.Of(XiToWire.Turn));
        Assert.True(opened["ps"] is JsonArray && opened["fP"] is null, opened.ToJsonString());
        Assert.Equal(4 * Stake, (long)opened["pots"]![0]!["m"]!);

        var (shortest, middle) = (seats[0], seats[1]);
        var raised = false;
        var moves = 0;
        for (var step = 0; step < 40 && seats[0].Watch.Of(XiToWire.Finish).Count == 0; step++)
        {
            var told = seats[0].Watch.Of(XiToWire.Turn);
            var turn = told[^1]["tP"]!["uid"]!.GetValue<string>();
            var mover = seats.Single(seat => TableWire.Uid(seat.Player.Id) == turn);
            var street = 1 + told.Count(body => body["ps"] is not null);
            var (command, body) = street switch
            {
                2 when !raised && mover != shortest && mover != middle => (XiToWire.Raise, new JsonObject { ["b"] = 21 * Stake }),
                2 when !raised => (XiToWire.Check, new JsonObject()),
                2 => (XiToWire.Call, new JsonObject()),
                _ => (XiToWire.Check, new JsonObject()),
            };
            raised |= command == XiToWire.Raise;
            await real.SayAsync(mover, command, body);
            Assert.True(
                seats[0].Watch.Of(XiToWire.Turn).Count == told.Count + 1 || seats[0].Watch.Of(XiToWire.Finish).Count == 1,
                $"move {moves} ({command} of {turn}) was not taken: {string.Join(" | ", mover.Watch.Frames.TakeLast(3).Select(frame => frame.ToJsonString()))}");
            moves++;
        }

        // Ten moves at most and eight at least, all of the seats' own; the round ended at the fourth street's end.
        Assert.InRange(moves, 8, 10);
        var result = Assert.Single(seats[0].Watch.Of(XiToWire.Finish));
        Assert.Equal(3, result["pots"]!.AsArray().Count);
        foreach (var row in result["ps"]!.AsArray().Append(result["fP"]).OfType<JsonObject>())
        {
            var seat = seats.Single(seat => TableWire.Uid(seat.Player.Id) == row["uid"]!.GetValue<string>());
            var (balance, stack) = (await real.Cards.MainAsync(seat.Player), await real.Cards.StackAsync(seat.Player));
            Assert.Equal((stack, balance + stack), ((long)row["m"]!, (long)row["rM"]!));
        }

        // The round is settled under money model 2 as a round of 2007, and its record plays again under 2007's rules alone, to its fourth
        // street, with what each seat put in: 10, 20, 22 and 22 stakes.
        Assert.Equal(1L, await real.Cards.Db.ScalarAsync<long>("SELECT count(*) FROM game.card_round WHERE status = 2 AND money_model = 2 AND game_id = 2007"));
        var bytes = await real.Cards.Db.ScalarAsync<byte[]>("SELECT record FROM game.card_round WHERE game_id = 2007");
        var replayed = XiToRoundTranscript.Decode(bytes, XiToVariants.Of(XiToVariants.UncappedThreeStreetsGameId).Rules).Replay();
        Assert.Equal(Round.Streets, replayed.Street);
        Assert.Equal([10 * Stake, 20 * Stake, 22 * Stake, 22 * Stake], replayed.Seats.Select(seat => seat.Committed).Order());
        Assert.Equal(3, replayed.Outcome!.Pots.Length);
        Assert.Throws<FormatException>(() => XiToRoundTranscript.Decode(bytes, XiToVariants.Of(XiToVariants.CappedFourStreetsGameId).Rules).Replay());

        Assert.Equal(coins, await real.Cards.CoinsAsync());
        Assert.Empty(real.Log.Errors);
        await LedgerProbe.AssertReconciledAsync(db, (await LedgerProbe.SnapshotAsync(db, Ct)).Transactions, Ct);
    }

    private static long Cmd(JsonNode frame) => frame[1] is JsonObject body && body["cmd"] is JsonValue cmd ? (long)cmd : -1;

    // Where the round's frames begin on the watcher's line: after the 804 it had read before the countdown.
    private static int FramesBefore(XiToSeat watcher, int finished)
    {
        var seen = 0;
        for (var at = 0; at < watcher.Watch.Frames.Count; at++)
        {
            if (Cmd(watcher.Watch.Frames[at]) == XiToWire.Finish && ++seen == finished)
            {
                return at + 1;
            }
        }

        return 0;
    }

    private static async Task<XiToSeat> RichestAsync(XiToTable real, List<XiToSeat> seats)
    {
        XiToSeat? richest = null;
        var most = long.MinValue;
        foreach (var seat in seats)
        {
            var chips = await real.Cards.StackAsync(seat.Player);
            if (chips > most)
            {
                (richest, most) = (seat, chips);
            }
        }

        return richest!;
    }

    /// <summary>A player at the real table: the account it plays with, its socket's session and binding, and what it was told.</summary>
    private sealed record XiToSeat(TestPlayer Player, Session Session, RoomBinding Binding, RecordingWatch Watch);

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

    /// <summary>One five-seat Xì Tố table on the host that holds slot 1 of a database of its own, its version (7 or 2007) opened by its operator.</summary>
    private sealed class XiToTable : IAsyncDisposable
    {
        private readonly CancellationTokenSource _stop = new();
        private readonly OwnMeters _meters = new();
        private readonly TableClock _clock;

        private XiToTable(CardTableWorld cards, long tableId, int gameId)
        {
            Cards = cards;
            Writes = new WritesToTheStore(cards.Store);
            _clock = new TableClock(Time);
            Ids = new RoundIdPool(cards.Store, RetryJitter.None, Time, Log);
            var services = new TableServices(cards.Store, Ids, _clock, new SeededDraws(20261028), Writes, RetryJitter.None, Time, TablePolicy.Default, new TableMetrics(_meters), Log)
            {
                Wire = global::Platform.Protocol.Tables.TableWireKind.Sunwin,
                ChatLine = Platform.GameHost.Games.TaiXiu.TaiXiuChatCommand.Line,
            };
            Table = new TableActor(new TableIdentity(tableId, new XiToGame(gameId, TableWireKind.Sunwin), Stake, 5, cards.Host), services, (_, _) => { });
        }

        public StagedClock Time { get; } = new(new DateTimeOffset(2026, 10, 28, 9, 0, 0, TimeSpan.Zero));

        public CardTableWorld Cards { get; }

        public WritesToTheStore Writes { get; }

        public RoundIdPool Ids { get; }

        public RecordingLogger Log { get; } = new();

        public TableActor Table { get; }

        public static async Task<XiToTable> OpenAsync(TestDatabase db, int gameId = XiToVariants.CappedFourStreetsGameId)
        {
            var cards = await CardTableWorld.CreateAsync(db, open: false);
            Assert.NotNull(await new GameSwitchStore(db.App).SetAsync((short)gameId, open: true, "the operator", null, Ct));
            var real = new XiToTable(cards, await cards.TableAsync(seats: 5, stake: Stake, game: gameId), gameId);
            _ = real.Ids.RunAsync(real._stop.Token);
            await StagedClock.InRealTimeAsync(() => real.Ids.Left >= RoundIdPool.Block, () => "The pool of round ids was never filled from the database's sequence.");
            return real;
        }

        /// <summary>A new player sits down as a join does it: a reservation, the seat's row in the database, the confirmation.</summary>
        public async Task<XiToSeat> SitAsync()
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
            return new XiToSeat(player, session, (await confirm.WithinAsync(TimeSpan.Zero, Time, Ct)).Answer!.Binding, watch);
        }

        /// <summary>A room command from the seat's socket, through the codec as the gateway hands it over; the table takes its turns until nothing waits.</summary>
        public async Task SayAsync(XiToSeat seat, long command, JsonObject? body = null)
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
