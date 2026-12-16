using Platform.Core.Identity;
using Platform.GameHost.Games.Cc30;

namespace Platform.GameHost.Realtime.Dialects;

/// <summary>
/// The cc30 door as the generation-B clients' Ktek bundles use it (Xì Dách 7994, docs/cong/THIET-KE-XI-DACH-DOI-B.md §2.1, §8.2): the
/// lobby writes localStorage <c>user_token</c> from its login's <c>token</c> before it opens the game (scripts/T070/BaseScene.ts:561-563,
/// T606/GamePlayManager.ts:547-548 of Go88) — the socket signature (<c>sg_…</c>, docs/cong/go88/HOP-DONG-DANG-NHAP.md) —, the bundle's
/// token login answers it back as it came, and the socket and every request and popup name it: checked as the card socket checks it. It
/// lives as long as its login: never renewed.
/// </summary>
internal sealed class SimmsJsonCc30Dialect(IIdentityService identity) : ICc30Dialect
{
    public bool RenewsToken => false;

    public Task<Session?> AuthenticateAsync(string token, CancellationToken cancellationToken) =>
        identity.AuthenticateSocketAsync(token, cancellationToken);
}
