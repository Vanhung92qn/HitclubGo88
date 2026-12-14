using System.Diagnostics.Metrics;
using System.Text.Json.Nodes;
using Games.Phom.FlatEats;
using Games.Phom;
using Platform.Core.Identity;
using Platform.Core.Ledger;
using Platform.GameHost.Games.Phom;
using Platform.GameHost.Realtime;
using Platform.GameHost.Tables;
using Platform.GameHost.Tests.Tables;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Tables;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.Tables;
using Platform.Ledger.Tests.TaiXiu;
using Platform.Protocol;
using Platform.Protocol.Phom;
using Platform.Protocol.Tables;

namespace Platform.GameHost.Tests.Phom;

/// <summary>
/// THE REAL PHỎM TABLE OVER THE REAL STORE: one <see cref="TableActor"/> of the real game whose money is
/// <see cref="CardTableStore"/> on PostgreSQL — real players, real logins, the ledger, the migration's game 8 (as
/// <see cref="TableActorOnPostgresTests"/> does it for Tiến Lên). A round is held at the game's maximum loss, played —
/// a seat eats whenever its button shows, the clock plays the rest of every turn — and settled in one transaction: what
/// the database holds is the rules' settlement of the record the database holds, eat money included, and every balance
/// a socket reads in the 855 is the one the database holds.
/// </summary>
public sealed class PhomOnPostgresTests(PostgresFixture fixture)
{
    private const long Stake = 1_000;
    private const long Funds = 5_000_000;

    /// <summary>The deal of this test: a seed whose round has eats, and a final eat (the test says so if it stops having them).</summary>
    private const int Seed = 8;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_round_of_Phom_is_held_played_and_settled_on_the_ledger_as_the_rules_settle_the_record_it_keeps()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var real = await RealPhomTable.OpenAsync(db);
        RealSeat[] seats = [await real.SitAsync(), await real.SitAsync(), await real.SitAsync()];
        var coins = await real.Cards.CoinsAsync();
        await real.AdvanceAsync(TablePolicy.Default.SnapshotQuiet);
        await real.SayAsync(seats[1], TableWire.Ready);
        await real.SayAsync(seats[2], TableWire.Ready);
        await real.SayAsync(seats[0], TableWire.Ready);

        // Dealt: the hold is on the ledger — 11 stakes for each other seat, out of the main account into the table stack.
        var round = await real.Cards.Db.ScalarAsync<long>("SELECT id FROM game.card_round");
        var hold = FlatEatsRules.Rules.MaximumLoss(Stake, seats.Length);
        Assert.Equal(22 * Stake, hold);
        var held = (await real.Cards.RoundAsync(round))!;
        Assert.Equal(
            (CardRoundStatus.Playing, 3, hold, Settlement.DefaultRakeBasisPoints),
            (held.Status, held.Dealt, held.Hold, held.RakeBasisPoints));
        foreach (var seat in seats)
        {
            Assert.Equal((Funds - hold, hold), await MoneyAsync(real, seat));
            Assert.Single(seat.Watch.Of(PhomWire.Deal));
        }

        // Played: a seat eats whenever its button shows; the clock plays the rest of every turn.
        for (var turns = 0; (await real.Cards.RoundAsync(round))!.Status == CardRoundStatus.Playing; turns++)
        {
            Assert.True(turns < 200, "The round does not end.");
            if (seats.FirstOrDefault(MayEat) is { } eater)
            {
                await real.SayAsync(eater, PhomWire.Eat);
                Assert.Empty(eater.Watch.Of(TableWire.Error));
            }

            await real.AdvanceAsync(PhomClock.FirstTurn + TimeSpan.FromSeconds(1));
        }

        // Settled: the record the database keeps plays again to the round's end, and the rules' settlement of it is
        // every number the database holds — each seat's net and rake, its balance, the rake's base, the house's rake.
        var format = await real.Cards.Db.ScalarAsync<short>($"SELECT record_format FROM game.card_round WHERE id = {round}");
        var bytes = await real.Cards.Db.ScalarAsync<byte[]>($"SELECT record FROM game.card_round WHERE id = {round}");
        var outcome = RoundTranscript.Decode(format, bytes).Replay(FlatEatsRules.Rules).Outcome ?? throw new Xunit.Sdk.XunitException("The record does not end the round.");
        Assert.True(outcome.Eats.Length >= 2 && outcome.Eats.Any(eat => eat.IsFinal), $"Seed {Seed} no longer deals a round with eats and a final eat: {outcome.Eats.Length} eats.");
        var paid = Settlement.Settle(outcome, Stake, Settlement.DefaultRakeBasisPoints);
        Assert.Contains(paid.Seats, seat => seat.Receives.Any(line => line.Reason == SettlementReason.EatReceived));

        var settled = (await real.Cards.RoundAsync(round))!;
        Assert.Equal((CardRoundStatus.Settled, paid.Collected, paid.Rake, true), (settled.Status, settled.Collected, settled.Rake, settled.Ended));
        Assert.Equal(
            string.Join(',', paid.Seats.OrderBy(seat => seat.Seat).Select(seat => $"{seat.Seat}:{seat.Net}:{seat.RakePaid}:{Funds + seat.Net}")),
            await real.Cards.Db.ScalarAsync<string>(
                $"SELECT string_agg(seat || ':' || net || ':' || rake || ':' || balance_after, ',' ORDER BY seat) FROM game.card_round_seat WHERE round_id = {round}"));
        foreach (var seat in seats)
        {
            Assert.Equal((Funds + paid.Seats.Single(row => row.Seat == seat.Binding.Seat).Net, 0L), await MoneyAsync(real, seat));
        }

        Assert.Equal(paid.Rake, await real.Cards.HouseRakeAsync());
        Assert.Equal(coins, await real.Cards.CoinsAsync());
        Assert.Equal([TransactionKind.TableHold, TransactionKind.Settle], await real.Cards.TransactionsOfAsync(round));

        // What each socket read: one 855, whose rows are the settlement's nets and the balances the database holds.
        foreach (var seat in seats)
        {
            var rows = Assert.Single(seat.Watch.Of(PhomWire.Finish))["ps"]!.AsArray().Select(row => row!.AsObject()).ToList();
            Assert.Equal(seats.Length, rows.Count);
            foreach (var other in seats)
            {
                var row = rows.Single(row => (string)row["uid"]! == TableWire.Uid(other.Player.Id));
                var net = paid.Seats.Single(paidSeat => paidSeat.Seat == other.Binding.Seat).Net;
                Assert.Equal((net, Funds + net), ((long)row["mX"]!, (long)row["m"]!));
                Assert.Equal(Funds + net, await real.Cards.MainAsync(other.Player));
            }
        }

        Assert.Empty(real.Log.Errors);
        Assert.Equal(0, await real.Cards.CountAsync("game.player_notice"));
    }

    // The seat's last frame of the round is the turn passed to it with its eat button on.
    private static bool MayEat(RealSeat seat) =>
        seat.Watch.Frames.LastOrDefault(frame => frame[1] is JsonObject body && FrameValues.TryInteger(body["cmd"], out var cmd) && cmd is >= PhomWire.Deal and <= PhomWire.Declare)
            is { } last
        && (long)last[1]!["cmd"]! == PhomWire.Turn
        && (string?)last[1]!["tP"]?["uid"] == TableWire.Uid(seat.Player.Id)
        && last[1]!["ssc"] is JsonValue ssc && ssc.GetValue<bool>();

    private static async Task<(long Main, long Stack)> MoneyAsync(RealPhomTable real, RealSeat seat) =>
        (await real.Cards.MainAsync(seat.Player), await real.Cards.StackAsync(seat.Player));

    /// <summary>A player at the real table: the account it plays with, its binding, and what its socket was told.</summary>
    private sealed record RealSeat(TestPlayer Player, RoomBinding Binding, RecordingWatch Watch);

    /// <summary>What a table hands the registry writer, written to the real store in the order it was handed over.</summary>
    private sealed class WritesToTheStore(ISeatRegistry store) : IRegistryWrites
    {
        public void SeatEnded(long seatRowId) => _ = store.EndSeatAsync(seatRowId, CancellationToken.None);

        public void SeatMayExist(SeatKey seat) => throw new InvalidOperationException("No seating of this test loses its answer.");

        public void TableClosed(long tableId) => _ = store.CloseTableAsync(tableId, CancellationToken.None);

        public void Reported(TableReport report)
        {
        }
    }

    /// <summary>
    /// One table of Phỏm on the host that holds slot 1 of a database of its own, its game's switch opened by the
    /// operator: the frame's parts as <see cref="TableWorld"/> puts them together, with the real store.
    /// </summary>
    private sealed class RealPhomTable : IAsyncDisposable
    {
        private readonly CancellationTokenSource _stop = new();
        private readonly OwnMeters _meters = new();
        private readonly TableClock _clock;

        private RealPhomTable(CardTableWorld cards, long tableId, int places)
        {
            Cards = cards;
            _clock = new TableClock(Time);
            Ids = new RoundIdPool(cards.Store, RetryJitter.None, Time, Log);
            var services = new TableServices(
                cards.Store, Ids, _clock, new SeededRandom(Seed), new WritesToTheStore(cards.Store), RetryJitter.None, Time, TablePolicy.Default, new TableMetrics(_meters), Log)
            {
                ChatLine = Platform.GameHost.Games.TaiXiu.TaiXiuChatCommand.Line,
            };
            Table = new TableActor(new TableIdentity(tableId, new PhomGame(), Stake, places, cards.Host), services, (_, _) => { });
        }

        public StagedClock Time { get; } = new(new DateTimeOffset(2026, 10, 27, 9, 0, 0, TimeSpan.Zero));

        public CardTableWorld Cards { get; }

        public RoundIdPool Ids { get; }

        public RecordingLogger Log { get; } = new();

        public TableActor Table { get; }

        public static async Task<RealPhomTable> OpenAsync(TestDatabase db)
        {
            var cards = await CardTableWorld.CreateAsync(db);
            Assert.NotNull(await new GameSwitchStore(db.App).SetAsync((short)PhomWire.GameId, open: true, "the operator", null, Ct));
            var real = new RealPhomTable(cards, await cards.TableAsync(seats: 4, stake: Stake, game: PhomWire.GameId), places: 4);
            _ = real.Ids.RunAsync(real._stop.Token);
            await StagedClock.InRealTimeAsync(() => real.Ids.Left >= RoundIdPool.Block, () => "The pool of round ids was never filled from the database's sequence.");
            return real;
        }

        /// <summary>A new player sits down as a join does it: a reservation, the seat's row in the database, the confirmation.</summary>
        public async Task<RealSeat> SitAsync()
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
