using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Net.WebSockets;
using System.Text.Json.Nodes;
using Games.BauCua;
using Platform.Core.Ledger;
using Platform.GameHost.Games.Bots;
using Platform.GameHost.Games.House;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.BauCua;
using Platform.Infrastructure.Hosting;
using Platform.Protocol.BauCua;
using Platform.Protocol.BauCua.Classic;
using static Platform.GameHost.Realtime.SocketConnection;

namespace Platform.GameHost.Games.BauCua.Classic;

/// <summary>
/// Tells the sockets in Bầu Cua Classic's room what happens to its rounds, on EVERY host — as Lộc Thú's narrator tells its Dual
/// zones (docs/HOP-DONG-DUAL.md L4): it follows the round as this host reads it (<see cref="BauCuaRoundView"/>) and the database
/// — never another host — and offers each moment to the watchers of this host's sockets bound to the room
/// (<see cref="BauCuaClassicWatcher"/>). The frames are the classic client's (docs/HOP-DONG-BAU-CUA.md §9); its sources under
/// Client/assets/baucua/_restored_scripts/r000/: BCFSGV = BauCuaFullScreenGameView.ts.
/// </summary>
/// <remarks>
/// <para>A round is told as the client plays it: START_GAME (1100) as it opens — the client shakes 3 s, then counts the bets
/// down from 20 s (BCFSGV:685-716; RoundSchedule.Default); OTHERS_BET (1103) as new bets come, every <see cref="BetsTold"/>,
/// the gates' totals and, for each bettor listed, what it holds IN ALL on each gate — the client flies the difference
/// (BCFSGV:1014-1049); FINISH_GAME (1104) once the round is settled, its dice and its payments in ONE frame (BCFSGV:569-582),
/// every real gold read from the ledger after the settlement (L7). A round refunded tells each of its bettors here, kept through
/// any room.</para>
/// <para>The room is a TABLE as Lộc Thú's (docs/THIET-KE-BAU-CUA.md §4.11, §12): the players in it here, the round's bettors,
/// and the virtual table's guests (<see cref="BauCuaVirtualTable"/>) — every one listed (<c>ruc</c> 0), the client seating the
/// eight richest by gold. A guest's money and bets are the virtual table's, in this host's memory alone: never a bet, a row or
/// a ledger entry. Guests come and go at a round's start (200). They talk now and then (<see cref="BauCuaBotChatter"/>, in the
/// classic game's voice): it hears the guests' chips of each OTHERS_BET and their payments of each FINISH_GAME, and is asked at
/// every step what is to be said now — told as any line of the room (<see cref="TellChat"/>).</para>
/// <para>🔴 The dice are drawn at the open and stored on the round's row: nothing of them leaves before the round is settled —
/// the classic client shows the result with the payment. The results a room carries are those told, and those read at a
/// round's start of the rounds before it (BauCuaHistoryStore.ReadLastResultsAsync).</para>
/// <para>A socket joining, or one that fell behind, gets the room as it stands (<see cref="RoomAsync"/>): its player's own bets
/// read by key — a bet another host took is in it — and the last <see cref="BauCuaClassicWire.ResultsShown"/> results, which
/// the client puts in place of its soi cầu every time (BCFSGV:596-610).</para>
/// <para>What it tells is published before the version that tells it: a room read at a version shows every moment told up to
/// it, so what waits up to that version is dropped when it is shown.</para>
/// </remarks>
internal sealed partial class BauCuaClassicNarrator(
    [FromKeyedServices(BauCuaClassicOptions.GameId)] BauCuaRoundView view,
    [FromKeyedServices(BauCuaClassicOptions.GameId)] IBauCuaRoundStore store,
    [FromKeyedServices(BauCuaClassicOptions.GameId)] BauCuaHistoryStore history,
    DatabaseWork database,
    IGameSwitches switches,
    BalanceReader balances,
    [FromKeyedServices(BauCuaClassicOptions.GameId)] BauCuaCrowd crowd,
    [FromKeyedServices(BauCuaClassicOptions.GameId)] BauCuaVirtualTable shown,
    [FromKeyedServices(BauCuaClassicOptions.GameId)] BauCuaBotChatter chatter,
    [FromKeyedServices(BauCuaClassicOptions.GameId)] BauCuaJackpot jackpot,
    RetryJitter jitter,
    TimeProvider time,
    [FromKeyedServices(BauCuaClassicOptions.GameId)] BauCuaMetrics metrics,
    ILogger<BauCuaClassicNarrator> logger,
    BotChatTails tails,
    IBotKnobs knobs) : BackgroundService, IAsyncDisposable
{
    /// <summary>
    /// The round's bettors listed in the room, its largest stakes first — beside the players in it here and the guests. The
    /// client seats the eight richest of all it is given by gold (prefab_baucua: eight player views). Lộc Thú's number.
    /// </summary>
    public const int BettorsShown = 50;

    /// <summary>How often new bets are told: Lộc Thú's, the live table's (median 405 ms, docs/THIET-KE-BAU-CUA.md §11).</summary>
    public static readonly TimeSpan BetsTold = TimeSpan.FromMilliseconds(400);

    /// <summary>A moment — a round opening, its finish — told to a socket later than this after it happened is not told: a room is.</summary>
    public static readonly TimeSpan ToldLateAfter = TimeSpan.FromSeconds(1);

    /// <summary>The pause before a room that could not be read is read again.</summary>
    private static readonly TimeSpan RetryPause = TimeSpan.FromSeconds(1);

    private static readonly TimeSpan LogWindow = TimeSpan.FromSeconds(10);

    private static readonly ImmutableArray<long> NoBets = [0, 0, 0, 0, 0, 0];

    private readonly ConcurrentDictionary<BauCuaClassicWatcher, byte> _watchers = new();

    // The table's last lines, kept for a joiner and across a deploy (docs/THIET-KE-QUAN-LY-BOT.md §7.2). A line is told and kept under
    // _chatGate with the version it is told at, and a joiner's first room reads the version and the lines under it: each line reaches
    // the joiner once — in its room, or after it.
    private readonly Lock _chatGate = new();
    private readonly KeptChat<BauCuaChatLine> _chat = new(tails, time, BauCuaClassicOptions.GameId, "", BotChatTails.Keep, ChatBody, ReadChatBody);
    private readonly CancellationTokenSource _stop = new();
    private readonly LogThrottle _failures = new(time, LogWindow);
    private readonly LogThrottle _roomFailures = new(time, LogWindow);

    // What has been told, as rooms read it: swapped whole.
    private Told? _told;
    private long _version;
    private int _disposed;
    private Task? _loop;
    private Task? _switching;
    private Task? _supervised;

    // The game's switch as this host last read it, refreshed every couple of seconds OFF the narration loop: the close
    // block reads it synchronously. Open until the first read, so a host that just started never closes a live room on a
    // stale snapshot; a failed read keeps the last answer.
    private readonly Platform.GameHost.Tables.GameSwitchCache _switch = new(switches, [BauCuaClassicOptions.GameId], time, logger);

    // The narration loop's own.
    private long _roundId;
    private Moment _moment;
    private long _betCursor;
    private long _betsToldAt;
    private bool _betsFlushed;
    private ImmutableArray<long> _realTotals = NoBets;
    private long? _rosterReadAt;
    private long _closingToldFor;

    /// <summary>The narrator's monotonic clock: the deadlines of the moments it offers.</summary>
    public long Timestamp => time.GetTimestamp();

    /// <summary>
    /// A socket joined the room (<see cref="BauCuaClassicGame"/>): a watcher for its binding, told everything from now on. Its
    /// first turn, once <see cref="BauCuaClassicWatcher.Start"/> queues it, is the room.
    /// </summary>
    public BauCuaClassicWatcher Watch(long playerId, string displayName, IHouseRoomSocket socket)
    {
        ArgumentNullException.ThrowIfNull(socket);
        var watcher = new BauCuaClassicWatcher(this, socket, playerId, displayName);
        _watchers[watcher] = 0;
        return watcher;
    }

    /// <summary>A watcher disposed: its binding ended — the socket left, closed, logged out, or bound elsewhere.</summary>
    public void Leave(BauCuaClassicWatcher watcher) => _watchers.TryRemove(watcher, out _);

    /// <summary>
    /// The room as it stands, for one socket (INGAME_JOIN_TABLE_INFOS, then the gates' totals while betting), in its codec: the
    /// player itself — its bets and gold read by key —, the other players in the room here and the round's bettors with their
    /// golds read, the guests as last told, the totals as last told, the last results told. Before the narrator has a round to
    /// tell — the game's first, or a host just started — the players here alone, waiting: the client must have a room within
    /// 5 s of its join or it connects again (BCFSGV:307-312), and the first round's telling brings every socket a new one.
    /// </summary>
    public async Task<Outgoing[]> RoomAsync(BauCuaClassicWatcher watcher, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(watcher);
        long version;
        IReadOnlyList<BauCuaChatLine> recalled;
        lock (_chatGate)
        {
            // The version and the lines kept up to it, read together: a line told after it follows the room.
            version = Volatile.Read(ref _version);
            recalled = watcher.Recalls ? _chat.Last(knobs.Now(BauCuaClassicOptions.GameId)?.HistoryLines ?? 0) : [];
        }

        var told = Volatile.Read(ref _told) ?? Told.Nothing;
        var round = view.Current;
        // Taking bets by the database's clock as this host reckons it: how long they still are.
        TimeSpan? closesIn = round is { Status: BauCuaRoundStatus.Open } && view.DatabaseNow is { } now && now < round.Times.Closes
            ? round.Times.Closes - now
            : null;
        // Chips lie on the table while the round is played: a refunded or settled round's are taken off by the next start.
        var playing = round is { Status: BauCuaRoundStatus.Open or BauCuaRoundStatus.Closed } ? round : null;
        var thisRound = round is not null && told.RoundId == round.Id;

        // The real players in the room: this one, the others here, the round's bettors as last told — once each.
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
        IReadOnlyDictionary<long, IReadOnlyDictionary<int, long>> stakes = new Dictionary<long, IReadOnlyDictionary<int, long>>();
        if (playing is { } played)
        {
            stakes = await database.BoundedAsync(token => store.ReadPlayerStakesAsync(played.Id, real, token), cancellationToken);
        }

        var golds = await Task.WhenAll(real.Select(playerId => balances.AskAsync(playerId, cancellationToken)));

        var players = new List<BauCuaClassicPlayer>(real.Length + told.Guests.Length);
        for (var i = 0; i < real.Length; i++)
        {
            var name = i == 0 ? watcher.DisplayName : others[real[i]];
            players.Add(new BauCuaClassicPlayer(real[i], name, golds[i].Gold, Avatars.UrlFor(real[i]), Stakes(stakes.GetValueOrDefault(real[i]))));
        }

        foreach (var guest in told.Guests)
        {
            players.Add(playing is not null && thisRound ? guest : guest with { Bets = [] });
        }

        var room = new BauCuaClassicTable(
            closesIn is null ? BauCuaClassicPhase.Waiting : BauCuaClassicPhase.Betting,
            closesIn is { } left ? (long)Math.Max(0, left.TotalMilliseconds) : 0,
            told.Results,
            players,
            HiddenPlayers: 0);

        // The totals as last told, so the room counts every bet — the client sums the gates from the players listed only.
        JsonArray[] frames = closesIn is not null && thisRound
            ? [BauCuaClassicFrames.JoinTableInfo(room), BauCuaClassicFrames.OthersBet(told.Totals, [])]
            : [BauCuaClassicFrames.JoinTableInfo(room)];
        if (told.Pot is { } pot)
        {
            // The jackpot's meter: the client never asks for it (docs/HOP-DONG-BAU-CUA.md §10).
            frames = [.. frames, BauCuaClassicFrames.JackpotMeter(pot)];
        }

        if (watcher.TakeRecall() && recalled.Count > 0)
        {
            // A joiner's first room: the table's last lines after it, as the chat lines they were (the client has no chat history).
            frames = [.. frames, .. recalled.Select(line => BauCuaClassicFrames.Chat(line.PlayerId, line.Text))];
        }

        watcher.Shown(version);
        return Encode(watcher.Codec, frames);
    }

    /// <summary>
    /// A chat line of the room (<see cref="BauCuaClassicChatCommand"/>), told under its writer's id to every socket in it here —
    /// its writer's too: the client shows a line only when it comes back (BCFSGV:314-335, 373-376). Any thread.
    /// Kept for a joiner's first room (the last lines the bot settings give it) and across a deploy with the settings in the database;
    /// told nowhere else:
    /// no room shows chat, so a socket that falls behind, or one on another host, does not see it.
    /// </summary>
    public void TellChat(long writerId, string line)
    {
        var encoded = new Encoded([BauCuaClassicFrames.Chat(writerId, line)]);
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

    /// <summary>A socket took a room in place of what was told it.</summary>
    public void FellBehind(string why) => metrics.Behind(why);

    public void RoomFailed(Exception exception)
    {
        if (_roomFailures.TryWrite(out var heldBack))
        {
            if (DatabaseWork.IsTransient(exception))
            {
                Log.RoomUnavailable(logger, DatabaseWork.Describe(exception), heldBack);
            }
            else
            {
                Log.RoomFailed(logger, exception, heldBack);
            }
        }
    }

    /// <summary>A socket's room could not be read: its turn comes again after a pause, once at a time.</summary>
    public void RetryRoom(BauCuaClassicWatcher watcher)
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
        _switching = _switch.RunAsync(stop);
        _supervised = BackgroundLoops.SuperviseAsync("Bau Cua Classic's narrator", stop, _loop, _switching);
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
        if (_loop is { } loop && _switching is { } switching)
        {
            await Task.WhenAll(loop, switching).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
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
                    // The bets of its last moments, told before its finish: the totals the room shows hold every bet.
                    await TellBetsAsync(round, now, flush: true, stop);
                    _betsFlushed = true;
                }

                if (round.Status == BauCuaRoundStatus.Settled && _moment < Moment.Finished)
                {
                    await TellFinishAsync(round, stop);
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

        // The game closed from the operator's switch: once this round has shown its result (finished or refunded), the
        // sockets still in the room are sent the closing notice and the client leaves — at the idle phase, after the
        // finish, so a closing room still delivers the result (and the jackpot's pop) first. Told once per
        // round, so a step that runs again does not repeat it; a new round — which opens only while the switch is open —
        // clears it by its id. The switch is read OFF this loop (GameSwitchCache, ~2 s); until the cache has read it once
        // the game is open, so a host that just started never closes a live room on a stale snapshot; a failed read keeps
        // the last answer.
        if (_moment is Moment.Finished or Moment.Refunded && _closingToldFor != round.Id && !_watchers.IsEmpty
            && _switch.Known(BauCuaClassicOptions.GameId) && !_switch.IsOpen(BauCuaClassicOptions.GameId))
        {
            _closingToldFor = round.Id;
            // kept: a socket that fell behind takes a room, which carries nothing of the close — the notice must survive it.
            OfferAll([BauCuaClassicFrames.Closing(BauCuaClassicGame.NotServed)], kept: true);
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
    /// A round this narrator has not followed yet: the results read again — the one before may have been finished while it
    /// looked away —, the virtual table's guests for it (the crowd's names read again every <see cref="BauCuaCrowd.RosterEvery"/>),
    /// and, when the round before was not told to its end, every socket gets the room as it stands; else the guests who came
    /// and left are told.
    /// </summary>
    private async Task NewRoundAsync(BauCuaRoundRecord round, DateTimeOffset now, CancellationToken stop)
    {
        var first = _roundId == 0;
        var unfinished = !first && _moment is not (Moment.Finished or Moment.Refunded);
        var results = await ReadResultsAsync(round, stop);
        if (crowd.Enabled && (_rosterReadAt is not { } readAt || time.GetElapsedTime(readAt) >= BauCuaCrowd.RosterEvery))
        {
            crowd.Know(await database.BackgroundAsync(history.ReadCrowdIdentitiesAsync, stop));
            _rosterReadAt = time.GetTimestamp();
        }

        var guests = await crowd.GuestsAtAsync(round, stop);
        // Never holds the round up: not read in time, the meter as last told (BauCuaJackpot.ReadBudget).
        var pot = await jackpot.PotAsync(Volatile.Read(ref _told)?.Pot, stop);
        // The players in the room here sit among the guests by gold, as the client seats them (BauCuaVirtualTable.Seat).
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

        // First seen mid-way (the host just started): nothing of what already happened is told — a socket's room shows it.
        _moment = first ? MomentOf(round) : Moment.None;
        if (first || unfinished)
        {
            StaleAll();
            return;
        }

        if (left.Count > 0 || arrived.Count > 0)
        {
            OfferAll([
                .. left.Select(BauCuaClassicFrames.PlayerLeft),
                .. arrived.Select(guest => BauCuaClassicFrames.PlayerJoined(guest.PlayerId, guest.DisplayName, guest.Money, Avatars.UrlFor(guest.PlayerId))),
            ]);
        }
    }

    /// <summary>What of <paramref name="round"/> had happened, for a narrator that saw none of it: its finish is told only once it is settled.</summary>
    private static Moment MomentOf(BauCuaRoundRecord round) => round.Status switch
    {
        BauCuaRoundStatus.Settled => Moment.Finished,
        BauCuaRoundStatus.Voided => Moment.Refunded,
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
            Volatile.Read(ref _told)?.Pot is { } pot ? [BauCuaClassicFrames.StartGame(), BauCuaClassicFrames.JackpotMeter(pot)] : [BauCuaClassicFrames.StartGame()],
            staleAfter: Deadline(ToldLateAfter - late));
    }

    /// <summary>
    /// The bets put down since the last telling (OTHERS_BET): every gate's total — the players' and the guests' —, and each
    /// bettor listed who bet since, with what it holds IN ALL on each gate and its gold after: the round's real bettors as read
    /// (their golds from the ledger), the guests by the virtual table. <paramref name="flush"/> once betting is over: every
    /// guest's bet still to come. Nothing when none came.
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
        var changed = new List<BauCuaClassicBettor>();
        foreach (var playerId in bets.Select(bet => bet.PlayerId).Distinct())
        {
            if (listed.TryGetValue(playerId, out var bettor))
            {
                changed.Add(new BauCuaClassicBettor(playerId, bettor.DisplayName, golds[playerId], bettor.Bets));
            }
        }

        var guests = shown.Guests.ToDictionary(guest => guest.PlayerId);
        foreach (var guestId in guestBets.Select(bet => bet.PlayerId).Distinct())
        {
            if (guests.TryGetValue(guestId, out var at))
            {
                changed.Add(new BauCuaClassicBettor(guestId, at.DisplayName, at.Money, Stakes(shown.StakesOf(guestId))));
            }
        }

        OfferAll([BauCuaClassicFrames.OthersBet(totals, changed)]);
        if (guestBets.Count > 0)
        {
            chatter.Betting(round.Gn, [.. guestBets.GroupBy(bet => bet.PlayerId).Select(guest =>
                new BauCuaGuestBets(guest.Key, guest.GroupBy(bet => bet.Gate).ToDictionary(gate => gate.Key, gate => gate.Sum(bet => bet.Amount))))]);
        }
    }

    /// <summary>
    /// FINISH_GAME once the round is settled — its result published first, so a room read from now on shows it: its dice, its
    /// bettors listed and the guests that bet paid, and to each player here who bet and is not listed, its own payment beside
    /// theirs — every real gold read from the ledger after the settlement (L7), what each got back from the round's dice and
    /// stakes by the game's own rule; the guests paid by the virtual table. A socket whose turn comes later than
    /// <see cref="ToldLateAfter"/> after it gets a room instead, which carries the result and the golds.
    /// </summary>
    private async Task TellFinishAsync(BauCuaRoundRecord round, CancellationToken stop)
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
        _moment = Moment.Finished;
        var dice = Wire(round.Dice);
        var guestsPaid = shown.Paid(round);
        var guests = shown.Guests.ToDictionary(guest => guest.PlayerId);
        var told = Volatile.Read(ref _told)!;
        var results = told.Results.Add(dice);
        Publish(told with
        {
            Results = results.Length > BauCuaClassicWire.ResultsShown ? results.RemoveAt(0) : results,
            Bettors = bettors,
            Guests = GuestsAtTable(),
        });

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
        var staleAfter = Deadline(ToldLateAfter);
        var shared = new Encoded([Finish(dice, payees, winning)]);
        foreach (var watcher in watchers)
        {
            if (stakes.TryGetValue(watcher.PlayerId, out var own))
            {
                // Its own payment beside the others': found by its display name, its chips flown back by its uid.
                var mine = Stakes(own);
                var me = new Payee(watcher.PlayerId, watcher.DisplayName, golds[watcher.PlayerId], Returned(mine, round.Dice), GatesOf(mine));
                watcher.Offer(version, Encode(watcher.Codec, Finish(dice, [.. payees, me], winning)), staleAfter: staleAfter);
            }
            else
            {
                watcher.Offer(version, shared.For(watcher.Codec), staleAfter: staleAfter);
            }
        }

        if (popped is { } pop)
        {
            // The round's pop, right after its finish: within the client's 3.6 s each winner's avatar shows its share, the
            // meter's spine plays "win" until the next start (docs/HOP-DONG-BAU-CUA.md §10).
            Publish(Volatile.Read(ref _told)! with { Pot = pop.PotAfter });
            OfferAll([BauCuaClassicFrames.JackpotPopped(pop.PotAfter, pop.Winners)]);
        }

        chatter.Paid(round.Gn, [.. guestsPaid.Select(paid => new BauCuaGuestResult(paid.PlayerId, paid.Returned - paid.Staked))]);
    }

    /// <summary>
    /// A round refunded whole: each player here who bet in it is told — its gold as it stands, and why (E8-i) — kept through
    /// any room, for no room shows a refund; the guests get their stakes back from the virtual table. The next round's start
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
                    Encode(
                        watcher.Codec,
                        BauCuaClassicFrames.MoneyUpdated([new BauCuaClassicGold(watcher.PlayerId, balance.Gold)]),
                        BauCuaClassicFrames.Error(BauCuaMessages.Voided(round.Gn))),
                    kept: true);
            }
        }
    }

    /// <summary>
    /// The round's bettors listed in the room: its largest stakes (test accounts and the crowd left out), each with what it holds
    /// on each gate — never a gold the narrator made up: golds are read where they are told.
    /// </summary>
    private async Task<ImmutableArray<BauCuaClassicPlayer>> BettorsAsync(long roundId, CancellationToken stop)
    {
        var top = await database.BackgroundAsync(token => history.ReadTopBettorsAsync(roundId, BettorsShown, token), stop);
        if (top.Count == 0)
        {
            return [];
        }

        var ids = top.Select(player => player.PlayerId).ToList();
        var stakes = await database.BackgroundAsync(token => store.ReadPlayerStakesAsync(roundId, ids, token), stop);
        return [.. top.Select(player => new BauCuaClassicPlayer(player.PlayerId, player.DisplayName, 0, Avatars.UrlFor(player.PlayerId), Stakes(stakes.GetValueOrDefault(player.PlayerId))))];
    }

    /// <summary>The guests in the room now, as the room lists them: their money and, this round, their stakes.</summary>
    private ImmutableArray<BauCuaClassicPlayer> GuestsAtTable() =>
        [.. shown.Guests.Select(guest => new BauCuaClassicPlayer(guest.PlayerId, guest.DisplayName, guest.Money, Avatars.UrlFor(guest.PlayerId), Stakes(shown.StakesOf(guest.PlayerId))))];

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

    /// <summary>
    /// The results of the rounds before <paramref name="round"/>, oldest first, at most the soi cầu's: <paramref name="round"/>'s
    /// own only once it is settled — the database shows a result from its reveal, the classic client from its finish.
    /// </summary>
    private async Task<ImmutableArray<BauCuaDice>> ReadResultsAsync(BauCuaRoundRecord round, CancellationToken stop)
    {
        var newestFirst = await database.BackgroundAsync(token => history.ReadLastResultsAsync(BauCuaClassicWire.ResultsShown + 1, token), stop);
        return
        [
            .. newestFirst
                .Where(result => result.Gn != round.Gn || round.Status == BauCuaRoundStatus.Settled)
                .Take(BauCuaClassicWire.ResultsShown)
                .Reverse()
                .Select(result => Wire(result.Dice)),
        ];
    }

    private static JsonArray Finish(BauCuaDice dice, IReadOnlyList<Payee> payees, IReadOnlyList<int> winning) =>
        BauCuaClassicFrames.FinishGame(
            dice,
            [.. payees.Select(payee => new BauCuaClassicPayee(payee.DisplayName, payee.Gold, payee.Returned))],
            [.. winning.Select(gate => new BauCuaClassicWinningGate(gate, [.. payees.Where(payee => payee.Gates.Contains(gate)).Select(payee => payee.PlayerId)]))]);

    /// <summary>What a player's stakes get back from <paramref name="dice"/>: the game's own rule (Paytable), stake included.</summary>
    private static long Returned(IReadOnlyList<BauCuaStake> stakes, Dice dice) =>
        stakes.Sum(stake => stake.Amount * Paytable.ReturnMultiple((Animal)stake.Gate, dice));

    private static IReadOnlyList<int> GatesOf(IReadOnlyList<BauCuaStake> stakes) => [.. stakes.Select(stake => stake.Gate)];

    private void OfferAll(JsonArray[] frames, long staleAfter = BauCuaClassicWatcher.Never, bool kept = false)
    {
        var version = Interlocked.Increment(ref _version);
        var encoded = new Encoded(frames);
        foreach (var watcher in _watchers.Keys)
        {
            watcher.Offer(version, encoded.For(watcher.Codec), kept: kept, staleAfter: staleAfter);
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

    /// <summary>Published before the version that tells it is taken (<see cref="RoomAsync"/> reads the version first).</summary>
    private void Publish(Told told) => Volatile.Write(ref _told, told);

    /// <summary>The narrator's monotonic instant <paramref name="left"/> from now.</summary>
    private long Deadline(TimeSpan left) => time.GetTimestamp() + (long)(Math.Max(0, left.TotalSeconds) * time.TimestampFrequency);

    private async Task RetryLaterAsync(BauCuaClassicWatcher watcher)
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
        Finished,
        Refunded,
    }

    /// <summary>A player FINISH_GAME pays, with the gates it held: its chips fly back from those that won.</summary>
    private readonly record struct Payee(long PlayerId, string DisplayName, long Gold, long Returned, IReadOnlyList<int> Gates);

    /// <param name="Results">The results shown, oldest first, at most <see cref="BauCuaClassicWire.ResultsShown"/>.</param>
    /// <param name="Totals">The gates' totals of round <paramref name="RoundId"/>, the players' and the guests', as last told.</param>
    /// <param name="Bettors">Its bettors listed, as last told — their golds read where they are shown.</param>
    /// <param name="Guests">The virtual table's guests, as last told: their money and their stakes this round.</param>
    /// <param name="Pot">The jackpot's pool as last read (none: the jackpot is off).</param>
    private sealed record Told(long RoundId, ImmutableArray<BauCuaDice> Results, ImmutableArray<long> Totals, ImmutableArray<BauCuaClassicPlayer> Bettors, ImmutableArray<BauCuaClassicPlayer> Guests, long? Pot = null)
    {
        /// <summary>Before the first round this narrator saw: no round, no result, nobody but the players here.</summary>
        public static Told Nothing { get; } = new(0, [], NoBets, [], []);
    }

    /// <summary>Frames, encoded once per frame type, for every socket of that type.</summary>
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
        [LoggerMessage(Level = LogLevel.Warning, Message = "Bau Cua Classic's narration could not read the database: {Reason}; {HeldBack} more such failures since the last line")]
        public static partial void NarrationUnavailable(ILogger logger, string reason, long heldBack);

        [LoggerMessage(Level = LogLevel.Error, Message = "Bau Cua Classic's narration failed; {HeldBack} more such failures since the last line")]
        public static partial void NarrationFailed(ILogger logger, Exception exception, long heldBack);

        [LoggerMessage(Level = LogLevel.Warning, Message = "A Bau Cua Classic room could not be read: {Reason}; {HeldBack} more such failures since the last line")]
        public static partial void RoomUnavailable(ILogger logger, string reason, long heldBack);

        [LoggerMessage(Level = LogLevel.Error, Message = "A Bau Cua Classic room could not be read; {HeldBack} more such failures since the last line")]
        public static partial void RoomFailed(ILogger logger, Exception exception, long heldBack);

        [LoggerMessage(Level = LogLevel.Error, Message = "Bau Cua Classic's virtual table is on and the crowd gives game {GameId} no name (Crowd:Uses:{GameId} is not set): the table shows nobody")]
        public static partial void VirtualTableNameless(ILogger logger, short gameId);
    }
}
