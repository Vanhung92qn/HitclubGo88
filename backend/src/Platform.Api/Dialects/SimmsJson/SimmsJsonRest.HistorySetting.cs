using System.Text.Json.Serialization;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Platform.Core.Identity;
using Platform.Infrastructure.Lobby;

namespace Platform.Api.Dialects.SimmsJson;

/// <summary>
/// "Tự xoá lịch sử cược" (ticket 06 item 5, the lead's way C): the one URL the generation-B client asks for its own bet history's window —
/// the profile's <c>deleteLSCConfig.url</c>, read by T607/RMCDeleteLSCConfig.getDeleteLSCConfig, which has no default of its own. The
/// session travels in <c>X-TOKEN</c>, as everywhere (T606/GameHTTPManager.ts:68-74, :277-283). Both clients run the same code (Hitclub
/// T628/AutoDeleteHistory.ts, Go88 T627).
/// <list type="bullet">
/// <item><c>GET</c>: <c>data[0]</c> with <c>bet_retention_time</c> and <c>inv_retention_time</c>, in SECONDS. Read unguarded at
/// <c>code === 200</c> (AutoDeleteHistory.ts:48, PopupUserInfoSetting.ts:56-67), so a 200 always carries both; a player who picked no window
/// is told the longest the client can show (<see cref="HistoryWindowStore.UnchosenSeconds"/>) and has nothing hidden. A session the server
/// does not know is a 401 without <c>data</c>: the popup falls back to the first window and the button's label hides itself
/// (AutoDeleteHistory.ts:58-60) — never another player's setting. The lobby primes its storage with the same GET and no session at all
/// (T589/LobbyViewController.ts:854 through :201, which sends no X-TOKEN): the same 401, and the client keeps what it had.</item>
/// <item><c>POST {"bet_retention_time": N}</c>, with <c>"inv_retention_time": N</c> beside it when the popup saves both
/// (PopupUserInfoSetting.ts:85-95, AutoDeleteHistory.ts:233-239): the windows picked. A window outside the client's ten is refused and
/// nothing is written.</item>
/// <item><c>POST {"clear_bet_history": true}</c> (AutoDeleteHistory.ts:88-90, :258-260, PopupUserInfoSetting.ts:195-196): from now on the
/// player's own history pages start after this moment. 🔴 Not one row is deleted anywhere — see <see cref="HistoryWindowStore"/>.</item>
/// <item><c>POST {"clear_inv_history": true, …}</c> (T637/PopupConfirmDeleteLSGD.ts:20-26, Go88 T636): the transaction history, which this
/// wire does not serve. Refused with its own word, never an "OK" that did nothing (the lead, 27/12).</item>
/// </list>
/// </summary>
internal static partial class SimmsJsonRest
{
    /// <summary>The profile's <c>deleteLSCConfig.url</c>: the GET and the POST share it, as the client sends both to the one URL.</summary>
    public const string HistorySettingPath = "/api/history/settings";

    private const int HistorySettingRefusedCode = 400;
    private const string HistorySettingRefused = "Cài đặt không hợp lệ";
    private const string TransactionHistoryUnsupported = "Lịch sử giao dịch chưa có trên máy chủ này";

    private static void AddHistorySetting(IServiceCollection services) => services.TryAddSingleton<HistoryWindowStore>();

    /// <summary>The player's own windows; what a player who picked none is told is the store's.</summary>
    private static async Task<object> HistorySettingAsync(HttpContext http, IIdentityService identity, CancellationToken ct)
    {
        var session = await identity.AuthenticateSessionAsync(SessionOf(http) ?? "", ct);
        if (session is null)
        {
            return Error(SessionEndedCode, IdentityMessages.SessionEnded);
        }

        var window = await http.RequestServices.GetRequiredService<HistoryWindowStore>().ReadAsync(session.PlayerId, ct);
        return new HistorySettingReply(Ok, OkCode, "", [HistorySettingData.Of(window)]);
    }

    /// <summary>The three bodies the client posts to this one URL: the windows picked, "clear the bet history", "clear the transactions".</summary>
    private static async Task<object> HistorySettingSaveAsync(HttpContext http, SimmsJsonSite site, IIdentityService identity, CancellationToken ct)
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

        var form = await ReadJsonAsync<HistorySettingForm>(http, ct);
        if (form is null)
        {
            return Error(HistorySettingRefusedCode, HistorySettingRefused);
        }

        // The transaction history is not on this wire: say so rather than answer "OK" to a clear that cleared nothing.
        if (form.ClearInvHistory is true)
        {
            return Error(HistorySettingRefusedCode, TransactionHistoryUnsupported);
        }

        var store = http.RequestServices.GetRequiredService<HistoryWindowStore>();
        if (form.ClearBetHistory is true)
        {
            await store.ClearBetsAsync(session.PlayerId, ct);
        }
        else if (form.BetRetentionTime is { } bet)
        {
            if (!await store.SaveAsync(session.PlayerId, bet, form.InvRetentionTime, ct))
            {
                return Error(HistorySettingRefusedCode, HistorySettingRefused);
            }
        }
        else
        {
            // Neither a window nor a clear: nothing was asked for.
            return Error(HistorySettingRefusedCode, HistorySettingRefused);
        }

        return new HistorySettingReply(Ok, OkCode, "", [HistorySettingData.Of(await store.ReadAsync(session.PlayerId, ct))]);
    }
}

/// <summary>The one body the client posts to <c>deleteLSCConfig.url</c>, in its three shapes; a key it did not send is null.</summary>
internal sealed record HistorySettingForm(
    [property: JsonPropertyName("bet_retention_time")] int? BetRetentionTime,
    [property: JsonPropertyName("inv_retention_time")] int? InvRetentionTime,
    [property: JsonPropertyName("clear_bet_history")] bool? ClearBetHistory,
    [property: JsonPropertyName("clear_inv_history")] bool? ClearInvHistory);

/// <summary>The windows, as the client reads them: <c>data[0].bet_retention_time</c> and <c>.inv_retention_time</c>, in seconds.</summary>
internal sealed record HistorySettingReply(
    [property: JsonPropertyName("status")] string Status,
    [property: JsonPropertyName("code")] int Code,
    [property: JsonPropertyName("message")] string Message,
    [property: JsonPropertyName("data")] IReadOnlyList<HistorySettingData> Data);

internal sealed record HistorySettingData(
    [property: JsonPropertyName("bet_retention_time")] int BetRetentionTime,
    [property: JsonPropertyName("inv_retention_time")] int InvRetentionTime)
{
    /// <summary>A window the player did not pick is the longest the client can show: it hides nothing (<see cref="HistoryWindowStore.CutAsync"/>).</summary>
    public static HistorySettingData Of(HistoryWindow? window) => new(
        window?.BetRetentionSeconds ?? HistoryWindowStore.UnchosenSeconds,
        window?.InvRetentionSeconds ?? HistoryWindowStore.UnchosenSeconds);
}
