using System.Globalization;

namespace Platform.GameHost.Realtime;

/// <summary>
/// The avatar URL of cmd 100 (<c>a</c>). The client ships 20 avatars (base bundle, data/sprites/avatar/avatar_01..20)
/// but never picks one itself; the client release publishes them at a stable path (tools/client_release.py). The URL is
/// origin-relative — the engine resolves it against the page — and keeps "avatar_NN": ChangeAvatarPopup.ts:148-151
/// rewrites that part when a player picks another one.
/// </summary>
internal static class Avatars
{
    public const int Count = 20;

    /// <summary>A player's default: derived from its id, so it never changes and needs no storage.</summary>
    public static string UrlFor(long playerId) =>
        "/rs/static/avatar/avatar_" + (Math.Abs(playerId % Count) + 1).ToString("00", CultureInfo.InvariantCulture) + ".png";
}
