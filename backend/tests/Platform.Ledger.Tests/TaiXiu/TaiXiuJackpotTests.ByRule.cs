using Games.TaiXiu;
using Games.TaiXiu.Classic;
using Platform.Core.Ledger;
using Platform.Infrastructure.Games.Jackpot;
using Platform.Infrastructure.Games.TaiXiu;
using Platform.Infrastructure.Games.TaiXiu.Classic;
using Platform.Infrastructure.Reconciliation;
using Platform.Ledger.Tests.Correctness;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.TaiXiu;

/// <summary>
/// Tài Xỉu's jackpot and the round's own dice (docs/THIET-KE-HU.md §13.8): from 2026-12-17 to 2026-12-26 a round of 1-1-1 or 6-6-6 with an
/// even number of bets on its side popped it (game.jackpot_pop.origin 2); since then only an operator's ask does (the owner 2026-12-26).
/// Here: such a round pops nothing, whoever laid its dice; and the pops of those days stay held to their rounds by their check.
/// Expected numbers are worked by hand.
/// </summary>
public sealed partial class TaiXiuJackpotTests
{
    private static readonly Dice OneOneOne = new(1, 1, 1);

    /// <summary>
    /// The dice the rule popped on, two bets on their side: no pop, the pool grown as by any round (40,000 matched: 400), the round settled
    /// as with no jackpot, nothing paid by the house, every check clean and no notice.
    /// </summary>
    [Theory]
    [InlineData(1, 1, 1, Side.Xiu)]
    [InlineData(6, 6, 6, Side.Tai)]
    public async Task A_round_of_the_old_rules_dice_pops_nothing(int first, int second, int third, Side side)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var table = await TableAsync(db);
        var round = await table.OpenAsync();
        var a = await table.World.PlayerAsync(1_000_000, Ct);
        await table.BetAsync(round.Id, a, side, 10_000);
        await table.BetAsync(round.Id, await table.BotAsync(1_000_000), side, 10_000);
        await table.BetAsync(round.Id, await table.BotAsync(1_000_000), side == Side.Tai ? Side.Xiu : Side.Tai, 20_000);

        await table.World.MakeDueAsync(round.Id, Ct);
        Assert.True(await table.Store.CloseAsync(table.Lease, round.Id, new Dice(first, second, third), Ct));
        Assert.True(await table.Store.SettleAsync(table.Lease, round.Id, Ct));

        Assert.Equal($"{first}:{second}:{third}", await db.ScalarAsync<string>($"SELECT die1 || ':' || die2 || ':' || die3 FROM game.round WHERE id = {round.Id}"));
        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM game.jackpot_pop"));
        Assert.Equal($"{Pool + 400}:{round.Id}", await db.ScalarAsync<string>($"SELECT amount || ':' || last_round_id FROM game.jackpot_pool WHERE game_id = {GameId}"));
        Assert.Equal(0L, await db.ScalarAsync<long>($"SELECT count(*) FROM ledger.transaction WHERE reference_kind = {LedgerReferenceKind.JackpotPop}"));
        Assert.Equal(1_000_000 - 10_000 + 19_800, await table.World.BalanceAsync(a.Main, Ct));
        var (reconciler, _) = Reconciler(db);
        var report = await reconciler.RunAsync(Ct);
        Assert.True(report.IsClean, string.Join("; ", report.Violations.Select(v => $"{v.Check} {v.Subject}: {v.Detail}")));
        Assert.Empty(report.Notices);
    }

    /// <summary>A set result of 1-1-1 over an ask on Tài, two bets on Xỉu: the ask is cancelled with the plain reason, and nothing pops.</summary>
    [Fact]
    public async Task A_set_result_of_one_one_one_cancels_the_ask_and_pops_nothing()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var table = await TableAsync(db);
        var round = await table.OpenAsync();
        Assert.True((await new TaiXiuClassicJackpotAsker(db.App).AskAsync(GameId, (int)Side.Tai, "the tests", null, Ct)).Stands);
        await table.BetAsync(round.Id, await table.BotAsync(1_000_000), Side.Tai, 10_000);
        await table.BetAsync(round.Id, await table.BotAsync(1_000_000), Side.Xiu, 5_000);
        await table.BetAsync(round.Id, await table.BotAsync(1_000_000), Side.Xiu, 5_000);
        await ExecuteAsync(db, "INSERT INTO game.taixiu_result_override (game_id, die1, die2, die3, created_by) VALUES (100, 1, 1, 1, 'admin:owner')");

        await table.World.MakeDueAsync(round.Id, Ct);
        Assert.True(await table.Store.CloseAsync(table.Lease, round.Id, Thirteen, Ct));

        Assert.Equal("1:1:1", await db.ScalarAsync<string>($"SELECT die1 || ':' || die2 || ':' || die3 FROM game.round WHERE id = {round.Id}"));
        Assert.Equal(
            $"1:3:1:{JackpotStore.Reasons.ForcedAtClose(round.Sid)}",
            await db.ScalarAsync<string>($"SELECT string_agg(gate || ':' || status || ':' || origin || ':' || coalesce(reason, '-'), ',' ORDER BY id) FROM game.jackpot_pop WHERE round_id = {round.Id}"));
        Assert.Equal($"{Pool + 200}:{round.Id}", await db.ScalarAsync<string>($"SELECT amount || ':' || last_round_id FROM game.jackpot_pool WHERE game_id = {GameId}"));
    }

    /// <summary>An ask on Xỉu, two bets there, the driver rolling 1-1-1 itself: ONE pop, the admin's (origin 1).</summary>
    [Fact]
    public async Task An_ask_pops_a_round_already_showing_its_dice_once()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var table = await TableAsync(db);
        var round = await table.OpenAsync();
        Assert.True((await new TaiXiuClassicJackpotAsker(db.App).AskAsync(GameId, (int)Side.Xiu, "the tests", null, Ct)).Stands);
        await table.BetAsync(round.Id, await table.BotAsync(1_000_000), Side.Xiu, 10_000);
        await table.BetAsync(round.Id, await table.BotAsync(1_000_000), Side.Xiu, 10_000);
        await table.BetAsync(round.Id, await table.BotAsync(1_000_000), Side.Tai, 20_000);

        await table.World.MakeDueAsync(round.Id, Ct);
        Assert.True(await table.Store.CloseAsync(table.Lease, round.Id, OneOneOne, Ct));

        Assert.Equal($"2:1:the tests:2000400", await db.ScalarAsync<string>($"SELECT string_agg(status || ':' || origin || ':' || asked_by || ':' || amount, ',') FROM game.jackpot_pop WHERE round_id = {round.Id}"));
        Assert.Equal($"{Seed}:{round.Id}", await db.ScalarAsync<string>($"SELECT amount || ':' || last_round_id FROM game.jackpot_pool WHERE game_id = {GameId}"));
    }

    /// <summary>A pop the rule made on its round's dice and count — two bets on Xỉu, one of a real player paid its share — stays clean.</summary>
    [Fact]
    public async Task An_old_pop_by_the_rule_reconciles_clean()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var table = await TableAsync(db);
        var pop = await OldRulePopAsync(db, table, await table.World.PlayerAsync(1_000_000, Ct));
        Assert.Equal("2:2", await db.ScalarAsync<string>($"SELECT status || ':' || origin FROM game.jackpot_pop WHERE id = {pop.Id}"));
        var (reconciler, _) = Reconciler(db);

        var report = await reconciler.RunAsync(Ct);

        Assert.True(report.IsClean, string.Join("; ", report.Violations.Select(v => $"{v.Check} {v.Subject}: {v.Detail}")));
    }

    /// <summary>
    /// A pop by the rule whose round's result does not pop its side is reported by its check alone: an admin's pop of Xỉu over ONE bet there
    /// (an admin pops whatever the count) passed off as the rule's — the count is odd.
    /// </summary>
    [Fact]
    public async Task A_pop_by_the_rule_on_an_odd_count_is_reported()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var table = await TableAsync(db);
        var round = await table.OpenAsync();
        Assert.True((await new TaiXiuClassicJackpotAsker(db.App).AskAsync(GameId, (int)Side.Xiu, "the tests", null, Ct)).Stands);
        await table.BetAsync(round.Id, await table.BotAsync(1_000_000), Side.Xiu, 10_000);
        await table.BetAsync(round.Id, await table.BotAsync(1_000_000), Side.Tai, 10_000);
        await table.World.MakeDueAsync(round.Id, Ct);
        Assert.True(await table.Store.CloseAsync(table.Lease, round.Id, Nine, Ct));
        Assert.True(await table.Store.SettleAsync(table.Lease, round.Id, Ct));
        var pop = await PassOffAsTheRulesAsync(db, round.Id);
        var (reconciler, log) = Reconciler(db);

        AssertOnly(await reconciler.RunAsync(Ct), log, ReconciliationCheck.TaiXiuRulePopMatchesItsRound, pop);
    }

    /// <summary>
    /// A pop by the rule moved to the other side — the round shows 1-1-1, the pop says Tài (6-6-6) — is reported by its check alone (the bots'
    /// shares are no real player's: the wallets' check has nothing to say).
    /// </summary>
    [Fact]
    public async Task A_pop_by_the_rule_on_a_side_its_dice_do_not_pop_is_reported()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var table = await TableAsync(db);
        var (pop, _) = await OldRulePopAsync(db, table);
        await CorruptAsync(db, $"UPDATE game.jackpot_pop SET gate = 1 WHERE id = {pop}");
        var (reconciler, log) = Reconciler(db);

        AssertOnly(await reconciler.RunAsync(Ct), log, ReconciliationCheck.TaiXiuRulePopMatchesItsRound, pop);
    }

    /// <summary>
    /// A pop by the rule of a game no rule pops — Tài Xỉu's moved to Bát Môn (601, a pool of its own) and to a round with no bet of Tài
    /// Xỉu's, so neither half of the read's filter keeps it but the game's — is reported by its check alone, as a game with no such rule
    /// (the bots' shares still add up to it; Bát Môn's own checks read their own rounds). Since V774 the database refuses such a row
    /// (ck_jackpot_pop_rule_game): the owner drops that CHECK first — the one way it can arise — and the check still tells it.
    /// </summary>
    [Fact]
    public async Task A_pop_by_the_rule_of_a_game_no_rule_pops_is_reported()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var table = await TableAsync(db);
        var (pop, round) = await OldRulePopAsync(db, table);
        Assert.Equal(1L, await db.ScalarAsync<long>("SELECT count(*) FROM game.jackpot_pool WHERE game_id = 601"));
        await ExecuteAsync(db, "ALTER TABLE game.jackpot_pop DROP CONSTRAINT ck_jackpot_pop_rule_game", rows: false);
        await CorruptAsync(db, $"UPDATE game.jackpot_pop SET game_id = 601, round_id = (SELECT max(id) + 1 FROM game.round) WHERE id = {pop}");
        Assert.Equal(0L, await db.ScalarAsync<long>($"SELECT count(*) FROM game.bet WHERE round_id = (SELECT round_id FROM game.jackpot_pop WHERE id = {pop})"));
        var (reconciler, log) = Reconciler(db);

        var report = await reconciler.RunAsync(Ct);

        AssertOnly(report, log, ReconciliationCheck.TaiXiuRulePopMatchesItsRound, pop);
        Assert.EndsWith("(game 601, round " + (round.Id + 1) + ", side 2): no rule pops this game's jackpot", Assert.Single(report.Violations).Detail, StringComparison.Ordinal);
    }

    /// <summary>
    /// A pop by the rule over a bet whose refund is gone — its round settled, the refund wiped — is reported by its check as a round that
    /// cannot be counted (the round's own checks have their say too: only this check's line is asked for).
    /// </summary>
    [Fact]
    public async Task A_pop_by_the_rule_over_a_bet_with_no_refund_is_reported()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var table = await TableAsync(db);
        var (pop, round) = await OldRulePopAsync(db, table);
        var bet = await db.ScalarAsync<long>($"SELECT min(id) FROM game.bet WHERE round_id = {round.Id} AND side = 2");
        await CorruptAsync(db, $"UPDATE game.bet SET refund = NULL WHERE id = {bet}");
        var (reconciler, _) = Reconciler(db);

        var report = await reconciler.RunAsync(Ct);

        var violation = Assert.Single(report.Violations, v => v.Check == ReconciliationCheck.TaiXiuRulePopMatchesItsRound);
        Assert.Equal(pop, violation.Subject);
        Assert.EndsWith($": its round cannot be counted, its bet {bet} has no refund written", violation.Detail, StringComparison.Ordinal);
    }

    /// <summary>
    /// A pop by the rule whose round its session detail cannot show — the crowd chunk of two names on Xỉu now names one nobody is — is
    /// reported by its check alone, as a round that cannot be counted (no other check reads a chunk's names).
    /// </summary>
    [Fact]
    public async Task A_pop_by_the_rule_whose_round_cannot_be_counted_is_reported()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var table = await TableAsync(db);
        var round = await table.OpenAsync();
        Assert.True((await new TaiXiuClassicJackpotAsker(db.App).AskAsync(GameId, (int)Side.Xiu, "the tests", null, Ct)).Stands);
        await table.CrowdAsync(round.Id, Side.Xiu, (801, 10_000), (802, 10_000));
        await table.BetAsync(round.Id, await table.BotAsync(1_000_000), Side.Tai, 20_000);
        await table.World.MakeDueAsync(round.Id, Ct);
        Assert.True(await table.Store.CloseAsync(table.Lease, round.Id, OneOneOne, Ct));
        Assert.True(await table.Store.SettleAsync(table.Lease, round.Id, Ct));
        var pop = await PassOffAsTheRulesAsync(db, round.Id);
        await CorruptAsync(db, $"UPDATE game.crowd_chunk SET identity_ids[1] = -1 WHERE round_id = {round.Id}");
        var (reconciler, log) = Reconciler(db);

        var report = await reconciler.RunAsync(Ct);

        AssertOnly(report, log, ReconciliationCheck.TaiXiuRulePopMatchesItsRound, pop);
        Assert.Contains(": its round cannot be counted as its session detail shows it: ", Assert.Single(report.Violations).Detail, StringComparison.Ordinal);
    }

    /// <summary>
    /// A pop as the rule made it until 2026-12-26: 1-1-1 with two bets on Xỉu (a bot's, and <paramref name="player"/>'s or a second bot's),
    /// settled — popped here by an ask, the one way left, then written as the rule's.
    /// </summary>
    private static async Task<(long Id, RoundRecord Round)> OldRulePopAsync(TestDatabase db, Table table, TestPlayer? player = null)
    {
        var round = await table.OpenAsync();
        Assert.True((await new TaiXiuClassicJackpotAsker(db.App).AskAsync(GameId, (int)Side.Xiu, "the tests", null, Ct)).Stands);
        await table.BetAsync(round.Id, await table.BotAsync(1_000_000), Side.Xiu, 10_000);
        await table.BetAsync(round.Id, player ?? await table.BotAsync(1_000_000), Side.Xiu, 10_000);
        await table.BetAsync(round.Id, await table.BotAsync(1_000_000), Side.Tai, 20_000);
        await table.World.MakeDueAsync(round.Id, Ct);
        Assert.True(await table.Store.CloseAsync(table.Lease, round.Id, Nine, Ct));
        Assert.True(await table.Store.SettleAsync(table.Lease, round.Id, Ct));
        return (await PassOffAsTheRulesAsync(db, round.Id), round);
    }

    private static async Task<long> PassOffAsTheRulesAsync(TestDatabase db, long roundId)
    {
        var pop = await db.ScalarAsync<long>($"SELECT id FROM game.jackpot_pop WHERE round_id = {roundId} AND status = 2");
        await CorruptAsync(db, $"UPDATE game.jackpot_pop SET origin = 2, asked_by = '{JackpotStore.RuleAskedBy}' WHERE id = {pop}");
        return pop;
    }
}
