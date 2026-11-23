using System.Globalization;

namespace Platform.Infrastructure.Lobby;

/// <summary>
/// The words of the automatic mails (News &amp; Mail lane, Phase 3; V487; the lead approved them 2026-11-23): a welcome to a new account, a
/// jackpot share paid, a big win. Plain text by the owner's rules for what a player reads: "tiền" in "đ" with "#,0" in vi-VN, never "xu"
/// nor "duyệt". A time is the business time zone's (the caller converts it — CLAUDE.md rule 14).
/// </summary>
public static class AutoMail
{
    private static readonly CultureInfo Vietnamese = CultureInfo.GetCultureInfo("vi-VN");

    /// <summary>The welcome to <paramref name="name"/>; <paramref name="domain"/> is the site's host in capitals (null: not configured).</summary>
    public static (string Title, string Content) Welcome(string name, string? domain) =>
        domain is null
            ? ("Chào mừng bạn", $"Chào {name}, cảm ơn bạn đã tham gia. Chúc bạn chơi vui vẻ!")
            : ($"Chào mừng bạn đến với {domain}", $"Chào {name}, cảm ơn bạn đã tham gia {domain}. Chúc bạn chơi vui vẻ!");

    /// <summary>A jackpot share paid: what the player got, from which game's jackpot (null: a code with no name), at the round numbered <paramref name="gn"/>.</summary>
    public static (string Title, string Content) Jackpot(long won, string? game, long gn) =>
        ("Chúc mừng bạn trúng hũ",
            $"Bạn nhận {Money(won)}đ từ hũ{(game is null ? string.Empty : " " + game)} (phiên #{gn.ToString(CultureInfo.InvariantCulture)}). Tiền đã vào tài khoản.");

    /// <summary>A big win: the round's net, its game's words as the history shows them, and when it ended in the business time zone.</summary>
    public static (string Title, string Content) BigWin(long net, string service, DateTime localAt) =>
        ("Chúc mừng bạn thắng lớn",
            $"Bạn vừa thắng {Money(net)}đ ở {service} lúc {localAt.ToString("HH:mm dd/MM", CultureInfo.InvariantCulture)}.");

    private static string Money(long amount) => amount.ToString("#,0", Vietnamese);
}
