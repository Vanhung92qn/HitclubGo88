using Microsoft.Extensions.DependencyInjection.Extensions;
using Platform.Core.Identity;
using Platform.Infrastructure.Lobby;

namespace Platform.Api.Dialects.SimmsJson;

/// <summary>
/// The generation-B quests ("Nhiệm vụ"; ticket C — C3a opened the calls, C3b the quests with a reward; docs/cong/go88/HOP-DONG-DANG-NHAP.md
/// §4.8). Both clients run the same code (the profile's <c>quest.*</c> at GCM:918 in Go88, :932 in Hitclub):
/// <list type="bullet">
/// <item><c>list</c> (<c>"{}"</c>, T586/EventController.ts:151) and <c>count</c> (an empty body, T606/GamePlayManager.ts:917-961 in Go88,
/// :850-905 in Hitclub) answer the same: <c>data[0]</c> with <c>daily</c> and <c>normal</c>, each <c>{total_start, total_finished, data}</c>
/// (<see cref="QuestStore.BoardAsync"/>: the player's rounds counted first). A <c>data: []</c> throws at <c>t.data[0].daily</c> (:157); each
/// group's <c>data</c> has its <c>.length</c> read unguarded, each quest its <c>status</c> (<c>localeCompare</c>, :157-171, ItemData.ts:80-86).</item>
/// <item><c>reward</c> (<c>{code, type}</c>, T587/ItemData.ts:153-159): the claim (<see cref="QuestStore.ClaimAsync"/>). OK: the client says
/// "Hoàn thành nhiệm vụ "…" + …" itself (:167), the balance comes by cmd 317; anything else: its <c>message</c> toasted (:168-169).</item>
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

    /// <summary>The group the client's list reads first, and what a reward of it sends back as its <c>type</c>.</summary>
    public const string DailyQuests = "daily";

    /// <summary>The standing group (<c>t.data[0].normal</c>, EventController.ts:164).</summary>
    public const string StandingQuests = "normal";

    private const int NoSuchQuestCode = 404;
    private const string NoSuchQuest = "Nhiệm vụ không tồn tại";
    private const int QuestNotFinishedCode = 409;
    private const string QuestNotFinished = "Nhiệm vụ chưa hoàn thành";
    private const int QuestBudgetEmptyCode = 503;
    private const string QuestBudgetEmpty = "Quỹ nhiệm vụ tạm hết, vui lòng quay lại sau";
    private const int QuestUnknownCode = 500;
    private const string QuestUnknown = "Có lỗi, vui lòng thử lại";

    private static void AddQuests(IServiceCollection services) => services.TryAddSingleton<QuestStore>();

    /// <summary>The list and the count, alike: the day's quests and the standing ones, each with the player's progress now.</summary>
    private static async Task<object> QuestsAsync(HttpContext http, SimmsJsonSite site, IIdentityService identity, CancellationToken ct)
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

        var quests = await http.RequestServices.GetRequiredService<QuestStore>().BoardAsync(session.PlayerId, ct);
        return new QuestReply(Ok, OkCode, "", [new QuestBoard(GroupOf(quests, daily: true), GroupOf(quests, daily: false))]);
    }

    private static async Task<object> QuestRewardAsync(HttpContext http, SimmsJsonSite site, IIdentityService identity, CancellationToken ct)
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

        var form = await ReadJsonAsync<QuestRewardForm>(http, ct);
        var outcome = await http.RequestServices.GetRequiredService<QuestStore>().ClaimAsync(session.PlayerId, form?.Code, form?.Type, ct);
        return outcome switch
        {
            // Paid now, or before for this period (a claim sent again after an answer that never came): the same "OK".
            QuestClaimOutcome.Paid or QuestClaimOutcome.AlreadyPaid => new StatusReply(Ok, OkCode, ""),
            QuestClaimOutcome.Refused { Why: QuestRefusal.NoSuchQuest } => Error(NoSuchQuestCode, NoSuchQuest),
            QuestClaimOutcome.Refused { Why: QuestRefusal.NotFinished } => Error(QuestNotFinishedCode, QuestNotFinished),
            QuestClaimOutcome.Refused { Why: QuestRefusal.BudgetEmpty } => Error(QuestBudgetEmptyCode, QuestBudgetEmpty),
            // Unknown, or nothing written: claiming again tells — the key is the player's, the quest's and the period's.
            _ => Error(QuestUnknownCode, QuestUnknown),
        };
    }

    /// <summary>
    /// A group as the popup draws it (ItemData.ts:53-127): each quest's <c>code</c> and <c>type</c> (sent back to claim it), title, content,
    /// reward (<c>amount</c>), status, progress (<c>number</c>) and target — <c>rolling</c> for the day's ("(number/rolling)"), <c>value</c> for
    /// a standing one ("(number/value)"; the client sets <c>isNVChung</c> itself, EventController.ts:247-252) —, and <c>game_id</c> only where a
    /// "Đi tới" button opens a tile (the client tests it for null and undefined, :96). The badge adds <c>total_start</c>; a quest done and not
    /// claimed is <c>total_finished</c> (GamePlayManager.ts:924).
    /// </summary>
    private static QuestGroup GroupOf(IReadOnlyList<QuestView> quests, bool daily)
    {
        var group = quests.Where(quest => quest.Daily == daily).ToList();
        return new QuestGroup(
            group.Count(quest => quest.Status == QuestStatus.Started),
            group.Count(quest => quest.Status == QuestStatus.Finished),
            [.. group.Select(quest => new QuestItem(
                quest.Code,
                daily ? DailyQuests : StandingQuests,
                quest.Title,
                quest.Content,
                quest.Reward,
                quest.Status switch
                {
                    QuestStatus.Received => "RECEIVED",
                    QuestStatus.Finished => "FINISHED",
                    _ => "START",
                },
                quest.Progress,
                daily ? quest.Target : null,
                daily ? null : quest.Target,
                quest.LobbyGameId))]);
    }
}
