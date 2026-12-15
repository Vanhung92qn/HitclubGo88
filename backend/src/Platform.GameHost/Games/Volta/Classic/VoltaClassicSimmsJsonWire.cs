using Platform.Core.Identity;

namespace Platform.GameHost.Games.Volta.Classic;

/// <summary>
/// The 313 page as the generation-B clients' Volta bundle speaks it (docs/cong/THIET-KE-VOLTA-DOI-B.md §2, §5 W1–W2; the bundle's code is the
/// same line for line on Go88 and Hitclub):
/// <list type="bullet">
/// <item>its one token is the lobby's socket signature (<c>sg_…</c>, the host's <c>GamePlayManager.token</c>): the <c>token</c> header of its
/// GETs and POSTs (T753/VoGameHTTPManager.ts:195-198, 283-289) and the <c>token</c> of its socket's URL (T607/RMCVoltaConfig.ts:16), its login
/// live as the card socket's is (<see cref="IIdentityService.AuthenticateSocketAsync"/>); one that stands for no live login is a 401;</item>
/// <item>an answer the host cannot give now is a 500: the page says "Đã có lỗi xảy ra" to a 500 and stays, but takes any status from 418 — a
/// 503 among them — for the game's maintenance and goes back to the lobby (T753/VoGameHTTPManager.ts:151-169).</item>
/// </list>
/// </summary>
internal sealed class VoltaClassicSimmsJsonWire(IIdentityService identity) : IVoltaClassicWire
{
    public Task<Session?> PlayerOfAsync(string token, CancellationToken cancellationToken) => identity.AuthenticateSocketAsync(token, cancellationToken);

    public int UnreadStatus => StatusCodes.Status500InternalServerError;
}
