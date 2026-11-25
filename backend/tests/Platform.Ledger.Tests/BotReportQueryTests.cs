using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using NpgsqlTypes;
using Platform.Core.Ledger;
using Platform.Infrastructure.Ledger.Compaction;
using Platform.Infrastructure.Reporting;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests;

/// <summary>
/// The bot P&amp;L report (P7a.4): a read-only roll-up of the bots (kind = 2). It must count only bots (never humans), tell
/// coins issued to them from coins they still hold, and leave the books summing to zero. Seeded through the real ledger so
/// the numbers are the ones production would show.
/// </summary>
public sealed class BotReportQueryTests(PostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task It_counts_only_bots_and_splits_issued_from_held()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await SeedPlayerAsync(db, id: 1001, kind: 1, grant: 100_000_000); // a human — must be excluded everywhere
        await SeedPlayerAsync(db, id: 1002, kind: 2, grant: 100_000_000); // a bot
        await SeedPlayerAsync(db, id: 1003, kind: 2, grant: 100_000_000); // a bot

        // A bot loses 40M into the house (a transfer out): what it was issued stays, what it holds drops.
        var botMain = await db.Ledger.EnsureAccountAsync(AccountKind.PlayerMain, 1002, Ct);
        var house = await db.Ledger.EnsureAccountAsync(AccountKind.HouseCapital, null, Ct);
        await db.Ledger.PostAsync(
            LedgerCommand.Create(
                IdempotencyKey.From("test:bot-loss:2"),
                TransactionKind.Transfer,
                [new Posting(botMain, -40_000_000), new Posting(house, 40_000_000)]),
            Ct);

        var report = await BotReportQuery.RunAsync(db.App, top: 5, Ct);

        Assert.Equal(2, report.BotsTotal);              // the human is not counted
        Assert.Equal(200_000_000, report.IssuedToBots); // 2 bots x 100M, NOT the human's 100M
        Assert.Equal(160_000_000, report.HeldByBots);   // 200M - 40M lost
        Assert.Equal(40_000_000, report.NetBotLoss);    // issued - held
        Assert.Equal(0, report.Turnover);               // no bets placed
        Assert.True(report.BooksBalanced);              // the whole ledger still sums to zero
        Assert.Equal(2, report.TopByTurnover.Count);    // both bots, not the human
        Assert.All(report.TopByTurnover, row => Assert.Equal(0, row.Turnover));
    }

    /// <summary>
    /// A bot's turnover at a card table is the table's stake of each round it played — not its hold, which is what the
    /// round may cost at most and comes back whole (report.player_day: `staked` is the hold for card games, the wager is
    /// `table_stake`). One settled round at a 1,000 table holding 100,000 a seat: 1,000.
    /// </summary>
    [Fact]
    public async Task A_bots_turnover_at_a_card_table_is_the_tables_stake_not_its_hold()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var cards = await Tables.CardTableWorld.CreateAsync(db);
        var bot = await cards.PlayerAsync();
        var human = await cards.PlayerAsync();
        var (_, round) = await cards.HeldAsync(bot, human);
        Assert.IsType<Platform.Infrastructure.Tables.MoneyOutcome<Platform.Infrastructure.Tables.SettledRound, Platform.Infrastructure.Tables.SettleRefusal>.Applied>(
            await cards.Store.SettleAsync(cards.SettlementOf(round, 7_000, 7_000, -7_000), Ct));
        await cards.AsOwnerAsync($"UPDATE identity.player SET kind = 2 WHERE id = {bot.Id}");

        var report = await BotReportQuery.RunAsync(db.App, top: 5, Ct);

        Assert.Equal(1, report.BotsTotal);
        Assert.Equal(Tables.CardTableWorld.Stake, report.Turnover);
        Assert.Equal(Tables.CardTableWorld.Stake, Assert.Single(report.TopByTurnover).Turnover);
    }

    /// <summary>
    /// At a table of the TABLE STACK too (V505): the table's stake of each round settled — whether the round's day is not rolled
    /// up yet, rolled up by the release before V505 without its table-stack rounds, or supplemented. One settled round and one
    /// voided at a 1,000 table: 1,000 each time.
    /// </summary>
    [Fact]
    public async Task A_bots_turnover_at_a_table_of_the_table_stack_is_the_tables_stake_whatever_the_statistics_hold()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await Compaction.TableStackDays.PlayAsync(db, holdModelToo: false);
        await world.AsOwnerAsync($"UPDATE identity.player SET kind = 2 WHERE id = {world.Ann.Id}");
        await world.AgeAsync(TimeSpan.FromDays(20));

        Assert.Equal(Tables.CardTableStackWorld.Stake, (await BotReportQuery.RunAsync(db.App, top: 5, Ct)).Turnover);
        await world.RollUpBeforeV505Async();
        Assert.Equal(Tables.CardTableStackWorld.Stake, (await BotReportQuery.RunAsync(db.App, top: 5, Ct)).Turnover);
        await StatisticsSupplement.RunAsync(db.App, "the tests", NullLogger.Instance, Ct);
        Assert.Equal(1L, await db.ScalarAsync<long>($"SELECT count(*) FROM report.player_day WHERE player_id = {world.Ann.Id}"));
        Assert.Equal(Tables.CardTableStackWorld.Stake, (await BotReportQuery.RunAsync(db.App, top: 5, Ct)).Turnover);
    }

    [Fact]
    public async Task With_no_bots_everything_is_zero_and_the_books_balance()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await SeedPlayerAsync(db, id: 1001, kind: 1, grant: 50_000_000); // a human only

        var report = await BotReportQuery.RunAsync(db.App, top: 5, Ct);

        Assert.Equal(0, report.BotsTotal);
        Assert.Equal(0, report.IssuedToBots);
        Assert.Equal(0, report.HeldByBots);
        Assert.Empty(report.TopByTurnover);
        Assert.True(report.BooksBalanced);

        var crowd = await BotReportQuery.CrowdAsync(db.App, Ct);
        Assert.Equal(0, crowd.Identities);
        Assert.Empty(crowd.Pools);
        Assert.Equal(0, crowd.NetPoolLoss);
    }

    /// <summary>
    /// The crowd (P7c, kind = 3) is reported apart from the bots: no pool or identity is counted as a bot, the identities are
    /// counted (a name, no money), and each pool's issued, held and net loss are read from the ledger.
    /// </summary>
    [Fact]
    public async Task The_crowd_is_reported_apart_from_the_bots()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await SeedPlayerAsync(db, id: 1001, kind: 1, grant: 100_000_000); // a human
        await SeedPlayerAsync(db, id: 1002, kind: 2, grant: 100_000_000); // a bot
        await SeedPlayerAsync(db, id: 1003, kind: 3, grant: 500_000_000); // the Tài pool
        await SeedPlayerAsync(db, id: 1004, kind: 3, grant: 500_000_000); // the Xỉu pool
        foreach (var identity in new long[] { 1005, 1006, 1007 })
        {
            await InsertPlayerAsync(db, identity, kind: 3); // crowd identities: a name and nothing else
        }

        await using (var pools = db.App.CreateCommand("INSERT INTO game.crowd_pool (game_id, side, player_id) VALUES (100, 1, 1003), (100, 2, 1004)"))
        {
            await pools.ExecuteNonQueryAsync(Ct);
        }

        // The Xỉu pool loses 30M into the house.
        var xiu = await db.Ledger.EnsureAccountAsync(AccountKind.PlayerMain, 1004, Ct);
        var house = await db.Ledger.EnsureAccountAsync(AccountKind.HouseCapital, null, Ct);
        await db.Ledger.PostAsync(
            LedgerCommand.Create(
                IdempotencyKey.From("test:pool-loss:1004"),
                TransactionKind.Transfer,
                [new Posting(xiu, -30_000_000), new Posting(house, 30_000_000)]),
            Ct);

        var bots = await BotReportQuery.RunAsync(db.App, top: 5, Ct);
        var crowd = await BotReportQuery.CrowdAsync(db.App, Ct);

        Assert.Equal(1, bots.BotsTotal);                // the pools and identities are no bots
        Assert.Equal(100_000_000, bots.IssuedToBots);
        Assert.Equal("name1002", Assert.Single(bots.TopByTurnover).Name);
        Assert.Equal(3, crowd.Identities);              // the pools are no identities
        Assert.Equal([(1, 1003L), (2, 1004L)], crowd.Pools.Select(pool => ((int)pool.Side, pool.PlayerId)));
        Assert.Equal(1_000_000_000, crowd.IssuedToPools);
        Assert.Equal(970_000_000, crowd.HeldByPools);
        Assert.Equal(30_000_000, crowd.NetPoolLoss);
        Assert.Equal([0L, 30_000_000L], crowd.Pools.Select(pool => pool.NetLoss));
        Assert.Equal(0, crowd.Turnover);
        Assert.True(bots.BooksBalanced);
    }

    // A player row (identity) plus its two ledger accounts, main funded through a coin issue — the joins the report walks.
    private static async Task SeedPlayerAsync(TestDatabase db, long id, short kind, long grant)
    {
        await InsertPlayerAsync(db, id, kind);
        var main = await db.Ledger.EnsureAccountAsync(AccountKind.PlayerMain, id, Ct);
        await db.Ledger.EnsureAccountAsync(AccountKind.PlayerSafe, id, Ct);
        var issuance = await db.Ledger.EnsureAccountAsync(AccountKind.CoinIssuance, null, Ct);
        await db.Ledger.PostAsync(
            LedgerCommand.Create(
                IdempotencyKey.From($"issue:test:{id}"),
                TransactionKind.CoinIssue,
                [new Posting(issuance, -grant), new Posting(main, grant)],
                new LedgerReference(LedgerReferenceKind.Player, id)),
            Ct);
    }

    // A player row alone, without ledger accounts.
    private static async Task InsertPlayerAsync(TestDatabase db, long id, short kind)
    {
        await using var insert = db.Admin.CreateCommand(
            """
            INSERT INTO identity.player (id, kind, username, display_name, password_hash, invite_code, referral_path)
            VALUES ($1, $2, 'user' || $1, 'name' || $1, repeat('h', 20), $3, text2ltree($1::text))
            """);
        insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = id });
        insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = kind });
        insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = InviteCode(id) });
        await insert.ExecuteNonQueryAsync(Ct);
    }

    // An 8-character invite code from the allowed alphabet, unique per id (the column has a format check).
    private static string InviteCode(long id)
    {
        const string Alphabet = "23456789abcdefghjkmnpqrstuvwxyz";
        var code = new char[8];
        var value = id;
        for (var i = 7; i >= 0; i--)
        {
            code[i] = Alphabet[(int)(value % Alphabet.Length)];
            value /= Alphabet.Length;
        }

        return new string(code);
    }
}
