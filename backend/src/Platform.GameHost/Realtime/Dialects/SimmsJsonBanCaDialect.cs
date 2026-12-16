using Games.BanCa;
using Games.BanCa.HaiThan;
using Platform.Core.Identity;
using Platform.GameHost.Games.BanCa;
using Platform.GameHost.Games.BanCa.HaiThan;

namespace Platform.GameHost.Realtime.Dialects;

/// <summary>
/// Bắn Cá as the generation-B clients' fish bundle (<c>ktek_fish_1999</c>) plays it (docs/cong/go88/HOP-DONG-BAN-CA.md): Hải Thần, 2400,
/// its rooms 1 and 3 (room 4, its Thần Tài's, is refused with 103 until a plan of its own: HĐ-B §0).
/// The lobby's token is the socket signature of the client's login (<c>sg_…</c>): the bundle reads <c>__Game_Bridge.getUSS()</c>, else
/// localStorage <c>USER_TOKEN</c> (F9/T217/gfMainController.js:118-135), which the lobby wrote from its login's <c>token</c> — the socket
/// signature (docs/cong/go88/HOP-DONG-DANG-NHAP.md) —, checked as the card socket checks it.
/// </summary>
internal sealed class SimmsJsonBanCaDialect(IIdentityService identity) : IBanCaDialect
{
    public short GameId => BanCaHaiThanRules.GameId;

    /// <summary>The bundle's 1031 <c>gmId</c> (<c>GameId</c>, F9/T236/gfNetworkParser.js:69): "1999" (F9/T336/Config1999.js:27).</summary>
    public string? GameTag => "1999";

    public IBanCaWire Wire { get; } = new BanCaHaiThanWire();

    public Task<Session?> AdmitLobbyAsync(string token, CancellationToken cancellationToken) =>
        identity.AuthenticateSocketAsync(token, cancellationToken);
}
