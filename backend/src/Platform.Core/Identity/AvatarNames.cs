using System.Globalization;

namespace Platform.Core.Identity;

/// <summary>
/// The avatar names the generation-B clients (Hitclub, Go88) read: the frame names of their shared atlas, <c>"Avatar0"</c> ..
/// <c>"Avatar59"</c>. The picker instantiates one cell per frame and sends the frame's name back as <c>avatar</c>
/// (T627/PopupUserAvarta.ts:16-23, T626/IconAvarta.ts:23-28), and every seat frame of the round's games spells it the same way
/// (BatMonFrames.Avatar, TamHoaFrames.Avatar, BauCuaBonusFrames.Avatar, BanCaHaiThanFrames.Avatar). Stored as an id 1..<see cref="Count"/>
/// in <c>identity.player.avatar_id</c> (V820), so the name on the wire is always <c>id − 1</c>.
/// <para>
/// This is a client contract (CLAUDE.md §2 — copied character for character), so it lives here, used by the Api (the profile popup's
/// update-info, the login reply) and by the game host (cmd 100's <c>a</c>) without drifting. Sunwin's catalogue of twenty URLs is
/// <see cref="AvatarUrls"/>: another wire, another spelling.
/// </para>
/// </summary>
public static class AvatarNames
{
    /// <summary>How many frames the clients' atlas holds (ids 1..60, frames Avatar0..Avatar59).</summary>
    public const int Count = 60;

    /// <summary>The prefix of every frame's name.</summary>
    private const string Prefix = "Avatar";

    /// <summary>The frame name of a stored avatar id (1..<see cref="Count"/>); <c>"Avatar0"</c> for anything out of range.</summary>
    public static string Of(int avatarId) =>
        Prefix + (avatarId is >= 1 and <= Count ? avatarId - 1 : 0).ToString(CultureInfo.InvariantCulture);

    /// <summary>
    /// What cmd 100's <c>a</c> and the login reply's <c>avatar</c> carry for a player: the frame it picked, or <c>""</c> when it
    /// picked none. Empty keeps what the page already does — the avatar it remembers in localStorage, else <c>"Avatar0"</c>
    /// (BS:319-328) — so a player who never picked sees no change.
    /// </summary>
    public static string Wire(short? avatarId) => avatarId is { } id && id is >= 1 and <= Count ? Of(id) : "";

    /// <summary>
    /// The avatar id a seat frame of the generation-B games shows for a player (1..<see cref="Count"/>): the one it picked, else the
    /// default <see cref="AvatarUrls.DefaultIdFor"/> gives its id — the same default those seats had before anyone could pick, so a
    /// player who never picked never changes face.
    /// </summary>
    public static int IdFor(long playerId, short? avatarId) =>
        avatarId is { } id && id is >= 1 and <= Count ? id : AvatarUrls.DefaultIdFor(playerId);

    /// <summary>
    /// The id to store for a frame name the picker sent, or null when it names no frame of the atlas: the name must be
    /// <c>"Avatar"</c> and a number 0..<see cref="Count"/>−1, with no sign, no padding and no spaces.
    /// </summary>
    public static short? IdOf(string? name)
    {
        if (name is null || !name.StartsWith(Prefix, StringComparison.Ordinal))
        {
            return null;
        }

        var digits = name.AsSpan(Prefix.Length);
        if (digits.Length is 0 or > 2 || (digits.Length == 2 && digits[0] == '0'))
        {
            return null;
        }

        foreach (var digit in digits)
        {
            if (digit is < '0' or > '9')
            {
                return null;
            }
        }

        var frame = int.Parse(digits, NumberStyles.None, CultureInfo.InvariantCulture);
        return frame < Count ? (short)(frame + 1) : null;
    }
}
