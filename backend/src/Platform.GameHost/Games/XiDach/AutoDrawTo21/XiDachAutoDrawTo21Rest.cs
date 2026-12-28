using System.Globalization;
using System.Text.Json.Nodes;
using Games.XiDach;
using Platform.Core.Identity;
using Platform.Core.Time;
using Platform.GameHost.Games.Cc30;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games.XiDach;
using Platform.Protocol.XiDach.AutoDrawTo21;

namespace Platform.GameHost.Games.XiDach.AutoDrawTo21;

/// <summary>
/// AutoDrawTo21's REST calls under the cc30 prefix (<see cref="Cc30Rest"/>, docs/cong/go88/HOP-DONG-XI-DACH.md §6) — the portal's door rewrites the
/// bundle's own paths there (deploy/portal/Caddyfile, <c>@genbKtekRest</c>): its player history on the path every cc30 bundle shares
/// (<see cref="XiDachAutoDrawTo21History"/>, by gameId) and its top winners. The bodies are <see cref="XiDachAutoDrawTo21RestBodies"/>'; answered as
/// <see cref="Cc30Rest"/> answers (401 / 503 without a body).
/// </summary>
internal static class XiDachAutoDrawTo21Rest
{
    public const string TopWinnersPath = Cc30Rest.Prefix + XiDachAutoDrawTo21Wire.TopWinnersPath;

    /// <summary>The most rounds or winners one answer holds (the top winners popup asks for 10, TOP:86-100).</summary>
    public const int PageLimit = 100;

    public static WebApplication MapXiDachAutoDrawTo21Rest(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);
        const short GameId = XiDachVariants.AutoDrawTo21GameId;
        var rest = new Rest(
            app.Services.GetRequiredService<Cc30RestServices>(),
            app.Services.GetRequiredKeyedService<XiDachRoundStore>(GameId),
            app.Services.GetRequiredService<BusinessCalendar>(),
            app.Services.GetRequiredService<TimeProvider>(),
            // The virtual top: with the guests on; its own switch — the bot settings', or the option — at each answer (XiDachVirtualTop.Shows).
            app.Services.GetRequiredKeyedService<XiDachBotOptions>(GameId) is { Enabled: true }
                ? app.Services.GetRequiredKeyedService<XiDachVirtualTop>(GameId)
                : null);

        // The answer is built outside the route handler: the ASP0016 analyzer reads a Task<object> returned by a lambda nested in a handler as the
        // handler's own (as LobbyEndpoints).
        app.MapGet(TopWinnersPath, (HttpContext http) => TopWinnersAsync(http, rest));
        return app;
    }

    /// <summary>
    /// The day's top winners (TOP:125-156): what each wallet netted over today's business day's settled rounds, above 0 only, best first — with
    /// the virtual top on, ranked by amount among its racers (<see cref="XiDachVirtualTop"/>), each real winner with its own amount.
    /// </summary>
    private static Task TopWinnersAsync(HttpContext http, Rest rest) => Cc30Rest.AuthenticatedAsync(http, rest.Common, async (_, cancellationToken) =>
    {
        var count = Cc30Rest.Parameter(http.Request, "size", 10, 1, PageLimit);
        var now = rest.Time.GetUtcNow();
        var day = rest.Calendar.BusinessDayOf(now);
        IEnumerable<XiDachDayWinner> winners = await rest.Common.Database.BoundedAsync(
            ct => rest.Store.ReadTopWinnersAsync(rest.Calendar.StartOf(day), rest.Calendar.StartOf(day.AddDays(1)), count, ct),
            cancellationToken);
        if (rest.Top is { } top && top.Shows())
        {
            winners = winners.Concat(await top.StandingsAsync(now, cancellationToken))
                .OrderByDescending(winner => winner.Net).ThenBy(winner => winner.PlayerId).Take(count);
        }

        return XiDachAutoDrawTo21RestBodies.TopWinners([.. winners.Select(winner => new XiDachAutoDrawTo21Winner(winner.DisplayName, winner.Net))]);
    });

    /// <summary>What the calls are answered from; <see cref="Top"/> only while the guests are on.</summary>
    private sealed record Rest(Cc30RestServices Common, XiDachRoundStore Store, BusinessCalendar Calendar, TimeProvider Time, XiDachVirtualTop? Top);
}

/// <summary>AutoDrawTo21's history popup on the paths every cc30 bundle shares (<see cref="ICc30History"/>, gameId ktc_7994).</summary>
internal sealed class XiDachAutoDrawTo21History(XiDachRoundStore store, DatabaseWork database) : ICc30History
{
    public string GameId => XiDachAutoDrawTo21Wire.HistoryGameId;

    /// <summary><c>history/getLastResult</c>: asked by nothing in the bundle: answered with no result.</summary>
    public Task<object> LastResultsAsync(HttpRequest request, Session? player, CancellationToken cancellationToken) =>
        Task.FromResult<object>(new JsonObject { ["data"] = new JsonObject { ["resultList"] = new JsonArray() } });

    /// <summary>HIS:190-209: params gameId, size 1, curPage; one settled round a page. An open round has no result yet, a refunded one none to show.</summary>
    public async Task<object> UserHistoryAsync(HttpRequest request, Session player, CancellationToken cancellationToken)
    {
        var size = Cc30Rest.Parameter(request, "size", 1, 1, XiDachAutoDrawTo21Rest.PageLimit);
        var page = Cc30Rest.Parameter(request, "curPage", 1, 1, XiDachRoundStore.MaxPlayerRounds);
        var history = await database.BoundedAsync(ct => store.ReadPlayerHistoryAsync(player.PlayerId, (page - 1) * size, size, ct), cancellationToken);
        return XiDachAutoDrawTo21RestBodies.UserHistory(
            [.. history.Rounds.Select(round => RoundOf(round, player.PlayerId, history.Names))],
            page,
            (history.Total + size - 1) / size);
    }

    /// <summary>
    /// A settled round as the player's history shows it (HIS:288-397): the dealer's hand, the player's hand with its main bet's and its pair
    /// bets' rows — what each won or lost by the rules (the main bet its result times its stake, a pair fifteen times its stake or the stake
    /// lost) — and its cross bets with the hands they rode on. Everything here has turned over: the round is settled.
    /// </summary>
    internal static XiDachAutoDrawTo21HistoryRound RoundOf(XiDachRoundRow round, long playerId, IReadOnlyDictionary<long, string> names)
    {
        ArgumentNullException.ThrowIfNull(round);
        ArgumentNullException.ThrowIfNull(names);
        if (round.Status != XiDachRoundStatus.Settled)
        {
            throw new ArgumentException($"Xi Dach round {round.Id} is not settled: its history is not to be told.", nameof(round));
        }

        var settlement = XiDachRoundStore.SettlementOf(round);
        var stakes = round.StakesOf(playerId);
        var main = round.MainOn(playerId);
        var hand = round.Hands.SingleOrDefault(row => row.PlayerId == playerId);
        var gates = new List<XiDachAutoDrawTo21HistoryGate>();
        XiDachAutoDrawTo21HistoryCards? mine = null;
        if (main > 0 && hand is not null)
        {
            gates.Add(new XiDachAutoDrawTo21HistoryGate(MainGate, main, checked(main * (int)settlement.Results[playerId])));
            if (stakes.DealerPair > 0)
            {
                gates.Add(Pair(XiDachAutoDrawTo21Wire.DealerPairGate, stakes.DealerPair, settlement.DealerPair));
            }

            if (stakes.PlayerPair is var pair and > 0)
            {
                gates.Add(Pair(XiDachAutoDrawTo21Wire.PlayerPairGate, pair, Showdown.IsPair(hand.Cards)));
            }

            mine = CardsOf(hand.Cards, Hand.PlayerAge);
        }

        var crosses = stakes.Crosses
            .Where(cross => cross.Value > 0)
            .OrderBy(cross => cross.Key)
            .Select(cross =>
            {
                var target = round.Hands.Single(row => row.PlayerId == cross.Key);
                return new XiDachAutoDrawTo21HistoryCross(
                    names.GetValueOrDefault(cross.Key) ?? cross.Key.ToString(CultureInfo.InvariantCulture),
                    cross.Value,
                    Won(Showdown.IsPair(target.Cards), cross.Value),
                    CardsOf(target.Cards, Hand.PlayerAge));
            })
            .ToList();

        return new XiDachAutoDrawTo21HistoryRound(round.Gn, round.OpensAt.ToUnixTimeMilliseconds(), CardsOf(round.DealerCards, Hand.DealerAge), mine, gates, crosses);
    }

    /// <summary>The main bet's row: gateType 0; the pairs' 1 and 2 (HIS:310-322).</summary>
    private const int MainGate = 0;

    private static XiDachAutoDrawTo21HistoryGate Pair(int gate, long stake, bool won) => new(gate, stake, Won(won, stake));

    /// <summary>A pair bet's result, signed: fifteen times the stake when the pair is there, the stake lost when not.</summary>
    private static long Won(bool won, long stake) => won ? checked(stake * (Paytable.PairReturnMultiple - 1)) : -stake;

    /// <summary>A finished hand: every card turned over, its final total, its strength word (a hand that ended under its age is "non").</summary>
    private static XiDachAutoDrawTo21HistoryCards CardsOf(IReadOnlyList<Card> cards, int age)
    {
        var hand = Hand.Of(cards);
        return new XiDachAutoDrawTo21HistoryCards(
            [.. cards.Select(card => card.Code)],
            hand.Total.ToString(CultureInfo.InvariantCulture),
            XiDachAutoDrawTo21View.Strength(hand, done: true, age));
    }
}
