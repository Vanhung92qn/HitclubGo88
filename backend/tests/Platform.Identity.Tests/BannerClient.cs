using System.Globalization;

namespace Platform.Identity.Tests;

/// <summary>What the lobby does with a banner, ported line by line from the client (lobby/_restored_scripts/r001/BannerView.ts), so a
/// test can say which branch a command the server builds lands in — including the client's own traps.</summary>
internal static class BannerClient
{
    /// <summary>A branch of clickOnBanner (BannerView.ts:83-202); <see cref="Number"/> is the game id the branch reads (JS's unary +).</summary>
    public sealed record Click(string Branch, string? Url = null, double? Number = null);

    /// <summary>getBannerCb's sprite name (:312-325): the image file name's first 15 characters, unless url is set.</summary>
    public static string NameOf(string image, string? url) => string.IsNullOrEmpty(url) ? FileHead(image) : url;

    /// <summary>getBannerCb's drop (:322): the phone-activation picture of a player with a phone or more than 100 000 gold.</summary>
    public static bool Drops(string image, string phoneNumber, long gold) =>
        FileHead(image) == "banner_activate" && (phoneNumber.Length > 0 || gold > 100000);

    /// <summary>clickOnBanner on a sprite of <paramref name="name"/>.</summary>
    public static Click Of(string name)
    {
        if (name.Contains("*openurl*", StringComparison.Ordinal))
        {
            // JS's String.replace with a string pattern: the first occurrence only.
            var at = name.IndexOf("*openurl*", StringComparison.Ordinal);
            return new Click("openurl", name.Remove(at, "*openurl*".Length));
        }

        if (name.Contains("banner_phising", StringComparison.Ordinal))
        {
            return new Click("phising");
        }

        if (name.Contains("banner_idol", StringComparison.Ordinal))
        {
            return new Click("idol");
        }

        if (name.Contains("banner_gemwin", StringComparison.Ordinal))
        {
            return new Click("gemwin");
        }

        if (name.Length > 14)
        {
            if (name[..14].Contains("banner_cashout", StringComparison.Ordinal))
            {
                return new Click("cashout");
            }

            if (name.Contains("banner_activate", StringComparison.Ordinal))
            {
                return new Click("activate");
            }

            if (name.Contains("webview-crypto-transaction", StringComparison.Ordinal))
            {
                return new Click("crypto");
            }
        }

        if (name.Length > 11)
        {
            var head = name[..11];
            if (name.Contains("tabId=naprut", StringComparison.Ordinal) || head.Contains("banner_cash", StringComparison.Ordinal))
            {
                return new Click("deposit");
            }

            if (name.Contains("banner_mission", StringComparison.Ordinal))
            {
                return name.Split('_').Length >= 3 ? new Click("mission") : new Click("nothing");
            }

            if (head.Contains("banner_game", StringComparison.Ordinal))
            {
                return new Click("game", Number: JsNumber(name.Length > 14 ? Substr(name, 12, 2) : ""));
            }

            if (head.Contains("banner_slot", StringComparison.Ordinal))
            {
                return new Click("slot", Number: JsNumber(name.Length > 14 ? Substr(name, 12, 3) : ""));
            }

            if (head.Contains("banner_mini", StringComparison.Ordinal))
            {
                return new Click("mini", Number: JsNumber(name.Length > 14 ? Substr(name, 12, 3) : ""));
            }

            if (name.Contains("event_2thang9", StringComparison.Ordinal))
            {
                return new Click("event");
            }
        }

        return new Click("nothing");
    }

    // :315-321: after the last "/" (none: ""), cut to 15.
    private static string FileHead(string image)
    {
        var slash = image.LastIndexOf('/');
        var file = slash >= 0 ? image[(slash + 1)..] : "";
        return file.Length > 15 ? file[..15] : file;
    }

    // JS's substr(start, length): clipped to the string.
    private static string Substr(string s, int start, int length) => start >= s.Length ? "" : s.Substring(start, Math.Min(length, s.Length - start));

    // JS's unary + on a string: "" is 0, a decimal number its value, anything else NaN.
    private static double JsNumber(string s)
    {
        var t = s.Trim();
        return t.Length == 0 ? 0 : double.TryParse(t, NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var v) ? v : double.NaN;
    }
}
