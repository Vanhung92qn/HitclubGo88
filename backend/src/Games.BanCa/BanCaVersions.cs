using System.Collections.Immutable;

namespace Games.BanCa;

/// <summary>
/// The versions of Bắn Cá by canonical game id (docs/cong/README.md §5). The family — its tables, its store, its ledger accounts,
/// its reconciliation — takes a game id as a value and never assumes one; a version's own rules, its id among them, are its own
/// (CLAUDE.md §2), listed once in <see cref="BanCaRules.All"/>.
/// </summary>
public static class BanCaVersions
{
    /// <summary>Every version's id, each once, in the order of <see cref="BanCaRules.All"/>.</summary>
    public static ImmutableArray<short> All { get; } = [.. BanCaRules.All.Select(rules => rules.GameId)];
}
