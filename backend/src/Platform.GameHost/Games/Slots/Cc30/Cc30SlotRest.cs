using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Games.Slots.Cc30;
using Platform.Core.Identity;
using Platform.GameHost.Games.Cc30;
using Platform.Infrastructure.Games.Slots;
using Platform.Infrastructure.Games.Slots.Cc30;

namespace Platform.GameHost.Games.Slots.Cc30;

/// <summary>
/// The cc30 slot family's history calls under the cc30 root (docs/HOP-DONG-SLOT-CC30.md §13), the same four for every version, each
/// version's answer found by its service id — CC = cc-common/_restored_scripts: the bet history (CC/r006/SlotBetHistory.ts:81-84,
/// CC/r007/SlotBaseHistory.ts:157-212), a session's summary and steps (CC/r006/SlotBetHistoryDetail.ts:187-243) and the jackpot
/// history (CC/r007/SlotJackpotHistory.ts:75-114). The three history calls send the raw token in Authorization and are answered as
/// the cc30 calls are (<see cref="Cc30Rest.AuthenticatedAsync"/>): 401 without a body for a token that names no live login, 503 without
/// one for a database that could not answer — any other status with a body would run the client's success AND error paths
/// (serviceRest.ts:104-107). The jackpot history is public: the slotlib versions' popup asks it with no Authorization at all
/// (slotlib.ts:7088-7099, eno.ServiceRest.get without a header; the bet history alone adds one, :3631) — so it answers any caller,
/// every pop it lists already public in the game. A service id no version serves is answered empty.
/// </summary>
internal static class Cc30SlotRest
{
    public const string SpinsPath = Cc30Rest.Prefix + "history/getHistoryUserSpins";
    public const string SummaryPath = Cc30Rest.Prefix + "history/getHistoryUserSpinSummary";
    public const string DetailsPath = Cc30Rest.Prefix + "history/getHistoryUserSpinDetails";
    public const string JackpotHistoryPath = Cc30Rest.Prefix + "jackpothistory/slot";

    /// <summary>The jackpot history's service id is the version's behind a prefix: "kts_", "ktmn_" for a mini game's (SlotBaseHistory.ts:146; SlotJackpotHistory.ts:85-90).</summary>
    private static readonly string[] JackpotPrefixes = ["kts_", "ktmn_"];

    /// <summary>
    /// The furthest a page may start: a player's sessions go after 30 days (a compaction), and the pops a compaction keeps
    /// (game.cc30_slot_pop_kept, V509) are far fewer than this.
    /// </summary>
    private const int MostFrom = 100_000;

    /// <summary>The longest page answered: the popups ask 6 and 8.</summary>
    private const int MostSize = 50;

    /// <summary>
    /// The most steps one detail answers: Tây Du's asks 20 at once (BetDetailHistoryProtrail9947.ts:82, 166-205), Tứ Thần Thú's 4 at a time
    /// (SlotBetHIstoryDetail9948.ts:68-90), every other version 1.
    /// </summary>
    private const int MostSteps = 20;

    public static WebApplication MapCc30SlotRest(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);
        var rest = app.Services.GetRequiredService<Cc30RestServices>();
        var history = app.Services.GetRequiredService<Cc30SlotHistoryStore>();
        var virtualBoards = app.Services.GetRequiredService<SlotVirtualBoards>();
        var games = app.Services.GetServices<ICc30Game>().OfType<Cc30SlotGame>().ToDictionary(game => game.ServiceId, StringComparer.Ordinal);
        app.MapGet(SpinsPath, (HttpContext http) => SpinsAsync(http, rest, history, games));
        app.MapGet(SummaryPath, (HttpContext http) => DetailAsync(http, rest, history, games, summary: true));
        app.MapGet(DetailsPath, (HttpContext http) => DetailAsync(http, rest, history, games, summary: false));
        app.MapGet(JackpotHistoryPath, (HttpContext http) => JackpotsAsync(http, rest, history, virtualBoards, games));
        return app;
    }

    /// <summary>
    /// <c>?serviceId&amp;from&amp;size</c>, from a row offset (SlotBaseHistory.ts:157-170): the player's finished sessions of the version,
    /// newest first, as <c>{data:{total, resultList}}</c> (:203-212). A row's session id is the one the frames name the session by; the
    /// client shows its last eight characters and asks the detail with it (SlotBetCellHistory.ts:72-91).
    /// </summary>
    private static Task SpinsAsync(HttpContext http, Cc30RestServices rest, Cc30SlotHistoryStore history, Dictionary<string, Cc30SlotGame> games) =>
        Cc30Rest.AuthenticatedAsync(http, rest, async (session, cancellationToken) =>
        {
            if (!games.TryGetValue(http.Request.Query["serviceId"].ToString(), out var game))
            {
                return new Reply<SpinsPage>(new SpinsPage(0, []));
            }

            var from = Cc30Rest.Parameter(http.Request, "from", 0, 0, MostFrom);
            var size = Cc30Rest.Parameter(http.Request, "size", 6, 1, MostSize);
            var page = await rest.Database.BoundedAsync(ct => history.SessionsAsync(session.PlayerId, game.Slot.GameId, from, size, ct), cancellationToken);
            return new Reply<SpinsPage>(new SpinsPage(
                page.Total,
                [.. page.Lines.Select(line => new SpinRow(
                    line.PublicId.ToString("D"),
                    line.OpenedAt.ToUnixTimeMilliseconds(),
                    line.TotalBet,
                    line.Coin,
                    line.Won,
                    line.BonusWon,
                    line.JackpotWon,
                    line.Option,
                    line.FreeSpins,
                    line.FreeWon,
                    game.Frames.BettingLines,
                    game.Frames.HistoryRowMetaData(line)))]));
        });

    /// <summary>
    /// <c>?serviceId&amp;psId</c>, and for a step <c>&amp;from=index&amp;size=1&amp;scroll=true</c> (SlotBetHistoryDetail.ts:187-213): the
    /// session's summary or one of its steps as <c>{data:{resultList:[item], scroll}}</c>. The steps' list rides on both: the
    /// detail reads it from the first answer it gets, and Na Tra's reader takes no absent one (SlotBetHistoryDetail9929.ts:191). A
    /// session not the player's, or no step there, is an empty <c>resultList</c>: "no detail" (SlotBetHistoryDetail.ts:217).
    /// Tứ Thần Thú's detail asks <c>size=4</c> steps from <c>from</c> and reads <c>total</c>, the session's steps ("Lượt a/total",
    /// SlotBetTableHistoryDetail9948.ts:89): the steps from there, as many as asked and the session has; every other version asks one.
    /// <c>total</c>, the session's steps, rides on every answer, the summary's too: Bí Ngô's detail reads it from each one
    /// (SlotBetHistoryDetail9801.ts:158) as the step past the last of the list and asks its <c>mode</c> (:180-189) — absent, that is a
    /// TypeError on the session's last step, at once for a session of one step; an answer of no session says 0. No other version's detail
    /// reads it (9948 the steps' answer).
    /// Tây Du's asks <c>from=0&amp;size=20</c> and keys what it gets from <c>from</c> (BetDetailHistoryProtrail9947.ts:195-201): told back.
    /// </summary>
    private static Task DetailAsync(HttpContext http, Cc30RestServices rest, Cc30SlotHistoryStore history, Dictionary<string, Cc30SlotGame> games, bool summary) =>
        Cc30Rest.AuthenticatedAsync(http, rest, async (session, cancellationToken) =>
        {
            if (!games.TryGetValue(http.Request.Query["serviceId"].ToString(), out var game)
                || !Guid.TryParse(http.Request.Query["psId"].ToString(), out var publicId))
            {
                return new Reply<DetailPage>(new DetailPage([], [], 0));
            }

            var record = await rest.Database.BoundedAsync(ct => history.SessionAsync(session.PlayerId, game.Slot.GameId, publicId, ct), cancellationToken);
            if (record is null)
            {
                return new Reply<DetailPage>(new DetailPage([], [], 0));
            }

            if (summary)
            {
                return new Reply<DetailPage>(new DetailPage([game.Frames.HistorySummary(record)], game.Frames.HistoryScroll(record), record.Steps.Count));
            }

            var from = Cc30Rest.Parameter(http.Request, "from", -1, -1, MostFrom);
            var size = Cc30Rest.Parameter(http.Request, "size", 1, 1, MostSteps);
            var userId = session.PlayerId.ToString(CultureInfo.InvariantCulture);
            var items = new List<JsonObject>();
            for (var at = from; at < from + size && game.Frames.HistoryStep(record, at, userId) is { } item; at++)
            {
                items.Add(item);
            }

            // total on every answer (Bí Ngô reads it from each one), and from on every answer too: Tây Du keys several steps by it
            // (BetDetailHistoryPortrail.js:243-244), and 🔴 Hắc Thoại Ngộ Không's detail reads it for ONE step, before its base class
            // has looked at the answer at all - `t.data.scroll[t.data.from].split(":")` to tell a respin's page from a spin's, then
            // again for the jackpot's page and for the step's mode (BetDetailHistory9831.js:106, :121-123). Absent, that is a
            // TypeError (`reading 'split'` of scroll[undefined]) the moment a player opens a step, and the page stays empty.
            return new Reply<DetailPage>(new DetailPage(items, game.Frames.HistoryScroll(record), record.Steps.Count, from));
        });

    /// <summary>
    /// <c>?serviceId=kts_…&amp;from&amp;size&amp;type=GRAND-MAJOR&amp;betIds=…</c> (SlotBaseHistory.ts:139-155): the version's pops of the tiers
    /// <c>type</c> names — of every player, every bet level: what the original made of <c>betIds</c> (10 … 60, no bet of the game) the
    /// client does not say — newest first, as <c>{total, data}</c> (:191-198; not the <c>{data:…}</c> of the others). A row is when,
    /// whose, at what bet, the pool and boost it paid, and its tier's name (SlotJackpotCellHistory.ts:54-73). Among them by time, while the
    /// game's switch is on, its virtual pops (<see cref="SlotVirtualBoards"/>, V1129): shown, never booked. No token asked: Frankenstein's
    /// and Lộc Mã Như Ý's popup sends none (slot QA on production 2026-11-21: a 401 shown as "Lỗi kết nối"), the r011 clients' one is not read.
    /// </summary>
    private static Task JackpotsAsync(
        HttpContext http, Cc30RestServices rest, Cc30SlotHistoryStore history, SlotVirtualBoards virtualBoards, Dictionary<string, Cc30SlotGame> games) =>
        Cc30Rest.RespondAsync(http, rest, async cancellationToken =>
        {
            var serviceId = http.Request.Query["serviceId"].ToString();
            var prefix = JackpotPrefixes.FirstOrDefault(prefix => serviceId.StartsWith(prefix, StringComparison.Ordinal));
            if (prefix is null || !games.TryGetValue(serviceId[prefix.Length..], out var game))
            {
                return new JackpotPage(0, []);
            }

            var tiers = TiersOf(http.Request.Query["type"].ToString(), game.Slot.Jackpots.Tiers);
            if (tiers.Count == 0)
            {
                return new JackpotPage(0, []);
            }

            var from = Cc30Rest.Parameter(http.Request, "from", 0, 0, MostFrom);
            var size = Cc30Rest.Parameter(http.Request, "size", 8, 1, MostSize);

            // The page is cut from both together: the real pops up to its end, and the crowd's of the tiers asked for.
            var real = await rest.Database.BoundedAsync(ct => history.PopsAsync(game.Slot.GameId, tiers, 0, from + size, ct), cancellationToken);
            var named = tiers.Select(JackpotTiers.Name).ToHashSet(StringComparer.Ordinal);
            var invented = (await rest.Database.BoundedAsync(ct => virtualBoards.PopsAsync(game.Slot.GameId, ct), cancellationToken))
                .Where(pop => named.Contains(pop.Description)).ToList();
            return new JackpotPage(
                real.Total + invented.Count,
                [
                    .. real.Lines.Select(line => new JackpotRow(line.At.ToUnixTimeMilliseconds(), line.DisplayName, line.TotalBet, line.Amount, JackpotTiers.Name(line.Tier)))
                        .Concat(invented.Select(pop => new JackpotRow(pop.At.ToUnixTimeMilliseconds(), pop.Name, pop.Stake, pop.Paid, pop.Description)))
                        .OrderByDescending(row => row.Time)
                        .Skip(from).Take(size),
                ]);
        });

    /// <summary>The tiers a <c>type</c> names, dash-separated ("GRAND-MAJOR", Config9929.ts:135), of those the version runs; every one when it names none.</summary>
    private static List<JackpotTier> TiersOf(string type, IReadOnlyList<JackpotTier> runs) =>
        string.IsNullOrEmpty(type)
            ? [.. runs]
            : [.. runs.Where(tier => type.Split('-').Contains(JackpotTiers.Name(tier), StringComparer.Ordinal))];

    // -------------------------------------------------------------------------------------------------------------------------------
    // The answers' shapes: every name as the client reads it, written out (CLAUDE.md §2).
    // -------------------------------------------------------------------------------------------------------------------------------

    private sealed record SpinsPage(
        [property: JsonPropertyName("total")] long Total,
        [property: JsonPropertyName("resultList")] IReadOnlyList<SpinRow> ResultList);

    /// <summary>
    /// What a row shows and its dots (cc-common r006/SlotBetCellHistory.ts:73, r006/DotsHistory.ts:50-53, r110/BetCellHistoryModule.ts:93-151,
    /// DotsHistory9929.ts:24-31, DotHistory9801.ts:22-27): the bonus, jackpot and free dots, the free option chosen, the lines of a version
    /// paying fixed lines. No top-up dot (no version of the family has one but Na Tra, whose dots read the option) and no promotion wallet.
    /// <c>betDenom</c> is the coin the session was played at, as the session's own row keeps it: a cell that has the node draws it with no
    /// arithmetic of its own (K/T244/BetCellHistory.js:51-52 parseInt(t.betDenom)), so a row without it drew "NaN" (621 on the real client,
    /// e2e/genb-ngokhong-flow.mjs step 8); a cell without the node ignores it.
    /// </summary>
    private sealed record SpinRow(
        [property: JsonPropertyName("sessionId")] string SessionId,
        [property: JsonPropertyName("time")] long Time,
        [property: JsonPropertyName("totalBetAmount")] long TotalBetAmount,
        [property: JsonPropertyName("betDenom")] long BetDenom,
        [property: JsonPropertyName("totalWinAmount")] long TotalWinAmount,
        [property: JsonPropertyName("totalBonusWinAmount")] long TotalBonusWinAmount,
        [property: JsonPropertyName("totalJpWinAmount")] long TotalJpWinAmount,
        [property: JsonPropertyName("selectedOption")] int SelectedOption,
        [property: JsonPropertyName("freeGameTotal")] int FreeGameTotal,
        [property: JsonPropertyName("totalFreeWinAmount")] long TotalFreeWinAmount,
        [property: JsonPropertyName("bettingLines"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] JsonNode? BettingLines,
        [property: JsonPropertyName("metaData"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] JsonObject? MetaData = null);

    private sealed record DetailPage(
        [property: JsonPropertyName("resultList")] IReadOnlyList<JsonObject> ResultList,
        [property: JsonPropertyName("scroll")] JsonArray Scroll,
        [property: JsonPropertyName("total")] int Total,
        [property: JsonPropertyName("from"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? From = null);

    private sealed record JackpotPage(
        [property: JsonPropertyName("total")] long Total,
        [property: JsonPropertyName("data")] IReadOnlyList<JackpotRow> Data);

    /// <summary>A time in milliseconds as a number: the cell reads it with no parseInt (SlotJackpotCellHistory.ts:54-73).</summary>
    private sealed record JackpotRow(
        [property: JsonPropertyName("time")] long Time,
        [property: JsonPropertyName("dn")] string DisplayName,
        [property: JsonPropertyName("betAmt")] long BetAmount,
        [property: JsonPropertyName("jpAmt")] long JackpotAmount,
        [property: JsonPropertyName("jpType")] string JackpotType);
}
