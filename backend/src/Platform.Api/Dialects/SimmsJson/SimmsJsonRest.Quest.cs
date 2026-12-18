using Platform.Core.Identity;

namespace Platform.Api.Dialects.SimmsJson;

/// <summary>
/// The generation-B quests ("Nhiệm vụ"; ticket C, C3a; docs/cong/go88/HOP-DONG-DANG-NHAP.md §4.8), with no quest yet: the button opened a
/// popup that POSTed to the page's own URL — the profile sent no <c>quest</c> — and closed it on "Không thể kết nối đến máy chủ !"
/// (T586/EventController.ts:182-186). Now the list is there and empty. Both clients run the same code (the profile's <c>quest.*</c> at
/// GCM:918 in Go88, :932 in Hitclub):
/// <list type="bullet">
/// <item><c>list</c> (<c>"{}"</c>, EventController.ts:151) and <c>count</c> (an empty body, T606/GamePlayManager.ts:917-961 in Go88, :850-905
/// in Hitclub) answer the same: <c>data[0]</c> with <c>daily</c> and <c>normal</c>, each <c>{total_start, total_finished, data: []}</c>.
/// A <c>data: []</c> throws at <c>t.data[0].daily</c> (:157), each group's <c>data</c> has its <c>.length</c> read unguarded.</item>
/// <item><c>reward</c> (<c>{code, type}</c>, T587/ItemData.ts:153-159): no quest is there to claim, so a 404 whose message the client toasts
/// (:168-169). Nothing is paid: a quest with a reward is ticket C3b's, a money path of its own.</item>
/// <item>A session the server does not know is a 401 without <c>data</c>: the popup says "Đã có lỗi xảy ra" and closes (:153-156).</item>
/// </list>
/// </summary>
internal static partial class SimmsJsonRest
{
    /// <summary>The profile's <c>quest.list</c> (api_listEvents).</summary>
    public const string QuestListPath = "/api/quest/list";

    /// <summary>The profile's <c>quest.reward</c> (api_reward).</summary>
    public const string QuestRewardPath = "/api/quest/reward";

    /// <summary>The profile's <c>quest.count</c> (api_reward_count).</summary>
    public const string QuestCountPath = "/api/quest/count";

    private const int NoSuchQuestCode = 404;
    private const string NoSuchQuest = "Nhiệm vụ không tồn tại";

    /// <summary>The list and the count, alike: both groups there, empty.</summary>
    private static async Task<object> QuestsAsync(HttpContext http, SimmsJsonSite site, IIdentityService identity, CancellationToken ct)
    {
        if (site.IsForeign(http))
        {
            return ForeignOrigin;
        }

        if (await identity.AuthenticateSessionAsync(SessionOf(http) ?? "", ct) is null)
        {
            return Error(SessionEndedCode, IdentityMessages.SessionEnded);
        }

        var none = new QuestGroup(0, 0, []);
        return new QuestReply(Ok, OkCode, "", [new QuestBoard(none, none)]);
    }

    private static async Task<object> QuestRewardAsync(HttpContext http, SimmsJsonSite site, IIdentityService identity, CancellationToken ct)
    {
        if (site.IsForeign(http))
        {
            return ForeignOrigin;
        }

        return await identity.AuthenticateSessionAsync(SessionOf(http) ?? "", ct) is null
            ? Error(SessionEndedCode, IdentityMessages.SessionEnded)
            : Error(NoSuchQuestCode, NoSuchQuest);
    }
}
