using System.Globalization;
using Games.TaiXiu;
using Npgsql;
using Platform.Infrastructure.Games.TaiXiu;
using Platform.Infrastructure.Persistence;
using Platform.Ledger.Tests.Correctness;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.TaiXiu;

/// <summary>
/// V603 (Tài Xỉu MD5 step M5, the portal lead's plan approval 2026-12-15): a round's commitment row is written by its bet batches while
/// the round is open, and by no role after — closed, settled, voided or voiding — (V009's statement guard, GAM03), and what the round
/// committed to — its round, game, session, dice, key, md5 and caps — never changes, for the owner either (a row guard, GAM04). On real
/// PostgreSQL: on a database holding rounds of every status before V603, through the store, by the owner, and against a close in flight.
/// </summary>
public sealed class TaiXiuMd5BookLockTests(PostgresFixture fixture)
{
    private const string BeforeV603 = "20261215093000_BanCaMiniBossValidate";

    private const string V603 = "20261215094000_TaiXiuMd5BookLock";

    private const string RoundNotOpen = "GAM03";

    private const string CommitmentKept = "GAM04";

    private const string Triggers = "trg_taixiu_md5_round_assert_change,trg_taixiu_md5_round_assert_update_open";

    /// <summary>Each change of what a round committed to, as an assignment of the UPDATE that tries it.</summary>
    private static readonly string[] CommitmentChanges =
    [
        "round_id = round_id + 1000000",
        "game_id = 100",
        "sid = sid + 1",
        "die1 = die1 % 6 + 1",
        "die2 = die2 % 6 + 1",
        "die3 = die3 % 6 + 1",
        "key = reverse(key)",
        "md5 = md5('another string')",
        "bet_cap = bet_cap - 1",
        "round_cap = round_cap + 1",
    ];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>
    /// On a database as a portal holds it before V603 (CLAUDE.md §4: a migration tried on an empty template proves nothing): a settled
    /// round, a voided one and the game's one running round (game.round's uq_round_live, V006: one of open, closed or voiding a game at a
    /// time — so each status of it is a case), each with a bet and its book. Before V603 the runtime may write the book of the settled
    /// round. After it every row is as it was, the table has its two triggers, and the runtime may write the book of the open round
    /// alone — a bet batch included —; the owner may change no commitment; and V603 run a second time (a migration that gave way is
    /// run again) changes nothing.
    /// </summary>
    [Theory]
    [InlineData(RoundStatus.Open)]
    [InlineData(RoundStatus.Closed)]
    [InlineData(RoundStatus.Voiding)]
    public async Task On_a_database_with_rounds_of_every_status_V603_lets_the_book_be_written_only_while_its_round_is_open(RoundStatus running)
    {
        TaiXiuLease? lease = null;
        TestPlayer? player = null;
        var rounds = new Dictionary<RoundStatus, long>();
        string? rowsBefore = null;
        await fixture.MigrateThroughWithStoresAsync(
            BeforeV603,
            async db =>
            {
                var world = new TaiXiuMd5World(db);
                lease = await world.StartAsync(fund: 10_000_000, Ct);
                player = await world.Family.PlayerAsync(1_000_000, Ct);

                rounds[RoundStatus.Settled] = await BetAsync(world, lease, player);
                await world.CloseAsync(lease, rounds[RoundStatus.Settled], Ct);
                Assert.True(await world.Store.SettleAsync(lease, rounds[RoundStatus.Settled], Ct));

                rounds[RoundStatus.Voided] = await BetAsync(world, lease, player);
                Assert.True(await world.Store.FreezeForVoidAsync(lease, rounds[RoundStatus.Voided], Ct));
                Assert.True(await world.Store.VoidAsync(lease, rounds[RoundStatus.Voided], Ct));

                rounds[running] = await BetAsync(world, lease, player);
                if (running == RoundStatus.Closed)
                {
                    await world.CloseAsync(lease, rounds[running], Ct);
                }
                else if (running == RoundStatus.Voiding)
                {
                    Assert.True(await world.Store.FreezeForVoidAsync(lease, rounds[running], Ct));
                }

                foreach (var (status, round) in rounds)
                {
                    Assert.Equal(status, (await world.Store.ReadRoundAsync(round, Ct))!.Status);
                }

                Assert.Equal(string.Empty, await TriggersAsync(db));
                // What V603 closes: the runtime writes the book of a round that has ended.
                Assert.Equal(1, await AppUpdateAsync(db, "reserve = reserve", rounds[RoundStatus.Settled]));
                rowsBefore = await RowsAsync(db);
                Assert.Equal(3, rowsBefore.Split('\n').Length);
            },
            async db =>
            {
                Assert.Equal(rowsBefore, await RowsAsync(db));
                Assert.Equal(Triggers, await TriggersAsync(db));

                await AssertGuardedAsync(db, rounds);

                // V603 again, as a migration that gave way is run again: the same two triggers, the same guards, every row as it was.
                await using (var again = db.Admin.CreateCommand(EmbeddedSql.Read("V603_taixiu_md5_book_lock.sql")))
                {
                    await again.ExecuteNonQueryAsync(Ct);
                }

                Assert.Equal(Triggers, await TriggersAsync(db));
                await AssertGuardedAsync(db, rounds);
                Assert.Equal(rowsBefore, await RowsAsync(db));

                if (running == RoundStatus.Open)
                {
                    // The store's own write of the book, the one V603 leaves: a bet batch on the open round.
                    var world = new TaiXiuMd5World(db);
                    var open = rounds[RoundStatus.Open];
                    var book = await world.BookAsync(open, Ct);
                    Assert.Single((await world.Store.PostBetBatchAsync(TaiXiuMd5World.Batch(open, TaiXiuMd5World.Bet(player!, Side.Tai, 20_000)), Ct)).Taken);
                    Assert.NotEqual(book, await world.BookAsync(open, Ct));
                }
            },
            end: V603);
    }

    /// <summary>
    /// Through the store on today's schema: the bet batches of an open round write its book; once the round is closed, settled, frozen to
    /// be refunded or refunded, an update of its book is refused whole — by the runtime role and by the owner — and the book stays as the
    /// last batch left it.
    /// </summary>
    [Fact]
    public async Task The_book_is_written_by_bets_while_its_round_is_open_and_by_no_role_once_it_closed_settled_froze_or_voided()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = new TaiXiuMd5World(db);
        var lease = await world.StartAsync(fund: 10_000_000, Ct);
        var a = await world.Family.PlayerAsync(1_000_000, Ct);
        var b = await world.Family.PlayerAsync(1_000_000, Ct);

        var settled = await BetAsync(world, lease, a);
        Assert.NotEqual((0L, 0L, 0L), await world.BookAsync(settled, Ct));
        Assert.Single((await world.Store.PostBetBatchAsync(TaiXiuMd5World.Batch(settled, TaiXiuMd5World.Bet(b, Side.Xiu, 7_000)), Ct)).Taken);
        Assert.Equal(1, await AppUpdateAsync(db, "reserve = reserve", settled));
        var book = await world.BookAsync(settled, Ct);

        await world.CloseAsync(lease, settled, Ct);
        await AssertRefusedAsync(db.App, "reserve = reserve", settled, RoundStatus.Closed);
        await AssertRefusedAsync(db.Admin, "reserve = 0", settled, RoundStatus.Closed);
        Assert.True(await world.Store.SettleAsync(lease, settled, Ct));
        await AssertRefusedAsync(db.App, "return_tai = return_tai + 1", settled, RoundStatus.Settled);
        await AssertRefusedAsync(db.Admin, "return_xiu = 0, reserve = 0", settled, RoundStatus.Settled);
        Assert.Equal(book, await world.BookAsync(settled, Ct));

        var voided = await BetAsync(world, lease, a);
        var voidedBook = await world.BookAsync(voided, Ct);
        Assert.True(await world.Store.FreezeForVoidAsync(lease, voided, Ct));
        await AssertRefusedAsync(db.App, "reserve = reserve + 1", voided, RoundStatus.Voiding);
        await AssertRefusedAsync(db.Admin, "reserve = 0", voided, RoundStatus.Voiding);
        Assert.True(await world.Store.VoidAsync(lease, voided, Ct));
        await AssertRefusedAsync(db.App, "reserve = reserve", voided, RoundStatus.Voided);
        await AssertRefusedAsync(db.Admin, "return_tai = 0", voided, RoundStatus.Voided);
        Assert.Equal(voidedBook, await world.BookAsync(voided, Ct));
        Assert.True((await world.ReconcileAsync(Ct)).IsClean);
    }

    /// <summary>
    /// What a round committed to before its bets — its round, game, session, dice, key, md5 and caps — never changes: not by the owner,
    /// whom column grants do not bind, whether the round is open or settled (the runtime role has no UPDATE on those columns at all).
    /// </summary>
    [Fact]
    public async Task What_a_round_committed_to_never_changes_not_even_by_the_owner()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = new TaiXiuMd5World(db);
        var lease = await world.StartAsync(fund: 10_000_000, Ct);
        var a = await world.Family.PlayerAsync(1_000_000, Ct);
        var settled = await BetAsync(world, lease, a);
        await world.CloseAsync(lease, settled, Ct);
        Assert.True(await world.Store.SettleAsync(lease, settled, Ct));
        var open = await BetAsync(world, lease, a);
        var rows = await RowsAsync(db);

        var refused = 0;
        foreach (var round in new[] { open, settled })
        {
            foreach (var change in CommitmentChanges)
            {
                var error = await Assert.ThrowsAsync<PostgresException>(() => UpdateAsync(db.Admin, change, round));
                Assert.True(error.SqlState == CommitmentKept, $"{change} on round {round}: {error.SqlState} {error.MessageText}");
                Assert.Equal(
                    $"commitment of round {round} keeps its round, game, session, dice, key, md5 and caps: only its book changes",
                    error.MessageText);
                refused++;
            }
        }

        Assert.Equal(2 * CommitmentChanges.Length, refused);
        Assert.Equal(rows, await RowsAsync(db));
    }

    /// <summary>
    /// The statement guard reads the round FOR SHARE, the lock a bet batch takes on it: an update of the book in flight holds the round,
    /// so a close that comes after it waits for its COMMIT (seen in pg_stat_activity: the close is blocked by the updating session) and
    /// then closes; an update after the close is refused. A bet batch commits inside the store, so the update in flight is the runtime
    /// role's own UPDATE of the book in a transaction the test holds — what the trigger sees of a batch.
    /// </summary>
    [Fact]
    public async Task An_update_of_the_book_in_flight_holds_its_round_so_the_close_waits_for_it_then_an_update_is_refused()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = new TaiXiuMd5World(db);
        var lease = await world.StartAsync(fund: 10_000_000, Ct);
        var a = await world.Family.PlayerAsync(1_000_000, Ct);
        var round = await BetAsync(world, lease, a);
        await world.Family.MakeDueAsync(round, Ct);

        await using (var holder = await db.App.OpenConnectionAsync(Ct))
        await using (var transaction = await holder.BeginTransactionAsync(Ct))
        {
            await using (var update = new NpgsqlCommand(Update("reserve = reserve", round), holder, transaction))
            {
                Assert.Equal(1, await update.ExecuteNonQueryAsync(Ct));
            }

            var close = world.Store.CloseAsync(lease, round, new Dice(1, 1, 1), Ct);
            var blocked = await Backends.WaitForBlockedAsync(db.Admin, holder.ProcessID, atLeast: 1, Ct);
            Assert.True(blocked == 1, $"The close did not wait for the update in flight (completed: {close.IsCompleted}).");
            Assert.False(close.IsCompleted);

            await transaction.CommitAsync(Ct);
            Assert.True(await close);
        }

        Assert.Equal(RoundStatus.Closed, (await world.Store.ReadRoundAsync(round, Ct))!.Status);
        await AssertRefusedAsync(db.App, "reserve = reserve", round, RoundStatus.Closed);
    }

    /// <summary>A round opened now with one bet on Tài: its book written by the batch.</summary>
    private static async Task<long> BetAsync(TaiXiuMd5World world, TaiXiuLease lease, TestPlayer player)
    {
        var round = await world.OpenAsync(lease, Ct);
        Assert.Single((await world.Store.PostBetBatchAsync(TaiXiuMd5World.Batch(round.Id, TaiXiuMd5World.Bet(player, Side.Tai, 10_000)), Ct)).Taken);
        return round.Id;
    }

    /// <summary>Each round of <paramref name="rounds"/> as V603 holds it: the runtime writes the open one's book alone; no commitment changes.</summary>
    private static async Task AssertGuardedAsync(TestDatabase db, Dictionary<RoundStatus, long> rounds)
    {
        foreach (var (status, round) in rounds)
        {
            if (status == RoundStatus.Open)
            {
                Assert.Equal(1, await AppUpdateAsync(db, "reserve = reserve", round));
            }
            else
            {
                await AssertRefusedAsync(db.App, "reserve = reserve", round, status);
                await AssertRefusedAsync(db.Admin, "reserve = reserve", round, status);
            }

            var kept = await Assert.ThrowsAsync<PostgresException>(() => UpdateAsync(db.Admin, "die1 = die1 % 6 + 1", round));
            Assert.Equal(CommitmentKept, kept.SqlState);
        }
    }

    private static async Task AssertRefusedAsync(NpgsqlDataSource role, string set, long round, RoundStatus status)
    {
        var error = await Assert.ThrowsAsync<PostgresException>(() => UpdateAsync(role, set, round));
        Assert.True(error.SqlState == RoundNotOpen, $"{set} on round {round} ({status}): {error.SqlState} {error.MessageText}");
        Assert.Equal(
            string.Create(CultureInfo.InvariantCulture, $"round {round} is no longer open (status {(short)status}): game.taixiu_md5_round takes no update for it"),
            error.MessageText);
    }

    private static Task<int> AppUpdateAsync(TestDatabase db, string set, long round) => UpdateAsync(db.App, set, round);

    private static async Task<int> UpdateAsync(NpgsqlDataSource role, string set, long round)
    {
        await using var update = role.CreateCommand(Update(set, round));
        return await update.ExecuteNonQueryAsync(Ct);
    }

    private static string Update(string set, long round) =>
        string.Create(CultureInfo.InvariantCulture, $"UPDATE game.taixiu_md5_round SET {set} WHERE round_id = {round}");

    /// <summary>Every commitment row, whole, one JSON a line in the order of its round.</summary>
    private static Task<string> RowsAsync(TestDatabase db) =>
        db.ScalarAsync<string>("SELECT coalesce(string_agg(to_jsonb(c)::text, E'\\n' ORDER BY c.round_id), '') FROM game.taixiu_md5_round AS c");

    /// <summary>The table's own triggers (not the foreign keys' internal ones), by name.</summary>
    private static Task<string> TriggersAsync(TestDatabase db) =>
        db.ScalarAsync<string>(
            "SELECT coalesce(string_agg(t.tgname, ',' ORDER BY t.tgname), '') FROM pg_trigger AS t WHERE t.tgrelid = 'game.taixiu_md5_round'::regclass AND NOT t.tgisinternal");
}
