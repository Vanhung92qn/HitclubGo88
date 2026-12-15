using Platform.Core.Ledger;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Tables;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.TaiXiu;

namespace Platform.Ledger.Tests.Tables;

/// <summary>
/// V607 (Xì Tố UncappedThreeStreets, the gen-B portals' Xì Tố under the canonical id 2007: docs/cong/SO-LUAT-NHOM-A.md §16.1, step X2) on
/// a database that already holds Xì Tố's tables, as production does: a template the fixture clones holds none, so a migration that only
/// passes there proves nothing (CLAUDE.md §4). V607 only inserts two rows — nothing to backfill —, so what it must not touch is put in
/// front of it: Sunwin's Xì Tố (7) opened by its operator, with tables, sittings and their buy-ins, and rounds of the table stack in every
/// state — playing, settled, voided —; all of it is there, unchanged, after. 2007 comes in closed with its row of game.card_game under
/// money model 2 and nothing else, refuses a buy-in while closed, and once opened takes one and deals a round of the table stack.
/// </summary>
public sealed class XiToUncappedThreeStreetsMigrationTests(PostgresFixture fixture)
{
    /// <summary>The newest migration before V607 on main when it was written: V604, Liêng ThreeBettingRounds under 2005.</summary>
    private const string BeforeV607 = "20261215105000_LiengThreeBettingRounds";

    /// <summary>V607 itself, the end of the test, so that a later migration does not change what it reads.</summary>
    private const string V607 = "20261215108000_XiToUncappedThreeStreets";

    private const int Sunwin = 7;

    private const int UncappedThreeStreets = 2007;

    /// <summary>Xì Tố's buy-in bounds at the tests' stake: 10 and 100 stakes (mMBI, MMBI).</summary>
    private const long Least = 10 * CardTableWorld.Stake;

    private const long Most = 100 * CardTableWorld.Stake;

    /// <summary>
    /// Every row V607 must leave as it was, one text per row, in a fixed order: the switches and card games but 2007's, the tables, their
    /// seats and buy-ins, the rounds and their seats, and every ledger account's balance (the table stacks among them).
    /// </summary>
    private const string Rows =
        """
        SELECT string_agg(line, E'\n' ORDER BY line) FROM (
            SELECT 'switch ' || (s.game_id, s.open, s.changed_by, s.changed_at)::text AS line FROM game.game_switch AS s WHERE s.game_id <> 2007
            UNION ALL SELECT 'card_game ' || g::text FROM game.card_game AS g WHERE g.game_id <> 2007
            UNION ALL SELECT 'table ' || t::text FROM game.card_table AS t
            UNION ALL SELECT 'seat ' || s::text FROM game.card_seat AS s
            UNION ALL SELECT 'buy_in ' || b::text FROM game.card_buy_in AS b
            UNION ALL SELECT 'round ' || r::text FROM game.card_round AS r
            UNION ALL SELECT 'round_seat ' || s::text FROM game.card_round_seat AS s
            UNION ALL SELECT 'account ' || (a.id, a.balance)::text FROM ledger.account AS a) AS all_rows
        """;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Sunwins_xito_tables_and_rounds_written_before_it_stay_and_2007_comes_in_closed_beside_them()
    {
        string? before = null;
        await fixture.MigrateThroughWithStoresAsync(
            BeforeV607,
            async db =>
            {
                // Sunwin's Xì Tố opened by the operator; three tables of two sittings, each bought in; a round playing, one settled, one
                // voided; an open table nobody sits at.
                var world = await CardTableWorld.CreateAsync(db, open: false);
                Assert.NotNull(await new GameSwitchStore(db.App).SetAsync(Sunwin, true, "the operator", null, Ct));
                var rounds = new List<long>();
                for (var pair = 0; pair < 3; pair++)
                {
                    var (first, second) = (await world.PlayerAsync(), await world.PlayerAsync());
                    var table = await world.TableAsync(seats: 5, game: Sunwin);
                    var rows = new[] { await world.SitAsync(table, 0, first), await world.SitAsync(table, 1, second) };
                    await BuyAsync(world, Sunwin, table, rows[0], 0, first, 50_000);
                    await BuyAsync(world, Sunwin, table, rows[1], 1, second, 30_000);
                    var round = await world.RoundIdAsync();
                    Assert.IsType<MoneyOutcome<HeldRound, HoldRefusal>.Applied>(await world.Store.HoldAsync(DealOf(world, Sunwin, round, table, first, second), Ct));
                    rounds.Add(round);
                }

                Assert.IsType<MoneyOutcome<SettledRound, SettleRefusal>.Applied>(await world.Store.SettleAsync(world.SettlementOf(rounds[1], 10_000, 10_000, -10_000), Ct));
                Assert.IsType<MoneyOutcome<VoidedRound, VoidRefusal>.Applied>(await world.Store.VoidAsync(rounds[2], VoidReason.Stop, CardTableWorld.Refunded, Ct));
                await world.TableAsync(seats: 5, game: Sunwin);

                // It sees what it should: four tables of game 7, six buy-ins, three rounds of the table stack (1 playing, 2 settled, 3
                // voided), 7's switch open, no 2007 anywhere.
                Assert.Equal(
                    "4,6,1=1 2=1 3=1,3,true,0,0",
                    await db.ScalarAsync<string>(
                        """
                        SELECT (SELECT count(*) FROM game.card_table WHERE game_id = 7) || ','
                               || (SELECT count(*) FROM game.card_buy_in) || ','
                               || (SELECT string_agg(status || '=' || n, ' ' ORDER BY status)
                                     FROM (SELECT status, count(*) AS n FROM game.card_round GROUP BY status) AS per_status) || ','
                               || (SELECT count(*) FROM game.card_round WHERE game_id = 7 AND money_model = 2) || ','
                               || (SELECT open::text FROM game.game_switch WHERE game_id = 7) || ','
                               || (SELECT count(*) FROM game.game_switch WHERE game_id = 2007) || ','
                               || (SELECT count(*) FROM game.card_game WHERE game_id = 2007)
                        """));
                before = await db.ScalarAsync<string>(Rows);
            },
            async db =>
            {
                Assert.Equal(before, await db.ScalarAsync<string>(Rows));

                // 2007: its switch closed, by the migration; its row of game.card_game under money model 2; no bots, no deal lever.
                var switches = new GameSwitchStore(db.App);
                var uncappedThreeStreets = (await switches.ReadAsync(UncappedThreeStreets, Ct))!;
                Assert.False(uncappedThreeStreets.Open);
                Assert.Equal("migration V607", uncappedThreeStreets.ChangedBy);
                Assert.Equal(
                    "2,0,0,0",
                    await db.ScalarAsync<string>(
                        """
                        SELECT (SELECT string_agg(money_model::text, ',') FROM game.card_game WHERE game_id = 2007) || ','
                               || (SELECT count(*) FROM game.card_bot_settings WHERE game_id = 2007) || ','
                               || (SELECT count(*) FROM game.card_deal_bias WHERE game_id = 2007) || ','
                               || (SELECT count(*) FROM game.lease WHERE game_id = 2007)
                        """));

                // A table of it opens (no CHECK of the card tables lists games); closed, a buy-in at it is refused; opened, a sitting buys
                // its chips and a round of the table stack is dealt from them.
                var world = await CardTableWorld.CreateAsync(db, open: false);
                var table = await world.TableAsync(seats: 5, game: UncappedThreeStreets);
                var (first, second) = (await world.PlayerAsync(), await world.PlayerAsync());
                var rows = new[] { await world.SitAsync(table, 0, first), await world.SitAsync(table, 1, second) };
                var refused = await world.Store.BuyInAsync(BuyInOf(world, UncappedThreeStreets, table, rows[0], 0, first, 0, 50_000), Ct);
                Assert.Equal(BuyInRefusal.GameClosed, Assert.IsType<MoneyOutcome<BoughtIn, BuyInRefusal>.Refused>(refused).Why);

                Assert.NotNull(await switches.SetAsync(UncappedThreeStreets, true, "the operator", null, Ct));
                await BuyAsync(world, UncappedThreeStreets, table, rows[0], 0, first, 50_000, number: 1);
                await BuyAsync(world, UncappedThreeStreets, table, rows[1], 1, second, 30_000);
                var round = await world.RoundIdAsync();
                Assert.IsType<MoneyOutcome<HeldRound, HoldRefusal>.Applied>(await world.Store.HoldAsync(DealOf(world, UncappedThreeStreets, round, table, first, second), Ct));
                Assert.Equal(
                    $"{UncappedThreeStreets},2,1",
                    await db.ScalarAsync<string>($"SELECT game_id || ',' || money_model || ',' || status FROM game.card_round WHERE id = {round}"));
                Assert.Equal((CardTableWorld.Funds - 50_000, 50_000L), (await world.MainAsync(first), await world.StackAsync(first)));
            },
            end: V607);
    }

    private static BuyInRequest BuyInOf(CardTableWorld world, int game, long table, long row, int seat, TestPlayer player, int number, long amount) =>
        new(world.Host, table, game, row, seat, player.Id, number, amount, Least, Most);

    private static async Task BuyAsync(CardTableWorld world, int game, long table, long row, int seat, TestPlayer player, long amount, int number = 0) =>
        Assert.IsType<MoneyOutcome<BoughtIn, BuyInRefusal>.Applied>(await world.Store.BuyInAsync(BuyInOf(world, game, table, row, seat, player, number, amount), Ct));

    // A round of the table stack for the players at places 0 and 1: the ante is the stake, out of the chips each brought.
    private static HoldRequest DealOf(CardTableWorld world, int game, long round, long table, TestPlayer first, TestPlayer second) =>
        new(world.Host, round, table, game, CardTableWorld.Stake, Hold: CardTableWorld.Stake, CardTableWorld.Rate, RulesVersion: 1, "{}",
            [new HeldSeat(0, first.Id, first.LoginId), new HeldSeat(1, second.Id, second.LoginId)], CardMoneyModel.TableStack);
}
