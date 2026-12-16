using System.Diagnostics.Metrics;
using System.Text.Json.Nodes;
using Games.MauBinh;
using Games.MauBinh.FlatScoops;
using Platform.Core.Identity;
using Platform.Core.Ledger;
using Platform.GameHost.Games.MauBinh;
using Platform.GameHost.Realtime;
using Platform.GameHost.Tables;
using Platform.GameHost.Tests.Tables;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Tables;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.Tables;
using Platform.Ledger.Tests.TaiXiu;
using Platform.Protocol;
using Platform.Protocol.MauBinh;
using Platform.Protocol.Tables;
using static Platform.GameHost.Tests.MauBinh.MauBinhKit;

namespace Platform.GameHost.Tests.MauBinh;

/// <summary>
/// A round of Mậu Binh at the real table over the REAL store on PostgreSQL — real players, their logins, the ledger —
/// with nothing faked below the frame (the kind of TableActorOnPostgresTests): its hold of a hundred stakes for each other
/// seat, its settlement through the store's brake (the rake's base within what the other seats hold, the rake within the
/// rate), its record, and the balances each socket reads in its 602.
/// </summary>
public sealed class MauBinhOnPostgresTests(PostgresFixture fixture)
{
    private const int Game = 4;
    private const long Stake = 1_000;
    private const long Funds = 5_000_000;

    // As in MauBinhTableTests: plain rows, a dragon, two flushes over a pair.
    private const string Plain = "Ad Ac 7d 7h 2s | Ks Kd 9c 8h 3s | Qs Jd 4c";
    private const string Dragon = "As 2c 3d 4h 5s | 6s 7c 8d 9h Ts | Jc Qd Kh";
    private const string Flushes = "Ah Qh Jh Th 2h | Kc Qc Tc 8c 6c | 9s 9d 4s";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_round_of_Mau_Binh_is_held_settled_and_recorded_on_the_ledger_and_the_result_tells_the_balances_the_database_holds()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var cards = await CardTableWorld.CreateAsync(db);

        // V080 brought the game in closed; the operator opens it.
        Assert.False(await db.ScalarAsync<bool>($"SELECT open FROM game.game_switch WHERE game_id = {Game}"));
        Assert.NotNull(await new GameSwitchStore(db.App).SetAsync(Game, true, "the operator", null, Ct));

        await using var real = await RealTable.OpenAsync(cards);
        var (owner, dragon, flushes, watcher) = (await real.SitAsync(), await real.SitAsync(), await real.SitAsync(), await real.SitAsync());
        var coins = await cards.CoinsAsync();
        await real.SayAsync(dragon, TableWire.Ready);
        await real.SayAsync(flushes, TableWire.Ready);
        real.Dealing.Plan(Cards(Plain + " " + Dragon + " " + Flushes));

        // The owner's START: the three are held for two hundred stakes each, from their main accounts to their table stacks.
        await real.SayAsync(owner, TableWire.StartNow);
        var round = await db.ScalarAsync<long>("SELECT id FROM game.card_round");
        var held = (await cards.RoundAsync(round))!;
        Assert.Equal((CardRoundStatus.Playing, 3, 200 * Stake, 200), (held.Status, held.Dealt, held.Hold, held.RakeBasisPoints));
        Assert.Equal((short)Game, await db.ScalarAsync<short>($"SELECT game_id FROM game.card_round WHERE id = {round}"));
        foreach (var seat in new[] { owner, dragon, flushes })
        {
            Assert.Equal((Funds - (200 * Stake), 200 * Stake), (await cards.MainAsync(seat.Player), await cards.StackAsync(seat.Player)));
        }

        Assert.Equal((Funds, 0L), (await cards.MainAsync(watcher.Player), await cards.StackAsync(watcher.Player)));

        await real.SayAsync(owner, MauBinhWire.Arranged, Body(MauBinhWire.Arranged, Codes(Plain)));
        await real.SayAsync(dragon, MauBinhWire.Declare, Body(MauBinhWire.Declare, Codes(Dragon)));
        await real.SayAsync(flushes, MauBinhWire.Arranged, Body(MauBinhWire.Arranged, Codes(Flushes)));

        // Settled: the dragon's 100 chi are the rake's base, 2 % of it the house's; the flushes scooped the plain rows.
        var settled = (await cards.RoundAsync(round))!;
        Assert.Equal((CardRoundStatus.Settled, 100_000L, 2_000L, true), (settled.Status, settled.Collected, settled.Rake, settled.Ended));
        Assert.Equal(
            ((Funds - 56_000, 0L), (Funds + 98_000, 0L), (Funds - 44_000, 0L), (Funds, 0L)),
            (await MoneyAsync(owner), await MoneyAsync(dragon), await MoneyAsync(flushes), await MoneyAsync(watcher)));
        Assert.Equal(2_000L, await cards.HouseRakeAsync());
        Assert.Equal(coins, await cards.CoinsAsync());
        Assert.Equal([TransactionKind.TableHold, TransactionKind.Settle], await cards.TransactionsOfAsync(round));
        Assert.Equal(
            $"0:-56000:0:{Funds - 56_000},1:98000:2000:{Funds + 98_000},2:-44000:0:{Funds - 44_000}",
            await db.ScalarAsync<string>(
                $"SELECT string_agg(seat || ':' || net || ':' || rake || ':' || balance_after, ',' ORDER BY seat) FROM game.card_round_seat WHERE round_id = {round}"));

        // The record replays the round: the deal, the rows each seat played, the dragon declared, the same money.
        Assert.Equal(RoundTranscript.Format, await db.ScalarAsync<short>($"SELECT record_format FROM game.card_round WHERE id = {round}"));
        var record = RoundTranscript.Decode(await db.ScalarAsync<byte[]>($"SELECT record FROM game.card_round WHERE id = {round}"), FlatScoopsRules.Rules)!;
        Assert.Equal([Codes(Plain), Codes(Dragon), Codes(Flushes)], record.Plays.Select(play => play.Arrangement.Codes.ToArray()));
        Assert.Equal([null, NaturalKind.Dragon, null], record.Plays.Select(play => play.Natural));
        Assert.Empty(record.Arranged);
        Assert.Equal([-56_000L, 98_000L, -44_000L], record.Replay(Stake, 200).Seats.Select(seat => seat.Net));

        // Every socket, the watcher's too, read the same 602, whose balances are the database's.
        var result = Assert.Single(owner.Watch.Of(MauBinhWire.Finish)).ToJsonString();
        foreach (var seat in new[] { dragon, flushes, watcher })
        {
            Assert.Equal(result, Assert.Single(seat.Watch.Of(MauBinhWire.Finish)).ToJsonString());
        }

        Assert.Contains($"\"mX\":-56000,\"m\":{Funds - 56_000}", result, StringComparison.Ordinal);
        Assert.Contains($"\"rr\":10,\"mX\":98000,\"m\":{Funds + 98_000}", result, StringComparison.Ordinal);
        Assert.Contains($"\"mX\":-44000,\"m\":{Funds - 44_000}", result, StringComparison.Ordinal);
        Assert.Empty(real.Log.Errors);
        Assert.Equal(0, await cards.CountAsync("game.player_notice"));

        async Task<(long Main, long Stack)> MoneyAsync(RealSeat seat) => (await cards.MainAsync(seat.Player), await cards.StackAsync(seat.Player));
    }

    /// <summary>A player at the real table: the account it plays with, its binding, and what its socket was told.</summary>
    private sealed record RealSeat(TestPlayer Player, RoomBinding Binding, RecordingWatch Watch);

    /// <summary>
    /// One four-place table of Mậu Binh on the host that holds slot 1 of a database of its own, as
    /// TableActorOnPostgresTests puts the frame together for Tiến Lên: the real store, the test's clock, the deals planned.
    /// The registry writer only records (no seat row is ended here).
    /// </summary>
    private sealed class RealTable : IAsyncDisposable
    {
        private readonly CancellationTokenSource _stop = new();
        private readonly OwnMeters _meters = new();
        private readonly TableClock _clock;
        private readonly CardTableWorld _cards;

        private RealTable(CardTableWorld cards, long tableId)
        {
            _cards = cards;
            _clock = new TableClock(Time);
            Ids = new RoundIdPool(cards.Store, RetryJitter.None, Time, Log);
            var services = new TableServices(cards.Store, Ids, _clock, Dealing, new RecordingWrites(), RetryJitter.None, Time, TablePolicy.Default, new TableMetrics(_meters), Log)
            {
                Wire = global::Platform.Protocol.Tables.TableWireKind.Sunwin,
                ChatLine = Platform.GameHost.Games.TaiXiu.TaiXiuChatCommand.Line,
            };
            Table = new TableActor(new TableIdentity(tableId, new MauBinhGame(global::Games.MauBinh.MauBinhVariants.FlatScoopsGameId, global::Platform.Protocol.Tables.TableWireKind.Sunwin), Stake, 4, cards.Host), services, (_, _) => { });
        }

        public StagedClock Time { get; } = new(new DateTimeOffset(2026, 10, 27, 9, 0, 0, TimeSpan.Zero));

        public RoundIdPool Ids { get; }

        public PlannedShuffle Dealing { get; } = new();

        public RecordingLogger Log { get; } = new();

        public TableActor Table { get; }

        public static async Task<RealTable> OpenAsync(CardTableWorld cards)
        {
            var real = new RealTable(cards, await cards.TableAsync(seats: 4, stake: Stake, game: Game));
            _ = real.Ids.RunAsync(real._stop.Token);
            await StagedClock.InRealTimeAsync(() => real.Ids.Left >= RoundIdPool.Block, () => "The pool of round ids was never filled from the database's sequence.");
            return real;
        }

        /// <summary>A new player sits down as a join does it: a reservation, the seat's row in the database, the confirmation.</summary>
        public async Task<RealSeat> SitAsync()
        {
            var player = await _cards.PlayerAsync(Funds);
            var reserve = new TableAsk<Reservation>();
            Assert.Equal(Delivery.Taken, Table.TryPost(new Reserve(player.Id, reserve)));
            await DrainAsync();
            var reservation = (await reserve.WithinAsync(TimeSpan.Zero, Time, Ct)).Answer!;
            var seated = Assert.IsType<Seating.Seated>(await _cards.Store.SeatAsync(_cards.Host, new SeatKey(Table.TableId, reservation.Seat, player.Id), Ct));
            var standing = Assert.IsType<StoreAnswer<PlayerStanding>.Done>(await _cards.Store.ReadStandingAsync(player.Id, Ct)).Value;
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
