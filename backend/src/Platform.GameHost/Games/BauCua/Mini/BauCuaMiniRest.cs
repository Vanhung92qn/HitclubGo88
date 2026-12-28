using System.Text.Json.Serialization;
using Games.BauCua;
using Games.BauCua.Mini;
using Platform.Core.Identity;
using Platform.Core.Time;
using Platform.GameHost.Games.Bots;
using Platform.GameHost.Games.Cc30;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games.BauCua;
using Platform.Protocol.BauCua.Mini;

namespace Platform.GameHost.Games.BauCua.Mini;

/// <summary>
/// Bầu Cua Mini's REST calls under the cc30 prefix (<see cref="Cc30Rest"/>, docs/cong/go88/HOP-DONG-BAU-CUA-MINI.md §7): the two
/// history popups on the paths every cc30 bundle shares (<see cref="BauCuaMiniHistory"/>, by <c>gameId</c>), its jackpot history and
/// its top winners. Answered as <see cref="Cc30Rest"/> answers (401 / 503 without a body). The client's files are cited from
/// <c>Client/hitclub/assets/scripts/</c>, as the contract cites them: STA = T360/StaticPopupController5998.js,
/// HIS = T360/HistoryPopupController5998.js, JPH = T360/HistoryJackpot5998.js, TOP = T360/TopPopupController5998.js.
/// </summary>
internal static class BauCuaMiniRest
{
    /// <summary>JPH:69-78: the jackpot history popup's own path, asked with no Authorization at all.</summary>
    public const string JackpotHistoryPath = Cc30Rest.Prefix + "jackpothistory/rng";

    /// <summary>TOP:31-41: "action/" + GAME_ID + "/getTopWinnersInfo", with the raw token in Authorization.</summary>
    public const string TopWinnersPath = Cc30Rest.Prefix + BauCuaMiniWire.TopWinnersPath;

    /// <summary>The longest page answered anywhere: the popups ask 10 (STA, TOP), 6 (JPH) and 1 (HIS).</summary>
    public const int PageLimit = 100;

    /// <summary>The furthest a jackpot page may start: a game pops a handful of times a day, far fewer than this.</summary>
    private const int MostFrom = 100_000;

    /// <summary>
    /// Mini's history reads. The stores and the jackpot are the game's keyed services
    /// (<see cref="BauCuaMiniServiceCollectionExtensions.AddBauCuaMini"/>), already registered when this runs.
    /// </summary>
    public static IServiceCollection AddBauCuaMiniRest(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        return services
            .AddSingleton<ICc30History>(provider => new BauCuaMiniHistory(
                provider.GetRequiredKeyedService<BauCuaHistoryStore>(BauCuaMiniWire.GameId),
                provider.GetRequiredService<DatabaseWork>()))
            .AddSingleton(provider => new BauCuaMiniVirtualTop(
                provider.GetRequiredKeyedService<BauCuaHistoryStore>(BauCuaMiniWire.GameId),
                provider.GetRequiredService<DatabaseWork>(),
                provider.GetRequiredService<BotSettingsCache>(),
                provider.GetRequiredService<BusinessCalendar>()));
    }

    public static WebApplication MapBauCuaMiniRest(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);
        var rest = new Rest(
            app.Services.GetRequiredService<Cc30RestServices>(),
            app.Services.GetRequiredKeyedService<BauCuaHistoryStore>(BauCuaMiniWire.GameId),
            app.Services.GetRequiredService<BauCuaMiniVirtualTop>(),
            app.Services.GetRequiredKeyedService<BauCuaJackpot>(BauCuaMiniWire.GameId),
            app.Services.GetRequiredService<BusinessCalendar>(),
            app.Services.GetRequiredService<TimeProvider>());

        // The answers are built outside the route handlers: the ASP0016 analyzer reads a Task<object> returned by a lambda
        // nested in a handler as the handler's own (as LobbyEndpoints).
        app.MapGet(TopWinnersPath, (HttpContext http) => TopWinnersAsync(http, rest));
        app.MapGet(JackpotHistoryPath, (HttpContext http) => JackpotsAsync(http, rest));
        return app;
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // The calls
    // ---------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// TOP:31-88 (params size 10): <c>data.winners[]</c> of {rank, displayName, winAmount}, which the popup sorts by rank
    /// itself; it reads nothing else — no avatar. The net winnings of today's business day, above 0 only, as Sicbo's and Tài
    /// Xỉu's ranking (<see cref="BauCuaHistoryStore.ReadTopWinnersAsync"/>: the crowd and the test accounts left out), ranked
    /// together with the day's racers of the crowd (<see cref="BauCuaMiniVirtualTop"/>) before the cut to the page.
    /// </summary>
    private static Task TopWinnersAsync(HttpContext http, Rest rest) => Cc30Rest.AuthenticatedAsync(http, rest.Common, async (_, cancellationToken) =>
    {
        var count = Cc30Rest.Parameter(http.Request, "size", 10, 1, PageLimit);
        var now = rest.Time.GetUtcNow();
        var day = rest.Calendar.BusinessDayOf(now);
        var winners = await rest.Common.Database.BoundedAsync(
            ct => rest.Store.ReadTopWinnersAsync(rest.Calendar.StartOf(day), rest.Calendar.StartOf(day.AddDays(1)), count, ct),
            cancellationToken);
        var racers = await rest.Top.StandingsAsync(now, cancellationToken);
        return new Reply<TopWinnersData>(new TopWinnersData(
        [
            .. winners.Concat(racers.Select(racer => new BauCuaWinner(racer.PlayerId, racer.DisplayName, racer.Won)))
                .OrderByDescending(winner => winner.Net).ThenBy(winner => winner.PlayerId)
                .Take(count)
                .Select((winner, index) => new Winner(index + 1, winner.DisplayName, winner.Net)),
        ]));
    });

    /// <summary>
    /// JPH:65-110 (params serviceId=ktmn_5998, from = 6 × (page − 1), size 6, type DAILOC-DAICAT): the game's pops, newest first,
    /// as <c>{total, data}</c> at the top level — not the <c>{data:…}</c> of the other calls (JPH:83-107 reads <c>t.total</c>). A row
    /// is one pop as the popup shows it: when it was decided, the name that took the LARGEST share of it, that name's stake in the
    /// round and what IT won — not the whole pool, which it shared —, and the tier's code. Mini has one pool, Đại Lộc
    /// (<see cref="BauCuaMiniWire.PopType"/>): <c>type</c> is told back by name, and a request naming neither tier is answered
    /// empty. No Authorization: the popup sends none, and every pop it lists is public in the game already.
    /// A pop nobody took a share of (the ask stood with nobody on the gate) has no row: there is no name to show.
    /// </summary>
    private static Task JackpotsAsync(HttpContext http, Rest rest) => Cc30Rest.RespondAsync(http, rest.Common, async cancellationToken =>
    {
        var tiers = http.Request.Query["type"].ToString();
        if (!string.IsNullOrEmpty(tiers) && !tiers.Split('-').Contains(BauCuaMiniWire.PopType, StringComparer.Ordinal))
        {
            return new JackpotPage(0, []);
        }

        var from = Cc30Rest.Parameter(http.Request, "from", 0, 0, MostFrom);
        var size = Cc30Rest.Parameter(http.Request, "size", 6, 1, PageLimit);
        var (pops, count) = await rest.Jackpot.HistoryAsync(size, from, cancellationToken);
        return new JackpotPage(
            count,
            [.. pops.Where(pop => pop.Winners.Count > 0).Select(pop => new JackpotRow(
                pop.At.ToUnixTimeMilliseconds(),
                pop.Winners[0].DisplayName,
                pop.Winners[0].Stake,
                pop.Winners[0].Won,
                BauCuaMiniWire.PopType))]);
    });

    /// <summary>What the calls are answered from.</summary>
    private sealed record Rest(
        Cc30RestServices Common,
        BauCuaHistoryStore Store,
        BauCuaMiniVirtualTop Top,
        BauCuaJackpot Jackpot,
        BusinessCalendar Calendar,
        TimeProvider Time);

    // ---------------------------------------------------------------------------------------------------------------------
    // The answers' shapes: every name as the client reads it, written out (CLAUDE.md §2).
    // ---------------------------------------------------------------------------------------------------------------------

    /// <summary>STA:53-70, 97-112: one item a round, the three animals as CELLS wrapped in objects the popup reads <c>type</c> of.</summary>
    internal sealed record LastResultsData([property: JsonPropertyName("resultList")] IReadOnlyList<LastResult> ResultList);

    internal sealed record LastResult(
        [property: JsonPropertyName("gameNum")] string GameNum,
        [property: JsonPropertyName("timeMilli")] long TimeMilli,
        [property: JsonPropertyName("symbolList")] IReadOnlyList<Symbol> SymbolList,
        [property: JsonPropertyName("jpTn")] int JackpotTicketNumber);

    /// <summary>STA:103-105 reads <c>IconFrames[o.type - 1]</c> of each item: a cell, 1..6, and nothing else of the object.</summary>
    internal sealed record Symbol([property: JsonPropertyName("type")] int Type);

    internal sealed record UserHistoryData(
        [property: JsonPropertyName("resultList")] IReadOnlyList<UserRound> ResultList,
        [property: JsonPropertyName("totalPage")] int TotalPage,
        [property: JsonPropertyName("curPage")] int CurPage);

    /// <summary>
    /// HIS:158-177: one round a page. <c>code</c> is copied into the popup's own item and never drawn — the round's number, as the
    /// live answer carries it. <c>jpTns</c> is left out but on a round this player took a share of a pop in (HIS:180-190 turns the
    /// "won the jackpot" title on from the numbers ALONE, so a losing range on an ordinary round would boast of money no ledger paid).
    /// </summary>
    internal sealed record UserRound(
        [property: JsonPropertyName("code")] string Code,
        [property: JsonPropertyName("gameNum")] string GameNum,
        [property: JsonPropertyName("timeMilli")] long TimeMilli,
        [property: JsonPropertyName("items")] IReadOnlyList<UserGate> Items,
        [property: JsonPropertyName("gain")] long Gain,
        [property: JsonPropertyName("result")] IReadOnlyList<string> Result,
        [property: JsonPropertyName("jpTns"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? JackpotTickets);

    /// <summary>HIS:206-227, 249-268: the gate as a NAME, its stake, and what it won less its stake, signed.</summary>
    internal sealed record UserGate(
        [property: JsonPropertyName("code")] string Code,
        [property: JsonPropertyName("value")] long Value,
        [property: JsonPropertyName("gain")] long Gain);

    private sealed record TopWinnersData([property: JsonPropertyName("winners")] IReadOnlyList<Winner> Winners);

    /// <summary>TOP:54-72: rank (parsed as an int), displayName (trimmed) and winAmount.</summary>
    private sealed record Winner(
        [property: JsonPropertyName("rank")] int Rank,
        [property: JsonPropertyName("displayName")] string DisplayName,
        [property: JsonPropertyName("winAmount")] long WinAmount);

    private sealed record JackpotPage(
        [property: JsonPropertyName("total")] long Total,
        [property: JsonPropertyName("data")] IReadOnlyList<JackpotRow> Data);

    /// <summary>JPH:92-100, 134-143: a time in milliseconds, the name, and two amounts the popup runs through Number().</summary>
    private sealed record JackpotRow(
        [property: JsonPropertyName("time")] long Time,
        [property: JsonPropertyName("dn")] string DisplayName,
        [property: JsonPropertyName("betAmt")] long BetAmount,
        [property: JsonPropertyName("jpAmt")] long JackpotAmount,
        [property: JsonPropertyName("jpType")] string JackpotType);
}

/// <summary>Mini's two history popups on the paths every cc30 bundle shares (<see cref="ICc30History"/>, gameId ktmn_5998).</summary>
internal sealed class BauCuaMiniHistory(BauCuaHistoryStore store, DatabaseWork database) : ICc30History
{
    public string GameId => BauCuaMiniWire.LobbyGameId;

    /// <summary>
    /// STA:30-70 (params gameId, size 10): <c>data.resultList[]</c> of {gameNum, timeMilli, symbolList, jpTn}, newest first. The
    /// three animals go as CELLS (<see cref="BauCuaMiniGates.CellOf"/>) wrapped in <c>{type}</c>: STA:103 reads <c>o.type</c> of each
    /// item, as the popup's own live row builds them (STA:115-120). <c>jpTn</c> is the round's lucky number, which the popup pads to
    /// six digits itself (RNGBaseUtil.formatJackpotNo); every round of this version has one (V910), so the label is never empty.
    /// </summary>
    public async Task<object> LastResultsAsync(HttpRequest request, Session? player, CancellationToken cancellationToken)
    {
        var count = Cc30Rest.Parameter(request, "size", 10, 1, BauCuaMiniRest.PageLimit);
        var results = await database.BoundedAsync(ct => store.ReadLastResultsAsync(count, ct), cancellationToken);
        return new Reply<BauCuaMiniRest.LastResultsData>(new BauCuaMiniRest.LastResultsData(
            [.. results.Select(result => new BauCuaMiniRest.LastResult(
                Cc30Rest.GameNum(result.Gn),
                result.OpensAt.ToUnixTimeMilliseconds(),
                [.. Animals(result.Dice).Select(gate => new BauCuaMiniRest.Symbol(BauCuaMiniGates.CellOf(gate)))],
                result.LuckyNumber ?? throw new InvalidOperationException($"Bầu Cua Mini round #{result.Gn} has no lucky number.")))]));
    }

    /// <summary>
    /// HIS:130-177 (params gameId, size 1, curPage): <c>data.curPage</c>, <c>data.totalPage</c> and one round in
    /// <c>data.resultList</c> — {code, gameNum, timeMilli, items [{code: the gate's NAME, value: its stake, gain: what it won less
    /// its stake, signed}], gain, result: the three animals as NAMES, jpTns}. A player's settled rounds only.
    /// <c>jpTns</c> — "&lt;first ticket&gt;|&lt;last ticket&gt;|&lt;lucky number&gt;" — rides only on a round this player took a
    /// share of a pop in (docs/cong/go88/HOP-DONG-BAU-CUA-MINI.md §6): its tickets are what its stake bought
    /// (<see cref="BauCuaMiniTickets"/>), the block ending at the lucky number, so the popup's own comparison turns the title on.
    /// </summary>
    public async Task<object> UserHistoryAsync(HttpRequest request, Session player, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(player);
        var size = Cc30Rest.Parameter(request, "size", 1, 1, BauCuaMiniRest.PageLimit);
        var page = Cc30Rest.Parameter(request, "curPage", 1, 1, BauCuaHistoryStore.MaxPlayerRounds);
        var history = await database.BoundedAsync(
            ct => store.ReadPlayerHistoryAsync(player.PlayerId, (page - 1) * size, size, ct),
            cancellationToken);
        return new Reply<BauCuaMiniRest.UserHistoryData>(new BauCuaMiniRest.UserHistoryData(
            [.. history.Rounds.Select(round => new BauCuaMiniRest.UserRound(
                Cc30Rest.GameNum(round.Gn),
                Cc30Rest.GameNum(round.Gn),
                round.FirstBetAt.ToUnixTimeMilliseconds(),
                [.. round.Gates.Select(gate => new BauCuaMiniRest.UserGate(BauCuaMiniGates.NameOfGate(gate.Gate), gate.Stake, gate.Net))],
                round.Net,
                [.. Animals(round.Dice).Select(BauCuaMiniGates.NameOfGate)],
                TicketsOf(round)))],
            (history.Total + size - 1) / size,
            page));
    }

    /// <summary>The round's three animals as the family writes them, in the order they were drawn.</summary>
    private static int[] Animals(Dice dice) => [(int)dice.First, (int)dice.Second, (int)dice.Third];

    /// <summary>
    /// The player's ticket block on a round that popped for it: "&lt;first&gt;|&lt;last&gt;|&lt;lucky number&gt;". Nothing on any
    /// other round — the popup reads no money, only these three numbers.
    /// </summary>
    private static string? TicketsOf(BauCuaPlayerRound round)
    {
        if (round.JackpotWon <= 0 || round.LuckyNumber is not { } lucky)
        {
            return null;
        }

        return BauCuaMiniTickets.BlockEndingAt(lucky, BauCuaMiniTickets.CountFor(round.Stake)) is { } block
            ? $"{block.From}|{block.To}|{lucky}"
            : null;
    }
}
