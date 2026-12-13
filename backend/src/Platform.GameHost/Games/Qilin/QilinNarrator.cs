using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Net.WebSockets;
using System.Text.Json.Nodes;
using Games.Qilin;
using Platform.Core.Ledger;
using Platform.GameHost.Games.Bots;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.Qilin;
using Platform.Infrastructure.Hosting;
using Platform.Protocol.Jackpot;
using Platform.Protocol.Qilin;
using static Platform.GameHost.Realtime.SocketConnection;
using WireGateTotal = Platform.Protocol.Qilin.QilinGateTotal;

namespace Platform.GameHost.Games.Qilin;

/// <summary>
/// Tells the zones watching Kỳ Lân what happens to its rounds, on EVERY host (docs/HOP-DONG-DUAL.md L4, docs/THIET-KE-QILIN.md §9): it
/// follows the round as this host reads it from the database, never another host, and offers each moment to the watchers of this
/// host's sockets (<see cref="QilinWatcher"/>) — the opening (904), the gates' totals (901), the end of betting with the throw (907), the
/// payout (908), a refund, the room's count (1105) — and answers a zone's 1950 with the table (202).
/// </summary>
/// <remarks>
/// 🔴 Nothing it tells can carry a result before its time. A round holds no throw until its close is committed (V290), so 907 — the
/// first frame that names the dice, the stop and the gems — is told only from a read that finds the round closed; a table of a round
/// taking bets shows the qilin where the round STARTS and the dice and gems of the last settled round (the client hides the dice and
/// spins the minislot while it bets). The virtual table (<see cref="QilinVirtualTable"/>) is told how long the round has been open, never its throw:
/// its guests' bets come into the gates' totals, the room's count and its list before the close, and they are paid only after the payout told the stop.
/// </remarks>
internal sealed partial class QilinNarrator(
    [FromKeyedServices(QilinGame.GameId)] IQilinRoundStore store,
    [FromKeyedServices(QilinGame.GameId)] QilinHistoryStore history,
    IGameSwitches switches,
    DatabaseWork database,
    BalanceReader balances,
    RetryJitter jitter,
    TimeProvider time,
    QilinMetrics metrics,
    QilinJackpot jackpot,
    QilinCrowd crowd,
    QilinVirtualTable guests,
    QilinBotChatter chatter,
    ILogger<QilinNarrator> logger,
    BotChatTails tails,
    IBotKnobs knobs) : BackgroundService, IAsyncDisposable
{
    /// <summary>How often the round is read: the client counts the betting down itself; the narrator tells moments.</summary>
    public static readonly TimeSpan Look = TimeSpan.FromMilliseconds(250);

    /// <summary>How often it is read within a second of a close or a settlement: the throw and the payout go out promptly.</summary>
    public static readonly TimeSpan NearLook = TimeSpan.FromMilliseconds(100);

    /// <summary>How often the gates' totals are read while the round takes bets (docs/THIET-KE-QILIN.md §9: about 400 ms).</summary>
    public static readonly TimeSpan BetsTold = TimeSpan.FromMilliseconds(400);

    /// <summary>How often the room's count may be told again when it changes.</summary>
    public static readonly TimeSpan RoomTold = TimeSpan.FromSeconds(5);

    /// <summary>The settled rounds of the soi cầu: the analysis popup draws 52 (thongkePopup.prefab).</summary>
    public const int MostResults = 52;

    /// <summary>The chat lines kept for 1969: the client keeps the last 30 (scene <c>chat_item_num</c>).</summary>
    public const int ChatKept = 30;

    private static readonly TimeSpan RetryPause = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan LogWindow = TimeSpan.FromSeconds(10);

    private static readonly QilinTableMoney NoMoney = new([], 0);

    private readonly ConcurrentDictionary<QilinWatcher, byte> _watchers = new();
    private readonly CancellationTokenSource _stop = new();
    private readonly LogThrottle _failures = new(time, LogWindow);
    private readonly LogThrottle _tableFailures = new(time, LogWindow);

    // The room's last lines, kept for the chat history and across a deploy: as many as a joiner may ever be given.
    private readonly KeptChat<QilinChatLine> _chat = new(tails, time, QilinGame.GameId, "", Math.Max(ChatKept, BotChatTails.Keep), ChatBody, ReadChatBody);

    // What tables read: swapped whole.
    private Told? _told;
    private long _version;
    private int _disposed;
    private Task? _loop;
    private Task? _supervised;

    // The narration loop's own.
    private long _roundId;
    private Stage _stage;
    private long _betsReadAt;
    private QilinTableMoney? _moneyTold;
    private long _roomToldAt;
    private long _roomTold = -1;
    private long _rosterReadAt;

    // The jackpot's meter as last told (207 or 206), −1 before the first: taken only from a read of a round taking bets or ended — a read
    // while a popping round walks would show the pool back at its seed before the round's payout says why.
    private long _toldPot = -1;

    /// <summary>
    /// The lines this host told the table, oldest first: the last <see cref="ChatKept"/>, or as many as the bot settings give a joiner
    /// (docs/THIET-KE-QUAN-LY-BOT.md §7.2).
    /// </summary>
    public IReadOnlyList<QilinChatLine> ChatLines => _chat.Last(knobs.Now(QilinGame.GameId)?.HistoryLines ?? ChatKept);

    /// <summary>How many different players are in the room on this host.</summary>
    public long InRoom => _watchers.Keys.Select(watcher => watcher.PlayerId).Distinct().LongCount() + guests.InRoom;

    /// <summary>A page of who is in the room on this host (1106): its players, each with its gold read now.</summary>
    public async Task<IReadOnlyList<QilinPlayer>> RoomPageAsync(int skip, int limit, CancellationToken cancellationToken)
    {
        var players = _watchers.Keys
            .Select(watcher => (watcher.PlayerId, watcher.DisplayName))
            .Distinct()
            .OrderBy(player => player.PlayerId)
            .ToList();
        var page = players.Skip(skip).Take(limit).ToList();
        var golds = await Task.WhenAll(page.Select(player => balances.AskAsync(player.PlayerId, cancellationToken)));
        List<QilinPlayer> lines =
        [
            .. page.Select((player, index) => new QilinPlayer(player.PlayerId, player.DisplayName, golds[index].Gold, Avatars.UrlFor(player.PlayerId), [])),
        ];

        // Then the virtual table's guests, the richest first, with the money they have at the table.
        if (lines.Count < limit)
        {
            lines.AddRange(guests.Guests
                .Skip(Math.Max(0, skip - players.Count))
                .Take(limit - lines.Count)
                .Select(guest => new QilinPlayer(guest.PlayerId, guest.DisplayName, guest.Money, Avatars.UrlFor(guest.PlayerId), [])));
        }

        return lines;
    }

    /// <summary>Work loop of the zone's socket, its 1950: a watcher for the zone from now on, in place of the one it had.</summary>
    public QilinWatcher Watch(long playerId, string displayName, IZoneWatches zone)
    {
        ArgumentNullException.ThrowIfNull(zone);
        var watcher = new QilinWatcher(this, zone, playerId, displayName);
        _watchers[watcher] = 0;
        zone.Watch(watcher);
        return watcher;
    }

    /// <summary>A watcher disposed: the zone left, logged out, or watches through another.</summary>
    public void Leave(QilinWatcher watcher) => _watchers.TryRemove(watcher, out _);

    /// <summary>
    /// The table as it stands, for one zone (202): the round as last read, its money, the reader's own stakes and gold read now. Null
    /// before the first read of the game: the first telling brings the zone its turn.
    /// </summary>
    public async Task<Outgoing[]?> TableAsync(QilinWatcher watcher, WebSocketMessageType codec, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(watcher);
        var version = Volatile.Read(ref _version);
        if (Volatile.Read(ref _told) is not { } told)
        {
            return null;
        }

        var round = told.Round;
        var clock = told.Clock + time.GetElapsedTime(told.ReadAt);
        var counted = round.Status is QilinRoundStatus.Open or QilinRoundStatus.Closed or QilinRoundStatus.Settled;
        var money = counted ? Merged(await database.BoundedAsync(token => store.ReadTableMoneyAsync(round.Id, token), cancellationToken), guests.MoneyOf(round.Id)) : NoMoney;
        IReadOnlyDictionary<int, long> own = counted
            ? await database.BoundedAsync(token => store.ReadPlayerStakesAsync(round.Id, watcher.PlayerId, token), cancellationToken)
            : new Dictionary<int, long>();
        var gold = (await balances.AskAsync(watcher.PlayerId, cancellationToken)).Gold;
        var me = new QilinPlayer(watcher.PlayerId, watcher.DisplayName, gold, Avatars.UrlFor(watcher.PlayerId), OwnOf(own));
        var table = TableOf(told, clock, money, me);
        watcher.Shown(version);
        return Encode(codec, [QilinFrames.GameDetail(table)]);
    }

    /// <summary>
    /// 202 as the round stands at <paramref name="clock"/> (docs/HOP-DONG-QILIN.md §5.1, §6). 🔴 A round taking bets shows the qilin
    /// on its START and the last settled round's dice and gems; a round that threw shows its own, and its result last in the soi cầu.
    /// </summary>
    internal static QilinTable TableOf(Told told, DateTimeOffset clock, QilinTableMoney money, QilinPlayer me)
    {
        var round = told.Round;
        var results = told.Results;
        var lastShown = told.Results.IsEmpty ? (QilinRoundShown?)null : ShownOf(told.Results[^1]);
        switch (round)
        {
            case { Status: QilinRoundStatus.Open }:
                var left = round.Times.Closes > clock ? (long)(round.Times.Closes - clock).TotalMilliseconds : 0;
                return new QilinTable(
                    QilinTablePhase.Betting, left, round.Gn, round.StartPosition, lastShown, ResultsOf(results), GatesOf(money), [me], told.Pot, false);

            case { Status: QilinRoundStatus.Closed or QilinRoundStatus.Settled, Throw: { } thrown }:
                var record = new QilinResultRecord(round.Gn, thrown.Walk, thrown.Gems);
                if (results.IsEmpty || results[^1].Gn != round.Gn)
                {
                    results = Kept(results.Add(record));
                }

                return new QilinTable(
                    round.Status == QilinRoundStatus.Closed ? QilinTablePhase.Revealing : QilinTablePhase.Paying,
                    0,
                    round.Gn,
                    thrown.Walk.End,
                    ShownOf(record),
                    ResultsOf(results),
                    GatesOf(money),
                    [me],
                    told.Pot,
                    thrown.Walk.Dice.IsTriple);

            default:
                // Frozen or refunded: it never threw, the qilin stands where it started, the last settled round on the table.
                return new QilinTable(
                    QilinTablePhase.Paying, 0, round.Gn, round.StartPosition, lastShown, ResultsOf(results), GatesOf(money), [me], told.Pot, false);
        }
    }

    /// <summary>A chat line of the room, told to every zone watching here, its writer's too: the client shows a line only when it comes back.</summary>
    public void TellChat(long writerId, string displayName, string line)
    {
        var said = new QilinChatLine(displayName, line);
        _chat.Say(said);

        OfferAll([QilinFrames.Chat(writerId, displayName, line)]);
    }

    /// <summary>A request of this zone whose money outcome is not known: its next turn is a table, its own stakes read anew.</summary>
    public void Refresh(IZoneWatches? zone)
    {
        if (zone?.Watching(QilinWire.Plugin) is QilinWatcher watcher)
        {
            watcher.Stale(Interlocked.Increment(ref _version));
        }
    }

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
    public void RetryTable(QilinWatcher watcher)
    {
        if (watcher.TryBeginRetry())
        {
            _ = RetryLaterAsync(watcher);
        }
    }

    public override Task StartAsync(CancellationToken cancellationToken)
    {
        if (crowd.Nameless)
        {
            Log.Nameless(logger, QilinGame.GameId);
        }

        var stop = _stop.Token;
        _loop = NarrateAsync(stop);
        _supervised = BackgroundLoops.SuperviseAsync("Qilin's narrator", stop, _loop);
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

    private async Task NarrateAsync(CancellationToken stop)
    {
        try
        {
            // The room's lines kept across a deploy, back in their places before the guests say their first.
            await _chat.ReadBackAsync(stop);
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
            return;
        }

        while (!stop.IsCancellationRequested)
        {
            var wait = Look;
            try
            {
                var seen = await database.BackgroundAsync(store.ReadLatestRoundSeenAsync, stop);
                if (seen.Round is { } round)
                {
                    wait = IsNearAMoment(round, seen.Clock) ? NearLook : Look;
                    await StepAsync(round, seen.Clock, MeterOf(round, seen.Pot), stop);
                }
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                // Told nothing more this tick: the next one tries again from where this one stood. A database that is away is a
                // Warning, not an Error: it comes back by itself (docs/THIET-KE-QILIN.md §9).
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

    /// <summary>
    /// The jackpot's meter of a snapshot, when it can be told: the jackpot running, and the snapshot's round taking bets or ended — a close
    /// adds its round to the pool, and a pop puts it back at the seed while the qilin still walks. Null otherwise: the last told stands.
    /// </summary>
    private long? MeterOf(QilinRoundRecord round, long? pot) =>
        jackpot.On && pot is { } meter && round.Status is QilinRoundStatus.Open or QilinRoundStatus.Settled or QilinRoundStatus.Voided ? meter : null;

    /// <summary>One look at the round: what happened since the last is told, in order.</summary>
    private async Task StepAsync(QilinRoundRecord round, DateTimeOffset clock, long? meter, CancellationToken stop)
    {
        var told = Volatile.Read(ref _told);
        if (round.Id != _roundId)
        {
            var first = _roundId == 0;
            if (!first && _stage is not (Stage.Finished or Stage.Refunded))
            {
                // The last round's end was not seen — a refund opens the next round at once —: it is told now, before the new one.
                await EndThePreviousAsync(meter, stop);
            }

            var unfinished = !first && _stage is not (Stage.Finished or Stage.Refunded);
            var results = await database.BackgroundAsync(token => history.ReadLastResultsAsync(MostResults, token), stop);
            _roundId = round.Id;
            _betsReadAt = 0;
            _moneyTold = null;
            Publish(new Told(round, clock, time.GetTimestamp(), [.. results.Reverse()], meter ?? told?.Pot));
            await BeginGuestsAsync(round, stop);
            if (first || unfinished)
            {
                // First seen mid-way (the host just started), or a round not told to its end: nothing of what happened is told, a table
                // shows it — the guests' bets so far too, caught up without a word.
                AdvanceGuests(round, clock, tell: false);
                _stage = StageOf(round);
                StaleAll();
                return;
            }

            _stage = Stage.None;
        }
        else
        {
            Publish(told! with { Round = round, Clock = clock, ReadAt = time.GetTimestamp(), Pot = meter ?? told.Pot });
        }

        TellRoomCount();
        switch (round.Status)
        {
            case QilinRoundStatus.Open:
                if (_stage < Stage.Started)
                {
                    _stage = Stage.Started;
                    if (round.Times.Closes > clock)
                    {
                        OfferAll([QilinFrames.StartGame(round.Gn)]);
                    }
                    else
                    {
                        // Seen only once its betting was over (a narrator that stalled): a table names the round, nothing counts down.
                        StaleAll();
                    }
                }

                if (meter is { } pot && pot != _toldPot)
                {
                    // The pool as this round starts: the last round's stake added at its close, or the seed after a pop.
                    _toldPot = pot;
                    OfferAll([QilinFrames.JackpotMeter(pot)]);
                }

                AdvanceGuests(round, clock, tell: true);
                if (_betsReadAt == 0 || time.GetElapsedTime(_betsReadAt) >= BetsTold)
                {
                    await TellBetsAsync(round, stop);
                }

                break;

            case QilinRoundStatus.Closed:
                if (_stage < Stage.Revealed)
                {
                    // The last totals first — the guests' all put down before the close —, then the throw, read from a round whose close is
                    // committed.
                    AdvanceGuests(round, clock, tell: true);
                    await TellBetsAsync(round, stop);
                    _stage = Stage.Revealed;
                    var thrown = round.Throw ?? throw new InvalidOperationException($"Qilin round {round.Id} is closed without its throw.");
                    OfferAll([QilinFrames.EndGame(ShownOf(new QilinResultRecord(round.Gn, thrown.Walk, thrown.Gems)))]);
                }

                break;

            case QilinRoundStatus.Settled:
                if (_stage < Stage.Finished)
                {
                    await TellFinishAsync(round, meter, stop);
                }

                break;

            case QilinRoundStatus.Voided:
                if (_stage < Stage.Refunded)
                {
                    await TellRefundAsync(round, stop);
                }

                break;

            // Voiding: frozen, the refund comes; nothing to tell yet.
        }

        TellGuestChat(round);
    }

    /// <summary>
    /// The virtual table's guests for a round that opens: the crowd's names read again when due (a read that fails leaves the last ones), then who of
    /// them is at the table. Nothing while the table is off.
    /// </summary>
    private async Task BeginGuestsAsync(QilinRoundRecord round, CancellationToken stop)
    {
        if (!guests.Enabled)
        {
            return;
        }

        if (!crowd.KnowsAny || _rosterReadAt == 0 || time.GetElapsedTime(_rosterReadAt) >= QilinCrowd.RosterEvery)
        {
            try
            {
                crowd.Know(await database.BackgroundAsync(history.ReadCrowdIdentitiesAsync, stop));
                _rosterReadAt = time.GetTimestamp();
            }
            catch (Exception ex) when (!stop.IsCancellationRequested)
            {
                Log.RosterUnread(logger, DatabaseWork.Describe(ex));
            }
        }

        guests.Begin(round.Id, round.Gn, round.Times.Closes - round.Times.Opens, crowd.GuestsAt(round.Times.Opens));
    }

    /// <summary>The guests' bets come due by the database's clock, never past the close; a few call their gate (<paramref name="tell"/>).</summary>
    private void AdvanceGuests(QilinRoundRecord round, DateTimeOffset clock, bool tell)
    {
        if (!guests.Enabled || round.Status is not (QilinRoundStatus.Open or QilinRoundStatus.Closed))
        {
            return;
        }

        var open = (clock < round.Times.Closes ? clock : round.Times.Closes) - round.Times.Opens;
        var placed = guests.Advance(round.Id, (long)Math.Max(0, open.TotalMilliseconds));
        if (tell && placed.Count > 0)
        {
            chatter.Placed(round.Gn, placed);
        }
    }

    /// <summary>What the guests say now, told to every zone as a player's line is.</summary>
    private void TellGuestChat(QilinRoundRecord round)
    {
        if (!chatter.Enabled)
        {
            return;
        }

        foreach (var line in chatter.Tick(round.Gn, guests.Guests, !_watchers.IsEmpty))
        {
            TellChat(line.PlayerId, line.DisplayName, line.Text);
        }
    }

    /// <summary>The players' money and the guests' together: on each gate the stakes and the bettors added, and the bettors of the round.</summary>
    internal static QilinTableMoney Merged(QilinTableMoney players, QilinTableMoney guests)
    {
        if (guests.Gates.Count == 0)
        {
            return players;
        }

        return new QilinTableMoney(
            [
                .. players.Gates.Concat(guests.Gates)
                    .GroupBy(gate => gate.Gate)
                    .OrderBy(gate => gate.Key)
                    .Select(gate => new Platform.Infrastructure.Games.Qilin.QilinGateTotal(gate.Key, gate.Sum(total => total.Stake), gate.Sum(total => total.Players))),
            ],
            players.Bettors + guests.Bettors);
    }

    /// <summary>The round narrated so far, read again: its result or its refund, if it came to one, told as if seen.</summary>
    /// <param name="meter">The jackpot's meter of the snapshot that found the next round: the pool this round left.</param>
    private async Task EndThePreviousAsync(long? meter, CancellationToken stop)
    {
        var previous = await database.BackgroundAsync(token => store.ReadRoundAsync(_roundId, token), stop);
        switch (previous)
        {
            case { Status: QilinRoundStatus.Settled }:
                await TellFinishAsync(previous, meter, stop);
                break;
            case { Status: QilinRoundStatus.Voided }:
                await TellRefundAsync(previous, stop);
                break;
        }
    }

    /// <summary>
    /// The gates' totals (901), told when they changed: all seven, with how many bet each. No <c>ps</c>: the client flies the rise of
    /// each total as chips, and the reader's own bets are already in the totals it keeps (its 900 set them, <c>teb</c>).
    /// </summary>
    private async Task TellBetsAsync(QilinRoundRecord round, CancellationToken stop)
    {
        _betsReadAt = time.GetTimestamp();
        var money = Merged(await database.BackgroundAsync(token => store.ReadTableMoneyAsync(round.Id, token), stop), guests.MoneyOf(round.Id));
        if (_moneyTold is { } told && told.Bettors == money.Bettors && told.Gates.SequenceEqual(money.Gates))
        {
            return;
        }

        _moneyTold = money;
        OfferAll([QilinFrames.OthersBet(GatesOf(money), [])]);
    }

    /// <summary>
    /// The payout (908), once the round is settled — the money moved, the qilin standing. Each player that bet gets its own line with its
    /// balance read NOW, after the settlement (the client takes its gold from it); everyone else the payout without a line. A round that
    /// popped the jackpot first tells the pop (206: the pool it left, the real players it was shared to) — before the payout, which the
    /// client marks the soi cầu from (docs/HOP-DONG-QILIN.md §8) —, and each real player's line adds its share to <c>wm</c>: its gold
    /// has it already (paid before the settlement).
    /// </summary>
    /// <param name="meter">The pool after the round, from a snapshot that may tell it; null: the last told stands.</param>
    private async Task TellFinishAsync(QilinRoundRecord round, long? meter, CancellationToken stop)
    {
        var thrown = round.Throw ?? throw new InvalidOperationException($"Qilin round {round.Id} is settled without its throw.");
        var shares = thrown.PopsJackpot && jackpot.On ? await jackpot.WalletSharesAsync(round.Id, stop) : null;
        var positions = (await database.BackgroundAsync(token => store.ReadPositionsAsync(round.Id, token), stop))
            .ToDictionary(position => position.PlayerId);
        var golds = await GoldsAsync(round, positions.Keys, stop);
        _stage = Stage.Finished;

        var told = Volatile.Read(ref _told)!;
        var record = new QilinResultRecord(round.Gn, thrown.Walk, thrown.Gems);
        var results = told.Results.IsEmpty || told.Results[^1].Gn != round.Gn ? Kept(told.Results.Add(record)) : told.Results;
        Publish(told with { Results = results });

        var shown = ShownOf(record);
        IReadOnlyList<int> winning = [.. thrown.Walk.Winning.Select(gate => (int)gate)];
        IReadOnlyList<IReadOnlyList<long>> nobody = [[], []];
        if (thrown.PopsJackpot && jackpot.On)
        {
            var pool = meter ?? (_toldPot >= 0 ? _toldPot : 0);
            _toldPot = pool;
            OfferAll([QilinFrames.JackpotPopped(pool, [.. (shares ?? new Dictionary<long, long>()).Select(share => new JackpotWinnerShown(share.Key, share.Value))])]);
        }

        var version = Interlocked.Increment(ref _version);
        var plain = new Encoded([QilinFrames.Payout(shown, winning, nobody, [])]);
        foreach (var watcher in _watchers.Keys)
        {
            if (positions.TryGetValue(watcher.PlayerId, out var position) && golds.TryGetValue(watcher.PlayerId, out var balance))
            {
                var won = shares?.GetValueOrDefault(watcher.PlayerId) ?? 0;
                var line = new QilinPayee(watcher.PlayerId, watcher.DisplayName, balance.Gold, (position.Returned ?? 0) + won);
                watcher.Offer(version, Encode(watcher.Codec, [QilinFrames.Payout(shown, winning, nobody, [line])]), kept: true);
            }
            else
            {
                watcher.Offer(version, plain.For(watcher.Codec));
            }
        }

        // 🔴 The guests learn the stop only now, the payout told: those on a gate it won are paid at its odds, and a few say how they did.
        if (guests.Enabled)
        {
            chatter.Finished(guests.Finish(round.Id, thrown.Walk), thrown.Walk.Winning);
        }

        await TellMaintenanceAsync(stop);
    }

    /// <summary>A round refunded: each of its bettors watching here is told so with its balance, kept through any table; every zone gets the table.</summary>
    private async Task TellRefundAsync(QilinRoundRecord round, CancellationToken stop)
    {
        var bettors = (await database.BackgroundAsync(token => store.ReadPositionsAsync(round.Id, token), stop)).Select(position => position.PlayerId).ToList();
        var golds = await GoldsAsync(round, bettors, stop);
        _stage = Stage.Refunded;
        var version = Interlocked.Increment(ref _version);
        foreach (var watcher in _watchers.Keys)
        {
            // The balance and the words after the table, in one step: never before it (QilinWatcher.Stale).
            watcher.Stale(
                version,
                golds.TryGetValue(watcher.PlayerId, out var balance)
                    ? Encode(watcher.Codec, [QilinFrames.RefreshMoney(balance.Gold, balance.Safe), QilinFrames.Error(QilinMessages.Voided)])
                    : null);
        }

        guests.Refund(round.Id);
        await TellMaintenanceAsync(stop);
    }

    /// <summary>
    /// The balances of the round's players watching here, read after its money moved. A read that fails leaves them their result
    /// without a balance: their wallet is right, the label catches up at their next bet.
    /// </summary>
    private async Task<Dictionary<long, PlayerBalances>> GoldsAsync(QilinRoundRecord round, IEnumerable<long> players, CancellationToken stop)
    {
        var bettors = players.ToHashSet();
        var watching = _watchers.Keys.Select(watcher => watcher.PlayerId).Where(bettors.Contains).Distinct().ToList();
        if (watching.Count == 0)
        {
            return [];
        }

        try
        {
            return (await database.BackgroundBalancesAsync(watching, stop)).ToDictionary(balance => balance.PlayerId);
        }
        catch (Exception ex) when (!stop.IsCancellationRequested)
        {
            Log.BalancesUnread(logger, round.Gn, DatabaseWork.Describe(ex));
            return [];
        }
    }

    /// <summary>The game closed by its switch while a round ran: once that round has ended, every zone is told (369: the client leaves 3 s later).</summary>
    private async Task TellMaintenanceAsync(CancellationToken stop)
    {
        try
        {
            if (await database.BackgroundAsync(token => switches.ReadAsync(QilinGame.GameId, token), stop) is not { Open: true })
            {
                OfferAll([QilinFrames.Maintenance()]);
            }
        }
        catch (Exception ex) when (!stop.IsCancellationRequested)
        {
            Log.SwitchUnread(logger, DatabaseWork.Describe(ex));
        }
    }

    /// <summary>
    /// The room's count (1105): the client shows the players it lists other than itself — none, it lists only itself — plus this
    /// number, so it is everyone here but one.
    /// </summary>
    private void TellRoomCount()
    {
        var others = Math.Max(0, InRoom - 1);
        if (others != _roomTold && (_roomToldAt == 0 || time.GetElapsedTime(_roomToldAt) >= RoomTold))
        {
            _roomTold = others;
            _roomToldAt = time.GetTimestamp();
            OfferAll([QilinFrames.HiddenCount(others)]);
        }
    }

    private static ImmutableArray<QilinResultRecord> Kept(ImmutableArray<QilinResultRecord> results) =>
        results.Length > MostResults ? results.RemoveRange(0, results.Length - MostResults) : results;

    private static QilinRoundShown ShownOf(QilinResultRecord record) =>
        new(record.Walk.Dice.D1, record.Walk.Dice.D2, record.Walk.Dice.D3, record.Walk.End,
            (int)record.Gems.First, (int)record.Gems.Second, (int)record.Gems.Third);

    private static IReadOnlyList<QilinResultShown> ResultsOf(ImmutableArray<QilinResultRecord> results) =>
        [.. results.Select(result => new QilinResultShown((int)result.Colour, (int)result.Parity, result.Popped))];

    private static bool IsNearAMoment(QilinRoundRecord round, DateTimeOffset clock) => round.Status switch
    {
        QilinRoundStatus.Open => round.Times.Closes - clock < TimeSpan.FromSeconds(1),
        QilinRoundStatus.Closed => round.Times.Settles - clock < TimeSpan.FromSeconds(1),
        _ => false,
    };

    /// <summary>All seven gates, the real money and how many bet each; 0 where nobody did.</summary>
    private static IReadOnlyList<WireGateTotal> GatesOf(QilinTableMoney money) =>
    [
        .. Gates.All.Select(gate => money.Gates.FirstOrDefault(total => total.Gate == (int)gate && total.Stake > 0) is { Stake: > 0 } total
            ? new WireGateTotal(total.Stake, total.Players)
            : new WireGateTotal(0, 0)),
    ];

    /// <summary>What the reader holds on each gate this round, gates it holds nothing on left out.</summary>
    private static IReadOnlyList<QilinStake> OwnOf(IReadOnlyDictionary<int, long> own) =>
        [.. own.Where(stake => stake.Value > 0).OrderBy(stake => stake.Key).Select(stake => new QilinStake(stake.Key, stake.Value))];

    private static Stage StageOf(QilinRoundRecord round) => round.Status switch
    {
        QilinRoundStatus.Settled => Stage.Finished,
        QilinRoundStatus.Voided => Stage.Refunded,
        QilinRoundStatus.Closed => Stage.Revealed,
        _ => Stage.Started,
    };

    private void OfferAll(JsonArray[] frames)
    {
        if (frames.Length == 0)
        {
            return;
        }

        var version = Interlocked.Increment(ref _version);
        var encoded = new Encoded(frames);
        foreach (var watcher in _watchers.Keys)
        {
            watcher.Offer(version, encoded.For(watcher.Codec));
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

    private async Task RetryLaterAsync(QilinWatcher watcher)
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

    /// <summary>A kept line as its JSON: the name and the words.</summary>
    private static JsonObject ChatBody(QilinChatLine line) => new() { ["n"] = line.DisplayName, ["m"] = line.Line };

    private static bool ReadChatBody(JsonNode body, out QilinChatLine line)
    {
        if (body is JsonObject kept && kept["n"]?.GetValue<string>() is { } name && kept["m"]?.GetValue<string>() is { } words)
        {
            line = new QilinChatLine(name, words);
            return true;
        }

        line = default;
        return false;
    }

    /// <summary>What of the round being narrated has been told.</summary>
    private enum Stage
    {
        None,
        Started,
        Revealed,
        Finished,
        Refunded,
    }

    /// <param name="Round">The round as last read, with the database's clock at <paramref name="ReadAt"/>.</param>
    /// <param name="ReadAt">This host's monotonic clock when it was read.</param>
    /// <param name="Results">The settled rounds of the soi cầu, oldest first, at most <see cref="MostResults"/>; the last is the newest.</param>
    /// <param name="Pot">The jackpot's meter as last told; null while the jackpot is off, or before the first.</param>
    internal sealed record Told(QilinRoundRecord Round, DateTimeOffset Clock, long ReadAt, ImmutableArray<QilinResultRecord> Results, long? Pot = null);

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
        [LoggerMessage(Level = LogLevel.Error, Message = "Qilin's virtual table is on and Crowd:Uses names no place for game {GameId}: the table shows nobody")]
        public static partial void Nameless(ILogger logger, short gameId);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Qilin's virtual table could not read the crowd's names; it goes on with the last ones: {Reason}")]
        public static partial void RosterUnread(ILogger logger, string reason);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Qilin's narration could not read the database: {Reason}; {HeldBack} more such failures since the last line")]
        public static partial void NarrationUnavailable(ILogger logger, string reason, long heldBack);

        [LoggerMessage(Level = LogLevel.Error, Message = "Qilin's narration failed; {HeldBack} more such failures since the last line")]
        public static partial void NarrationFailed(ILogger logger, Exception exception, long heldBack);

        [LoggerMessage(Level = LogLevel.Warning, Message = "A Qilin table could not be read: {Reason}; {HeldBack} more such failures since the last line")]
        public static partial void TableUnavailable(ILogger logger, string reason, long heldBack);

        [LoggerMessage(Level = LogLevel.Error, Message = "A Qilin table could not be read; {HeldBack} more such failures since the last line")]
        public static partial void TableFailed(ILogger logger, Exception exception, long heldBack);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Qilin round #{Gn} ended, and its players' balances could not be read for its payout (their money is right): {Reason}")]
        public static partial void BalancesUnread(ILogger logger, long gn, string reason);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Qilin's switch could not be read after a round ended; no maintenance frame was told: {Reason}")]
        public static partial void SwitchUnread(ILogger logger, string reason);
    }
}
