using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Net.WebSockets;
using System.Runtime.CompilerServices;
using System.Text.Json.Nodes;
using Games.BauCua;
using Platform.Core.Ledger;
using Platform.GameHost.Games.Bots;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games.BauCua;
using Platform.Infrastructure.Hosting;
using Platform.Protocol.BauCua;
using Platform.Protocol.BauCua.LocThu;
using static Platform.GameHost.Realtime.SocketConnection;

namespace Platform.GameHost.Games.BauCua.LocThu;

/// <summary>
/// Tells the Dual zones watching Bầu Cua what happens to its rounds, on EVERY host (docs/HOP-DONG-DUAL.md L4): it follows
/// the round as this host reads it (<see cref="BauCuaRoundView"/>) and the database — never another host — and offers each
/// moment to the watchers of this host's sockets (<see cref="BauCuaLocThuWatcher"/>). Client sources under Client/assets/
/// baucualocthu/_restored_scripts/r000/: BCC = BauCuaController.ts.
/// </summary>
/// <remarks>
/// <para>A round is told as the client plays it (BCC:750-775): START_GAME as it opens — the client shakes 3 s, then counts the
/// bets down from 20 s (RoundSchedule.Default); OTHERS_BET as new bets come, every <see cref="BetsTold"/> as the live table
/// does — the gates' totals and the chips of the players listed; FINISH_GAME at the round's reveal; PAY_MONEY once it is
/// settled, with every player's gold read from the ledger after the settlement (L7). A round refunded tells each of its
/// bettors here, kept through any table.</para>
/// <para>The table is a ROOM, as the live table lists it (docs/THIET-KE-BAU-CUA.md §4.11, §11): the players watching here, the
/// round's bettors, and the virtual table's guests (<see cref="BauCuaVirtualTable"/>) — every one listed (<c>ruc</c> 0), the
/// client seating the eight richest by gold. A guest's money and bets are the virtual table's, in this host's memory alone:
/// never a bet, a row or a ledger entry. Guests come and go at a round's start (INGAME_USER_LEAVE_AND_JOIN_TABLE). They talk
/// now and then (<see cref="BauCuaBotChatter"/>): it hears the guests' chips of each OTHERS_BET and their payments of each
/// PAY_MONEY, and is asked at every step what is to be said now — told as any line of the table (<see cref="TellChat"/>).</para>
/// <para>🔴 The dice are drawn at the open and stored on the round's row: nothing of them leaves before its reveal. The results
/// this narrator shows are read with that rule (BauCuaHistoryStore.ReadLastResultsAsync) or added at the reveal itself.</para>
/// <para>A zone joining (1950), or one that fell behind, gets the table as it stands (<see cref="TableAsync"/>): its
/// player's own bets read by key — a bet another host took is in it (Tài Xỉu, review P5.6 round 2, NC-1).</para>
/// <para>What it tells is published before the version that tells it: a table read at a version shows every moment told up
/// to it, so what waits up to that version is dropped when it is shown.</para>
/// </remarks>
internal sealed partial class BauCuaLocThuNarrator(
    [FromKeyedServices(BauCuaLocThuOptions.GameId)] BauCuaRoundView view,
    [FromKeyedServices(BauCuaLocThuOptions.GameId)] IBauCuaRoundStore store,
    [FromKeyedServices(BauCuaLocThuOptions.GameId)] BauCuaHistoryStore history,
    DatabaseWork database,
    BalanceReader balances,
    [FromKeyedServices(BauCuaLocThuOptions.GameId)] BauCuaCrowd crowd,
    [FromKeyedServices(BauCuaLocThuOptions.GameId)] BauCuaVirtualTable shown,
    [FromKeyedServices(BauCuaLocThuOptions.GameId)] BauCuaBotChatter chatter,
    [FromKeyedServices(BauCuaLocThuOptions.GameId)] BauCuaJackpot jackpot,
    RetryJitter jitter,
    TimeProvider time,
    [FromKeyedServices(BauCuaLocThuOptions.GameId)] BauCuaMetrics metrics,
    ILogger<BauCuaLocThuNarrator> logger,
    BotChatTails tails,
    IBotKnobs knobs) : BackgroundService, IAsyncDisposable
{
    /// <summary>The results a table carries at most (soi cầu): Tài Xỉu shows as many.</summary>
    public const int ResultsShown = 100;

    /// <summary>
    /// The round's bettors listed at the table, its largest stakes first — beside the players watching here and the guests.
    /// The client seats the eight richest of all it is given by gold (prefab: eight player views).
    /// </summary>
    public const int BettorsShown = 50;

    /// <summary>How often new bets are told, as the live table did (median 405 ms, docs/THIET-KE-BAU-CUA.md §11): the client flies their chips as they come.</summary>
    public static readonly TimeSpan BetsTold = TimeSpan.FromMilliseconds(400);

    /// <summary>A moment — a round opening, its result — told later than this after it happened is not told: a table is.</summary>
    public static readonly TimeSpan ToldLateAfter = TimeSpan.FromSeconds(1);

    /// <summary>The pause before a table that could not be read is read again.</summary>
    private static readonly TimeSpan RetryPause = TimeSpan.FromSeconds(1);

    private static readonly TimeSpan LogWindow = TimeSpan.FromSeconds(10);

    private static readonly ImmutableArray<long> NoBets = [0, 0, 0, 0, 0, 0];

    private readonly ConcurrentDictionary<BauCuaLocThuWatcher, byte> _watchers = new();

    // The table's last lines, kept for a joiner and across a deploy (docs/THIET-KE-QUAN-LY-BOT.md §7.2). A line is told and kept under
    // _chatGate with the version it is told at, and a joiner's first room reads the version and the lines under it: each line reaches
    // the joiner once — in its room, or after it.
    private readonly Lock _chatGate = new();
    private readonly KeptChat<BauCuaChatLine> _chat = new(tails, time, BauCuaLocThuOptions.GameId, "", BotChatTails.Keep, ChatBody, ReadChatBody);

    // What each socket's Dual zone was given, by the zone's view (DualGateway: one per game and socket), for as long as it lives.
    private readonly ConditionalWeakTable<IZoneWatches, BauCuaLocThuSocket> _sockets = new();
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
    private bool _betsFlushed;
    private ImmutableArray<long> _realTotals = NoBets;
    private long? _rosterReadAt;

    /// <summary>The narrator's monotonic clock: the deadlines of the moments it offers.</summary>
    public long Timestamp => time.GetTimestamp();

    /// <summary>
    /// Work loop of the zone's socket, its 1950: a watcher for the zone from now on, in place of the one it had (the zone
    /// disposes that one). The zone's socket keeps what it was given across them.
    /// </summary>
    public BauCuaLocThuWatcher Watch(long playerId, string displayName, IZoneWatches zone)
    {
        ArgumentNullException.ThrowIfNull(zone);
        var watcher = new BauCuaLocThuWatcher(this, zone, _sockets.GetValue(zone, _ => new BauCuaLocThuSocket()), playerId, displayName);
        _watchers[watcher] = 0;
        zone.Watch(watcher);
        return watcher;
    }

    /// <summary>A watcher disposed: the zone left, logged out, or watches through another.</summary>
    public void Leave(BauCuaLocThuWatcher watcher) => _watchers.TryRemove(watcher, out _);

    /// <summary>
    /// The table as it stands, for one zone (INGAME_JOIN_TABLE_INFOS, then the gates' totals while betting), in
    /// <paramref name="codec"/>: the player itself — its bets and gold read by key —, the other players watching here and
    /// the round's bettors with their golds read, the guests as last told, the totals as last told, the results its socket
    /// was not given. Null when nothing can be shown yet: the first telling brings the zone its turn.
    /// </summary>
    public async Task<Outgoing[]?> TableAsync(BauCuaLocThuWatcher watcher, WebSocketMessageType codec, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(watcher);
        long version;
        IReadOnlyList<BauCuaChatLine> recalled;
        lock (_chatGate)
        {
            // The version and the lines kept up to it, read together: a line told after it follows the room.
            version = Volatile.Read(ref _version);
            recalled = watcher.Recalls ? _chat.Last(knobs.Now(BauCuaLocThuOptions.GameId)?.HistoryLines ?? 0) : [];
        }

        if (Volatile.Read(ref _told) is not { } told || view.Current is not { } round || view.DatabaseNow is not { } now)
        {
            return null;
        }

        var betting = round.Status == BauCuaRoundStatus.Open && now < round.Times.Closes;
        // Chips lie on the table while the round is played: a refunded or settled round's are taken off by the next start.
        var inPlay = round.Status is BauCuaRoundStatus.Open or BauCuaRoundStatus.Closed;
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

        var players = new List<BauCuaLocThuPlayer>(real.Length + told.Guests.Length);
        for (var i = 0; i < real.Length; i++)
        {
            var name = i == 0 ? watcher.DisplayName : others[real[i]];
            players.Add(new BauCuaLocThuPlayer(real[i], name, golds[i].Gold, Avatars.UrlFor(real[i]), Stakes(stakes.GetValueOrDefault(real[i]))));
        }

        foreach (var guest in told.Guests)
        {
            players.Add(inPlay && thisRound ? guest : guest with { Bets = [] });
        }

        var given = watcher.Socket.LastResult;
        var last = told.Results.IsEmpty ? (ShownResult?)null : told.Results[^1];
        var table = new BauCuaLocThuTable(
            betting ? BauCuaLocThuTablePhase.Betting : BauCuaLocThuTablePhase.Waiting,
            betting ? (long)Math.Max(0, (round.Times.Closes - now).TotalMilliseconds) : 0,
            last is { } lastShown ? lastShown.Reels : null,
            [.. told.Results.Where(result => result.Gn > given).Select(result => result.Dice)],
            players,
            HiddenPlayers: 0);

        // The totals as last told, so the table counts every bet — the client sums the gates from the players listed only.
        JsonArray[] frames = betting && thisRound
            ? [BauCuaLocThuFrames.JoinTableInfo(table), BauCuaLocThuFrames.OthersBet(told.Totals, [])]
            : [BauCuaLocThuFrames.JoinTableInfo(table)];
        if (told.Pot is { } pot)
        {
            // The jackpot's meter, and the Dual list's: the client never asks for them (docs/HOP-DONG-BAU-CUA.md §10).
            frames = [.. frames, BauCuaLocThuFrames.JackpotMeter(pot), BauCuaLocThuFrames.JackpotDualPools([new(BauCuaLocThuOptions.GameId, pot)])];
        }
        if (last is { } shownResult)
        {
            watcher.Socket.Gave(shownResult.Gn);
        }

        if (watcher.TakeRecall() && recalled.Count > 0)
        {
            // A joiner's first room: the table's last lines after it, as the chat lines they were (the client has no chat history).
            frames = [.. frames, .. recalled.Select(line => BauCuaLocThuFrames.Chat(line.PlayerId, line.Text))];
        }

        watcher.Shown(version);
        return Encode(codec, frames);
    }

    /// <summary>
    /// A chat line of the table (<see cref="BauCuaLocThuChatCommand"/>), told under its writer's id to every zone watching here — its
    /// writer's too: the client shows a line only when it comes back. Any thread.
    /// Kept for a joiner's first room (the last lines the bot settings give it) and across a deploy with the settings in the database;
    /// told nowhere else: no table shows chat, so a zone
    /// that falls behind, or a socket on another host, does not see it.
    /// </summary>
    public void TellChat(long writerId, string line)
    {
        var encoded = new Encoded([BauCuaLocThuFrames.Chat(writerId, line)]);
        long version;
        lock (_chatGate)
        {
            version = Interlocked.Increment(ref _version);
            _chat.Say(new BauCuaChatLine(writerId, line));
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
    public void RetryTable(BauCuaLocThuWatcher watcher)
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
        _supervised = BackgroundLoops.SuperviseAsync("Bau Cua's narrator", stop, _loop);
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
            case BauCuaRoundStatus.Open:
                if (_moment == Moment.None)
                {
                    TellStart(round, now);
                }

                if (now >= round.Times.Betting && time.GetElapsedTime(_betsToldAt) >= BetsTold)
                {
                    await TellBetsAsync(round, now, flush: false, stop);
                }

                break;

            case BauCuaRoundStatus.Closed or BauCuaRoundStatus.Settled:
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

                if (round.Status == BauCuaRoundStatus.Settled && _moment == Moment.Revealed)
                {
                    await TellPaidAsync(round, stop);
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

        if (chatter.Enabled)
        {
            // Every step, watched or not: with no player here the chatter drops what waits (BauCuaBotChatter.Tick).
            foreach (var line in chatter.Tick(round.Gn, [.. shown.Guests.Select(guest => new BauCuaBot(guest.PlayerId, guest.DisplayName))], !_watchers.IsEmpty))
            {
                TellChat(line.PlayerId, line.Text);
            }
        }
    }

    /// <summary>
    /// A round this narrator has not followed yet: the results read again — the one before may have been shown while it
    /// looked away —, the virtual table's guests for it (the bots' roster read again every <see cref="BauCuaCrowd.RosterEvery"/>),
    /// and, when the round before was not told to its end, every zone gets the game as it stands; else the guests who came
    /// and left are told.
    /// </summary>
    private async Task NewRoundAsync(BauCuaRoundRecord round, DateTimeOffset now, CancellationToken stop)
    {
        var first = _roundId == 0;
        var unfinished = !first && _moment is not (Moment.Paid or Moment.Refunded);
        var results = await ReadResultsAsync(stop);
        if (crowd.Enabled && (_rosterReadAt is not { } readAt || time.GetElapsedTime(readAt) >= BauCuaCrowd.RosterEvery))
        {
            crowd.Know(await database.BackgroundAsync(history.ReadCrowdIdentitiesAsync, stop));
            _rosterReadAt = time.GetTimestamp();
        }

        var guests = await crowd.GuestsAtAsync(round, stop);
        // Never holds the round up: not read in time, the meter as last told (BauCuaJackpot.ReadBudget).
        var pot = await jackpot.PotAsync(Volatile.Read(ref _told)?.Pot, stop);
        // The players watching here sit among the guests by gold, as the client seats them (BauCuaVirtualTable.Seat).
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
            OfferAll([.. left.Select(BauCuaLocThuFrames.PlayerLeft), .. arrived.Select(guest => BauCuaLocThuFrames.PlayerJoined(guest.PlayerId, guest.DisplayName, guest.Money, Avatars.UrlFor(guest.PlayerId)))]);
        }
    }

    /// <summary>What of <paramref name="round"/> had happened by <paramref name="now"/>, for a narrator that saw none of it.</summary>
    private static Moment MomentOf(BauCuaRoundRecord round, DateTimeOffset now) => round.Status switch
    {
        BauCuaRoundStatus.Settled => Moment.Paid,
        BauCuaRoundStatus.Voided => Moment.Refunded,
        BauCuaRoundStatus.Closed when now >= round.Times.Reveals => Moment.Revealed,
        _ => Moment.Opened,
    };

    /// <summary>START_GAME, unless seen too late to count down with: the client counts 20 s from the frame, not from the open.</summary>
    private void TellStart(BauCuaRoundRecord round, DateTimeOffset now)
    {
        _moment = Moment.Opened;
        var late = now - round.Times.Opens;
        if (late > ToldLateAfter || now >= round.Times.Closes)
        {
            StaleAll();
            return;
        }

        OfferAll(
            Volatile.Read(ref _told)?.Pot is { } pot ? [BauCuaLocThuFrames.StartGame(), BauCuaLocThuFrames.JackpotMeter(pot)] : [BauCuaLocThuFrames.StartGame()],
            staleAfter: Deadline(ToldLateAfter - late));
    }

    /// <summary>
    /// The bets put down since the last telling (OTHERS_BET): every gate's total — the players' and the guests' —, and the
    /// chips of each bettor listed, with its gold after them: the round's real bettors as read (their golds from the ledger),
    /// the guests by the virtual table. <paramref name="flush"/> once betting is over: every guest's bet still to come.
    /// Nothing when none came.
    /// </summary>
    private async Task TellBetsAsync(BauCuaRoundRecord round, DateTimeOffset now, bool flush, CancellationToken stop)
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
        var added = new List<BauCuaLocThuPlayerBets>();
        foreach (var player in bets.Where(bet => listed.ContainsKey(bet.PlayerId)).GroupBy(bet => bet.PlayerId))
        {
            added.Add(new BauCuaLocThuPlayerBets(player.Key, listed[player.Key].DisplayName, golds[player.Key], Chips(player.Select(bet => (bet.GateId, bet.Amount)))));
        }

        var guests = shown.Guests.ToDictionary(guest => guest.PlayerId);
        foreach (var guest in guestBets.GroupBy(bet => bet.PlayerId))
        {
            if (guests.TryGetValue(guest.Key, out var at))
            {
                added.Add(new BauCuaLocThuPlayerBets(guest.Key, at.DisplayName, at.Money, Chips(guest.Select(bet => (bet.Gate, bet.Amount)))));
            }
        }

        OfferAll([BauCuaLocThuFrames.OthersBet(totals, added)]);
        if (guestBets.Count > 0)
        {
            chatter.Betting(round.Gn, [.. guestBets.GroupBy(bet => bet.PlayerId).Select(guest =>
                new BauCuaGuestBets(guest.Key, guest.GroupBy(bet => bet.Gate).ToDictionary(gate => gate.Key, gate => gate.Sum(bet => bet.Amount))))]);
        }
    }

    /// <summary>
    /// FINISH_GAME at the reveal — the result published first, so a table read from now on shows it — unless seen too late:
    /// then a table, which carries it.
    /// </summary>
    private void TellResult(BauCuaRoundRecord round, DateTimeOffset now)
    {
        _moment = Moment.Revealed;
        var dice = Wire(round.Dice);
        var reels = ReelsOf(round.Reels, round.Gn);
        var told = Volatile.Read(ref _told)!;
        var results = told.Results.Add(new ShownResult(round.Gn, dice, reels));
        Publish(told with { Results = results.Length > ResultsShown ? results.RemoveAt(0) : results });

        var late = now - round.Times.Reveals;
        if (late > ToldLateAfter)
        {
            StaleAll();
            return;
        }

        OfferAll([BauCuaLocThuFrames.FinishGame(dice, reels)], staleAfter: Deadline(ToldLateAfter - late), resultOf: round.Gn);
    }

    /// <summary>
    /// PAY_MONEY once the round is settled: its bettors listed and the guests that bet paid, and to each player here who bet
    /// and is not listed, its own payment beside theirs — every real gold read from the ledger after the settlement (L7), what
    /// each got back from the round's dice and stakes by the game's own rule; the guests paid by the virtual table.
    /// </summary>
    private async Task TellPaidAsync(BauCuaRoundRecord round, CancellationToken stop)
    {
        var bettors = await BettorsAsync(round.Id, stop);
        var listedGolds = await GoldsAsync([.. bettors.Select(bettor => bettor.PlayerId)], stop);
        var watchers = _watchers.Keys.ToList();
        var watching = watchers.Select(watcher => watcher.PlayerId).Where(id => bettors.All(bettor => bettor.PlayerId != id)).Distinct().ToList();
        var stakes = watching.Count == 0
            ? new Dictionary<long, IReadOnlyDictionary<int, long>>()
            : await database.BackgroundAsync(token => store.ReadPlayerStakesAsync(round.Id, watching, token), stop);
        var golds = stakes.Count == 0 ? new Dictionary<long, long>() : await GoldsAsync([.. stakes.Keys], stop);
        var popped = await jackpot.PoppedAsync(round.Id, stop);

        // Nothing awaited from here: the guests are paid once, and told with the players.
        _moment = Moment.Paid;
        var guestsPaid = shown.Paid(round);
        var guests = shown.Guests.ToDictionary(guest => guest.PlayerId);
        Publish(Volatile.Read(ref _told)! with { Bettors = bettors, Guests = GuestsAtTable() });

        var payees = new List<Payee>(bettors.Length + guestsPaid.Count);
        payees.AddRange(bettors.Select(bettor => new Payee(bettor.PlayerId, bettor.DisplayName, listedGolds[bettor.PlayerId], Returned(bettor.Bets, round.Dice), GatesOf(bettor.Bets))));
        foreach (var paid in guestsPaid)
        {
            if (guests.TryGetValue(paid.PlayerId, out var guest))
            {
                payees.Add(new Payee(guest.PlayerId, guest.DisplayName, guest.Money, paid.Returned, GuestGates(paid.PlayerId)));
            }
        }

        var winning = Gates.Winning(round.Dice);
        var version = Interlocked.Increment(ref _version);
        var shared = new Encoded([PayMoney(payees, winning)]);
        foreach (var watcher in watchers)
        {
            if (stakes.TryGetValue(watcher.PlayerId, out var own))
            {
                // Its own payment beside the others': found by its display name, its chips flown back by its uid.
                var mine = Stakes(own);
                var me = new Payee(watcher.PlayerId, watcher.DisplayName, golds[watcher.PlayerId], Returned(mine, round.Dice), GatesOf(mine));
                watcher.Offer(version, Encode(watcher.Codec, PayMoney([.. payees, me], winning)));
            }
            else
            {
                watcher.Offer(version, shared.For(watcher.Codec));
            }
        }

        if (popped is { } pop)
        {
            // The round's pop, right after its payment: within the client's 3.6 s each winner's avatar shows its share
            // (docs/HOP-DONG-BAU-CUA.md §10), the meter goes back to the pool after it.
            Publish(Volatile.Read(ref _told)! with { Pot = pop.PotAfter });
            OfferAll([BauCuaLocThuFrames.JackpotPopped(pop.PotAfter, pop.Winners)]);
        }

        chatter.Paid(round.Gn, [.. guestsPaid.Select(paid => new BauCuaGuestResult(paid.PlayerId, paid.Returned - paid.Staked))]);
    }

    /// <summary>
    /// A round refunded whole: each player here who bet in it is told — its gold as it stands, and why (E8-i) — kept through
    /// any table, for no table shows a refund; the guests get their stakes back from the virtual table. The next round's start
    /// takes the round's chips off every table.
    /// </summary>
    private async Task TellRefundAsync(BauCuaRoundRecord round, CancellationToken stop)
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
                    Encode(watcher.Codec, BauCuaLocThuFrames.RefreshMoney(balance.Gold, balance.Safe), BauCuaLocThuFrames.Error(BauCuaMessages.Voided(round.Gn))),
                    kept: true);
            }
        }
    }

    /// <summary>
    /// The round's bettors listed at the table: its largest stakes (test accounts and the crowd left out), each with what it
    /// holds on each gate — never a gold the narrator made up: golds are read where they are told.
    /// </summary>
    private async Task<ImmutableArray<BauCuaLocThuPlayer>> BettorsAsync(long roundId, CancellationToken stop)
    {
        var top = await database.BackgroundAsync(token => history.ReadTopBettorsAsync(roundId, BettorsShown, token), stop);
        if (top.Count == 0)
        {
            return [];
        }

        var ids = top.Select(player => player.PlayerId).ToList();
        var stakes = await database.BackgroundAsync(token => store.ReadPlayerStakesAsync(roundId, ids, token), stop);
        return [.. top.Select(player => new BauCuaLocThuPlayer(player.PlayerId, player.DisplayName, 0, Avatars.UrlFor(player.PlayerId), Stakes(stakes.GetValueOrDefault(player.PlayerId))))];
    }

    /// <summary>The guests at the table now, as the table lists them: their money and, this round, their stakes.</summary>
    private ImmutableArray<BauCuaLocThuPlayer> GuestsAtTable() =>
        [.. shown.Guests.Select(guest => new BauCuaLocThuPlayer(guest.PlayerId, guest.DisplayName, guest.Money, Avatars.UrlFor(guest.PlayerId), Stakes(shown.StakesOf(guest.PlayerId))))];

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
        return [.. newestFirst.Reverse().Select(result => new ShownResult(result.Gn, Wire(result.Dice), ReelsOf(result.Reels, result.Gn)))];
    }

    // The slot reels a round shows: those it was drawn with (V032), or — a round from before them — the old decoration's.
    private static BauCuaLocThuReels ReelsOf(BauCuaReels? reels, long gn) =>
        reels is { } drawn ? new BauCuaLocThuReels((int)drawn.First, (int)drawn.Second) : BauCuaLocThuSlotReels.Of(gn);

    private static JsonArray PayMoney(IReadOnlyList<Payee> payees, IReadOnlyList<int> winning) =>
        BauCuaLocThuFrames.PayMoney(
            [.. payees.Select(payee => new BauCuaLocThuPayee(payee.DisplayName, payee.Gold, payee.Returned))],
            [.. winning.Select(gate => new BauCuaLocThuWinningGate(gate, [.. payees.Where(payee => payee.Gates.Contains(gate)).Select(payee => payee.PlayerId)]))]);

    /// <summary>What a player's stakes get back from <paramref name="dice"/>: the game's own rule (Paytable), stake included.</summary>
    private static long Returned(IReadOnlyList<BauCuaStake> stakes, Dice dice) =>
        stakes.Sum(stake => stake.Amount * Paytable.ReturnMultiple((Animal)stake.Gate, dice));

    private static IReadOnlyList<int> GatesOf(IReadOnlyList<BauCuaStake> stakes) => [.. stakes.Select(stake => stake.Gate)];

    // A bettor's new chips, by gate (each flown as one chip of that value).
    private static IReadOnlyList<BauCuaStake> Chips(IEnumerable<(int Gate, long Amount)> bets) =>
        [.. bets.GroupBy(bet => bet.Gate).OrderBy(gate => gate.Key).Select(gate => new BauCuaStake(gate.Key, gate.Sum(bet => bet.Amount)))];

    private void OfferAll(JsonArray[] frames, long staleAfter = BauCuaLocThuWatcher.Never, long resultOf = 0)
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

    private async Task RetryLaterAsync(BauCuaLocThuWatcher watcher)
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

    private static ImmutableArray<long> Totals(IReadOnlyDictionary<int, long> read) =>
        [.. Enumerable.Range(0, Gates.Count).Select(gate => read.GetValueOrDefault(gate))];

    // The players' totals and the virtual table's, gate by gate.
    private static ImmutableArray<long> Merged(ImmutableArray<long> real, IReadOnlyList<long> guests) =>
        [.. Enumerable.Range(0, Gates.Count).Select(gate => real[gate] + guests[gate])];

    private static IReadOnlyList<BauCuaStake> Stakes(IReadOnlyDictionary<int, long>? held) =>
        held is null ? [] : [.. held.Where(gate => gate.Value > 0).OrderBy(gate => gate.Key).Select(gate => new BauCuaStake(gate.Key, gate.Value))];

    /// <summary>Three animals as the client names them: the gate of each (eid 0..5).</summary>
    private static BauCuaDice Wire(Dice dice) => new((int)dice.First, (int)dice.Second, (int)dice.Third);

    /// <summary>A kept line as its JSON: the writer's id and the words.</summary>
    private static JsonObject ChatBody(BauCuaChatLine line) => new() { ["u"] = line.PlayerId, ["m"] = line.Text };

    private static bool ReadChatBody(JsonNode body, out BauCuaChatLine line)
    {
        if (body is JsonObject kept && kept["u"]?.GetValue<long>() is { } writer && kept["m"]?.GetValue<string>() is { } words)
        {
            line = new BauCuaChatLine(writer, words);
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

    private readonly record struct ShownResult(long Gn, BauCuaDice Dice, BauCuaLocThuReels Reels);

    /// <summary>A player PAY_MONEY pays, with the gates it held: its chips fly back from those that won.</summary>
    private readonly record struct Payee(long PlayerId, string DisplayName, long Gold, long Returned, IReadOnlyList<int> Gates);

    /// <param name="Results">The results shown, oldest first, at most <see cref="ResultsShown"/>.</param>
    /// <param name="Totals">The gates' totals of round <paramref name="RoundId"/>, the players' and the guests', as last told.</param>
    /// <param name="Bettors">Its bettors listed, as last told — their golds read where they are shown.</param>
    /// <param name="Guests">The virtual table's guests, as last told: their money and their stakes this round.</param>
    /// <param name="Pot">The jackpot's pool as last read (none: the jackpot is off).</param>
    private sealed record Told(long RoundId, ImmutableArray<ShownResult> Results, ImmutableArray<long> Totals, ImmutableArray<BauCuaLocThuPlayer> Bettors, ImmutableArray<BauCuaLocThuPlayer> Guests, long? Pot = null);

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
        [LoggerMessage(Level = LogLevel.Warning, Message = "Bau Cua's narration could not read the database: {Reason}; {HeldBack} more such failures since the last line")]
        public static partial void NarrationUnavailable(ILogger logger, string reason, long heldBack);

        [LoggerMessage(Level = LogLevel.Error, Message = "Bau Cua's narration failed; {HeldBack} more such failures since the last line")]
        public static partial void NarrationFailed(ILogger logger, Exception exception, long heldBack);

        [LoggerMessage(Level = LogLevel.Warning, Message = "A Bau Cua table could not be read: {Reason}; {HeldBack} more such failures since the last line")]
        public static partial void TableUnavailable(ILogger logger, string reason, long heldBack);

        [LoggerMessage(Level = LogLevel.Error, Message = "A Bau Cua table could not be read; {HeldBack} more such failures since the last line")]
        public static partial void TableFailed(ILogger logger, Exception exception, long heldBack);

        [LoggerMessage(Level = LogLevel.Error, Message = "Bau Cua's virtual table is on and the crowd gives game {GameId} no name (Crowd:Uses:{GameId} is not set): the table shows nobody")]
        public static partial void VirtualTableNameless(ILogger logger, short gameId);
    }
}
