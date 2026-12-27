using Platform.Core.Time;
using Platform.GameHost.Games.Live.Chat;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games.Jackpot;
using Platform.Infrastructure.Games.Live.Money;
using Platform.Protocol.Live;
using Platform.Protocol.Slots;

namespace Platform.GameHost.Games.Live.GenerationB;

/// <summary>
/// The jackpot of one gen-B Live game in the host (docs/THIET-KE-HU.md §13.10, model A, version 2 — LAB ONLY): whether it runs
/// (<see cref="JackpotSwitch"/>), what the virtual table adds to a round's decision (<see cref="AtClose"/>, asked by the round driver:
/// <see cref="LiveBetStore.DecidePortalJackpotAsync"/>), and what the narrator and the history read. It pops nothing itself: an operator asks,
/// the round's decision answers, in the database, before the round is settled.
/// <para>
/// While the source its rounds come from tells its own jackpot (<see cref="LiveSourceJackpotStore"/>, V812), that one is told in every place
/// instead — the pool, the lobby's row, the history —, and the portal's own rests. A pop of that source is shared at the table by the round
/// driver too (V813): with the round's result when it is known whole then, as any pop; else once the source tells it, and the room is told
/// who was paid (<see cref="PaidLate"/>).
/// </para>
/// </summary>
/// <remarks>
/// A read of the narrator's is a display beside the round and never holds it up: within <see cref="ReadBudget"/>, or the round is told
/// without it. Off, nothing is read, and every frame says a pool of 0, which the pages skip.
/// </remarks>
internal sealed class LiveGenerationBJackpot<TGame> : ILivePortalJackpot
    where TGame : class, ILiveGenerationBGame
{
    /// <summary>The longest the narrator waits for the pool, or for a round's pop.</summary>
    public static readonly TimeSpan ReadBudget = TimeSpan.FromSeconds(1);

    /// <summary>The pops a page's history lists: neither page pages through them.</summary>
    public const int PopsListed = 20;

    private static readonly TimeSpan LogWindow = TimeSpan.FromSeconds(10);

    private readonly TGame _game;
    private readonly LiveGenerationBGuests<TGame> _guests;
    private readonly JackpotStore _store;
    private readonly LiveSourceJackpotStore _source;
    private readonly ILivestreamChat _chat;
    private readonly ILiveRulesCatalog _rules;
    private readonly DatabaseWork _database;
    private readonly BusinessCalendar _calendar;
    private readonly TimeProvider _time;
    private readonly ILogger _logger;
    private readonly LogThrottle _unread;

    public LiveGenerationBJackpot(
        TGame game,
        IConfiguration configuration,
        LiveGenerationBGuests<TGame> guests,
        JackpotStore store,
        LiveSourceJackpotStore source,
        ILivestreamChat chat,
        ILiveRulesCatalog rules,
        DatabaseWork database,
        BusinessCalendar calendar,
        TimeProvider time,
        ILogger<LiveGenerationBJackpot<TGame>> logger)
    {
        ArgumentNullException.ThrowIfNull(game);
        _game = game;
        _guests = guests;
        _store = store;
        _source = source;
        _chat = chat;
        _rules = rules;
        _database = database;
        _calendar = calendar;
        _time = time;
        _logger = logger;
        _unread = new LogThrottle(time, LogWindow);
        var (on, off) = JackpotSwitch.Read(configuration, game.GameId);
        Runs = on;
        if (on)
        {
            LiveGenerationBLog.JackpotOn(logger, game.Name);
        }
        else if (JackpotSwitch.Asked(configuration, game.GameId))
        {
            LiveGenerationBLog.JackpotRefused(logger, game.Name, off ?? "it may not run");
        }
    }

    public short GameId => _game.GameId;

    public bool Runs { get; }

    /// <summary>
    /// The guests' chips of our <paramref name="round"/>, every one of them down by its close: what every page's totals showed. Nobody while
    /// the virtual table is off or hidden by the bot settings: the players' stakes alone then add, and share a pop. Null while this host
    /// cannot tell the guests yet: a round it showed bare is not decided as one the others showed full.
    /// </summary>
    public JackpotClose? AtClose(LiveBetRoundRecord round)
    {
        if (!_guests.Enabled || !LiveBotKnobs.Shown(_guests.Knobs))
        {
            return JackpotClose.Nothing;
        }

        if (_guests.RoundOf(round) is not { } drawn)
        {
            return null;
        }

        var names = drawn.Guests.ToDictionary(guest => guest.PlayerId, guest => guest.Name);
        return new JackpotClose(
            drawn.Bets.Aggregate(0L, (sum, bet) => checked(sum + bet.Amount)),
            drawn.Bets.GroupBy(bet => (int)bet.Gate).ToDictionary(
                gate => gate.Key,
                gate => (IReadOnlyList<JackpotStake>)
                [
                    .. gate.GroupBy(bet => bet.PlayerId)
                        .Select(bets => new JackpotStake(bets.Key, names[bets.Key], bets.Sum(bet => bet.Amount)))
                        .OrderBy(stake => stake.PlayerId),
                ]));
    }

    /// <summary>A line of the room's own a player paid, the largest share first: the round's result showed no pop, and its money came by itself.</summary>
    public void PaidLate(LiveSourcePopPaid paid)
    {
        ArgumentNullException.ThrowIfNull(paid);
        try
        {
            var gate = _rules.RulesOf(GameId)?.GateWords(paid.Gate) ?? paid.Gate.ToString(System.Globalization.CultureInfo.InvariantCulture);
            foreach (var player in paid.Players)
            {
                _chat.TellNotice(GameId, LiveGenerationBWords.PaidLate(paid.SessionId, gate, player.DisplayName, player.Won));
            }
        }
        catch (Exception ex)
        {
            // The money is paid whatever the room is told.
            LiveGenerationBLog.ChatNotTold(_logger, ex, _game.Name, 0);
        }
    }

    /// <summary>
    /// The pool now, the source's own while it tells one; null when the jackpot is off or it could not be read within <see cref="ReadBudget"/>.
    /// </summary>
    public Task<long?> PoolAsync(CancellationToken cancellationToken) =>
        ReadAsync(
            "pool",
            async token => await _source.ReadPoolAsync(GameId, token) ?? (await _store.ReadPoolAsync(GameId, token))?.Amount,
            cancellationToken);

    /// <summary>
    /// The pop of our round <paramref name="roundId"/>, if it popped: its gate and each player's share, by player. Null for a round that popped
    /// nothing, and for one whose pop could not be read in time — its money is paid, and the history has it.
    /// </summary>
    public Task<LiveGenerationBPopped?> PoppedAsync(long roundId, CancellationToken cancellationToken) =>
        ReadAsync(
            "pop",
            async token => await _store.ReadPoppedAsync(GameId, roundId, token) is { } pop
                ? new LiveGenerationBPopped(
                    _game.EidOf(checked((short)pop.Gate)),
                    (await _store.ReadSharesAsync(pop.Id, int.MaxValue, token)).Where(share => share.Wallet).ToDictionary(share => share.PlayerId, share => share.Won))
                : null,
            cancellationToken);

    /// <summary>
    /// The newest pops, each with its largest shares, players' and guests' alike: none while the jackpot is off; <paramref name="untoldSession"/>'s
    /// left out — a round whose result the pages are not told yet pops nothing for them yet. The source's own, while it tells a jackpot, each with
    /// the shares our table gave of it, none for one it did not share: who the source paid is not ours to know.
    /// </summary>
    public async Task<IReadOnlyList<LiveGenerationBPop>> HistoryAsync(long untoldSession, CancellationToken cancellationToken)
    {
        if (!Runs)
        {
            return [];
        }

        if (await _database.BoundedAsync(token => _source.ReadPoolAsync(GameId, token), cancellationToken) is not null)
        {
            var told = await _database.BoundedAsync(token => _source.ReadPopsAsync(GameId, PopsListed, token), cancellationToken);
            var (shared, _) = await _database.BoundedAsync(token => _store.ReadHistoryAsync(GameId, PopsListed, 0, token), cancellationToken);
            var winners = shared.ToDictionary(item => item.Pop.Gn, item => item.Winners);
            return
            [
                .. told.Where(pop => pop.SessionId != untoldSession).Select(pop => new LiveGenerationBPop(
                    pop.SessionId,
                    _game.EidOf(pop.Gate!.Value),
                    pop.Amount!.Value,
                    pop.ToldAt ?? TimeOf(pop.RecordedAt!.Value),
                    SharesOf(winners.GetValueOrDefault(pop.SessionId) ?? []))),
            ];
        }

        var (pops, _) = await _database.BoundedAsync(token => _store.ReadHistoryAsync(GameId, PopsListed, 0, token), cancellationToken);
        return
        [
            .. pops.Where(item => item.Pop.Gn != untoldSession).Select(item => new LiveGenerationBPop(
                item.Pop.Gn,
                _game.EidOf(checked((short)item.Pop.Gate)),
                item.Pop.Amount ?? 0,
                TimeOf(item.Pop.DecidedAt ?? item.Pop.AskedAt),
                SharesOf(item.Winners))),
        ];
    }

    private static IReadOnlyList<LiveGenerationBPopShare> SharesOf(IReadOnlyList<JackpotShare> winners) =>
        [.. winners.Select(share => new LiveGenerationBPopShare(share.DisplayName, share.Won, share.Stake))];

    private string TimeOf(DateTimeOffset at) => LiveGenerationBFrame.PopTimeOf(_calendar.LocalTimeOf(at).DateTime);

    private async Task<T?> ReadAsync<T>(string what, Func<CancellationToken, Task<T?>> read, CancellationToken cancellationToken)
    {
        if (!Runs)
        {
            return default;
        }

        try
        {
            using var budget = new CancellationTokenSource(ReadBudget, _time);
            using var bounded = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, budget.Token);
            return await _database.BackgroundAsync(read, bounded.Token);
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            if (_unread.TryWrite(out var heldBack))
            {
                LiveGenerationBLog.JackpotUnread(_logger, DatabaseWork.IsTransient(ex) ? null : ex, _game.Name, what, DatabaseWork.Describe(ex), heldBack);
            }

            return default;
        }
    }
}

/// <summary>A pop as the pages are told it: the gate's <c>eid</c>, and what each player took of it.</summary>
internal sealed record LiveGenerationBPopped(long Eid, IReadOnlyDictionary<long, long> Shares);

/// <summary>One gen-B Live game's row of the lobby's 10000 (SimmsJsonLobbyJackpotRows): from what its narrator told, no read of its own.</summary>
internal interface ILiveGenerationBLobbyRow
{
    /// <summary>
    /// The row under the gid the lobby knows the game by, <c>b</c> 0: the pool as the game's own pages were last told it — 0 while its jackpot
    /// is off —, and the tile's road, the newest results told, oldest first: a round's dice total, or its white coins
    /// (LobbySoiCauManager.ts:101-134: over 10, or odd). Null while the game's switch is closed, nothing is told yet, or a jackpot that
    /// runs was never read: never a 0 for it.
    /// </summary>
    LobbyJackpotShown? LobbyRow { get; }
}
