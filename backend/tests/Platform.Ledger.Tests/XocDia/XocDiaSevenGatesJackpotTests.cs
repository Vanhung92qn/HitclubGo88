using System.Text.Json.Nodes;
using Games.XocDia;
using Games.XocDia.SevenGates;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;
using Npgsql;
using NpgsqlTypes;
using Platform.Core.Ledger;
using Platform.Infrastructure.Backoffice;
using Platform.Infrastructure.Games.Jackpot;
using Platform.Infrastructure.Games.XocDia;
using Platform.Infrastructure.Games.XocDia.SevenGates;
using Platform.Infrastructure.Outbox;
using Platform.Infrastructure.Reconciliation;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.Outbox;

namespace Platform.Ledger.Tests.XocDia;

/// <summary>
/// Xóc Đĩa 2009's jackpot "Hũ Phụng" (docs/cong/go88/HOP-DONG-XOC-DIA.md "Hũ Phụng") in the database, through the runtime role: the
/// Phoenix room's close draws four slot cells on the bowl as it ends — set-cầu and auto-thua done — and lays them with the close; an
/// operator's ask, written on gate 7, "the bowl's gate", makes three or four of them alike the bowl and pops the pool on the bowl's own
/// gate, shared by stake with everyone there — the names the virtual table showed and the real players —; nobody on that gate, the ask is
/// cancelled; without an ask the cells never pop (the owner, 2026-12-26: only the admin pops it). The real players' shares are paid by
/// one ledger transfer before the settlement, once whatever is sent again and by whichever host settles. The database refuses each other
/// way (V803; it still takes a pop by the round's own result, origin 2: the pops before 2026-12-26 are of it), and the reconciliation
/// reads it back. Amounts worked out by hand: the pool's seed 50,000,000, 50 ten-thousandths of a round's stakes (its wallets' and its
/// guests').
/// </summary>
public sealed class XocDiaSevenGatesJackpotTests(PostgresFixture fixture)
{
    private const short GameId = XocDiaSevenGatesJackpotRoom.GameId;
    private const short Phoenix = XocDiaSevenGatesJackpotRoom.Room;
    private const int BowlGate = XocDiaSevenGatesJackpotRoom.BowlGate;
    private const long Seed = 50_000_000;

    private const int FourRed = (int)Gate.FourRed;
    private const int ThreeRed = (int)Gate.ThreeRed;
    private const int Even = (int)Gate.Even;
    private const int ThreeWhite = (int)Gate.ThreeWhite;
    private const int FourWhite = (int)Gate.FourWhite;
    private const int Odd = (int)Gate.Odd;
    private const int DoublePair = (int)Gate.DoublePair;

    /// <summary>A name of the virtual table: an id no player of the tests has (theirs start at 9,001).</summary>
    private const long Anna = 7_000_001;

    /// <summary>A cell drawn on its own that shows the bowl's figure; the first draw of a popping slot: four alike.</summary>
    private const int Alike = 0;

    /// <summary>The first draw of a popping slot that shows three alike; the odd cell's place and its figure follow.</summary>
    private const int ThreeAlike = XocDiaSevenGatesSlot.MatchWeight;

    private static readonly IConfiguration LabClosed = new ConfigurationBuilder()
        .AddInMemoryCollection(new Dictionary<string, string?> { ["Identity:RegistrationOpen"] = "false" })
        .Build();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>
    /// (a, d, f) An operator's ask pops the round: three cells alike its bowl of two white — Sấp Đôi, its gate —, shared there with a guest
    /// and two real players by stake; the pool back to its seed; the real players' shares paid by one transfer, before the settlement.
    /// An earlier settlement paid them and died before its own transaction; the settlement pays them again with the pop's key — applied
    /// once —, then settles; sent again, nothing moves.
    /// </summary>
    [Fact]
    public async Task An_asked_round_pops_on_its_bowl_s_gate_shared_with_guests_and_wallets_and_paid_once()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var slot = new Scripted(ThreeAlike, 3, 0);
        var world = await XocDiaWorld.CreateAsync(db, Ct, slotRandom: slot);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var a = await world.Players.PlayerAsync(100_000, Ct);
        var b = await world.Players.PlayerAsync(100_000, Ct);
        var c = await world.Players.PlayerAsync(100_000, Ct);
        var houseBefore = await world.HouseCapitalAsync();
        var round = await world.BettingAsync(lease, Phoenix, XocDiaWorld.Draw(XocDiaWorld.CoinsWithWhiteCount(2)), Ct);
        await world.BetAsync(
            round.Id,
            Ct,
            XocDiaWorld.Request(a, (DoublePair, 10_000), (Even, 5_000)),
            XocDiaWorld.Request(b, (DoublePair, 30_000)),
            XocDiaWorld.Request(c, (FourRed, 20_000)));
        await AskAsync(db);
        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(25), Ct);

        // 50,000,000 + 50 ten-thousandths of the 65,000 the players staked and the 1,000,000 the table showed (5,325): 50,005,325 to
        // share over the 50,000 on Sấp Đôi — a's 10,000, b's 30,000, anna's 10,000 — a fifth, three fifths, a fifth.
        var closed = await world.Store.CloseWithJackpotAsync(lease, round.Id, Shown(1_000_000, (DoublePair, Anna, "anna", 10_000), (FourRed, Anna + 1, "binh", 5_000)), Ct);

        Assert.True(closed.Closed);
        Assert.Equal([2, 2, 2, 0], closed.Cells);
        var pop = closed.Jackpot!;
        Assert.Equal((JackpotPopStatus.Popped, DoublePair, 50_005_325L), (pop.Status, pop.Gate, pop.Amount!.Value));
        Assert.Equal([2, 2, 2, 0], pop.Results);
        Assert.Equal((short)JackpotPopOrigin.Admin, await db.ScalarAsync<short>($"SELECT origin FROM game.jackpot_pop WHERE id = {pop.Id}"));
        Assert.Equal(0, slot.Left);
        var read = await world.Store.ReadRoundAsync(round.Id, Ct);
        Assert.Equal((XocDiaRoundStatus.Closed, true), (read!.Status, read.PoppedJackpot));
        Assert.Equal([2, 2, 2, 0], read.Slot);
        var jackpots = new JackpotStore(db.App);
        Assert.Equal(
            [
                new JackpotShare(b.Id, $"name{b.Id}", 30_000, 30_003_195, Wallet: true),
                new JackpotShare(a.Id, $"name{a.Id}", 10_000, 10_001_065, Wallet: true),
                new JackpotShare(Anna, "anna", 10_000, 10_001_065),
            ],
            await jackpots.ReadSharesAsync(pop.Id, 25, Ct));
        var pool = await jackpots.ReadPoolAsync(GameId, Ct);
        Assert.Equal((Seed, round.Id), (pool!.Amount, pool.LastRoundId));
        Assert.Equal(0L, await PopTransfersAsync(db));

        var earlier = await JackpotStore.PayWalletSharesAsync(db.App, db.Ledger, GameId, round.Id, Ct);
        Assert.Equal((pop.Id, 40_004_260L, 2, true), (earlier!.PopId, earlier.Paid, earlier.Players, earlier.AppliedNow));
        Assert.True(await world.Store.SettleAsync(lease, round.Id, Ct));
        Assert.True(await world.Store.SettleAsync(lease, round.Id, Ct));
        var again = await JackpotStore.PayWalletSharesAsync(db.App, db.Ledger, GameId, round.Id, Ct);
        Assert.Equal((earlier.TransactionId, false), (again!.TransactionId, again.AppliedNow));

        // Two white: Sấp Đôi pays 2.64, Chẵn 1.98, 4 Đỏ loses.
        Assert.Equal(1L, await PopTransfersAsync(db));
        Assert.Equal(
            (100_000 - 15_000 + 26_400 + 9_900 + 10_001_065L, 100_000 - 30_000 + 79_200 + 30_003_195L, 100_000 - 20_000L),
            (await world.BalanceAsync(a.Main, Ct), await world.BalanceAsync(b.Main, Ct), await world.BalanceAsync(c.Main, Ct)));
        Assert.Equal(houseBefore - 40_004_260 + 65_000 - 115_500, await world.HouseCapitalAsync());
        Assert.Equal(0L, await world.EscrowAsync(round.Id, Ct));
        await AssertReconcilesCleanAsync(db);

        // The admin's board of the Phoenix room, as the backoffice reads it: the round's cells in its history, the pop the newest of
        // its asks — the operator's, on Sấp Đôi, two wallets paid —; Long's board keeps no jackpot.
        await using var backoffice = NpgsqlDataSource.Create(PostgresFixture.AsBackofficeRole(db.AppConnectionString));
        var admin = new XocDiaResultAdmin(backoffice, LabClosed);
        var board = JsonNode.Parse(await admin.TableAsync(GameId, Phoenix, Ct))!;
        Assert.Equal("[2,2,2,0]", board["history"]![0]!["slots"]!.ToJsonString());
        var ask = board["jackpot"]!["asks"]![0]!;
        Assert.Equal(
            (pop.Id, 2L, 1L, (long)DoublePair, 50_005_325L, 3L, 2L, 40_004_260L),
            ((long)ask["id"]!, (long)ask["status"]!, (long)ask["origin"]!, (long)ask["gate"]!, (long)ask["amount"]!, (long)ask["shares"]!,
                (long)ask["realShares"]!, (long)ask["realPaid"]!));
        Assert.Null(JsonNode.Parse(await admin.TableAsync(GameId, 6, Ct))!["jackpot"]);
    }

    /// <summary>
    /// Without an ask the jackpot never pops, whoever stands on the bowl's gate (the owner, 2026-12-26): a draw that would show the bowl
    /// three times is drawn again until it does not; no pop is written, nobody is paid, and the round adds to the pool.
    /// </summary>
    [Fact]
    public async Task Without_an_ask_the_cells_never_show_the_bowl_three_times_and_nothing_pops()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        // Three alike, then four alike — each drawn again —, then two.
        var slot = new Scripted(Alike, Alike, Alike, Other(0), Alike, Alike, Alike, Alike, Alike, Alike, Other(1), Other(2));
        var world = await XocDiaWorld.CreateAsync(db, Ct, slotRandom: slot);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var a = await world.Players.PlayerAsync(100_000, Ct);
        var round = await world.BettingAsync(lease, Phoenix, XocDiaWorld.Draw(XocDiaWorld.CoinsWithWhiteCount(2)), Ct);
        await world.BetAsync(round.Id, Ct, XocDiaWorld.Request(a, (DoublePair, 10_000)));
        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(25), Ct);

        var closed = await world.Store.CloseWithJackpotAsync(lease, round.Id, Shown(10_000, (DoublePair, Anna, "anna", 10_000)), Ct);

        Assert.True(closed.Closed);
        Assert.Equal([2, 2, 1, 3], closed.Cells);
        Assert.Null(closed.Jackpot);
        Assert.Equal(0, slot.Left);
        Assert.False((await world.Store.ReadRoundAsync(round.Id, Ct))!.PoppedJackpot);
        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM game.jackpot_pop"));
        // 50 ten-thousandths of 20,000.
        Assert.Equal(Seed + 100, (await new JackpotStore(db.App).ReadPoolAsync(GameId, Ct))!.Amount);
        Assert.True(await world.Store.SettleAsync(lease, round.Id, Ct));
        Assert.Equal(0L, await PopTransfersAsync(db));
        await AssertReconcilesCleanAsync(db);
    }

    /// <summary>
    /// (b) An operator's ask, written on gate 7 before the bowl is known, with a set-cầu laid after it: the set bowl stands (four white),
    /// the cells are drawn to pop on it, and the ask pops on the set bowl's gate — 4 Trắng — in the UPDATE that decides it (origin 1).
    /// Another gate is refused by the asker, with its reason, and nothing is written.
    /// </summary>
    [Fact]
    public async Task An_operator_s_ask_pops_on_the_gate_of_the_bowl_as_it_ends_a_set_cau_first()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        // The odd cell second, showing the first other figure (0).
        var slot = new Scripted(ThreeAlike, 1, 0);
        var world = await XocDiaWorld.CreateAsync(db, Ct, LabClosed, slot);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var a = await world.Players.PlayerAsync(100_000, Ct);
        var round = await world.BettingAsync(lease, Phoenix, XocDiaWorld.Draw(XocDiaWorld.CoinsWithWhiteCount(0)), Ct);
        await world.BetAsync(round.Id, Ct, XocDiaWorld.Request(a, (FourWhite, 10_000), (FourRed, 10_000)));
        var asker = new XocDiaSevenGatesJackpotAsker(db.App);

        var refused = await asker.AskAsync(GameId, FourWhite, "owner", null, Ct);
        Assert.Equal(((JackpotPop?)null, "Hũ Phụng chỉ nhận lệnh ở cửa 7 — cửa theo bát: ván nổ ở cửa của bát khi khoá."), (refused.Pop, refused.Refusal));
        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM game.jackpot_pop"));
        var asked = await asker.AskAsync(GameId, BowlGate, "owner", "phoenix", Ct);
        Assert.True(asked.Stands, asked.Refusal);
        Assert.Equal((BowlGate, round.Id), (asked.Pop!.Gate, asked.Pop.RoundId));
        await ExecuteAsOwnerAsync(
            db, $"INSERT INTO game.xocdia_result_override (game_id, room, coin1, coin2, coin3, coin4, created_by) VALUES ({GameId}, {Phoenix}, 1, 1, 1, 1, 'admin:owner')");
        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(25), Ct);

        // 50,000,000 + 50 ten-thousandths of 20,000 (100), all to a, alone on 4 Trắng.
        var closed = await world.Store.CloseWithJackpotAsync(lease, round.Id, JackpotClose.Nothing, Ct);

        Assert.Equal([4, 0, 4, 4], closed.Cells);
        var pop = closed.Jackpot!;
        Assert.Equal((asked.Pop.Id, JackpotPopStatus.Popped, FourWhite, 50_000_100L), (pop.Id, pop.Status, pop.Gate, pop.Amount!.Value));
        Assert.Equal([4, 0, 4, 4], pop.Results);
        Assert.Equal("1,4,1", await db.ScalarAsync<string>($"SELECT concat_ws(',', origin, gate, count(*) OVER ()) FROM game.jackpot_pop WHERE id = {pop.Id}"));
        Assert.Equal(4, await db.ScalarAsync<int>($"SELECT (coin1 + coin2 + coin3 + coin4)::int FROM game.xocdia_round WHERE id = {round.Id}"));
        Assert.Equal(
            $"2,{round.Id}",
            await db.ScalarAsync<string>($"SELECT status || ',' || applied_round_id FROM game.xocdia_result_override WHERE game_id = {GameId} AND room = {Phoenix}"));
        Assert.Equal(0, slot.Left);

        // 4 Trắng pays 15.84; 4 Đỏ loses. The share is paid once, before the settlement.
        Assert.True(await world.Store.SettleAsync(lease, round.Id, Ct));
        Assert.Equal(100_000 - 20_000 + 158_400 + 50_000_100L, await world.BalanceAsync(a.Main, Ct));
        Assert.Equal(1L, await PopTransfersAsync(db));
        await AssertReconcilesCleanAsync(db);
    }

    /// <summary>
    /// (c) Nobody on the bowl's gate — a real player on Lẻ, a guest on Lẻ, none on 4 Đỏ —: the ask is cancelled with its reason, stays on
    /// gate 7, and the cells never show the bowl three times — a draw that would is drawn again (here four alike, then one) —; the round
    /// adds to the pool all the same.
    /// </summary>
    [Fact]
    public async Task Nobody_on_the_bowl_s_gate_cancels_the_ask_and_the_cells_never_pop()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var slot = new Scripted(Alike, Alike, Alike, Alike, Alike, Other(0), Other(0), Other(0));
        var world = await XocDiaWorld.CreateAsync(db, Ct, slotRandom: slot);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var a = await world.Players.PlayerAsync(100_000, Ct);
        var round = await world.BettingAsync(lease, Phoenix, XocDiaWorld.Draw(XocDiaWorld.CoinsWithWhiteCount(0)), Ct);
        await world.BetAsync(round.Id, Ct, XocDiaWorld.Request(a, (Odd, 4_000)));
        await AskAsync(db);
        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(25), Ct);

        var closed = await world.Store.CloseWithJackpotAsync(lease, round.Id, Shown(10_000, (Odd, Anna, "anna", 10_000)), Ct);

        Assert.Equal([0, 1, 1, 1], closed.Cells);
        Assert.Equal(
            (JackpotPopStatus.Cancelled, BowlGate, JackpotStore.Reasons.NobodyOnTheGate(round.Gn)),
            (closed.Jackpot!.Status, closed.Jackpot.Gate, closed.Jackpot.Reason));
        Assert.Equal(0, slot.Left);
        Assert.False((await world.Store.ReadRoundAsync(round.Id, Ct))!.PoppedJackpot);
        // 50 ten-thousandths of 14,000.
        Assert.Equal(Seed + 70, (await new JackpotStore(db.App).ReadPoolAsync(GameId, Ct))!.Amount);
        Assert.True(await world.Store.SettleAsync(lease, round.Id, Ct));
        Assert.Equal(0L, await PopTransfersAsync(db));
        await AssertReconcilesCleanAsync(db);
    }

    /// <summary>
    /// (e) The host that closed a popped round dies before it settles: its close sent again finds the round closed and changes nothing;
    /// another host takes the lease and settles — the shares paid first, in a transaction of their own, then the round —; the dead host's
    /// settlement, sent late under its old lease, meets the same keys, and nothing moves twice.
    /// </summary>
    [Fact]
    public async Task A_popped_round_its_host_died_before_settling_is_paid_once_by_the_host_that_settles_it()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await XocDiaWorld.CreateAsync(db, Ct, slotRandom: new Scripted(Alike));
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var a = await world.Players.PlayerAsync(100_000, Ct);
        var round = await world.BettingAsync(lease, Phoenix, XocDiaWorld.Draw(XocDiaWorld.CoinsWithWhiteCount(1)), Ct);
        await world.BetAsync(round.Id, Ct, XocDiaWorld.Request(a, (ThreeRed, 10_000)));
        await AskAsync(db);
        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(25), Ct);
        var closed = await world.Store.CloseWithJackpotAsync(lease, round.Id, JackpotClose.Nothing, Ct);
        Assert.Equal((JackpotPopStatus.Popped, ThreeRed, Seed + 50), (closed.Jackpot!.Status, closed.Jackpot.Gate, closed.Jackpot.Amount!.Value));

        // Its answer was lost: sent again, the round is no longer open — nothing drawn, nothing added, no second pop.
        Assert.Equal(XocDiaSevenGatesClose.NotClosed, await world.Store.CloseWithJackpotAsync(lease, round.Id, JackpotClose.Nothing, Ct));
        Assert.Equal(Seed, (await new JackpotStore(db.App).ReadPoolAsync(GameId, Ct))!.Amount);
        Assert.Equal(1L, await db.ScalarAsync<long>($"SELECT count(*) FROM game.jackpot_pop WHERE game_id = {GameId}"));

        await ExecuteAsOwnerAsync(db, $"UPDATE game.lease SET expires_at = clock_timestamp() - interval '1 second' WHERE game_id = {GameId}");
        var other = new XocDiaRoundStore(db.App, db.Ledger, TimeProvider.System, GameId, XocDiaWorld.Rooms);
        var taken = await other.TryAcquireLeaseAsync("host-b", Guid.NewGuid(), TimeSpan.FromMinutes(5), Ct) ?? throw new InvalidOperationException("The lease is held.");
        Assert.True(await other.SettleAsync(taken, round.Id, Ct));
        // The dead host's settlement, sent late: its key answers it as applied, and nothing moves (the balances below).
        Assert.True(await world.Store.SettleAsync(lease, round.Id, Ct));

        // 3 Đỏ pays 3.96. The shares' transfer is the older transaction: paid before the round settled.
        Assert.Equal(100_000 - 10_000 + 39_600 + Seed + 50, await world.BalanceAsync(a.Main, Ct));
        Assert.Equal(1L, await PopTransfersAsync(db));
        Assert.True(await db.ScalarAsync<bool>(
            $"""
            SELECT (SELECT t.id FROM ledger.transaction AS t WHERE t.reference_kind = {LedgerReferenceKind.JackpotPop} AND t.reference_id = {closed.Jackpot.Id})
                 < (SELECT t.id FROM ledger.transaction AS t WHERE t.idempotency_key = 'xd:settle:{round.Id}')
            """));
        await AssertReconcilesCleanAsync(db);
    }

    /// <summary>
    /// (g) The ask races the close: it holds the round FOR SHARE while betting is open, as the asker does; betting ends and the close
    /// waits for it; the ask commits and the close, once through, reads it and pops on the bowl's gate. An ask after the close is refused,
    /// with nothing written.
    /// </summary>
    [Fact]
    public async Task An_ask_that_holds_the_round_as_it_closes_is_read_by_the_close()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await XocDiaWorld.CreateAsync(db, Ct, slotRandom: new Scripted(Alike));
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var a = await world.Players.PlayerAsync(100_000, Ct);
        var round = await world.BettingAsync(lease, Phoenix, XocDiaWorld.Draw(XocDiaWorld.CoinsWithWhiteCount(3)), Ct);
        await world.BetAsync(round.Id, Ct, XocDiaWorld.Request(a, (ThreeWhite, 10_000)));
        // Betting ends about a second from now.
        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(16), Ct);

        await using var connection = await db.App.OpenConnectionAsync(Ct);
        await using var transaction = await connection.BeginTransactionAsync(Ct);
        await using (var hold = new NpgsqlCommand(
            "SELECT r.gn FROM game.xocdia_round AS r WHERE r.id = $1 AND r.status = 1 AND r.closes_at > clock_timestamp() FOR SHARE OF r", connection, transaction))
        {
            hold.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = round.Id });
            Assert.Equal(round.Gn, (long)(await hold.ExecuteScalarAsync(Ct))!);
        }

        await WaitUntilBettingEndsAsync(db, round.Id);
        var closing = world.Store.CloseWithJackpotAsync(lease, round.Id, JackpotClose.Nothing, Ct);
        await Task.Delay(TimeSpan.FromMilliseconds(500), Ct);
        Assert.False(closing.IsCompleted);
        var asked = await JackpotStore.AskWithinAsync(connection, transaction, GameId, round.Id, round.Gn, BowlGate, "owner", "raced", refusal: null, Ct);
        Assert.True(asked.Stands, asked.Refusal);
        await transaction.CommitAsync(Ct);

        // Popping, four alike (a number under the match weight): on 3 Trắng, a's alone.
        var closed = await closing;
        Assert.Equal([3, 3, 3, 3], closed.Cells);
        Assert.Equal((asked.Pop!.Id, JackpotPopStatus.Popped, ThreeWhite, Seed + 50), (closed.Jackpot!.Id, closed.Jackpot.Status, closed.Jackpot.Gate, closed.Jackpot.Amount!.Value));

        var late = await new XocDiaSevenGatesJackpotAsker(db.App).AskAsync(GameId, BowlGate, "owner", null, Ct);
        Assert.Equal(((JackpotPop?)null, "Phòng Phụng không có ván đang nhận cược (giữa hai ván, hoặc game đang đóng) — thử lại trong ván sau."), (late.Pop, late.Refusal));
        Assert.Equal(1L, await db.ScalarAsync<long>("SELECT count(*) FROM game.jackpot_pop"));
    }

    /// <summary>
    /// (h) What the runtime role is refused, each by the database (V803): a pop of 2009 on a gate not its bowl's, or on cells that do not
    /// pop, or with results not the cells; a close whose cells pop without a pop, or that lays cells the pool did not take in (at COMMIT);
    /// cells in another room; cells changed once the round is closed; the gate of an ask changed but as it pops, or of another game's ask;
    /// a pop by the rule of a game other than 100 and 2009. A close without cells that leaves the pool — the jackpot off — passes.
    /// </summary>
    [Fact]
    public async Task The_database_refuses_every_other_way_to_lay_a_pop_or_cells()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await XocDiaWorld.CreateAsync(db, Ct, slotRandom: new Scripted(Other(0), Other(0), Other(0), Other(0)));
        var lease = await world.LeaseAsync(cancellationToken: Ct);

        // A Phoenix round closed with cells that do not pop — 0 0 0 0 on a bowl of two white —: no pop of it by the rule; its cells
        // never change, even as it settles.
        var drawn = await world.BettingAsync(lease, Phoenix, XocDiaWorld.Draw(XocDiaWorld.CoinsWithWhiteCount(2)), Ct);
        await world.ShiftAsync(drawn.Id, TimeSpan.FromSeconds(25), Ct);
        Assert.Equal([0, 0, 0, 0], (await world.Store.CloseWithJackpotAsync(lease, drawn.Id, JackpotClose.Nothing, Ct)).Cells);
        await AssertRefusedAsync(db, "GAM02", RulePop(drawn, DoublePair, "{0,0,0,0}"));
        await AssertRefusedAsync(db, "GAM02", $"UPDATE game.xocdia_round SET status = 3, settled_at = clock_timestamp(), slot1 = 2 WHERE id = {drawn.Id}");
        Assert.True(await world.Store.SettleAsync(lease, drawn.Id, Ct));
        await world.ShiftAsync(drawn.Id, TimeSpan.FromSeconds(60), Ct);

        // The next Phoenix round, past its betting, closed by hand as the runtime role: cells popping, the pop on a gate not the bowl's,
        // or with results not its cells; cells popping and no pop (at COMMIT); cells the pool did not take in (at COMMIT). Each rolled
        // back, the round still open; then the same hand close with the pop as the close lays it goes through.
        var open = await world.BettingAsync(lease, Phoenix, XocDiaWorld.Draw(XocDiaWorld.CoinsWithWhiteCount(2)), Ct);
        await world.ShiftAsync(open.Id, TimeSpan.FromSeconds(25), Ct);
        var lay = $"UPDATE game.xocdia_round SET status = 2, closed_at = clock_timestamp(), slot1 = {{0}}, slot2 = {{1}}, slot3 = {{2}}, slot4 = {{3}} WHERE id = {open.Id}";
        var takeIn = $"UPDATE game.jackpot_pool SET last_round_id = {open.Id}, updated_at = clock_timestamp() WHERE game_id = {GameId}";
        await AssertRefusedAsync(db, "GAM02", Cells(lay, 2, 2, 2, 0), takeIn, RulePop(open, FourRed, "{2,2,2,0}"));
        await AssertRefusedAsync(db, "GAM02", Cells(lay, 2, 2, 2, 0), takeIn, RulePop(open, DoublePair, "{2,2,2,2}"));
        await AssertRefusedAsync(db, "GAM02", Cells(lay, 2, 2, 2, 0), takeIn);
        await AssertRefusedAsync(db, "GAM02", Cells(lay, 0, 0, 0, 0));
        Assert.Equal(XocDiaRoundStatus.Open, (await world.Store.ReadRoundAsync(open.Id, Ct))!.Status);
        await ExecuteAsAppAsync(db, Cells(lay, 2, 2, 2, 0), takeIn, RulePop(open, DoublePair, "{2,2,2,0}"));
        Assert.True((await world.Store.ReadRoundAsync(open.Id, Ct))!.PoppedJackpot);
        Assert.True(await world.Store.SettleAsync(lease, open.Id, Ct));
        await world.ShiftAsync(open.Id, TimeSpan.FromSeconds(60), Ct);

        // Without cells and leaving the pool, the close of a jackpot switched off goes through.
        var off = await world.BettingAsync(lease, Phoenix, XocDiaWorld.Draw(XocDiaWorld.CoinsWithWhiteCount(2)), Ct);
        await world.ShiftAsync(off.Id, TimeSpan.FromSeconds(25), Ct);
        Assert.True(await world.Store.CloseAsync(lease, off.Id, Ct));
        Assert.True(await world.Store.SettleAsync(lease, off.Id, Ct));
        await world.ShiftAsync(off.Id, TimeSpan.FromSeconds(60), Ct);

        // Cells in another room.
        var table = await world.BettingAsync(lease, XocDiaWorld.Table1K, XocDiaWorld.Draw(XocDiaWorld.CoinsWithWhiteCount(2)), Ct);
        await world.ShiftAsync(table.Id, TimeSpan.FromSeconds(25), Ct);
        var refused = await Assert.ThrowsAsync<PostgresException>(() => ExecuteAsAppAsync(
            db, Cells(lay.Replace($"id = {open.Id}", $"id = {table.Id}", StringComparison.Ordinal), 0, 0, 0, 0)));
        Assert.Equal(("23514", "ck_xocdia_round_slot"), (refused.SqlState, refused.ConstraintName));

        // An ask's gate: 2009's while it is asked; another game's (Tứ Linh 14's, written by its owner).
        var phoenix = await world.BettingAsync(lease, Phoenix, XocDiaWorld.Draw(XocDiaWorld.CoinsWithWhiteCount(2)), Ct);
        var asked = await new XocDiaSevenGatesJackpotAsker(db.App).AskAsync(GameId, BowlGate, "owner", null, Ct);
        Assert.Equal(phoenix.Id, asked.Pop!.RoundId);
        await AssertRefusedAsync(db, "GAM02", $"UPDATE game.jackpot_pop SET gate = {DoublePair} WHERE id = {asked.Pop.Id}");
        var tuLinh = await db.ScalarAsync<long>(
            "INSERT INTO game.jackpot_pop (game_id, round_id, gn, gate, asked_at, asked_by, status) VALUES (14, 1, 1, 0, now(), 'admin:owner', 1) RETURNING id");
        await AssertRefusedAsync(db, "GAM02", $"UPDATE game.jackpot_pop SET gate = 1 WHERE id = {tuLinh}");

        // A pop by the rule of Bầu Cua 2012: V774's CHECK, widened to 2009 alone.
        var other = await Assert.ThrowsAsync<PostgresException>(() => ExecuteAsAppAsync(
            db,
            """
            INSERT INTO game.jackpot_pop (game_id, round_id, gn, gate, asked_at, asked_by, note, status, decided_at, amount, results, origin)
            VALUES (2012, 1, 1, 0, clock_timestamp(), 'rule', NULL, 2, clock_timestamp(), 1, '{0}', 2)
            """));
        Assert.Equal(("23514", "ck_jackpot_pop_rule_game"), (other.SqlState, other.ConstraintName));
    }

    /// <summary>
    /// (j) The reconciliation reads the pop and the cells back: a popped round and one that did not pop are clean; a real player's share
    /// taken out is reported on the pop; cells made to show the bowl three times without a pop, and a pop's results not its cells, on
    /// their rounds.
    /// </summary>
    [Fact]
    public async Task The_reconciliation_reports_a_pop_without_its_wallets_and_cells_that_do_not_show_their_pop()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await XocDiaWorld.CreateAsync(db, Ct, slotRandom: new Scripted(ThreeAlike, 3, 0, Other(0), Other(0), Other(0), Other(0)));
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var a = await world.Players.PlayerAsync(100_000, Ct);
        var b = await world.Players.PlayerAsync(100_000, Ct);
        var popped = await world.BettingAsync(lease, Phoenix, XocDiaWorld.Draw(XocDiaWorld.CoinsWithWhiteCount(4)), Ct);
        await world.BetAsync(popped.Id, Ct, XocDiaWorld.Request(a, (FourWhite, 10_000)), XocDiaWorld.Request(b, (FourWhite, 5_000)));
        await AskAsync(db);
        await world.ShiftAsync(popped.Id, TimeSpan.FromSeconds(25), Ct);
        var pop = (await world.Store.CloseWithJackpotAsync(lease, popped.Id, Shown(5_000, (FourWhite, Anna, "anna", 5_000)), Ct)).Jackpot!;
        Assert.Equal(JackpotPopStatus.Popped, pop.Status);
        Assert.True(await world.Store.SettleAsync(lease, popped.Id, Ct));
        await world.ShiftAsync(popped.Id, TimeSpan.FromSeconds(60), Ct);
        var plain = await world.BettingAsync(lease, Phoenix, XocDiaWorld.Draw(XocDiaWorld.CoinsWithWhiteCount(1)), Ct);
        await world.BetAsync(plain.Id, Ct, XocDiaWorld.Request(a, (ThreeRed, 1_000)));
        await world.ShiftAsync(plain.Id, TimeSpan.FromSeconds(25), Ct);
        Assert.Equal([0, 0, 0, 0], (await world.Store.CloseWithJackpotAsync(lease, plain.Id, JackpotClose.Nothing, Ct)).Cells);
        Assert.True(await world.Store.SettleAsync(lease, plain.Id, Ct));
        await AssertReconcilesCleanAsync(db);

        await CorruptAsync(db, $"DELETE FROM game.jackpot_share WHERE pop_id = {pop.Id} AND player_id = {b.Id}");
        var report = await ReconcileAsync(db);
        Assert.Contains(report.Violations, v => v.Check == ReconciliationCheck.XocDiaPopSharedEveryWalletOnItsGate && v.Subject == pop.Id);
        Assert.DoesNotContain(report.Violations, v => v.Check == ReconciliationCheck.XocDiaSlotShowsItsPop);

        await CorruptAsync(db, $"UPDATE game.xocdia_round SET slot2 = 1, slot3 = 1, slot4 = 1 WHERE id = {plain.Id}");
        await CorruptAsync(db, $"UPDATE game.jackpot_pop SET results = '{{4,4,4,4}}' WHERE id = {pop.Id}");
        report = await ReconcileAsync(db);
        Assert.Equal(
            [popped.Id, plain.Id],
            report.Violations.Where(v => v.Check == ReconciliationCheck.XocDiaSlotShowsItsPop).Select(v => v.Subject!.Value).Order());
        Assert.True(ReconciliationChecks.IsOperational(ReconciliationCheck.XocDiaSlotShowsItsPop));
        Assert.False(ReconciliationChecks.IsOperational(ReconciliationCheck.XocDiaPopSharedEveryWalletOnItsGate));
    }

    /// <summary>An operator asks the open Phoenix round to pop, as the admin's button does.</summary>
    private static async Task AskAsync(TestDatabase db)
    {
        var asked = await new XocDiaSevenGatesJackpotAsker(db.App).AskAsync(GameId, BowlGate, "owner", null, Ct);
        Assert.True(asked.Stands, asked.Refusal);
    }

    /// <summary>A cell's number for the <paramref name="index"/>-th figure other than the bowl's.</summary>
    private static int Other(int index) => XocDiaSevenGatesSlot.MatchWeight + (index * XocDiaSevenGatesSlot.OtherWeight);

    private static JackpotClose Shown(long virtualStake, params (int Gate, long Id, string Name, long Amount)[] stakes) =>
        new(virtualStake, stakes.GroupBy(stake => stake.Gate).ToDictionary(gate => gate.Key, gate => (IReadOnlyList<JackpotStake>)[.. gate.Select(stake => new JackpotStake(stake.Id, stake.Name, stake.Amount))]));

    /// <summary>The close's pop by the game's rule (JackpotStore's INSERT), of <paramref name="round"/> on <paramref name="gate"/>.</summary>
    private static string RulePop(XocDiaRoundRecord round, int gate, string results) =>
        $"""
        INSERT INTO game.jackpot_pop (game_id, round_id, gn, gate, asked_at, asked_by, note, status, decided_at, amount, results, origin)
        VALUES ({GameId}, {round.Id}, {round.Gn}, {gate}, clock_timestamp(), 'rule', NULL, 2, clock_timestamp(), {Seed}, '{results}', 2)
        """;

    private static string Cells(string lay, int first, int second, int third, int fourth) => string.Format(System.Globalization.CultureInfo.InvariantCulture, lay, first, second, third, fourth);

    private static Task<long> PopTransfersAsync(TestDatabase db) =>
        db.ScalarAsync<long>($"SELECT count(*) FROM ledger.transaction WHERE reference_kind = {LedgerReferenceKind.JackpotPop} AND kind = {(short)TransactionKind.Transfer}");

    /// <summary>Waits on the database's clock until the round's betting has ended (its closes_at passed), five seconds at most.</summary>
    private static async Task WaitUntilBettingEndsAsync(TestDatabase db, long roundId)
    {
        for (var tries = 0; tries < 50; tries++)
        {
            if (await db.ScalarAsync<bool>($"SELECT closes_at <= clock_timestamp() FROM game.xocdia_round WHERE id = {roundId}"))
            {
                return;
            }

            await Task.Delay(TimeSpan.FromMilliseconds(100), Ct);
        }

        throw new InvalidOperationException($"Round {roundId}'s betting did not end.");
    }

    private static Task<ReconciliationReport> ReconcileAsync(TestDatabase db) =>
        new LedgerReconciler(
                db.App,
                new OutboxMonitor(db.App),
                Options.Create(new ReconciliationOptions { OutboxLagThreshold = TimeSpan.FromHours(1) }),
                new RecordingLogger<LedgerReconciler>())
            .RunAsync(Ct);

    private static async Task AssertReconcilesCleanAsync(TestDatabase db)
    {
        var report = await ReconcileAsync(db);
        Assert.True(report.IsClean, string.Join("; ", report.Violations.Select(v => $"{v.Check} {v.Subject}: {v.Detail}")));
    }

    private static async Task ExecuteAsOwnerAsync(TestDatabase db, string sql)
    {
        await using var command = db.Admin.CreateCommand(sql);
        await command.ExecuteNonQueryAsync(Ct);
    }

    /// <summary>The statements in one transaction of the runtime role, committed.</summary>
    private static async Task ExecuteAsAppAsync(TestDatabase db, params string[] statements)
    {
        await using var connection = await db.App.OpenConnectionAsync(Ct);
        await using var transaction = await connection.BeginTransactionAsync(Ct);
        foreach (var sql in statements)
        {
            await using var command = new NpgsqlCommand(sql, connection, transaction);
            await command.ExecuteNonQueryAsync(Ct);
        }

        await transaction.CommitAsync(Ct);
    }

    /// <summary>The statements as one transaction of the runtime role are refused with <paramref name="sqlState"/>, by a statement or at COMMIT.</summary>
    private static async Task AssertRefusedAsync(TestDatabase db, string sqlState, params string[] statements)
    {
        var refused = await Assert.ThrowsAsync<PostgresException>(() => ExecuteAsAppAsync(db, statements));
        Assert.Equal(sqlState, refused.SqlState);
    }

    /// <summary>Rewrites rows as the database owner, triggers off — the only way such a state can arise.</summary>
    private static async Task CorruptAsync(TestDatabase db, string sql)
    {
        await using var connection = await db.Admin.OpenConnectionAsync(Ct);
        await using var transaction = await connection.BeginTransactionAsync(Ct);
        await using (var replica = new NpgsqlCommand("SET LOCAL session_replication_role = replica", connection, transaction))
        {
            await replica.ExecuteNonQueryAsync(Ct);
        }

        await using (var command = new NpgsqlCommand(sql, connection, transaction))
        {
            Assert.Equal(1, await command.ExecuteNonQueryAsync(Ct));
        }

        await transaction.CommitAsync(Ct);
    }

    /// <summary>The slot's random numbers, scripted: each in range of its draw, none left over at the end.</summary>
    private sealed class Scripted(params int[] numbers) : IRandomSource
    {
        private readonly Queue<int> _numbers = new(numbers);

        public int Left => _numbers.Count;

        public int NextBelow(int exclusiveMax)
        {
            var number = _numbers.Count > 0 ? _numbers.Dequeue() : throw new InvalidOperationException("The slot drew more numbers than scripted.");
            Assert.InRange(number, 0, exclusiveMax - 1);
            return number;
        }
    }
}
