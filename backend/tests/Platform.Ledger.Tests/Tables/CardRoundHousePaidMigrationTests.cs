using Microsoft.Extensions.Options;
using Npgsql;
using Platform.Infrastructure.Outbox;
using Platform.Infrastructure.Reconciliation;
using Platform.Infrastructure.Tables;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.Outbox;
using Platform.Ledger.Tests.TaiXiu;

namespace Platform.Ledger.Tests.Tables;

/// <summary>
/// V761 and V762 (the house's leg of a card round: docs/cong/go88/HOP-DONG-CAO-RUA.md §18; the lead's condition 2, §18.8) on a database
/// that already holds card rounds in every state of both money models, as production does: a template the fixture clones holds none,
/// so a migration that only passes there proves nothing (CLAUDE.md §4). V761 adds two columns with a constant default and a check NOT
/// VALID — it rewrites neither table and changes no row; V762 validates the check over those rows, and stops on a row that breaks it.
/// </summary>
public sealed class CardRoundHousePaidMigrationTests(PostgresFixture fixture)
{
    /// <summary>The newest migration before V761 when it was written (V760, Catte's).</summary>
    private const string BeforeV761 = "20261222100000_CatteTable";

    private const string V761 = "20261222110000_CardRoundHousePaid";

    private const string V762 = "20261222120000_CardRoundHousePaidValidate";

    /// <summary>A game of the table stack, the tests' own (as <see cref="CardTableStackWorld"/>'s).</summary>
    private const int Stack = CardTableStackWorld.Game;

    /// <summary>
    /// Every row V761 must leave as it was, one text per row, without the two columns it adds: the card games, the rounds and their
    /// seats, every ledger account's balance.
    /// </summary>
    private const string Rows =
        """
        SELECT string_agg(line, E'\n' ORDER BY line) FROM (
            SELECT 'card_game ' || (to_jsonb(g) - 'house_bonus_stakes')::text AS line FROM game.card_game AS g
            UNION ALL SELECT 'round ' || (to_jsonb(r) - 'house_paid')::text FROM game.card_round AS r
            UNION ALL SELECT 'round_seat ' || s::text FROM game.card_round_seat AS s
            UNION ALL SELECT 'account ' || (a.id, a.balance)::text FROM ledger.account AS a) AS all_rows
        """;

    /// <summary>The files of the two tables V761 alters: a rewrite gives a table a new one.</summary>
    private const string Files =
        """
        SELECT string_agg(c.relname || '=' || pg_relation_filenode(c.oid), ',' ORDER BY c.relname)
          FROM pg_class AS c JOIN pg_namespace AS n ON n.oid = c.relnamespace
         WHERE n.nspname = 'game' AND c.relname IN ('card_game', 'card_round')
        """;

    private const string Validated = "SELECT convalidated::text FROM pg_constraint WHERE conname = 'ck_card_round_house_paid'";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Rounds_of_every_state_of_both_money_models_stay_v761_rewrites_no_table_and_v762_validates_them()
    {
        string? rows = null;
        string? files = null;
        long quarantined = 0;
        ReconciliationReport? report = null;
        await fixture.MigrateThroughWithStoresAsync(
            BeforeV761,
            async db =>
            {
                var world = await SeededAsync(db);
                var players = new List<TestPlayer>();
                for (var i = 0; i < 10; i++)
                {
                    players.Add(await world.PlayerAsync());
                }

                // The hold model: a round playing, one settled, one voided, one quarantined.
                await world.HeldAsync(players[0], players[1]);
                var (_, settled) = await world.HeldAsync(players[2], players[3]);
                Assert.IsType<MoneyOutcome<SettledRound, SettleRefusal>.Applied>(await world.Store.SettleAsync(world.SettlementOf(settled, 7_000, -7_000, 7_000), Ct));
                var (_, voided) = await world.HeldAsync(players[4], players[5]);
                Assert.IsType<MoneyOutcome<VoidedRound, VoidRefusal>.Applied>(await world.Store.VoidAsync(voided, VoidReason.Stop, CardTableWorld.Refunded, Ct));
                (_, quarantined) = await world.HeldAsync(players[6], players[7]);
                Assert.IsType<StoreAnswer<CardRoundStatus>.Done>(await world.Store.QuarantineAsync(quarantined, CardTableWorld.UnderReview, Ct));

                // The table stack: a round settled, then one playing at the same table.
                var (table, first) = await StackRoundAsync(world, players[8], players[9]);
                Assert.IsType<MoneyOutcome<SettledRound, SettleRefusal>.Applied>(await world.Store.SettleAsync(
                    new SettleRequest(world.Host, first, [new SeatSettlement(0, 1_000, 0, 3, 0), new SeatSettlement(1, -1_000, 0, 3, 1)], 0, 0, 1, new byte[] { 9 }),
                    Ct));
                await DealAsync(world, table, players[8], players[9]);

                // It sees what it should: by money model, one round of each state.
                Assert.Equal(
                    "1:1=1 1:2=1 1:3=1 1:4=1 2:1=1 2:2=1",
                    await db.ScalarAsync<string>(
                        """
                        SELECT string_agg(money_model || ':' || status || '=' || n, ' ' ORDER BY money_model, status)
                          FROM (SELECT money_model, status, count(*) AS n FROM game.card_round GROUP BY money_model, status) AS per_state
                        """));
                rows = await db.ScalarAsync<string>(Rows);
                files = await db.ScalarAsync<string>(Files);
            },
            async db =>
            {
                // V761: no row changed, no table rewritten; every round paid nothing, every game lets the house pay nothing; the
                // check is there, enforced from now on, the rows before it not yet validated.
                Assert.Equal(rows, await db.ScalarAsync<string>(Rows));
                Assert.Equal(files, await db.ScalarAsync<string>(Files));
                Assert.Equal("0,6", await db.ScalarAsync<string>("SELECT count(*) FILTER (WHERE house_paid <> 0) || ',' || count(*) FROM game.card_round"));
                Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM game.card_game WHERE house_bonus_stakes <> 0"));
                Assert.Equal("false", await db.ScalarAsync<string>(Validated));
            },
            end: V761,
            atLatest: async db =>
            {
                // V762 validated the check over those rows; the reconciliation of the end of the stream finds them clean but for the
                // round under review, which waits for an operator as it did before.
                Assert.Equal("true", await db.ScalarAsync<string>(Validated));
                report = await ReconcileAsync(db);
            });

        Assert.NotNull(report);
        Assert.True(report.AccountsExamined > 0, "the reconciliation saw no ledger account");
        Assert.Equal(
            $"NoQuarantinedCardRound {quarantined}",
            string.Join("; ", report.Violations.Select(v => $"{v.Check} {v.Subject}")));
    }

    /// <summary>
    /// V762 is a validation, not a formality: a row that breaks the check — written behind it, by the owner who dropped it and added
    /// it again NOT VALID — stops it, and the check stays unvalidated.
    /// </summary>
    [Theory]
    [InlineData("a voided round")]
    [InlineData("a settled round of the table stack")]
    public async Task V762_stops_on_a_round_paid_by_the_house_that_the_check_does_not_let_be(string what)
    {
        var refused = await Record.ExceptionAsync(() => fixture.MigrateThroughWithStoresAsync(
            V761,
            async db =>
            {
                var world = await SeededAsync(db);
                var (ann, bob) = (await world.PlayerAsync(), await world.PlayerAsync());
                long round;
                if (what == "a voided round")
                {
                    (_, round) = await world.HeldAsync(ann, bob);
                    Assert.IsType<MoneyOutcome<VoidedRound, VoidRefusal>.Applied>(await world.Store.VoidAsync(round, VoidReason.Stop, CardTableWorld.Refunded, Ct));
                }
                else
                {
                    (_, round) = await StackRoundAsync(world, ann, bob);
                    Assert.IsType<MoneyOutcome<SettledRound, SettleRefusal>.Applied>(await world.Store.SettleAsync(
                        new SettleRequest(world.Host, round, [new SeatSettlement(0, 0, 0, 1, 0), new SeatSettlement(1, 0, 0, 1, 0)], 0, 0, 1, new byte[] { 9 }),
                        Ct));
                }

                await world.AsOwnerAsync(
                    $"""
                    ALTER TABLE game.card_round DROP CONSTRAINT ck_card_round_house_paid;
                    UPDATE game.card_round SET house_paid = 1000 WHERE id = {round};
                    ALTER TABLE game.card_round
                        ADD CONSTRAINT ck_card_round_house_paid
                            CHECK (house_paid >= 0 AND (house_paid = 0 OR (status = 2 AND money_model = 1))) NOT VALID;
                    """);
                Assert.Equal(1L, await db.ScalarAsync<long>("SELECT count(*) FROM game.card_round WHERE house_paid <> 0"));
            },
            _ => throw new InvalidOperationException("V762 went through"),
            V762));

        var postgres = Assert.IsType<PostgresException>(refused);
        Assert.Equal(PostgresErrorCodes.CheckViolation, postgres.SqlState);
        Assert.Contains("ck_card_round_house_paid", postgres.MessageText, StringComparison.Ordinal);
    }

    /// <summary>
    /// A world on a schema stopped before the newest migration: game 1 opened by <see cref="SwitchToggle"/> alone (its comment says
    /// why), and the tests' game of the table stack written as its own migration would.
    /// </summary>
    private static async Task<CardTableWorld> SeededAsync(TestDatabase db)
    {
        var world = await CardTableWorld.CreateAsync(db, open: false);
        await SwitchToggle.SetAsync(db, CardTableWorld.Game, open: true, "the operator", null, Ct);
        await world.AsOwnerAsync(
            $"""
            INSERT INTO game.game_switch (game_id, open, changed_at, changed_by) VALUES ({Stack}, true, now(), 'the tests');
            INSERT INTO game.card_game (game_id, money_model) VALUES ({Stack}, {(short)CardMoneyModel.TableStack});
            """);
        return world;
    }

    /// <summary>A table of the stack game with these two seated, each bought in for 30,000, and a round of theirs dealt.</summary>
    private static async Task<(long Table, long Round)> StackRoundAsync(CardTableWorld world, TestPlayer first, TestPlayer second)
    {
        var table = await world.TableAsync(seats: 2, stake: CardTableStackWorld.Stake, game: Stack);
        TestPlayer[] players = [first, second];
        for (var seat = 0; seat < players.Length; seat++)
        {
            var row = await world.SitAsync(table, seat, players[seat]);
            Assert.IsType<MoneyOutcome<BoughtIn, BuyInRefusal>.Applied>(await world.Store.BuyInAsync(
                new BuyInRequest(world.Host, table, Stack, row, seat, players[seat].Id, 0, 30_000, CardTableStackWorld.Least, CardTableStackWorld.Most),
                Ct));
        }

        return (table, await DealAsync(world, table, first, second));
    }

    private static async Task<long> DealAsync(CardTableWorld world, long table, params TestPlayer[] players)
    {
        var round = await world.RoundIdAsync();
        var deal = new HoldRequest(
            world.Host, round, table, Stack, CardTableStackWorld.Stake, Hold: CardTableStackWorld.Stake, CardTableWorld.Rate, RulesVersion: 1, """{"opening":false}""",
            [.. players.Select((player, seat) => new HeldSeat(seat, player.Id, player.LoginId))], CardMoneyModel.TableStack);
        Assert.IsType<MoneyOutcome<HeldRound, HoldRefusal>.Applied>(await world.Store.HoldAsync(deal, Ct));
        return round;
    }

    private static Task<ReconciliationReport> ReconcileAsync(TestDatabase db) =>
        new LedgerReconciler(
                db.App,
                new OutboxMonitor(db.App),
                Options.Create(new ReconciliationOptions { OutboxLagThreshold = TimeSpan.FromHours(1) }),
                new RecordingLogger<LedgerReconciler>())
            .RunAsync(Ct);
}
