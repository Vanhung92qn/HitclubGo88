using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Net.WebSockets;
using System.Text.Json.Nodes;
using Games.BauCua;
using Games.BauCua.Bonus;
using Platform.Core.Identity;
using Platform.GameHost.Games.Bots;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games.BauCua;
using Platform.Infrastructure.Hosting;
using Platform.Protocol.BauCua;
using Platform.Protocol.BauCua.Bonus;
using static Platform.GameHost.Realtime.SocketConnection;

namespace Platform.GameHost.Games.BauCua.Bonus;

/// <summary>
/// Tells the minigame zones watching Bầu Cua Bonus what happens to its rounds, on EVERY host (docs/cong/go88/HOP-DONG-BAU-CUA-BONUS.md
/// §4, §6): it follows the round as this host reads it (<see cref="BauCuaRoundView"/>) and the database — never another host — and offers
/// each moment to the watchers of this host's sockets (<see cref="BauCuaBonusWatcher"/>). Client: BCC = T010/BauCuaBonusController.ts.
/// </summary>
/// <remarks>
/// <para>A round is told as the client plays it (§4): 23022 as it opens — the bowl closes, the gates are cleared —; 23005 and the seats
/// (23020) as its bets open; the table's bets every <see cref="BetsTold"/> while they come (23007); its cells (23026) once the close that
/// drew them has COMMITTED; and to each zone its own 23006 once the settlement has committed — never a cell before the close, never a die
/// before the payment (§7). A round refunded tells each of its bettors here, kept through any table.</para>
/// <para>The table is the players watching here (the lead: no virtual table, no bot chat): its seats, its count, its chat — a line told to
/// every zone here, kept for a joiner (its last <see cref="ChatShown"/>) and across a deploy with the bot settings in the database.</para>
/// <para>A zone joining (23000), or one that fell behind, gets the table as it stands (<see cref="TableAsync"/>): its player's own bets read
/// by key, the round's cells read once its row holds them. What it tells is published before the version that tells it: a table read at a
/// version shows every moment told up to it, so what waits up to that version is dropped when it is shown.</para>
/// </remarks>
internal sealed partial class BauCuaBonusNarrator(
    [FromKeyedServices(BauCuaBonusOptions.GameId)] BauCuaRoundView view,
    [FromKeyedServices(BauCuaBonusOptions.GameId)] IBauCuaRoundStore store,
    [FromKeyedServices(BauCuaBonusOptions.GameId)] IBauCuaBonusCells cells,
    DatabaseWork database,
    BalanceReader balances,
    RetryJitter jitter,
    TimeProvider time,
    [FromKeyedServices(BauCuaBonusOptions.GameId)] BauCuaMetrics metrics,
    ILogger<BauCuaBonusNarrator> logger,
    BotChatTails tails) : BackgroundService, IAsyncDisposable
{
    /// <summary>The paid rounds a table carries (<c>htr</c>, §6.1: 30).</summary>
    public const int HistoryShown = 30;

    /// <summary>The chat lines a table carries (<c>cH</c>).</summary>
    public const int ChatShown = 20;

    /// <summary>The players a table seats at most: the client keeps the 7 richest of them (GJR:47-118).</summary>
    public const int SeatsShown = 50;

    /// <summary>How often new bets are told (§6.3: the family's 400 ms).</summary>
    public static readonly TimeSpan BetsTold = TimeSpan.FromMilliseconds(400);

    /// <summary>A moment told later than this after it happened is not told: a table is.</summary>
    public static readonly TimeSpan ToldLateAfter = TimeSpan.FromSeconds(1);

    private static readonly TimeSpan RetryPause = TimeSpan.FromSeconds(1);

    private static readonly TimeSpan LogWindow = TimeSpan.FromSeconds(10);

    private static readonly ImmutableArray<long> NoBets = [0, 0, 0, 0, 0, 0];

    private readonly ConcurrentDictionary<BauCuaBonusWatcher, byte> _watchers = new();

    // A line is told and kept under _chatGate with the version it is told at; a table reads the version and the lines under it together.
    private readonly Lock _chatGate = new();
    private readonly KeptChat<BauCuaBonusChatShown> _chat = new(tails, time, BauCuaBonusOptions.GameId, "", BotChatTails.Keep, ChatBody, ReadChatBody);
    private readonly CancellationTokenSource _stop = new();
    private readonly LogThrottle _failures = new(time, LogWindow);
    private readonly LogThrottle _tableFailures = new(time, LogWindow);

    // What has been told, as tables read it: swapped whole.
    private Told? _told;
    private long _version;
    private int _disposed;
    private Task? _loop;
    private Task? _supervised;

    // The narration loop's own.
    private long _roundId;
    private Moment _moment;
    private long _betCursor;
    private long _betsToldAt;
    private long _stepAt;
    private ImmutableArray<long> _seatsTold = [];

    /// <summary>The narrator's monotonic clock: the deadlines of the moments it offers.</summary>
    public long Timestamp => time.GetTimestamp();

    /// <summary>The zones watching here.</summary>
    public int Watching => _watchers.Count;

    /// <summary>Work loop of the zone's socket, its 23000: a watcher for the zone from now on, in place of the one it had.</summary>
    public BauCuaBonusWatcher Watch(long playerId, string displayName, IZoneWatches zone)
    {
        ArgumentNullException.ThrowIfNull(zone);
        var watcher = new BauCuaBonusWatcher(this, zone, playerId, displayName);
        _watchers[watcher] = 0;
        zone.Watch(watcher);
        return watcher;
    }

    /// <summary>A watcher disposed: the zone left, logged out, or watches through another.</summary>
    public void Leave(BauCuaBonusWatcher watcher) => _watchers.TryRemove(watcher, out _);

    /// <summary>The table's totals of round <paramref name="roundId"/> as last told, by the family's gate; none for another round.</summary>
    public IReadOnlyList<long> TotalsOf(long roundId) => Volatile.Read(ref _told) is { } told && told.RoundId == roundId ? told.Totals : NoBets;

    /// <summary>
    /// The table as it stands, for one zone (23000), in <paramref name="codec"/>. Null when nothing can be shown yet: the first telling
    /// brings the zone its turn. The cells of a round are read only once its row holds them — its close committed —, its dice only once
    /// it is paid (§7).
    /// </summary>
    public async Task<Outgoing[]?> TableAsync(BauCuaBonusWatcher watcher, WebSocketMessageType codec, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(watcher);
        long version;
        IReadOnlyList<BauCuaBonusChatShown> chat;
        lock (_chatGate)
        {
            // The version and the lines kept up to it, read together: a line told after it follows the table.
            version = Volatile.Read(ref _version);
            chat = _chat.Last(ChatShown);
        }

        if (Volatile.Read(ref _told) is not { } told || view.Current is not { } round || view.DatabaseNow is not { } now)
        {
            return null;
        }

        var phase = BauCuaBonusPhase.Waiting;
        var remaining = 0L;
        var drawn = false;
        switch (round.Status)
        {
            case BauCuaRoundStatus.Open when now >= round.Times.Betting && now < round.Times.Closes:
                phase = BauCuaBonusPhase.Betting;
                remaining = (long)(round.Times.Closes - now).TotalMilliseconds;
                break;
            case BauCuaRoundStatus.Closed:
                phase = BauCuaBonusPhase.Betting;
                drawn = true;
                break;
            case BauCuaRoundStatus.Settled when now < round.Times.Ends:
                phase = BauCuaBonusPhase.Result;
                drawn = true;
                break;
        }

        var inPlay = phase != BauCuaBonusPhase.Waiting || round.Status == BauCuaRoundStatus.Open;
        IReadOnlyList<BonusCell>? roundCells = drawn
            ? told.RoundId == round.Id && told.Cells is { } known ? known : await database.BoundedAsync(token => cells.ReadBonusAsync(round.Id, token), cancellationToken)
            : null;
        var seats = await SeatsAsync(watcher, cancellationToken);
        long[] seated = [.. seats.Select(seat => seat.PlayerId)];
        var stakes = inPlay
            ? await database.BoundedAsync(token => store.ReadPlayerStakesAsync(round.Id, seated, token), cancellationToken)
            : new Dictionary<long, IReadOnlyDictionary<int, long>>();
        var totals = inPlay ? Totals(await database.BoundedAsync(token => store.ReadGateTotalsAsync(round.Id, token), cancellationToken)) : NoBets;
        var own = stakes.GetValueOrDefault(watcher.PlayerId);

        BauCuaBonusResult? result = null;
        BauCuaBonusOwnResult? ownResult = null;
        var history = told.History;
        if (phase == BauCuaBonusPhase.Result)
        {
            result = ResultOf(round, roundCells!);
            ownResult = OwnResult(own, round.Dice, roundCells!);
            // The client adds the round it is shown to its road itself (BCC:388-392): the road given stops before it.
            history = [.. history.Where(past => past.Sid != round.Gn)];
        }

        var table = new BauCuaBonusSnapshot(
            round.Gn,
            phase,
            remaining,
            roundCells is null ? null : Shown(roundCells),
            ByGate(own),
            totals,
            phase == BauCuaBonusPhase.Betting
                ? [.. seats.Where(seat => stakes.ContainsKey(seat.PlayerId)).Select(seat => new BauCuaBonusSeatBets(seat.PlayerId, Stakes(stakes[seat.PlayerId])))]
                : null,
            seats,
            AtTable(),
            chat,
            history,
            result,
            ownResult);
        watcher.Shown(version);
        return Encode(codec, BauCuaBonusFrames.Snapshot(table));
    }

    /// <summary>
    /// The players at the table — the asker first, then every other one watching here, one each — with their golds read, at most
    /// <paramref name="most"/> (23016, §6.7).
    /// </summary>
    public async Task<IReadOnlyList<BauCuaBonusSeat>> PlayersAsync(long askerId, string askerName, int most, CancellationToken cancellationToken)
    {
        var players = new Dictionary<long, string> { [askerId] = askerName };
        foreach (var watcher in _watchers.Keys)
        {
            if (players.Count >= most)
            {
                break;
            }

            players.TryAdd(watcher.PlayerId, watcher.DisplayName);
        }

        return await SeatsOfAsync(players, cancellationToken);
    }

    /// <summary>
    /// A chat line of the table (<see cref="BauCuaBonusChatCommand"/>), told under its writer's id and name to every zone watching here —
    /// its writer's too: the client shows a line only when it comes back (BCH:169-175). Any thread. Kept for a joiner's table and across a
    /// deploy; told nowhere else.
    /// </summary>
    public void TellChat(long writerId, string displayName, string line)
    {
        var shown = new BauCuaBonusChatShown(writerId, displayName, line);
        var encoded = new Encoded([BauCuaBonusFrames.Chat(shown)]);
        long version;
        lock (_chatGate)
        {
            version = Interlocked.Increment(ref _version);
            _chat.Say(shown);
        }

        foreach (var watcher in _watchers.Keys)
        {
            watcher.Offer(version, encoded.For(watcher.Codec));
        }
    }

    /// <summary>A zone took a table in place of what was told it.</summary>
    public void FellBehind(string why) => metrics.Behind(why);

    public void TableFailed(Exception exception)
    {
        if (_tableFailures.TryWrite(out var heldBack))
        {
            if (DatabaseWork.IsTransient(exception))
            {
                Log.TableUnavailable(logger, DatabaseWork.Describe(exception), heldBack);
            }
            else
            {
                Log.TableFailed(logger, exception, heldBack);
            }
        }
    }

    /// <summary>A zone's table could not be read: its turn comes again after a pause, once at a time.</summary>
    public void RetryTable(BauCuaBonusWatcher watcher)
    {
        if (watcher.TryBeginRetry())
        {
            _ = RetryLaterAsync(watcher);
        }
    }

    /// <summary>Narrating and supervised from HERE, before the host serves: since .NET 10 ExecuteAsync starts later.</summary>
    public override Task StartAsync(CancellationToken cancellationToken)
    {
        var stop = _stop.Token;
        _loop = NarrateAsync(stop);
        _supervised = BackgroundLoops.SuperviseAsync("Bau Cua Bonus's narrator", stop, _loop);
        return base.StartAsync(cancellationToken);
    }

    /// <summary>Nothing: the narrator tells the sockets through the drain, and ends with the host (<see cref="DisposeAsync"/>).</summary>
    public override Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    /// <summary>Once: the container disposes the narrator under both its registrations.</summary>
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 1)
        {
            return;
        }

        await _stop.CancelAsync();
        if (_loop is { } loop)
        {
            await loop.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }

        _stop.Dispose();
        Dispose();
    }

    protected override Task ExecuteAsync(CancellationToken stoppingToken) => _supervised ?? Task.CompletedTask;

    private async Task NarrateAsync(CancellationToken stop)
    {
        try
        {
            // The table's lines kept across a deploy, back in their places before the first is told.
            await _chat.ReadBackAsync(stop);
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
            return;
        }

        while (!stop.IsCancellationRequested)
        {
            try
            {
                await view.NextReadAsync(stop);
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested)
            {
                return;
            }

            try
            {
                await StepAsync(stop);
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                // Told nothing more this tick: the next one tries again from where this one stood.
                if (_failures.TryWrite(out var heldBack))
                {
                    if (DatabaseWork.IsTransient(ex))
                    {
                        Log.NarrationUnavailable(logger, DatabaseWork.Describe(ex), heldBack);
                    }
                    else
                    {
                        Log.NarrationFailed(logger, ex, heldBack);
                    }
                }
            }
        }
    }

    /// <summary>One look at the round, after a read of the view: what happened since the last is told, in order.</summary>
    private async Task StepAsync(CancellationToken stop)
    {
        if (view.Current is not { } round || view.DatabaseNow is not { } now)
        {
            return;
        }

        _stepAt = time.GetTimestamp();
        if (round.Id != _roundId)
        {
            await NewRoundAsync(round, now, stop);
        }

        switch (round.Status)
        {
            case BauCuaRoundStatus.Open:
                if (_moment == Moment.Waiting && now >= round.Times.Betting)
                {
                    await TellStartAsync(round, now, stop);
                }

                if (_moment == Moment.Started && now < round.Times.Closes && time.GetElapsedTime(_betsToldAt) >= BetsTold)
                {
                    await TellBetsAsync(round, stop);
                }

                break;

            case BauCuaRoundStatus.Closed or BauCuaRoundStatus.Settled:
                if (_moment < Moment.Bonus)
                {
                    if (_moment == Moment.Started)
                    {
                        // The bets of its last moments, told before its cells: the totals the table shows hold every bet.
                        await TellBetsAsync(round, stop);
                    }

                    await TellBonusAsync(round, now, stop);
                }

                if (round.Status == BauCuaRoundStatus.Settled)
                {
                    if (_moment == Moment.Bonus)
                    {
                        await TellPaidAsync(round, now, stop);
                    }

                    if (_moment == Moment.Paid && now >= round.Times.Ends)
                    {
                        TellWaiting();
                    }
                }

                break;

            case BauCuaRoundStatus.Voided:
                if (_moment < Moment.Refunded)
                {
                    await TellRefundAsync(round, stop);
                }

                break;

            // Voiding: the bets are frozen and the refund comes; nothing to tell yet.
        }
    }

    /// <summary>
    /// A round this narrator has not followed yet: the paid rounds read again, and 23022 told — the round before ended —, unless the
    /// round before was not told to its end or this is the first: then every zone gets the table as it stands.
    /// </summary>
    private async Task NewRoundAsync(BauCuaRoundRecord round, DateTimeOffset now, CancellationToken stop)
    {
        var first = _roundId == 0;
        var previous = _moment;
        var history = await ReadHistoryAsync(stop);

        // Nothing awaited from here.
        _roundId = round.Id;
        _betCursor = 0;
        _betsToldAt = 0;
        _seatsTold = [];
        Publish(new Told(round.Id, history, NoBets, null));
        if (first || previous is not (Moment.Paid or Moment.Ended or Moment.Refunded) || round.Status != BauCuaRoundStatus.Open)
        {
            // First seen mid-way, or something of the round before went untold: a table shows it all.
            _moment = MomentOf(round, now);
            StaleAll();
            return;
        }

        if (previous != Moment.Ended)
        {
            // The round before was paid and not yet seen to its end: its 23022 now, before this round's 23005.
            TellWaiting();
        }

        _moment = Moment.Waiting;
    }

    /// <summary>What of <paramref name="round"/> had happened by <paramref name="now"/>, for a narrator that saw none of it.</summary>
    private static Moment MomentOf(BauCuaRoundRecord round, DateTimeOffset now) => round.Status switch
    {
        BauCuaRoundStatus.Open when now < round.Times.Betting => Moment.Waiting,
        BauCuaRoundStatus.Open or BauCuaRoundStatus.Voiding => Moment.Started,
        BauCuaRoundStatus.Closed => Moment.Bonus,
        BauCuaRoundStatus.Settled when now >= round.Times.Ends => Moment.Ended,
        BauCuaRoundStatus.Settled => Moment.Paid,
        _ => Moment.Refunded,
    };

    /// <summary>23005 and the seats (23020) as the bets open — unless seen too late to count down with: a table then.</summary>
    private async Task TellStartAsync(BauCuaRoundRecord round, DateTimeOffset now, CancellationToken stop)
    {
        var seats = await SeatsAsync(null, stop);
        _moment = Moment.Started;
        _betsToldAt = time.GetTimestamp();
        _seatsTold = [.. seats.Select(seat => seat.PlayerId)];
        var late = Late(now, round.Times.Betting);
        if (late > ToldLateAfter || now >= round.Times.Closes)
        {
            StaleAll();
            return;
        }

        OfferAll([BauCuaBonusFrames.Start(round.Gn), BauCuaBonusFrames.Seats(seats, AtTable())], staleAfter: Deadline(ToldLateAfter - late));
    }

    /// <summary>
    /// 23007, the bets put down since the last telling: every gate's total, the chips of each player watching here who bet, and the count
    /// at the table — with 23020 first when the players watching changed. Nothing when neither.
    /// </summary>
    private async Task TellBetsAsync(BauCuaRoundRecord round, CancellationToken stop)
    {
        _betsToldAt = time.GetTimestamp();
        var bets = await database.BackgroundAsync(token => store.ReadBetsAfterAsync(round.Id, _betCursor, token), stop);
        var totals = bets.Count == 0 ? null : (ImmutableArray<long>?)Totals(await database.BackgroundAsync(token => store.ReadGateTotalsAsync(round.Id, token), stop));
        var watching = _watchers.Keys.Select(watcher => watcher.PlayerId).Distinct().Order().ToImmutableArray();
        var seatsChanged = !watching.SequenceEqual(_seatsTold);
        var seats = seatsChanged ? await SeatsAsync(null, stop) : [];

        // Nothing awaited from here.
        List<JsonArray> frames = [];
        if (seatsChanged)
        {
            _seatsTold = watching;
            frames.Add(BauCuaBonusFrames.Seats(seats, AtTable()));
        }

        if (totals is { } read)
        {
            _betCursor = bets[^1].BetId;
            Publish(Volatile.Read(ref _told)! with { Totals = read });
            var seated = watching.ToHashSet();
            frames.Add(BauCuaBonusFrames.UpdateBetting(
                read,
                [.. bets.Where(bet => seated.Contains(bet.PlayerId)).GroupBy(bet => bet.PlayerId)
                    .Select(player => new BauCuaBonusSeatBets(player.Key, Chips(player)))],
                AtTable()));
        }

        if (frames.Count > 0)
        {
            OfferAll([.. frames]);
        }
    }

    /// <summary>23026, the round's cells, read from its row: told only once the close that drew them has committed (§7).</summary>
    private async Task TellBonusAsync(BauCuaRoundRecord round, DateTimeOffset now, CancellationToken stop)
    {
        var drawn = await database.BackgroundAsync(token => cells.ReadBonusAsync(round.Id, token), stop);
        if (drawn.Count == 0)
        {
            // V710 holds a Bonus round closed with its cells: a round without any is a fault, never told as one without a bonus.
            throw new InvalidOperationException($"Bau Cua Bonus round {round.Id} is past its close and holds no bonus cell.");
        }

        _moment = Moment.Bonus;
        Publish(Volatile.Read(ref _told)! with { Cells = drawn });
        var late = Late(now, round.ClosedAt ?? round.Times.Closes);
        if (late > ToldLateAfter)
        {
            StaleAll();
            return;
        }

        OfferAll([BauCuaBonusFrames.BonusInfo(round.Gn, Shown(drawn))], staleAfter: Deadline(ToldLateAfter - late));
    }

    /// <summary>
    /// 23006 once the round is paid — its settlement committed (CLAUDE.md rule 19) —, to each zone its own: what its player got back, stake
    /// included, from the round's dice and cells by the game's own rule, and the players here paid with their golds read after the
    /// settlement. The round joins the road a table shows.
    /// </summary>
    private async Task TellPaidAsync(BauCuaRoundRecord round, DateTimeOffset now, CancellationToken stop)
    {
        var told = Volatile.Read(ref _told)!;
        var drawn = told.Cells ?? await database.BackgroundAsync(token => cells.ReadBonusAsync(round.Id, token), stop);
        var watchers = _watchers.Keys.ToList();
        long[] watching = [.. watchers.Select(watcher => watcher.PlayerId).Distinct()];
        var stakes = watching.Length == 0
            ? new Dictionary<long, IReadOnlyDictionary<int, long>>()
            : await database.BackgroundAsync(token => store.ReadPlayerStakesAsync(round.Id, watching, token), stop);
        var golds = await GoldsAsync([.. stakes.Keys], stop);

        // Nothing awaited from here.
        _moment = Moment.Paid;
        var result = ResultOf(round, drawn);
        Publish(told with { History = Appended(told.History, new BauCuaBonusPast(round.Gn, result.Dice, result.Cells)) });
        var owns = stakes.ToDictionary(stake => stake.Key, stake => OwnResult(stake.Value, round.Dice, drawn));
        BauCuaBonusPaid[] paid = [.. owns.Select(own => new BauCuaBonusPaid(own.Key, golds[own.Key], own.Value.Returned))];
        var late = Late(now, round.SettledAt ?? round.Times.Settles);
        if (late > ToldLateAfter)
        {
            StaleAll();
            return;
        }

        var version = Interlocked.Increment(ref _version);
        var staleAfter = Deadline(ToldLateAfter - late);
        var nothing = new Encoded([BauCuaBonusFrames.End(result, BauCuaBonusOwnResult.Nothing, paid)]);
        foreach (var watcher in watchers)
        {
            watcher.Offer(
                version,
                owns.TryGetValue(watcher.PlayerId, out var own) ? Encode(watcher.Codec, BauCuaBonusFrames.End(result, own, paid)) : nothing.For(watcher.Codec),
                staleAfter: staleAfter);
        }
    }

    /// <summary>23022 at the round's end: the bowl closes and the gates are cleared for the next.</summary>
    private void TellWaiting()
    {
        _moment = Moment.Ended;
        OfferAll([BauCuaBonusFrames.Waiting()]);
    }

    /// <summary>
    /// A round refunded whole: each player here who bet in it is told why (E8-i), kept through any table — no table shows a refund. Its
    /// balance comes by the card socket's 317, as every balance moved.
    /// </summary>
    private async Task TellRefundAsync(BauCuaRoundRecord round, CancellationToken stop)
    {
        var watchers = _watchers.Keys.ToList();
        long[] watching = [.. watchers.Select(watcher => watcher.PlayerId).Distinct()];
        var stakes = watching.Length == 0
            ? new Dictionary<long, IReadOnlyDictionary<int, long>>()
            : await database.BackgroundAsync(token => store.ReadPlayerStakesAsync(round.Id, watching, token), stop);
        _moment = Moment.Refunded;
        var version = Interlocked.Increment(ref _version);
        var notice = new Encoded([BauCuaBonusFrames.Error(BauCuaMessages.Voided(round.Gn))]);
        foreach (var watcher in watchers.Where(watcher => stakes.ContainsKey(watcher.PlayerId)))
        {
            watcher.Offer(version, notice.For(watcher.Codec), kept: true);
        }
    }

    /// <summary>The players watching here as seats — <paramref name="first"/>'s player first —, at most <see cref="SeatsShown"/>.</summary>
    private async Task<IReadOnlyList<BauCuaBonusSeat>> SeatsAsync(BauCuaBonusWatcher? first, CancellationToken cancellationToken)
    {
        var players = new Dictionary<long, string>();
        if (first is not null)
        {
            players[first.PlayerId] = first.DisplayName;
        }

        foreach (var watcher in _watchers.Keys)
        {
            if (players.Count >= SeatsShown)
            {
                break;
            }

            players.TryAdd(watcher.PlayerId, watcher.DisplayName);
        }

        return await SeatsOfAsync(players, cancellationToken);
    }

    private async Task<IReadOnlyList<BauCuaBonusSeat>> SeatsOfAsync(Dictionary<long, string> players, CancellationToken cancellationToken)
    {
        long[] ids = [.. players.Keys];
        var golds = await Task.WhenAll(ids.Select(playerId => balances.AskAsync(playerId, cancellationToken)));
        return [.. ids.Select((playerId, i) => new BauCuaBonusSeat(playerId, players[playerId], golds[i].Gold, AvatarUrls.IdFor(playerId)))];
    }

    /// <summary>How many are at the table: every player watching here, once.</summary>
    private int AtTable() => _watchers.Keys.Select(watcher => watcher.PlayerId).Distinct().Count();

    /// <summary>Each player's gold, read together; a player without a balance is a fault, never shown as 0 (CLAUDE.md rule 20).</summary>
    private async Task<Dictionary<long, long>> GoldsAsync(IReadOnlyCollection<long> playerIds, CancellationToken stop)
    {
        if (playerIds.Count == 0)
        {
            return [];
        }

        var read = (await database.BackgroundBalancesAsync(playerIds, stop)).ToDictionary(balance => balance.PlayerId, balance => balance.Gold);
        foreach (var playerId in playerIds)
        {
            if (!read.ContainsKey(playerId))
            {
                throw new InvalidOperationException($"No balance was read for player {playerId}.");
            }
        }

        return read;
    }

    /// <summary>The paid rounds shown, oldest first, as the database has them: none before its settlement.</summary>
    private async Task<ImmutableArray<BauCuaBonusPast>> ReadHistoryAsync(CancellationToken stop)
    {
        var newestFirst = await database.BackgroundAsync(token => cells.ReadPaidRoundsAsync(HistoryShown, token), stop);
        return [.. newestFirst.Reverse().Select(paid => new BauCuaBonusPast(paid.Gn, Wire(paid.Dice), Shown(paid.Cells)))];
    }

    private static ImmutableArray<BauCuaBonusPast> Appended(ImmutableArray<BauCuaBonusPast> history, BauCuaBonusPast past)
    {
        var added = history.Add(past);
        return added.Length > HistoryShown ? added.RemoveAt(0) : added;
    }

    private static BauCuaBonusResult ResultOf(BauCuaRoundRecord round, IReadOnlyList<BonusCell> drawn) =>
        new(round.Gn, Wire(round.Dice), Shown(drawn), Gates.Winning(round.Dice));

    /// <summary>
    /// What a player's stakes got back from <paramref name="dice"/> under <paramref name="drawn"/>: the game's own rule (the settlement's,
    /// <see cref="Paytable.ReturnMultiple(Animal, Dice, IReadOnlyList{BonusCell})"/>), stake included — in all and gate by gate.
    /// </summary>
    internal static BauCuaBonusOwnResult OwnResult(IReadOnlyDictionary<int, long>? stakes, Dice dice, IReadOnlyList<BonusCell> drawn)
    {
        if (stakes is null || stakes.Count == 0)
        {
            return BauCuaBonusOwnResult.Nothing;
        }

        BauCuaStake[] byGate = [.. stakes.Where(stake => stake.Value > 0).OrderBy(stake => stake.Key)
            .Select(stake => new BauCuaStake(stake.Key, stake.Value * Paytable.ReturnMultiple((Animal)stake.Key, dice, drawn)))];
        return new BauCuaBonusOwnResult(byGate.Sum(gate => gate.Amount), byGate);
    }

    private static IReadOnlyList<BauCuaBonusCellShown> Shown(IReadOnlyList<BonusCell> drawn) =>
        [.. drawn.Select(cell => new BauCuaBonusCellShown((int)cell.Gate, cell.Dice, cell.Payout))];

    private static ImmutableArray<long> ByGate(IReadOnlyDictionary<int, long>? stakes) =>
        [.. Enumerable.Range(0, Gates.Count).Select(gate => stakes?.GetValueOrDefault(gate) ?? 0)];

    private static ImmutableArray<long> Totals(IReadOnlyDictionary<int, long> read) =>
        [.. Enumerable.Range(0, Gates.Count).Select(gate => read.GetValueOrDefault(gate))];

    private static IReadOnlyList<BauCuaStake> Stakes(IReadOnlyDictionary<int, long> held) =>
        [.. held.Where(gate => gate.Value > 0).OrderBy(gate => gate.Key).Select(gate => new BauCuaStake(gate.Key, gate.Value))];

    // A bettor's new chips, by gate.
    private static IReadOnlyList<BauCuaStake> Chips(IEnumerable<PlacedBet> bets) =>
        [.. bets.GroupBy(bet => bet.GateId).OrderBy(gate => gate.Key).Select(gate => new BauCuaStake(gate.Key, gate.Sum(bet => bet.Amount)))];

    /// <summary>Three animals as the family numbers them (the frames turn them into the client's eids).</summary>
    private static BauCuaDice Wire(Dice dice) => new((int)dice.First, (int)dice.Second, (int)dice.Third);

    /// <summary>How late a moment that happened at <paramref name="at"/> is told now: the view's clock plus the step's own time.</summary>
    private TimeSpan Late(DateTimeOffset now, DateTimeOffset at) => now - at + time.GetElapsedTime(_stepAt);

    private void OfferAll(JsonArray[] frames, long staleAfter = BauCuaBonusWatcher.Never)
    {
        var version = Interlocked.Increment(ref _version);
        var encoded = new Encoded(frames);
        foreach (var watcher in _watchers.Keys)
        {
            watcher.Offer(version, encoded.For(watcher.Codec), staleAfter: staleAfter);
        }
    }

    private void StaleAll()
    {
        var version = Interlocked.Increment(ref _version);
        foreach (var watcher in _watchers.Keys)
        {
            watcher.Stale(version);
        }
    }

    /// <summary>Published before the version that tells it is taken (<see cref="TableAsync"/> reads the version first).</summary>
    private void Publish(Told told) => Volatile.Write(ref _told, told);

    /// <summary>The narrator's monotonic instant <paramref name="left"/> from now.</summary>
    private long Deadline(TimeSpan left) => time.GetTimestamp() + (long)(Math.Max(0, left.TotalSeconds) * time.TimestampFrequency);

    private async Task RetryLaterAsync(BauCuaBonusWatcher watcher)
    {
        try
        {
            await Task.Delay(jitter.Spread(RetryPause), time, _stop.Token);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        watcher.Retry();
    }

    /// <summary>A kept line as its JSON: the writer's id and name, and the words.</summary>
    private static JsonObject ChatBody(BauCuaBonusChatShown line) => new() { ["u"] = line.PlayerId, ["n"] = line.DisplayName, ["m"] = line.Text };

    private static bool ReadChatBody(JsonNode body, out BauCuaBonusChatShown line)
    {
        if (body is JsonObject kept && kept["u"]?.GetValue<long>() is { } writer && kept["n"]?.GetValue<string>() is { } name
            && kept["m"]?.GetValue<string>() is { } words)
        {
            line = new BauCuaBonusChatShown(writer, name, words);
            return true;
        }

        line = null!;
        return false;
    }

    /// <summary>What of the round being narrated has been told.</summary>
    private enum Moment
    {
        None,
        Waiting,
        Started,
        Bonus,
        Paid,
        Ended,
        Refunded,
    }

    /// <param name="History">The paid rounds shown, oldest first, at most <see cref="HistoryShown"/>.</param>
    /// <param name="Totals">The gates' totals of round <paramref name="RoundId"/>, by the family's gate, as last told.</param>
    /// <param name="Cells">The round's cells once read from its row after its close; null before.</param>
    private sealed record Told(long RoundId, ImmutableArray<BauCuaBonusPast> History, ImmutableArray<long> Totals, IReadOnlyList<BonusCell>? Cells);

    /// <summary>Frames, encoded once per frame type, for every zone of that type.</summary>
    private sealed class Encoded(JsonArray[] frames)
    {
        private Outgoing[]? _binary;
        private Outgoing[]? _text;

        public Outgoing[] For(WebSocketMessageType codec) => codec == WebSocketMessageType.Binary
            ? _binary ??= Encode(WebSocketMessageType.Binary, frames)
            : _text ??= Encode(WebSocketMessageType.Text, frames);
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "Bau Cua Bonus's narration could not read the database: {Reason}; {HeldBack} more such failures since the last line")]
        public static partial void NarrationUnavailable(ILogger logger, string reason, long heldBack);

        [LoggerMessage(Level = LogLevel.Error, Message = "Bau Cua Bonus's narration failed; {HeldBack} more such failures since the last line")]
        public static partial void NarrationFailed(ILogger logger, Exception exception, long heldBack);

        [LoggerMessage(Level = LogLevel.Warning, Message = "A Bau Cua Bonus table could not be read: {Reason}; {HeldBack} more such failures since the last line")]
        public static partial void TableUnavailable(ILogger logger, string reason, long heldBack);

        [LoggerMessage(Level = LogLevel.Error, Message = "A Bau Cua Bonus table could not be read; {HeldBack} more such failures since the last line")]
        public static partial void TableFailed(ILogger logger, Exception exception, long heldBack);
    }
}
