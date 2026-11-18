using System.Globalization;
using System.Text.Json;
using Games.Volta;

namespace Platform.Infrastructure.Games.Live.Volta;

/// <summary>
/// One match as a provider frame shows it (docs/HOP-DONG-VOLTA.md §4, §8.4, §13.4): the fields the feed keeps, read by their string keys —
/// 0 start · 2 home · 3 away · 8 match number · 19/20 logos (313) · 22 clip (from the start) · 25 won (1 Home · 2 Away · 0/absent not yet) ·
/// 28 finish (313, with the result) · 29 MD5 (313) · 30 the result code it hashes (313, with the result) · 35 head-to-head (325). Field
/// "31" — the provider's own players' bets, with their real names — is never read.
/// </summary>
public sealed record VoltaFeedEvent(
    long EventId,
    string Home,
    string Away,
    DateTimeOffset? StartsAt,
    DateTimeOffset? FinishesAt,
    int Won,
    string? HomeLogo,
    string? AwayLogo,
    string? VideoLink,
    string? Hash,
    string? ResultCode,
    string? HeadToHeadJson);

/// <summary>Volta S's jackpot as a type-4 frame shows it: the meter, the five reels (1..5, comma-joined), whether it popped. Display only.</summary>
public sealed record VoltaFeedJackpot(long Amount, string Slots, bool Won);

/// <summary>
/// Reads the provider's frames (pure). Volta 313's socket sends <c>{"t":"current","d":"&lt;JSON of the leagues&gt;"}</c>, each league
/// <c>{"0":2008,"1":name,"2":[events]}</c>; Volta S's sends <c>{"1":type,"3":payload}</c> — type 1 a list of events, type 4 the jackpot. In
/// the capture of 2026-11-18 every frame of either carried exactly one match. Anything that is not one of these reads as nothing.
/// </summary>
public static class VoltaFeedFrames
{
    /// <summary>The one league the 313 page keeps (<c>voltaLeagueId</c>, r006/VoltaSocket.ts:154).</summary>
    public const int ClassicLeagueId = 2008;

    /// <summary>Volta S's frame types the feed reads (r003/JVoltaSocket.ts:334-341).</summary>
    public const int BalanceSessionChange = 1;

    /// <summary>Volta S's jackpot frame.</summary>
    public const int BalanceJackpot = 4;

    /// <summary>The events of a 313 <c>"current"</c> frame's data (the JSON string in <c>d</c>), the league's only; none when it is no such data.</summary>
    public static IReadOnlyList<VoltaFeedEvent> ReadClassicCurrent(string data)
    {
        if (string.IsNullOrEmpty(data))
        {
            return [];
        }

        try
        {
            using var document = JsonDocument.Parse(data);
            if (document.RootElement.ValueKind != JsonValueKind.Array)
            {
                return [];
            }

            var events = new List<VoltaFeedEvent>();
            foreach (var league in document.RootElement.EnumerateArray())
            {
                if (league.ValueKind == JsonValueKind.Object && Long(league, "0") == ClassicLeagueId
                    && league.TryGetProperty("2", out var list) && list.ValueKind == JsonValueKind.Array)
                {
                    AddEvents(list, events);
                }
            }

            return events;
        }
        catch (JsonException)
        {
            return [];
        }
    }

    /// <summary>The type of a Volta S frame (its <c>"1"</c>), 0 when it has none (a pong, a stray frame).</summary>
    public static int TypeOf(JsonElement root) =>
        root.ValueKind == JsonValueKind.Object ? (int)Math.Clamp(Long(root, "1"), int.MinValue, int.MaxValue) : 0;

    /// <summary>The events of a Volta S type-1 frame's payload (<c>"3"</c>); none when it is no list.</summary>
    public static IReadOnlyList<VoltaFeedEvent> ReadBalanceSession(JsonElement root)
    {
        if (TypeOf(root) != BalanceSessionChange || !root.TryGetProperty("3", out var list) || list.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        var events = new List<VoltaFeedEvent>();
        AddEvents(list, events);
        return events;
    }

    /// <summary>The jackpot of a Volta S type-4 frame, or null when it is not one the page could show (five reels of 1..5, a meter ≥ 0).</summary>
    public static VoltaFeedJackpot? ReadBalanceJackpot(JsonElement root)
    {
        if (TypeOf(root) != BalanceJackpot || !root.TryGetProperty("3", out var payload) || payload.ValueKind != JsonValueKind.Object
            || !payload.TryGetProperty("2", out var amount) || amount.ValueKind != JsonValueKind.Number || !amount.TryGetInt64(out var meter) || meter < 0
            || !payload.TryGetProperty("4", out var reels) || reels.ValueKind != JsonValueKind.Array || reels.GetArrayLength() != 5)
        {
            return null;
        }

        var slots = new List<string>(5);
        foreach (var reel in reels.EnumerateArray())
        {
            // A number only: TryGetInt32 on a string THROWS (it does not answer false), past the frame's JsonException guard.
            if (reel.ValueKind != JsonValueKind.Number || !reel.TryGetInt32(out var symbol) || symbol is < 1 or > 5)
            {
                return null;
            }

            slots.Add(symbol.ToString(CultureInfo.InvariantCulture));
        }

        var won = payload.TryGetProperty("3", out var isWin) && isWin.ValueKind == JsonValueKind.True;
        return new VoltaFeedJackpot(meter, string.Join(',', slots), won);
    }

    /// <summary>
    /// The result as the round mirror keeps it (<see cref="VoltaResult"/>: <c>home\taway\tgoals\tgoals</c>, the same string the rules read),
    /// or null when the match has no result yet or its names cannot be written (blank, a tab): such a match is never settled on a guess.
    /// </summary>
    public static string? ResultRawOf(VoltaFeedEvent match)
    {
        ArgumentNullException.ThrowIfNull(match);
        if (match.Won is not (1 or 2) || string.IsNullOrWhiteSpace(match.Home) || string.IsNullOrWhiteSpace(match.Away)
            || match.Home.Contains(VoltaResult.Separator, StringComparison.Ordinal) || match.Away.Contains(VoltaResult.Separator, StringComparison.Ordinal))
        {
            return null;
        }

        return VoltaResult.Of(match.Home, match.Away, match.Won == 1 ? VoltaGate.Home : VoltaGate.Away).Raw;
    }

    private static void AddEvents(JsonElement list, List<VoltaFeedEvent> events)
    {
        foreach (var item in list.EnumerateArray())
        {
            if (item.ValueKind == JsonValueKind.Object && ReadEvent(item) is { } match)
            {
                events.Add(match);
            }
        }
    }

    private static VoltaFeedEvent? ReadEvent(JsonElement match)
    {
        var eventId = Long(match, "8");
        if (eventId <= 0)
        {
            return null;
        }

        return new VoltaFeedEvent(
            eventId,
            Text(match, "2") ?? "",
            Text(match, "3") ?? "",
            Time(match, "0"),
            Time(match, "28"),
            (int)Math.Clamp(Long(match, "25"), 0, 9),
            Text(match, "19"),
            Text(match, "20"),
            Text(match, "22"),
            Text(match, "29"),
            Text(match, "30"),
            match.TryGetProperty("35", out var h2h) && h2h.ValueKind is JsonValueKind.Object or JsonValueKind.Array ? h2h.GetRawText() : null);
    }

    private static string? Text(JsonElement obj, string key) =>
        obj.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.String && value.GetString() is { Length: > 0 } text ? text : null;

    private static long Long(JsonElement obj, string key)
    {
        if (!obj.TryGetProperty(key, out var value))
        {
            return 0;
        }

        return value.ValueKind switch
        {
            JsonValueKind.Number => value.TryGetInt64(out var number) ? number : 0,
            JsonValueKind.String => long.TryParse(value.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed) ? parsed : 0,
            _ => 0,
        };
    }

    private static DateTimeOffset? Time(JsonElement obj, string key) =>
        Text(obj, key) is { } text
        && DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var at)
            ? at
            : null;
}
