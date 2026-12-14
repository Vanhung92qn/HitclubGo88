using System.Diagnostics.Metrics;
using System.Text.Json.Nodes;
using Games.SamLoc;
using Platform.Core.Identity;
using Platform.Core.Ledger;
using Platform.GameHost.Games.SamLoc;
using Platform.GameHost.Realtime;
using Platform.GameHost.Tables;
using Platform.GameHost.Tests.Tables;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Tables;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.Tables;
using Platform.Ledger.Tests.TaiXiu;
using Platform.Protocol;
using Platform.Protocol.SamLoc;
using Platform.Protocol.Tables;
using static Platform.GameHost.Tests.SamLoc.TestCards;

namespace Platform.GameHost.Tests.SamLoc;

/// <summary>
/// Sâm Lốc's tables over the real store (docs/THIET-KE-SAM-LOC.md §6): a <see cref="TableActor"/> of the real game whose
/// money is <see cref="CardTableStore"/> on PostgreSQL — real players, real logins, the ledger, the switch V051 brings
/// (opened here as an operator opens it). A round held, played and settled with its chop money and its rake; a
/// declaration blocked; a round voided by a stop.
/// </summary>
public sealed class SamLocOnPostgresTests(PostgresFixture fixture)
{
    private const long Stake = 1_000;
    private const long Funds = 5_000_000;
    private const int Rate = 200;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>
    /// The round of <see cref="SamLocTableRunTests.A_round_of_two_seats_opens_when_the_deal_animation_is_over_and_pays_its_chop_in_its_one_settlement"/>,
    /// move for move — there against the fake store, here against the ledger: 45 stakes held a seat, the same settlement,
    /// and every number a socket reads in its 701 is a balance the database holds.
    /// </summary>
    [Fact]
    public async Task A_round_is_held_played_and_settled_on_the_ledger_and_the_701_tells_the_balances_the_database_holds()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var real = await SamLocTable.OpenAsync(db, places: 2);
        var (first, second) = (await real.SitAsync(), await real.SitAsync());
        var coins = await real.Cards.CoinsAsync();
        await real.AdvanceAsync(TablePolicy.Default.SnapshotQuiet);
        await real.SayAsync(second, TableWire.Ready);
        real.Dealing.Plan(DealOf(firstSeat: 0, "2s 3c 5d 8h 10s Qc 4h 6s 9d Jh", "7s 7c 7d 7h 3s 5s 8s 10c Kd Ah"));

        await real.SayAsync(first, TableWire.Ready);

        // Dealt: the hold is on the ledger — 45 stakes a seat for two, out of the main account into the seat's table stack.
        var round = await real.Cards.Db.ScalarAsync<long>("SELECT id FROM game.card_round");
        var held = (await real.Cards.RoundAsync(round))!;
        Assert.Equal((CardRoundStatus.Playing, 2, 45 * Stake, Rate), (held.Status, held.Dealt, held.Hold, held.RakeBasisPoints));
        Assert.True(await real.Cards.Db.ScalarAsync<bool>($$"""SELECT parameters = '{"previousWinner":null}'::jsonb FROM game.card_round WHERE id = {{round}}"""));
        foreach (var seat in new[] { first, second })
        {
            Assert.Equal((Funds - (45 * Stake), 45 * Stake), await MoneyAsync(real, seat));
            Assert.Single(seat.Watch.Of(SamLocWire.Deal));
        }

        await real.SayAsync(second, SamLocWire.Declare, new JsonObject { ["ib"] = false });
        await real.SayAsync(first, SamLocWire.Declare, new JsonObject { ["ib"] = false });
        await real.AdvanceAsync(SamLocClock.DealAnimation);
        (RealSeat Seat, string? Cards)[] moves =
        [
            (first, "2s"), (second, "7s 7c 7d 7h"), (first, null), (second, "3s"), (first, null), (second, "5s"), (first, null),
            (second, "8s"), (first, null), (second, "10c"), (first, null), (second, "Kd"), (first, null), (second, "Ah"),
        ];
        foreach (var (seat, cards) in moves)
        {
            await real.SayAsync(seat, cards is null ? SamLocWire.Pass : SamLocWire.Play, cards is null ? Pass() : Play(cards));
        }

        // Settled: seat 0 owes its nine cards and the chopped two; seat 1 collects the nine less 2 % and the chop on top.
        var settled = (await real.Cards.RoundAsync(round))!;
        Assert.Equal((CardRoundStatus.Settled, 9_000L, 180L, true), (settled.Status, settled.Collected, settled.Rake, settled.Ended));
        Assert.Equal(((Funds - 19_000, 0L), (Funds + 18_820, 0L)), (await MoneyAsync(real, first), await MoneyAsync(real, second)));
        Assert.Equal(180, await real.Cards.HouseRakeAsync());
        Assert.Equal(coins, await real.Cards.CoinsAsync());
        Assert.Equal([TransactionKind.TableHold, TransactionKind.Settle], await real.Cards.TransactionsOfAsync(round));
        Assert.Equal(
            $"0:-19000:0:{Funds - 19_000},1:18820:180:{Funds + 18_820}",
            await real.Cards.Db.ScalarAsync<string>(
                $"SELECT string_agg(seat || ':' || net || ':' || rake || ':' || balance_after, ',' ORDER BY seat) FROM game.card_round_seat WHERE round_id = {round}"));
        Assert.Equal(
            (int)SamLocRoundTranscript.Format,
            await real.Cards.Db.ScalarAsync<int>($"SELECT record_format::int FROM game.card_round WHERE id = {round} AND octet_length(record) > 0"));

        foreach (var seat in new[] { first, second })
        {
            Assert.Equal(
                $$"""{"cmd":701,"fP":{"uid":"{{second.Player.Id}}","dCs":{{Wire("Ah")}},"m":{{Funds + 18_820}},"mX":18820,"lt":0},"ps":[{"uid":"{{first.Player.Id}}","m":{{Funds - 19_000}},"mX":-19000,"cs":{{Wire("3c 5d 8h 10s Qc 4h 6s 9d Jh")}},"lt":0}]}""",
                Assert.Single(seat.Watch.Of(SamLocWire.Finish)).ToJsonString());
        }

        Assert.Empty(real.Log.Errors);
    }

    /// <summary>
    /// A declaration blocked at a table of three, on the ledger: the declarer pays the blocker twenty for each other seat
    /// out of its hold of 60 stakes, the blocker pays 2 % of it, the third seat nothing; and the next round's hold says
    /// who won this one (S10).
    /// </summary>
    [Fact]
    public async Task A_blocked_declaration_is_paid_out_of_the_declarers_hold_and_the_next_hold_names_the_blocker()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var real = await SamLocTable.OpenAsync(db, places: 5);
        var (first, second, third) = (await real.SitAsync(), await real.SitAsync(), await real.SitAsync());
        var coins = await real.Cards.CoinsAsync();
        await real.AdvanceAsync(TablePolicy.Default.SnapshotQuiet);
        await real.SayAsync(second, TableWire.Ready);
        await real.SayAsync(third, TableWire.Ready);
        real.Dealing.Plan(DealWith(firstSeat: 0, "3c 9c", "4d", "5h"));
        await real.SayAsync(first, TableWire.Ready);
        var round = await real.Cards.Db.ScalarAsync<long>("SELECT id FROM game.card_round");
        Assert.Equal(60 * Stake, (await real.Cards.RoundAsync(round))!.Hold);

        await real.SayAsync(third, SamLocWire.Declare, new JsonObject { ["ib"] = true });
        await real.AdvanceAsync(SamLocClock.DealAnimation);
        await real.SayAsync(third, SamLocWire.Play, Play("5h"));
        await real.SayAsync(first, SamLocWire.Play, Play("9c"));

        var settled = (await real.Cards.RoundAsync(round))!;
        Assert.Equal((CardRoundStatus.Settled, 40_000L, 800L), (settled.Status, settled.Collected, settled.Rake));
        Assert.Equal(
            ((Funds + 39_200, 0L), (Funds, 0L), (Funds - 40_000, 0L)),
            (await MoneyAsync(real, first), await MoneyAsync(real, second), await MoneyAsync(real, third)));
        Assert.Equal(coins, await real.Cards.CoinsAsync());

        // The result phase ends; the next round is dealt: seat 0 blocked, and leads.
        await real.AdvanceAsync(SamLocClock.ResultPhase);
        await real.SayAsync(second, TableWire.Ready);
        await real.SayAsync(third, TableWire.Ready);
        real.Dealing.Plan(DealWith(firstSeat: 2, "3s", "4s", "5s"));
        await real.SayAsync(first, TableWire.Ready);
        Assert.True(await real.Cards.Db.ScalarAsync<bool>("""SELECT parameters = '{"previousWinner":0}'::jsonb FROM game.card_round ORDER BY id DESC LIMIT 1"""));
        Assert.Empty(real.Log.Errors);
    }

    /// <summary>The host stops in the asking: the round is voided, every hold is back, and each seat has the words to read.</summary>
    [Fact]
    public async Task A_stop_while_the_seats_are_asked_voids_the_round_and_gives_every_hold_back()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var real = await SamLocTable.OpenAsync(db, places: 5);
        var (owner, other) = (await real.SitAsync(), await real.SitAsync());
        var coins = await real.Cards.CoinsAsync();
        await real.AdvanceAsync(TablePolicy.Default.SnapshotQuiet);
        await real.SayAsync(other, TableWire.Ready);
        real.Dealing.Plan(DealWith(firstSeat: 0, "3s", "4s"));
        await real.SayAsync(owner, TableWire.Ready);
        await real.SayAsync(other, SamLocWire.Declare, new JsonObject { ["ib"] = false });
        var round = await real.Cards.Db.ScalarAsync<long>("SELECT id FROM game.card_round");

        real.Table.Post(new Stop());
        await real.DrainAsync();

        var voided = (await real.Cards.RoundAsync(round))!;
        Assert.Equal((CardRoundStatus.Voided, VoidReason.Stop, true), (voided.Status, voided.Reason, voided.Ended));
        Assert.Equal(((Funds, 0L), (Funds, 0L)), (await MoneyAsync(real, owner), await MoneyAsync(real, other)));
        Assert.Equal(coins, await real.Cards.CoinsAsync());
        Assert.Equal([TransactionKind.TableHold, TransactionKind.VoidRefund], await real.Cards.TransactionsOfAsync(round));
        Assert.Equal([TableWords.RoundVoidedByFault], await real.Cards.NoticesAsync(owner.Player));
        Assert.Equal([TableWords.RoundVoidedByFault], await real.Cards.NoticesAsync(other.Player));
        Assert.Empty(owner.Watch.Of(SamLocWire.Finish));
    }

    private static async Task<(long Main, long Stack)> MoneyAsync(SamLocTable real, RealSeat seat) =>
        (await real.Cards.MainAsync(seat.Player), await real.Cards.StackAsync(seat.Player));

    /// <summary>A player at the real table: the account it plays with, its binding, and what its socket was told.</summary>
    private sealed record RealSeat(TestPlayer Player, RoomBinding Binding, RecordingWatch Watch);

    /// <summary>
    /// One table of Sâm Lốc on the host that holds slot 1 of a database of its own, game 2's switch opened: the frame's
    /// parts as <see cref="TableWorld"/> puts them together, with the real store where that one has the fake.
    /// </summary>
    private sealed class SamLocTable : IAsyncDisposable
    {
        private readonly CancellationTokenSource _stop = new();
        private readonly OwnMeters _meters = new();
        private readonly TableClock _clock;

        private SamLocTable(CardTableWorld cards, long tableId, int places)
        {
            Cards = cards;
            _clock = new TableClock(Time);
            Ids = new RoundIdPool(cards.Store, RetryJitter.None, Time, Log);
            var services = new TableServices(cards.Store, Ids, _clock, Dealing, new NoWrites(), RetryJitter.None, Time, TablePolicy.Default, new TableMetrics(_meters), Log)
            {
                Wire = global::Platform.Protocol.Tables.TableWireKind.Sunwin,
                ChatLine = Platform.GameHost.Games.TaiXiu.TaiXiuChatCommand.Line,
            };
            Table = new TableActor(new TableIdentity(tableId, new SamLocGame(SamLocVariants.FoursOnlyGameId, global::Platform.Protocol.Tables.TableWireKind.Sunwin), Stake, places, cards.Host), services, (_, _) => { });
        }

        public StagedClock Time { get; } = new(new DateTimeOffset(2026, 10, 26, 9, 0, 0, TimeSpan.Zero));

        public CardTableWorld Cards { get; }

        public RoundIdPool Ids { get; }

        public DealingSource Dealing { get; } = new();

        public RecordingLogger Log { get; } = new();

        public TableActor Table { get; }

        public static async Task<SamLocTable> OpenAsync(TestDatabase db, int places)
        {
            var cards = await CardTableWorld.CreateAsync(db);
            Assert.NotNull(await new GameSwitchStore(db.App).SetAsync(SamLocWire.GameId, true, "the operator", null, Ct));
            var real = new SamLocTable(cards, await cards.TableAsync(seats: places, stake: Stake, game: SamLocWire.GameId), places);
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

        // These rounds end no seat and close no table they would not close anyway: the writer is the frame's, tested there.
        private sealed class NoWrites : IRegistryWrites
        {
            public void SeatEnded(long seatRowId)
            {
            }

            public void SeatMayExist(SeatKey seat) => throw new InvalidOperationException("No seating of these tests loses its answer.");

            public void TableClosed(long tableId)
            {
            }

            public void Reported(TableReport report)
            {
            }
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
