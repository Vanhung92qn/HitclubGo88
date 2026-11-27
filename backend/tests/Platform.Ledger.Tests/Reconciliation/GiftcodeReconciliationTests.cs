using Microsoft.Extensions.Options;
using Platform.Core.Ledger;
using Platform.Infrastructure.Giftcodes;
using Platform.Infrastructure.Outbox;
using Platform.Infrastructure.Reconciliation;
using Platform.Ledger.Tests.Correctness;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.Outbox;
using Platform.Ledger.Tests.TaiXiu;
using static Platform.Ledger.Tests.Giftcodes.GiftcodeStoreTests;

namespace Platform.Ledger.Tests.Reconciliation;

/// <summary>
/// Giftcodes (V520; docs/THIET-KE-GIFTCODE.md §9): uses taken through the store reconcile clean — and the check saw them —; coins moved
/// otherwise than a use says, counters that are not the uses, uses beyond a campaign's caps are reported with their subject, each by its
/// own check, and nothing else is.
/// </summary>
public sealed class GiftcodeReconciliationTests(PostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Uses_taken_through_the_store_reconcile_clean()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = new TaiXiuWorld(db);
        await CampaignAsync(db, "Chung", Shared("CLEAN2027", uses: 10), await RulesAsync(db, 5_000) with { AmountMost = 9_000 });
        for (var i = 0; i < 3; i++)
        {
            Assert.IsType<GiftcodeOutcome.Taken>(await TakeAsync(db, (await world.PlayerAsync(0, Ct)).Id, "CLEAN2027"));
        }

        var report = await Reconciler(db).RunAsync(Ct);

        Assert.True(report.IsClean, string.Join("; ", report.Violations.Select(v => $"{v.Check} {v.Subject}: {v.Detail}")));
        // The checks saw what they judged: three uses, three coin issues.
        Assert.Equal("3 3", await db.ScalarAsync<string>(
            $"SELECT (SELECT count(*) FROM game.giftcode_redemption) || ' ' || (SELECT count(*) FROM ledger.transaction WHERE reference_kind = {LedgerReferenceKind.Giftcode})"));
    }

    public static TheoryData<string, ReconciliationCheck> Wrongs => new()
    {
        { "coins under no use", ReconciliationCheck.GiftcodePaidAsItsRedemptionSays },
        { "coins to another player", ReconciliationCheck.GiftcodePaidAsItsRedemptionSays },
        { "coins of another amount", ReconciliationCheck.GiftcodePaidAsItsRedemptionSays },
        { "a use without its coins", ReconciliationCheck.GiftcodePaidAsItsRedemptionSays },
        { "a campaign counting another sum", ReconciliationCheck.GiftcodeCountersAreItsRedemptions },
        { "a code counting another count", ReconciliationCheck.GiftcodeCountersAreItsRedemptions },
        { "more uses than a code allows", ReconciliationCheck.GiftcodeWithinItsLimits },
        { "more codes a player than the campaign allows", ReconciliationCheck.GiftcodeWithinItsLimits },
        { "a use outside the amounts", ReconciliationCheck.GiftcodeWithinItsLimits },
        { "a bot's use", ReconciliationCheck.GiftcodeWithinItsLimits },
        { "a giftcode's key under no reference", ReconciliationCheck.GiftcodePaidAsItsRedemptionSays },
    };

    /// <summary>Each wrong is reported by its own check with the campaign or the code — the mutation of every check, kept as a test.</summary>
    [Theory]
    [MemberData(nameof(Wrongs))]
    public async Task What_a_use_does_not_say_is_reported_by_its_check(string wrong, ReconciliationCheck check)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = new TaiXiuWorld(db);
        var player = await world.PlayerAsync(0, Ct);
        var other = await world.PlayerAsync(0, Ct);
        var campaign = await CampaignAsync(db, "Sai", Shared("WRONG2027", uses: 10), await RulesAsync(db, 4_000));
        var code = await CodeIdAsync(db, "WRONG2027");
        Assert.IsType<GiftcodeOutcome.Taken>(await TakeAsync(db, player.Id, "WRONG2027"));
        var issuance = await db.Ledger.EnsureAccountAsync(AccountKind.CoinIssuance, null, Ct);

        var subject = code;
        switch (wrong)
        {
            case "coins under no use":
                await PostAsync(db, $"giftcode:{code}:{other.Id}", issuance, other.Main, 4_000, code);
                break;
            case "coins to another player":
                // A use of `other` written, its coins into `player`'s account.
                await RedeemAsync(db, campaign, code, other.Id, 4_000);
                await PostAsync(db, $"giftcode:{code}:{other.Id}", issuance, player.Main, 4_000, code);
                await CountedTwiceAsync(db, campaign, code);
                break;
            case "coins of another amount":
                await RedeemAsync(db, campaign, code, other.Id, 4_000);
                await PostAsync(db, $"giftcode:{code}:{other.Id}", issuance, other.Main, 4_001, code);
                await CountedTwiceAsync(db, campaign, code);
                break;
            case "a use without its coins":
                await RedeemAsync(db, campaign, code, other.Id, 4_000);
                await CountedTwiceAsync(db, campaign, code);
                break;
            case "a campaign counting another sum":
                subject = campaign;
                await ExecuteAsync(db, $"UPDATE game.giftcode_campaign SET used = 2, paid = 8000 WHERE id = {campaign}");
                break;
            case "a code counting another count":
                subject = campaign;
                await ExecuteAsync(db, $"UPDATE game.giftcode_code SET used = 2 WHERE id = {code}");
                break;
            case "more uses than a code allows":
                subject = campaign;
                // The code's caps lowered under its uses, past the CHECKs (as a bug in a trigger would).
                await ExecuteAsync(db, "ALTER TABLE game.giftcode_code DISABLE TRIGGER trg_giftcode_code_assert_update; ALTER TABLE game.giftcode_code DROP CONSTRAINT ck_giftcode_code_uses");
                await ExecuteAsync(db, $"UPDATE game.giftcode_code SET most_uses = 1 WHERE id = {code}");
                await RedeemAsync(db, campaign, code, other.Id, 4_000);
                await PostAsync(db, $"giftcode:{code}:{other.Id}", issuance, other.Main, 4_000, code);
                await CountedTwiceAsync(db, campaign, code);
                break;
            case "more codes a player than the campaign allows":
                subject = campaign;
                var second = await AddCodeAsync(db, campaign, "WRONG2028");
                await RedeemAsync(db, campaign, second, player.Id, 4_000);
                await PostAsync(db, $"giftcode:{second}:{player.Id}", issuance, player.Main, 4_000, second);
                await ExecuteAsync(db, $"UPDATE game.giftcode_code SET used = 1 WHERE id = {second}; UPDATE game.giftcode_campaign SET used = 2, paid = 8000 WHERE id = {campaign}");
                break;
            case "a use outside the amounts":
                subject = campaign;
                // The campaign's own CHECK keeps paid within its amounts: dropped, as a bug in it would.
                await ExecuteAsync(db, "ALTER TABLE game.giftcode_campaign DROP CONSTRAINT ck_giftcode_campaign_paid");
                await RedeemAsync(db, campaign, code, other.Id, 3_000);
                await PostAsync(db, $"giftcode:{code}:{other.Id}", issuance, other.Main, 3_000, code);
                await ExecuteAsync(db, $"UPDATE game.giftcode_code SET used = 2 WHERE id = {code}; UPDATE game.giftcode_campaign SET used = 2, paid = 7000 WHERE id = {campaign}");
                break;
            case "a giftcode's key under no reference":
                subject = (await db.Ledger.PostAsync(
                    LedgerCommand.Create(IdempotencyKey.From($"giftcode:{code}:{other.Id}"), TransactionKind.CoinIssue, [new Posting(issuance, -4_000), new Posting(other.Main, 4_000)]),
                    Ct)).TransactionId;
                break;
            case "a bot's use":
                // The person who took it turned into a bot afterwards (as a wrong kind would read): coins to a non-person's account.
                await ExecuteAsync(db, $"UPDATE identity.player SET kind = 2 WHERE id = {player.Id}");
                subject = campaign;
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(wrong), wrong, null);
        }

        var report = await Reconciler(db).RunAsync(Ct);

        var expected = wrong == "a bot's use"
            // A bot's use breaks both: its coins are not a person's, and the use is not a person's.
            ? new[] { $"{ReconciliationCheck.GiftcodePaidAsItsRedemptionSays} {code}", $"{check} {subject}" }
            : [$"{check} {subject}"];
        Assert.Equal(expected.Order(), report.Violations.Select(v => $"{v.Check} {v.Subject}").Distinct().Order());
    }

    private static Task<PostingResult> PostAsync(TestDatabase db, string key, AccountId issuance, AccountId to, long amount, long codeId) =>
        db.Ledger.PostAsync(
            LedgerCommand.Create(
                IdempotencyKey.From(key),
                TransactionKind.CoinIssue,
                [new Posting(issuance, -amount), new Posting(to, amount)],
                new LedgerReference(LedgerReferenceKind.Giftcode, codeId)),
            Ct);

    // The code and the campaign count the two uses (4.000 each) as the store would have.
    private static Task CountedTwiceAsync(TestDatabase db, long campaign, long code) =>
        ExecuteAsync(db, $"UPDATE game.giftcode_code SET used = 2 WHERE id = {code}; UPDATE game.giftcode_campaign SET used = 2, paid = 8000 WHERE id = {campaign}");

    private static Task RedeemAsync(TestDatabase db, long campaign, long code, long playerId, long amount) =>
        ExecuteAsync(db, $"INSERT INTO game.giftcode_redemption (campaign_id, code_id, player_id, amount) VALUES ({campaign}, {code}, {playerId}, {amount})");

    private static Task<long> AddCodeAsync(TestDatabase db, long campaign, string text) =>
        db.ScalarAsync<long>($"INSERT INTO game.giftcode_code (campaign_id, kind, code, most_uses, request_id) VALUES ({campaign}, 1, '{text}', 10, gen_random_uuid()) RETURNING id");

    private static async Task ExecuteAsync(TestDatabase db, string sql)
    {
        await using var command = db.Admin.CreateCommand(sql);
        await command.ExecuteNonQueryAsync(Ct);
    }

    private static LedgerReconciler Reconciler(TestDatabase db) =>
        new(db.App, new OutboxMonitor(db.App), Options.Create(new ReconciliationOptions { OutboxLagThreshold = TimeSpan.FromMinutes(5) }), new RecordingLogger<LedgerReconciler>());
}
