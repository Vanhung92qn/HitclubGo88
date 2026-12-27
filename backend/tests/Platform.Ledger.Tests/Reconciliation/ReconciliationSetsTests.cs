using System.Reflection;
using Platform.Core.Ledger;
using Platform.Infrastructure.Reconciliation;

namespace Platform.Ledger.Tests.Reconciliation;

/// <summary>
/// The sets a reconciler runs hold together, or it is not built — and a host is not started (docs/KE-HOACH-TAI-CAU-TRUC.md §4 B2): a
/// check is one set's, a name is one set's, the ledger's own checks are no set's, and a notice has its own line in the run's timing.
/// </summary>
public sealed class ReconciliationSetsTests
{
    private static readonly ReconciliationCheck Mine = new("TestMine");

    private static readonly ReconciliationCheck Yours = new("TestYours");

    [Fact]
    public void The_catalog_holds_together_with_every_check_once_and_the_ledgers_own_first()
    {
        var sets = ReconciliationSets.Of(ReconciliationCatalog.CheckSets(), ReconciliationCatalog.NoticeSets());

        // At least, not exactly: every new game brings a set, and ReconciliationSnapshot names each check of each of them.
        Assert.True(sets.CheckSets.Count >= 32, $"{sets.CheckSets.Count} check sets");
        Assert.Equal(8, sets.NoticeSets.Count);
        Assert.Equal(sets.Checks.Count, sets.Checks.Select(check => check.Name).Distinct(StringComparer.Ordinal).Count());
        Assert.Equal(LedgerReconciler.OwnChecks, sets.Checks.Take(LedgerReconciler.OwnChecks.Length));
        Assert.Contains(ReconciliationCheck.SicboRoundPaidEachPlayerItsReturn, sets.Checks);
    }

    /// <summary>
    /// Every check named on <see cref="ReconciliationCheck"/> (the bridge to step C) runs: a set of the catalog makes it, or the reconciler
    /// does — a check declared and handed to no set is red here, as an enum member no run timed was red before (ReconciliationTimingTests
    /// on main 8372e1f0). And no set makes a check that is not named there.
    /// </summary>
    [Fact]
    public void Every_check_named_on_the_struct_is_made_by_a_set_of_the_catalog_or_by_the_reconciler()
    {
        var sets = ReconciliationSets.Of(ReconciliationCatalog.CheckSets(), ReconciliationCatalog.NoticeSets());
        var named = typeof(ReconciliationCheck).GetFields(BindingFlags.Public | BindingFlags.Static)
            .Where(field => field.FieldType == typeof(ReconciliationCheck))
            .Select(field => (ReconciliationCheck)field.GetValue(null)!)
            .ToList();

        Assert.True(named.Count >= 167, $"{named.Count} checks named on the struct");
        Assert.Contains(ReconciliationCheck.AccountKindHasItsChecks, named);
        Assert.Empty(named.Except(sets.Checks).Select(check => check.Name));
        Assert.Empty(sets.Checks.Except(named).Select(check => check.Name));
    }

    public static TheoryData<string, string> Broken => new()
    {
        { "two sets of one name", "two check sets are named A" },
        { "a check in two sets", "check TestMine is in A and in B" },
        { "a ledger's own check in a set", "check BalancesSumToZeroPerAsset is in the ledger's own checks and in A" },
        { "two checks of one name", "two checks are named TestMine" },
        { "a set without a check", "check set A has no check" },
        { "a set named with a space", "a check set is named 'A B'" },
        { "a check without a name", "check set A has a check without a name" },
        { "two notices of one label", "two notices are labelled NoticeSql" },
        { "a notice labelled as a check", "notice TestMine is labelled as a check is named" },
        { "a notice labelled as the counts", "notice counts is labelled as the run's counts" },
        { "a check named as the counts", "check counts of set A is named as the run's counts" },
    };

    [Theory]
    [MemberData(nameof(Broken))]
    public void Sets_that_do_not_hold_together_build_no_reconciler(string broken, string said)
    {
        IReconciliationCheckSet[] checks = broken switch
        {
            "two sets of one name" => [new Set("A", Mine), new Set("A", Yours)],
            "a check in two sets" => [new Set("A", Mine), new Set("B", Yours, Mine)],
            "a ledger's own check in a set" => [new Set("A", ReconciliationCheck.BalancesSumToZeroPerAsset)],
            "two checks of one name" => [new Set("A", Mine), new Set("B", new ReconciliationCheck(Mine.Name, isOperational: true))],
            "a set without a check" => [new Set("A")],
            "a set named with a space" => [new Set("A B", Mine)],
            "a check without a name" => [new Set("A", default(ReconciliationCheck))],
            "a check named as the counts" => [new Set("A", new ReconciliationCheck("counts"))],
            _ => [new Set("A", Mine)],
        };
        IReconciliationNoticeSet[] notices = broken switch
        {
            "two notices of one label" => [new NoticeSet("N", "NoticeSql"), new NoticeSet("M", "NoticeSql")],
            "a notice labelled as a check" => [new NoticeSet("N", Mine.Name)],
            "a notice labelled as the counts" => [new NoticeSet("N", "counts")],
            _ => [],
        };

        var refused = Assert.Throws<InvalidOperationException>(() => ReconciliationSets.Of(checks, notices));
        Assert.Contains(said, refused.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void One_check_may_take_several_steps_of_its_set()
    {
        var sets = ReconciliationSets.Of([new Set("A", Mine, Yours, Mine)], []);

        ReconciliationCheck[] expected = [.. LedgerReconciler.OwnChecks, Mine, Yours];
        Assert.Equal(expected, sets.Checks);
    }

    [Theory]
    [InlineData("")]
    [InlineData("With space")]
    [InlineData("Dấu")]
    [InlineData("Dash-ed")]
    public void A_check_is_named_in_ascii_letters_and_digits(string name)
    {
        Assert.Throws<ArgumentException>(() => new ReconciliationCheck(name));
        Assert.Throws<ArgumentException>(() => new SqlNotice(name, "SELECT 1"));
    }

    private sealed class Set(string name, params ReconciliationCheck[] checks) : IReconciliationCheckSet
    {
        public string Name => name;

        public ReconciliationClaims Claims => ReconciliationClaims.None;

        public IReadOnlyList<ReconciliationStep> Checks { get; } = [.. checks.Select(check => new SqlCheck(check, "SELECT 1"))];
    }

    private sealed class NoticeSet(string name, string label) : IReconciliationNoticeSet
    {
        public string Name => name;

        public IReadOnlyList<ReconciliationNoticeStep> Notices { get; } = [new SqlNotice(label, "SELECT 1")];
    }
}
