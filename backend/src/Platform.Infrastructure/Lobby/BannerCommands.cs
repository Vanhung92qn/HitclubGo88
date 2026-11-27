using System.Collections.Frozen;
using System.Globalization;
using System.Text.RegularExpressions;

namespace Platform.Infrastructure.Lobby;

/// <summary>What a click on a banner does, as game.lobby_banner.action stores it (V530).</summary>
public enum BannerAction : short
{
    Nothing = 0,
    Link = 1,
    Game = 2,
    Deposit = 3,
    Withdrawal = 4,
    PhoneActivation = 5,
}

/// <summary>
/// How a banner speaks to the client (V530; the owner 2026-11-27). fetchBanner sends <c>{image, url}</c>; the client names the picture's
/// sprite <c>url || </c>(the image file name's first 15 characters) and a click reads that NAME as its command (BannerView.ts:303-338,
/// 83-202). The commands are built here from the stored structure, never stored as strings, because the client reads them by prefix and
/// LENGTH: "banner_cashout" (14) fails its <c>length &gt; 14</c> and falls to the deposit (:134-138, :151-154), "banner_game_08" (14) reads
/// game "" (:165-169) — so the withdrawal is "banner_cashout_" and a game "banner_game_NN_".
/// </summary>
/// <remarks>
/// The phone-activation banner is the one the client may drop: when the image's file name starts "banner_activate" and the player has a
/// phone or more than 100 000 gold (:319-324). Its picture is therefore served under a name with that prefix (<see cref="FileNameOf"/>).
/// A game opens only through the lobby's playGame, which the full-screen games' icons use (FullScreenGameItemView.ts:61-68); the mini games
/// open otherwise (MiniSlotGameItemView.ts:86-91, TaiXiuGameItemView.ts:92-97), so the page offers full-screen games only.
/// </remarks>
public static partial class BannerCommands
{
    /// <summary>A link's length at the most, as ck_lobby_banner_link and ck_lobby_support_*.</summary>
    public const int MostLinkLength = 500;

    /// <summary>The prefix the client strips to open a link (BannerView.ts:87-93; web: window.location.href, the game page is left).</summary>
    public const string OpenUrl = "*openurl*";

    /// <summary>The command of a deposit: "banner_cash…" of 12 characters or more (:151-154).</summary>
    public const string Deposit = "banner_cashin";

    /// <summary>The command of a withdrawal: "banner_cashout" with one more character, for <c>length &gt; 14</c> (:134-138).</summary>
    public const string Withdrawal = "banner_cashout_";

    /// <summary>The command of the phone activation (:140-145), and the prefix of its picture's file name (:319-324).</summary>
    public const string PhoneActivation = "banner_activate";

    /// <summary>The games a banner opens: 1..99 in two digits ("banner_game_NN_", :161-173), 100..999 in three ("banner_slot_NNN", :174-186).</summary>
    public const int LeastGame = 1;

    public const int MostGame = 999;

    /// <summary>
    /// The games a banner may open: the lobby's icons that open through playGame — the FullScreenGameItemView ones of deploy/client/
    /// available-games.json (ico-game-pack/data/prefabs/ico_*.prefab). Its other five open as mini games (Tài Xỉu 100: TaiXiuGameItemView;
    /// 199, 202, 206, 219: MiniSlotGameItemView), where playGame would load the wrong scene, and are left out.
    /// </summary>
    public static readonly FrozenSet<int> LobbyGames = new[]
    {
        1, 2, 4, 5, 6, 7, 8, 9, 12, 13, 14, 16, 204, 205, 217, 218, 250, 251, 252, 253, 254, 255, 300, 302, 303, 305, 306, 311, 313, 316, 317,
        320, 321, 322, 323, 324, 325, 326, 327, 328, 329, 330, 332, 333, 400, 402, 404, 407, 408, 411, 412, 415, 418, 420, 421, 422, 426,
        427, 429, 431, 432, 433, 435, 501, 504, 506, 507, 508,
    }.ToFrozenSet();

    /// <summary>The hash's hex digits a file name carries (64 bits: with the id it names one picture).</summary>
    public const int HashDigits = 16;

    /// <summary>The click command of a banner: what fetchBanner sends as <c>url</c>.</summary>
    /// <exception cref="ArgumentException">A link or game the stored banner cannot have (the table's CHECKs refuse them).</exception>
    public static string CommandOf(BannerAction action, string? link, int? gameId) => action switch
    {
        BannerAction.Nothing => "",
        BannerAction.Link when link is not null && LinkRefusal(link) is null => OpenUrl + link,
        BannerAction.Game when gameId is >= LeastGame and <= 99 => string.Create(CultureInfo.InvariantCulture, $"banner_game_{gameId:00}_"),
        BannerAction.Game when gameId is >= 100 and <= MostGame => string.Create(CultureInfo.InvariantCulture, $"banner_slot_{gameId:000}"),
        BannerAction.Deposit => Deposit,
        BannerAction.Withdrawal => Withdrawal,
        BannerAction.PhoneActivation => PhoneActivation,
        _ => throw new ArgumentException($"A banner of action {action} with link {link is not null} and game {gameId} cannot be shown.", nameof(action)),
    };

    /// <summary>
    /// The file name a banner's picture is served under: <c>[banner_activate-]&lt;id&gt;-&lt;hash&gt;.png|jpg</c> — the extension because the
    /// client's loader picks its parser by it, the hash so a new picture is a new URL (each URL is cached for good).
    /// </summary>
    public static string FileNameOf(long id, ReadOnlySpan<byte> hash, BannerImageType type, BannerAction action) =>
        string.Create(
            CultureInfo.InvariantCulture,
            $"{(action == BannerAction.PhoneActivation ? PhoneActivation + "-" : "")}{id}-{Convert.ToHexStringLower(hash)[..HashDigits]}.{(type == BannerImageType.Png ? "png" : "jpg")}");

    /// <summary>
    /// The banner id, hash prefix and kind a file name names, or null when it is not one <see cref="FileNameOf"/> builds (the prefix, when present,
    /// is not checked against the banner's action: the id and hash alone name the picture).
    /// </summary>
    public static (long Id, string Hash, BannerImageType Type)? ReadFileName(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        var match = FileName().Match(name);
        if (!match.Success || !long.TryParse(match.Groups["id"].ValueSpan, NumberStyles.None, CultureInfo.InvariantCulture, out var id) || id <= 0)
        {
            return null;
        }

        return (id, match.Groups["hash"].Value, match.Groups["ext"].ValueSpan.SequenceEqual("png") ? BannerImageType.Png : BannerImageType.Jpeg);
    }

    /// <summary>
    /// Why <paramref name="link"/> cannot be a banner's or a support link, or null: <c>too_long</c> past <see cref="MostLinkLength"/>, <c>not_https</c>
    /// otherwise when it is not https, a host and printable ASCII — the regular expression of ck_lobby_banner_link, anchored at the very end.
    /// </summary>
    public static string? LinkRefusal(string link)
    {
        ArgumentNullException.ThrowIfNull(link);
        if (link.Length > MostLinkLength)
        {
            return "too_long";
        }

        return Link().IsMatch(link) ? null : "not_https";
    }

    // \z, never $: .NET's $ also matches before a final new line, which the table refuses.
    [GeneratedRegex(@"^https://[A-Za-z0-9.-]+(:[0-9]{1,5})?([/?#][!-~]*)?\z", RegexOptions.CultureInvariant)]
    private static partial Regex Link();

    [GeneratedRegex(@"^(banner_activate-)?(?<id>[1-9][0-9]{0,18})-(?<hash>[0-9a-f]{16})\.(?<ext>png|jpg)\z", RegexOptions.CultureInvariant)]
    private static partial Regex FileName();
}
