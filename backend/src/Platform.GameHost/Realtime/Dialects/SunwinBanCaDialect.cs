using Games.BanCa;
using Platform.Core.Identity;
using Platform.GameHost.Games.BanCa;

namespace Platform.GameHost.Realtime.Dialects;

/// <summary>
/// Bắn Cá as Sunwin's fish bundle (1993) plays it (docs/HOP-DONG-BAN-CA.md): Thiềm Thừ, 400; the lobby's token is the access token the
/// client was given at its login (<c>at_…</c>, CC/r044/gfMainController.ts:95), checked as the REST endpoints check it.
/// </summary>
internal sealed class SunwinBanCaDialect(IIdentityService identity) : IBanCaDialect
{
    public short GameId => BanCaVersions.ThiemThuGameId;

    public Task<Session?> AdmitLobbyAsync(string token, CancellationToken cancellationToken) =>
        identity.AuthenticateAccessTokenAsync(token, cancellationToken);
}
