using System.Globalization;
using System.Text.Json.Serialization;
using Platform.Core.Identity;
using Platform.Infrastructure.Games.TrenDuoi;

namespace Platform.Api.Lobby;

/// <summary>
/// Trên Dưới's two popups (docs/HOP-DONG-TREN-DUOI.md §8), on <c>services.sa</c>: the player's history, a line a card
/// (<c>fetchUpdownBettingHistory</c>, DEF:1233; TDHV:80-108), and the ranking (<c>fetchSpinBoard</c>, DEF:1231; TDRV:69-95). Both
/// read <c>data.items</c> and <c>data.count</c>, six a page. Each field is read with no check for null (TDHI:52-57, TDRI:38-42):
/// all are always there.
/// </summary>
public static partial class LobbyEndpoints
{
    private const int TrenDuoiMostRows = 10;

    private static async Task<object> TrenDuoiHistoryAsync(HttpContext http, Session session, TrenDuoiHistoryStore store)
    {
        var (limit, skip) = TrenDuoiPage(http.Request.Query);
        var (items, count) = await store.ReadPlayerStepsAsync(session.PlayerId, limit, skip, http.RequestAborted);
        return new Reply<TrenDuoiPageData<TrenDuoiHistoryItem>>(0, new TrenDuoiPageData<TrenDuoiHistoryItem>(
            count,
            [.. items.Select(step => new TrenDuoiHistoryItem(step.SessionId, step.CreditBefore, step.CreditAfter, step.At.ToUnixTimeMilliseconds(), step.Card, step.Direction, step.Number + 1))]));
    }

    private static async Task<object> TrenDuoiBoardAsync(HttpContext http, TrenDuoiHistoryStore store)
    {
        var (limit, skip) = TrenDuoiPage(http.Request.Query);
        var (items, count) = await store.ReadBoardAsync(limit, skip, http.RequestAborted);
        return new Reply<TrenDuoiPageData<TrenDuoiBoardItem>>(0, new TrenDuoiPageData<TrenDuoiBoardItem>(
            count,
            [.. items.Select(line => new TrenDuoiBoardItem(line.Stake, line.DisplayName, line.Won, line.Jackpot ? "Nổ hũ" : "Thắng lớn", line.At.ToUnixTimeMilliseconds()))]));
    }

    private static (int Limit, int Skip) TrenDuoiPage(IQueryCollection query)
    {
        var limit = int.TryParse(query["limit"].ToString(), NumberStyles.None, CultureInfo.InvariantCulture, out var asked) ? Math.Clamp(asked, 1, TrenDuoiMostRows) : 6;
        var skip = int.TryParse(query["skip"].ToString(), NumberStyles.None, CultureInfo.InvariantCulture, out var from) ? Math.Clamp(from, 0, 1_000_000) : 0;
        return (limit, skip);
    }

    private sealed record TrenDuoiPageData<T>(
        [property: JsonPropertyName("count")] long Count,
        [property: JsonPropertyName("items")] IReadOnlyList<T> Items);

    /// <summary>TDHV:93-101.</summary>
    private sealed record TrenDuoiHistoryItem(
        [property: JsonPropertyName("sessionId")] long SessionId,
        [property: JsonPropertyName("betting")] long Betting,
        [property: JsonPropertyName("credit")] long Credit,
        [property: JsonPropertyName("createdTime")] long CreatedTime,
        [property: JsonPropertyName("itemId")] int ItemId,
        [property: JsonPropertyName("predictId")] int PredictId,
        [property: JsonPropertyName("turn")] int Turn);

    /// <summary>TDRV:82-89.</summary>
    private sealed record TrenDuoiBoardItem(
        [property: JsonPropertyName("betting")] long Betting,
        [property: JsonPropertyName("displayName")] string DisplayName,
        [property: JsonPropertyName("credit")] long Credit,
        [property: JsonPropertyName("description")] string Description,
        [property: JsonPropertyName("createdTime")] long CreatedTime);
}
