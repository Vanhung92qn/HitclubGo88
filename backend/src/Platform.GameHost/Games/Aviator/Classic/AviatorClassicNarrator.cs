using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Net.WebSockets;
using System.Text.Json.Nodes;
using Games.Aviator;
using Games.Aviator.Classic;
using Platform.GameHost.Games.TaiXiu;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games.Aviator;
using Platform.Infrastructure.Games.TaiXiu;
using Platform.Infrastructure.Hosting;
using Platform.Protocol.Aviator.Classic;
using static Platform.GameHost.Realtime.SocketConnection;

namespace Platform.GameHost.Games.Aviator.Classic;

/// <summary>
/// What the players have been told of the round being played (<see cref="AviatorClassicNarrator.Seen"/>): nothing here is ahead of the wire.
/// </summary>
/// <param name="Round">The round as last told: its crash only once it is settled.</param>
/// <param name="Rate">In the air, the rate of the last look that saw the bird alive; null on the ground.</param>
/// <param name="Bets">The round's bets as last told, the virtual table's among them (ids below zero).</param>
/// <param name="Chat">The chat's lines as last told, oldest first.</param>
internal sealed record AviatorClassicSeen(AviatorRoundView Round, int? Rate, IReadOnlyList<AviatorBetRow> Bets, IReadOnlyList<ChatLineRecord> Chat);

/// <summary>
/// Tells the minigame zones watching Aviator Classic what happens to its rounds (docs/cong/go88/HOP-DONG-AVIATOR.md §3, §5.2, §6), on every
/// host that speaks the generation-B wire: it follows the round as this host reads it from the database, and offers each moment to the
/// watchers of this host's sockets (<see cref="AviatorClassicWatcher"/>) — 100005, 100008 every <see cref="BetsTold"/>, 100006, 100009 every
/// <see cref="FlightTold"/>, 100007 once the round is settled, 100016 a second after — and the chat (100010).
/// </summary>
/// <remarks>
/// <para>🔴 It knows no crash point of a live round: it reads <see cref="AviatorRoundView"/>, whose statement leaves it out until the round has
/// crashed in the database, and once the clock has passed it (<see cref="AviatorRoundView.Down"/>) it tells nothing more of the flight. A
/// 100009 says the rate of the clock it was read at, rounded down, and a snapshot the flight up to the last look that saw the bird alive
/// (<see cref="PhaseOf"/>): never a rate the bird has not reached (§6, §7).</para>
/// <para>What a snapshot shows and the version it was read at are taken together (<see cref="Tell"/>): a snapshot shows everything told up
/// to its version and nothing told after it, so no frame applies twice — the strip would show a crash twice.</para>
/// </remarks>
internal sealed partial class AviatorClassicNarrator(
    [FromKeyedServices(ClassicRules.GameId)] IAviatorRoundStore store,
    [FromKeyedServices(ClassicRules.GameId)] AviatorHistoryStore history,
    [FromKeyedServices(ClassicRules.GameId)] AviatorOptions options,
    [FromKeyedServices(ClassicRules.GameId)] ITaiXiuChat chat,
    AviatorClassicVirtualTable table,
    AviatorClassicJackpot jackpot,
    DatabaseWork database,
    RetryJitter jitter,
    TimeProvider time,
    [FromKeyedServices(ClassicRules.GameId)] AviatorMetrics metrics,
    ILogger<AviatorClassicNarrator> logger) : BackgroundService, IAsyncDisposable
{
    /// <summary>How often the round is read while it is closed: its take-off and its crash are told within this of the database.</summary>
    public static readonly TimeSpan FlightLook = TimeSpan.FromMilliseconds(50);

    /// <summary>How often the round is read on the ground.</summary>
    public static readonly TimeSpan GroundLook = TimeSpan.FromMilliseconds(250);

    /// <summary>The bets placed meanwhile, told together (100008).</summary>
    public static readonly TimeSpan BetsTold = TimeSpan.FromMilliseconds(400);

    /// <summary>
    /// One moment of the flight (100009) every this long: half the client's second without one, after which it stands still (§6; AC:137,
    /// 604) — the other half for the network.
    /// </summary>
    public static readonly TimeSpan FlightTold = TimeSpan.FromMilliseconds(250);

    /// <summary>How often the chat is read: four times a second, as Tài Xỉu's narrator reads its own.</summary>
    public static readonly TimeSpan ChatRead = TimeSpan.FromMilliseconds(250);

    /// <summary>The strip a snapshot carries (<c>htr</c>): the client keeps 50 (LSP:67-69).</summary>
    public const int ResultsShown = 50;

    private static readonly TimeSpan RetryPause = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan LogWindow = TimeSpan.FromSeconds(10);

    private readonly ConcurrentDictionary<AviatorClassicWatcher, byte> _watchers = new();
    private readonly CancellationTokenSource _stop = new();
    private readonly LogThrottle _failures = new(time, LogWindow);
    private readonly LogThrottle _chatFailures = new(time, LogWindow);
    private readonly LogThrottle _snapshotFailures = new(time, LogWindow);
    private readonly LiveChat _liveChat = new(time);

    // What a snapshot shows, and the version it was told at: changed together, read together.
    private readonly Lock _gate = new();
    private Told? _told;
    private long _version;

    private int _disposed;
    private Task? _loop;
    private Task? _supervised;

    // The narration loop's own.
    private long _roundId;
    private Stage _stage;
    private readonly Dictionary<long, AviatorBetRow> _known = [];
    private long _betsReadAt;
    private long _flightToldAt;
    private long _chatReadAt;
    private bool _chatBegun;

    /// <summary>How many zones of this host watch the game now.</summary>
    public int Watching => _watchers.Count;

    /// <summary>What the players have been told of the round, for its guests' chat; null before the first round. Any thread.</summary>
    public AviatorClassicSeen? Seen
    {
        get
        {
            Told? told;
            lock (_gate)
            {
                told = _told;
            }

            return told is null
                ? null
                : new AviatorClassicSeen(
                    told.Round,
                    told.Round is { IsFlying: true, FlyingAt: { } flying } && told.Alive is { } alive ? options.Version.Curve.AtMs((long)(alive - flying).TotalMilliseconds) : null,
                    told.Bets,
                    told.Chat);
        }
    }

    /// <summary>Work loop of the zone's socket, its 100000: a watcher for the zone from now on, in place of the one it had.</summary>
    public AviatorClassicWatcher Watch(long playerId, string displayName, IZoneWatches zone)
    {
        ArgumentNullException.ThrowIfNull(zone);
        var watcher = new AviatorClassicWatcher(this, zone, playerId, displayName);
        _watchers[watcher] = 0;
        zone.Watch(watcher);
        return watcher;
    }

    /// <summary>A watcher disposed: the zone left, logged out, or watches through another.</summary>
    public void Leave(AviatorClassicWatcher watcher) => _watchers.TryRemove(watcher, out _);

    /// <summary>
    /// The game as it stands, for one zone (100000, §5.1): what was told up to the version it is read at, with the reader's own bets read
    /// from the database now. Null before the first round: the first telling brings the zone its turn.
    /// </summary>
    public async Task<Outgoing[]?> SnapshotAsync(AviatorClassicWatcher watcher, WebSocketMessageType codec, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(watcher);
        long version;
        Told? told;
        lock (_gate)
        {
            version = _version;
            told = _told;
        }

        if (told is null)
        {
            return null;
        }

        var round = told.Round;
        var own = await database.BoundedAsync(token => store.ReadOwnBetsAsync(round.Id, watcher.PlayerId, token), cancellationToken);
        var clock = round.Clock + time.GetElapsedTime(told.ReadAt);
        var (phase, remaining, flown) = PhaseOf(round, clock, told.Alive);
        var shown = told.Bets.Where(bet => bet.Status != AviatorBetStatus.Refunded).ToList();
        var snapshot = new AviatorClassicSnapshot(
            round.Gn,
            phase,
            remaining,
            (long)options.Schedule.Betting.TotalMilliseconds,
            [.. shown.Where(bet => bet.Status != AviatorBetStatus.CashedOut).Select(BetLine)],
            [.. shown.Where(bet => bet.Status == AviatorBetStatus.CashedOut).Select(CashLine)],
            shown.Sum(bet => bet.Stake),
            Won(shown),
            told.Results,
            [.. told.Chat.Select(line => new AviatorClassicChatLine(line.DisplayName, line.Body))],
            [
                .. own.Where(bet => bet.Status is AviatorBetStatus.Open or AviatorBetStatus.CashedOut)
                    .Select(bet => new AviatorClassicOwnBet(bet.Stake, bet.Panel, bet.Won ?? 0, bet.AutoRate)),
            ],
            flown,
            flown is { } ms && options.Version.Curve.AtMs(ms) > AviatorClassicWire.JackpotLightRate * 100,
            jackpot.On ? told.Pot : null);
        watcher.Shown(version);
        return Encode(codec, [AviatorClassicFrames.Snapshot(snapshot)]);
    }

    /// <summary>A request of this zone whose money outcome is not known: its next turn is a snapshot, its own bets read anew.</summary>
    public void Refresh(IZoneWatches? zone)
    {
        if (zone?.Watching(AviatorClassicWire.Plugin) is AviatorClassicWatcher watcher)
        {
            long version;
            lock (_gate)
            {
                version = ++_version;
            }

            watcher.Stale(version);
        }
    }

    public void FellBehind(string why) => metrics.Behind(why);

    public void SnapshotFailed(Exception exception)
    {
        if (_snapshotFailures.TryWrite(out var heldBack))
        {
            if (DatabaseWork.IsTransient(exception))
            {
                Log.SnapshotUnavailable(logger, DatabaseWork.Describe(exception), heldBack);
            }
            else
            {
                Log.SnapshotFailed(logger, exception, heldBack);
            }
        }
    }

    /// <summary>A zone's snapshot could not be read: its turn comes again after a pause, once at a time.</summary>
    public void RetrySnapshot(AviatorClassicWatcher watcher)
    {
        if (watcher.TryBeginRetry())
        {
            _ = RetryLaterAsync(watcher);
        }
    }

    public override Task StartAsync(CancellationToken cancellationToken)
    {
        var stop = _stop.Token;
        _loop = NarrateAsync(stop);
        _supervised = BackgroundLoops.SuperviseAsync("Aviator Classic's narrator", stop, _loop);
        return base.StartAsync(cancellationToken);
    }

    /// <summary>Nothing: the narrator tells the sockets through the drain, and ends with the host (<see cref="DisposeAsync"/>).</summary>
    public override Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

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

    /// <summary>
    /// The phase a snapshot shows at <paramref name="clock"/> (AC:249): <c>rmT</c> only while bets are taken, <c>cCUCO</c> only in the air.
    /// 🔴 The flight up to <paramref name="alive"/> and no further — the database's clock of the last look that saw the bird in the air and
    /// not <see cref="AviatorRoundView.Down"/>; none yet, the take-off: a round past its crash time whose settle is late, or a look that
    /// comes late, shows no moment the bird may not have reached (§6, §7), nor lights the jackpot (<c>iJp</c>, past ×1,000) of an ordinary
    /// round that crashed at ×900 (§8).
    /// </summary>
    internal static (AviatorClassicPhase Phase, long Remaining, long? FlownMs) PhaseOf(AviatorRoundView round, DateTimeOffset clock, DateTimeOffset? alive) => round switch
    {
        { Status: AviatorRoundStatus.Open } => (AviatorClassicPhase.Betting, Math.Max(0, (long)(round.ClosesAt - clock).TotalMilliseconds), null),
        { Status: AviatorRoundStatus.Closed, FlyingAt: { } flying } => (AviatorClassicPhase.Flying, 0, Math.Max(0, (long)((alive ?? flying) - flying).TotalMilliseconds)),
        { Status: AviatorRoundStatus.Settled } => (AviatorClassicPhase.Crashed, 0, null),
        // Closed on the ground, frozen or refunded: the bets are taken no more and the bird is not up — the next 100005 opens the next round.
        _ => (AviatorClassicPhase.Betting, 0, null),
    };

    private async Task NarrateAsync(CancellationToken stop)
    {
        while (!stop.IsCancellationRequested)
        {
            var wait = GroundLook;
            try
            {
                if (await database.BackgroundAsync(store.ReadLatestViewAsync, stop) is { } round)
                {
                    wait = round.Status == AviatorRoundStatus.Closed ? FlightLook : GroundLook;
                    await StepAsync(round, stop);
                }
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                // Told nothing more this look: the next one tries again from where this one stood.
                Report(_failures, ex, chat: false);
            }

            try
            {
                if (_told is not null && (_chatReadAt == 0 || time.GetElapsedTime(_chatReadAt) >= ChatRead))
                {
                    _chatReadAt = time.GetTimestamp();
                    await ChatAsync(stop);
                }
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                // The chat waits for the next read: the round goes on without it.
                Report(_chatFailures, ex, chat: true);
            }

            try
            {
                await Task.Delay(wait, time, stop);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }

    /// <summary>One look at the round: what happened since the last is told, in order.</summary>
    private async Task StepAsync(AviatorRoundView round, CancellationToken stop)
    {
        var told = _told;
        if (told is null || round.Id != _roundId)
        {
            var first = _roundId == 0;
            var unfinished = !first && _stage is not (Stage.Ended or Stage.Refunded);
            var results = await database.BackgroundAsync(token => history.ReadCrashRatesAsync(ResultsShown, token), stop);
            // The pool as the game told it, read once at the start; later, each take-off and each pop tell it anew.
            var pot = told?.Pot ?? (jackpot.On ? await jackpot.PotAsync(stop) : null);
            _roundId = round.Id;
            _known.Clear();
            _betsReadAt = 0;
            _flightToldAt = 0;
            told = new Told(round, time.GetTimestamp(), [.. results], [], told?.Chat ?? [], pot, AliveAt(round, before: null));
            if (first || unfinished || round.Status != AviatorRoundStatus.Open)
            {
                // First seen mid-way (the host just started, or the narrator stalled through a round): nothing of what happened is told, a
                // snapshot shows it.
                _stage = StageOf(round);
                var bets = await ReadBetsAsync(round, stop);
                Tell(told with { Bets = bets.All }, [], stale: true);
                return;
            }

            _stage = Stage.Started;
            Tell(told, [AviatorClassicFrames.StartBetting(round.Gn)]);
            told = _told!;
        }

        told = told with { Round = round, ReadAt = time.GetTimestamp(), Alive = AliveAt(round, told.Alive) };
        switch (round.Status)
        {
            case AviatorRoundStatus.Open:
                await TellBetsAsync(told, round, stop);
                break;

            case AviatorRoundStatus.Closed when round.IsFlying && !round.Down:
                if (_stage < Stage.TookOff)
                {
                    await TellTakeOffAsync(told, round, jackpotRead: true, stop);
                }
                else if (time.GetElapsedTime(_flightToldAt) >= FlightTold)
                {
                    await TellFlightAsync(told, round, stop);
                }
                else
                {
                    Publish(told);
                }

                break;

            case AviatorRoundStatus.Closed when !round.IsFlying:
                // Bets placed in the betting's last moments: told before the take-off.
                await TellBetsAsync(told, round, stop);
                break;

            case AviatorRoundStatus.Settled:
                if (_stage < Stage.Crashed)
                {
                    if (_stage < Stage.TookOff)
                    {
                        // Its flight was never seen here: the take-off first, without the pool, which its round has changed since.
                        await TellTakeOffAsync(told, round, jackpotRead: false, stop);
                        told = _told! with { Round = round, ReadAt = time.GetTimestamp() };
                    }

                    await TellCrashAsync(told, round, stop);
                    told = _told!;
                }

                if (_stage == Stage.Crashed && round.Clock >= round.SettledAt!.Value.AddMilliseconds(round.CrashToEndMs))
                {
                    await TellEndAsync(told, round, stop);
                }
                else
                {
                    Publish(told);
                }

                break;

            case AviatorRoundStatus.Voided:
                if (_stage < Stage.Refunded)
                {
                    await TellRefundAsync(told, round, stop);
                }
                else
                {
                    Publish(told);
                }

                break;

            default:
                // In the air past its crash, or frozen for a refund: what comes next is its settlement or its refund.
                Publish(told);
                break;
        }
    }

    /// <summary>100008 for the bets placed since the last one, at most every <see cref="BetsTold"/>.</summary>
    private async Task TellBetsAsync(Told told, AviatorRoundView round, CancellationToken stop)
    {
        if (_betsReadAt != 0 && time.GetElapsedTime(_betsReadAt) < BetsTold)
        {
            Publish(told);
            return;
        }

        var bets = await ReadBetsAsync(round, stop);
        Tell(told with { Bets = bets.All }, bets.Placed.Count == 0 ? [] : [UpdateBetting(bets)]);
    }

    /// <summary>100006: the bird is up, the client's rate runs from 0 ms. The pool its take-off made, when the jackpot runs and it is read.</summary>
    private async Task TellTakeOffAsync(Told told, AviatorRoundView round, bool jackpotRead, CancellationToken stop)
    {
        var pot = jackpotRead && jackpot.On ? await jackpot.PotAsync(stop) : null;
        var bets = await ReadBetsAsync(round, stop);
        _stage = Stage.TookOff;
        _flightToldAt = time.GetTimestamp();
        Tell(
            told with { Bets = bets.All, Pot = pot ?? told.Pot },
            [.. bets.Placed.Count == 0 ? [] : new[] { UpdateBetting(bets) }, AviatorClassicFrames.StartCashOut(pot)]);
    }

    /// <summary>100009: the rate of the clock just read, the round's wins, the cash-outs since the last one; an automatic one's 100003 to its own player.</summary>
    private async Task TellFlightAsync(Told told, AviatorRoundView round, CancellationToken stop)
    {
        var bets = await ReadBetsAsync(round, stop);
        _flightToldAt = time.GetTimestamp();
        var flownMs = (long)(round.Clock - round.FlyingAt!.Value).TotalMilliseconds;
        Tell(
            told with { Bets = bets.All },
            [
                .. bets.Placed.Count == 0 ? [] : new[] { UpdateBetting(bets) },
                AviatorClassicFrames.UpdateCashOut(options.Version.Curve.AtMs(flownMs), Won(bets.All), [.. bets.CashedOut.Select(CashLine)]),
            ],
            own: OwnCashOuts(bets.CashedOut));
    }

    /// <summary>
    /// 100007, only now that the round is settled: the cash-outs not told yet first (a 100009 at the moment before the crash), then the
    /// crash, its rate into the strip — the client adds it there (AC:493-500).
    /// </summary>
    private async Task TellCrashAsync(Told told, AviatorRoundView round, CancellationToken stop)
    {
        var bets = await ReadBetsAsync(round, stop);
        var crashRate = round.CrashRate!.Value;
        var results = told.Results.Add(crashRate);
        if (results.Length > ResultsShown)
        {
            results = results.RemoveAt(0);
        }

        _stage = Stage.Crashed;
        var won = Won(bets.All);
        Tell(
            told with { Bets = bets.All, Results = results },
            [
                .. bets.Placed.Count == 0 ? [] : new[] { UpdateBetting(bets) },
                .. bets.CashedOut.Count == 0
                    ? []
                    : new[] { AviatorClassicFrames.UpdateCashOut(options.Version.Curve.AtMs(Math.Max(0, (long)round.CrashMs!.Value - 1)), won, [.. bets.CashedOut.Select(CashLine)]) },
                AviatorClassicFrames.EndGame(crashRate, won),
            ],
            own: OwnCashOuts(bets.CashedOut));
    }

    /// <summary>
    /// 100016, the round's end (§8): the bets still open are shown lost. A round that popped, while the jackpot runs: <c>iJp</c> and the
    /// pool back at its seed to everyone, and to each holder of a share its own (<c>etW.bM</c>), kept through any snapshot — read after the
    /// settlement, which paid them. A pop or a pool that cannot be read is told without it: the money is paid.
    /// </summary>
    private async Task TellEndAsync(Told told, AviatorRoundView round, CancellationToken stop)
    {
        _stage = Stage.Ended;
        var crashRate = round.CrashRate!.Value;
        var won = Won(told.Bets);
        if (!jackpot.On || !round.Jackpot)
        {
            Tell(told, [AviatorClassicFrames.EndGameReal(crashRate, won)]);
            return;
        }

        var shares = await jackpot.PoppedAsync(round.Id, stop);
        var pot = await jackpot.PotAsync(stop);
        var owed = (shares ?? []).Where(share => share.Wallet).GroupBy(share => share.PlayerId).ToDictionary(group => group.Key, group => group.Sum(share => share.Won));
        Tell(
            told with { Pot = pot ?? told.Pot },
            [AviatorClassicFrames.EndGameReal(crashRate, won, popped: true, jackpot: pot)],
            own: owed.ToDictionary(
                holder => holder.Key,
                holder => new JsonArray[] { AviatorClassicFrames.EndGameReal(crashRate, won, popped: true, jackpot: pot, share: holder.Value) }),
            ownKept: true);
    }

    /// <summary>A round refunded: each of its bettors is told, kept through any snapshot, and every zone gets the game as it stands.</summary>
    private async Task TellRefundAsync(Told told, AviatorRoundView round, CancellationToken stop)
    {
        var bets = await ReadBetsAsync(round, stop);
        _stage = Stage.Refunded;
        var refunded = bets.All.Where(bet => bet.Status == AviatorBetStatus.Refunded).Select(bet => bet.PlayerId).ToHashSet();
        long version;
        lock (_gate)
        {
            _told = told with { Bets = bets.All };
            version = ++_version;
        }

        var notice = new Encoded([AviatorClassicFrames.Error(AviatorClassicMessages.Voided)]);
        foreach (var watcher in _watchers.Keys)
        {
            // The words after the snapshot, in one step: never before it (AviatorClassicWatcher.Stale).
            watcher.Stale(version, refunded.Contains(watcher.PlayerId) ? notice.For(watcher.Codec) : null);
        }
    }

    /// <summary>
    /// 100010 for the lines written since the last read (§5.5), paced as Tài Xỉu's (<see cref="LiveChat"/>): no more than four in a second,
    /// the writer told longest ago first; a line told joins the history a snapshot carries (<c>cH</c>). One that will not be told — too old,
    /// or over a bound — goes to its writer's zones alone: the client shows nothing of its own line until it comes back.
    /// </summary>
    private async Task ChatAsync(CancellationToken stop)
    {
        if (!_chatBegun)
        {
            // What the chat holds was written before this narrator could tell it: the history, told to nobody.
            var newest = await database.BackgroundAsync(token => chat.ReadNewestAsync(TaiXiuNarrator.ChatLength, token), stop);
            _liveChat.Begin(newest);
            _chatBegun = true;
            if (newest.Lines.Count > 0)
            {
                Tell(_told! with { Chat = newest.Lines }, []);
            }

            return;
        }

        var reading = _liveChat.Reading;
        var read = await database.BackgroundAsync(token => chat.ReadUnseenAsync(reading.After, reading.Seen, LiveChat.ReadBound, reading.Newest, token), stop);
        var told = _told!;
        var turn = _liveChat.Next(told.Chat, read);
        if (turn.Live.Length == 0 && turn.Held.Length == 0)
        {
            _liveChat.Told(turn);
            return;
        }

        JsonArray[] live = [.. turn.Live.Select(ChatFrame)];
        var own = turn.Held.Length == 0
            ? null
            : turn.Held.GroupBy(line => line.PlayerId).ToDictionary(writer => writer.Key, writer => (JsonArray[])[.. writer.Select(ChatFrame)]);

        // It counts BEFORE it is shown: from here the lines are told, whatever becomes of an offer.
        _liveChat.Told(turn);
        Tell(told with { Chat = turn.History }, live, own);
    }

    /// <summary>
    /// The round's bets as they stand, the virtual table's among them (<see cref="AviatorClassicVirtualTable"/>), and what changed since the
    /// last read: the bets new to this narrator, the cash-outs new to it.
    /// </summary>
    private async Task<Bets> ReadBetsAsync(AviatorRoundView round, CancellationToken stop)
    {
        _betsReadAt = time.GetTimestamp();
        AviatorBetRow[] all = [.. await database.BackgroundAsync(token => store.ReadRoundBetsAsync(round.Id, token), stop), .. table.BetsOf(round)];
        var placed = new List<AviatorBetRow>();
        var cashedOut = new List<AviatorBetRow>();
        foreach (var bet in all)
        {
            var seen = _known.TryGetValue(bet.Id, out var known);
            if (!seen)
            {
                placed.Add(bet);
            }

            if (bet.Status == AviatorBetStatus.CashedOut && (!seen || known!.Status != AviatorBetStatus.CashedOut))
            {
                cashedOut.Add(bet);
            }

            _known[bet.Id] = bet;
        }

        return new Bets(all, placed, cashedOut);
    }

    /// <summary>100003 for each automatic cash-out to its own player: no request of its own answered it (§5.3). A hand's is its request's answer.</summary>
    private static Dictionary<long, JsonArray[]>? OwnCashOuts(IReadOnlyList<AviatorBetRow> cashedOut)
    {
        var automatic = cashedOut.Where(bet => bet.Auto).ToList();
        return automatic.Count == 0
            ? null
            : automatic.GroupBy(bet => bet.PlayerId).ToDictionary(player => player.Key, player => (JsonArray[])[.. player.Select(bet => AviatorClassicFrames.CashedOut(CashLine(bet)))]);
    }

    /// <summary>
    /// What a snapshot shows becomes <paramref name="next"/> and the version moves, together; then every zone is offered
    /// <paramref name="frames"/> — a zone whose player is in <paramref name="own"/> its own frames after them, kept through a snapshot when
    /// <paramref name="ownKept"/> — or, <paramref name="stale"/>, a snapshot. The frames are encoded before anything is shown.
    /// </summary>
    private void Tell(Told next, JsonArray[] frames, Dictionary<long, JsonArray[]>? own = null, bool ownKept = false, bool stale = false)
    {
        var shared = frames.Length == 0 ? null : new Encoded(frames);
        var theirs = own?.ToDictionary(player => player.Key, player => new Encoded(player.Value));
        long version;
        lock (_gate)
        {
            _told = next;
            version = ++_version;
        }

        foreach (var watcher in _watchers.Keys)
        {
            if (stale)
            {
                watcher.Stale(version);
                continue;
            }

            var mine = theirs?.GetValueOrDefault(watcher.PlayerId);
            if (mine is not null && ownKept)
            {
                // In place of the shared frames: a share's 100016 is the round's end for its holder.
                watcher.Offer(version, mine.For(watcher.Codec), kept: true);
                continue;
            }

            if (shared is not null)
            {
                watcher.Offer(version, shared.For(watcher.Codec));
            }

            if (mine is not null)
            {
                watcher.Offer(version, mine.For(watcher.Codec));
            }
        }
    }

    /// <summary>What a snapshot shows moves on — the round's clock — with nothing to tell.</summary>
    private void Publish(Told next)
    {
        lock (_gate)
        {
            _told = next;
        }
    }

    private static Stage StageOf(AviatorRoundView round) => round switch
    {
        { Status: AviatorRoundStatus.Settled } => Stage.Ended,
        { Status: AviatorRoundStatus.Voided } => Stage.Refunded,
        { Status: AviatorRoundStatus.Voiding } => Stage.TookOff,
        { Status: AviatorRoundStatus.Closed, FlyingAt: not null } => Stage.TookOff,
        _ => Stage.Started,
    };

    private static JsonArray UpdateBetting(Bets bets) =>
        AviatorClassicFrames.UpdateBetting([.. bets.Placed.Select(BetLine)], bets.All.Where(bet => bet.Status != AviatorBetStatus.Refunded).Sum(bet => bet.Stake));

    private static JsonArray ChatFrame(ChatLineRecord line) => AviatorClassicFrames.Chat(new AviatorClassicChatLine(line.DisplayName, line.Body));

    private static AviatorClassicBetLine BetLine(AviatorBetRow bet) => new(AviatorClassicFrames.Uid(bet.PlayerId), bet.Panel, bet.DisplayName, bet.Stake);

    private static AviatorClassicCashLine CashLine(AviatorBetRow bet) =>
        new(AviatorClassicFrames.Uid(bet.PlayerId), bet.Panel, bet.DisplayName, bet.Stake, bet.CashRate!.Value, bet.Won!.Value);

    /// <summary>What the round's cash-outs brought back, stakes in (<c>tWA</c>, §5.4).</summary>
    private static long Won(IEnumerable<AviatorBetRow> bets) => bets.Where(bet => bet.Status == AviatorBetStatus.CashedOut).Sum(bet => bet.Won ?? 0);

    private void Report(LogThrottle throttle, Exception exception, bool chat)
    {
        if (throttle.TryWrite(out var heldBack))
        {
            if (DatabaseWork.IsTransient(exception))
            {
                Log.NarrationUnavailable(logger, chat ? "chat" : "round", DatabaseWork.Describe(exception), heldBack);
            }
            else
            {
                Log.NarrationFailed(logger, exception, chat ? "chat" : "round", heldBack);
            }
        }
    }

    private async Task RetryLaterAsync(AviatorClassicWatcher watcher)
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

    /// <summary>What of the round being narrated has been told.</summary>
    private enum Stage
    {
        None,
        Started,
        TookOff,
        Crashed,
        Ended,
        Refunded,
    }

    /// <summary>A read of the round's bets: all of them, and the ones new to the narrator.</summary>
    private sealed record Bets(IReadOnlyList<AviatorBetRow> All, IReadOnlyList<AviatorBetRow> Placed, IReadOnlyList<AviatorBetRow> CashedOut);

    /// <summary>What a snapshot shows.</summary>
    /// <param name="Round">The round as last read, with the database's clock at <paramref name="ReadAt"/>.</param>
    /// <param name="ReadAt">This host's monotonic clock when it was read.</param>
    /// <param name="Results">The strip, oldest first: in the round's crash, its own rate last.</param>
    /// <param name="Bets">The round's bets as last told.</param>
    /// <param name="Chat">The chat's lines as last told, oldest first.</param>
    /// <param name="Pot">The pool as last told; null before it was read.</param>
    /// <param name="Alive">The database's clock of the last look at this round that saw the bird in the air and not past its crash time; null before.</param>
    private sealed record Told(
        AviatorRoundView Round,
        long ReadAt,
        ImmutableArray<int> Results,
        IReadOnlyList<AviatorBetRow> Bets,
        IReadOnlyList<ChatLineRecord> Chat,
        long? Pot,
        DateTimeOffset? Alive);

    /// <summary>The clock of <paramref name="round"/>'s look when it saw the bird in the air and not <see cref="AviatorRoundView.Down"/>; else <paramref name="before"/>.</summary>
    private static DateTimeOffset? AliveAt(AviatorRoundView round, DateTimeOffset? before) => round.IsFlying && !round.Down ? round.Clock : before;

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
        [LoggerMessage(Level = LogLevel.Warning, Message = "Aviator Classic's narration of its {What} could not read the database: {Reason}; {HeldBack} more such failures since the last line")]
        public static partial void NarrationUnavailable(ILogger logger, string what, string reason, long heldBack);

        [LoggerMessage(Level = LogLevel.Error, Message = "Aviator Classic's narration of its {What} failed; {HeldBack} more such failures since the last line")]
        public static partial void NarrationFailed(ILogger logger, Exception exception, string what, long heldBack);

        [LoggerMessage(Level = LogLevel.Warning, Message = "An Aviator Classic snapshot could not be read: {Reason}; {HeldBack} more such failures since the last line")]
        public static partial void SnapshotUnavailable(ILogger logger, string reason, long heldBack);

        [LoggerMessage(Level = LogLevel.Error, Message = "An Aviator Classic snapshot could not be read; {HeldBack} more such failures since the last line")]
        public static partial void SnapshotFailed(ILogger logger, Exception exception, long heldBack);
    }
}
