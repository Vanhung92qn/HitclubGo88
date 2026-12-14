using System.Globalization;

namespace Platform.Core.Identity;

/// <summary>
/// The one source of the avatar URL the client reads (cmd 100 <c>a</c>, getAvatars). The client ships 20 avatars in its base bundle, and the
/// client release publishes them at a stable, origin-relative path (tools/client_release.py); the URL keeps the <c>avatar_NN</c> part, which
/// ChangeAvatarPopup.ts:148-151 rewrites when a player picks another. The path is a client contract (CLAUDE.md §2 — copied character for
/// character), so it lives HERE, used by both the game host (cmd 100, seat frames) and the Api (getAvatars) without drifting.
/// </summary>
public static class AvatarUrls
{
    /// <summary>How many avatars the client ships (ids 1..20).</summary>
    public const int Count = 20;

    /// <summary>The url of one avatar id (1..<see cref="Count"/>): <c>/rs/static/avatar/avatar_NN.png</c>.</summary>
    public static string Of(int avatarId) =>
        "/rs/static/avatar/avatar_" + avatarId.ToString("00", CultureInfo.InvariantCulture) + ".png";

    /// <summary>
    /// A player's avatar url: the one it chose (<paramref name="avatarId"/>, 1..<see cref="Count"/>) when it has one, else the default
    /// derived from its id — so a player with no choice never changes and needs no storage.
    /// </summary>
    public static string UrlFor(long playerId, short? avatarId = null) => Of(IdFor(playerId, avatarId));

    /// <summary>
    /// A player's avatar id (1..<see cref="Count"/>): the one it chose when it has one, else the default derived from its id — the index a
    /// bundle that names its avatars otherwise (the gen-B fish bundle's "AvatarN") turns into its own name.
    /// </summary>
    public static int IdFor(long playerId, short? avatarId = null) => avatarId is >= 1 and <= Count ? avatarId.Value : DefaultIdFor(playerId);

    /// <summary>The default avatar id of a player (1..<see cref="Count"/>), derived from its id.</summary>
    public static int DefaultIdFor(long playerId) => (int)(Math.Abs(playerId % Count) + 1);

    /// <summary>The 20 avatars, id and url, for the getAvatars catalog — ids 1..<see cref="Count"/> in order.</summary>
    public static IReadOnlyList<(int Id, string Url)> All { get; } =
        [.. Enumerable.Range(1, Count).Select(id => (id, Of(id)))];
}
