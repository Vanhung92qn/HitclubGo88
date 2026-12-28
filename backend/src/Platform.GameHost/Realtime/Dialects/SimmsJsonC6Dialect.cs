using Platform.Core.Identity;
using Platform.GameHost.Games.C6;
using Platform.Infrastructure.Hosting;

namespace Platform.GameHost.Realtime.Dialects;

/// <summary>
/// The C6 door as the generation-B clients use it (Kho Báu Aztec, docs/cong/go88/HOP-DONG-AZTEC.md §2): the lobby writes
/// localStorage <c>user_token</c> from its login's <c>token</c> before it opens the game (scripts/T070/BaseScene.ts:561-563
/// of Go88, Hitclub's the same) — the socket signature (<c>sg_…</c>, docs/cong/go88/HOP-DONG-DANG-NHAP.md) — and the C6
/// bundle reads it straight out of there (T837/C6_SettingsRepository.ts:28-31) and sends it as <c>x-token</c> on every call
/// and in its socket's <c>connect</c>. Checked exactly as the card socket and the cc30 door check it, and never renewed: it
/// lives as long as its login.
/// </summary>
internal sealed class SimmsJsonC6Dialect(IIdentityService identity) : IC6Dialect
{
    private static readonly PortalGames Own = WireDialects.GamesOf(WireDialect.SimmsJson);

    public bool Serves(short gameId) => Own.Serves(gameId);

    public Task<Session?> AuthenticateAsync(string token, CancellationToken cancellationToken) =>
        identity.AuthenticateSocketAsync(token, cancellationToken);
}
