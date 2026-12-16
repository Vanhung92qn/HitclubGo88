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
/// <see cref="CardTableStore"/> on PostgreSQL — real players, real logins, the ledger, the migration's game 8 — or 2008 (as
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

    /// <summary>
    /// Hitclub's and Go88's Phỏm (2008, V579's switch opened by the operator) over the real store, a round won by one card left
    /// and covered (docs/cong/SO-LUAT-NHOM-A.md §17): the three seats of <c>PhomGameTests.ThreeSeats</c> — B eats A's K♠ as its
    /// final card; C, in its laying turn, lays down to one card, or lays eight and sends K♣ down to one. Held at 17 stakes for
    /// each other seat, settled in one transaction of entries that sum to nothing, with B covering the table: A pays B its final
    /// card (4,000), B pays C 5,000 for each other seat (10,000), C's 10,000 raked 2%. Every number is written out by hand.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_round_of_2008_won_by_a_lay_or_a_send_down_to_one_card_is_settled_on_the_ledger_with_the_last_final_eater_covering_it(bool bySend)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var rules = PhomVariants.Of(PhomVariants.RisingEatsGameId).Rules;
        var game = new ScriptedPhom(
            new PhomGame(PhomVariants.RisingEatsGameId, TableWireKind.Sunwin),
            ["Ks 4c 7d 10s 2h 5c 8d Jh Ah 6s", "Kd Kh 3h 3d 8c 9d 4s Jc Ac", "2s 2c 2d 5h 6h 7h 8h 9h Kc"],
            "As 3s 5s 8s 6c 7c 9c 4d Js 10h");
        await using var real = await RealPhomTable.OpenAsync(db, game);
        RealSeat[] seats = [await real.SitAsync(), await real.SitAsync(), await real.SitAsync()];
        var (a, b, c) = (seats[0], seats[1], seats[2]);
        var coins = await real.Cards.CoinsAsync();
        await real.AdvanceAsync(TablePolicy.Default.SnapshotQuiet);
        await real.SayAsync(b, TableWire.Ready);
        await real.SayAsync(c, TableWire.Ready);
        await real.SayAsync(a, TableWire.Ready);

        // Dealt: 17 stakes for each other seat held, out of the main account into the table stack.
        var round = await real.Cards.Db.ScalarAsync<long>("SELECT id FROM game.card_round");
        var hold = rules.MaximumLoss(Stake, seats.Length);
        Assert.Equal(34 * Stake, hold);
        var held = (await real.Cards.RoundAsync(round))!;
        Assert.Equal((CardRoundStatus.Playing, 3, hold, 200), (held.Status, held.Dealt, held.Hold, held.RakeBasisPoints));
        foreach (var seat in seats)
        {
            Assert.Equal((Funds - hold, hold), await MoneyAsync(real, seat));
        }

        async Task Say(RealSeat seat, long command, string cards = "")
        {
            var codes = new JsonArray([.. PhomCards.S(cards).Select(card => (JsonNode?)JsonValue.Create((long)card.Code))]);
            await real.SayAsync(seat, command, command == PhomWire.Discard ? new JsonObject { ["cs"] = codes.Single()!.DeepClone() }
                : command is PhomWire.Lay or PhomWire.Send ? new JsonObject { ["cs"] = codes }
                : null);
            Assert.True(seat.Watch.Of(TableWire.Error).Count == 0, $"{command} {cards} was refused");
        }

        await Say(a, PhomWire.Discard, "10s");
        var next = 1;
        foreach (var card in new[] { "As", "3s", "5s", "8s", "6c", "7c", "9c", "4d" })
        {
            await Say(seats[next], PhomWire.Draw);
            await Say(seats[next], PhomWire.Discard, card);
            next = (next + 1) % 3;
        }

        await Say(a, PhomWire.Draw);
        await Say(a, PhomWire.Discard, "Ks");
        await Say(b, PhomWire.Eat);
        await Say(b, PhomWire.Lay);
        await Say(b, PhomWire.Discard, "Ac");
        await Say(c, PhomWire.Draw);
        if (bySend)
        {
            await Say(c, PhomWire.Lay, "2s 2c 2d 5h 6h 7h 8h 9h");
            Assert.Equal(CardRoundStatus.Playing, (await real.Cards.RoundAsync(round))!.Status);
            await Say(c, PhomWire.Send, "Kc");
        }
        else
        {
            await Say(c, PhomWire.Lay, "2s 2c 2d 5h 6h 7h 8h 9h 10h");
        }

        // Settled, by hand: the round's row, each seat's row and balance, the rake, the stacks emptied, the coins kept.
        var settled = (await real.Cards.RoundAsync(round))!;
        Assert.Equal((CardRoundStatus.Settled, 10_000L, 200L, true), (settled.Status, settled.Collected, settled.Rake, settled.Ended));
        long[] nets = [-4_000, -6_000, 9_800];
        Assert.Equal(
            string.Join(',', seats.Select((seat, i) => (seat.Binding.Seat, Net: nets[i], Rake: i == 2 ? 200 : 0)).OrderBy(row => row.Seat).Select(row => $"{row.Seat}:{row.Net}:{row.Rake}:{Funds + row.Net}")),
            await real.Cards.Db.ScalarAsync<string>(
                $"SELECT string_agg(seat || ':' || net || ':' || rake || ':' || balance_after, ',' ORDER BY seat) FROM game.card_round_seat WHERE round_id = {round}"));
        for (var i = 0; i < seats.Length; i++)
        {
            Assert.Equal((Funds + nets[i], 0L), await MoneyAsync(real, seats[i]));
        }

        Assert.Equal(200L, await real.Cards.HouseRakeAsync());
        Assert.Equal(coins, await real.Cards.CoinsAsync());
        Assert.Equal([TransactionKind.TableHold, TransactionKind.Settle], await real.Cards.TransactionsOfAsync(round));

        // Each of the round's two transactions is a set of entries that sum to nothing.
        Assert.Equal(
            "2 transactions, sums 0,0",
            await real.Cards.Db.ScalarAsync<string>(
                $"""
                SELECT count(*) || ' transactions, sums ' || string_agg(total::text, ',' ORDER BY id)
                  FROM (SELECT t.id, sum(e.amount) AS total
                          FROM ledger.transaction AS t JOIN ledger.entry AS e ON e.transaction_id = t.id
                         WHERE t.reference_kind = {LedgerReferenceKind.TableRound} AND t.reference_id = {round}
                         GROUP BY t.id) AS sums
                """));

        // The record the database keeps plays again under 2008's rules to the same end: B covers C's win.
        var format = await real.Cards.Db.ScalarAsync<short>($"SELECT record_format FROM game.card_round WHERE id = {round}");
        var bytes = await real.Cards.Db.ScalarAsync<byte[]>($"SELECT record FROM game.card_round WHERE id = {round}");
        var outcome = RoundTranscript.Decode(format, bytes).Replay(rules).Outcome ?? throw new Xunit.Sdk.XunitException("The record does not end the round.");
        Assert.Equal(
            (bySend ? RoundEnding.SentWin : RoundEnding.LaidWin, c.Binding.Seat, (int?)b.Binding.Seat),
            (outcome.Ending, outcome.WinnerSeat, outcome.CoveringSeat));

        // What each socket read: one 855 — C's win, its melds on the table already; B covering the table — with the balances.
        foreach (var seat in seats)
        {
            var result = Assert.Single(seat.Watch.Of(PhomWire.Finish));
            Assert.Equal($$"""{"uid":"{{TableWire.Uid(c.Player.Id)}}","pS":6,"lCs":[]}""", FrameAssert.Json(result["fP"]!));
            var rows = result["ps"]!.AsArray().Select(row => row!.AsObject()).ToList();
            for (var i = 0; i < seats.Length; i++)
            {
                var row = rows.Single(row => (string)row["uid"]! == TableWire.Uid(seats[i].Player.Id));
                Assert.Equal((nets[i], Funds + nets[i], new long[] { 0, 12, 7 }[i]), ((long)row["mX"]!, (long)row["m"]!, (long)row["fT"]!));
            }
        }

        Assert.Empty(real.Log.Errors);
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

        private RealPhomTable(CardTableWorld cards, ITableGame game, long tableId, int places)
        {
            Cards = cards;
            _clock = new TableClock(Time);
            Ids = new RoundIdPool(cards.Store, RetryJitter.None, Time, Log);
            var services = new TableServices(
                cards.Store, Ids, _clock, new SeededRandom(Seed), new WritesToTheStore(cards.Store), RetryJitter.None, Time, TablePolicy.Default, new TableMetrics(_meters), Log)
            {
                Wire = TableWireKind.Sunwin,
                ChatLine = Platform.GameHost.Games.TaiXiu.TaiXiuChatCommand.Line,
            };
            Table = new TableActor(new TableIdentity(tableId, game, Stake, places, cards.Host), services, (_, _) => { });
        }

        public StagedClock Time { get; } = new(new DateTimeOffset(2026, 10, 27, 9, 0, 0, TimeSpan.Zero));

        public CardTableWorld Cards { get; }

        public RoundIdPool Ids { get; }

        public RecordingLogger Log { get; } = new();

        public TableActor Table { get; }

        /// <summary>A table of <paramref name="scripted"/> — Sunwin's Phỏm (8) when none is named — its switch opened by the operator.</summary>
        public static async Task<RealPhomTable> OpenAsync(TestDatabase db, ScriptedPhom? scripted = null)
        {
            ITableGame game = scripted is null ? new PhomGame(PhomVariants.FlatEatsGameId, TableWireKind.Sunwin) : scripted;
            var cards = await CardTableWorld.CreateAsync(db);
            Assert.NotNull(await new GameSwitchStore(db.App).SetAsync((short)game.GameId, open: true, "the operator", null, Ct));
            var real = new RealPhomTable(cards, game, await cards.TableAsync(seats: 4, stake: Stake, game: game.GameId), places: 4);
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
