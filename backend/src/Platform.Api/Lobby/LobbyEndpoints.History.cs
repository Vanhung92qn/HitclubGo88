using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Primitives;
using Platform.Core.Identity;
using Platform.Infrastructure.Lobby;

namespace Platform.Api.Lobby;

/// <summary>
/// The profile popup's game history (docs/HOP-DONG-TAI-KHOAN-SANH.md §2): its page of lines, its keep time (the privacy
/// setting: 0, 2, 15 — the default — or 60 minutes) and its "Xoá lịch sử". Read from the ledger by <see cref="GameHistory"/>.
/// </summary>
public static partial class LobbyEndpoints
{
    /// <summary>GameConfigManager.ts:635-637: api100 + "/gameapi/public/history/cleanup".</summary>
    public const string HistoryCleanupPath = "/api100/gameapi/public/history/cleanup";

    // Far past any page the client can reach in an hour's lines; a skip beyond it is no request of the client's.
    private const int MaxSkip = 100_000;

    // The privacy setting's POST body is {"timeCountDown": n} (PrivacySettings.ts:141-147).
    private const int MaxSettingBody = 1_024;

    private static Func<Session, Task<object>> HistoryConfigAnswer(GameHistory history, HttpContext http) =>
        session => ReadHistoryConfigAsync(session, history, http.RequestAborted);

    private static Func<Session, Task<object>> HistoryConfigSet(GameHistory history, HttpContext http) =>
        session => SetHistoryConfigAsync(http, session, history);

    private static Func<Session, Task<object>> HistoryCleanup(GameHistory history, HttpContext http) =>
        session => CleanupAsync(session, history, http.RequestAborted);

    /// <summary>ProfilesPopup.ts:470-482, PrivacySettings.ts:116-127: data.timeCountDown, in minutes.</summary>
    private static async Task<object> ReadHistoryConfigAsync(Session session, GameHistory history, CancellationToken cancellationToken) =>
        new Reply<HistoryConfigData>(0, new HistoryConfigData(await history.ReadKeepMinutesAsync(session.PlayerId, cancellationToken)));

    /// <summary>
    /// PrivacySettings.ts:141-153: POST {timeCountDown} — the client shows what it sent, whatever the answer. A JSON body only
    /// (a page of another site posts text/plain or a form without a preflight, IdentityEndpoints), and one of the four times.
    /// </summary>
    private static async Task<object> SetHistoryConfigAsync(HttpContext http, Session session, GameHistory history)
    {
        if (!http.Request.HasJsonContentType()
            || await ReadKeepTimeAsync(http) is not { } minutes
            || !GameHistory.IsKeepTime(minutes))
        {
            return new Reply<MessageData>(1, new MessageData(IdentityMessages.Unsupported));
        }

        await history.SetKeepMinutesAsync(session.PlayerId, minutes, http.RequestAborted);
        return new Reply<HistoryConfigData>(0, new HistoryConfigData(minutes));
    }

    /// <summary>
    /// GameHistoryPopup.ts:100-117: <c>code</c>, <c>status</c> and <c>message</c> at the TOP level — a success needs code 0 and
    /// status 0, and the client then says "Xoá thành công lịch sử cược" itself.
    /// </summary>
    private static async Task<object> CleanupAsync(Session session, GameHistory history, CancellationToken cancellationToken)
    {
        await history.HideAllAsync(session.PlayerId, cancellationToken);
        return new CleanupReply(0, 0, "Xoá thành công lịch sử cược");
    }

    /// <summary>
    /// GameHistoryPopup.ts:128-169: fetch-user-transaction3&amp;limit=5&amp;skip=&amp;assetName=gold — data.items[] of
    /// {createdTime (SECONDS: the client multiplies by 1000), serviceName, description, exchangeValue (signed), closingValue}.
    /// Any status but 0 is the client's "Đã xảy ra lỗi!".
    /// </summary>
    private static async Task<object> HistoryPageAsync(HttpContext http, Session session, GameHistory history)
    {
        var query = http.Request.Query;
        if (ParseCount(query["limit"], 1, GameHistory.MaxLimit) is not { } limit || ParseCount(query["skip"], 0, MaxSkip) is not { } skip)
        {
            return new Reply<MessageData>(1, new MessageData(IdentityMessages.Unsupported));
        }

        // The coins are "gold"; no other asset has a history.
        if (!StringValues.Equals(query["assetName"], "gold"))
        {
            return new Reply<HistoryData>(0, new HistoryData([]));
        }

        var lines = await history.ReadPageAsync(session.PlayerId, skip, limit, http.RequestAborted);
        return new Reply<HistoryData>(0, new HistoryData(
            [.. lines.Select(line => new HistoryItem(line.At.ToUnixTimeSeconds(), line.Service, line.Description, line.Change, line.Balance))]));
    }

    /// <summary>One value of digits within [<paramref name="least"/>, <paramref name="most"/>], or null.</summary>
    private static int? ParseCount(StringValues values, int least, int most) =>
        values.Count == 1
        && values[0] is { Length: >= 1 and <= 9 } text
        && text.All(char.IsAsciiDigit)
        && int.Parse(text, NumberStyles.None, CultureInfo.InvariantCulture) is var count
        && count >= least && count <= most
            ? count
            : null;

    private static async Task<int?> ReadKeepTimeAsync(HttpContext http)
    {
        if (http.Request.ContentLength is > MaxSettingBody)
        {
            return null;
        }

        try
        {
            using var body = new MemoryStream();
            var buffer = new byte[256];
            int read;
            while ((read = await http.Request.Body.ReadAsync(buffer, http.RequestAborted)) > 0)
            {
                if (body.Length + read > MaxSettingBody)
                {
                    return null;
                }

                body.Write(buffer, 0, read);
            }

            using var json = JsonDocument.Parse(body.ToArray());
            return json.RootElement.ValueKind == JsonValueKind.Object
                && json.RootElement.TryGetProperty("timeCountDown", out var value)
                && value.ValueKind == JsonValueKind.Number
                && value.TryGetInt32(out var minutes)
                    ? minutes
                    : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private sealed record HistoryData([property: JsonPropertyName("items")] IReadOnlyList<HistoryItem> Items);

    private sealed record HistoryItem(
        [property: JsonPropertyName("createdTime")] long CreatedTime,
        [property: JsonPropertyName("serviceName")] string ServiceName,
        [property: JsonPropertyName("description")] string Description,
        [property: JsonPropertyName("exchangeValue")] long ExchangeValue,
        [property: JsonPropertyName("closingValue")] long ClosingValue);

    private sealed record CleanupReply(
        [property: JsonPropertyName("code")] int Code,
        [property: JsonPropertyName("status")] int Status,
        [property: JsonPropertyName("message")] string Message);
}
