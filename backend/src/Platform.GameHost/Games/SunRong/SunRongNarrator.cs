using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Globalization;
using System.Net.WebSockets;
using System.Text.Json.Nodes;
using Games.SunRong;
using Platform.GameHost.Games.Bots;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.SunRong;
using Platform.Infrastructure.Hosting;
using Platform.Protocol.SunRong;
using static Platform.GameHost.Realtime.SocketConnection;
using WireGateTotal = Platform.Protocol.SunRong.SunRongGateTotal;

namespace Platform.GameHost.Games.SunRong;

/// <summary>
/// Tells the zones watching Sun Rồng what happens to its rounds, on EVERY host (docs/HOP-DONG-DUAL.md L4, docs/THIET-KE-SUN-RONG.md
/// §7.2): it follows the round as this host reads it from the database, never another host, and offers each moment to the watchers of
/// this host's sockets (<see cref="SunRongWatcher"/>).
/// </summary>
/// <remarks>
/// 🔴 Nothing it tells can carry a result before its time. A round holds no turn until its close is committed (V230), so the spin
/// (1962) — the first frame that names the segment — is told only from a read that finds the round closed; the slot's gems are told
/// only from a read that finds it settled (1956, and a table of an ended round); a table of a turning round sends its gems as "". The
/// jackpot's meter is read only when a round opens and once it settled. The virtual table (<see cref="SunRongVirtualTable"/>) is told how long the
/// round has been open, never its turn: its guests' bets come into the colours' totals, the room's count and its list before the close, and they are
/// paid only after the result frame told the colour.
/// </remarks>
internal sealed partial class SunRongNarrator(
    [FromKeyedServices(SunRongGame.GameId)] ISunRongRoundStore store,
    [FromKeyedServices(SunRongGame.GameId)] SunRongHistoryStore history,
    IGameSwitches switches,
    DatabaseWork database,
    BalanceReader balances,
    RetryJitter jitter,
    TimeProvider time,
    SunRongMetrics metrics,
    SunRongJackpot jackpot,
    SunRongCrowd crowd,
    SunRongVirtualTable guests,
    SunRongBotChatter chatter,
    ILogger<SunRongNarrator> logger,
    BotChatTails tails,
    IBotKnobs knobs) : BackgroundService, IAsyncDisposable
{
    /// <summary>How often the round is read: the client counts the betting down itself; the narrator tells moments.</summary>
    public static readonly TimeSpan Look = TimeSpan.FromMilliseconds(250);

    /// <summary>How often it is read within a second of a close or a settlement: the spin and the result go out promptly.</summary>
    public static readonly TimeSpan NearLook = TimeSpan.FromMilliseconds(100);

    /// <summary>How often the colours' totals are read while the round takes bets.</summary>
    public static readonly TimeSpan BetsTold = TimeSpan.FromSeconds(1);

    /// <summary>How often the room's count may be told again when it changes.</summary>
    public static readonly TimeSpan RoomTold = TimeSpan.FromSeconds(5);

    /// <summary>The chat lines kept for 1959.</summary>
    public const int ChatKept = 50;

    private static readonly TimeSpan RetryPause = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan LogWindow = TimeSpan.FromSeconds(10);

    /// <summary>"1 : N" on each colour's button: the stake back N times, stake included (docs/HOP-DONG-SUN-RONG.md §7).</summary>
    private static readonly IReadOnlyList<SunRongOdds> Odds = [.. Gems.All.Select(gem => new SunRongOdds((int)gem, Paytable.ReturnMultiple(gem)))];

    private static readonly SunRongTableMoney NoMoney = new([], 0);

    private readonly ConcurrentDictionary<SunRongWatcher, byte> _watchers = new();
    private readonly CancellationTokenSource _stop = new();
    private readonly LogThrottle _failures = new(time, LogWindow);
    private readonly LogThrottle _tableFailures = new(time, LogWindow);

    // The room's last lines, kept for the chat history and across a deploy: as many as a joiner may ever be given.
    private readonly KeptChat<SunRongChatLine> _chat = new(tails, time, SunRongGame.GameId, "", Math.Max(ChatKept, BotChatTails.Keep), ChatBody, ReadChatBody);

    // What tables read: swapped whole.
    private Told? _told;
    private long _version;

    // A result's version and the soi cầu with it are taken under it, and a table reads the version and what it shows under it: a table
    // read before the result has neither, one read after has both (TellFinishAsync). Only reads and writes of fields under it, never an
    // await or I/O.
    private readonly Lock _tellGate = new();
    private int _disposed;
    private Task? _loop;
    private Task? _supervised;

    // The jackpot's meter as last read, −1 before the first: read when a round opens and once it settled, never in between — a fresh
    // read while a popping round turns would show the pool back at its seed before the round's end says why.
    private long _toldPot = -1;

    // The narration loop's own.
    private long _roundId;
    private Stage _stage;
    private long _betsReadAt;
    private SunRongTableMoney? _moneyTold;
    private long _roomToldAt;
    private long _roomTold = -1;
    private long _rosterReadAt;

    /// <summary>
    /// The lines this host told the table, oldest first: the last <see cref="ChatKept"/>, or as many as the bot settings give a joiner
    /// (docs/THIET-KE-QUAN-LY-BOT.md §7.2).
    /// </summary>
    public IReadOnlyList<SunRongChatLine> ChatLines => _chat.Last(knobs.Now(SunRongGame.GameId)?.HistoryLines ?? ChatKept);

    /// <summary>How many are in the room on this host: its different players, and the virtual table's guests.</summary>
    public long InRoom => _watchers.Keys.Select(watcher => watcher.PlayerId).Distinct().LongCount() + guests.InRoom;

    /// <summary>
    /// A page of who is in the room on this host (1968): its players first, each with its gold read now, then the virtual table's guests, the richest
    /// first, with the money they have at the table.
    /// </summary>
    public async Task<IReadOnlyList<SunRongPlayerLine>> RoomPageAsync(int skip, int limit, CancellationToken cancellationToken)
    {
        var players = _watchers.Keys
            .Select(watcher => (watcher.PlayerId, watcher.DisplayName))
            .Distinct()
            .OrderBy(player => player.PlayerId)
            .ToList();
        var page = players.Skip(skip).Take(limit).ToList();
        var golds = await Task.WhenAll(page.Select(player => balances.AskAsync(player.PlayerId, cancellationToken)));
        List<SunRongPlayerLine> lines =
        [
            .. page.Select((player, index) => new SunRongPlayerLine(
                player.DisplayName, player.PlayerId.ToString(CultureInfo.InvariantCulture), golds[index].Gold, Avatars.UrlFor(player.PlayerId), 0)),
        ];
        if (lines.Count < limit)
        {
            lines.AddRange(guests.Guests
                .Skip(Math.Max(0, skip - players.Count))
                .Take(limit - lines.Count)
                .Select(guest => new SunRongPlayerLine(
                    guest.DisplayName, guest.PlayerId.ToString(CultureInfo.InvariantCulture), guest.Money, Avatars.UrlFor(guest.PlayerId), 0)));
        }

        return lines;
    }

    /// <summary>Work loop of the zone's socket, its 1950: a watcher for the zone from now on, in place of the one it had.</summary>
    public SunRongWatcher Watch(long playerId, string displayName, IZoneWatches zone)
    {
        ArgumentNullException.ThrowIfNull(zone);
        var watcher = new SunRongWatcher(this, zone, playerId, displayName);
        _watchers[watcher] = 0;
        zone.Watch(watcher);
        return watcher;
    }

    /// <summary>A watcher disposed: the zone left, logged out, or watches through another.</summary>
    public void Leave(SunRongWatcher watcher) => _watchers.TryRemove(watcher, out _);

    /// <summary>
    /// The room as it stands, for one zone (1950): the round as last read, its money and the reader's own stakes read now. Null before
    /// the first read of the game: the first telling brings the zone its turn.
    /// </summary>
    public async Task<Outgoing[]?> TableAsync(SunRongWatcher watcher, WebSocketMessageType codec, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(watcher);
        long version;
        Told? read;
        lock (_tellGate)
        {
            version = Volatile.Read(ref _version);
            read = Volatile.Read(ref _told);
        }

        if (read is not { } told)
        {
            return null;
        }

        var round = told.Round;
        var clock = told.Clock + time.GetElapsedTime(told.ReadAt);
        var counted = round.Status is SunRongRoundStatus.Open or SunRongRoundStatus.Closed or SunRongRoundStatus.Settled;
        var money = counted ? Merged(await database.BoundedAsync(token => store.ReadTableMoneyAsync(round.Id, token), cancellationToken), guests.MoneyOf(round.Id)) : NoMoney;
        IReadOnlyDictionary<int, long> own = counted
            ? await database.BoundedAsync(token => store.ReadPlayerStakesAsync(round.Id, watcher.PlayerId, token), cancellationToken)
            : new Dictionary<int, long>();
        var pot = Volatile.Read(ref _toldPot);
        var finish = told.Finish;
        var owed = finish is not null && finish.Owed.Contains(watcher);
        var took = finish is not null && watcher.TookKept(finish.Version);
        var table = TableOf(told with { Results = ResultsFor(told, owed, took) }, clock, money, own, pot >= 0 ? pot : null);
        watcher.Shown(version);
        return Encode(codec, [SunRongFrames.Table(table)]);
    }

    /// <summary>
    /// The soi cầu a table shows one zone. The client adds a round to it when its 1956 comes, unchecked (SDBViewController.ts:656), and a
    /// table replaces it whole (:551-561): a zone still owed its own line of the round's result (1956, kept through any table: it comes
    /// after this one) sees the soi cầu before that round, the 1956 adding it; every other zone, the round in it.
    /// </summary>
    /// <param name="owed">The zone was told the result with its own line (<see cref="FinishTold.Owed"/>).</param>
    /// <param name="took">A turn of the zone took that line already: it went out, the round with it.</param>
    internal static ImmutableArray<SunRongResult> ResultsFor(Told told, bool owed, bool took) =>
        told.Finish is { } finish && owed && !took ? finish.Before : told.Results;

    /// <summary>
    /// 1950 as the round stands at <paramref name="clock"/> (docs/HOP-DONG-SUN-RONG.md §5.1). 🔴 The wheel of a round that has not turned
    /// rests on the last settled round's segment; a turning round's segment is told (1962 told it), its gems are not.
    /// </summary>
    internal static SunRongTable TableOf(Told told, DateTimeOffset clock, SunRongTableMoney money, IReadOnlyDictionary<int, long> own, long? pot)
    {
        var round = told.Round;
        var last = told.Last;
        var rested = last is null ? new SunRongWheelAt(0, StopStyles.All[0]) : WheelOf(last.Spin);
        var restedGems = last is null ? (SunRongGems?)null : GemsOf(last.Spin);
        var (status, countdown, wheel, left, gems) = round switch
        {
            { Status: SunRongRoundStatus.Open } when CountdownOf(round.Times.Closes, clock) is > 0 and var seconds =>
                (SunRongTableStatus.Betting, seconds, rested, (double?)null, restedGems),
            { Status: SunRongRoundStatus.Closed, Turn: { } turning } =>
                (SunRongTableStatus.Resulting, 0L, WheelOf(turning.Spin), SpinLeft(round, clock), (SunRongGems?)null),
            { Status: SunRongRoundStatus.Settled, Turn: { } turned } =>
                (SunRongTableStatus.Ended, 0L, WheelOf(turned.Spin), (double?)null, GemsOf(turned.Spin)),
            _ => (SunRongTableStatus.Waiting, 0L, rested, (double?)null, restedGems),
        };

        return new SunRongTable(round.Gn, status, countdown, Odds, GatesOf(money), OwnOf(own), told.Results, pot, wheel, left, gems);
    }

    /// <summary>A chat line of the room, told to every zone watching here, its writer's too: the client shows a line only when it comes back.</summary>
    public void TellChat(string displayName, string line)
    {
        var said = new SunRongChatLine(displayName, line);
        _chat.Say(said);

        OfferAll([SunRongFrames.Chat(said)]);
    }

    /// <summary>A request of this zone whose money outcome is not known: its next turn is a table, its own stakes read anew.</summary>
    public void Refresh(IZoneWatches? zone)
    {
        if (zone?.Watching(SunRongWire.Plugin) is SunRongWatcher watcher)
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
    public void RetryTable(SunRongWatcher watcher)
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
            Log.Nameless(logger, SunRongGame.GameId);
        }

        var stop = _stop.Token;
        _loop = NarrateAsync(stop);
        _supervised = BackgroundLoops.SuperviseAsync("Sun Rong's narrator", stop, _loop);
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
                    // 🔴 The meter as the same snapshot holds it, and never from one whose round turns (review round 2, finding 1): a pop
                    // puts the pool back at its seed in the transaction that closes its round, so a turning round's meter may already
                    // say it popped.
                    await StepAsync(round, seen.Clock, round.Status == SunRongRoundStatus.Closed ? null : seen.Pot, stop);
                }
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
    /// <param name="pot">The meter in the snapshot <paramref name="round"/> was read in; null when that round turns, or there is none.</param>
    private async Task StepAsync(SunRongRoundRecord round, DateTimeOffset clock, long? pot, CancellationToken stop)
    {
        var told = Volatile.Read(ref _told);
        if (round.Id != _roundId)
        {
            var first = _roundId == 0;
            if (!first && _stage is not (Stage.Finished or Stage.Refunded))
            {
                // The last round's end was not seen — a refund opens the next round at once —: it is told now, before the new one.
                await EndThePreviousAsync(pot, stop);
            }

            var unfinished = !first && _stage is not (Stage.Finished or Stage.Refunded);
            var results = await database.BackgroundAsync(token => history.ReadLastResultsAsync(SunRongWire.MostResults, token), stop);
            // Taken when a round opens, or first seen with its result out — never while it turns (pot is null then). Untaken, a table
            // leaves it out.
            if (pot is { } meter && (round.Status == SunRongRoundStatus.Open || _toldPot < 0))
            {
                Volatile.Write(ref _toldPot, meter);
            }

            _roundId = round.Id;
            _betsReadAt = 0;
            _moneyTold = null;
            Publish(new Told(round, clock, time.GetTimestamp(), [.. results.Reverse().Select(ResultOf)], results.Count > 0 ? results[0] : null));
            await BeginGuestsAsync(round, stop);
            if (first || unfinished)
            {
                // First seen mid-way (the host just started), or a round not told to its end: nothing of what happened is told, a table
                // shows it — the guests' bets so far too, caught up without a word.
                _stage = StageOf(round);
                AdvanceGuests(round, clock, tell: false);
                StaleAll();
                return;
            }

            _stage = Stage.None;
        }
        else
        {
            Publish(told! with { Round = round, Clock = clock, ReadAt = time.GetTimestamp() });
        }

        TellRoomCount();
        switch (round.Status)
        {
            case SunRongRoundStatus.Open:
                if (_stage < Stage.Started)
                {
                    _stage = Stage.Started;
                    var countdown = CountdownOf(round.Times.Closes, clock);
                    if (countdown > 0)
                    {
                        OfferAll([SunRongFrames.StartGame(round.Gn, countdown, PotOrNull())]);
                    }
                    else
                    {
                        // Seen only once its betting was over (a narrator that stalled): a table names the round, nothing counts down.
                        StaleAll();
                    }
                }

                AdvanceGuests(round, clock, tell: true);
                if (_betsReadAt == 0 || time.GetElapsedTime(_betsReadAt) >= BetsTold)
                {
                    await TellBetsAsync(round, stop);
                }

                break;

            case SunRongRoundStatus.Closed:
                if (_stage < Stage.Spinning)
                {
                    // The last totals first — the guests' all put down before the close —, then the turn, read from a round whose close is
                    // committed.
                    AdvanceGuests(round, clock, tell: true);
                    await TellBetsAsync(round, stop);
                    _stage = Stage.Spinning;
                    var turn = round.Turn ?? throw new InvalidOperationException($"Sun Rong round {round.Id} is closed without its turn.");
                    OfferAll([SunRongFrames.SpinStarted(WheelOf(turn.Spin))]);
                }

                break;

            case SunRongRoundStatus.Settled:
                if (_stage < Stage.Finished)
                {
                    await TellFinishAsync(round, pot, stop);
                }

                break;

            case SunRongRoundStatus.Voided:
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
    private async Task BeginGuestsAsync(SunRongRoundRecord round, CancellationToken stop)
    {
        if (!guests.Enabled)
        {
            return;
        }

        if (!crowd.KnowsAny || _rosterReadAt == 0 || time.GetElapsedTime(_rosterReadAt) >= SunRongCrowd.RosterEvery)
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

    /// <summary>The guests' bets come due by the database's clock, never past the close; a few call their colour (<paramref name="tell"/>).</summary>
    private void AdvanceGuests(SunRongRoundRecord round, DateTimeOffset clock, bool tell)
    {
        if (!guests.Enabled || round.Status is not (SunRongRoundStatus.Open or SunRongRoundStatus.Closed))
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
    private void TellGuestChat(SunRongRoundRecord round)
    {
        if (!chatter.Enabled)
        {
            return;
        }

        foreach (var line in chatter.Tick(round.Gn, guests.Guests, !_watchers.IsEmpty))
        {
            TellChat(line.DisplayName, line.Text);
        }
    }

    /// <summary>The round narrated so far, read again: its result or its refund, if it came to one, told as if seen.</summary>
    /// <param name="pot">The meter of the snapshot the NEW round was read in: null when that one turns — the last meter told then stands.</param>
    private async Task EndThePreviousAsync(long? pot, CancellationToken stop)
    {
        var previous = await database.BackgroundAsync(token => store.ReadRoundAsync(_roundId, token), stop);
        switch (previous)
        {
            case { Status: SunRongRoundStatus.Settled }:
                await TellFinishAsync(previous, pot, stop);
                break;
            case { Status: SunRongRoundStatus.Voided }:
                await TellRefundAsync(previous, stop);
                break;
        }
    }

    /// <summary>The colours' totals, told when they changed: the round's real money, and the virtual table's beside it.</summary>
    private async Task TellBetsAsync(SunRongRoundRecord round, CancellationToken stop)
    {
        _betsReadAt = time.GetTimestamp();
        var money = Merged(await database.BackgroundAsync(token => store.ReadTableMoneyAsync(round.Id, token), stop), guests.MoneyOf(round.Id));
        if (_moneyTold is { } told && told.Bettors == money.Bettors && told.Gates.SequenceEqual(money.Gates))
        {
            return;
        }

        _moneyTold = money;
        OfferAll([SunRongFrames.BetInfo(GatesOf(money), money.Bettors)]);
    }

    /// <summary>
    /// The result (1956), once the round is settled — the money moved, the wheel resting. 🔴 Its <c>wns</c> sets the gold on whoever reads
    /// it (SDBViewController.ts:646-652): each player that bet gets its own line with its balance read NOW, after the settlement; everyone
    /// else the result without a line. Then the meter as it now stands, into every later table.
    /// </summary>
    /// <param name="pot">The meter as a snapshot no turning round was in holds it — its value after this round's money — or null: the last told stands.</param>
    private async Task TellFinishAsync(SunRongRoundRecord round, long? pot, CancellationToken stop)
    {
        var turn = round.Turn ?? throw new InvalidOperationException($"Sun Rong round {round.Id} is settled without its turn.");
        var positions = (await database.BackgroundAsync(token => store.ReadPositionsAsync(round.Id, token), stop))
            .ToDictionary(position => position.PlayerId);
        var golds = await GoldsAsync(round, positions.Keys, stop);
        // A popped round's real players: their shares were paid before the settlement (their gold has them), each one's line says so.
        var shares = turn.Spin.PopsJackpot ? await jackpot.WalletSharesAsync(round.Id, stop) : null;
        if (pot is { } meter)
        {
            Volatile.Write(ref _toldPot, meter);
        }

        _stage = Stage.Finished;

        var told = Volatile.Read(ref _told)!;
        var results = told.Results.Add(new SunRongResult(round.Gn, (int)turn.Gem, round.Times.Opens));
        if (results.Length > SunRongWire.MostResults)
        {
            results = results.RemoveAt(0);
        }

        // One copy of the watchers, for whom the result is told with its own line and for the telling below: the same zones, and only
        // those, are owed it (a zone come since is told neither, its table shows the round).
        SunRongWatcher[] watchers = [.. _watchers.Keys];
        var owed = watchers.Where(watcher => positions.ContainsKey(watcher.PlayerId) && golds.ContainsKey(watcher.PlayerId)).ToImmutableHashSet();
        var shown = Math.Max(0, Volatile.Read(ref _toldPot));
        long version;
        lock (_tellGate)
        {
            // The result into the soi cầu and the version that tells it, in one step for every table.
            version = Interlocked.Increment(ref _version);
            Publish(told with
            {
                Results = results,
                Last = new SunRongResultRecord(round.Gn, round.Times.Opens, turn.Spin),
                Finish = new FinishTold(version, owed, told.Results),
            });
        }

        var plain = new Encoded([Finish(round, turn, shown, null)]);
        foreach (var watcher in watchers)
        {
            if (owed.Contains(watcher))
            {
                var position = positions[watcher.PlayerId];
                var won = shares?.GetValueOrDefault(watcher.PlayerId) ?? 0;
                var line = new SunRongFinishLine(watcher.PlayerId, (position.Returned ?? 0) + won, golds[watcher.PlayerId], won);
                watcher.Offer(version, Encode(watcher.Codec, [Finish(round, turn, shown, line)]), kept: true);
            }
            else
            {
                watcher.Offer(version, plain.For(watcher.Codec));
            }
        }

        // 🔴 The guests learn the colour only now, the result told: those on it are paid at its odds, and a few say how they did.
        if (guests.Enabled)
        {
            chatter.Finished(guests.Finish(round.Id, turn.Gem), turn.Gem);
        }

        await TellMaintenanceAsync(stop);
    }

    /// <summary>A round refunded: each of its bettors watching here is told so with its balance, kept through any table; every zone gets the room as it stands.</summary>
    private async Task TellRefundAsync(SunRongRoundRecord round, CancellationToken stop)
    {
        var bettors = (await database.BackgroundAsync(token => store.ReadPositionsAsync(round.Id, token), stop)).Select(position => position.PlayerId).ToList();
        var golds = await GoldsAsync(round, bettors, stop);
        _stage = Stage.Refunded;
        guests.Refund(round.Id);
        var version = Interlocked.Increment(ref _version);
        foreach (var watcher in _watchers.Keys)
        {
            // The words and the balance after the room, in one step: never before it (SunRongWatcher.Stale).
            watcher.Stale(
                version,
                golds.TryGetValue(watcher.PlayerId, out var gold) ? Encode(watcher.Codec, [SunRongFrames.SessionInfo(SunRongMessages.Voided, gold)]) : null);
        }

        await TellMaintenanceAsync(stop);
    }

    /// <summary>
    /// The balances of the round's players watching here, read after its money moved. A read that fails leaves them their result
    /// without a balance: their wallet is right, the label catches up at their next bet.
    /// </summary>
    private async Task<Dictionary<long, long>> GoldsAsync(SunRongRoundRecord round, IEnumerable<long> players, CancellationToken stop)
    {
        var bettors = players.ToHashSet();
        var watching = _watchers.Keys.Select(watcher => watcher.PlayerId).Where(bettors.Contains).Distinct().ToList();
        if (watching.Count == 0)
        {
            return [];
        }

        try
        {
            return (await database.BackgroundBalancesAsync(watching, stop)).ToDictionary(balance => balance.PlayerId, balance => balance.Gold);
        }
        catch (Exception ex) when (!stop.IsCancellationRequested)
        {
            Log.BalancesUnread(logger, round.Gn, DatabaseWork.Describe(ex));
            return [];
        }
    }

    /// <summary>The game closed by its switch while a round ran: once that round has ended, every zone is told (the client has no maintenance screen).</summary>
    private async Task TellMaintenanceAsync(CancellationToken stop)
    {
        try
        {
            if (await database.BackgroundAsync(token => switches.ReadAsync(SunRongGame.GameId, token), stop) is not { Open: true })
            {
                OfferAll([SunRongFrames.Error(SunRongMessages.Maintenance)]);
            }
        }
        catch (Exception ex) when (!stop.IsCancellationRequested)
        {
            Log.SwitchUnread(logger, DatabaseWork.Describe(ex));
        }
    }

    private void TellRoomCount()
    {
        var inRoom = InRoom;
        if (inRoom != _roomTold && (_roomToldAt == 0 || time.GetElapsedTime(_roomToldAt) >= RoomTold))
        {
            _roomTold = inRoom;
            _roomToldAt = time.GetTimestamp();
            OfferAll([SunRongFrames.UserCount(inRoom)]);
        }
    }

    private long? PotOrNull() => Volatile.Read(ref _toldPot) is >= 0 and var pot ? pot : null;

    private static System.Text.Json.Nodes.JsonArray Finish(SunRongRoundRecord round, SunRongTurn turn, long pot, SunRongFinishLine? own) =>
        SunRongFrames.Finish(round.Gn, round.Times.Opens, (int)turn.Gem, GemsOf(turn.Spin), turn.Spin.PopsJackpot, pot, own);

    /// <summary>Whole seconds left to bet, rounded up: what the client counts down from.</summary>
    internal static long CountdownOf(DateTimeOffset closes, DateTimeOffset clock) =>
        closes <= clock ? 0 : (long)Math.Ceiling((closes - clock).TotalSeconds);

    /// <summary>Seconds left of the client's spin: its wheel rests the margin before the settlement.</summary>
    private static double SpinLeft(SunRongRoundRecord round, DateTimeOffset clock) =>
        Math.Max(0, Math.Round((round.Times.Settles - RoundSchedule.SettleMargin - clock).TotalSeconds, 1));

    private static bool IsNearAMoment(SunRongRoundRecord round, DateTimeOffset clock) => round.Status switch
    {
        SunRongRoundStatus.Open => round.Times.Closes - clock < TimeSpan.FromSeconds(1),
        SunRongRoundStatus.Closed => round.Times.Settles - clock < TimeSpan.FromSeconds(1),
        _ => false,
    };

    private static SunRongWheelAt WheelOf(Spin spin) => new(spin.Segment, spin.StopStyle);

    private static SunRongGems GemsOf(Spin spin) => new((int)spin.Gems.First, (int)spin.Gems.Second, (int)spin.Gems.Third);

    private static SunRongResult ResultOf(SunRongResultRecord record) => new(record.Gn, (int)record.Gem, record.OpensAt);

    /// <summary>The players' money and the guests' together: on each colour the stakes and the bettors added, and the bettors of the round.</summary>
    internal static SunRongTableMoney Merged(SunRongTableMoney players, SunRongTableMoney guests)
    {
        if (guests.Gates.Count == 0)
        {
            return players;
        }

        return new SunRongTableMoney(
            [
                .. players.Gates.Concat(guests.Gates)
                    .GroupBy(gate => gate.GemCode)
                    .OrderBy(gate => gate.Key)
                    .Select(gate => new Platform.Infrastructure.Games.SunRong.SunRongGateTotal(gate.Key, gate.Sum(total => total.Stake), gate.Sum(total => total.Players))),
            ],
            players.Bettors + guests.Bettors);
    }

    /// <summary>All seven colours, the real money and how many bet each; 0 where nobody did.</summary>
    private static IReadOnlyList<WireGateTotal> GatesOf(SunRongTableMoney money) =>
    [
        .. Gems.All.Select(gem => money.Gates.FirstOrDefault(gate => gate.GemCode == (int)gem) is { GemCode: > 0 } total
            ? new WireGateTotal((int)gem, total.Stake, total.Players)
            : new WireGateTotal((int)gem, 0, 0)),
    ];

    /// <summary>All seven colours, what the reader holds on each this round.</summary>
    private static IReadOnlyList<SunRongOwnStake> OwnOf(IReadOnlyDictionary<int, long> own) =>
        [.. Gems.All.Select(gem => new SunRongOwnStake((int)gem, own.GetValueOrDefault((int)gem)))];

    private static Stage StageOf(SunRongRoundRecord round) => round.Status switch
    {
        SunRongRoundStatus.Settled => Stage.Finished,
        SunRongRoundStatus.Voided => Stage.Refunded,
        SunRongRoundStatus.Closed => Stage.Spinning,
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

    /// <summary>
    /// Published before the version that tells it is taken (<see cref="TableAsync"/> reads the version first); a result with its version,
    /// under <see cref="_tellGate"/>.
    /// </summary>
    private void Publish(Told told) => Volatile.Write(ref _told, told);

    private async Task RetryLaterAsync(SunRongWatcher watcher)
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
    private static JsonObject ChatBody(SunRongChatLine line) => new() { ["n"] = line.DisplayName, ["m"] = line.Message };

    private static bool ReadChatBody(JsonNode body, out SunRongChatLine line)
    {
        if (body is JsonObject kept && kept["n"]?.GetValue<string>() is { } name && kept["m"]?.GetValue<string>() is { } words)
        {
            line = new SunRongChatLine(name, words);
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
        Spinning,
        Finished,
        Refunded,
    }

    /// <param name="Round">The round as last read, with the database's clock at <paramref name="ReadAt"/>.</param>
    /// <param name="ReadAt">This host's monotonic clock when it was read.</param>
    /// <param name="Results">The settled rounds shown in the soi cầu, oldest first, at most <see cref="SunRongWire.MostResults"/>.</param>
    /// <param name="Last">The newest settled round: where the wheel rests while the next one takes bets.</param>
    /// <param name="Finish">This round's result as told, once it was: gone with the next round's <see cref="Told"/>.</param>
    internal sealed record Told(
        SunRongRoundRecord Round,
        DateTimeOffset Clock,
        long ReadAt,
        ImmutableArray<SunRongResult> Results,
        SunRongResultRecord? Last,
        FinishTold? Finish = null);

    /// <summary>A round's result as told (1956, <see cref="TellFinishAsync"/>).</summary>
    /// <param name="Version">The version that told it, taken with the soi cầu that has it.</param>
    /// <param name="Owed">The zones told it with their own line, kept through any table: a copy, not the narrator's list.</param>
    /// <param name="Before">The soi cầu before the round: what a table shows a zone still owed its line (<see cref="ResultsFor"/>).</param>
    internal sealed record FinishTold(long Version, ImmutableHashSet<SunRongWatcher> Owed, ImmutableArray<SunRongResult> Before);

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
        [LoggerMessage(Level = LogLevel.Warning, Message = "Sun Rong's narration could not read the database: {Reason}; {HeldBack} more such failures since the last line")]
        public static partial void NarrationUnavailable(ILogger logger, string reason, long heldBack);

        [LoggerMessage(Level = LogLevel.Error, Message = "Sun Rong's narration failed; {HeldBack} more such failures since the last line")]
        public static partial void NarrationFailed(ILogger logger, Exception exception, long heldBack);

        [LoggerMessage(Level = LogLevel.Warning, Message = "A Sun Rong table could not be read: {Reason}; {HeldBack} more such failures since the last line")]
        public static partial void TableUnavailable(ILogger logger, string reason, long heldBack);

        [LoggerMessage(Level = LogLevel.Error, Message = "A Sun Rong table could not be read; {HeldBack} more such failures since the last line")]
        public static partial void TableFailed(ILogger logger, Exception exception, long heldBack);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Sun Rong round #{Gn} ended, and its players' balances could not be read for its result (their money is right): {Reason}")]
        public static partial void BalancesUnread(ILogger logger, long gn, string reason);

        [LoggerMessage(Level = LogLevel.Error, Message = "Sun Rong's virtual table is on and Crowd:Uses names no place for game {GameId}: the table shows nobody")]
        public static partial void Nameless(ILogger logger, short gameId);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Sun Rong's virtual table could not read the crowd's names; it goes on with the last ones: {Reason}")]
        public static partial void RosterUnread(ILogger logger, string reason);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Sun Rong's switch could not be read after a round ended; no maintenance line was told: {Reason}")]
        public static partial void SwitchUnread(ILogger logger, string reason);
    }
}
