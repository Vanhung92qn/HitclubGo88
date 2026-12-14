using Platform.Core.Identity;

namespace Platform.GameHost.Games.BanCa;

/// <summary>
/// Bắn Cá's wire on this host's portal (step B4, docs/THIET-KE-BAN-CA.md §4): the one version of the family the host serves — the
/// version of the fish bundle its client carries — and who a lobby socket's token stands for. Registered ONCE, with the host's socket
/// dialect (<c>SocketDialects</c>, the portal layer): a host without one does not start, and nothing else of the game asks which it is.
/// </summary>
internal interface IBanCaDialect
{
    /// <summary>
    /// The version the host serves (<c>BanCaVersions</c>): its lobbies, its jackpots' seeds, pump and history, its crowd. A portal's
    /// client carries one fish bundle: Thiềm Thừ (400) on Sunwin's, Hải Thần (2400) on the generation-B clients'.
    /// </summary>
    short GameId { get; }

    /// <summary>
    /// The version tag a lobby's 1031 must carry (<c>gmId</c>), or null: whatever it carries, or does not, is not read. The generation-B
    /// bundle sends "1999"; Sunwin's sends none. A 1031 without this tag is told 3000 <c>{code:2}</c> and closed: its bundle is not the
    /// version this host serves.
    /// </summary>
    string? GameTag { get; }

    /// <summary>The frames the version's bundle reads its own way (step B4.3): the lobby's avatar and jackpots, the notices, 2048's answer.</summary>
    IBanCaWire Wire { get; }

    /// <summary>
    /// Who a lobby socket's token stands for — a live login — or null: the socket is accepted, told 3000 <c>{code:2}</c> and closed. Run
    /// on the host's database door within the admission budget; a token that could not be checked throws (1013: it may be good).
    /// </summary>
    Task<Session?> AdmitLobbyAsync(string token, CancellationToken cancellationToken);
}
