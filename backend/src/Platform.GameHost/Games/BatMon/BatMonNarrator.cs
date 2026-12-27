using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Net.WebSockets;
using System.Text.Json.Nodes;
using Games.BatMon;
using Platform.Core.Identity;
using Platform.GameHost.Games.Bots;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games.BatMon;
using Platform.Infrastructure.Games.Jackpot;
using Platform.Infrastructure.Hosting;
using Platform.Protocol.BatMon;
using static Platform.GameHost.Realtime.SocketConnection;

namespace Platform.GameHost.Games.BatMon;

/// <summary>
/// Tells the minigame zones watching Bát Môn what happens to its rounds, on EVERY host (docs/cong/go88/HOP-DONG-BAT-MON.md §4, §6): it follows
/// the round as this host reads it (<see cref="BatMonRoundView"/>) and the database — never another host — and offers each moment to the
/// watchers of this host's sockets (<see cref="BatMonWatcher"/>). Client: EGC = T058/EightGateController.ts.
/// </summary>
/// <remarks>
/// <para>A round is told as the client plays it (§4): 6005 as it opens; the table's totals and count every <see cref="BetsTold"/> while
/// they change (6007); its X2 cells (6026) once the close that drew them has COMMITTED; and to each zone its own 6006 once the settlement
/// has committed — never an X2 cell before the close, never an outcome before the payment (§7). A round refunded tells each of its bettors
/// here, kept through any table.</para>
/// <para>The table is the players watching here and, while its virtual table is on, that table's guests (<see cref="BatMonVirtualTable"/>;
/// contract §8.5): their money in the gates' totals, themselves in the count and the players' list — display only, no bet, no row. Its chat is a
/// line told to every zone here, a guest's (<see cref="BatMonGuestChatter"/>) as a player's, kept for a joiner (its last
/// <see cref="ChatShown"/>) and across a deploy with the bot settings in the database.</para>
/// <para>The jackpot's pool is read as a round opens and once it is paid — never at its close: a pool back at its seed between the close
/// and the 6006 would tell a pop before the wheels do. And read as the table shows it (<see cref="IBatMonRoundStore.ReadShownPoolAsync"/>):
/// a narrator that starts between a pop's close and its payment — a host started mid-round — tells the amount popped, never the seed the
/// pool is already back at. While the jackpot is off (<see cref="JackpotSwitch"/>) no pool is told.</para>
/// <para>A zone joining (6000), or one that fell behind, gets the table as it stands (<see cref="TableAsync"/>). What it tells is published
/// before the version that tells it: a table read at a version shows every moment told up to it, so what waits up to that version is
/// dropped when it is shown. As Bầu Cua Bonus's narrator, of which it is a copy (CLAUDE.md §2).</para>
/// </remarks>
internal sealed partial class BatMonNarrator(
    BatMonRoundView view,
    IBatMonRoundStore store,
    IConfiguration configuration,
    DatabaseWork database,
    BalanceReader balances,
    RetryJitter jitter,
    TimeProvider time,
    BatMonMetrics metrics,
    ILogger<BatMonNarrator> logger,
    BotChatTails tails,
    BatMonVirtualTable table) : BackgroundService, IAsyncDisposable
{
    /// <summary>The chat lines a table carries (<c>cH</c>).</summary>
    public const int ChatShown = 20;

    /// <summary>How often the table's totals are told while they change (§6.3: every second).</summary>
    public static readonly TimeSpan BetsTold = TimeSpan.FromSeconds(1);

    /// <summary>A moment told later than this after it happened is not told: a table is.</summary>
    public static readonly TimeSpan ToldLateAfter = TimeSpan.FromSeconds(1);

    private static readonly TimeSpan RetryPause = TimeSpan.FromSeconds(1);

    private static readonly TimeSpan LogWindow = TimeSpan.FromSeconds(10);

    private static readonly ImmutableArray<long> NoBets = [0, 0, 0, 0, 0, 0, 0, 0];

    private readonly bool _jackpotOn = JackpotSwitch.Read(configuration, BatMonGame.GameId).On;

    private readonly ConcurrentDictionary<BatMonWatcher, byte> _watchers = new();

    // A line is told and kept under _chatGate with the version it is told at; a table reads the version and the lines under it together.
    private readonly Lock _chatGate = new();
    private readonly KeptChat<BatMonChatShown> _chat = new(tails, time, BatMonGame.GameId, "", BotChatTails.Keep, ChatBody, ReadChatBody);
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
    private long _betsToldAt;
    private long _stepAt;
    private int _atTableTold = -1;

    /// <summary>The narrator's monotonic clock: the deadlines of the moments it offers.</summary>
    public long Timestamp => time.GetTimestamp();

    /// <summary>The zones watching here.</summary>
    public int Watching => _watchers.Count;

    /// <summary>Work loop of the zone's socket, its 6000: a watcher for the zone from now on, in place of the one it had.</summary>
    public BatMonWatcher Watch(long playerId, string displayName, short? avatarId, IZoneWatches zone)
    {
        ArgumentNullException.ThrowIfNull(zone);
        var watcher = new BatMonWatcher(this, zone, playerId, displayName, avatarId);
        _watchers[watcher] = 0;
        zone.Watch(watcher);
        return watcher;
    }

    /// <summary>A watcher disposed: the zone left, logged out, or watches through another.</summary>
    public void Leave(BatMonWatcher watcher) => _watchers.TryRemove(watcher, out _);

    /// <summary>The table's totals of round <paramref name="roundId"/> as last told; zeros for another round.</summary>
    public IReadOnlyList<long> TotalsOf(long roundId) => Volatile.Read(ref _told) is { } told && told.RoundId == roundId ? told.Totals : NoBets;

    /// <summary>The paid rounds the table shows, oldest first — its newest from its 6006 on, before the wheels have stopped; none before the first telling.</summary>
    public IReadOnlyList<BatMonPast> Road => Volatile.Read(ref _told)?.History ?? [];

    /// <summary>The jackpot's pool as last told; null while the jackpot is off.</summary>
    public long? Pool => _jackpotOn ? Volatile.Read(ref _told)?.Pool : null;

    /// <summary>
    /// The table as it stands, for one zone (6000), in <paramref name="codec"/>. Null when nothing can be shown yet: the first telling
    /// brings the zone its turn. The X2 cells of a round are shown only once its row holds them — its close committed —, its outcome only
    /// once it is paid (§7).
    /// </summary>
    public async Task<Outgoing[]?> TableAsync(BatMonWatcher watcher, WebSocketMessageType codec, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(watcher);
        long version;
        IReadOnlyList<BatMonChatShown> chat;
        lock (_chatGate)
        {
            // The version and the lines kept up to it, read together: a line told after it follows the table.
            version = Volatile.Read(ref _version);
            chat = _chat.Last(ChatShown);
        }

        if (Volatile.Read(ref _told) is not { } told || view.DatabaseNow is not { } now)
        {
            return null;
        }

        var round = view.Current;
        var phase = BatMonPhase.Waiting;
        var remaining = 0L;
        switch (round)
        {
            case { Status: BatMonRoundStatus.Open or BatMonRoundStatus.Closed }:
                // Betting, and from the close its X2 shown, until the 6006 at its settlement time (rmT, §6.1).
                phase = BatMonPhase.Betting;
                remaining = Milliseconds(round.SettlesAt - now);
                break;
            case { Status: BatMonRoundStatus.Settled } when now < round.EndsAt:
                phase = BatMonPhase.Result;
                remaining = Milliseconds(round.EndsAt - now);
                break;
        }

        var inPlay = phase != BatMonPhase.Waiting;
        var own = inPlay ? await database.BoundedAsync(token => store.ReadHoldingAsync(round!.Id, watcher.PlayerId, token), cancellationToken) : NoBets;
        var totals = inPlay ? WithGuests((await database.BoundedAsync(token => store.ReadTableAsync(round!.Id, token), cancellationToken)).Gates, round!, now) : NoBets;
        var gold = (await balances.AskAsync(watcher.PlayerId, cancellationToken)).Gold;
        // The road as told, the round shown in its result phase included: the client adds a round to its road at the next 6005 only from
        // the 6006 that brought it (EGC:335, 739) — a table's rs is drawn, never kept (EGC:436-440) —, so a zone joining after the 6006
        // would never have it otherwise.
        var history = told.History;
        var snapshot = new BatMonSnapshot(
            round?.Counter ?? 0,
            phase,
            remaining,
            own,
            totals,
            AtTable(round, now),
            gold,
            history,
            phase == BatMonPhase.Result ? round!.Outcome!.Cells : null,
            // The row holds them once its close committed; a round in its result phase too (§6.1).
            inPlay ? round!.Bonus?.Cells : null,
            _jackpotOn ? told.Pool : null,
            chat);
        watcher.Shown(version);
        return Encode(codec, BatMonFrames.Snapshot(snapshot));
    }

    /// <summary>
    /// A page of the players at the table — every one watching here, once, the asker among them, and the virtual table's guests with the gold they
    /// seem to hold —, the richest first (6016, §6.7).
    /// </summary>
    public async Task<(int Count, IReadOnlyList<BatMonPlayer> Page)> PlayersAsync(
        long askerId, string askerName, short? askerAvatar, int page, CancellationToken cancellationToken)
    {
        var players = new Dictionary<long, (string Name, short? Avatar)> { [askerId] = (askerName, askerAvatar) };
        foreach (var watcher in _watchers.Keys)
        {
            players.TryAdd(watcher.PlayerId, (watcher.DisplayName, watcher.AvatarId));
        }

        long[] ids = [.. players.Keys];
        var golds = await Task.WhenAll(ids.Select(playerId => balances.AskAsync(playerId, cancellationToken)));
        var guests = view.DatabaseNow is { } now ? table.PlayersAt(view.Current, now) : [];
        BatMonPlayer[] all = [.. ids.Select((playerId, i) => (PlayerId: playerId, Player: new BatMonPlayer(players[playerId].Name, golds[i].Gold, AvatarNames.IdFor(playerId, players[playerId].Avatar))))
            .Concat(guests)
            .OrderByDescending(entry => entry.Player.Gold).ThenBy(entry => entry.PlayerId).Select(entry => entry.Player)];
        return (all.Length, [.. all.Skip(page * BatMonWire.PageSize).Take(BatMonWire.PageSize)]);
    }

    /// <summary>
    /// The jackpots popped, newest first, each with its largest shares (6011, §6.8) — only those of settled rounds
    /// (<see cref="IBatMonRoundStore.ReadJackpotHistoryAsync"/>): a pop is written at its round's close, three seconds before its pattern,
    /// the round's result, is told.
    /// </summary>
    public async Task<IReadOnlyList<BatMonJackpotShown>> JackpotsAsync(CancellationToken cancellationToken)
    {
        var lines = await database.BoundedAsync(
            token => store.ReadJackpotHistoryAsync(BatMonWire.JackpotsShown, JackpotStore.WinnersShown, token), cancellationToken);
        return [.. lines.Select(line => new BatMonJackpotShown(
            line.DecidedAt.ToUnixTimeMilliseconds(),
            line.Amount,
            line.Outcome.Cells,
            [.. line.Winners.Select(winner => new BatMonJackpotWinner(winner.DisplayName, winner.Stake, winner.Won))]))];
    }

    /// <summary>
    /// A chat line of the table (<see cref="BatMonChatCommand"/>, <see cref="BatMonGuestChatter"/>), told under its writer's id and name to every zone watching here — its
    /// writer's too: the client shows a line only when it comes back (EGC:366-368). Any thread. Kept for a joiner's table and across a
    /// deploy; told nowhere else.
    /// </summary>
    public void TellChat(long writerId, string displayName, string line)
    {
        var shown = new BatMonChatShown(writerId, displayName, line, time.GetUtcNow().ToUnixTimeMilliseconds());
        var encoded = new Encoded([BatMonFrames.Chat(shown)]);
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
    public void FellBehind(string why) => metrics.Told("behind-" + why);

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
    public void RetryTable(BatMonWatcher watcher)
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
        _supervised = BackgroundLoops.SuperviseAsync("Bát Môn's narrator", stop, _loop);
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
        if (view.DatabaseNow is not { } now)
        {
            return;
        }

        if (view.Current is not { } round)
        {
            // No round yet: a table can still be shown (the road and the chat) once one was read.
            if (Volatile.Read(ref _told) is null)
            {
                Publish(new Told(0, [], NoBets, await ReadPoolAsync(stop)));
            }

            return;
        }

        _stepAt = time.GetTimestamp();
        if (round.Id != _roundId)
        {
            await NewRoundAsync(round, now, stop);
        }

        switch (round.Status)
        {
            case BatMonRoundStatus.Open:
                if (_moment == Moment.Waiting)
                {
                    TellStart(round, now);
                }

                if (_moment == Moment.Started && now < round.ClosesAt && time.GetElapsedTime(_betsToldAt) >= BetsTold)
                {
                    await TellBetsAsync(round, now, stop);
                }

                break;

            case BatMonRoundStatus.Closed or BatMonRoundStatus.Settled:
                if (_moment < Moment.Bonus)
                {
                    if (_moment == Moment.Started)
                    {
                        // The bets of its last moments, told before its X2: the totals the table shows hold every bet.
                        await TellBetsAsync(round, now, stop);
                    }

                    TellBonus(round, now);
                }

                if (round.Status == BatMonRoundStatus.Settled && _moment == Moment.Bonus)
                {
                    await TellPaidAsync(round, now, stop);
                }

                break;

            case BatMonRoundStatus.Voided:
                if (_moment < Moment.Refunded)
                {
                    await TellRefundAsync(round, stop);
                }

                break;

            // Voiding: the bets are frozen and the refund comes; nothing to tell yet.
        }
    }

    /// <summary>
    /// A round this narrator has not followed yet: the road and the pool read again; unless the round before was told to its end and this
    /// one is open, every zone gets the table as it stands.
    /// </summary>
    private async Task NewRoundAsync(BatMonRoundRecord round, DateTimeOffset now, CancellationToken stop)
    {
        var first = _roundId == 0;
        var previous = _moment;
        var history = await ReadHistoryAsync(stop);
        var pool = await ReadPoolAsync(stop);

        // Nothing awaited from here.
        _roundId = round.Id;
        _betsToldAt = 0;
        _atTableTold = -1;
        Publish(new Told(round.Id, history, NoBets, pool));
        if (first || previous is not (Moment.Paid or Moment.Refunded) || round.Status != BatMonRoundStatus.Open)
        {
            // First seen mid-way, or something of the round before went untold: a table shows it all.
            _moment = MomentOf(round, now);
            StaleAll();
            return;
        }

        _moment = Moment.Waiting;
    }

    /// <summary>What of <paramref name="round"/> had happened by <paramref name="now"/>, for a narrator that saw none of it.</summary>
    private static Moment MomentOf(BatMonRoundRecord round, DateTimeOffset now) => round.Status switch
    {
        BatMonRoundStatus.Open or BatMonRoundStatus.Voiding => Moment.Started,
        BatMonRoundStatus.Closed => Moment.Bonus,
        BatMonRoundStatus.Settled => Moment.Paid,
        _ => Moment.Refunded,
    };

    /// <summary>6005 as the round opens — unless seen too late to count down with: a table then.</summary>
    private void TellStart(BatMonRoundRecord round, DateTimeOffset now)
    {
        _moment = Moment.Started;
        _betsToldAt = time.GetTimestamp();
        _atTableTold = AtTable(round, now);
        var late = Late(now, round.OpensAt);
        if (late > ToldLateAfter || now >= round.ClosesAt)
        {
            StaleAll();
            return;
        }

        OfferAll([BatMonFrames.Start(round.Counter)], staleAfter: Deadline(ToldLateAfter - late));
    }

    /// <summary>6007, the table's totals and its count — when either changed since the last telling (§6.3). Nothing otherwise.</summary>
    private async Task TellBetsAsync(BatMonRoundRecord round, DateTimeOffset now, CancellationToken stop)
    {
        _betsToldAt = time.GetTimestamp();
        var read = await database.BackgroundAsync(token => store.ReadTableAsync(round.Id, token), stop);

        // Nothing awaited from here.
        var told = Volatile.Read(ref _told)!;
        var totals = WithGuests(read.Gates, round, now);
        var atTable = AtTable(round, now);
        if (totals.SequenceEqual(told.Totals) && atTable == _atTableTold)
        {
            return;
        }

        _atTableTold = atTable;
        Publish(told with { Totals = totals });
        OfferAll([BatMonFrames.UpdateBetting(round.Counter, totals, atTable)]);
    }

    /// <summary>6026, the round's X2 cells, read from its row: told only once the close that drew them has committed (§7).</summary>
    private void TellBonus(BatMonRoundRecord round, DateTimeOffset now)
    {
        var bonus = round.Bonus ?? throw new InvalidOperationException($"Bát Môn round {round.Id} is past its close and holds no X2 cell.");
        _moment = Moment.Bonus;
        var late = Late(now, round.ClosedAt ?? round.ClosesAt);
        if (late > ToldLateAfter)
        {
            StaleAll();
            return;
        }

        OfferAll([BatMonFrames.BonusEntries(round.Counter, bonus.Cells)], staleAfter: Deadline(ToldLateAfter - late));
    }

    /// <summary>
    /// 6006 once the round is paid — its settlement committed (CLAUDE.md rule 19) —, to each zone its own: what its player got back, stake and
    /// jackpot share included (<see cref="IBatMonRoundStore.ReadReturnsAsync"/>; question 6), whether it popped, the pool after it. The round
    /// joins the road a table shows.
    /// </summary>
    private async Task TellPaidAsync(BatMonRoundRecord round, DateTimeOffset now, CancellationToken stop)
    {
        var outcome = round.Outcome ?? throw new InvalidOperationException($"Bát Môn round {round.Id} is settled and holds no outcome.");
        var returns = await database.BackgroundAsync(token => store.ReadReturnsAsync(round.Id, token), stop);
        var pool = await ReadPoolAsync(stop);

        // Nothing awaited from here.
        _moment = Moment.Paid;
        var told = Volatile.Read(ref _told)!;
        Publish(told with { History = Appended(told.History, new BatMonPast(round.Counter, outcome.Cells)), Pool = pool });
        var late = Late(now, round.SettledAt ?? round.SettlesAt);
        if (late > ToldLateAfter)
        {
            StaleAll();
            return;
        }

        var version = Interlocked.Increment(ref _version);
        var staleAfter = Deadline(ToldLateAfter - late);
        var poolAfter = _jackpotOn ? pool : null;
        var nothing = new Encoded([BatMonFrames.End(new BatMonEnd(round.Counter, outcome.Cells, round.Jackpot, poolAfter, 0))]);
        foreach (var watcher in _watchers.Keys)
        {
            watcher.Offer(
                version,
                returns.TryGetValue(watcher.PlayerId, out var returned)
                    ? Encode(watcher.Codec, BatMonFrames.End(new BatMonEnd(round.Counter, outcome.Cells, round.Jackpot, poolAfter, returned)))
                    : nothing.For(watcher.Codec),
                staleAfter: staleAfter);
        }
    }

    /// <summary>
    /// A round refunded whole: each player here who bet in it is told why (E8-i), kept through any table — no table shows a refund. Its
    /// balance comes by the card socket's 317, as every balance moved.
    /// </summary>
    private async Task TellRefundAsync(BatMonRoundRecord round, CancellationToken stop)
    {
        var bettors = await database.BackgroundAsync(token => store.ReadReturnsAsync(round.Id, token), stop);
        _moment = Moment.Refunded;
        var version = Interlocked.Increment(ref _version);
        var notice = new Encoded([BatMonFrames.Error(BatMonMessages.Voided(round.Counter))]);
        foreach (var watcher in _watchers.Keys.Where(watcher => bettors.ContainsKey(watcher.PlayerId)))
        {
            watcher.Offer(version, notice.For(watcher.Codec), kept: true);
        }
    }

    /// <summary>How many are at the table: every player watching here, once, and the virtual table's guests.</summary>
    private int AtTable(BatMonRoundRecord? round, DateTimeOffset now) =>
        _watchers.Keys.Select(watcher => watcher.PlayerId).Distinct().Count() + table.GuestsAt(round, now).Count;

    /// <summary>The gates' totals of <paramref name="round"/>: its bets, and what the virtual table shows on each by <paramref name="now"/>.</summary>
    private ImmutableArray<long> WithGuests(IReadOnlyList<long> bets, BatMonRoundRecord round, DateTimeOffset now) =>
        [.. bets.Zip(table.ShownAt(round, now), (own, shown) => checked(own + shown))];

    /// <summary>The paid rounds shown, oldest first, as the database has them: none before its settlement.</summary>
    private async Task<ImmutableArray<BatMonPast>> ReadHistoryAsync(CancellationToken stop)
    {
        var newestFirst = await database.BackgroundAsync(token => store.ReadPaidRoundsAsync(BatMonWire.HistoryShown, token), stop);
        return [.. newestFirst.Reverse().Select(paid => new BatMonPast(paid.Counter, paid.Outcome.Cells))];
    }

    /// <summary>
    /// The pool while the jackpot runs, as the table shows it (<see cref="IBatMonRoundStore.ReadShownPoolAsync"/>); null while it is off. A pool
    /// row missing is a fault, never shown as 0 (CLAUDE.md rule 20).
    /// </summary>
    private async Task<long?> ReadPoolAsync(CancellationToken stop)
    {
        if (!_jackpotOn)
        {
            return null;
        }

        var pool = await database.BackgroundAsync(store.ReadShownPoolAsync, stop);
        return pool ?? throw new InvalidOperationException($"Game {BatMonGame.GameId} has no jackpot pool: V750 inserts it.");
    }

    private static ImmutableArray<BatMonPast> Appended(ImmutableArray<BatMonPast> history, BatMonPast past)
    {
        var added = history.Add(past);
        return added.Length > BatMonWire.HistoryShown ? added.RemoveAt(0) : added;
    }

    private static long Milliseconds(TimeSpan left) => Math.Max(0, (long)left.TotalMilliseconds);

    /// <summary>How late a moment that happened at <paramref name="at"/> is told now: the view's clock plus the step's own time.</summary>
    private TimeSpan Late(DateTimeOffset now, DateTimeOffset at) => now - at + time.GetElapsedTime(_stepAt);

    private void OfferAll(JsonArray[] frames, long staleAfter = BatMonWatcher.Never)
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

    private async Task RetryLaterAsync(BatMonWatcher watcher)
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

    /// <summary>A kept line as its JSON: the writer's id and name, the words, and when they were said.</summary>
    private static JsonObject ChatBody(BatMonChatShown line) =>
        new() { ["u"] = line.PlayerId, ["n"] = line.DisplayName, ["m"] = line.Text, ["t"] = line.SaidAtMilliseconds };

    private static bool ReadChatBody(JsonNode body, out BatMonChatShown line)
    {
        if (body is JsonObject kept && kept["u"]?.GetValue<long>() is { } writer && kept["n"]?.GetValue<string>() is { } name
            && kept["m"]?.GetValue<string>() is { } words && kept["t"]?.GetValue<long>() is { } said)
        {
            line = new BatMonChatShown(writer, name, words, said);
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
        Refunded,
    }

    /// <param name="History">The paid rounds shown, oldest first, at most <see cref="BatMonWire.HistoryShown"/>.</param>
    /// <param name="Totals">The gates' totals of round <paramref name="RoundId"/>, as last told.</param>
    /// <param name="Pool">The jackpot's pool as last read (at the round's open, then once it is paid); null while the jackpot is off.</param>
    private sealed record Told(long RoundId, ImmutableArray<BatMonPast> History, ImmutableArray<long> Totals, long? Pool);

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
        [LoggerMessage(Level = LogLevel.Warning, Message = "Bát Môn's narration could not read the database: {Reason}; {HeldBack} more such failures since the last line")]
        public static partial void NarrationUnavailable(ILogger logger, string reason, long heldBack);

        [LoggerMessage(Level = LogLevel.Error, Message = "Bát Môn's narration failed; {HeldBack} more such failures since the last line")]
        public static partial void NarrationFailed(ILogger logger, Exception exception, long heldBack);

        [LoggerMessage(Level = LogLevel.Warning, Message = "A Bát Môn table could not be read: {Reason}; {HeldBack} more such failures since the last line")]
        public static partial void TableUnavailable(ILogger logger, string reason, long heldBack);

        [LoggerMessage(Level = LogLevel.Error, Message = "A Bát Môn table could not be read; {HeldBack} more such failures since the last line")]
        public static partial void TableFailed(ILogger logger, Exception exception, long heldBack);
    }
}
