using System.Globalization;
using Games.TaiXiu;
using Microsoft.Extensions.Configuration;
using Platform.Infrastructure.Games.TaiXiu;
using Platform.Ledger.Tests.Correctness;
using Platform.Ledger.Tests.Infrastructure;
using Games.TaiXiu.Classic;

namespace Platform.Ledger.Tests.TaiXiu;

/// <summary>
/// Sunwin's Tai Xiu money, pinned to the coin before the gen-B portals' virtual jackpot comes (docs/cong/go88/THIET-KE-SOCKET-MINI.md
/// §4 step 4b, the lead's G.2 of 2026-12-14): one round of fixed bets and fixed dice, closed and settled — and one frozen and voided —
/// through the store as Sunwin builds it (sign-up closed, no Jackpot:Games:100 key), on real PostgreSQL. Every row the close writes,
/// every entry of the round's ledger transaction (by account kind and owner) and its idempotency key are asserted, and the jackpot
/// pool row of 100 (V576) is untouched. The jackpot's step must leave this file green word for word: a Sunwin round is closed and
/// paid exactly as it was.
/// </summary>
public sealed class TaiXiuSunwinSettlementTests(PostgresFixture fixture)
{
    // Sunwin's rake: TaiXiuOptions.DefaultRakeBasisPoints (200, TaiXiuOptions.cs:26); deploy/compose.yml sets no other.
    private static readonly RoundParameters Sunwin = new(TimeSpan.FromSeconds(50), TimeSpan.FromSeconds(15), 200, 1_000);

    // As deploy/compose.yml configures Sunwin's hosts: sign-up closed, and no switch for a jackpot of 100.
    private static readonly IConfiguration SunwinSettings = new ConfigurationBuilder()
        .AddInMemoryCollection(new Dictionary<string, string?> { ["Identity:RegistrationOpen"] = "false" })
        .Build();

    private static readonly Dice Thirteen = new(2, 5, 6);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_sunwin_round_closes_and_settles_to_exactly_these_rows_and_entries_and_leaves_the_jackpot_row_alone()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = new TaiXiuWorld(db);
        var store = new TaiXiuRoundStore(db.App, db.Ledger, TimeProvider.System, TaiXiuClassicGame.GameId, SunwinSettings);
        var pool = await JackpotRowAsync(db);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        await world.MakePaidAsync(Ct);
        var round = await store.OpenAsync(lease, Sunwin, Ct) ?? throw new InvalidOperationException("The round did not open.");
        var a = await world.PlayerAsync(1_000_000, Ct);
        var b = await world.PlayerAsync(1_000_000, Ct);
        var c = await world.PlayerAsync(1_000_000, Ct);
        // In this order: Tai 30,000 then Tai 20,000 against Xiu 40,000 — balancing refunds the 10,000 over from the LAST Tai bet (b's).
        await store.PostBetBatchAsync(TaiXiuWorld.Batch(round.Id, TaiXiuWorld.Bet(a, Side.Tai, 30_000)), Ct);
        await store.PostBetBatchAsync(TaiXiuWorld.Batch(round.Id, TaiXiuWorld.Bet(b, Side.Tai, 20_000)), Ct);
        await store.PostBetBatchAsync(TaiXiuWorld.Batch(round.Id, TaiXiuWorld.Bet(c, Side.Xiu, 40_000)), Ct);
        await world.MakeDueAsync(round.Id, Ct);
        var transactionsBeforeClose = await db.ScalarAsync<long>("SELECT count(*) FROM ledger.transaction");
        var entriesBeforeClose = await db.ScalarAsync<long>("SELECT count(*) FROM ledger.entry");

        Assert.True(await store.CloseAsync(lease, round.Id, Thirteen, Ct));

        // What the close writes, every row: the bets' refunds, the positions, the round with its dice; and no money.
        Assert.Equal(
            $"{a.Id}:0,{b.Id}:10000,{c.Id}:0",
            await db.ScalarAsync<string>($"SELECT string_agg(player_id || ':' || refund, ',' ORDER BY id) FROM game.bet WHERE round_id = {round.Id}"));
        Assert.Equal(
            $"{a.Id}:0:59400:600,{b.Id}:10000:19800:200,{c.Id}:0:0:0",
            await db.ScalarAsync<string>(
                $"SELECT string_agg(player_id || ':' || refund || ':' || payout || ':' || rake, ',' ORDER BY player_id) FROM game.round_player WHERE round_id = {round.Id}"));
        Assert.Equal(
            "2:2:5:6:40000",
            await db.ScalarAsync<string>($"SELECT status || ':' || die1 || ':' || die2 || ':' || die3 || ':' || matched FROM game.round WHERE id = {round.Id}"));
        Assert.Equal(transactionsBeforeClose, await db.ScalarAsync<long>("SELECT count(*) FROM ledger.transaction"));
        Assert.Equal(entriesBeforeClose, await db.ScalarAsync<long>("SELECT count(*) FROM ledger.entry"));

        Assert.True(await store.SettleAsync(lease, round.Id, TimeSpan.Zero, Ct));

        // The settlement: one transaction under its key, kind Settle (21), referring to the round (GameRound 2), and exactly these
        // entries — a's 30,000 matched pays 60,000 less 600 rake; b's 10,000 matched pays 20,000 less 200, with its 10,000 refund;
        // c lost (a zero net is no entry); the escrow gives back every stake; the house rake takes 800.
        var key = string.Create(CultureInfo.InvariantCulture, $"tx:settle:{round.Id}");
        Assert.Equal($"21:2:{round.Id}", await TransactionAsync(db, key));
        Assert.Equal(
            Entries((1, a.Id, 59_400), (1, b.Id, 29_800), (20, round.Id, -90_000), (30, null, 800)),
            await EntriesAsync(db, key));
        Assert.Equal(RoundStatus.Settled, (await store.ReadRoundAsync(round.Id, Ct))!.Status);

        // Asked again: the round is settled, nothing more is written.
        var transactionsSettled = await db.ScalarAsync<long>("SELECT count(*) FROM ledger.transaction");
        Assert.True(await store.SettleAsync(lease, round.Id, TimeSpan.Zero, Ct));
        Assert.Equal(transactionsSettled, await db.ScalarAsync<long>("SELECT count(*) FROM ledger.transaction"));

        Assert.Equal(1_000_000 - 30_000 + 59_400, await world.BalanceAsync(a.Main, Ct));
        Assert.Equal(1_000_000 - 20_000 + 29_800, await world.BalanceAsync(b.Main, Ct));
        Assert.Equal(1_000_000 - 40_000, await world.BalanceAsync(c.Main, Ct));
        Assert.Equal(0, await world.EscrowAsync(round.Id, Ct));
        // 3 coin issues, 3 bets, 1 settlement.
        await LedgerProbe.AssertReconciledAsync(db, expectedTransactions: 7, Ct);

        // No jackpot on Sunwin: its pool row is as it was, and nothing was asked or shared under 100.
        Assert.Equal(pool, await JackpotRowAsync(db));
        Assert.Equal(0, await db.ScalarAsync<long>("SELECT count(*) FROM game.jackpot_pop WHERE game_id = 100"));
    }

    [Fact]
    public async Task A_sunwin_round_frozen_and_voided_refunds_exactly_every_stake_and_leaves_the_jackpot_row_alone()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = new TaiXiuWorld(db);
        var store = new TaiXiuRoundStore(db.App, db.Ledger, TimeProvider.System, TaiXiuClassicGame.GameId, SunwinSettings);
        var pool = await JackpotRowAsync(db);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        await world.MakePaidAsync(Ct);
        var round = await store.OpenAsync(lease, Sunwin, Ct) ?? throw new InvalidOperationException("The round did not open.");
        var a = await world.PlayerAsync(1_000_000, Ct);
        var b = await world.PlayerAsync(1_000_000, Ct);
        var c = await world.PlayerAsync(1_000_000, Ct);
        await store.PostBetBatchAsync(TaiXiuWorld.Batch(round.Id, TaiXiuWorld.Bet(a, Side.Tai, 30_000)), Ct);
        await store.PostBetBatchAsync(TaiXiuWorld.Batch(round.Id, TaiXiuWorld.Bet(b, Side.Tai, 20_000)), Ct);
        await store.PostBetBatchAsync(TaiXiuWorld.Batch(round.Id, TaiXiuWorld.Bet(c, Side.Xiu, 40_000)), Ct);

        // Not yet due: the game stops with nobody to hand the round to, so it is frozen (1 -> 5) and refunded (5 -> 4).
        Assert.True(await store.FreezeForVoidAsync(lease, round.Id, Ct));
        Assert.True(await store.VoidAsync(lease, round.Id, Ct));

        // One transaction under its key, kind VoidRefund (22), referring to the round: every stake back, no rake.
        var key = string.Create(CultureInfo.InvariantCulture, $"tx:void:{round.Id}");
        Assert.Equal($"22:2:{round.Id}", await TransactionAsync(db, key));
        Assert.Equal(
            Entries((1, a.Id, 30_000), (1, b.Id, 20_000), (1, c.Id, 40_000), (20, round.Id, -90_000)),
            await EntriesAsync(db, key));
        Assert.Equal(
            "4:::",
            await db.ScalarAsync<string>($"SELECT status || ':' || coalesce(die1::text, '') || ':' || coalesce(die2::text, '') || ':' || coalesce(die3::text, '') FROM game.round WHERE id = {round.Id}"));
        Assert.Equal(0, await db.ScalarAsync<long>($"SELECT count(*) FROM ledger.transaction WHERE idempotency_key = 'tx:settle:{round.Id}'"));

        Assert.Equal(1_000_000L, await world.BalanceAsync(a.Main, Ct));
        Assert.Equal(1_000_000L, await world.BalanceAsync(b.Main, Ct));
        Assert.Equal(1_000_000L, await world.BalanceAsync(c.Main, Ct));
        Assert.Equal(0, await world.EscrowAsync(round.Id, Ct));
        // 3 coin issues, 3 bets, 1 refund.
        await LedgerProbe.AssertReconciledAsync(db, expectedTransactions: 7, Ct);

        Assert.Equal(pool, await JackpotRowAsync(db));
        Assert.Equal(0, await db.ScalarAsync<long>("SELECT count(*) FROM game.jackpot_pop WHERE game_id = 100"));
    }

    // The pool row of 100 as V576 (or a later migration) left it, every column: compared before and after, never to fixed numbers.
    private static Task<string> JackpotRowAsync(TestDatabase db) =>
        db.ScalarAsync<string>(
            """
            SELECT amount || ':' || seed || ':' || contribution_bps || ':' || coalesce(cap::text, '-') || ':' || last_round_id || ':' || updated_at
              FROM game.jackpot_pool WHERE game_id = 100
            """);

    // The one transaction of a key: its kind, reference kind and reference id (several rows would join with ';' and fail the match).
    private static Task<string> TransactionAsync(TestDatabase db, string key) =>
        db.ScalarAsync<string>(
            $"SELECT string_agg(kind || ':' || reference_kind || ':' || reference_id, ';') FROM ledger.transaction WHERE idempotency_key = '{key}'");

    // Every entry of a key's transaction as account kind : owner : amount, in one order.
    private static Task<string> EntriesAsync(TestDatabase db, string key) =>
        db.ScalarAsync<string>(
            $"""
            SELECT string_agg(a.kind || ':' || coalesce(a.owner_id::text, '-') || ':' || e.amount, ',' ORDER BY a.kind, a.owner_id, e.amount)
              FROM ledger.entry AS e
              JOIN ledger.account AS a ON a.id = e.account_id
              JOIN ledger.transaction AS t ON t.id = e.transaction_id
             WHERE t.idempotency_key = '{key}'
            """);

    private static string Entries(params (int Kind, long? Owner, long Amount)[] entries) =>
        string.Join(
            ',',
            entries
                .OrderBy(entry => entry.Kind)
                .ThenBy(entry => entry.Owner)
                .ThenBy(entry => entry.Amount)
                .Select(entry => string.Create(CultureInfo.InvariantCulture, $"{entry.Kind}:{(entry.Owner is { } owner ? owner.ToString(CultureInfo.InvariantCulture) : "-")}:{entry.Amount}")));
}
