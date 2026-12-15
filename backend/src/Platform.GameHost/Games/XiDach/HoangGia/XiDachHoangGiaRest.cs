using System.Globalization;
using System.Text.Json.Nodes;
using Games.XiDach;
using Platform.Core.Identity;
using Platform.Core.Time;
using Platform.GameHost.Games.Cc30;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games.XiDach;
using Platform.Protocol.XiDach.HoangGia;

namespace Platform.GameHost.Games.XiDach.HoangGia;

/// <summary>
/// Xì Hoàng Gia's REST calls under the cc30 prefix (<see cref="Cc30Rest"/>, docs/HOP-DONG-XI-HOANG-GIA.md §10): its player history on the path every
/// cc30 bundle shares (<see cref="XiDachHoangGiaHistory"/>, by gameId) and its top winners. The client calls nothing else (no last results, no statistics,
/// no players list, no jackpot). The bodies are <see cref="XiDachHoangGiaRestBodies"/>'; answered as <see cref="Cc30Rest"/> answers (401 / 503 without a body).
/// </summary>
internal static class XiDachHoangGiaRest
{
    public const string TopWinnersPath = Cc30Rest.Prefix + XiDachHoangGiaWire.TopWinnersPath;

    /// <summary>The most rounds or winners one answer holds: the most the client asks for (PopupTopWinner3966.ts size 100).</summary>
    public const int PageLimit = 100;

    /// <summary>The history popup's reads: the store, under 422, comes with the game (<see cref="XiDachHoangGiaHosting.AddXiDachHoangGia"/>).</summary>
    public static IServiceCollection AddXiDachHoangGiaRest(this IServiceCollection services) =>
        services.AddSingleton<ICc30History>(provider => new XiDachHoangGiaHistory(
            provider.GetRequiredKeyedService<XiDachRoundStore>(XiDachVariants.HoangGiaGameId), provider.GetRequiredService<DatabaseWork>()));

    public static WebApplication MapXiDachHoangGiaRest(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);
        const short gameId = XiDachVariants.HoangGiaGameId;
        var rest = new Rest(
            app.Services.GetRequiredService<Cc30RestServices>(),
            app.Services.GetRequiredKeyedService<XiDachRoundStore>(gameId),
            app.Services.GetRequiredService<BusinessCalendar>(),
            app.Services.GetRequiredService<TimeProvider>(),
            // The virtual top: with the guests on; its own switch — the bot settings' TopOn, or the option — at each answer
            // (XiDachVirtualTop.Shows: the compose line may be gone, the admin's switch rules).
            app.Services.GetRequiredKeyedService<XiDachBotOptions>(gameId) is { Enabled: true }
                ? app.Services.GetRequiredKeyedService<XiDachVirtualTop>(gameId)
                : null);

        // The answer is built outside the route handler: the ASP0016 analyzer reads a Task<object> returned by a lambda nested in a handler as the
        // handler's own (as LobbyEndpoints).
        app.MapGet(TopWinnersPath, (HttpContext http) => TopWinnersAsync(http, rest));
        return app;
    }

    /// <summary>
    /// The day's top winners: what each wallet netted over today's business day's settled rounds, above 0 only, best first — with the virtual top
    /// on (<see cref="XiDachBotOptions.VirtualTopEnabled"/>), ranked by amount among its racers (<see cref="XiDachVirtualTop"/>), each real winner
    /// with its own amount.
    /// </summary>
    private static Task TopWinnersAsync(HttpContext http, Rest rest) => Cc30Rest.AuthenticatedAsync(http, rest.Common, async (_, cancellationToken) =>
    {
        var count = Cc30Rest.Parameter(http.Request, "size", PageLimit, 1, PageLimit);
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

        return XiDachHoangGiaRestBodies.TopWinners([.. winners.Select(winner => new XiDachHoangGiaWinner(winner.DisplayName, winner.Net, Cc30Rest.AvatarOf(winner.PlayerId)))]);
    });

    /// <summary>What the calls are answered from; <see cref="Top"/> only while the virtual top is on.</summary>
    private sealed record Rest(Cc30RestServices Common, XiDachRoundStore Store, BusinessCalendar Calendar, TimeProvider Time, XiDachVirtualTop? Top);
}

/// <summary>Xì Hoàng Gia's history popup on the paths every cc30 bundle shares (<see cref="ICc30History"/>, gameId ktrng_3966).</summary>
internal sealed class XiDachHoangGiaHistory(XiDachRoundStore store, DatabaseWork database) : ICc30History
{
    public string GameId => XiDachHoangGiaWire.HistoryGameId;

    /// <summary><c>history/getLastResult</c>: asked by nothing in the bundle (docs/HOP-DONG-XI-HOANG-GIA.md §10): answered with no result.</summary>
    public Task<object> LastResultsAsync(HttpRequest request, Session player, CancellationToken cancellationToken) =>
        Task.FromResult<object>(new JsonObject { ["data"] = new JsonObject { ["resultList"] = new JsonArray() } });

    /// <summary>PH:122-265: params gameId, size 1, curPage, type 1; one settled round a page. An open round has no result yet, a refunded one none to show.</summary>
    public async Task<object> UserHistoryAsync(HttpRequest request, Session player, CancellationToken cancellationToken)
    {
        var size = Cc30Rest.Parameter(request, "size", 1, 1, XiDachHoangGiaRest.PageLimit);
        var page = Cc30Rest.Parameter(request, "curPage", 1, 1, XiDachRoundStore.MaxPlayerRounds);
        var history = await database.BoundedAsync(ct => store.ReadPlayerHistoryAsync(player.PlayerId, (page - 1) * size, size, ct), cancellationToken);
        return XiDachHoangGiaRestBodies.UserHistory(
            [.. history.Rounds.Select(round => RoundOf(round, player.PlayerId, history.Names))],
            page,
            (history.Total + size - 1) / size);
    }

    /// <summary>
    /// A settled round as the player's history shows it: the dealer's hand, the player's hands — each with its result word and what each gate won or
    /// lost by the rules (a hand's main bet its result times its stake, a pair fifteen times its stake or the stake lost: what the table showed at
    /// the round's end) — and its cross bets with the cards they rode on. Everything here has turned over: the round is settled.
    /// </summary>
    internal static XiDachHoangGiaHistoryRound RoundOf(XiDachRoundRow round, long playerId, IReadOnlyDictionary<long, string> names)
    {
        ArgumentNullException.ThrowIfNull(round);
        ArgumentNullException.ThrowIfNull(names);
        if (round.Status != XiDachRoundStatus.Settled)
        {
            throw new ArgumentException($"Xi Dach round {round.Id} is not settled: its history is not to be told.", nameof(round));
        }

        var settlement = XiDachRoundStore.SettlementOf(round);
        var stakes = round.StakesOf(playerId);
        var hands = new List<XiDachHoangGiaHistoryHand>();
        foreach (var hand in round.Hands.Where(hand => hand.Key.PlayerId == playerId).OrderBy(hand => hand.Key.HandNo))
        {
            var main = round.MainOn(hand.Key);
            if (main <= 0)
            {
                continue;
            }

            var result = settlement.Results[hand.Key];
            var sides = new List<XiDachHoangGiaHistoryGate>();
            if (hand.Key.HandNo == 0 && stakes.DealerPair > 0)
            {
                sides.Add(Pair(XiDachHoangGiaSoloView.DealerPairGate, stakes.DealerPair, settlement.DealerPair));
            }

            if (stakes.PlayerPairs[hand.Key.HandNo] is var pair and > 0)
            {
                sides.Add(Pair(XiDachHoangGiaSoloView.PlayerPairGate, pair, Showdown.IsPair(hand.Cards)));
            }

            hands.Add(new XiDachHoangGiaHistoryHand(
                hand.Key.HandNo,
                CardsOf(hand.Cards, Hand.PlayerAge),
                StatusOf(result),
                new XiDachHoangGiaHistoryGate(MainGate, main, checked(main * (int)result)),
                sides));
        }

        var crosses = stakes.Crosses
            .Where(cross => cross.Value > 0)
            .OrderBy(cross => cross.Key)
            .Select(cross =>
            {
                var target = round.Hands.Single(hand => hand.Key == new HandKey(cross.Key, 0));
                var won = Showdown.IsPair(target.Cards);
                return new XiDachHoangGiaHistoryCross(
                    names.GetValueOrDefault(cross.Key) ?? cross.Key.ToString(CultureInfo.InvariantCulture),
                    cross.Value,
                    Won(won, cross.Value),
                    [.. target.Cards.Select(card => card.Code)]);
            })
            .ToList();

        return new XiDachHoangGiaHistoryRound(
            round.Solo,
            round.Gn,
            round.OpensAt.ToUnixTimeMilliseconds(),
            CardsOf(round.DealerCards, Hand.DealerAge),
            hands,
            crosses);
    }

    /// <summary>The main bet's row (gateType 0): the popup adds a solo hand's main bet under this number itself (PH:203-212).</summary>
    private const int MainGate = 0;

    private static XiDachHoangGiaHistoryGate Pair(int gate, long stake, bool won) => new(gate, stake, Won(won, stake));

    /// <summary>A pair bet's result, signed: fifteen times the stake when the pair is there, the stake lost when not.</summary>
    private static long Won(bool won, long stake) => won ? checked(stake * (Paytable.PairReturnMultiple - 1)) : -stake;

    /// <summary>A finished hand: every card turned over, its final total, its strength word (a hand that ended under its age is "non").</summary>
    private static XiDachHoangGiaHistoryCards CardsOf(IReadOnlyList<Card> cards, int age)
    {
        var hand = Hand.Of(cards);
        return new XiDachHoangGiaHistoryCards(
            [.. cards.Select(card => card.Code)],
            hand.Total.ToString(CultureInfo.InvariantCulture),
            XiDachHoangGiaSoloView.Strength(hand, done: true, age));
    }

    private static string StatusOf(HandResult result) => result switch
    {
        HandResult.WinDouble => XiDachHoangGiaRestBodies.HistoryWinDouble,
        HandResult.Win => XiDachHoangGiaRestBodies.HistoryWin,
        HandResult.Tie => XiDachHoangGiaRestBodies.HistoryTie,
        HandResult.Lose => XiDachHoangGiaRestBodies.HistoryLose,
        _ => XiDachHoangGiaRestBodies.HistoryLoseDouble,
    };
}
