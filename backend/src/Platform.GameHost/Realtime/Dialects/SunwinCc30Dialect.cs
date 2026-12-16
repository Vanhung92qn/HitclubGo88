using Platform.Core.Identity;
using Platform.GameHost.Games.Cc30;

namespace Platform.GameHost.Realtime.Dialects;

/// <summary>
/// The cc30 door as Sunwin's cc30 bundles use it (docs/HOP-DONG-SICBO.md §2–3): every token they name is the access token the lobby was given
/// at its login (<c>at_…</c>, localStorage <c>user_token</c>), which lives 15 minutes — so a socket's is renewed while its login lives
/// (<see cref="Cc30Tokens"/>, the owner's "Gia hạn như live", 2026-10-13). Its socket serves every cc30 game the host composes: Sunwin's
/// client plays them all.
/// </summary>
internal sealed class SunwinCc30Dialect(IIdentityService identity) : ICc30Dialect
{
    public bool RenewsToken => true;

    public bool Serves(short gameId) => true;

    public Task<Session?> AuthenticateAsync(string token, CancellationToken cancellationToken) =>
        identity.AuthenticateAccessTokenAsync(token, cancellationToken);
}
