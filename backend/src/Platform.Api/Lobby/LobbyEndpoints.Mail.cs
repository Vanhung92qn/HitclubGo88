using System.Globalization;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Primitives;
using Platform.Core.Identity;
using Platform.Infrastructure.Lobby;

namespace Platform.Api.Lobby;

/// <summary>
/// The mail popup (docs/HOP-DONG-TAI-KHOAN-SANH.md §3): the player's inbox, a mail read or deleted, and the news — over
/// services.sa like the rest of the lobby, for the player of the access token only. Mail and news are written by a person
/// (<see cref="LobbyMailbox"/>, <see cref="LobbyNews"/>).
/// </summary>
public static partial class LobbyEndpoints
{
    /// <summary>A mail the player no longer has (deleted from another tab): the client toasts it (MessageItemView.ts:65, 80).</summary>
    internal const string NoSuchMail = "Không tìm thấy thư.";

    /// <summary>
    /// MessagePopup.ts:147-180: <c>data.unread</c> becomes the bell's count; <c>data.items[]</c> of {sendTime — MILLISECONDS
    /// (<c>new Date(x)</c>), title, content, sender, id, read}, an item made for each.
    /// </summary>
    private static async Task<object> InboxAsync(Session session, LobbyMailbox mailbox, CancellationToken cancellationToken)
    {
        var inbox = await mailbox.ReadInboxAsync(session.PlayerId, cancellationToken);
        return new Reply<InboxData>(0, new InboxData(
            [.. inbox.Mails.Select(mail => new MailData(mail.SentAt.ToUnixTimeMilliseconds(), mail.Title, mail.Content, mail.Sender, mail.Id, mail.Read))],
            inbox.Unread));
    }

    /// <summary>MessageItemView.ts:56-66: status 0 shows the mail read and takes one from the bell; another toasts its message.</summary>
    private static async Task<object> ReadMailAsync(HttpContext http, Session session, LobbyMailbox mailbox)
    {
        if (ParseId(http.Request.Query["id"]) is not { } id)
        {
            return Refused(IdentityMessages.Unsupported);
        }

        return await mailbox.MarkReadAsync(session.PlayerId, id, http.RequestAborted) ? Succeeded() : Refused(NoSuchMail);
    }

    /// <summary>MessageItemView.ts:68-86: status 0 hides the mail; another toasts its message.</summary>
    private static async Task<object> DeleteMailAsync(HttpContext http, Session session, LobbyMailbox mailbox)
    {
        if (ParseId(http.Request.Query["id"]) is not { } id)
        {
            return Refused(IdentityMessages.Unsupported);
        }

        return await mailbox.DeleteAsync(session.PlayerId, id, http.RequestAborted) ? Succeeded() : Refused(NoSuchMail);
    }

    /// <summary>
    /// MessagePopup.ts:112-145: <c>data.items[]</c> of {title, content, url, createdTime — MILLISECONDS}, at most
    /// <see cref="LobbyNews.ShownAtMost"/>. The player has seen the news from now on: what is published later is new to it.
    /// </summary>
    private static async Task<object> NewsAsync(HttpContext http, Session session, LobbyNews news)
    {
        // The client asks for type 2 alone (GameConfigManager.ts:656-659): no other list is ours.
        if (!StringValues.Equals(http.Request.Query["type"], "2"))
        {
            return new Reply<NewsData>(0, new NewsData([]));
        }

        var items = await news.ReadForPlayerAsync(session.PlayerId, http.RequestAborted);
        return new Reply<NewsData>(0, new NewsData(
            [.. items.Select(item => new NewsItemData(item.Title, item.Content, item.Url, item.PublishedAt.ToUnixTimeMilliseconds()))]));
    }

    /// <summary>A mail's id as the client puts it in the URL (MessageItemView.ts: "%messageID%"): one value of digits, above 0.</summary>
    private static long? ParseId(StringValues values) =>
        values.Count == 1
        && values[0] is { Length: >= 1 and <= 18 } text
        && text.All(char.IsAsciiDigit)
        && long.Parse(text, NumberStyles.None, CultureInfo.InvariantCulture) is > 0 and var id
            ? id
            : null;

    private static Reply<EmptyData> Succeeded() => new(0, new EmptyData());

    private static Reply<MessageData> Refused(string message) => new(1, new MessageData(message));

    private sealed record InboxData(
        [property: JsonPropertyName("items")] IReadOnlyList<MailData> Items,
        [property: JsonPropertyName("unread")] int Unread);

    private sealed record MailData(
        [property: JsonPropertyName("sendTime")] long SendTime,
        [property: JsonPropertyName("title")] string Title,
        [property: JsonPropertyName("content")] string Content,
        [property: JsonPropertyName("sender")] string Sender,
        [property: JsonPropertyName("id")] long Id,
        [property: JsonPropertyName("read")] bool Read);

    private sealed record NewsData([property: JsonPropertyName("items")] IReadOnlyList<NewsItemData> Items);

    private sealed record NewsItemData(
        [property: JsonPropertyName("title")] string Title,
        [property: JsonPropertyName("content")] string Content,
        [property: JsonPropertyName("url")] string Url,
        [property: JsonPropertyName("createdTime")] long CreatedTime);

    /// <summary>A success the client reads no field of: <c>{}</c>.</summary>
    private sealed record EmptyData;
}
