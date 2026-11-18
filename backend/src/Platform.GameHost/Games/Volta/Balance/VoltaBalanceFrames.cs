using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Games.Volta;
using Games.Volta.Balance;
using Platform.GameHost.Games.Volta.Classic;
using Platform.Infrastructure.Games.Volta;

namespace Platform.GameHost.Games.Volta.Balance;

/// <summary>A frame the 325 page sends on its bet socket (r003/JVoltaEventSocket.ts:34-47, 85-99): a ping, or a bet.</summary>
internal abstract record VoltaBalanceUp
{
    /// <summary><c>{"cmd":0,"d":{"n":N}}</c>.</summary>
    public sealed record Ping(long N) : VoltaBalanceUp;

    /// <summary><c>{"cmd":1,"d":{"o":"h"|"a","a":&lt;coins&gt;,"t":&lt;ticket&gt;,"m":&lt;match&gt;}}</c> — no request id: each click its own bet.</summary>
    public sealed record Bet(VoltaGate Side, long Amount, long EventId) : VoltaBalanceUp;
}

/// <summary>
/// The 325 page's socket frames (docs/HOP-DONG-VOLTA.md §8–§9), in the provider's shape. The home socket: <c>{"1":type,"3":payload}</c> —
/// type 1 the match (a positional array), 3 the results strip, 4 the provider's jackpot (display only, Q-V7), 99 the player's own payout;
/// never type 2 (no balancing, Q-V2). The bet socket: <c>{"cmd","c","d"}</c>, every answer <c>c: 200</c> — the page is silent on any other
/// code but 418 (maintenance) and 500. Pure.
/// </summary>
internal static class VoltaBalanceFrames
{
    /// <summary>The page reads only the first 50 cells of the strip (r005/JVoltaHistoriesStatics.ts:64-78; the scene's 50).</summary>
    public const int MostStrip = 50;

    /// <summary>The jackpot's game number as the provider sends it (the capture: <c>"1": 3</c>; the page does not read it).</summary>
    public const int JackpotGame = 3;

    /// <summary>A match's array is this long: its last field is the server's clock (<c>[36]</c>).</summary>
    private const int MatchFields = 37;

    /// <summary>Type 1, SESSION_CHANGE: the match the page shows, its only element read (r003/JVoltaSocket.ts:150-217).</summary>
    public static string Session(VoltaBalanceMatchShown match, DateTimeOffset now) =>
        Envelope(1, new JsonArray(Match(match, now))).ToJsonString();

    /// <summary>
    /// One match as the page reads it (r003/JVoltaSocket.ts:155-217; the provider's positions): 0 the start as shown · 1 playing · 2/3 the
    /// teams · 8 the match · 22 the clip, only while playing · 24 [home money, away money, home people, away people] · 25 the winner (0 for a
    /// refunded round) and 28 the finish, once settled · 34 the status · 35 the head-to-head · 36 the server's clock. Field 7 (the market) is
    /// left out: the page reads its odds from it and uses them nowhere (HOP-DONG-VOLTA §13.2).
    /// </summary>
    public static JsonArray Match(VoltaBalanceMatchShown shown, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(shown);
        var match = shown.Match;
        var fields = new JsonNode?[MatchFields];
        fields[0] = VoltaClassicFrames.Iso(match.ShownStart);
        fields[1] = shown.IsLive;
        fields[2] = match.Home;
        fields[3] = match.Away;
        fields[8] = match.EventId;
        if (shown.VideoLink is { Length: > 0 } link)
        {
            fields[22] = link;
        }

        fields[24] = new JsonArray(match.Totals.HomeMoney, match.Totals.AwayMoney, match.Totals.HomeUsers, match.Totals.AwayUsers);
        if (shown.Status == VoltaBalanceStatus.Settled)
        {
            fields[25] = match.Winner is { } winner ? (int)winner : 0;
            fields[28] = VoltaClassicFrames.Iso(match.FinishesAt ?? now);
        }

        fields[34] = StatusOf(shown.Status);
        fields[35] = HeadToHead(shown.HeadToHeadJson);
        fields[36] = VoltaClassicFrames.Iso(now);
        return [.. fields];
    }

    /// <summary>The status as the page compares it: <c>"Active"</c>, <c>"Finished"</c> (the provider's spelling), <c>"Settled"</c>.</summary>
    public static string StatusOf(VoltaBalanceStatus status) => status switch
    {
        VoltaBalanceStatus.Active => "Active",
        VoltaBalanceStatus.Finished => "Finished",
        _ => "Settled",
    };

    /// <summary>Type 3, ALL_STATISTIC_CHANGE: the results strip, newest first (r003/JVoltaSocket.ts:218-222).</summary>
    public static string Strip(IReadOnlyList<VoltaResult> newestFirst) => Envelope(3, StripOf(newestFirst)).ToJsonString();

    /// <summary>The strip and its counts, as type 3 and the statistics REST carry them.</summary>
    public static JsonObject StripOf(IReadOnlyList<VoltaResult> newestFirst)
    {
        ArgumentNullException.ThrowIfNull(newestFirst);
        var shown = newestFirst.Take(MostStrip).ToList();
        var home = shown.Count(result => result.Winner == VoltaGate.Home);
        var away = shown.Count - home;
        return new JsonObject
        {
            ["winTeams"] = new JsonArray([.. shown.Select(result => (JsonNode?)(result.Winner == VoltaGate.Home ? "H" : "A"))]),
            ["homeWinCount"] = home,
            ["awayWinCount"] = away,
            ["homePercentage"] = shown.Count == 0 ? 0 : (int)Math.Round(home * 100.0 / shown.Count, MidpointRounding.AwayFromZero),
            ["awayPercentage"] = shown.Count == 0 ? 0 : (int)Math.Round(away * 100.0 / shown.Count, MidpointRounding.AwayFromZero),
        };
    }

    /// <summary>Type 4, JACKPOT: the provider's jackpot as the feed last saw it — display only (Q-V7).</summary>
    public static string Jackpot(VoltaBalanceJackpot jackpot) => Envelope(4, JackpotOf(jackpot)).ToJsonString();

    /// <summary>The jackpot as type 4 and the jackpot REST carry it: <c>"2"</c> the amount, <c>"3"</c> won, <c>"4"</c> the five reels.</summary>
    public static JsonObject JackpotOf(VoltaBalanceJackpot jackpot)
    {
        ArgumentNullException.ThrowIfNull(jackpot);
        return new JsonObject
        {
            ["1"] = JackpotGame,
            ["2"] = jackpot.Amount,
            ["3"] = jackpot.Won,
            ["4"] = new JsonArray([.. jackpot.Slots.Select(slot => (JsonNode?)slot)]),
        };
    }

    /// <summary>Type 99, PAYOUT: what the player's settled round gave back (<c>"0"</c>; &gt; 0 plays the win, 0 the loss), the match in <c>"2"</c>.</summary>
    public static string Payout(long returned, long eventId) =>
        Envelope(99, new JsonObject { ["0"] = returned, ["1"] = 0, ["2"] = eventId }).ToJsonString();

    /// <summary>A frame of the bet socket read: a ping, a bet, or null for anything else (read, never answered).</summary>
    public static VoltaBalanceUp? ReadUp(string text)
    {
        try
        {
            using var document = JsonDocument.Parse(text);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("cmd", out var cmd) || !Whole(cmd, out var command)
                || !root.TryGetProperty("d", out var data) || data.ValueKind != JsonValueKind.Object)
            {
                return null;
            }

            return command switch
            {
                0 => data.TryGetProperty("n", out var n) && Whole(n, out var number) && number >= 0 ? new VoltaBalanceUp.Ping(number) : null,
                1 => data.TryGetProperty("o", out var side) && side.ValueKind == JsonValueKind.String && SideOf(side.GetString()) is { } gate
                    && data.TryGetProperty("a", out var amount) && Whole(amount, out var coins) && coins > 0
                    && data.TryGetProperty("m", out var match) && Whole(match, out var eventId)
                        ? new VoltaBalanceUp.Bet(gate, coins, eventId)
                        : null,
                _ => null,
            };
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>The answer to a ping: <c>cmd 0</c> — the page pings again 5 s later (r003/JVoltaEventSocket.ts:69-71).</summary>
    public static string Pong(long n) => new JsonObject { ["cmd"] = 0, ["c"] = 200, ["d"] = new JsonObject { ["n"] = n } }.ToJsonString();

    /// <summary>
    /// The answer to a bet (r001/JVoltaController.ts:273-287; r008/JVoltaTeamView.ts:150-155): <c>c: 200</c>, the side, the status —
    /// <c>"Active"</c> taken, <c>"Declined"</c> not, <c>"Pending"</c> not known —, the stake and what it wins (numbers).
    /// </summary>
    public static string BetAnswer(VoltaGate side, string status, long stake) =>
        new JsonObject { ["cmd"] = 1, ["c"] = 200, ["d"] = BetData(side, status, stake) }.ToJsonString();

    /// <summary>The bet's data, also the body of the HTTP bet (r003/JVoltaHttp.ts:297-335).</summary>
    public static JsonObject BetData(VoltaGate side, string status, long stake) => new()
    {
        ["outcome"] = side == VoltaGate.Home ? "h" : "a",
        ["status"] = status,
        ["stake"] = stake,
        ["winning"] = status == Taken ? VoltaPaytable.WinningOf(stake, VoltaBalanceRules.WinBp) : 0,
    };

    /// <summary>The game in maintenance, on the bet socket: <c>c: 418</c> (the page shows maintenance and goes back to the lobby).</summary>
    public static string Maintenance() => new JsonObject { ["cmd"] = 1, ["c"] = 418 }.ToJsonString();

    public const string Taken = "Active";

    public const string Declined = "Declined";

    public const string Pending = "Pending";

    /// <summary>A whole number of the page's frame: a JSON number only (TryGetInt64 on a string THROWS, it does not answer false).</summary>
    private static bool Whole(JsonElement element, out long value)
    {
        value = 0;
        return element.ValueKind == JsonValueKind.Number && element.TryGetInt64(out value);
    }

    private static VoltaGate? SideOf(string? letter) => letter switch
    {
        "h" => VoltaGate.Home,
        "a" => VoltaGate.Away,
        _ => null,
    };

    /// <summary>The provider's head-to-head object (<c>"1"</c>…<c>"6"</c>), or null when the feed saw none or it is not an object.</summary>
    private static JsonObject? HeadToHead(string? json)
    {
        if (string.IsNullOrEmpty(json))
        {
            return null;
        }

        try
        {
            return JsonNode.Parse(json) is JsonObject h2h ? h2h : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static JsonObject Envelope(int type, JsonNode payload) => new() { ["1"] = type, ["3"] = payload };
}

/// <summary>
/// The provider's 325 jackpot as the page is shown it: the amount, whether it just popped (the page plays its animation only — nobody is
/// paid, Q-V7), the five reels (1–5, "V O L T A"). Before the feed saw any, a fixed set per match that never spells VOLTA (no RNG).
/// </summary>
internal sealed record VoltaBalanceJackpot(long Amount, bool Won, IReadOnlyList<int> Slots)
{
    /// <summary>The reels that spell the word (V O L T A) — the provider's pop.</summary>
    public static readonly IReadOnlyList<int> Word = [1, 2, 3, 4, 5];

    /// <summary>The feed's last sighting, or — none yet — nothing and a fixed set of reels for <paramref name="eventId"/>.</summary>
    public static VoltaBalanceJackpot Of(VoltaFeedRow? feed, long eventId)
    {
        if (feed is { JackpotAmount: { } amount, JackpotSlots: { } slots } && SlotsOf(slots) is { } read)
        {
            return new VoltaBalanceJackpot(amount, feed.JackpotWon, read);
        }

        return new VoltaBalanceJackpot(feed?.JackpotAmount ?? 0, false, Fixed(eventId));
    }

    /// <summary>Five reels drawn from <paramref name="eventId"/>'s digits in base 5, never the word.</summary>
    public static IReadOnlyList<int> Fixed(long eventId)
    {
        var slots = new int[5];
        var rest = Math.Abs(eventId);
        for (var i = 0; i < slots.Length; i++)
        {
            slots[i] = (int)(rest % 5) + 1;
            rest /= 5;
        }

        if (slots.SequenceEqual(Word))
        {
            slots[^1] = 1;
        }

        return slots;
    }

    private static int[]? SlotsOf(string slots)
    {
        var parts = slots.Split(',');
        if (parts.Length != 5)
        {
            return null;
        }

        var read = new int[5];
        for (var i = 0; i < parts.Length; i++)
        {
            if (!int.TryParse(parts[i], NumberStyles.None, CultureInfo.InvariantCulture, out read[i]) || read[i] is < 1 or > 5)
            {
                return null;
            }
        }

        return read;
    }
}
