using Games.BanCa;
using Games.BanCa.ThiemThu;
using Platform.Core.Identity;
using Platform.GameHost.Games.BanCa;
using Platform.GameHost.Games.BanCa.ThiemThu;

namespace Platform.GameHost.Realtime.Dialects;

/// <summary>
/// Bắn Cá as Sunwin's fish bundle (1993) plays it (docs/HOP-DONG-BAN-CA.md): Thiềm Thừ, 400, its rooms 1, 3 and 4; the lobby's token is
/// the access token the client was given at its login (<c>at_…</c>, CC/r044/gfMainController.ts:95), checked as the REST endpoints check it.
/// </summary>
internal sealed class SunwinBanCaDialect(IIdentityService identity) : IBanCaDialect
{
    public short GameId => BanCaThiemThuRules.GameId;

    /// <summary>The bundle sends no <c>GameId</c> in its 1031 (CC/r044/gfMainController.ts:232-243): nothing is read.</summary>
    public string? GameTag => null;

    public IBanCaWire Wire { get; } = new BanCaThiemThuWire();

    public Task<Session?> AdmitLobbyAsync(string token, CancellationToken cancellationToken) =>
        identity.AuthenticateAccessTokenAsync(token, cancellationToken);
}
