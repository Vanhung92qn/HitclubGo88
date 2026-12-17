using System.Globalization;
using System.Text.RegularExpressions;
using Games.TaiXiu;
using Microsoft.Extensions.Logging;
using Platform.Infrastructure.Games.TaiXiu;
using Platform.Infrastructure.Games.TaiXiu.Classic;
using Platform.Infrastructure.Reconciliation;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.Outbox;

namespace Platform.Ledger.Tests.TaiXiu;

/// <summary>
/// The notice of a settled round the game's rule pops that has no pop (Phiếu B M3-a, <see cref="TaiXiuJackpotReconciliation.RuleRoundWithoutPop"/>):
/// the close's jackpot step refused — its savepoint rolled back, as the database refusing the rule's row makes it here — leaves a round of
/// 1-1-1 with two bets on Xỉu without its pop, and once a later round has run the step the run tells it, the books still clean. A round
/// that popped (by the rule or by an ask), the jackpot off, an odd count, a side given back whole: no notice. A round its session detail
/// cannot show is told with the reason.
/// </summary>
public sealed partial class TaiXiuJackpotTests
{
    /// <summary>
    /// A round the rule pops, with its pop: read by no one — the run is clean and tells nothing. (The close's rule path turned off, the
    /// round has no pop, and this is the test that turns red on the notice.)
    /// </summary>
    [Fact]
    public async Task A_round_the_rule_popped_is_no_notice()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var table = await TableAsync(db);
        var round = await RuleRoundAsync(table);
        await PlainRoundAsync(table);
        var (reconciler, log) = Reconciler(db);

        var report = await reconciler.RunAsync(Ct);

        Assert.True(report.IsClean, string.Join("; ", report.Violations.Select(v => $"{v.Check} {v.Subject}: {v.Detail}")));
        Assert.Empty(RuleNotices(report));
        Assert.Equal(0, RoundsRead(log));
        Assert.Equal(1L, await db.ScalarAsync<long>($"SELECT count(*) FROM game.jackpot_pop WHERE round_id = {round.Id} AND status = 2 AND origin = 2"));
    }

    /// <summary>
    /// The production case: the rule's row refused by the database, the close's jackpot step rolls back — no pop, the pool not reached by
    /// the round —, the round closes and settles all the same. Not told while the pool's steps have not reached it; told once a later round
    /// ran the step: one notice, the round its subject, its detail the label's and the count's; the books clean.
    /// </summary>
    [Fact]
    public async Task A_round_the_rule_pops_whose_jackpot_step_was_refused_is_a_notice_once_the_pool_has_reached_it()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var table = await TableAsync(db);
        await RefuseRuleRowsAsync(db, true);
        var round = await RuleRoundAsync(table);
        await RefuseRuleRowsAsync(db, false);
        Assert.Equal(0L, await db.ScalarAsync<long>($"SELECT count(*) FROM game.jackpot_pop WHERE round_id = {round.Id}"));
        Assert.True(await db.ScalarAsync<bool>($"SELECT coalesce(last_round_id, 0) < {round.Id} FROM game.jackpot_pool WHERE game_id = {GameId}"));
        var (reconciler, log) = Reconciler(db);

        var before = await reconciler.RunAsync(Ct);
        Assert.True(before.IsClean);
        Assert.Empty(RuleNotices(before));

        await PlainRoundAsync(table);
        var report = await reconciler.RunAsync(Ct);

        Assert.True(report.IsClean, string.Join("; ", report.Violations.Select(v => $"{v.Check} {v.Subject}: {v.Detail}")));
        var notice = Assert.Single(RuleNotices(report));
        Assert.Equal(round.Id, notice.Subject);
        Assert.StartsWith(
            string.Create(
                CultureInfo.InvariantCulture,
                $"TaiXiuRuleRoundWithoutPop: Tài Xỉu round {round.Id} (#{round.Sid}) settled on 1-1-1 with 1 bet(s) on Tài and 2 on Xỉu, 20000 matched on side 2: the game's rule pops side 2, but the round has no pop"),
            notice.Detail,
            StringComparison.Ordinal);
        Assert.Contains(log.Records, r => r.Level == LogLevel.Warning && r.Message.Contains(notice.Detail, StringComparison.Ordinal));
        Assert.Equal(1, RoundsRead(log));
    }

    /// <summary>The jackpot off: a round of 1-1-1 with two bets on Xỉu pops nothing, the pool is never reached, and nothing is told.</summary>
    [Fact]
    public async Task Off_a_round_the_rule_would_pop_is_no_notice()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var table = await TableAsync(db, Off);
        var round = await RuleRoundAsync(table);
        await PlainRoundAsync(table);
        Assert.Equal(0L, await db.ScalarAsync<long>($"SELECT count(*) FROM game.jackpot_pop WHERE round_id = {round.Id}"));
        var (reconciler, _) = Reconciler(db);

        var report = await reconciler.RunAsync(Ct);

        Assert.True(report.IsClean);
        Assert.Empty(RuleNotices(report));
    }

    /// <summary>
    /// A triple the rule does not pop — 1-1-1 with three bets on Xỉu (odd) — and one whose side is given back whole — 1-1-1 with two bets on
    /// Xỉu and nobody on Tài, nothing matched: each is read (no pop, the pool past it) and neither is told.
    /// </summary>
    [Fact]
    public async Task A_triple_with_an_odd_count_or_nothing_matched_on_its_side_is_no_notice()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var table = await TableAsync(db);

        var odd = await table.OpenAsync();
        await table.BetAsync(odd.Id, await table.BotAsync(1_000_000), Side.Xiu, 10_000);
        await table.BetAsync(odd.Id, await table.BotAsync(1_000_000), Side.Xiu, 5_000);
        await table.BetAsync(odd.Id, await table.BotAsync(1_000_000), Side.Xiu, 5_000);
        await table.BetAsync(odd.Id, await table.BotAsync(1_000_000), Side.Tai, 20_000);
        await CloseAndSettleAsync(table, odd.Id, OneOneOne);

        var whole = await table.OpenAsync();
        await table.BetAsync(whole.Id, await table.BotAsync(1_000_000), Side.Xiu, 10_000);
        await table.BetAsync(whole.Id, await table.BotAsync(1_000_000), Side.Xiu, 10_000);
        await CloseAndSettleAsync(table, whole.Id, OneOneOne);
        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM game.jackpot_pop"));
        var (reconciler, log) = Reconciler(db);

        var report = await reconciler.RunAsync(Ct);

        Assert.True(report.IsClean, string.Join("; ", report.Violations.Select(v => $"{v.Check} {v.Subject}: {v.Detail}")));
        Assert.Empty(RuleNotices(report));
        Assert.Equal(2, RoundsRead(log));
    }

    /// <summary>An admin's pop on the round the rule would pop: the round popped (once, origin 1), and nothing is told.</summary>
    [Fact]
    public async Task A_round_an_admins_pop_popped_is_no_notice()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var table = await TableAsync(db);
        var round = await table.OpenAsync();
        Assert.True((await new TaiXiuClassicJackpotAsker(db.App).AskAsync(GameId, (int)Side.Xiu, "the tests", null, Ct)).Stands);
        await table.BetAsync(round.Id, await table.BotAsync(1_000_000), Side.Xiu, 10_000);
        await table.BetAsync(round.Id, await table.BotAsync(1_000_000), Side.Xiu, 10_000);
        await table.BetAsync(round.Id, await table.BotAsync(1_000_000), Side.Tai, 20_000);
        await CloseAndSettleAsync(table, round.Id, OneOneOne);
        Assert.Equal("2:1", await db.ScalarAsync<string>($"SELECT string_agg(status || ':' || origin, ',') FROM game.jackpot_pop WHERE round_id = {round.Id}"));
        var (reconciler, _) = Reconciler(db);

        var report = await reconciler.RunAsync(Ct);

        Assert.True(report.IsClean, string.Join("; ", report.Violations.Select(v => $"{v.Check} {v.Subject}: {v.Detail}")));
        Assert.Empty(RuleNotices(report));
    }

    /// <summary>
    /// A round of 1-1-1 its session detail cannot show — its step refused, then the crowd chunk of two names on Xỉu made to name one nobody
    /// is — is told with the reason: whether the rule pops it is not known.
    /// </summary>
    [Fact]
    public async Task A_triple_with_no_pop_its_session_detail_cannot_show_is_a_notice_with_the_reason()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var table = await TableAsync(db);
        await RefuseRuleRowsAsync(db, true);
        var round = await table.OpenAsync();
        await table.CrowdAsync(round.Id, Side.Xiu, (801, 10_000), (802, 10_000));
        await table.BetAsync(round.Id, await table.BotAsync(1_000_000), Side.Tai, 20_000);
        await CloseAndSettleAsync(table, round.Id, OneOneOne);
        await RefuseRuleRowsAsync(db, false);
        await PlainRoundAsync(table);
        await CorruptAsync(db, $"UPDATE game.crowd_chunk SET identity_ids[1] = -1 WHERE round_id = {round.Id}");
        var (reconciler, _) = Reconciler(db);

        var report = await reconciler.RunAsync(Ct);

        var notice = Assert.Single(RuleNotices(report));
        Assert.Equal(round.Id, notice.Subject);
        Assert.Contains(" cannot be counted as its session detail shows it (", notice.Detail, StringComparison.Ordinal);
        Assert.EndsWith("): whether the game's rule pops it is not known, and it has no pop", notice.Detail, StringComparison.Ordinal);
    }

    // ---------------------------------------------------------------------------------------------------
    // Helpers
    // ---------------------------------------------------------------------------------------------------

    /// <summary>A round the rule pops on Xỉu — two bots' 10,000 there against a bot's 20,000 on Tài, 1-1-1 —, closed and settled.</summary>
    private static async Task<RoundRecord> RuleRoundAsync(Table table)
    {
        var round = await table.OpenAsync();
        await table.BetAsync(round.Id, await table.BotAsync(1_000_000), Side.Xiu, 10_000);
        await table.BetAsync(round.Id, await table.BotAsync(1_000_000), Side.Xiu, 10_000);
        await table.BetAsync(round.Id, await table.BotAsync(1_000_000), Side.Tai, 20_000);
        await CloseAndSettleAsync(table, round.Id, OneOneOne);
        return round;
    }

    /// <summary>A later round of no triple (2-5-6), closed and settled: its jackpot step takes the pool past every round before it.</summary>
    private static async Task PlainRoundAsync(Table table)
    {
        var round = await table.OpenAsync();
        await table.BetAsync(round.Id, await table.BotAsync(1_000_000), Side.Tai, 10_000);
        await table.BetAsync(round.Id, await table.BotAsync(1_000_000), Side.Xiu, 10_000);
        await CloseAndSettleAsync(table, round.Id, new Dice(2, 5, 6));
    }

    private static async Task CloseAndSettleAsync(Table table, long roundId, Dice dice)
    {
        await table.World.MakeDueAsync(roundId, Ct);
        Assert.True(await table.Store.CloseAsync(table.Lease, roundId, dice, Ct));
        Assert.True(await table.Store.SettleAsync(table.Lease, roundId, Ct));
    }

    /// <summary>
    /// The database refusing (or no longer refusing) a pop by the rule, as the owner: the close's jackpot step then fails in its savepoint
    /// (TaiXiuRoundStore's JackpotRefused) — the one way a round the rule pops ends with no pop.
    /// </summary>
    private static Task RefuseRuleRowsAsync(TestDatabase db, bool refuse) =>
        ExecuteAsync(
            db,
            refuse
                ? "ALTER TABLE game.jackpot_pop ADD CONSTRAINT ck_test_refuse_rule_pop CHECK (origin <> 2) NOT VALID"
                : "ALTER TABLE game.jackpot_pop DROP CONSTRAINT ck_test_refuse_rule_pop",
            rows: false);

    private static List<ReconciliationNotice> RuleNotices(ReconciliationReport report) =>
        [.. report.Notices.Where(notice => notice.Detail.StartsWith(TaiXiuJackpotReconciliation.RuleRoundWithoutPop + ": ", StringComparison.Ordinal))];

    /// <summary>The rounds the notice read in the last run, as its line of that run's timing says.</summary>
    private static int RoundsRead(RecordingLogger<LedgerReconciler> log) =>
        int.Parse(
            RuleRoundTiming().Match(log.Records.Last(r => RuleRoundTiming().IsMatch(r.Message)).Message).Groups["rows"].Value,
            CultureInfo.InvariantCulture);

    [GeneratedRegex(@"^Reconciliation timing: TaiXiuRuleRoundWithoutPop took \d+ ms, (?<rows>\d+) rows$")]
    private static partial Regex RuleRoundTiming();
}
