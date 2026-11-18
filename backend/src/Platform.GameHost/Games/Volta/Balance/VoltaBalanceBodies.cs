using System.Globalization;
using System.Text.Json.Nodes;
using Games.Volta;
using Games.Volta.Balance;
using Platform.GameHost.Games.Volta.Classic;
using Platform.Infrastructure.Games.Live.Money;

namespace Platform.GameHost.Games.Volta.Balance;

/// <summary>Where the 325 page is pointed (absolute, built from the request's host): its two sockets.</summary>
/// <param name="Home">The home socket (settings <c>"4"</c>, no query: the page adds <c>/?token=&amp;playerId=</c>): <c>wss://host/ws/volta-s</c>.</param>
/// <param name="Bet">The bet socket (settings <c>"7"</c>): <c>wss://host/ws/volta-s-bet</c>.</param>
internal sealed record VoltaBalanceUrls(string Home, string Bet)
{
    public static VoltaBalanceUrls On(string host) => new($"wss://{host}{VoltaBalancePaths.HomeSocket}", $"wss://{host}{VoltaBalancePaths.BetSocket}");
}

/// <summary>The 325 shell's paths on the game host (Caddy: <c>/volta-s/*</c> to the game host; <c>/ws/*</c> already is).</summary>
internal static class VoltaBalancePaths
{
    /// <summary>The page's REST base (endpoints.json <c>volta_balance.apiDomain</c>, patch #55).</summary>
    public const string Rest = "/volta-s";

    public const string HomeSocket = "/ws/volta-s";

    public const string BetSocket = "/ws/volta-s-bet";
}

/// <summary>
/// The bodies of the 325 page's REST calls (docs/HOP-DONG-VOLTA.md §7), each with exactly the fields the page reads, keyed as it reads them
/// (string numbers for the provider's positional objects, names where it reads names). Every body is answered 200 but a game in maintenance
/// (the settings' 418, the one error the page reads, r003/JVoltaHttp.ts:55-66): anything else re-logs the page in 10 s later
/// (r003/JVoltaHttpManager.ts:270-296). Pure.
/// </summary>
internal static class VoltaBalanceBodies
{
    /// <summary>The page's chips (r004/JVoltaBettingView.ts:109), listed in the settings as the provider lists its defaults.</summary>
    public static readonly long[] Chips = [1_000, 10_000, 50_000, 100_000, 500_000, 5_000_000, 20_000_000];

    /// <summary>The rows of the ranking sent: the page fills as many as its scene has and drops the rest (r008/JVoltaRankPopup.ts:80-88).</summary>
    public const int RankingRows = 20;

    /// <summary>The most bets a page of the bet history asks (<c>size=15</c>, r007; the core's own ceiling above it).</summary>
    public const int MostHistory = 50;

    /// <summary>
    /// The settings (<c>/agents/123/settings</c>, r003/JVoltaHttp.ts:505-524): <c>"4"</c> the home socket, <c>"7"</c> the bet socket, <c>"6"</c>
    /// the most a side takes — one chip above the rules' 50 000 000, for the page refuses a click that would make it AT the maximum
    /// (<c>stake + chip &gt;= maxStake</c>, r008/JVoltaTeamView.ts:119). <c>"0"</c>, <c>"1"</c>, <c>"5"</c> are read and not used.
    /// </summary>
    public static JsonObject Settings(VoltaBalanceUrls urls)
    {
        ArgumentNullException.ThrowIfNull(urls);
        var limits = new VoltaBalanceRules().Limits;
        return new JsonObject
        {
            ["0"] = 0,
            ["1"] = new JsonArray([.. Chips.Select(chip => (JsonNode?)chip)]),
            ["4"] = new JsonArray(urls.Home),
            ["5"] = limits.LeastBet,
            ["6"] = limits.MostPerGate + limits.StakeUnit,
            ["7"] = urls.Bet,
        };
    }

    /// <summary>The game in maintenance: <c>{"errorCode":418}</c>, answered with a 503 (the page reads it in its error path only).</summary>
    public static JsonObject Maintenance() => new() { ["errorCode"] = 418 };

    /// <summary>
    /// The player, as all three user calls read it: <c>/user/?token=</c> (r003/JVoltaHttpManager.ts:145-204: strips every "." of <c>"3"</c>
    /// and divides by 1000), <c>/user?token=</c> and <c>/user/balance</c> (r003/JVoltaHttp.ts:75-148: <c>Number("3")</c> is the balance in
    /// THOUSANDS, the label 1000 × it, r008/JVoltaUserInfoView.ts:49-56). One string serves both readings: the thousands with exactly three
    /// decimals (<c>"10049.000"</c> — 10049 for one, "10049000" / 1000 for the other); a whole number would read 1000 times too small in the
    /// first. ASP.NET routes <c>/user/</c> and <c>/user</c> alike, so one body it must be. <c>"5"</c> is the player's id, which the page puts in
    /// its home socket's URL. Shown, never summed.
    /// </summary>
    public static JsonObject User(long playerId, string displayName, long balance) => new()
    {
        ["1"] = displayName,
        ["2"] = Currency,
        ["3"] = Thousands(balance),
        ["4"] = "Active",
        ["5"] = playerId.ToString(CultureInfo.InvariantCulture),
    };

    /// <summary>Whole coins in thousands, three decimals always: 10 049 000 ⇒ <c>"10049.000"</c>, 1 234 567 ⇒ <c>"1234.567"</c>.</summary>
    public static string Thousands(long coins) => (coins / 1000m).ToString("0.000", CultureInfo.InvariantCulture);

    /// <summary>
    /// <c>/statistics/player</c> (r003/JVoltaHttp.ts:465-495; r004/JVoltaBettingView.ts:226-229): the player's stakes on the match shown and what
    /// they win at the version's rate — one row always, zeros without a position (an empty row would read as NaN).
    /// </summary>
    public static JsonArray PlayerStatistics(IReadOnlyDictionary<short, long>? stakes)
    {
        var home = stakes?.GetValueOrDefault(VoltaGates.IdOf(VoltaGate.Home)) ?? 0;
        var away = stakes?.GetValueOrDefault(VoltaGates.IdOf(VoltaGate.Away)) ?? 0;
        return
        [
            new JsonObject
            {
                ["homeStake"] = home,
                ["homeWinning"] = VoltaPaytable.WinningOf(home, VoltaBalanceRules.WinBp),
                ["awayStake"] = away,
                ["awayWinning"] = VoltaPaytable.WinningOf(away, VoltaBalanceRules.WinBp),
            },
        ];
    }

    /// <summary><c>/events</c> (r003/JVoltaHttp.ts:240-296): the match shown as type 1 tells it, in a list; none yet ⇒ an empty one.</summary>
    public static JsonArray Events(VoltaBalanceMatchShown? match, DateTimeOffset now) =>
        match is null ? [] : [VoltaBalanceFrames.Match(match, now)];

    /// <summary>
    /// <c>/user/bet-history?page=&amp;size=</c> (r003/JVoltaHttp.ts:336-388; r007/JVoltaHistoryItem.ts:76-94): the totals of the page's rounds
    /// and each round of the player's, keyed by position — the match, when it was bet, the teams and winner (from the result), the side
    /// bet, the stake, what was refunded, what was paid back, and the status the page translates (<c>Won</c>, <c>Lost</c>, <c>Refunded</c>).
    /// <c>"4"</c> counts all the player's rounds, for the page's paging.
    /// </summary>
    public static JsonObject BetHistory(LivePlayerRounds rounds)
    {
        ArgumentNullException.ThrowIfNull(rounds);
        var bets = new JsonArray();
        long refunds = 0, accepted = 0, paid = 0;
        foreach (var round in rounds.Rounds)
        {
            var refunded = round.Status is LiveBetRoundStatus.Voided;
            var result = round.ResultRaw is { } raw ? VoltaResult.TryRead(raw) : null;
            var returned = round.Returned ?? 0;
            var refund = refunded ? round.Stake : 0;
            var payout = refunded ? 0 : returned;
            refunds += refund;
            accepted += round.Stake;
            paid += payout;
            bets.Add(new JsonObject
            {
                ["1"] = round.SessionId,
                ["2"] = VoltaClassicFrames.Iso(round.FirstBetAt),
                ["3"] = result?.Home ?? "",
                ["4"] = result?.Away ?? "",
                ["5"] = "",
                ["6"] = "",
                ["7"] = result is { } decided ? (int)decided.Winner : 0,
                ["8"] = SideOf(round.Stakes),
                ["9"] = round.Stake,
                ["10"] = refund,
                ["11"] = round.Stake,
                ["12"] = payout,
                ["13"] = refunded ? "Refunded" : returned > 0 ? "Won" : "Lost",
            });
        }

        return new JsonObject
        {
            ["1"] = refunds,
            ["2"] = accepted,
            ["3"] = paid,
            ["4"] = rounds.Count,
            ["5"] = bets,
        };
    }

    /// <summary>The jackpot's pops (<c>/jackpot/history</c>, r003/JVoltaHttp.ts:389-432): none — ours pays nobody (Q-V7).</summary>
    public static JsonObject JackpotHistory() => new() { ["1"] = new JsonArray() };

    /// <summary>A pop's winners (<c>/jackpot/history/&lt;id&gt;/player</c>, r003/JVoltaHttp.ts:433-464): none; <c>"3"</c> must be a list.</summary>
    public static JsonObject JackpotWinners() => new() { ["3"] = new JsonArray() };

    /// <summary>The ranking (<c>volta_balance.getTopWinning</c>, r003/JVoltaHttp.ts:554-570): <c>{"message":"Success","data":[{displayName,total}]}</c>.</summary>
    public static JsonObject Ranking(IEnumerable<(string Name, long Score)> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);
        var data = new JsonArray();
        foreach (var (name, score) in rows)
        {
            data.Add(new JsonObject { ["displayName"] = name, ["total"] = score });
        }

        return new JsonObject { ["message"] = "Success", ["data"] = data };
    }

    private const string Currency = "VND";

    /// <summary>The side a round was bet on, as the history names it (one side a round: the gates exclude each other, Q-V3).</summary>
    private static string SideOf(IReadOnlyDictionary<short, long> stakes) =>
        stakes.GetValueOrDefault(VoltaGates.IdOf(VoltaGate.Home)) > 0 ? "Home"
        : stakes.GetValueOrDefault(VoltaGates.IdOf(VoltaGate.Away)) > 0 ? "Away"
        : "";
}
