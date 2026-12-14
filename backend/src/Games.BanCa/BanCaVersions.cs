using System.Collections.Immutable;

namespace Games.BanCa;

/// <summary>
/// The versions of Bắn Cá by canonical game id (docs/cong/README.md §5). The family — its tables, its store, its ledger accounts,
/// its reconciliation — takes a game id as a value and never assumes one; a version's own rules are its own (CLAUDE.md §2).
/// </summary>
public static class BanCaVersions
{
    /// <summary>Sunwin's Bắn Cá, Thiềm Thừ (bundle cc30-fish4-1993, the host lobby's <c>CA</c>, Define.ts:390): room 4 is the golden frog's.</summary>
    public const short ThiemThuGameId = 400;

    /// <summary>Every version's id, each once.</summary>
    public static ImmutableArray<short> All { get; } = [ThiemThuGameId];
}
