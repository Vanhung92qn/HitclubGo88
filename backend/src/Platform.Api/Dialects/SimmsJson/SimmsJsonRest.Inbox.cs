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
/// <item><c>system</c>: always <c>data: []</c>. PopupMail.ts:80 shows the list only once this answers a <c>data</c>, and the two lists are
/// one list sorted by <c>id</c> (:104-106) whose reads and deletes name no list: with every mail in one, no id is two mails.</item>
/// <item><c>read</c> and <c>delete</c> (<c>{"id": n}</c>): the session holder's mail alone; any other id is a 404 with its message, and
/// nobody's mail changes. The client reads only <c>message</c> (:131, :150).</item>
/// <item><c>count</c> (an empty body, T606/GamePlayManager.ts:892-903 in Go88, :813-822 in Hitclub): <c>data[0].inbox_user</c>, the unread
/// mails, and <c>inbox_system</c>, 0. The card socket's SERVER_MESSAGE <c>t=3</c> makes the client ask it again.</item>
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

    private static void AddInbox(IServiceCollection services) => services.AddSingleton<LobbyMailbox>();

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

        return await identity.AuthenticateSessionAsync(SessionOf(http) ?? "", ct) is null
            ? Error(SessionEndedCode, IdentityMessages.SessionEnded)
            : new InboxReply(Ok, OkCode, "", []);
    }

    private static async Task<object> InboxReadAsync(HttpContext http, SimmsJsonSite site, IIdentityService identity, CancellationToken ct) =>
        await ChangeMailAsync(http, site, identity, (mailbox, player, mail) => mailbox.MarkReadAsync(player, mail, ct), ct);

    private static async Task<object> InboxDeleteAsync(HttpContext http, SimmsJsonSite site, IIdentityService identity, CancellationToken ct) =>
        await ChangeMailAsync(http, site, identity, (mailbox, player, mail) => mailbox.DeleteAsync(player, mail, ct), ct);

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

        var inbox = await http.RequestServices.GetRequiredService<LobbyMailbox>().ReadInboxAsync(session.PlayerId, ct);
        return new InboxCountReply(Ok, OkCode, "", [new InboxCount(inbox.Unread, 0)]);
    }

    /// <summary>A read or a delete of the mail the body names, the session holder's: any other id changes nobody's mail.</summary>
    private static async Task<object> ChangeMailAsync(
        HttpContext http, SimmsJsonSite site, IIdentityService identity, Func<LobbyMailbox, long, long, Task<bool>> change, CancellationToken ct)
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

        if (await ReadJsonAsync<MailIdForm>(http, ct) is not { Id: { } mail }
            || !await change(http.RequestServices.GetRequiredService<LobbyMailbox>(), session.PlayerId, mail))
        {
            return Error(NoSuchMailCode, NoSuchMail);
        }

        return new StatusReply(Ok, OkCode, "");
    }
}
