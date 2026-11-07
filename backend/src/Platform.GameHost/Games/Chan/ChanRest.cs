using System.Text.Json.Nodes;
using Games.Chan;
using Platform.GameHost.Games.Cc30;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games.Chan;
using Platform.Protocol.Chan;

namespace Platform.GameHost.Games.Chan;

/// <summary>
/// Chắn's history popup under the cc30 prefix (docs/HOP-DONG-CHAN.md §11.6): <c>history/getUserHistoryChan?gameId=ktc_7992&amp;size=5&amp;curPage=N</c>
/// with the raw token in Authorization (PopupHistory7992.ts:230-246) — a page of the settled rounds the player was dealt in, newest first, each as the
/// popup reads it (HistoryItem7992.ts:102-167, PopupHistory7992.ts:353-502). Answered as <see cref="Cc30Rest"/> answers (401 / 503 without a body).
/// </summary>
internal static class ChanRest
{
    public const string HistoryPath = Cc30Rest.Prefix + ChanWire.HistoryPath;

    /// <summary>The most rounds a page holds, and the deepest page asked for.</summary>
    public const int PageLimit = 20;

    public const int MostPages = 200;

    public static WebApplication MapChanRest(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);
        var common = app.Services.GetRequiredService<Cc30RestServices>();
        var store = app.Services.GetRequiredService<ChanRoundStore>();
        var database = app.Services.GetRequiredService<DatabaseWork>();

        // The answer is built outside the route handler (ASP0016, as LobbyEndpoints).
        app.MapGet(HistoryPath, (HttpContext http) => HistoryAsync(http, common, store, database));
        return app;
    }

    private static Task HistoryAsync(HttpContext http, Cc30RestServices common, ChanRoundStore store, DatabaseWork database) =>
        Cc30Rest.AuthenticatedAsync(http, common, async (player, cancellationToken) =>
        {
            var size = Cc30Rest.Parameter(http.Request, "size", 5, 1, PageLimit);
            var page = Cc30Rest.Parameter(http.Request, "curPage", 1, 1, MostPages);
            var (total, rounds) = await database.BoundedAsync(ct => store.ReadPlayerHistoryAsync(player.PlayerId, (page - 1) * size, size, ct), cancellationToken);
            return new JsonObject
            {
                ["data"] = new JsonObject
                {
                    ["curPage"] = page,
                    ["totalPage"] = (total + size - 1) / size,
                    ["resultList"] = new JsonArray([.. rounds.Select(round => (JsonNode)Line(round, player.PlayerId))]),
                },
            };
        });

    /// <summary>
    /// One settled round as the popup reads it: its number, time, stake, rule, players, the player's money (<c>winLoss</c>), đền làng
    /// (<c>bustedType</c>), the winner's cards in pairs (<c>playerWinCards</c>, as <c>xc</c>; empty for a draw), its calls judged
    /// (<c>mainCuoc</c>, <c>subCuocs</c>, <c>xuongInvalids</c>, points), its faults, who was flagged, and the round's cap (<c>ram</c>).
    /// </summary>
    internal static JsonObject Line(ChanRoundRead read, long playerId)
    {
        ArgumentNullException.ThrowIfNull(read);
        var round = read.Round;
        var place = read.PlaceOf(playerId);
        var result = Settlement.Settle(round, read.Terms, read.Cap, read.Holds);
        var winner = round.Winner;
        var verdict = round.Verdict;
        var json = new JsonObject
        {
            ["gameNum"] = ChanWire.GameNumber(read.Gn),
            ["time"] = (read.EndedAt ?? read.StartedAt).ToUnixTimeMilliseconds(),
            ["tableBet"] = read.Terms.Stake,
            ["tableType"] = (int)read.Terms.Rule,
            ["totalPlayer"] = read.PlayerIds.Length,
            ["winLoss"] = place >= 0 && read.Nets.Length > place ? read.Nets[place] : 0,
            ["bustedType"] = read.Terms.CoversTable ? 1 : 2,
            ["playerWinCards"] = winner is { } at ? ChanView.WinnerCards(read, round, at) : string.Empty,
            ["cardsHighlight"] = winner is not null ? ChanView.Highlight(round) : string.Empty,
            ["xuongInvalids"] = new JsonArray([.. (verdict?.Invalid ?? []).Select(pattern => (JsonNode)(int)pattern)]),
            ["allXuongPoint"] = verdict?.Called.Points ?? 0,
            ["allErrorPoint"] = result.PenaltyPoints,
            ["uPhatPoint"] = UnderLeastPenalty(read, verdict),
            ["uMinPoint"] = read.Terms.Rule is WinRule.FourSeven or WinRule.FourEleven ? Settlement.LeastWinPoints : 0,
            ["point"] = result.WinPoints > 0 ? result.WinPoints : -result.PenaltyPoints,
            ["playerWinErrors"] = new JsonArray([.. (winner is { } who ? round.Seats[who].Faults.Distinct() : []).Select(fault => (JsonNode)ChanView.Code(fault))]),
            ["otherPunishes"] = new JsonArray([.. Enumerable.Range(0, round.SeatCount)
                .Where(seat => seat != place && round.Seats[seat].Flagged)
                .Select(seat => (JsonNode)ChanView.Eui(read.PlayerIds[seat]))]),
            ["allBao"] = round.DrawnBy == DrawReason.AllFlagged,
            ["isPlayerU"] = winner is { } won && won == place,
            ["ram"] = read.Cap,
            ["limitBustedTimes"] = read.Terms.MostPoints,
        };

        // The calls the reading confirmed, the highest first with its points, the others with what each adds (help picture IMG-TT).
        if (verdict is not null && verdict.Valid.Count > 0)
        {
            var valid = verdict.Valid.OrderByDescending(pattern => Patterns.Rules[pattern].Points).ToList();
            json["mainCuoc"] = new JsonObject { ["id"] = (int)valid[0], ["point"] = Patterns.Rules[valid[0]].Points };
            json["subCuocs"] = new JsonArray([.. valid.Skip(1).Select(pattern => (JsonNode)new JsonObject
            {
                ["id"] = (int)pattern,
                ["point"] = Patterns.Rules[pattern].ExtraPoints,
            })]);
        }

        // The player flagged (bị báo): the fault that flagged it and the cards it was committed with, as its seat recorded it.
        if (place >= 0 && round.Seats[place].Flagged
            && round.Seats[place].Faults.FirstOrDefault(fault => Faults.WeightOf(fault) == FaultWeight.Flags) is var flagging && flagging != default)
        {
            json["punishedInfo"] = new JsonObject { ["errorCode"] = ChanView.Code(flagging), ["cardIds"] = new JsonArray() };
        }

        return json;
    }

    /// <summary>What a right call under the least points cost under 4-7 / 4-11 (help picture IMG-HD1); 0 otherwise.</summary>
    private static int UnderLeastPenalty(ChanRoundRead read, CallVerdict? verdict) =>
        verdict is { Outcome: CallOutcome.Right } && verdict.Points < Settlement.LeastWinPoints
            ? read.Terms.Rule switch
            {
                WinRule.FourSeven => 7,
                WinRule.FourEleven => 11,
                _ => 0,
            }
            : 0;
}
