using System.Collections.Frozen;
using System.Text.RegularExpressions;

namespace Platform.Infrastructure.Lobby;

/// <summary>
/// What a tap on a lobby banner does on the generation-B wire (Hitclub, Go88), as game.lobby_banner.tap stores it (V831). Each is a case of
/// the clients' own switch on <c>action.&lt;platform&gt;.gameid</c> ([H] T588/BannerActionHandler.ts:49-121 handleBannerAction, Go88's T588
/// the same file); <see cref="Tile"/> is its default case, which opens a tile of the lobby (:118-119, openGame).
/// </summary>
/// <remarks>
/// The numbers are the stored ones and never move. Left out, each for a reason the page repeats: <c>bannerfull</c> (:61-63) wants a whole
/// second configuration the profile does not send (<c>remotePopupBanner</c> and four images fetched by name, T614/PopupRemoteBanner.ts:53-70);
/// <c>news</c> (:94-96) reaches a button that always answers "Tính năng sắp ra mắt !" whatever is configured ([H] T639/HeaderUi.ts:258-266);
/// <c>otp</c> (:102-104) is hidden again by the lobby unless the player may still turn Telegram's OTP on (BannerController.ts:136-140);
/// <c>crypto</c> (:105-107) and <c>eventKdg1pecent</c> (:108-110) open deposit tabs and an event this line has not made.
/// </remarks>
public enum BannerTap : short
{
    /// <summary>Nothing happens (<c>none</c>, :100-101). What a banner does until the admin says otherwise.</summary>
    Nothing = 0,

    /// <summary>Leaves the game page for a link (<c>url</c>, :21-28 of execute; the argument is the link).</summary>
    Link = 1,

    /// <summary>Opens a tile of the lobby (the switch's default, :118-119; the argument is the tile's id).</summary>
    Tile = 2,

    /// <summary>The deposit popup (<c>popupnap</c>, :53-56), at the tab the profile names.</summary>
    Deposit = 3,

    /// <summary>The player's own card (<c>popupuserinfo</c>, :57-60), at its first tab.</summary>
    Account = 4,

    /// <summary>The inbox (<c>mailbox</c>, :85-87).</summary>
    Inbox = 5,

    /// <summary>The bet history (<c>lichsucuoc</c>, :82-84).</summary>
    BetHistory = 6,

    /// <summary>The jackpot hall (<c>sanhu</c>, :76-78).</summary>
    JackpotHall = 7,

    /// <summary>The safe (<c>ketsat</c>, :79-81).</summary>
    Safe = 8,

    /// <summary>Tài Xỉu's ranking race (<c>duatoptx</c>, :88-90), which opens Tài Xỉu itself.</summary>
    TaiXiuRace = 9,

    /// <summary>The events board (<c>events</c>, :70-72).</summary>
    Events = 10,

    /// <summary>The daily quests (<c>nhiemvuhangngay</c>, :67-69) — the client opens them for a player under the VIP money only.</summary>
    DailyQuests = 11,

    /// <summary>The standing quests (<c>nhiemvuchung</c>, :64-66) — the same VIP money applies.</summary>
    Quests = 12,

    /// <summary>The phone activation (<c>activephonenumber</c>, :73-75).</summary>
    PhoneActivation = 13,

    /// <summary>The support menu (<c>support247</c>, :91-93).</summary>
    Support = 14,

    /// <summary>The avatar's panel (<c>userinfo</c>, :97-99).</summary>
    Avatar = 15,

    /// <summary>The "download the app" popup (<c>downloadApp</c>, :115-117).</summary>
    DownloadApp = 16,

    /// <summary>The settings popup (<c>openPopupSetting</c>, :111-114), scrolled to the setting the argument names.</summary>
    Setting = 17,
}

/// <summary>
/// What a tap of each kind may carry, and what the clients can be asked to open (V831). Every list is closed: the admin host checks against
/// it before the table's CHECK, which keeps the shape alone.
/// </summary>
public static partial class BannerTapTargets
{
    /// <summary>The clients' <c>gameid</c> for each tap but <see cref="BannerTap.Tile"/>, whose name is the tile's own id.</summary>
    private static readonly FrozenDictionary<BannerTap, string> Commands = new Dictionary<BannerTap, string>
    {
        [BannerTap.Nothing] = "none",
        [BannerTap.Link] = "url",
        [BannerTap.Deposit] = "popupnap",
        [BannerTap.Account] = "popupuserinfo",
        [BannerTap.Inbox] = "mailbox",
        [BannerTap.BetHistory] = "lichsucuoc",
        [BannerTap.JackpotHall] = "sanhu",
        [BannerTap.Safe] = "ketsat",
        [BannerTap.TaiXiuRace] = "duatoptx",
        [BannerTap.Events] = "events",
        [BannerTap.DailyQuests] = "nhiemvuhangngay",
        [BannerTap.Quests] = "nhiemvuchung",
        [BannerTap.PhoneActivation] = "activephonenumber",
        [BannerTap.Support] = "support247",
        [BannerTap.Avatar] = "userinfo",
        [BannerTap.DownloadApp] = "downloadApp",
        [BannerTap.Setting] = "openPopupSetting",
    }.ToFrozenDictionary();

    /// <summary>
    /// The settings the popup can be scrolled to (T609/PopupSetting.ts:27-32, SETTING_KEY_*, both clients): the argument of
    /// <see cref="BannerTap.Setting"/>. The real sites' passcode banner sends the first.
    /// </summary>
    public static readonly FrozenSet<string> Settings =
        new[] { "passcode", "autoReady", "trustDevice", "blockPublicChat", "newSortMauBinh", "blockLoginWeb" }.ToFrozenSet(StringComparer.Ordinal);

    /// <summary>
    /// The tiles of the lobby a banner may open: every id BOTH clients' real lobby carries (the captures of 16/12 that
    /// <c>SimmsJsonLobby</c> serves, 76 of them, the same ids in each), less the twelve the profile's <c>gameremove</c> takes out and the one
    /// it marks coming soon — for those three reasons the lobby hides the banner itself, picture and all (BannerController.ts:136-140
    /// shouldHideBanner, which reads the resolved gameid as well as the banner's name). Platform.Api.Tests holds this list to those lobbies.
    /// </summary>
    public static readonly FrozenSet<string> Tiles = new[]
    {
        // Card and table games (vgcg_*), in the lobby's order.
        "vgcg_1", "vgcg_2", "vgcg_4", "vgcg_5", "vgcg_6", "vgcg_7", "vgcg_8", "vgcg_9", "vgcg_11", "vgcg_14", "vgcg_15", "vgcg_18",
        // Mini games and the games on the mini socket (vgmn_*, vgnb_*, mn_*, vgkn_*, vgld_*).
        "vgmn_88", "vgmn_89", "vgmn_97", "vgmn_98", "vgmn_99", "vgmn_100", "vgmn_101", "vgmn_108", "vgmn_199", "vgmn_202", "vgmn_203",
        "vgmn_206", "vgmn_221", "vgmn_224", "vgmn_230", "vgnb_1002", "mn_1005", "vgkn_1003", "vgld_1005",
        // Slots and single-player games (vgs_*, kts_*, ktf_*, ktc_*, ktmn_*, ktrng_*, gp-slot-*).
        "vgs_204", "vgs_218", "vgs_270", "kts_9697", "kts_9710", "kts_9775", "kts_9809", "kts_9831", "kts_9848", "kts_9906", "kts_9968",
        "kts_9985", "kts_9987", "kts_9988", "kts_9991", "kts_9998", "kts_9999", "ktf_1999", "ktc_7994", "ktmn_5998", "ktrng_3919", "ktrng_3932",
        "ktrng_3997", "ktrng_3998", "gp-slot-aztec",
        // Live tables and the pages that are not games of ours (sb_*, sbt_*, bop_*, lc*, qs_*).
        "lctp_baccarat_77779", "lctp_xocdia_77786", "lcvv_10011", "qs_txgo-101", "qs_xocdia-102", "sb_cockfight", "sb_volta", "sbt_1000",
        "sbt_1004", "bop_1",
    }.ToFrozenSet(StringComparer.Ordinal);

    /// <summary>
    /// What the EVENT POPUP's button can be asked to do (V834): its own switch is a smaller one than a banner's
    /// (T587/TabEventController.ts:70-128 onClickedContentBtn, both clients). <see cref="BannerTap.Nothing"/> leaves the button dead
    /// (<c>interactable</c> false, :129-139); <see cref="BannerTap.Deposit"/> is its <c>nap</c> case; <see cref="BannerTap.Tile"/> is its
    /// <c>game</c> case, which opens a tile exactly as a banner's default does (:124-125, onScrollBanner + onClickIConGame). Its other
    /// cases want a configuration this line does not send (<c>bannerfull</c>: T614/PopupRemoteBanner.ts) or a deposit tab the page does
    /// not offer; <c>rut</c> has no banner case to share, so it is left out of both.
    /// </summary>
    public static readonly FrozenSet<BannerTap> EventTaps = new[] { BannerTap.Nothing, BannerTap.Deposit, BannerTap.Tile }.ToFrozenSet();

    /// <summary>
    /// Why <paramref name="argument"/> cannot be the argument of <paramref name="tap"/> on an EVENT, or null: <see cref="Refusal"/>'s
    /// reasons, and <c>not_an_event_tap</c> for a tap the popup's button does not know (<see cref="EventTaps"/>).
    /// </summary>
    public static string? EventRefusal(BannerTap tap, string? argument) =>
        EventTaps.Contains(tap) ? Refusal(tap, argument) : "not_an_event_tap";

    /// <summary>
    /// What an event's button reads as <c>eventType</c>: the popup's own name for the tap, or "" when it does nothing. Its <c>gameid</c>
    /// is the tile's id, and nothing for the other two (<c>!eventType &amp;&amp; gameid</c> is what makes the client read it as the game
    /// case, :72).
    /// </summary>
    /// <exception cref="ArgumentException">A tap the popup's button does not know.</exception>
    public static string EventTypeOf(BannerTap tap) => tap switch
    {
        BannerTap.Nothing => "",
        BannerTap.Deposit => "nap",
        BannerTap.Tile => "game",
        _ => throw new ArgumentException($"The event popup's button cannot do the tap {tap}.", nameof(tap)),
    };

    /// <summary>The clients' <c>gameid</c> of a tap: the switch's case name, or for <see cref="BannerTap.Tile"/> the tile's id.</summary>
    /// <exception cref="ArgumentException">A tap no client knows, or a tile tap without its id.</exception>
    public static string GameIdOf(BannerTap tap, string? argument) =>
        tap == BannerTap.Tile
            ? argument ?? throw new ArgumentException("A banner that opens a lobby tile must name it.", nameof(argument))
            : Commands.TryGetValue(tap, out var command) ? command
            : throw new ArgumentException($"No generation-B client knows the banner tap {tap}.", nameof(tap));

    /// <summary>
    /// Why <paramref name="argument"/> cannot be the argument of <paramref name="tap"/>, or null: <c>bad_tap</c> (no such tap),
    /// <c>link_too_long</c> / <c>link_not_https</c>, <c>not_a_lobby_tile</c>, <c>not_a_setting</c>, <c>takes_no_argument</c>.
    /// </summary>
    public static string? Refusal(BannerTap tap, string? argument)
    {
        if (!Enum.IsDefined(tap))
        {
            return "bad_tap";
        }

        return tap switch
        {
            BannerTap.Link => argument is null ? "link_not_https" : BannerCommands.LinkRefusal(argument) is { } why ? "link_" + why : null,
            BannerTap.Tile => argument is not null && Tiles.Contains(argument) ? null : "not_a_lobby_tile",
            BannerTap.Setting => argument is not null && Settings.Contains(argument) ? null : "not_a_setting",
            _ => argument is null ? null : "takes_no_argument",
        };
    }

    /// <summary>
    /// The name a banner of <paramref name="id"/> carries on the wire (<c>namebanner</c>): the clients look for the sprite
    /// <c>banner_&lt;name&gt;</c> in their packed atlas and draw none when there is none, then the remote picture over it
    /// (BannerController.ts:94-122). The name is also matched against the lobby's coming-soon and removed lists (:136-140), which never hold
    /// one shaped like this.
    /// </summary>
    public static string NameOf(long id) => "admin" + id.ToString(System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>Whether <paramref name="name"/> is one <see cref="NameOf"/> builds.</summary>
    public static bool IsOwnName(string name) => OwnName().IsMatch(name);

    [GeneratedRegex(@"^admin[1-9][0-9]{0,18}\z", RegexOptions.CultureInvariant)]
    private static partial Regex OwnName();
}
