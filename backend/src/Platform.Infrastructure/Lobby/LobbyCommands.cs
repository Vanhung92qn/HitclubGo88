using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using Platform.Infrastructure.Persistence;

namespace Platform.Infrastructure.Lobby;

/// <summary>
/// The operator's mail and news, for a command line — the worker's <c>lobby-mail</c> and <c>lobby-news</c>
/// (docs/VAN-HANH.md "Thư và tin tức"; docs/HOP-DONG-TAI-KHOAN-SANH.md §3). Each answers with ONE line of JSON on the
/// output, says what went wrong on the error stream, and exits with a code a script branches on — the codes of
/// <see cref="Games.GameCommands"/>, for the same reasons: 1 and 2 are Docker's and the worker's own.
/// </summary>
public static class LobbyCommands
{
    public const string MailName = "lobby-mail";
    public const string NewsName = "lobby-news";

    /// <summary>Done: the mail sent, the item published or retracted, the list read.</summary>
    public const int Done = 0;

    /// <summary>Refused: no player of that username, no news item in view of that id. Nothing was written.</summary>
    public const int Unknown = 3;

    /// <summary>Could not run: the arguments are not a command, or the database is out of reach.</summary>
    public const int CouldNotRun = 4;

    public const string MailUsage = $"usage: {MailName} <username> --by <name> --title <text> --content <text>";

    public const string NewsUsage =
        $"usage: {NewsName} publish --by <name> --title <text> --content <text> [--url <url>] | {NewsName} retract <id> --by <name> | {NewsName} list";

    private static readonly JsonSerializerOptions Compact = new() { WriteIndented = false, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>
    /// <c>lobby-mail &lt;username&gt; --by &lt;name&gt; --title &lt;text&gt; --content &lt;text&gt;</c>: one mail to one player, from
    /// "Hệ thống"; one line, <c>{"mail":…,"player":…,"username":"…"}</c>.
    /// </summary>
    /// <param name="arguments">What follows the command's name.</param>
    public static async Task<int> MailAsync(LobbyMailbox mailbox, string[] arguments, TextWriter output, TextWriter errors, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(mailbox);
        ArgumentNullException.ThrowIfNull(arguments);
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(errors);
        if (arguments is not [var username, .. var rest]
            || username.StartsWith("--", StringComparison.Ordinal)
            || !TryOptions(rest, ["--by", "--title", "--content"], [], out var options))
        {
            await errors.WriteLineAsync(MailUsage).ConfigureAwait(false);
            return CouldNotRun;
        }

        MailSending sent;
        try
        {
            sent = await mailbox.SendAsync(username, options["--title"], options["--content"], options["--by"], cancellationToken).ConfigureAwait(false);
        }
        catch (ArgumentException ex)
        {
            await errors.WriteLineAsync($"{MailName}: {ex.Message} Nothing was sent.").ConfigureAwait(false);
            return CouldNotRun;
        }
        catch (Exception ex)
        {
            await errors.WriteLineAsync($"{MailName} could not run, so the mail to {username} is NOT known to be sent: {DatabaseErrors.Describe(ex)}").ConfigureAwait(false);
            return CouldNotRun;
        }

        if (sent is not MailSending.Sent mail)
        {
            await errors.WriteLineAsync($"{MailName}: no player is named {username}; nothing was sent").ConfigureAwait(false);
            return Unknown;
        }

        await output.WriteLineAsync(new JsonObject
        {
            ["mail"] = mail.MailId,
            ["player"] = mail.PlayerId,
            ["username"] = username,
        }.ToJsonString(Compact)).ConfigureAwait(false);
        return Done;
    }

    /// <summary>
    /// <c>lobby-news publish --by … --title … --content … [--url …]</c> ⇒ <c>{"news":…}</c>; <c>lobby-news retract &lt;id&gt; --by …</c>
    /// ⇒ <c>{"news":…,"retracted":true}</c>; <c>lobby-news list</c> ⇒ <c>{"news":[{"id":…,"title":…,"published_at":…}…]}</c>, the
    /// items the players see, newest first.
    /// </summary>
    /// <param name="arguments">What follows the command's name.</param>
    public static async Task<int> NewsAsync(LobbyNews news, string[] arguments, TextWriter output, TextWriter errors, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(news);
        ArgumentNullException.ThrowIfNull(arguments);
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(errors);
        try
        {
            switch (arguments)
            {
                case ["publish", .. var rest] when TryOptions(rest, ["--by", "--title", "--content"], ["--url"], out var options):
                    var id = await news.PublishAsync(options["--title"], options["--content"], options.GetValueOrDefault("--url"), options["--by"], cancellationToken)
                        .ConfigureAwait(false);
                    await output.WriteLineAsync(new JsonObject { ["news"] = id }.ToJsonString(Compact)).ConfigureAwait(false);
                    return Done;

                case ["retract", var text, .. var rest] when TryId(text, out var newsId) && TryOptions(rest, ["--by"], [], out var options):
                    if (!await news.RetractAsync(newsId, options["--by"], cancellationToken).ConfigureAwait(false))
                    {
                        await errors.WriteLineAsync($"{NewsName}: no news item {newsId} is in view (none, or retracted already); nothing was changed")
                            .ConfigureAwait(false);
                        return Unknown;
                    }

                    await output.WriteLineAsync(new JsonObject { ["news"] = newsId, ["retracted"] = true }.ToJsonString(Compact)).ConfigureAwait(false);
                    return Done;

                case ["list"]:
                    var items = new JsonArray();
                    foreach (var item in await news.ReadShownAsync(cancellationToken).ConfigureAwait(false))
                    {
                        items.Add(new JsonObject
                        {
                            ["id"] = item.Id,
                            ["title"] = item.Title,
                            ["published_at"] = item.PublishedAt.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture),
                        });
                    }

                    await output.WriteLineAsync(new JsonObject { ["news"] = items }.ToJsonString(Compact)).ConfigureAwait(false);
                    return Done;

                default:
                    await errors.WriteLineAsync(NewsUsage).ConfigureAwait(false);
                    return CouldNotRun;
            }
        }
        catch (ArgumentException ex)
        {
            await errors.WriteLineAsync($"{NewsName}: {ex.Message} Nothing was changed.").ConfigureAwait(false);
            return CouldNotRun;
        }
        catch (Exception ex)
        {
            await errors.WriteLineAsync($"{NewsName} could not run, so nothing is known to have changed: {DatabaseErrors.Describe(ex)}").ConfigureAwait(false);
            return CouldNotRun;
        }
    }

    /// <summary>
    /// Each of <paramref name="required"/> once, each of <paramref name="optional"/> at most once, each with a value; nothing
    /// else. The values are checked by the services (their rows' own limits).
    /// </summary>
    private static bool TryOptions(string[] arguments, string[] required, string[] optional, out Dictionary<string, string> options)
    {
        options = new Dictionary<string, string>(StringComparer.Ordinal);
        for (var i = 0; i < arguments.Length; i += 2)
        {
            if (i + 1 >= arguments.Length
                || !(required.Contains(arguments[i]) || optional.Contains(arguments[i]))
                || !options.TryAdd(arguments[i], arguments[i + 1]))
            {
                return false;
            }
        }

        return required.All(options.ContainsKey);
    }

    private static bool TryId(string text, out long id) =>
        long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out id) && id > 0;
}
