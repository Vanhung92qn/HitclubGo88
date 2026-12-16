using Platform.Core.Identity;
using Platform.GameHost.Games.Cc30;
using Platform.Infrastructure.Hosting;

namespace Platform.GameHost.Realtime.Dialects;

/// <summary>
/// The cc30 door as the generation-B clients' Ktek bundles use it (Xì Dách 7994, docs/cong/THIET-KE-XI-DACH-DOI-B.md §2.1, §8.2): the
/// lobby writes localStorage <c>user_token</c> from its login's <c>token</c> before it opens the game (scripts/T070/BaseScene.ts:561-563,
/// T606/GamePlayManager.ts:547-548 of Go88) — the socket signature (<c>sg_…</c>, docs/cong/go88/HOP-DONG-DANG-NHAP.md) —, the bundle's
/// token login answers it back as it came, and the socket and every request and popup name it: checked as the card socket checks it. It
/// lives as long as its login: never renewed. Its socket serves the portal's own cc30 games alone (<see cref="WireDialects.GamesOf"/>: Xì
/// Dách 2422) — never the cc30 games the host composes for the line (Sicbo, Baccarat, Xì Hoàng Gia…), which the generation-B clients do not
/// play: on this origin /socket.io/ reaches the door (deploy/portal/Caddyfile, @genbCc30Socket), and a newly built database may have their
/// switches open.
/// </summary>
internal sealed class SimmsJsonCc30Dialect(IIdentityService identity) : ICc30Dialect
{
    private static readonly PortalGames Own = WireDialects.GamesOf(WireDialect.SimmsJson);

    public bool RenewsToken => false;

    public bool Serves(short gameId) => Own.Serves(gameId);

    public Task<Session?> AuthenticateAsync(string token, CancellationToken cancellationToken) =>
        identity.AuthenticateSocketAsync(token, cancellationToken);
}
