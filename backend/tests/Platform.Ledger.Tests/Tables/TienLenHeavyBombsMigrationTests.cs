using Platform.Core.Ledger;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Ledger;
using Platform.Infrastructure.Tables;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.TaiXiu;

namespace Platform.Ledger.Tests.Tables;

/// <summary>
/// V583 (Tiến Lên HeavyBombs, Đếm Lá of the gen-B portals, under the canonical id 2001: docs/cong/go88/THIET-KE-BAN-CHOI.md §4, step B4)
/// on a database that already holds card tables, as production does: a template the fixture clones holds none, so a migration that only
/// passes there proves nothing (CLAUDE.md §4). Sunwin's Tiến Lên (1) has an open switch, tables and rounds in every money state before it
/// — playing, settled, voided — and all of it is there, unchanged, after; 2001 comes in closed with its row of game.card_game and nothing
/// else, refuses a round its hold while closed, and once opened holds a round of its own at its own maximum (112 × the stake), money model 1.
/// </summary>
public sealed class TienLenHeavyBombsMigrationTests(PostgresFixture fixture)
{
    /// <summary>The newest migration before V583 on main when it was written (V591, the admin's Bắn Cá by version).</summary>
    private const string BeforeV583 = "20261214061000_BanCaAdminVersions";

    /// <summary>V583 itself, the end of the test: V584 brings 3001 in beside it, which the rows below would see.</summary>
    private const string V583 = "20261215100000_TienLenHeavyBombs";

    private const int HeavyBombs = 2001;

    /// <summary>Đếm Lá's hold: 112 × the stake (TienLenVariants.HoldFor at stake 1000).</summary>
    private const long HeavyBombsHold = 112 * CardTableWorld.Stake;

    /// <summary>
    /// Every row V583 must leave as it was, one text per row, in a fixed order: the switches and card games but 2001's, the tables, their
    /// seats, the rounds and their seats, and every ledger account's balance.
    /// </summary>
    private const string Rows =
        """
        SELECT string_agg(line, E'\n' ORDER BY line) FROM (
            SELECT 'switch ' || (s.game_id, s.open, s.changed_by, s.changed_at)::text AS line FROM game.game_switch AS s WHERE s.game_id <> 2001
            UNION ALL SELECT 'card_game ' || g::text FROM game.card_game AS g WHERE g.game_id <> 2001
            UNION ALL SELECT 'table ' || t::text FROM game.card_table AS t
            UNION ALL SELECT 'seat ' || s::text FROM game.card_seat AS s
            UNION ALL SELECT 'round ' || r::text FROM game.card_round AS r
            UNION ALL SELECT 'round_seat ' || s::text FROM game.card_round_seat AS s
            UNION ALL SELECT 'account ' || (a.id, a.balance)::text FROM ledger.account AS a) AS all_rows
        """;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_tables_and_rounds_written_before_it_stay_and_2001_comes_in_closed_beside_them()
    {
        string? before = null;
        await fixture.MigrateThroughWithStoresAsync(
            BeforeV583,
            async db =>
            {
                // Sunwin's Tiến Lên opened by the operator; a round playing, one settled, one voided; an open table nobody sits at.
                var world = await CardTableWorld.CreateAsync(db, open: false);
                await SwitchToggle.SetAsync(db, CardTableWorld.Game, open: true, "the operator", null, Ct);
                var players = new List<TestPlayer>();
                for (var i = 0; i < 6; i++)
                {
                    players.Add(await world.PlayerAsync());
                }

                await world.HeldAsync(players[0], players[1]);
                var (_, settled) = await world.HeldAsync(players[2], players[3]);
                Assert.IsType<MoneyOutcome<SettledRound, SettleRefusal>.Applied>(await world.Store.SettleAsync(world.SettlementOf(settled, 7_000, -7_000, 7_000), Ct));
                var (_, voided) = await world.HeldAsync(players[4], players[5]);
                Assert.IsType<MoneyOutcome<VoidedRound, VoidRefusal>.Applied>(await world.Store.VoidAsync(voided, VoidReason.Stop, CardTableWorld.Refunded, Ct));
                await world.TableAsync();

                // It sees what it should: four tables of game 1, three rounds (1 playing, 2 settled, 3 voided), no 2001 anywhere.
                Assert.Equal(
                    "4,1=1 2=1 3=1,0",
                    await db.ScalarAsync<string>(
                        """
                        SELECT (SELECT count(*) FROM game.card_table WHERE game_id = 1) || ','
                               || (SELECT string_agg(status || '=' || n, ' ' ORDER BY status)
                                     FROM (SELECT status, count(*) AS n FROM game.card_round GROUP BY status) AS per_status) || ','
                               || (SELECT count(*) FROM game.game_switch WHERE game_id = 2001)
                        """));
                before = await db.ScalarAsync<string>(Rows);
            },
            async db =>
            {
                Assert.Equal(before, await db.ScalarAsync<string>(Rows));

                // 2001: its switch closed, by the migration; its row of game.card_game under money model 1; no bots, no deal lever.
                var switches = new GameSwitchStore(db.App);
                var heavyBombs = (await switches.ReadAsync(HeavyBombs, Ct))!;
                Assert.False(heavyBombs.Open);
                Assert.Equal("migration V583", heavyBombs.ChangedBy);
                Assert.Equal(
                    "1,0,0,0",
                    await db.ScalarAsync<string>(
                        """
                        SELECT (SELECT string_agg(money_model::text, ',') FROM game.card_game WHERE game_id = 2001) || ','
                               || (SELECT count(*) FROM game.card_bot_settings WHERE game_id = 2001) || ','
                               || (SELECT count(*) FROM game.card_deal_bias WHERE game_id = 2001) || ','
                               || (SELECT count(*) FROM game.lease WHERE game_id = 2001)
                        """));

                // A table of it opens (no CHECK of the card tables lists games); closed, a round of it is refused its hold, read inside the
                // hold's transaction; opened, a round of its own is held at its own maximum.
                var world = await CardTableWorld.CreateAsync(db, open: false);
                var table = await world.TableAsync(seats: 4, game: HeavyBombs);
                var first = await world.PlayerAsync();
                var second = await world.PlayerAsync();
                await world.SitAsync(table, 0, first);
                await world.SitAsync(table, 1, second);
                HoldRequest HoldOf(long id) => new(
                    world.Host, id, table, HeavyBombs, CardTableWorld.Stake, HeavyBombsHold, CardTableWorld.Rate, RulesVersion: 1, "{}",
                    [new HeldSeat(0, first.Id, first.LoginId), new HeldSeat(1, second.Id, second.LoginId)], CardMoneyModel.HoldPerRound);
                var refused = await world.Store.HoldAsync(HoldOf(await world.RoundIdAsync()), Ct);
                Assert.IsType<HoldRefusal.GameClosed>(Assert.IsType<MoneyOutcome<HeldRound, HoldRefusal>.Refused>(refused).Why);

                await SwitchToggle.SetAsync(db, HeavyBombs, open: true, "the operator", null, Ct);
                var round = await world.RoundIdAsync();
                Assert.IsType<MoneyOutcome<HeldRound, HoldRefusal>.Applied>(await world.Store.HoldAsync(HoldOf(round), Ct));
                Assert.Equal(
                    $"{HeavyBombs},{HeavyBombsHold},1,1",
                    await db.ScalarAsync<string>(
                        $"SELECT game_id || ',' || hold || ',' || money_model || ',' || status FROM game.card_round WHERE id = {round}"));
                Assert.Equal(CardTableWorld.Funds - HeavyBombsHold, await world.MainAsync(first));
            },
            end: V583);
    }
}
