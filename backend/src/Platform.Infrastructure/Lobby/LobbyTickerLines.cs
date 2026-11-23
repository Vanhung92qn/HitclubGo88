using Platform.Infrastructure.Hosting;

namespace Platform.Infrastructure.Lobby;

/// <summary>
/// How the lobby ticker is read (News &amp; Mail lane, "Notify"). <see cref="Period"/> is bound from <c>LobbyTicker:*</c>;
/// <see cref="Domain"/> comes from <c>Platform:PublicOrigin</c> alone (<see cref="LobbyTickerLines.DomainOf"/>), never from here.
/// </summary>
public sealed record LobbyTickerOptions
{
    /// <summary>How often a game host reads the admin's lines and, when they changed, pushes them to every lobby (cmd 104).</summary>
    public TimeSpan Period { get; init; } = TimeSpan.FromSeconds(15);

    /// <summary>The site's host, upper-case, put in place of <see cref="LobbyTickerLines.DomainToken"/>; null when it is not configured.</summary>
    public string? Domain { get; init; }
}

/// <summary>
/// The lobby ticker's lines (cmd 104 <c>bcm</c>; the owner, 2026-11-23: announcements only, no win lines). The admin writes them
/// (game.lobby_notify_line, V483); <see cref="DomainToken"/> in a line becomes the site's host, upper-case, when a line is shown — so
/// the stored words never hold a domain and a new one changes every line. This is the ONE rule for a line: the admin host checks a line
/// with it before saving, the game hosts with it before showing (a line saved under a shorter domain may be too long under a new one).
/// </summary>
/// <remarks>
/// The client draws what it is sent as it comes (LobbyViewController.ts:1942-1969 rotates <c>bcm</c> every 5 s, its index wrapping on the
/// current length; FloatStringCmp.ts:55-56 draws nothing for a missing or empty line), so the count may change at any time. It finds a
/// domain on its own only from its <c>lp_domain</c>, which this deployment sets to "/" — a line is drawn as one plain label.
/// </remarks>
public static class LobbyTickerLines
{
    /// <summary>The placeholder the admin writes for the site's host (any case), as the owner wrote it.</summary>
    public const string DomainToken = "DOMAIN.COM";

    /// <summary>Lines at the most, stored and shown.</summary>
    public const int MostLines = 10;

    /// <summary>A line's length at the most, as written and as shown: the bar fades a line in and out, it does not scroll it.</summary>
    public const int MostLength = 100;

    /// <summary>
    /// The host of <c>Platform:PublicOrigin</c>, upper-case (the owner's choice), read by the one parser every host shares
    /// (<see cref="PublicOrigin"/>); null when it is not set. A value that is set but malformed throws: the host refuses to start, as the Api does.
    /// </summary>
    public static string? DomainOf(string? configured) =>
        string.IsNullOrEmpty(configured) ? null : PublicOrigin.Parse(configured).Host.ToUpperInvariant();

    /// <summary>The line as a player reads it: <see cref="DomainToken"/> (any case) as <paramref name="domain"/>; null when it names the domain and there is none.</summary>
    public static string? Render(string text, string? domain)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (!text.Contains(DomainToken, StringComparison.OrdinalIgnoreCase))
        {
            return text;
        }

        return domain is null ? null : text.Replace(DomainToken, domain, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Why a (trimmed) line cannot be shown, or null: <c>empty</c>; <c>not_plain</c> (a control character, or one outside the BMP — an
    /// emoji); <c>too_long</c> (over <see cref="MostLength"/> as written or as shown); <c>no_domain</c> (it names the domain, none is set).
    /// </summary>
    public static string? RefusalOf(string text, string? domain)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (text.Length == 0)
        {
            return "empty";
        }

        foreach (var c in text)
        {
            if (char.IsControl(c) || char.IsSurrogate(c))
            {
                return "not_plain";
            }
        }

        if (text.Length > MostLength)
        {
            return "too_long";
        }

        if (Render(text, domain) is not { } shown)
        {
            return "no_domain";
        }

        return shown.Length > MostLength ? "too_long" : null;
    }

    /// <summary>The lines to show, in their order: each trimmed and rendered; one that cannot be shown is left out; at most <see cref="MostLines"/>.</summary>
    public static IReadOnlyList<string> Build(IReadOnlyList<string> lines, string? domain)
    {
        ArgumentNullException.ThrowIfNull(lines);
        var shown = new List<string>(Math.Min(lines.Count, MostLines));
        foreach (var line in lines)
        {
            if (shown.Count >= MostLines)
            {
                break;
            }

            var text = line.Trim(' ');
            if (RefusalOf(text, domain) is null)
            {
                shown.Add(Render(text, domain)!);
            }
        }

        return shown;
    }
}
