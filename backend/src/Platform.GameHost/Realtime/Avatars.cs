using Platform.Core.Identity;

namespace Platform.GameHost.Realtime;

/// <summary>
/// The avatar URL of cmd 100 (<c>a</c>) and the seat frames. The formula and the path are <see cref="AvatarUrls"/>'s (the one source for
/// the client contract, shared with the Api's getAvatars): this is the game host's face of it.
/// </summary>
internal static class Avatars
{
    public const int Count = AvatarUrls.Count;

    /// <summary>
    /// A player's avatar url: the one it chose (<paramref name="avatarId"/>, from its <see cref="Session.AvatarId"/>) when it has one, else
    /// the default derived from its id.
    /// </summary>
    public static string UrlFor(long playerId, short? avatarId = null) => AvatarUrls.UrlFor(playerId, avatarId);

    /// <summary>
    /// The same for the generation-B clients, which draw a frame of their own atlas (<see cref="AvatarNames"/>) and take nothing else for a
    /// face: a name without "Avatar" draws one at random, and "" the first of the atlas for everybody.
    /// </summary>
    public static string NameFor(long playerId, short? avatarId = null) => AvatarNames.Of(AvatarNames.IdFor(playerId, avatarId));
}
