using System.Globalization;
using Platform.Core.Identity;
using Platform.Core.Time;
using Platform.Infrastructure.Lobby;

namespace Platform.Api.Dialects.SimmsJson;

/// <summary>
/// The generation-B inbox (ticket C, C1; docs/cong/go88/HOP-DONG-DANG-NHAP.md §4.7): the player's mail as <c>lobby.mail</c> keeps it, the
/// one store every mail of the portal is written to (the auto mails, money, giftcodes, the admin's posts, the worker's <c>lobby-mail</c>).
/// Both clients run the same code (T621/PopupMail.ts, T621/ItemMail.ts; the profile's <c>inbox.*</c> at GCM:918 in Go88, :932 in Hitclub):
/// <list type="bullet">
/// <item>Every call is a POST with the session in <c>X-TOKEN</c> (T606/GameHTTPManager.ts:174-241); a session the server does not know is a
/// 401 without <c>data</c>, as the bet history's.</item>
/// <item><c>list</c> (<c>{"from":0,"size":1000}</c>, not read): the player's mails, every one a <c>USER</c> mail (the lead of the portals,
/// 18/12, Q2 A). PopupMail.ts:74 reads each one's <c>status</c> unguarded: always "READ" or "UNREAD".</item>
/// <item><c>system</c>: the admin's news (ticket 01 of batch 4, item 5; <see cref="LobbyNews"/>), every item a SYSTEM mail. PopupMail.ts:80
/// shows the list only once this answers a <c>data</c>, and the two lists are one list sorted by <c>id</c> (:104-106) whose reads and
/// deletes name no list: an item's id is its news id plus <see cref="NewsId"/>, which no mail id reaches, so no id is two things.</item>
/// <item><c>read</c> and <c>delete</c> (<c>{"id": n}</c>): the session holder's mail alone; any other id is a 404 with its message, and
/// nobody's mail changes. The client reads only <c>message</c> (:131, :150).</item>
/// <item><c>count</c> (an empty body, T606/GamePlayManager.ts:892-903 in Go88, :813-822 in Hitclub): <c>data[0].inbox_user</c>, the unread
/// mails, and <c>inbox_system</c>, the news the player has not read. The lobby's bell shows the two added ([H]
/// T589/LobbyViewController.ts:1433). The card socket's SERVER_MESSAGE <c>t=3</c> makes the client ask it again.</item>
/// </list>
/// </summary>
internal static partial class SimmsJsonRest
{
    /// <summary>The profile's <c>inbox.list</c> (api_inbox_user).</summary>
    public const string InboxUserPath = "/api/inbox/user";

    /// <summary>The profile's <c>inbox.system</c> (api_inbox_system).</summary>
    public const string InboxSystemPath = "/api/inbox/system";

    /// <summary>The profile's <c>inbox.read</c> (api_inbox_read).</summary>
    public const string InboxReadPath = "/api/inbox/read";

    /// <summary>The profile's <c>inbox.delete</c> (api_inbox_delete).</summary>
    public const string InboxDeletePath = "/api/inbox/delete";

    /// <summary>The profile's <c>inbox.count</c> (api_inbox_count).</summary>
    public const string InboxCountPath = "/api/inbox/count";

    /// <summary>ItemMail.ts:35-39: any type but "SYSTEM" counts as the player's own mail.</summary>
    private const string UserMail = "USER";

    /// <summary>ItemMail.ts:35-39, the other side of it: the item counts towards <c>inbox_system</c> when the player reads it.</summary>
    private const string SystemMail = "SYSTEM";

    /// <summary>
    /// What a news item's id is raised by in the mailbox, so that the one list the client builds of the two calls (PopupMail.ts:104-106)
    /// never holds one id twice: lobby.mail's identity counts from 1 and the portal's own sandbox adds a handful a day, so it reaches
    /// nowhere near this. The sum stays well inside the 2^53 - 1 a JavaScript client reads exactly (CLAUDE.md rule 13).
    /// </summary>
    private const long NewsId = 1_000_000_000_000_000;

    /// <summary>ItemMail.ts:46 and PopupMail.ts:74, :117: "READ" shows the mail opened; "UNREAD" counts and is read on a click.</summary>
    private const string MailRead = "READ";
    private const string MailUnread = "UNREAD";

    /// <summary>
    /// <c>created_time</c> in the business time zone (CLAUDE.md rule 14): ItemMail.ts:41-42 shows its first ten characters, the day (the lead of
    /// the portals, 18/12, Q1).
    /// </summary>
    private const string MailTimeFormat = "dd/MM/yyyy HH:mm:ss";

    private const int NoSuchMailCode = 404;
    private const string NoSuchMail = "Thư không tồn tại";

    private static void AddInbox(IServiceCollection services) => services.AddSingleton<LobbyMailbox>().AddSingleton<LobbyNews>();

    private static async Task<object> InboxUserAsync(HttpContext http, SimmsJsonSite site, IIdentityService identity, CancellationToken ct)
    {
        if (site.IsForeign(http))
        {
            return ForeignOrigin;
        }

        var session = await identity.AuthenticateSessionAsync(SessionOf(http) ?? "", ct);
        if (session is null)
        {
            return Error(SessionEndedCode, IdentityMessages.SessionEnded);
        }

        var services = http.RequestServices;
        var calendar = services.GetRequiredService<BusinessCalendar>();
        var inbox = await services.GetRequiredService<LobbyMailbox>().ReadInboxAsync(session.PlayerId, ct);
        return new InboxReply(Ok, OkCode, "", [.. inbox.Mails.Select(mail => new InboxMail(
            mail.Id,
            UserMail,
            mail.Title,
            mail.Title,
            mail.Content,
            mail.Read ? MailRead : MailUnread,
            calendar.LocalTimeOf(mail.SentAt).ToString(MailTimeFormat, CultureInfo.InvariantCulture)))]);
    }

    private static async Task<object> InboxSystemAsync(HttpContext http, SimmsJsonSite site, IIdentityService identity, CancellationToken ct)
    {
        if (site.IsForeign(http))
        {
            return ForeignOrigin;
        }

        var session = await identity.AuthenticateSessionAsync(SessionOf(http) ?? "", ct);
        if (session is null)
        {
            return Error(SessionEndedCode, IdentityMessages.SessionEnded);
        }

        var services = http.RequestServices;
        var calendar = services.GetRequiredService<BusinessCalendar>();
        var news = await services.GetRequiredService<LobbyNews>().ReadForMailboxAsync(session.PlayerId, ct);
        return new InboxReply(Ok, OkCode, "", [.. news.Items.Select(item => new InboxMail(
            item.Id + NewsId,
            SystemMail,
            item.Title,
            item.Title,
            NewsText(item),
            item.Read ? MailRead : MailUnread,
            calendar.LocalTimeOf(item.PublishedAt).ToString(MailTimeFormat, CultureInfo.InvariantCulture)))]);
    }

    /// <summary>
    /// A news item's words as the mail detail shows them: its own, and its link on a line of its own when it has one. The detail reads
    /// <c>[link]…[/link]</c> and makes it a blue line that opens the address (T621/PopupMail.ts:243-257 processLink, both clients).
    /// </summary>
    private static string NewsText(MailboxNewsItem item) => item.Url.Length == 0 ? item.Content : item.Content + "\n[link]" + item.Url + "[/link]";

    private static async Task<object> InboxReadAsync(HttpContext http, SimmsJsonSite site, IIdentityService identity, CancellationToken ct) =>
        await ChangeMailAsync(
            http,
            site,
            identity,
            (mailbox, player, mail) => mailbox.MarkReadAsync(player, mail, ct),
            (news, player, item) => news.MarkReadAsync(player, item, ct),
            ct);

    private static async Task<object> InboxDeleteAsync(HttpContext http, SimmsJsonSite site, IIdentityService identity, CancellationToken ct) =>
        await ChangeMailAsync(
            http,
            site,
            identity,
            (mailbox, player, mail) => mailbox.DeleteAsync(player, mail, ct),
            (news, player, item) => news.HideForPlayerAsync(player, item, ct),
            ct);

    private static async Task<object> InboxCountAsync(HttpContext http, SimmsJsonSite site, IIdentityService identity, CancellationToken ct)
    {
        if (site.IsForeign(http))
        {
            return ForeignOrigin;
        }

        var session = await identity.AuthenticateSessionAsync(SessionOf(http) ?? "", ct);
        if (session is null)
        {
            return Error(SessionEndedCode, IdentityMessages.SessionEnded);
        }

        var services = http.RequestServices;
        var inbox = await services.GetRequiredService<LobbyMailbox>().ReadInboxAsync(session.PlayerId, ct);
        var news = await services.GetRequiredService<LobbyNews>().CountUnreadForMailboxAsync(session.PlayerId, ct);
        return new InboxCountReply(Ok, OkCode, "", [new InboxCount(inbox.Unread, news)]);
    }

    /// <summary>
    /// A read or a delete of the item the body names, the session holder's: any other id changes nobody's mail and nobody's news. An
    /// id at or above <see cref="NewsId"/> is a news item of the system list, and takes <paramref name="newsChange"/>; anything below
    /// is one of the player's own mails.
    /// </summary>
    private static async Task<object> ChangeMailAsync(
        HttpContext http,
        SimmsJsonSite site,
        IIdentityService identity,
        Func<LobbyMailbox, long, long, Task<bool>> change,
        Func<LobbyNews, long, long, Task<bool>> newsChange,
        CancellationToken ct)
    {
        if (site.IsForeign(http))
        {
            return ForeignOrigin;
        }

        var session = await identity.AuthenticateSessionAsync(SessionOf(http) ?? "", ct);
        if (session is null)
        {
            return Error(SessionEndedCode, IdentityMessages.SessionEnded);
        }

        if (await ReadJsonAsync<MailIdForm>(http, ct) is not { Id: { } mail })
        {
            return Error(NoSuchMailCode, NoSuchMail);
        }

        var services = http.RequestServices;
        var changed = mail >= NewsId
            ? await newsChange(services.GetRequiredService<LobbyNews>(), session.PlayerId, mail - NewsId)
            : await change(services.GetRequiredService<LobbyMailbox>(), session.PlayerId, mail);
        return changed ? new StatusReply(Ok, OkCode, "") : Error(NoSuchMailCode, NoSuchMail);
    }
}
