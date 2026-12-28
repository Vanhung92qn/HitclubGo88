using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Net.WebSockets;
using System.Text.Json.Nodes;
using Games.RussianRoulette;
using Platform.GameHost.Games.Bots;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games.Jackpot;
using Platform.Infrastructure.Games.RussianRoulette;
using Platform.Infrastructure.Hosting;
using Platform.Protocol.RussianRoulette;
using static Platform.GameHost.Realtime.SocketConnection;

namespace Platform.GameHost.Games.RussianRoulette;

/// <summary>
/// Tells the minigame zones watching Russian Roulette what happens to its rounds, on EVERY host (docs/cong/go88/HOP-DONG-CO-QUAY-NGA.md §4, §6): it follows
/// the round as this host reads it (<see cref="RussianRouletteRoundView"/>) and the database — never another host — and offers each moment to the
/// watchers of this host's sockets (<see cref="RussianRouletteWatcher"/>). Client: CTL = T666/RRCtrl.ts, CD = T063/ChatDialog.ts.
/// </summary>
/// <remarks>
/// <para>A round is told as the client plays it (§4): 8005 as it opens, with the hash it is committed to; the table's stakes and bettors
/// every <see cref="BetsTold"/> while they change (8007); and to each zone its own 8006 once the settlement has committed. 🔴 Nothing of the
/// outcome — the triple, the round's string, its key, the jackpot's reels — before that 8006 (§7): the result is drawn at the open and lies in
/// the database through the betting, but the store hands a round's <see cref="RussianRouletteRoundRecord.Reveal"/> over only once it is settled, and
/// this narrator builds a result from nothing else. A round refunded tells each of its bettors here, kept through any table.</para>
/// <para>The table's numbers and its players are read in ONE place (<see cref="IRussianRouletteTableFigures"/>; §6.3, the lead's question 9). Its chat
/// is the players watching here and, with the virtual table on, its guests (<see cref="RussianRouletteGuestChatter"/>): a line told to every
/// zone here, kept for a joiner (its last <see cref="ChatShown"/>) and across a deploy with the bot settings in the database.</para>
/// <para>The jackpot's pool is told always, the jackpot off too (§8.4: the client reads <c>tJpV</c> unchecked), as the table
/// shows it (<see cref="IRussianRouletteRoundStore.ReadShownPoolAsync"/>): read as a round opens and once it is paid — never at its close, and a
/// narrator that starts between a pop's close and its payment tells the amount popped, never the seed the pool is already back at.</para>
/// <para>A zone joining (8000), or one that fell behind, gets the table as it stands (<see cref="TableAsync"/>). What it tells is published
/// before the version that tells it: a table read at a version shows every moment told up to it, so what waits up to that version is
/// dropped when it is shown. As Bát Môn's narrator (itself Bầu Cua Bonus's), of which it is a copy (CLAUDE.md §2).</para>
/// </remarks>
internal sealed partial class RussianRouletteNarrator(
    RussianRouletteRoundView view,
    IRussianRouletteRoundStore store,
    IRussianRouletteTableFigures figures,
    DatabaseWork database,
    RetryJitter jitter,
    TimeProvider time,
    RussianRouletteMetrics metrics,
    ILogger<RussianRouletteNarrator> logger,
    BotChatTails tails) : BackgroundService, IAsyncDisposable
{
    /// <summary>The chat lines a table carries (<c>cH</c>): what the client's chat holds (<c>MAX_CHAT_LIMIT_ITEM = 30</c>, CD:20-22).</summary>
    public const int ChatShown = 30;

    /// <summary>How often the table's numbers are told while they change (§6.3: every second).</summary>
    public static readonly TimeSpan BetsTold = TimeSpan.FromSeconds(1);

    /// <summary>A moment told later than this after it happened is not told: a table is.</summary>
    public static readonly TimeSpan ToldLateAfter = TimeSpan.FromSeconds(1);

    private static readonly TimeSpan RetryPause = TimeSpan.FromSeconds(1);

    private static readonly TimeSpan LogWindow = TimeSpan.FromSeconds(10);

    private readonly ConcurrentDictionary<RussianRouletteWatcher, byte> _watchers = new();

    // A line is told and kept under _chatGate with the version it is told at; a table reads the version and the lines under it together.
    private readonly Lock _chatGate = new();
    private readonly KeptChat<RussianRouletteChatShown> _chat = new(tails, time, RussianRouletteGame.GameId, "", BotChatTails.Keep, ChatBody, ReadChatBody);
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

    /// <summary>The narrator's monotonic clock: the deadlines of the moments it offers.</summary>
    public long Timestamp => time.GetTimestamp();

    /// <summary>The zones watching here: the real pages, the virtual table's guests apart (<see cref="AtTheTable"/>).</summary>
    public int Watching => _watchers.Count;

    /// <summary>How many the table says are at it (<c>tTU</c>): the zones watching here and the virtual table's guests beside them (§8.5).</summary>
    private int AtTheTable => figures.Watching(_watchers.Count);

    /// <summary>The settled rounds the table shows, oldest first (<c>htr</c>) — its newest from its 8006 on; none before the first telling.</summary>
    public IReadOnlyList<RussianRoulettePast> Road => Volatile.Read(ref _told)?.History ?? [];

    /// <summary>The jackpot's pool as last told (<c>tJpV</c>), the jackpot off too — as the table shows it; null before the first telling.</summary>
    public long? Pool => Volatile.Read(ref _told)?.Pool;

    /// <summary>Work loop of the zone's socket, its 8000: a watcher for the zone from now on, in place of the one it had.</summary>
    public RussianRouletteWatcher Watch(long playerId, string displayName, short? avatarId, IZoneWatches zone)
    {
        ArgumentNullException.ThrowIfNull(zone);
        var watcher = new RussianRouletteWatcher(this, zone, playerId, displayName, avatarId);
        _watchers[watcher] = 0;
        zone.Watch(watcher);
        return watcher;
    }

    /// <summary>A watcher disposed: the zone left, logged out, or watches through another.</summary>
    public void Leave(RussianRouletteWatcher watcher) => _watchers.TryRemove(watcher, out _);

    /// <summary>
    /// The table as it stands, for one zone (8000), in <paramref name="codec"/>. Null when nothing can be shown yet: the first telling
    /// brings the zone its turn. A round in play shows its hash and the zone's own stakes; its result only once it is settled (§7).
    /// </summary>
    public async Task<Outgoing[]?> TableAsync(RussianRouletteWatcher watcher, WebSocketMessageType codec, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(watcher);
        long version;
        IReadOnlyList<RussianRouletteChatShown> chat;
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
        var phase = RussianRoulettePhase.Waiting;
        var remaining = 0L;
        switch (round)
        {
            case { Status: RussianRouletteRoundStatus.Open or RussianRouletteRoundStatus.Closed }:
                // Betting until the end of tFB — its settlement time —, the client locking itself at tFD before it (§6.1).
                phase = RussianRoulettePhase.Betting;
                remaining = Milliseconds(round.SettlesAt - now);
                break;
            case { Status: RussianRouletteRoundStatus.Settled, Reveal: not null, EndsAt: { } endsAt } when now < endsAt:
                phase = RussianRoulettePhase.Payout;
                remaining = Milliseconds(endsAt - now);
                break;
        }

        // 🔴 The hash goes out at every phase: the client shows it from the betting on (MD5:50-65, UI:118), and a table with none would
        // leave the SHA256 box empty. A round that has not opened yet has no hash to show, and no table is built then.
        if (round is null)
        {
            return null;
        }

        var holding = phase == RussianRoulettePhase.Waiting
            ? RussianRouletteHolding.Nothing
            : await database.BoundedAsync(token => store.ReadHoldingAsync(round.Id, watcher.PlayerId, token), cancellationToken);
        var me = await figures.ReadPlayerAsync(watcher.PlayerId, watcher.DisplayName, watcher.AvatarId, cancellationToken);
        RussianRouletteResult? result = null;
        if (phase == RussianRoulettePhase.Payout)
        {
            var returns = await database.BoundedAsync(token => store.ReadReturnsAsync(round.Id, token), cancellationToken);
            result = ResultOf(round, returns.GetValueOrDefault(watcher.PlayerId));
        }

        // The road as told, the round shown in its payout phase included — LAST, which the client drops (CTL:79 htr.slice(0, -1)): it adds a
        // round to the road only from the 8006 that brought it, so a zone joining after that 8006 would never have it otherwise.
        var snapshot = new RussianRouletteSnapshot(
            round.Counter,
            phase,
            remaining,
            round.Md5,
            me,
            RussianRouletteGates.Of(holding),
            told.Pool,
            AtTheTable,
            told.History,
            result,
            chat);
        watcher.Shown(version);
        return Encode(codec, RussianRouletteFrames.Snapshot(snapshot));
    }

    /// <summary>
    /// A page of the players at the table — every one watching here, once, the asker among them —, the richest first (8016, §6.7), as the
    /// table's figures have them; <paramref name="size"/> the client's <c>pS</c>, at most <see cref="RussianRouletteWire.MostPerPage"/>.
    /// </summary>
    public async Task<(int Count, IReadOnlyList<RussianRoulettePlayer> Page)> PlayersAsync(
        long askerId, string askerName, short? askerAvatar, int page, int size, CancellationToken cancellationToken)
    {
        var watching = new Dictionary<long, (string Name, short? Avatar)> { [askerId] = (askerName, askerAvatar) };
        foreach (var watcher in _watchers.Keys)
        {
            watching.TryAdd(watcher.PlayerId, (watcher.DisplayName, watcher.AvatarId));
        }

        var all = await figures.ReadPlayersAsync(watching, cancellationToken);
        var perPage = Math.Clamp(size, 1, RussianRouletteWire.MostPerPage);
        return (all.Count, [.. all.Skip(Math.Max(0, page) * perPage).Take(perPage)]);
    }

    /// <summary>
    /// The jackpots popped, newest first, each with its largest shares (8011, §6.8) — only those of settled rounds
    /// (<see cref="IRussianRouletteRoundStore.ReadJackpotHistoryAsync"/>): a pop is written at its round's close, five seconds before its result is told.
    /// </summary>
    public async Task<IReadOnlyList<RussianRouletteJackpotShown>> JackpotsAsync(CancellationToken cancellationToken)
    {
        var lines = await database.BoundedAsync(
            token => store.ReadJackpotHistoryAsync(RussianRouletteWire.JackpotsShown, JackpotStore.WinnersShown, token), cancellationToken);
        return [.. lines.Select(line => new RussianRouletteJackpotShown(
            line.Counter,
            line.DecidedAt.ToUnixTimeMilliseconds(),
            line.Amount,
            line.Outcome.Starter,
            line.Outcome.Winner,
            line.Outcome.Chamber,
            [.. line.Winners.Select(winner => new RussianRouletteJackpotWinner(winner.DisplayName, winner.Stake, winner.Won))]))];
    }

    /// <summary>
    /// A chat line of the table (<see cref="RussianRouletteChatCommand"/>, <see cref="RussianRouletteGuestChatter"/>), told under its writer's
    /// id and name to every zone watching here — its
    /// writer's too: the client shows a line only when it comes back (CHAT:208-211). Any thread. Kept for a joiner's table and across a
    /// deploy; told nowhere else.
    /// </summary>
    public void TellChat(long writerId, string displayName, string line)
    {
        var shown = new RussianRouletteChatShown(writerId, displayName, line, time.GetUtcNow().ToUnixTimeMilliseconds());
        var encoded = new Encoded([RussianRouletteFrames.Chat(shown)]);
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
    public void RetryTable(RussianRouletteWatcher watcher)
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
        _supervised = BackgroundLoops.SuperviseAsync("Russian Roulette's narrator", stop, _loop);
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
            // No round yet: a table can still be shown (the pool and the chat) once one was read.
            if (Volatile.Read(ref _told) is null)
            {
                Publish(new Told(0, [], RussianRouletteTable.Empty, await ReadPoolAsync(stop)));
            }

            return;
        }

        _stepAt = time.GetTimestamp();
        if (round.Id != _roundId)
        {
            await NewRoundAsync(round, stop);
        }

        switch (round.Status)
        {
            case RussianRouletteRoundStatus.Open:
                if (_moment == Moment.Waiting)
                {
                    TellStart(round, now);
                }

                if (_moment == Moment.Started && now < round.ClosesAt && time.GetElapsedTime(_betsToldAt) >= BetsTold)
                {
                    await TellBetsAsync(round, stop);
                }

                break;

            case RussianRouletteRoundStatus.Closed or RussianRouletteRoundStatus.Settled:
                if (_moment == Moment.Started)
                {
                    // The bets of its last moments: the numbers the table shows hold every bet. Nothing else is told at the close.
                    await TellBetsAsync(round, stop);
                    _moment = Moment.Closed;
                }

                if (round.Status == RussianRouletteRoundStatus.Settled && _moment == Moment.Closed)
                {
                    await TellPaidAsync(round, now, stop);
                }

                break;

            case RussianRouletteRoundStatus.Voided:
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
    /// one is open, every zone gets the table as it stands. A round before refunded between two reads is told first: the driver opens the
    /// next round the moment it voids one, so the view seldom finds a round Voided — its bettors are told why all the same (§6.9).
    /// </summary>
    private async Task NewRoundAsync(RussianRouletteRoundRecord round, CancellationToken stop)
    {
        var first = _roundId == 0;
        var before = _roundId;
        if (!first && _moment < Moment.Paid
            && await database.BackgroundAsync(token => store.ReadRoundAsync(before, token), stop) is { Status: RussianRouletteRoundStatus.Voided } refunded)
        {
            await TellRefundAsync(refunded, stop);
        }

        var previous = _moment;
        var history = await ReadHistoryAsync(stop);
        var pool = await ReadPoolAsync(stop);

        // Nothing awaited from here.
        _roundId = round.Id;
        _betsToldAt = 0;
        Publish(new Told(round.Id, history, RussianRouletteTable.Empty, pool));
        if (first || previous is not (Moment.Paid or Moment.Refunded) || round.Status != RussianRouletteRoundStatus.Open)
        {
            // First seen mid-way, or something of the round before went untold: a table shows it all.
            _moment = MomentOf(round);
            StaleAll();
            return;
        }

        _moment = Moment.Waiting;
    }

    /// <summary>What of <paramref name="round"/> had happened, for a narrator that saw none of it.</summary>
    private static Moment MomentOf(RussianRouletteRoundRecord round) => round.Status switch
    {
        RussianRouletteRoundStatus.Open or RussianRouletteRoundStatus.Voiding => Moment.Started,
        RussianRouletteRoundStatus.Closed => Moment.Closed,
        RussianRouletteRoundStatus.Settled => Moment.Paid,
        _ => Moment.Refunded,
    };

    /// <summary>8005 as the round opens, with its hash — unless seen too late to count down with: a table then.</summary>
    private void TellStart(RussianRouletteRoundRecord round, DateTimeOffset now)
    {
        _moment = Moment.Started;
        _betsToldAt = time.GetTimestamp();
        var late = Late(now, round.OpensAt);
        if (late > ToldLateAfter || now >= round.ClosesAt)
        {
            StaleAll();
            return;
        }

        OfferAll([RussianRouletteFrames.Start(round.Counter, round.Md5)], staleAfter: Deadline(ToldLateAfter - late));
    }

    /// <summary>
    /// 8007, the table's stakes and bettors on each of the eight gates, how many watch and the pool — when the stakes or the watchers changed
    /// since the last telling (§6.3). Nothing otherwise.
    /// </summary>
    private async Task TellBetsAsync(RussianRouletteRoundRecord round, CancellationToken stop)
    {
        _betsToldAt = time.GetTimestamp();
        var read = await database.BackgroundAsync(token => figures.ReadTableAsync(round.Id, token), stop);

        // Nothing awaited from here.
        var told = Volatile.Read(ref _told)!;
        var watching = AtTheTable;
        if (read.Players == told.Table.Players && read.Staked == told.Table.Staked && watching == told.Watching)
        {
            return;
        }

        Publish(told with { Table = read, Watching = watching });
        OfferAll([RussianRouletteFrames.UpdateBetting(round.Counter, watching, told.Pool, RussianRouletteGates.Of(read))]);
    }

    /// <summary>
    /// 8006 once the round is paid — its settlement committed (CLAUDE.md rule 19) —, to each zone its own: the round's triple, string and
    /// reels from its row (<see cref="RussianRouletteRoundRecord.Reveal"/>, there from the settlement on), the pool after it, and what its
    /// player got back — stake and jackpot share included — with that share again apart (§6.6). The round joins the road.
    /// </summary>
    private async Task TellPaidAsync(RussianRouletteRoundRecord round, DateTimeOffset now, CancellationToken stop)
    {
        var reveal = round.Reveal ?? throw new InvalidOperationException($"Russian Roulette round {round.Id} is settled and its row shows no result.");
        var returns = await database.BackgroundAsync(token => store.ReadReturnsAsync(round.Id, token), stop);
        var table = await database.BackgroundAsync(token => figures.ReadTableAsync(round.Id, token), stop);
        var pool = await ReadPoolAsync(stop);

        // Nothing awaited from here.
        _moment = Moment.Paid;
        var told = Volatile.Read(ref _told)!;
        var past = new RussianRoulettePast(round.Counter, reveal.Outcome.Starter, reveal.Outcome.Winner, reveal.Outcome.Chamber);
        Publish(told with { History = Appended(told.History, past), Table = table, Pool = pool });
        var late = Late(now, round.SettledAt ?? round.SettlesAt);
        if (late > ToldLateAfter)
        {
            StaleAll();
            return;
        }

        var version = Interlocked.Increment(ref _version);
        var staleAfter = Deadline(ToldLateAfter - late);
        var nothing = new Encoded([RussianRouletteFrames.End(EndOf(round, pool, null))]);
        foreach (var watcher in _watchers.Keys)
        {
            watcher.Offer(
                version,
                returns.TryGetValue(watcher.PlayerId, out var returned)
                    ? Encode(watcher.Codec, RussianRouletteFrames.End(EndOf(round, pool, returned)))
                    : nothing.For(watcher.Codec),
                staleAfter: staleAfter);
        }
    }

    /// <summary>
    /// A round refunded whole: each player here who bet in it is told why (contract §6.10), kept through any table — no table shows a refund.
    /// Its balance comes by the card socket's 317, as every balance moved.
    /// </summary>
    private async Task TellRefundAsync(RussianRouletteRoundRecord round, CancellationToken stop)
    {
        var bettors = await database.BackgroundAsync(token => store.ReadReturnsAsync(round.Id, token), stop);
        _moment = Moment.Refunded;
        var version = Interlocked.Increment(ref _version);
        var notice = new Encoded([RussianRouletteFrames.Error(RussianRouletteMessages.Voided(round.Counter))]);
        foreach (var watcher in _watchers.Keys.Where(watcher => bettors.ContainsKey(watcher.PlayerId)))
        {
            watcher.Offer(version, notice.For(watcher.Codec), kept: true);
        }
    }

    /// <summary>8006 of a settled round for a zone whose player got <paramref name="returned"/> (null: no bet).</summary>
    private static RussianRouletteEnd EndOf(RussianRouletteRoundRecord round, long pool, RussianRoulettePlayerReturn? returned) =>
        new(round.Counter, pool, ResultOf(round, returned));

    /// <summary>
    /// A settled round as one zone sees it, from its row's <see cref="RussianRouletteRoundRecord.Reveal"/> alone: the store fills it only once
    /// the round is settled, so nothing here can tell an outcome before its 8006. 🔴 <c>p.wm</c> is what went into the wallet — the round's
    /// return AND the jackpot's share (§6.6) —, with the share again in <c>p.jpV</c>.
    /// </summary>
    private static RussianRouletteResult ResultOf(RussianRouletteRoundRecord round, RussianRoulettePlayerReturn? returned)
    {
        var reveal = round.Reveal ?? throw new InvalidOperationException($"Russian Roulette round {round.Id} shows no result: it is not settled.");
        var popped = reveal.Source == ResultSource.Jackpot;
        return new RussianRouletteResult(
            reveal.Outcome.Starter,
            reveal.Outcome.Winner,
            reveal.Outcome.Chamber,
            reveal.ResultText(round.Counter),
            reveal.Reels.Values,
            popped,
            (long)RoundSchedule.ShowsFor(reveal.Outcome.Chamber, popped).TotalMilliseconds,
            checked((returned?.Returned ?? 0) + (returned?.JackpotShare ?? 0)),
            returned?.JackpotShare ?? 0);
    }

    /// <summary>The paid rounds shown, oldest first, as the database has them: none before its settlement.</summary>
    private async Task<ImmutableArray<RussianRoulettePast>> ReadHistoryAsync(CancellationToken stop)
    {
        var newestFirst = await database.BackgroundAsync(token => store.ReadPaidRoundsAsync(RussianRouletteWire.HistoryShown, token), stop);
        return [.. newestFirst.Reverse().Select(paid => new RussianRoulettePast(paid.Counter, paid.Outcome.Starter, paid.Outcome.Winner, paid.Outcome.Chamber))];
    }

    /// <summary>
    /// The pool as the table shows it (<see cref="IRussianRouletteRoundStore.ReadShownPoolAsync"/>), the jackpot off too. A pool row missing is a
    /// fault, never shown as 0 (CLAUDE.md rule 20).
    /// </summary>
    private async Task<long> ReadPoolAsync(CancellationToken stop)
    {
        var pool = await database.BackgroundAsync(store.ReadShownPoolAsync, stop);
        return pool ?? throw new InvalidOperationException($"Game {RussianRouletteGame.GameId} has no jackpot pool: V930 inserts it.");
    }

    private static ImmutableArray<RussianRoulettePast> Appended(ImmutableArray<RussianRoulettePast> history, RussianRoulettePast past)
    {
        var added = history.Add(past);
        return added.Length > RussianRouletteWire.HistoryShown ? added.RemoveAt(0) : added;
    }

    private static long Milliseconds(TimeSpan left) => Math.Max(0, (long)left.TotalMilliseconds);

    /// <summary>How late a moment that happened at <paramref name="at"/> is told now: the view's clock plus the step's own time.</summary>
    private TimeSpan Late(DateTimeOffset now, DateTimeOffset at) => now - at + time.GetElapsedTime(_stepAt);

    private void OfferAll(JsonArray[] frames, long staleAfter = RussianRouletteWatcher.Never)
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

    private async Task RetryLaterAsync(RussianRouletteWatcher watcher)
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
    private static JsonObject ChatBody(RussianRouletteChatShown line) =>
        new() { ["u"] = line.PlayerId, ["n"] = line.DisplayName, ["m"] = line.Text, ["t"] = line.AtMilliseconds };

    private static bool ReadChatBody(JsonNode body, out RussianRouletteChatShown line)
    {
        if (body is JsonObject kept && kept["u"]?.GetValue<long>() is { } writer && kept["n"]?.GetValue<string>() is { } name
            && kept["m"]?.GetValue<string>() is { } words && kept["t"]?.GetValue<long>() is { } written)
        {
            line = new RussianRouletteChatShown(writer, name, words, written);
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
        Closed,
        Paid,
        Refunded,
    }

    /// <param name="History">The paid rounds shown, oldest first, at most <see cref="RussianRouletteWire.HistoryShown"/>.</param>
    /// <param name="Table">The table's figures of round <paramref name="RoundId"/>, as last told.</param>
    /// <param name="Pool">The jackpot's pool as last read (at the round's open, then once it is paid).</param>
    /// <param name="Watching">How many the table said were at it when its numbers were last told (<c>tTU</c>): the zones here and its guests.</param>
    private sealed record Told(long RoundId, ImmutableArray<RussianRoulettePast> History, RussianRouletteTable Table, long Pool, int Watching = 0);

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
        [LoggerMessage(Level = LogLevel.Warning, Message = "Russian Roulette's narration could not read the database: {Reason}; {HeldBack} more such failures since the last line")]
        public static partial void NarrationUnavailable(ILogger logger, string reason, long heldBack);

        [LoggerMessage(Level = LogLevel.Error, Message = "Russian Roulette's narration failed; {HeldBack} more such failures since the last line")]
        public static partial void NarrationFailed(ILogger logger, Exception exception, long heldBack);

        [LoggerMessage(Level = LogLevel.Warning, Message = "A Russian Roulette table could not be read: {Reason}; {HeldBack} more such failures since the last line")]
        public static partial void TableUnavailable(ILogger logger, string reason, long heldBack);

        [LoggerMessage(Level = LogLevel.Error, Message = "A Russian Roulette table could not be read; {HeldBack} more such failures since the last line")]
        public static partial void TableFailed(ILogger logger, Exception exception, long heldBack);
    }
}
