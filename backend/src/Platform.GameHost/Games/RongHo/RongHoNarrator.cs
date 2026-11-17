using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Net.WebSockets;
using System.Runtime.CompilerServices;
using System.Text.Json.Nodes;
using Games.RongHo;
using Platform.Core.Ledger;
using Platform.GameHost.Games.Bots;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games.RongHo;
using Platform.Infrastructure.Hosting;
using Platform.Protocol.RongHo;
using static Platform.GameHost.Realtime.SocketConnection;

namespace Platform.GameHost.Games.RongHo;

/// <summary>
/// Tells the zones watching Rồng Hổ what happens to its rounds, on EVERY host (docs/HOP-DONG-DUAL.md L4): it follows the round
/// as this host reads it (<see cref="RongHoRoundView"/>) and the database — never another host — and offers each moment to the
/// watchers of this host's sockets (<see cref="RongHoWatcher"/>). Bầu Cua Lộc Thú's narrator, told in Rồng Hổ's frames
/// (docs/HOP-DONG-RONG-HO.md §5). Client sources under Client/assets/rongho/_restored_scripts/r000/: VC = RHViewController.ts.
/// </summary>
/// <remarks>
/// <para>A round is told as the client plays it: START_GAME as it opens — the client plays its "versus", and 2.5 s later counts
/// the bets down from 17 s; OTHERS_BET as new bets come, every <see cref="BetsTold"/>; FINISH_GAME at the round's reveal, its
/// two cards, its result code and its gems; PAY_MONEY once it is settled, with every player's gold read from the ledger after
/// the settlement. A round refunded tells each of its bettors here, kept through any table.</para>
/// <para>The table is a ROOM: the players watching here, the round's bettors, and the virtual table's guests
/// (<see cref="RongHoVirtualTable"/>) — every one listed (<c>ruc</c> 0), the client seating the six richest by gold. A guest's
/// money and bets are the virtual table's, in this host's memory alone: never a bet, a row or a ledger entry.</para>
/// <para>🔴 The cards are dealt at the open and stored on the round's row: nothing of them leaves before its reveal. The results
/// shown are read with that rule (RongHoHistoryStore.ReadLastResultsAsync) or added at the reveal itself.</para>
/// <para>🔴 The soi cầu (VC:1037-1040, 1208-1209): a table while betting APPENDS its results to the client's list — only those the
/// socket was not given go; a table while waiting CLEARS the list first — every result goes.</para>
/// </remarks>
internal sealed partial class RongHoNarrator(
    [FromKeyedServices(RongHoGame.GameId)] RongHoRoundView view,
    [FromKeyedServices(RongHoGame.GameId)] IRongHoRoundStore store,
    [FromKeyedServices(RongHoGame.GameId)] RongHoHistoryStore history,
    DatabaseWork database,
    BalanceReader balances,
    [FromKeyedServices(RongHoGame.GameId)] RongHoCrowd crowd,
    [FromKeyedServices(RongHoGame.GameId)] RongHoVirtualTable shown,
    [FromKeyedServices(RongHoGame.GameId)] RongHoBotChatter chatter,
    [FromKeyedServices(RongHoGame.GameId)] RongHoJackpot jackpot,
    RetryJitter jitter,
    TimeProvider time,
    [FromKeyedServices(RongHoGame.GameId)] RongHoMetrics metrics,
    ILogger<RongHoNarrator> logger,
    BotChatTails tails,
    IBotKnobs knobs) : BackgroundService, IAsyncDisposable
{
    /// <summary>The results a table carries at most (soi cầu): the client's board shows fewer.</summary>
    public const int ResultsShown = 100;

    /// <summary>The round's bettors listed at the table, its largest stakes first — beside the players watching here and the guests.</summary>
    public const int BettorsShown = 50;

    /// <summary>
    /// The chat lines FETCH_CHAT_HISTORY answers with: the client's chat box shows 25 (RHChatView's items) — unless the bot
    /// settings say how many a joiner is given (docs/THIET-KE-QUAN-LY-BOT.md §7.2).
    /// </summary>
    public const int ChatKept = 25;

    /// <summary>How often new bets are told: the client flies their chips as they come (as Bầu Cua's live table, 400 ms).</summary>
    public static readonly TimeSpan BetsTold = TimeSpan.FromMilliseconds(400);

    /// <summary>A moment — a round opening, its result — told later than this after it happened is not told: a table is.</summary>
    public static readonly TimeSpan ToldLateAfter = TimeSpan.FromSeconds(1);

    private static readonly TimeSpan RetryPause = TimeSpan.FromSeconds(1);

    private static readonly TimeSpan LogWindow = TimeSpan.FromSeconds(10);

    private static readonly ImmutableArray<long> NoBets = [.. new long[Gates.Count]];

    private readonly ConcurrentDictionary<RongHoWatcher, byte> _watchers = new();

    // What each socket was given, by the zone's view (DualGateway: one per game and socket), for as long as it lives.
    private readonly ConditionalWeakTable<IZoneWatches, RongHoSocket> _sockets = new();
    private readonly CancellationTokenSource _stop = new();
    private readonly LogThrottle _failures = new(time, LogWindow);
    private readonly LogThrottle _tableFailures = new(time, LogWindow);

    // The table's last lines, kept for FETCH_CHAT_HISTORY and across a deploy: as many as a joiner may ever be given.
    private readonly KeptChat<RongHoChatLine> _chat = new(
        tails, time, RongHoGame.GameId, "", Math.Max(ChatKept, BotChatTails.Keep), ChatBody, ReadChatBody);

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
    private bool _betsFlushed;
    private ImmutableArray<long> _realTotals = NoBets;
    private long? _rosterReadAt;

    /// <summary>The narrator's monotonic clock: the deadlines of the moments it offers.</summary>
    public long Timestamp => time.GetTimestamp();

    /// <summary>
    /// The last lines this host told the table, oldest first (FETCH_CHAT_HISTORY): <see cref="ChatKept"/>, or as many as the bot settings
    /// give a joiner.
    /// </summary>
    public IReadOnlyList<RongHoChatLine> ChatLines => _chat.Last(knobs.Now(RongHoGame.GameId)?.HistoryLines ?? ChatKept);

    /// <summary>Work loop of the zone's socket, its 1950: a watcher for the zone from now on, in place of the one it had.</summary>
    public RongHoWatcher Watch(long playerId, string displayName, IZoneWatches zone)
    {
        ArgumentNullException.ThrowIfNull(zone);
        var watcher = new RongHoWatcher(this, zone, _sockets.GetValue(zone, _ => new RongHoSocket()), playerId, displayName);
        _watchers[watcher] = 0;
        zone.Watch(watcher);
        return watcher;
    }

    /// <summary>A watcher disposed: the zone left, logged out, or watches through another.</summary>
    public void Leave(RongHoWatcher watcher) => _watchers.TryRemove(watcher, out _);

    /// <summary>
    /// The table as it stands, for one zone (the jackpot's meter, INGAME_JOIN_TABLE_INFOS, then the gates' totals while betting), in
    /// <paramref name="codec"/>: the player itself — its bets and gold read by key —, the other players watching here and the
    /// round's bettors with their golds read, the guests as last told, the totals as last told, the results. Null when nothing
    /// can be shown yet — no round, or a waiting table before any round was revealed (its cards are read unchecked, VC:556-582):
    /// the next telling brings the zone its turn.
    /// </summary>
    public async Task<Outgoing[]?> TableAsync(RongHoWatcher watcher, WebSocketMessageType codec, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(watcher);
        var version = Volatile.Read(ref _version);
        if (Volatile.Read(ref _told) is not { } told || view.Current is not { } round || view.DatabaseNow is not { } now)
        {
            return null;
        }

        // Betting while a client counting from START_GAME still counts: the seconds shown are the same on every client.
        var betting = round.Status == RongHoRoundStatus.Open && now < round.Times.CountdownEnds;
        var last = told.Results.IsEmpty ? (ShownResult?)null : told.Results[^1];
        if (!betting && last is null)
        {
            return null;
        }

        // Chips lie on the table while the round is played: a refunded or settled round's are taken off by the next start.
        var inPlay = round.Status is RongHoRoundStatus.Open or RongHoRoundStatus.Closed;
        var thisRound = told.RoundId == round.Id;

        // The real players at the table: this one, the others watching here, the round's bettors as last told — once each.
        var others = new Dictionary<long, string>();
        foreach (var other in _watchers.Keys)
        {
            if (other.PlayerId != watcher.PlayerId)
            {
                others.TryAdd(other.PlayerId, other.DisplayName);
            }
        }

        foreach (var bettor in thisRound ? told.Bettors : [])
        {
            if (bettor.PlayerId != watcher.PlayerId)
            {
                others[bettor.PlayerId] = bettor.DisplayName;
            }
        }

        long[] real = [watcher.PlayerId, .. others.Keys];
        var stakes = inPlay
            ? await database.BoundedAsync(token => store.ReadPlayerStakesAsync(round.Id, real, token), cancellationToken)
            : new Dictionary<long, IReadOnlyDictionary<int, long>>();
        var golds = await Task.WhenAll(real.Select(playerId => balances.AskAsync(playerId, cancellationToken)));

        var players = new List<RongHoPlayer>(real.Length + told.Guests.Length);
        for (var i = 0; i < real.Length; i++)
        {
            var name = i == 0 ? watcher.DisplayName : others[real[i]];
            players.Add(new RongHoPlayer(real[i], name, golds[i].Gold, Avatars.UrlFor(real[i]), Stakes(stakes.GetValueOrDefault(real[i]))));
        }

        foreach (var guest in told.Guests)
        {
            players.Add(inPlay && thisRound ? guest : guest with { Bets = [] });
        }

        // Betting: the client appends — only what this socket was not given. Waiting: it clears first — every result.
        var given = watcher.Socket.LastResult;
        var results = betting ? told.Results.Where(result => result.Gn > given) : told.Results;
        var table = new RongHoTable(
            betting ? RongHoTablePhase.Betting : RongHoTablePhase.Waiting,
            betting ? (long)Math.Max(0, (round.Times.CountdownEnds - now).TotalMilliseconds) : 0,
            round.Gn,
            last?.Coup,
            [.. results.Select(result => result.Coup.ResultCode)],
            players,
            HiddenPlayers: 0);

        // The totals as last told, so the table counts every bet — the client sums the gates from the players listed only.
        JsonArray[] frames = betting && thisRound
            ? [RongHoFrames.JoinTableInfo(table), RongHoFrames.OthersBet(told.Totals, [])]
            : [RongHoFrames.JoinTableInfo(table)];
        if (told.Pot is { } pot)
        {
            // The jackpot's meter BEFORE the table: the client shows a meter at once only until its first table, 5 s late after
            // it (VC:886-891, firstTimeInGame cleared at VC:603).
            frames = [RongHoFrames.JackpotMeter(pot), .. frames];
        }
        if (last is { } shownResult)
        {
            watcher.Socket.Gave(shownResult.Gn);
        }

        watcher.Shown(version);
        return Encode(codec, frames);
    }

    /// <summary>
    /// A chat line of the table (<see cref="RongHoChatCommand"/>, or a guest's), told under its writer's id and name to every zone
    /// watching here — its writer's too: the client shows a line only when it comes back. Any thread. Kept in this host's memory
    /// for FETCH_CHAT_HISTORY (<see cref="ChatLines"/>), emotions left out (the client never writes them in its box), and across a
    /// deploy with the bot settings in the database.
    /// </summary>
    public void TellChat(long writerId, string displayName, string line)
    {
        if (!line.Contains("emo", StringComparison.Ordinal))
        {
            _chat.Say(new RongHoChatLine(displayName, line));
        }

        OfferAll([RongHoFrames.Chat(writerId, displayName, line)]);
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
    public void RetryTable(RongHoWatcher watcher)
    {
        if (watcher.TryBeginRetry())
        {
            _ = RetryLaterAsync(watcher);
        }
    }

    /// <summary>Narrating and supervised from HERE, before the host serves: since .NET 10 ExecuteAsync starts later.</summary>
    public override Task StartAsync(CancellationToken cancellationToken)
    {
        if (crowd.Nameless)
        {
            Log.VirtualTableNameless(logger, store.GameId);
        }

        var stop = _stop.Token;
        _loop = NarrateAsync(stop);
        _supervised = BackgroundLoops.SuperviseAsync("Rong Ho's narrator", stop, _loop);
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
            // The table's lines kept across a deploy, back in their places before the guests say their first.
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

        if (round.Id != _roundId)
        {
            await NewRoundAsync(round, now, stop);
        }

        switch (round.Status)
        {
            case RongHoRoundStatus.Open:
                if (_moment == Moment.None)
                {
                    TellStart(round, now);
                }

                if (now >= round.Times.Betting && time.GetElapsedTime(_betsToldAt) >= BetsTold)
                {
                    await TellBetsAsync(round, now, flush: false, stop);
                }

                break;

            case RongHoRoundStatus.Closed or RongHoRoundStatus.Settled:
                if (!_betsFlushed)
                {
                    // The bets of its last moments, told before its result: the totals the table shows hold every bet.
                    await TellBetsAsync(round, now, flush: true, stop);
                    _betsFlushed = true;
                }

                if (_moment < Moment.Revealed && now >= round.Times.Reveals)
                {
                    TellResult(round, now);
                }

                if (round.Status == RongHoRoundStatus.Settled && _moment == Moment.Revealed)
                {
                    await TellPaidAsync(round, stop);
                }

                break;

            case RongHoRoundStatus.Voided:
                if (_moment < Moment.Refunded)
                {
                    await TellRefundAsync(round, stop);
                }

                break;

            // Voiding: the bets are frozen and the refund comes; nothing to tell yet.
        }

        if (chatter.Enabled)
        {
            // Every step, watched or not: with no player here the chatter drops what waits (RongHoBotChatter.Tick).
            var guests = shown.Guests;
            foreach (var line in chatter.Tick(round.Gn, [.. guests.Select(guest => new RongHoBot(guest.PlayerId, guest.DisplayName))], !_watchers.IsEmpty))
            {
                if (guests.FirstOrDefault(guest => guest.PlayerId == line.PlayerId) is { } speaker)
                {
                    TellChat(line.PlayerId, speaker.DisplayName, line.Text);
                }
            }
        }
    }

    /// <summary>
    /// A round this narrator has not followed yet: the results read again, the virtual table's guests for it, and, when the
    /// round before was not told to its end, every zone gets the game as it stands; else the guests who came and left are told.
    /// </summary>
    private async Task NewRoundAsync(RongHoRoundRecord round, DateTimeOffset now, CancellationToken stop)
    {
        var first = _roundId == 0;
        var unfinished = !first && _moment is not (Moment.Paid or Moment.Refunded);
        var results = await ReadResultsAsync(stop);
        if (crowd.Enabled && (_rosterReadAt is not { } readAt || time.GetElapsedTime(readAt) >= RongHoCrowd.RosterEvery))
        {
            crowd.Know(await database.BackgroundAsync(history.ReadCrowdIdentitiesAsync, stop));
            _rosterReadAt = time.GetTimestamp();
        }

        var guests = await crowd.GuestsAtAsync(round, stop);
        // The jackpot's meter for the round, read once (within its budget: past it, the meter as last shown).
        var pot = await jackpot.PotAsync(Volatile.Read(ref _told)?.Pot, stop);
        // The players watching here sit among the guests by gold, as the client seats them (RongHoVirtualTable.Seat).
        var playersGold = crowd.Enabled
            ? await GoldsAsync([.. _watchers.Keys.Select(watcher => watcher.PlayerId).Distinct()], stop)
            : new Dictionary<long, long>();

        // Nothing awaited from here: the round's guests are drawn once, and told with it.
        _roundId = round.Id;
        _betCursor = 0;
        _betsToldAt = 0;
        _betsFlushed = false;
        _realTotals = NoBets;
        shown.Begin(round, now, BetsTold, guests, [.. playersGold.Values]);
        var (arrived, left) = shown.TakeChanges();
        Publish(new Told(round.Id, results, Merged(_realTotals, shown.Totals), [], GuestsAtTable(), pot));

        // First seen mid-way (the host just started): nothing of what already happened is told — a zone's table shows it.
        _moment = first ? MomentOf(round, now) : Moment.None;
        if (first || unfinished)
        {
            StaleAll();
            return;
        }

        if (left.Count > 0 || arrived.Count > 0)
        {
            OfferAll([.. left.Select(RongHoFrames.PlayerLeft), .. arrived.Select(guest => RongHoFrames.PlayerJoined(guest.PlayerId, guest.DisplayName, guest.Money, Avatars.UrlFor(guest.PlayerId)))]);
        }
    }

    /// <summary>What of <paramref name="round"/> had happened by <paramref name="now"/>, for a narrator that saw none of it.</summary>
    private static Moment MomentOf(RongHoRoundRecord round, DateTimeOffset now) => round.Status switch
    {
        RongHoRoundStatus.Settled => Moment.Paid,
        RongHoRoundStatus.Voided => Moment.Refunded,
        RongHoRoundStatus.Closed when now >= round.Times.Reveals => Moment.Revealed,
        _ => Moment.Opened,
    };

    /// <summary>START_GAME, unless seen too late to count down with: the client counts from the frame, not from the open.</summary>
    private void TellStart(RongHoRoundRecord round, DateTimeOffset now)
    {
        _moment = Moment.Opened;
        var late = now - round.Times.Opens;
        if (late > ToldLateAfter || now >= round.Times.Closes)
        {
            StaleAll();
            return;
        }

        JsonArray[] start = Volatile.Read(ref _told)?.Pot is { } pot
            ? [RongHoFrames.StartGame(round.Gn), RongHoFrames.JackpotMeter(pot)]
            : [RongHoFrames.StartGame(round.Gn)];
        OfferAll(start, staleAfter: Deadline(ToldLateAfter - late));
    }

    /// <summary>
    /// The bets put down since the last telling (OTHERS_BET): every gate's total — the players' and the guests' —, and the chips
    /// of each bettor listed, with its gold after them. <paramref name="flush"/> once betting is over: every guest's bet still
    /// to come. Nothing when none came.
    /// </summary>
    private async Task TellBetsAsync(RongHoRoundRecord round, DateTimeOffset now, bool flush, CancellationToken stop)
    {
        _betsToldAt = time.GetTimestamp();
        var bets = await database.BackgroundAsync(token => store.ReadBetsAfterAsync(round.Id, _betCursor, token), stop);
        var told = Volatile.Read(ref _told)!;
        var bettors = told.Bettors;
        var realTotals = _realTotals;
        Dictionary<long, long> golds = [];
        if (bets.Count > 0)
        {
            var read = await database.BackgroundAsync(token => store.ReadGateTotalsAsync(round.Id, token), stop);
            bettors = await BettorsAsync(round.Id, stop);
            golds = await GoldsAsync([.. bettors.Select(bettor => bettor.PlayerId)], stop);
            realTotals = Totals(read);
        }

        // Nothing awaited from here: the guests' bets are counted once, and told with the players'.
        var guestBets = flush ? shown.Close(round.Id) : shown.Take(round, now);
        if (bets.Count == 0 && guestBets.Count == 0)
        {
            return;
        }

        if (bets.Count > 0)
        {
            _betCursor = bets[^1].BetId;
            _realTotals = realTotals;
        }

        var totals = Merged(_realTotals, shown.Totals);
        Publish(told with { Totals = totals, Bettors = bettors, Guests = GuestsAtTable() });

        var listed = bettors.ToDictionary(bettor => bettor.PlayerId);
        var added = new List<RongHoPlayerBets>();
        foreach (var player in bets.Where(bet => listed.ContainsKey(bet.PlayerId)).GroupBy(bet => bet.PlayerId))
        {
            added.Add(new RongHoPlayerBets(player.Key, listed[player.Key].DisplayName, golds[player.Key], Chips(player.Select(bet => (bet.GateId, bet.Amount)))));
        }

        var guests = shown.Guests.ToDictionary(guest => guest.PlayerId);
        foreach (var guest in guestBets.GroupBy(bet => bet.PlayerId))
        {
            if (guests.TryGetValue(guest.Key, out var at))
            {
                added.Add(new RongHoPlayerBets(guest.Key, at.DisplayName, at.Money, Chips(guest.Select(bet => (bet.Gate, bet.Amount)))));
            }
        }

        OfferAll([RongHoFrames.OthersBet(totals, added)]);
        if (guestBets.Count > 0)
        {
            chatter.Betting(round.Gn, [.. guestBets.GroupBy(bet => bet.PlayerId).Select(guest =>
                new RongHoGuestBets(guest.Key, guest.GroupBy(bet => bet.Gate).ToDictionary(gate => gate.Key, gate => gate.Sum(bet => bet.Amount))))]);
        }
    }

    /// <summary>
    /// FINISH_GAME at the reveal — the result published first, so a table read from now on shows it — unless seen too late: then
    /// a table, which carries it.
    /// </summary>
    private void TellResult(RongHoRoundRecord round, DateTimeOffset now)
    {
        _moment = Moment.Revealed;
        var result = new ShownResult(round.Gn, Shown(round.Coup, round.Gems));
        var told = Volatile.Read(ref _told)!;
        var results = told.Results.Add(result);
        Publish(told with { Results = results.Length > ResultsShown ? results.RemoveAt(0) : results });

        var late = now - round.Times.Reveals;
        if (late > ToldLateAfter)
        {
            StaleAll();
            return;
        }

        OfferAll([RongHoFrames.FinishGame(result.Coup)], staleAfter: Deadline(ToldLateAfter - late), resultOf: round.Gn);
    }

    /// <summary>
    /// PAY_MONEY once the round is settled: its bettors listed and the guests that bet paid, and to each player here who bet and
    /// is not listed, its own payment beside theirs — every real gold read from the ledger after the settlement, what each got
    /// back from the round's cards and stakes by the game's own rule (a tie's refunds included); the guests paid by the virtual
    /// table. The gates paid — the winning ones, and on a tie every refunded one too — fly their chips back.
    /// </summary>
    private async Task TellPaidAsync(RongHoRoundRecord round, CancellationToken stop)
    {
        var bettors = await BettorsAsync(round.Id, stop);
        var listedGolds = await GoldsAsync([.. bettors.Select(bettor => bettor.PlayerId)], stop);
        var watchers = _watchers.Keys.ToList();
        var watching = watchers.Select(watcher => watcher.PlayerId).Where(id => bettors.All(bettor => bettor.PlayerId != id)).Distinct().ToList();
        var stakes = watching.Count == 0
            ? new Dictionary<long, IReadOnlyDictionary<int, long>>()
            : await database.BackgroundAsync(token => store.ReadPlayerStakesAsync(round.Id, watching, token), stop);
        var golds = stakes.Count == 0 ? new Dictionary<long, long>() : await GoldsAsync([.. stakes.Keys], stop);
        // The round's pop, if it popped: told right after the payment (within its budget: past it, none — the meter is right
        // at the next round).
        var popped = await jackpot.PoppedAsync(round.Id, stop);

        // Nothing awaited from here: the guests are paid once, and told with the players.
        _moment = Moment.Paid;
        var guestsPaid = shown.Paid(round);
        var guests = shown.Guests.ToDictionary(guest => guest.PlayerId);
        Publish(Volatile.Read(ref _told)! with { Bettors = bettors, Guests = GuestsAtTable() });

        var payees = new List<Payee>(bettors.Length + guestsPaid.Count);
        payees.AddRange(bettors.Select(bettor => new Payee(bettor.PlayerId, bettor.DisplayName, listedGolds[bettor.PlayerId], Returned(bettor.Bets, round.Coup), GatesOf(bettor.Bets))));
        foreach (var paid in guestsPaid)
        {
            if (guests.TryGetValue(paid.PlayerId, out var guest))
            {
                payees.Add(new Payee(guest.PlayerId, guest.DisplayName, guest.Money, paid.Returned, GuestGates(paid.PlayerId)));
            }
        }

        IReadOnlyList<int> paidGates = [.. Gates.All.Where(gate => Paytable.ReturnMultiple(gate, round.Coup) > 0).Select(gate => (int)gate)];
        var version = Interlocked.Increment(ref _version);
        var shared = new Encoded([PayMoney(payees, paidGates)]);
        foreach (var watcher in watchers)
        {
            if (stakes.TryGetValue(watcher.PlayerId, out var own))
            {
                // Its own payment beside the others': found by its display name, its chips flown back by its uid.
                var mine = Stakes(own);
                var me = new Payee(watcher.PlayerId, watcher.DisplayName, golds[watcher.PlayerId], Returned(mine, round.Coup), GatesOf(mine));
                watcher.Offer(version, Encode(watcher.Codec, PayMoney([.. payees, me], paidGates)));
            }
            else
            {
                watcher.Offer(version, shared.For(watcher.Codec));
            }
        }

        if (popped is { } pop)
        {
            Publish(Volatile.Read(ref _told)! with { Pot = pop.PotAfter });
            OfferAll([RongHoFrames.JackpotPopped(pop.PotAfter, pop.Winners)]);
        }

        chatter.Paid(round.Gn, [.. guestsPaid.Select(paid => new RongHoGuestResult(paid.PlayerId, paid.Returned - paid.Staked))]);
    }

    /// <summary>
    /// A round refunded whole: each player here who bet in it is told — its gold as it stands, and why (E8-i) — kept through any
    /// table, for no table shows a refund; the guests get their stakes back from the virtual table.
    /// </summary>
    private async Task TellRefundAsync(RongHoRoundRecord round, CancellationToken stop)
    {
        var watchers = _watchers.Keys.ToList();
        var watching = watchers.Select(watcher => watcher.PlayerId).Distinct().ToList();
        var stakes = watching.Count == 0
            ? new Dictionary<long, IReadOnlyDictionary<int, long>>()
            : await database.BackgroundAsync(token => store.ReadPlayerStakesAsync(round.Id, watching, token), stop);
        IReadOnlyList<PlayerBalances> refunded = stakes.Count == 0
            ? []
            : await database.BackgroundBalancesAsync([.. stakes.Keys], stop);
        _moment = Moment.Refunded;
        shown.Refunded(round.Id);
        Publish(Volatile.Read(ref _told)! with { Guests = GuestsAtTable() });

        var version = Interlocked.Increment(ref _version);
        var balancesOf = refunded.ToDictionary(balance => balance.PlayerId);
        foreach (var watcher in watchers)
        {
            if (balancesOf.TryGetValue(watcher.PlayerId, out var balance))
            {
                watcher.Offer(
                    version,
                    Encode(watcher.Codec, RongHoFrames.RefreshMoney(balance.Gold, balance.Safe), RongHoFrames.Error(RongHoMessages.Voided(round.Gn))),
                    kept: true);
            }
        }
    }

    /// <summary>The round's bettors listed at the table: its largest stakes (test accounts and the crowd left out), with what each holds on each gate.</summary>
    private async Task<ImmutableArray<RongHoPlayer>> BettorsAsync(long roundId, CancellationToken stop)
    {
        var top = await database.BackgroundAsync(token => history.ReadTopBettorsAsync(roundId, BettorsShown, token), stop);
        if (top.Count == 0)
        {
            return [];
        }

        var ids = top.Select(player => player.PlayerId).ToList();
        var stakes = await database.BackgroundAsync(token => store.ReadPlayerStakesAsync(roundId, ids, token), stop);
        return [.. top.Select(player => new RongHoPlayer(player.PlayerId, player.DisplayName, 0, Avatars.UrlFor(player.PlayerId), Stakes(stakes.GetValueOrDefault(player.PlayerId))))];
    }

    /// <summary>The guests at the table now, as the table lists them: their money and, this round, their stakes.</summary>
    private ImmutableArray<RongHoPlayer> GuestsAtTable() =>
        [.. shown.Guests.Select(guest => new RongHoPlayer(guest.PlayerId, guest.DisplayName, guest.Money, Avatars.UrlFor(guest.PlayerId), Stakes(shown.StakesOf(guest.PlayerId))))];

    // The gates a guest holds this round, as the virtual table counted them.
    private IReadOnlyList<int> GuestGates(long guestId) => [.. shown.StakesOf(guestId).Where(stake => stake.Value > 0).Select(stake => stake.Key).Order()];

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

    /// <summary>The results shown so far, oldest first, as the database has them: none before its reveal.</summary>
    private async Task<ImmutableArray<ShownResult>> ReadResultsAsync(CancellationToken stop)
    {
        var newestFirst = await database.BackgroundAsync(token => history.ReadLastResultsAsync(ResultsShown, token), stop);
        return [.. newestFirst.Reverse().Select(result => new ShownResult(result.Gn, Shown(result.Coup, result.Gems)))];
    }

    /// <summary>A round's cards, result code and gems as the client reads them.</summary>
    private static RongHoShownCoup Shown(Coup coup, SlotGems gems) => new(
        new RongHoCards(coup.DragonCard.Wire(), coup.TigerCard.Wire()),
        coup.ResultCode,
        new RongHoSlotGems(gems.First, gems.Second, gems.Third, gems.Fourth, gems.Fifth));

    private static JsonArray PayMoney(IReadOnlyList<Payee> payees, IReadOnlyList<int> paidGates) =>
        RongHoFrames.PayMoney(
            [.. payees.Select(payee => new RongHoPayee(payee.DisplayName, payee.Gold, payee.Returned))],
            [.. paidGates.Select(gate => new RongHoPaidGate(gate, [.. payees.Where(payee => payee.Gates.Contains(gate)).Select(payee => payee.PlayerId)]))]);

    /// <summary>What a player's stakes get back from <paramref name="coup"/>: the game's own rule (Paytable), stake included.</summary>
    private static long Returned(IReadOnlyList<RongHoStake> stakes, Coup coup) =>
        stakes.Sum(stake => stake.Amount * Paytable.ReturnMultiple((Gate)stake.Gate, coup));

    private static IReadOnlyList<int> GatesOf(IReadOnlyList<RongHoStake> stakes) => [.. stakes.Select(stake => stake.Gate)];

    // A bettor's new chips, by gate (each flown as one chip of that value).
    private static IReadOnlyList<RongHoStake> Chips(IEnumerable<(int Gate, long Amount)> bets) =>
        [.. bets.GroupBy(bet => bet.Gate).OrderBy(gate => gate.Key).Select(gate => new RongHoStake(gate.Key, gate.Sum(bet => bet.Amount)))];

    private void OfferAll(JsonArray[] frames, long staleAfter = RongHoWatcher.Never, long resultOf = 0)
    {
        var version = Interlocked.Increment(ref _version);
        var encoded = new Encoded(frames);
        foreach (var watcher in _watchers.Keys)
        {
            watcher.Offer(version, encoded.For(watcher.Codec), staleAfter: staleAfter, resultOf: resultOf);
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

    private async Task RetryLaterAsync(RongHoWatcher watcher)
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

    /// <summary>The gates' totals by index (index i is eid i + 1), from the totals read by gate.</summary>
    private static ImmutableArray<long> Totals(IReadOnlyDictionary<int, long> read) =>
        [.. Enumerable.Range(1, Gates.Count).Select(gate => read.GetValueOrDefault(gate))];

    // The players' totals and the virtual table's, gate by gate (both indexed eid − 1).
    private static ImmutableArray<long> Merged(ImmutableArray<long> real, IReadOnlyList<long> guests) =>
        [.. Enumerable.Range(0, Gates.Count).Select(index => real[index] + guests[index])];

    private static IReadOnlyList<RongHoStake> Stakes(IReadOnlyDictionary<int, long>? held) =>
        held is null ? [] : [.. held.Where(gate => gate.Value > 0).OrderBy(gate => gate.Key).Select(gate => new RongHoStake(gate.Key, gate.Value))];

    /// <summary>A kept line as its JSON: the name and the words, what FETCH_CHAT_HISTORY shows.</summary>
    private static JsonObject ChatBody(RongHoChatLine line) => new JsonObject { ["n"] = line.DisplayName, ["m"] = line.Line };

    private static bool ReadChatBody(JsonNode body, out RongHoChatLine line)
    {
        if (body is JsonObject kept && kept["n"]?.GetValue<string>() is { } name && kept["m"]?.GetValue<string>() is { } words)
        {
            line = new RongHoChatLine(name, words);
            return true;
        }

        line = default;
        return false;
    }

    /// <summary>What of the round being narrated has been told.</summary>
    private enum Moment
    {
        None,
        Opened,
        Revealed,
        Paid,
        Refunded,
    }

    private readonly record struct ShownResult(long Gn, RongHoShownCoup Coup);

    /// <summary>A player PAY_MONEY pays, with the gates it held: its chips fly back from those that paid.</summary>
    private readonly record struct Payee(long PlayerId, string DisplayName, long Gold, long Returned, IReadOnlyList<int> Gates);

    /// <param name="Results">The results shown, oldest first, at most <see cref="ResultsShown"/>.</param>
    /// <param name="Totals">The gates' totals of round <paramref name="RoundId"/> by index (eid − 1), players' and guests', as last told.</param>
    /// <param name="Bettors">Its bettors listed, as last told — their golds read where they are shown.</param>
    /// <param name="Guests">The virtual table's guests, as last told: their money and their stakes this round.</param>
    private sealed record Told(long RoundId, ImmutableArray<ShownResult> Results, ImmutableArray<long> Totals, ImmutableArray<RongHoPlayer> Bettors, ImmutableArray<RongHoPlayer> Guests, long? Pot);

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
        [LoggerMessage(Level = LogLevel.Warning, Message = "Rong Ho's narration could not read the database: {Reason}; {HeldBack} more such failures since the last line")]
        public static partial void NarrationUnavailable(ILogger logger, string reason, long heldBack);

        [LoggerMessage(Level = LogLevel.Error, Message = "Rong Ho's narration failed; {HeldBack} more such failures since the last line")]
        public static partial void NarrationFailed(ILogger logger, Exception exception, long heldBack);

        [LoggerMessage(Level = LogLevel.Warning, Message = "A Rong Ho table could not be read: {Reason}; {HeldBack} more such failures since the last line")]
        public static partial void TableUnavailable(ILogger logger, string reason, long heldBack);

        [LoggerMessage(Level = LogLevel.Error, Message = "A Rong Ho table could not be read; {HeldBack} more such failures since the last line")]
        public static partial void TableFailed(ILogger logger, Exception exception, long heldBack);

        [LoggerMessage(Level = LogLevel.Error, Message = "Rong Ho's virtual table is on and the crowd gives game {GameId} no name (Crowd:Uses:{GameId} is not set): the table shows nobody")]
        public static partial void VirtualTableNameless(ILogger logger, short gameId);
    }
}
