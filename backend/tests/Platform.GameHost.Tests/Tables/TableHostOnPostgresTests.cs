using System.Net;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Platform.Core.Identity;
using Platform.Core.Ledger;
using Platform.GameHost.Games.TienLen;
using Platform.GameHost.Realtime;
using Platform.GameHost.Tables;
using Platform.GameHost.Tests.Rooms;
using Platform.GameHost.Tests.TienLen;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Tables;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.Tables;
using Platform.Protocol.Tables;
using Platform.Protocol.TienLen;
using static Platform.GameHost.Tests.TienLen.TestCards;

namespace Platform.GameHost.Tests.Tables;

/// <summary>
/// THE THIN SLICE ON THE REAL STORE (step P6.L, part A): the game host as it runs — the program's own registration with
/// <c>Tables:Slot</c> set, its endpoint, the gateway, the host of the slot, the frame's core, the real Tiến Lên game —
/// over <see cref="CardTableStore"/>, the ledger and the identity service on PostgreSQL. Nothing is faked below the
/// sockets but the clock (the test's) and the shuffle (planned). What the slot's start-up owes is shown on the database:
/// a round the start before left "playing" is voided, its money back and its seats told, BEFORE this start serves; and
/// two sockets then play a round whose every number is a balance the ledger holds.
/// </summary>
public sealed class TableHostOnPostgresTests(PostgresFixture fixture)
{
    private const long Stake = 100;
    private const long Grant = 10_000_000;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_start_voids_the_round_the_start_before_left_playing_ends_its_seats_and_tells_its_players_before_it_opens_its_door()
    {
        await using var db = await fixture.CreateDatabaseAsync();

        // The start before this one: slot 1 under its claim, a round held at one table, somebody waiting at another —
        // and then it died, with no stop and no drain.
        var before = await CardTableWorld.CreateAsync(db);
        var (first, second, waiting) = (await before.PlayerAsync(), await before.PlayerAsync(), await before.PlayerAsync());
        var (playingTable, round) = await before.HeldAsync(first, second);
        var waitingTable = await before.TableOfAsync(waiting);
        Assert.Equal((CardTableWorld.Funds - CardTableWorld.Hold, CardTableWorld.Hold), (await before.MainAsync(first), await before.StackAsync(first)));
        var coins = await before.CoinsAsync();

        await using var host = new SliceOnPostgres(db);
        var tables = await host.OpenAsync();

        // This start's claim fenced the one before; the sweep closed its tables, voided its round — every hold back —,
        // ended its seats and left each player the words to read; and only then was the slot marked swept and served.
        Assert.Equal(before.Host.Epoch + 1, tables.Claim.Epoch);
        var voided = (await before.RoundAsync(round))!;
        Assert.Equal((CardRoundStatus.Voided, VoidReason.HostDied), (voided.Status, voided.Reason));
        foreach (var player in new[] { first, second })
        {
            Assert.Equal((CardTableWorld.Funds, 0L), (await before.MainAsync(player), await before.StackAsync(player)));
            Assert.Equal([TableWords.RoundVoidedByFault], await before.NoticesAsync(player));
        }

        Assert.Equal([TableWords.TableGone], await before.NoticesAsync(waiting));
        Assert.Equal(coins, await before.CoinsAsync());
        Assert.Equal(0, await before.CountAsync("game.card_seat WHERE left_at IS NULL"));
        Assert.Equal(0, await before.CountAsync($"game.card_table WHERE id IN ({playingTable}, {waitingTable}) AND status = 1"));
        Assert.True(await db.ScalarAsync<bool>($"SELECT ready_at IS NOT NULL AND epoch = {tables.Claim.Epoch} FROM game.card_host WHERE slot = 1"));
        Assert.Equal(SlotPathAnswer.Serve, host.Services.GetRequiredService<RoomServices>().Door.AnswerFor(1));
    }

    [Fact]
    public async Task Two_sockets_play_one_round_of_Tien_Len_on_the_ledger_and_leave_and_the_seat_book_is_written()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var host = new SliceOnPostgres(db);
        host.Dealing.Plan(DealOf(
            firstSeat: 0,
            "3c 4c 5c 6c 7c 8c 9c 10c Jc 3s 9s 10s Qs",
            "3h 4h 5h 6h 7h 8h 9h 10h Jh Ks Kc Kd Kh"));
        await host.OpenAsync();

        // The operator opens the game — its migration left it closed — and makes slot 1 serve.
        Assert.NotNull(await new GameSwitchStore(db.App).SetAsync(TienLenWire.GameId, open: true, "the operator", null, Ct));
        await SwitchAsync(db, to: 1);
        await host.AdvanceUntilAsync(() => Task.FromResult(host.Services.GetRequiredService<TableHost>().TakesNewSeats), TableHost.BeatEvery * 2, "Slot 1 never served.");
        var (first, second) = (await host.SignUpAsync("slice001", "sliceshow1"), await host.SignUpAsync("slice002", "sliceshow2"));
        using var owner = await host.LogInAsync(first, json: false);
        using var guest = await host.LogInAsync(second, json: true);

        var pool = new PoolNumber(TienLenWire.GameId, StakeIndex: 0, Seats: 2, CreateNew: false).Encode();
        var tableId = await RoomHost.JoinAsync(owner, pool);
        Assert.Equal(tableId, await RoomHost.JoinAsync(guest, pool));
        host.PastQuiet();
        await guest.SendAsync(ClientFrames.Room(tableId, TableWire.Ready));
        await host.SettleAsync(tableId, guest, owner);
        await owner.SendAsync(ClientFrames.Room(tableId, TableWire.Ready));
        await host.SettleAsync(tableId, owner, guest);

        // Dealt: the hold is on the ledger — a hundred stakes a seat, out of the main account into the seat's table stack.
        var round = await db.ScalarAsync<long>("SELECT id FROM game.card_round");
        Assert.Equal((Grant - (100 * Stake), 100 * Stake), await host.MoneyAsync(first));
        Assert.Equal((Grant - (100 * Stake), 100 * Stake), await host.MoneyAsync(second));
        Assert.Single(owner.Of(TienLenWire.Deal));
        Assert.Single(guest.Of(TienLenWire.Deal));

        (RoomClient Seat, string? Cards)[] moves =
        [
            (owner, "3c 4c 5c 6c 7c 8c 9c 10c Jc"), (guest, "3h 4h 5h 6h 7h 8h 9h 10h Jh"), (owner, null), (guest, "Ks Kc Kd Kh"),
        ];
        foreach (var (seat, cards) in moves)
        {
            await seat.SendAsync(ClientFrames.Room(tableId, cards is null ? TienLenWire.Pass : TienLenWire.Play, cards is null ? Pass() : Play(cards)));
            await host.SettleAsync(tableId, owner, guest);
        }

        // Settled on the ledger: the owner owes its four cards, the guest collects them less the rake — and every number
        // a socket read in its 252 is a balance the database holds.
        Assert.Equal((short)CardRoundStatus.Settled, await db.ScalarAsync<short>($"SELECT status FROM game.card_round WHERE id = {round}"));
        Assert.Equal((Grant - (4 * Stake), 0L), await host.MoneyAsync(first));
        Assert.Equal((Grant + (4 * Stake) - 8, 0L), await host.MoneyAsync(second));
        Assert.Equal(8, await db.ScalarAsync<long>("SELECT sum(balance)::bigint FROM ledger.account WHERE kind IN (30, 32)"));
        foreach (var seat in new[] { owner, guest })
        {
            var result = Assert.Single(seat.Of(TienLenWire.Finish));
            Assert.Equal((TableWire.Uid(second.PlayerId), Grant + (4 * Stake) - 8), ((string)result["fP"]!["uid"]!, (long)result["fP"]!["m"]!));
            Assert.Equal((TableWire.Uid(first.PlayerId), Grant - (4 * Stake)), ((string)result["ps"]![0]!["uid"]!, (long)result["ps"]![0]!["m"]!));
        }

        // Both leave when the result phase is over; the host's registry writer ends their rows and closes the table's.
        host.Clock.Advance(TienLenClock.ResultPhase);
        await host.SettleAsync(tableId, owner, guest);
        foreach (var seat in new[] { owner, guest })
        {
            await seat.SendAsync(ClientFrames.Leave(tableId));
            await seat.FlushAsync();
            Assert.Equal("""[4,true,0,0,0,""]""", Assert.Single(seat.OfType(TableWire.LeaveRoomResponse)).ToJsonString());
        }

        await SliceOnPostgres.UntilAsync(
            async () => await db.ScalarAsync<long>("SELECT (SELECT count(*) FROM game.card_seat WHERE left_at IS NULL) + (SELECT count(*) FROM game.card_table WHERE status = 1)") == 0,
            "The seats' rows and the table's were never written.");
        Assert.Equal(0, await db.ScalarAsync<long>("SELECT count(*) FROM game.player_notice"));
        Assert.Empty(host.Logs.Errors);
    }

    [Fact]
    public async Task A_colour_switch_lets_the_round_in_progress_play_out_and_settle_on_the_old_slot_while_the_new_slot_takes_the_new_seats()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        Assert.NotNull(await new GameSwitchStore(db.App).SetAsync(TienLenWire.GameId, open: true, "the operator", null, Ct));

        // Blue holds slot 1 and serves; a round is under way there.
        await using var blue = new SliceOnPostgres(db, slot: 1);
        blue.Dealing.Plan(DealOf(
            firstSeat: 0,
            "3c 4c 5c 6c 7c 8c 9c 10c Jc 3s 9s 10s Qs",
            "3h 4h 5h 6h 7h 8h 9h 10h Jh Ks Kc Kd Kh"));
        await blue.OpenAsync();
        await SwitchAsync(db, to: 1);
        var blueHost = blue.Services.GetRequiredService<TableHost>();
        await blue.AdvanceUntilAsync(() => Task.FromResult(blueHost.TakesNewSeats), TableHost.BeatEvery * 2, "Slot 1 never served.");
        var (first, second) = (await blue.SignUpAsync("switch001", "switchshow1"), await blue.SignUpAsync("switch002", "switchshow2"));
        using var owner = await blue.LogInAsync(first, json: false);
        using var guest = await blue.LogInAsync(second, json: true);
        var pool = new PoolNumber(TienLenWire.GameId, StakeIndex: 0, Seats: 2, CreateNew: false).Encode();
        var tableId = await RoomHost.JoinAsync(owner, pool);
        await RoomHost.JoinAsync(guest, pool);
        blue.PastQuiet();
        await guest.SendAsync(ClientFrames.Room(tableId, TableWire.Ready));
        await blue.SettleAsync(tableId, guest, owner);
        await owner.SendAsync(ClientFrames.Room(tableId, TableWire.Ready));
        await blue.SettleAsync(tableId, owner, guest);
        await owner.SendAsync(ClientFrames.Room(tableId, TienLenWire.Play, Play("3c 4c 5c 6c 7c 8c 9c 10c Jc")));
        await blue.SettleAsync(tableId, owner, guest);
        var round = await db.ScalarAsync<long>("SELECT id FROM game.card_round");

        // The deploy: green starts on slot 2 and sweeps it (stopped: no seat yet); the switch makes slot 2 serve and slot 1
        // retire, with ten minutes before its limit.
        await using var green = new SliceOnPostgres(db, slot: 2);
        await green.OpenAsync();
        Assert.False(green.Services.GetRequiredService<TableHost>().TakesNewSeats);

        // Green beats as a stopped slot while the deploy gets to its switch — and its clock moves no more: from here on it
        // hears of the switch only by asking (its first beat used to land after the switch by luck, and on a loaded CI
        // machine before it: the join below read "busy").
        var stamped = await db.ScalarAsync<DateTime>("SELECT heartbeat_at FROM game.card_host WHERE slot = 2");
        await green.AdvanceUntilAsync(
            async () => await db.ScalarAsync<DateTime>("SELECT heartbeat_at FROM game.card_host WHERE slot = 2") != stamped,
            TableHost.BeatEvery * 2,
            "Green never beat.");
        await SwitchAsync(db, to: 2);
        await blue.AdvanceUntilAsync(() => Task.FromResult(!blueHost.TakesNewSeats), TableHost.BeatEvery * 2, "Slot 1 never retired.");

        // The round on slot 1 plays out — three more moves — and is SETTLED: not one coin of it was voided.
        (RoomClient Seat, string? Cards)[] rest = [(guest, "3h 4h 5h 6h 7h 8h 9h 10h Jh"), (owner, null), (guest, "Ks Kc Kd Kh")];
        foreach (var (seat, cards) in rest)
        {
            await seat.SendAsync(ClientFrames.Room(tableId, cards is null ? TienLenWire.Pass : TienLenWire.Play, cards is null ? Pass() : Play(cards)));
            await blue.SettleAsync(tableId, owner, guest);
        }

        Assert.Equal((short)CardRoundStatus.Settled, await db.ScalarAsync<short>($"SELECT status FROM game.card_round WHERE id = {round}"));
        Assert.Single(owner.Of(TienLenWire.Finish));

        // Its result shown, the table closes with the words of an upgrade; the book is written; slot 1 says it has stopped.
        await blue.AdvanceUntilAsync(
            async () => await db.ScalarAsync<short>("SELECT state FROM game.card_host WHERE slot = 1") == 0,
            TienLenClock.ResultPhase + (TableHost.BeatEvery * 3),
            "Slot 1 never stopped.");
        await owner.FlushAsync();
        Assert.Equal(TableWords.Upgraded, (string)Assert.Single(owner.OfType(TableWire.LeaveRoomResponse))[5]!);
        Assert.Equal(0, await db.ScalarAsync<long>("SELECT count(*) FROM game.card_round WHERE status = 3"));
        Assert.Equal(0, await db.ScalarAsync<long>("SELECT (SELECT count(*) FROM game.card_seat WHERE left_at IS NULL) + (SELECT count(*) FROM game.card_table WHERE status = 1)"));

        // The new seats are the new slot's: the tap asks green's slot at once — green's last beat said "stopped".
        using var again = await green.LogInAsync(first, json: false);
        var newTable = await RoomHost.JoinAsync(again, pool);
        Assert.Equal(2, await db.ScalarAsync<short>($"SELECT host_slot FROM game.card_table WHERE id = {newTable}"));

        // The deploy stops blue: its slot is released — held by nobody, swept.
        await blue.DisposeAsync();
        Assert.True(await db.ScalarAsync<bool>("SELECT incarnation IS NULL AND ready_at IS NOT NULL AND state = 0 FROM game.card_host WHERE slot = 1"));
        // (Not counted: the in-memory test server's own socket, which throws "disposed" at a read once the host's drain has
        // closed it — the endpoint's middleware writes that as an error. A real Kestrel socket answers the close.)
        var errors = blue.Logs.Errors.Where(line => line != "An unhandled exception has occurred while executing the request.").ToList();
        Assert.True(errors.Count == 0, string.Join(" | ", errors));
    }

    [Fact]
    public async Task A_start_on_a_slot_that_retires_after_its_holder_died_voids_what_it_left_and_ends_the_slot_stopped()
    {
        // Review rs2, M1: the colour whose slot retired died with a round in play, and gamehost.sh starts that colour again.
        // Its start alone ends the slot: it claims it — still retiring —, sweeps the earlier epoch (the round voided, every
        // hold back) and, nothing of its own open, says the slot has stopped. No call of the store beyond a start's own.
        await using var db = await fixture.CreateDatabaseAsync();
        var before = await CardTableWorld.CreateAsync(db);
        Assert.True(Assert.IsType<StoreAnswer<bool>.Done>(await before.Store.MarkSweptAsync(1, before.Host.Epoch, Ct)).Value);
        var (first, second) = (await before.PlayerAsync(), await before.PlayerAsync());
        var (_, round) = await before.HeldAsync(first, second);
        var green = await before.ClaimAsync(2);
        Assert.True(Assert.IsType<StoreAnswer<bool>.Done>(await before.Store.MarkSweptAsync(2, green.Epoch, Ct)).Value);
        await SwitchAsync(db, to: 1);
        await SwitchAsync(db, to: 2);
        Assert.Equal(2, await db.ScalarAsync<short>("SELECT state FROM game.card_host WHERE slot = 1"));

        await using var host = new SliceOnPostgres(db, slot: 1);
        var tables = await host.OpenAsync();

        Assert.Equal(before.Host.Epoch + 1, tables.Claim.Epoch);
        Assert.False(host.Services.GetRequiredService<TableHost>().TakesNewSeats);
        var voided = (await before.RoundAsync(round))!;
        Assert.Equal((CardRoundStatus.Voided, VoidReason.HostDied), (voided.Status, voided.Reason));
        foreach (var player in new[] { first, second })
        {
            Assert.Equal((CardTableWorld.Funds, 0L), (await before.MainAsync(player), await before.StackAsync(player)));
        }

        await host.AdvanceUntilAsync(
            async () => await db.ScalarAsync<short>("SELECT state FROM game.card_host WHERE slot = 1") == 0,
            TableHost.BeatEvery * 3,
            "Slot 1 never stopped.");
    }

    /// <summary>
    /// The operator's switch of the serving slot (<c>worker tables-switch</c>, through the store's own
    /// <see cref="CardTableStore.SwitchServingAsync"/>): <paramref name="to"/> serves, the slot that served retires with a
    /// limit ten minutes away. The target must be ready — held, swept and beating: its host has just started.
    /// </summary>
    private static async Task SwitchAsync(TestDatabase db, int to)
    {
        var store = new CardTableStore(db.App, db.Ledger, TimeProvider.System, Microsoft.Extensions.Logging.Abstractions.NullLogger<CardTableStore>.Instance);
        var switched = await store.SwitchServingAsync(to, TimeSpan.FromMinutes(10), "test", Ct);
        Assert.True(switched is ServingSwitch.Switched or ServingSwitch.AlreadyServing, $"The switch to slot {to} answered {switched}.");
    }

    /// <summary>
    /// The real game host on an in-memory server, over a database of its own, with <c>Tables:Slot</c> = 1: the store, the
    /// ledger and the identity service are the real ones. The clock is the test's, and the deals are the ones it plans.
    /// </summary>
    private sealed class SliceOnPostgres(TestDatabase db, int slot = 1) : WebApplicationFactory<Program>
    {
        private static readonly ClientInfo Device = new("device-0001", 4, IPAddress.Loopback, "test-agent/1.0");
        private bool _disposed;

        public StagedClock Clock { get; } = new(DateTimeOffset.UtcNow);

        public DealingSource Dealing { get; } = new();

        public RoomLogs Logs { get; } = new();

        /// <summary>The host is up, its slot claimed and swept, and round ids drawn from the database's sequence.</summary>
        public async Task<ServedTables> OpenAsync()
        {
            var tables = Services.GetRequiredService<TableHost>();

            // The host's clock moves while it starts: a slot whose last heartbeat is recent (a start before this one that
            // died a moment ago) is waited for — on the DATABASE's clock — and the host looks again on its own.
            var patience = System.Diagnostics.Stopwatch.StartNew();
            while (tables.Serving is null && tables.ExecuteTask is not { IsCompleted: true } && patience.Elapsed < TimeSpan.FromSeconds(20))
            {
                Clock.Advance(TimeSpan.FromMilliseconds(250));
                await Task.Delay(25, Ct);
            }

            Assert.True(tables.Serving is not null, $"The host of the tables stopped before it served: {tables.ExecuteTask?.Exception?.GetBaseException()}");
            await StagedClock.InRealTimeAsync(() => Services.GetRequiredService<TableServices>().RoundIds.Left > 0, () => "The pool of round ids was never filled.");
            return tables.Serving!;
        }

        /// <summary>A new account, through the host's own identity service: its signup grant is its main balance.</summary>
        public async Task<SignedIn> SignUpAsync(string username, string displayName)
        {
            var result = await Services.GetRequiredService<IIdentityService>().SignUpAsync(new SignupRequest(username, "secret123", displayName, null, Device), Ct);
            Assert.True(result.Succeeded, result.Error?.Message);
            return result.Value!;
        }

        /// <summary>A socket of the player on slot 1's own path (where a seat is taken), its card-game zone logged in: the answer, cmd 100 and cmd 104 read.</summary>
        public async Task<RoomClient> LogInAsync(SignedIn player, bool json)
        {
            var socket = await Server.CreateWebSocketClient().ConnectAsync(
                new Uri(Server.BaseAddress, $"/ws/cardgame-s{slot}{(json ? "-json" : "")}?token={player.Tokens.WsToken}"), Ct);
            var client = new RoomClient(socket, json, player.PlayerId);
            await client.SendAsync(ClientFrames.LogIn(TableWire.Zone, player.Tokens.Signature));
            Assert.Equal("[1,true]", (await client.NextAsync()).ToJsonString());
            await client.NextAsync(TableWire.UserInfo);
            await client.NextAsync(104);
            return client;
        }

        /// <summary>
        /// Moves the host's clock in small steps until the database says so, <paramref name="limit"/> of the clock at the
        /// most: the heartbeat and the tables sleep on that clock.
        /// </summary>
        public async Task AdvanceUntilAsync(Func<Task<bool>> there, TimeSpan limit, string never)
        {
            var step = TimeSpan.FromMilliseconds(250);
            for (var moved = TimeSpan.Zero; !await there() && moved < limit; moved += step)
            {
                Clock.Advance(step);
                await Task.Delay(10, Ct);
            }

            await UntilAsync(there, never);
        }

        /// <summary>The player's main balance and table stack, as the store reads where a player stands.</summary>
        public async Task<(long Main, long Stack)> MoneyAsync(SignedIn player)
        {
            var standing = Assert.IsType<StoreAnswer<PlayerStanding>.Done>(await Services.GetRequiredService<ISeatRegistry>().ReadStandingAsync(player.PlayerId, Ct)).Value;
            return (standing.Balances.Gold, standing.TableStack);
        }

        public void PastQuiet() => Clock.Advance(TablePolicy.Default.SnapshotQuiet + TimeSpan.FromMilliseconds(2));

        /// <summary>Everything that was sent has had its effect: the sockets' work loops and the table have come to rest.</summary>
        public async Task SettleAsync(long tableId, params RoomClient[] clients)
        {
            foreach (var client in clients)
            {
                await client.FlushAsync();
            }

            var directory = Services.GetRequiredService<TableHost>().Serving!.Directory;
            await StagedClock.InRealTimeAsync(() => directory.Find(tableId) is null or { Idle: true }, () => "The table never came to rest.");
            foreach (var client in clients)
            {
                await client.FlushAsync();
            }
        }

        /// <summary>Until the database says so: a wait in real time, with patience and no meaning.</summary>
        public static async Task UntilAsync(Func<Task<bool>> there, string never)
        {
            var patience = System.Diagnostics.Stopwatch.StartNew();
            while (!await there())
            {
                Assert.True(patience.Elapsed < TimeSpan.FromSeconds(15), never);
                await Task.Delay(20, Ct);
            }
        }

        /// <summary>The host's stop drains over a window of its clock: the clock moves while it stops. Once.</summary>
        public override async ValueTask DisposeAsync()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            using var moving = new CancellationTokenSource();
            var mover = MoveClockAsync(moving.Token);
            try
            {
                await base.DisposeAsync();
            }
            finally
            {
                await moving.CancelAsync();
                await mover;
            }
        }

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseSetting("ConnectionStrings:Platform", db.AppConnectionString);
            builder.UseSetting("Identity:SignupGrant", Grant.ToString(System.Globalization.CultureInfo.InvariantCulture));
            builder.UseSetting(TableHostOptions.SlotKey, slot.ToString(System.Globalization.CultureInfo.InvariantCulture));
            builder.ConfigureLogging(logging =>
            {
                logging.AddProvider(Logs);
                logging.AddFilter<RoomLogs>(null, LogLevel.Error);
            });
            builder.ConfigureServices(services =>
            {
                services.AddSingleton<TimeProvider>(Clock);
                services.AddSingleton(RetryJitter.None);
                services.AddSingleton<IRandomSource>(Dealing);
            });
        }

        private async Task MoveClockAsync(CancellationToken cancellationToken)
        {
            try
            {
                while (true)
                {
                    Clock.Advance(TimeSpan.FromMilliseconds(500));
                    await Task.Delay(5, cancellationToken);
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                // The host stopped.
            }
        }
    }
}
