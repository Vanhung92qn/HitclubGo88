using System.Diagnostics.CodeAnalysis;

namespace Platform.Infrastructure.Reconciliation;

/// <summary>
/// Every block's checks and notices, in one list (docs/KE-HOACH-TAI-CAU-TRUC.md §4 B2): in the order a run ran them before they
/// became sets, which is the order a run runs them in. Until step C, where each block registers its own
/// (<see cref="ReconciliationServiceCollectionExtensions.AddReconciliationCheckSet{TSet}"/>), every host runs them all.
/// </summary>
public static class ReconciliationCatalog
{
    /// <summary>Every check set, in the order a run runs them.</summary>
    public static IReadOnlyList<IReconciliationCheckSet> CheckSets() =>
    [
        new TaiXiuRoundsReconciliation(),
        new HouseFundReconciliation(),
        new TaiXiuScheduleReconciliation(),
        new GameSwitchesReconciliation(),
        new CardTablesReconciliation(),
        new SicboReconciliation(),
        new BauCuaReconciliation(),
        new XocDiaReconciliation(),
        new RongHoReconciliation(),
        new JackpotReconciliation(),
        new TaiXiuJackpotReconciliation(),
        new TrenDuoiReconciliation(),
        new AviatorReconciliation(),
        new Cc30SlotReconciliation(),
        new SlotDayReconciliation(),
        new LoDeReconciliation(),
        new BaccaratReconciliation(),
        new SlotsReconciliation(),
        new KenoTwentyOfEightyReconciliation(),
        new NumberGameReconciliation(),
        new BatMonReconciliation(),
        new TamHoaReconciliation(),
        new HacHongReconciliation(),
        new RussianRouletteReconciliation(),
        new LongTuReconciliation(),
        new PlinkoReconciliation(),
        new DaoVangReconciliation(),
        new LiveReconciliation(),
        new LiveTipsReconciliation(),
        new LiveJackpotReconciliation(),
        new XiDachReconciliation(),
        new BanCaReconciliation(),
        new CrowdReconciliation(),
        new SafeReconciliation(),
        new AdminMoneyReconciliation(),
        new GiftcodeReconciliation(),
        new QuestRewardReconciliation(),
        new PromoBudgetMoveReconciliation(),
        new CompactedLedgerReconciliation(),
    ];

    /// <summary>Every notice set, in the order a run reads them.</summary>
    public static IReadOnlyList<IReconciliationNoticeSet> NoticeSets() =>
    [
        new GameSwitchesReconciliation(),
        new CompactedLedgerReconciliation(),
        new Cc30SlotReconciliation(),
        new SlotDayReconciliation(),
        new BanCaReconciliation(),
        new AdminMoneyReconciliation(),
        new WindowReconciliation(),
        new LiveReconciliation(),
        new LiveJackpotReconciliation(),
    ];
}

/// <summary>
/// The sets one reconciler runs, held to what makes a run's report mean what it says — checked when the reconciler is built, which
/// for a host is when it starts: a set without a name, or two of one name; a check without a name, or two checks of one name; a check
/// in two sets, or one of the ledger's own (<see cref="LedgerReconciler.OwnChecks"/>) in a set; a notice whose line in the timing is
/// another's.
/// </summary>
internal sealed class ReconciliationSets
{
    private ReconciliationSets(
        IReadOnlyList<IReconciliationCheckSet> checkSets,
        IReadOnlyList<IReconciliationNoticeSet> noticeSets,
        IReadOnlyList<ReconciliationCheck> checks)
    {
        CheckSets = checkSets;
        NoticeSets = noticeSets;
        Checks = checks;
        var claims = checkSets.Select(set => set.Claims).Prepend(LedgerReconciler.OwnClaims).ToList();
        ClaimedReferenceKinds = [.. claims.SelectMany(claim => claim.ReferenceKinds).Distinct().Order()];
        ClaimedAccountKinds = [.. claims.SelectMany(claim => claim.AccountKinds).Select(kind => (short)kind).Distinct().Order()];
    }

    public IReadOnlyList<IReconciliationCheckSet> CheckSets { get; }

    public IReadOnlyList<IReconciliationNoticeSet> NoticeSets { get; }

    /// <summary>Every check a run makes, each once: the reconciler's own (<see cref="LedgerReconciler.OwnChecks"/>), then the sets', in the order they first run.</summary>
    public IReadOnlyList<ReconciliationCheck> Checks { get; }

    /// <summary>The reference kinds the sets claim, and the reconciler's own (<see cref="LedgerReconciler.OwnClaims"/>), each once, in order.</summary>
    public short[] ClaimedReferenceKinds { get; }

    /// <summary>The account kinds the sets claim, and the reconciler's own, each once, in order.</summary>
    public short[] ClaimedAccountKinds { get; }

    /// <exception cref="InvalidOperationException">The sets break one of the rules above.</exception>
    public static ReconciliationSets Of(IEnumerable<IReconciliationCheckSet> checkSets, IEnumerable<IReconciliationNoticeSet> noticeSets)
    {
        ArgumentNullException.ThrowIfNull(checkSets);
        ArgumentNullException.ThrowIfNull(noticeSets);
        var sets = checkSets.ToList();
        var notices = noticeSets.ToList();

        // Each check's set, by name: the ledger's own are the reconciler's.
        var owners = new Dictionary<string, (ReconciliationCheck Check, string Set)>(StringComparer.Ordinal);
        var checks = new List<ReconciliationCheck>();
        foreach (var own in LedgerReconciler.OwnChecks)
        {
            owners.Add(own.Name, (own, OwnSet));
            checks.Add(own);
        }

        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var set in sets)
        {
            Require(set is not null, "a check set is null");
            Name(set.Name, "check set", names);
            Require(set.Claims is { ReferenceKinds: not null, AccountKinds: not null }, $"check set {set.Name} claims nothing, not even none");
            Require(set.Checks is { Count: > 0 }, $"check set {set.Name} has no check");
            foreach (var step in set.Checks)
            {
                Require(step is not null, $"check set {set.Name} has a null step");
                var check = step.Check;
                Require(check.Name is not null, $"check set {set.Name} has a check without a name");
                Require(check.Name != LedgerReconciler.CountsLabel, $"check {check.Name} of set {set.Name} is named as the run's counts: each has its own line in the run's timing");
                if (owners.TryGetValue(check.Name, out var owner))
                {
                    Require(owner.Check == check, $"two checks are named {check.Name}: one operational, one not");
                    Require(owner.Set == set.Name, $"check {check.Name} is in {owner.Set} and in {set.Name}: a check is one set's");
                }
                else
                {
                    owners.Add(check.Name, (check, set.Name));
                    checks.Add(check);
                }
            }
        }

        var labels = new HashSet<string>(StringComparer.Ordinal);
        names.Clear();
        foreach (var set in notices)
        {
            Require(set is not null, "a notice set is null");
            Name(set.Name, "notice set", names);
            Require(set.Notices is { Count: > 0 }, $"notice set {set.Name} has no notice");
            foreach (var step in set.Notices)
            {
                Require(step is not null, $"notice set {set.Name} has a null notice");
                Require(labels.Add(step.Label), $"two notices are labelled {step.Label}: each has its own line in the run's timing");
                Require(!owners.ContainsKey(step.Label), $"notice {step.Label} is labelled as a check is named: each has its own line in the run's timing");
                Require(step.Label != LedgerReconciler.CountsLabel, $"notice {step.Label} is labelled as the run's counts: each has its own line in the run's timing");
            }
        }

        return new ReconciliationSets(sets, notices, checks);
    }

    // Not a set's name: a name has no space.
    private const string OwnSet = "the ledger's own checks";

    private static void Name(string? name, string what, HashSet<string> taken)
    {
        Require(name is not null && ReconciliationCheck.IsName(name), $"a {what} is named '{name}': a name is ASCII letters and digits");
        Require(taken.Add(name!), $"two {what}s are named {name}");
    }

    private static void Require([DoesNotReturnIf(false)] bool holds, string otherwise)
    {
        if (!holds)
        {
            throw new InvalidOperationException($"The reconciliation's sets do not hold together: {otherwise}.");
        }
    }
}
