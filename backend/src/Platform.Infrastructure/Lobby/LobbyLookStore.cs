using System.Text.RegularExpressions;
using Npgsql;

namespace Platform.Infrastructure.Lobby;

/// <summary>
/// How a generation-B portal's lobby is dressed and where its support menu leads, as the admin set it (V830). A link is null while unset.
/// </summary>
/// <param name="Season">The clients' ThemeType (T607/RMCThemeConfig.ts:3-12): 0 none, 1 Euro, 2 New Year, 3 Noel, 4 World Cup, 5 30/4, 6 Mid-Autumn, 7 Halloween.</param>
/// <param name="LiveChat">What the lobby's and the login screen's live-chat buttons open.</param>
/// <param name="Hotlines">The hotline popup's numbers, separated by commas.</param>
/// <param name="Telegram">The Telegram button of the lobby's "Cộng đồng".</param>
/// <param name="Facebook">The Facebook button beside it.</param>
public sealed record LobbyLook(short Season, string? LiveChat, string? Hotlines, string? Telegram, string? Facebook)
{
    /// <summary>The look nobody set: Noel, as both real sites sent it when the lobby was made (16/12), and no link.</summary>
    public static readonly LobbyLook Default = new(3, null, null, null, null);
}

/// <summary>What the admin may set of the look (V830); the table's CHECKs say the same.</summary>
public static partial class LobbyLookRules
{
    /// <summary>The clients' first and last season.</summary>
    public const short LeastSeason = 0;

    /// <inheritdoc cref="LeastSeason" />
    public const short MostSeason = 7;

    /// <summary>Numbers of the hotline popup at the most.</summary>
    public const int MostHotlines = 5;

    // The lobby's live-chat button writes the player's session id in its place (T589/LobbyViewController.ts, onClickLiveChat).
    private const string SessionSlot = "[SESSION]";

    /// <summary>Why <paramref name="link"/> cannot be one of the four, or null: <c>too_long</c>, <c>not_https</c> (a banner's rule), <c>session</c>: it asks for the player's login.</summary>
    public static string? LinkRefusal(string link) =>
        BannerCommands.LinkRefusal(link) ?? (link.Contains(SessionSlot, StringComparison.Ordinal) ? "session" : null);

    /// <summary>
    /// The numbers written in <paramref name="written"/>, one a line or separated by commas, as the table keeps them; null when there is none,
    /// or when one of them is no number (<paramref name="refused"/>) or they are more than <see cref="MostHotlines"/>.
    /// </summary>
    public static string? HotlinesOf(string? written, out bool refused)
    {
        var numbers = (written ?? "")
            .Split([',', ';', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(number => number.Replace(" ", "", StringComparison.Ordinal).Replace("-", "", StringComparison.Ordinal))
            .ToList();
        refused = numbers.Count > MostHotlines || numbers.Any(number => !Number().IsMatch(number));
        return refused || numbers.Count == 0 ? null : string.Join(',', numbers);
    }

    [GeneratedRegex(@"^\+?[0-9][0-9.]{4,17}[0-9]\z", RegexOptions.CultureInvariant)]
    private static partial Regex Number();
}

/// <summary>The look as the Api reads it (V830; connected as platform_app, which only reads the table).</summary>
public sealed class LobbyLookStore(NpgsqlDataSource dataSource)
{
    /// <summary>The look now.</summary>
    /// <exception cref="InvalidOperationException">The table lost its one row.</exception>
    public async Task<LobbyLook> ReadAsync(CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            "SELECT season, live_chat_url, hotlines, telegram_url, facebook_url FROM game.lobby_look WHERE id = 1");
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false)
            ? new LobbyLook(reader.GetInt16(0), Text(1), Text(2), Text(3), Text(4))
            : throw new InvalidOperationException("game.lobby_look has no row.");

        string? Text(int column) => reader.IsDBNull(column) ? null : reader.GetString(column);
    }
}
