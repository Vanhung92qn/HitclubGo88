using Games.BanCa;
using Platform.Core.Identity;
using Platform.GameHost.Games.BanCa;

namespace Platform.GameHost.Realtime.Dialects;

/// <summary>
/// Bắn Cá as the generation-B clients' fish bundle (<c>ktek_fish_1999</c>) plays it (docs/cong/go88/HOP-DONG-BAN-CA.md): Hải Thần, 2400.
/// The lobby's token is the socket signature of the client's login (<c>sg_…</c>): the bundle reads <c>__Game_Bridge.getUSS()</c>, else
/// localStorage <c>USER_TOKEN</c> (F9/T217/gfMainController.js:118-135), which the lobby wrote from its login's <c>token</c> — the socket
/// signature (docs/cong/go88/HOP-DONG-DANG-NHAP.md) —, checked as the card socket checks it.
/// </summary>
internal sealed class SimmsJsonBanCaDialect(IIdentityService identity) : IBanCaDialect
{
    public short GameId => BanCaVersions.HaiThanGameId;

    public Task<Session?> AdmitLobbyAsync(string token, CancellationToken cancellationToken) =>
        identity.AuthenticateSocketAsync(token, cancellationToken);
}
