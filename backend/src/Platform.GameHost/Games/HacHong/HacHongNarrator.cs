using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Net.WebSockets;
using System.Text.Json.Nodes;
using Games.HacHong;
using Platform.GameHost.Games.Bots;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games.HacHong;
using Platform.Infrastructure.Games.Jackpot;
using Platform.Infrastructure.Hosting;
using Platform.Protocol.HacHong;
using static Platform.GameHost.Realtime.SocketConnection;

namespace Platform.GameHost.Games.HacHong;

/// <summary>
/// Tells the minigame zones watching Hắc Hồng what happens to its rounds, on EVERY host (docs/cong/go88/HOP-DONG-HAC-HONG.md §4, §6): it
/// follows the round as this host reads it (<see cref="HacHongRoundView"/>) and the database — never another host — and offers each moment
/// to the watchers of this host's sockets (<see cref="HacHongWatcher"/>). Client: HHC = T120/HHController.ts.
/// </summary>
/// <remarks>
/// <para>A round is told as the client plays it (§4): 5005 as it opens, with the hash it is committed to; the table's entries, its seats
/// and its heads every <see cref="BetsTold"/> while they change (5007); to each zone its own 5006 once the settlement has committed; and
/// 5022 <see cref="RoundSchedule.ClearsBefore"/> before the next round opens, for the dealer to sweep the cards away. 🔴 Nothing of the
/// result — the cards, the entries they pay, the round's string, its key — before that 5006 (§7): the cards are drawn at the open and lie
/// in the database through the betting, but the store hands a round's <see cref="HacHongRoundRecord.Reveal"/> over only once it is settled,
/// and this narrator builds a result from nothing else. A round refunded tells each of its bettors here, kept through any table.</para>
/// <para>The table's numbers, its seats and its players are read in ONE place (<see cref="IHacHongTableFigures"/>; §6.3). Its chat is the
/// players watching here (no bot chat yet): a line told to every zone here, kept for a joiner (its last <see cref="ChatShown"/>) and across
/// a deploy with the bot settings in the database.</para>
/// <para>The jackpot's pool is told always, the jackpot off too (§8.4: the client reads <c>tJpV</c> unchecked), as the table shows it
/// (<see cref="IHacHongRoundStore.ReadShownPoolAsync"/>): read as a round opens and once it is paid — never at its close, and a narrator
/// that starts between a pop's close and its payment tells the amount popped, never the seed the pool is already back at.</para>
/// <para>A zone joining (5000), or one that fell behind, gets the table as it stands (<see cref="TableAsync"/>). What it tells is published
/// before the version that tells it: a table read at a version shows every moment told up to it, so what waits up to that version is
/// dropped when it is shown. As Tam Hoa's narrator (itself Bát Môn's, itself Bầu Cua Bonus's), of which it is a copy (CLAUDE.md §2).</para>
/// </remarks>
internal sealed partial class HacHongNarrator(
    HacHongRoundView view,
    IHacHongRoundStore store,
    IHacHongTableFigures figures,
    DatabaseWork database,
    RetryJitter jitter,
    TimeProvider time,
    HacHongMetrics metrics,
    ILogger<HacHongNarrator> logger,
    BotChatTails tails) : BackgroundService, IAsyncDisposable
{
    /// <summary>The chat lines a table carries (<c>cH</c>): what the client's chat holds (<c>MAX_CHAT_LIMIT_ITEM = 30</c>, CHD:20).</summary>
    public const int ChatShown = 30;

    /// <summary>How often the table's numbers are told while they change (§6.3: every second).</summary>
    public static readonly TimeSpan BetsTold = TimeSpan.FromSeconds(1);

    /// <summary>A moment told later than this after it happened is not told: a table is.</summary>
    public static readonly TimeSpan ToldLateAfter = TimeSpan.FromSeconds(1);

    /// <summary>How long before the next round opens the dealer is told to sweep the cards away (5022; <see cref="RoundSchedule.ClearsBefore"/>).</summary>
    public static readonly TimeSpan Sweeps = RoundSchedule.Game.ClearsBefore;

    private static readonly TimeSpan RetryPause = TimeSpan.FromSeconds(1);

    private static readonly TimeSpan LogWindow = TimeSpan.FromSeconds(10);

    private static readonly ImmutableArray<long> NoBets = [.. new long[Entries.Count]];

    private readonly ConcurrentDictionary<HacHongWatcher, byte> _watchers = new();

    // A line is told and kept under _chatGate with the version it is told at; a table reads the version and the lines under it together.
    private readonly Lock _chatGate = new();
    private readonly KeptChat<HacHongChatShown> _chat = new(tails, time, HacHongGame.GameId, "", BotChatTails.Keep, ChatBody, ReadChatBody);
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
    private long _watchersTold = long.MinValue;

    /// <summary>The narrator's monotonic clock: the deadlines of the moments it offers.</summary>
    public long Timestamp => time.GetTimestamp();

    /// <summary>The zones watching here.</summary>
    public int Watching => _watchers.Count;

    /// <summary>Work loop of the zone's socket, its 5000: a watcher for the zone from now on, in place of the one it had.</summary>
    public HacHongWatcher Watch(long playerId, string displayName, short? avatarId, IZoneWatches zone)
    {
        ArgumentNullException.ThrowIfNull(zone);
        var watcher = new HacHongWatcher(this, zone, playerId, displayName, avatarId);
        _watchers[watcher] = 0;
        zone.Watch(watcher);
        return watcher;
    }

    /// <summary>A watcher disposed: the zone left, logged out, or watches through another.</summary>
    public void Leave(HacHongWatcher watcher) => _watchers.TryRemove(watcher, out _);

    /// <summary>The settled rounds the table shows, oldest first (<c>htr</c>) — its newest from its 5006 on; none before the first telling.</summary>
    public IReadOnlyList<HacHongPast> Road => Volatile.Read(ref _told)?.History ?? [];

    /// <summary>The jackpot's pool as last told (<c>tJpV</c>), the jackpot off too — as the table shows it; null before the first telling.</summary>
    public long? Pool => Volatile.Read(ref _told)?.Pool;

    /// <summary>
    /// The table as it stands, for one zone (5000), in <paramref name="codec"/>. Null when nothing can be shown yet: the first telling
    /// brings the zone its turn. A round in play shows its hash and the zone's own stakes; its cards only once it is settled (§7).
    /// </summary>
    public async Task<Outgoing[]?> TableAsync(HacHongWatcher watcher, WebSocketMessageType codec, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(watcher);
        long version;
        IReadOnlyList<HacHongChatShown> chat;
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
        var phase = HacHongPhase.Waiting;
        var remaining = 0L;
        switch (round)
        {
            case { Status: HacHongRoundStatus.Open or HacHongRoundStatus.Closed }:
                // Betting until the end of tFB — its settlement time —, the client locking itself at tFD before it (§6.1).
                phase = HacHongPhase.Betting;
                remaining = Milliseconds(round.SettlesAt - now);
                break;
            case { Status: HacHongRoundStatus.Settled, Reveal: not null } when now < round.EndsAt:
                phase = HacHongPhase.Result;
                remaining = Milliseconds(round.EndsAt - now);
                break;
        }

        // The table's numbers as last told, and only of the round shown: a round this narrator has not read yet shows nothing on its felt.
        var table = round is not null && told.RoundId == round.Id ? told.Table : HacHongTable.Empty;
        var own = phase == HacHongPhase.Waiting
            ? NoBets
            : await database.BoundedAsync(token => store.ReadHoldingAsync(round!.Id, watcher.PlayerId, token), cancellationToken);
        HacHongResult? result = null;
        if (phase == HacHongPhase.Result)
        {
            var returns = await database.BoundedAsync(token => store.ReadReturnsAsync(round!.Id, token), cancellationToken);
            result = ResultOf(round!, told.Pool, returns.GetValueOrDefault(watcher.PlayerId));
        }

        // The road as told, the round shown in its result phase included: 🔴 the felt reads the LAST row of htr for the cards it lays out
        // (HCR:178-187), and the client adds a round to the road only from the 5006 that brought it — a zone joining after that 5006 would
        // have neither otherwise.
        var snapshot = new HacHongSnapshot(
            round?.Counter ?? 0,
            phase,
            remaining,
            phase == HacHongPhase.Betting ? round!.Md5 : null,
            own,
            table.Stakes,
            told.Seats,
            // 🔴 Counted NOW, not as last told: the zone asking is already watching (HacHongSubscribeCommand registers it before this
            // answer), and the published figure is the one from before it joined — a player entering an empty table would read "0"
            // (HHC:273, 529-532) while 5016 already lists it (PlayersAsync reads the live set too).
            figures.Watching(_watchers.Count),
            told.Pool,
            told.History,
            result,
            chat);
        watcher.Shown(version);
        return Encode(codec, HacHongFrames.Snapshot(snapshot));
    }

    /// <summary>
    /// A page of the players at the table — every one watching here, once, the asker among them —, the richest first (5016, §6.6), as the
    /// table's figures have them; <paramref name="size"/> the client's <c>pS</c>, at most <see cref="HacHongWire.MostPerPage"/>.
    /// </summary>
    public async Task<(int Count, IReadOnlyList<HacHongPlayer> Page)> PlayersAsync(
        long askerId, string askerName, short? askerAvatar, int page, int size, CancellationToken cancellationToken)
    {
        var all = await figures.ReadPlayersAsync(WatchingNow((askerId, askerName, askerAvatar)), cancellationToken);
        var perPage = Math.Clamp(size, 1, HacHongWire.MostPerPage);
        return (all.Count, [.. all.Skip(Math.Max(0, page) * perPage).Take(perPage)]);
    }

    /// <summary>
    /// The jackpots popped, newest first, each with its largest shares (5011, §6.7) — only those of settled rounds
    /// (<see cref="IHacHongRoundStore.ReadJackpotHistoryAsync"/>): a pop is written at its round's close, before its cards are told.
    /// </summary>
    public async Task<IReadOnlyList<HacHongJackpotShown>> JackpotsAsync(CancellationToken cancellationToken)
    {
        var lines = await database.BoundedAsync(
            token => store.ReadJackpotHistoryAsync(HacHongWire.JackpotsShown, JackpotStore.WinnersShown, token), cancellationToken);
        return [.. lines.Select(line => new HacHongJackpotShown(
            line.Counter,
            line.DecidedAt.ToUnixTimeMilliseconds(),
            line.Amount,
            line.Cards.Cards,
            line.Cards.WinningEntries,
            [.. line.Winners.Take(HacHongWire.JackpotNamesShown).Select(winner => new HacHongJackpotWinner(winner.DisplayName, winner.Won))]))];
    }

    /// <summary>
    /// A chat line of the table (<see cref="HacHongChatCommand"/>, <see cref="HacHongGuestChatter"/>), told under its writer's id and name to every zone watching here — its
    /// writer's too: the client shows a line only when it comes back (CHD:265-281). Kept for a joiner's table and across a deploy; told
    /// nowhere else.
    /// </summary>
    public void TellChat(long writerId, string displayName, string line)
    {
        var shown = new HacHongChatShown(writerId, displayName, line);
        var encoded = new Encoded([HacHongFrames.Chat(shown)]);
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
    public void RetryTable(HacHongWatcher watcher)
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
        _supervised = BackgroundLoops.SuperviseAsync("Hắc Hồng's narrator", stop, _loop);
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
            // No round yet: a table can still be shown (the pool, the seats and the chat) once one was read.
            if (Volatile.Read(ref _told) is null)
            {
                Publish(new Told(0, [], HacHongTable.Empty, await ReadPoolAsync(stop), [], figures.Watching(_watchers.Count)));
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
            case HacHongRoundStatus.Open:
                if (_moment == Moment.Waiting)
                {
                    TellStart(round, now);
                }

                if (_moment == Moment.Started && now < round.ClosesAt && time.GetElapsedTime(_betsToldAt) >= BetsTold)
                {
                    await TellBetsAsync(round, stop);
                }

                break;

            case HacHongRoundStatus.Closed or HacHongRoundStatus.Settled:
                if (_moment == Moment.Started)
                {
                    // The bets of its last moments: the numbers the table shows hold every bet. Nothing else is told at the close.
                    await TellBetsAsync(round, stop);
                    _moment = Moment.Closed;
                }

                if (round.Status == HacHongRoundStatus.Settled && _moment == Moment.Closed)
                {
                    await TellPaidAsync(round, now, stop);
                }

                if (_moment == Moment.Paid && now >= round.EndsAt - Sweeps)
                {
                    TellSweep();
                }

                break;

            case HacHongRoundStatus.Voided:
                if (_moment < Moment.Refunded)
                {
                    await TellRefundAsync(round, stop);
                }

                break;

            // Voiding: the bets are frozen and the refund comes; nothing to tell yet.
        }

        await TellSeatsIfTheyChangedAsync(round, stop);
    }

    /// <summary>
    /// A round this narrator has not followed yet: the road and the pool read again; unless the round before was told to its end and this
    /// one is open, every zone gets the table as it stands. A round before refunded between two reads is told first: the driver opens the
    /// next round the moment it voids one, so the view seldom finds a round Voided — its bettors are told why all the same (§6.9).
    /// </summary>
    private async Task NewRoundAsync(HacHongRoundRecord round, CancellationToken stop)
    {
        var first = _roundId == 0;
        var before = _roundId;
        if (!first && _moment < Moment.Paid
            && await database.BackgroundAsync(token => store.ReadRoundAsync(before, token), stop) is { Status: HacHongRoundStatus.Voided } refunded)
        {
            await TellRefundAsync(refunded, stop);
        }

        var previous = _moment;
        var history = await ReadHistoryAsync(stop);
        var pool = await ReadPoolAsync(stop);
        var told = Volatile.Read(ref _told);

        // Nothing awaited from here.
        _roundId = round.Id;
        _betsToldAt = 0;
        Publish(new Told(round.Id, history, HacHongTable.Empty, pool, told?.Seats ?? [], figures.Watching(_watchers.Count)));
        if (first || previous is not (Moment.Paid or Moment.Swept or Moment.Refunded) || round.Status != HacHongRoundStatus.Open)
        {
            // First seen mid-way, or something of the round before went untold: a table shows it all.
            _moment = MomentOf(round);
            StaleAll();
            return;
        }

        _moment = Moment.Waiting;
    }

    /// <summary>What of <paramref name="round"/> had happened, for a narrator that saw none of it.</summary>
    private static Moment MomentOf(HacHongRoundRecord round) => round.Status switch
    {
        HacHongRoundStatus.Open or HacHongRoundStatus.Voiding => Moment.Started,
        HacHongRoundStatus.Closed => Moment.Closed,
        HacHongRoundStatus.Settled => Moment.Paid,
        _ => Moment.Refunded,
    };

    /// <summary>5005 as the round opens, with its hash — unless seen too late to count down with: a table then.</summary>
    private void TellStart(HacHongRoundRecord round, DateTimeOffset now)
    {
        _moment = Moment.Started;
        _betsToldAt = time.GetTimestamp();
        var late = Late(now, round.OpensAt);
        if (late > ToldLateAfter || now >= round.ClosesAt)
        {
            StaleAll();
            return;
        }

        OfferAll([HacHongFrames.Start(round.Counter, round.Md5)], staleAfter: Deadline(ToldLateAfter - late));
        metrics.Told("start");
    }

    /// <summary>
    /// 5007, the table's entries, its seats and its heads — when any of them changed since the last telling (§6.3). Nothing otherwise.
    /// </summary>
    private async Task TellBetsAsync(HacHongRoundRecord round, CancellationToken stop)
    {
        _betsToldAt = time.GetTimestamp();
        var read = await database.BackgroundAsync(token => figures.ReadTableAsync(round.Id, token), stop);
        var seats = await ReadSeatsAsync(round.Id, stop);
        var watching = figures.Watching(_watchers.Count);

        // Nothing awaited from here.
        var told = Volatile.Read(ref _told)!;
        if (read.Stakes.SequenceEqual(told.Table.Stakes) && SameSeats(seats, told.Seats) && watching == told.Watching)
        {
            return;
        }

        Publish(told with { Table = read, Seats = seats, Watching = watching });
        _watchersTold = WatchersSignature(watching);
        OfferAll([HacHongFrames.UpdateBetting(new HacHongTableUpdate(read.Stakes, seats, watching, told.Pool))]);
        metrics.Told("bets");
    }

    /// <summary>
    /// 5006 once the round is paid — its settlement committed (CLAUDE.md rule 19) —, to each zone its own: the round's three cards, the
    /// entries they pay, its string and how the dealer turns the last card, all from its row (<see cref="HacHongRoundRecord.Reveal"/>,
    /// there from the settlement on), the seats with their gold and their win, the pool after it, and what its player got back — stake
    /// included — and its jackpot share apart. The round joins the road.
    /// </summary>
    private async Task TellPaidAsync(HacHongRoundRecord round, DateTimeOffset now, CancellationToken stop)
    {
        var reveal = round.Reveal ?? throw new InvalidOperationException($"Hắc Hồng round {round.Id} is settled and its row shows no result.");
        var returns = await database.BackgroundAsync(token => store.ReadReturnsAsync(round.Id, token), stop);
        var table = await database.BackgroundAsync(token => figures.ReadTableAsync(round.Id, token), stop);

        // The seats' gold AFTER the settlement: the client animates its win from it (GPS:123-137).
        var seats = await ReadSeatsAsync(round.Id, stop);
        var pool = await ReadPoolAsync(stop);

        // Nothing awaited from here.
        _moment = Moment.Paid;
        var watching = figures.Watching(_watchers.Count);
        var told = Volatile.Read(ref _told)!;
        Publish(told with
        {
            History = Appended(told.History, new HacHongPast(round.Counter, reveal.Cards.Cards)),
            Table = table,
            Seats = seats,
            Watching = watching,
            Pool = pool,
        });
        _watchersTold = WatchersSignature(watching);
        var late = Late(now, round.SettledAt ?? round.SettlesAt);
        if (late > ToldLateAfter)
        {
            StaleAll();
            return;
        }

        var paid = Paid(seats, returns);
        var version = Interlocked.Increment(ref _version);
        var staleAfter = Deadline(ToldLateAfter - late);
        var nothing = new Encoded([HacHongFrames.End(EndOf(round, pool, paid, null))]);
        foreach (var watcher in _watchers.Keys)
        {
            watcher.Offer(
                version,
                returns.TryGetValue(watcher.PlayerId, out var returned)
                    ? Encode(watcher.Codec, HacHongFrames.End(EndOf(round, pool, paid, returned)))
                    : nothing.For(watcher.Codec),
                staleAfter: staleAfter);
        }

        metrics.Told("end");
    }

    /// <summary>5022, <see cref="Sweeps"/> before the next round opens: the dealer sweeps the cards away (§6.3; HHC:194-195).</summary>
    private void TellSweep()
    {
        _moment = Moment.Swept;
        OfferAll([HacHongFrames.WaitingForStart()]);
        metrics.Told("sweep");
    }

    /// <summary>
    /// 5020, the seats and the heads, when somebody sat down or left (§6.3; HHC:190-193) — the one moment no 5007 carries, because it
    /// happens between two rounds as well. No money and no bet is in it.
    /// </summary>
    private async Task TellSeatsIfTheyChangedAsync(HacHongRoundRecord round, CancellationToken stop)
    {
        var watching = figures.Watching(_watchers.Count);
        var who = WatchersSignature(watching);
        if (who == _watchersTold)
        {
            return;
        }

        var seats = await ReadSeatsAsync(round.IsLive ? round.Id : null, stop);

        // Nothing awaited from here.
        _watchersTold = who;
        var told = Volatile.Read(ref _told)!;
        if (SameSeats(seats, told.Seats) && watching == told.Watching)
        {
            return;
        }

        Publish(told with { Seats = seats, Watching = watching });
        OfferAll([HacHongFrames.TopPlayers(seats, watching)]);
        metrics.Told("seats");
    }

    /// <summary>
    /// A round refunded whole: each player here who bet in it is told why (contract §6.9), kept through any table — no table shows a
    /// refund. Its balance comes by the card socket's 317, as every balance moved.
    /// </summary>
    private async Task TellRefundAsync(HacHongRoundRecord round, CancellationToken stop)
    {
        var bettors = await database.BackgroundAsync(token => store.ReadReturnsAsync(round.Id, token), stop);
        _moment = Moment.Refunded;
        var version = Interlocked.Increment(ref _version);
        var notice = new Encoded([HacHongFrames.Error(HacHongMessages.Voided(round.Counter))]);
        foreach (var watcher in _watchers.Keys.Where(watcher => bettors.ContainsKey(watcher.PlayerId)))
        {
            watcher.Offer(version, notice.For(watcher.Codec), kept: true);
        }

        metrics.Told("refund");
    }

    /// <summary>5006 of a settled round for a zone whose player got <paramref name="returned"/> (null: no bet).</summary>
    private static HacHongEnd EndOf(
        HacHongRoundRecord round, long pool, IReadOnlyList<HacHongSeatPaid> seats, HacHongPlayerReturn? returned) =>
        new(round.Counter, round.Md5, pool, seats, ResultOf(round, pool, returned));

    /// <summary>
    /// A settled round as one zone sees it, from its row's <see cref="HacHongRoundRecord.Reveal"/> alone: the store fills it only once the
    /// round is settled, so nothing here can tell a result before its 5006.
    /// </summary>
    private static HacHongResult ResultOf(HacHongRoundRecord round, long pool, HacHongPlayerReturn? returned)
    {
        var reveal = round.Reveal ?? throw new InvalidOperationException($"Hắc Hồng round {round.Id} shows no result: it is not settled.");
        return new HacHongResult(
            reveal.Cards.Cards,
            reveal.Cards.WinningEntries,
            reveal.ResultText(round.Counter),
            (int)EndGameTypes.Of(reveal.Cards, popped: reveal.Source == ResultSource.Jackpot),
            returned?.Returned ?? 0,
            returned?.JackpotShare ?? 0);
    }

    /// <summary>The seats of a settled round: their gold now and what each got back from it (0 for a seat that did not bet).</summary>
    private static IReadOnlyList<HacHongSeatPaid> Paid(
        IReadOnlyList<HacHongSeat> seats, IReadOnlyDictionary<long, HacHongPlayerReturn> returns) =>
        [.. seats.Select(seat => new HacHongSeatPaid(
            seat.PlayerId, seat.Gold, returns.TryGetValue(seat.PlayerId, out var got) ? got.Returned : 0))];

    /// <summary>The seats the felt shows now, with what each holds in <paramref name="roundId"/> (none between rounds).</summary>
    private Task<IReadOnlyList<HacHongSeat>> ReadSeatsAsync(long? roundId, CancellationToken stop) =>
        database.BackgroundAsync(token => figures.ReadSeatsAsync(roundId, WatchingNow(), token), stop);

    /// <summary>
    /// The players whose zones watch here, by id with their display names and the avatars they picked; <paramref name="asker"/> among them
    /// when given.
    /// </summary>
    private Dictionary<long, (string Name, short? Avatar)> WatchingNow((long PlayerId, string Name, short? Avatar)? asker = null)
    {
        var watching = new Dictionary<long, (string Name, short? Avatar)>();
        if (asker is { } asking)
        {
            watching[asking.PlayerId] = (asking.Name, asking.Avatar);
        }

        foreach (var watcher in _watchers.Keys)
        {
            watching.TryAdd(watcher.PlayerId, (watcher.DisplayName, watcher.AvatarId));
        }

        return watching;
    }

    private static bool SameSeats(IReadOnlyList<HacHongSeat> read, IReadOnlyList<HacHongSeat> told) =>
        read.Count == told.Count && read.Zip(told).All(pair =>
            pair.First.PlayerId == pair.Second.PlayerId && pair.First.Gold == pair.Second.Gold
            && pair.First.Own.SequenceEqual(pair.Second.Own));

    /// <summary>The odd multiplier the watchers' signature mixes with (the golden ratio's 64 bits).</summary>
    private const long Mix = unchecked((long)0x9E37_79B9_7F4A_7C15);

    /// <summary>Who watches here now, in one number: it changes when a zone joins or leaves, and that is what 5020 is told for.</summary>
    private long WatchersSignature(int watching)
    {
        long mixed = watching;
        foreach (var watcher in _watchers.Keys)
        {
            mixed ^= unchecked(watcher.PlayerId * Mix);
        }

        return mixed;
    }

    /// <summary>The paid rounds shown, oldest first, as the database has them: none before its settlement.</summary>
    private async Task<ImmutableArray<HacHongPast>> ReadHistoryAsync(CancellationToken stop)
    {
        var newestFirst = await database.BackgroundAsync(token => store.ReadPaidRoundsAsync(HacHongWire.HistoryShown, token), stop);
        return [.. newestFirst.Reverse().Select(paid => new HacHongPast(paid.Counter, paid.Cards.Cards))];
    }

    /// <summary>
    /// The pool as the table shows it (<see cref="IHacHongRoundStore.ReadShownPoolAsync"/>), the jackpot off too. A pool row missing is a
    /// fault, never shown as 0 (CLAUDE.md rule 20).
    /// </summary>
    private async Task<long> ReadPoolAsync(CancellationToken stop)
    {
        var pool = await database.BackgroundAsync(store.ReadShownPoolAsync, stop);
        return pool ?? throw new InvalidOperationException($"Game {HacHongGame.GameId} has no jackpot pool: V920 inserts it.");
    }

    private static ImmutableArray<HacHongPast> Appended(ImmutableArray<HacHongPast> history, HacHongPast past)
    {
        var added = history.Add(past);
        return added.Length > HacHongWire.HistoryShown ? added.RemoveAt(0) : added;
    }

    private static long Milliseconds(TimeSpan left) => Math.Max(0, (long)left.TotalMilliseconds);

    /// <summary>How late a moment that happened at <paramref name="at"/> is told now: the view's clock plus the step's own time.</summary>
    private TimeSpan Late(DateTimeOffset now, DateTimeOffset at) => now - at + time.GetElapsedTime(_stepAt);

    private void OfferAll(JsonArray[] frames, long staleAfter = HacHongWatcher.Never)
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

    private async Task RetryLaterAsync(HacHongWatcher watcher)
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
    private static JsonObject ChatBody(HacHongChatShown line) =>
        new() { ["u"] = line.PlayerId, ["n"] = line.DisplayName, ["m"] = line.Text };

    private static bool ReadChatBody(JsonNode body, out HacHongChatShown line)
    {
        if (body is JsonObject kept && kept["u"]?.GetValue<long>() is { } writer && kept["n"]?.GetValue<string>() is { } name
            && kept["m"]?.GetValue<string>() is { } words)
        {
            line = new HacHongChatShown(writer, name, words);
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
        Swept,
        Refunded,
    }

    /// <param name="History">The paid rounds shown, oldest first, at most <see cref="HacHongWire.HistoryShown"/>.</param>
    /// <param name="Table">The table's figures of round <paramref name="RoundId"/>, as last told.</param>
    /// <param name="Pool">The jackpot's pool as last read (at the round's open, then once it is paid).</param>
    /// <param name="Seats">The felt's seats as last told, with what each holds in round <paramref name="RoundId"/>.</param>
    /// <param name="Watching">How many the table says are at it (<c>tTU</c>), as last told.</param>
    private sealed record Told(
        long RoundId,
        ImmutableArray<HacHongPast> History,
        HacHongTable Table,
        long Pool,
        IReadOnlyList<HacHongSeat> Seats,
        int Watching);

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
        [LoggerMessage(Level = LogLevel.Warning, Message = "Hac Hong's narration could not read the database: {Reason}; {HeldBack} more such failures since the last line")]
        public static partial void NarrationUnavailable(ILogger logger, string reason, long heldBack);

        [LoggerMessage(Level = LogLevel.Error, Message = "Hac Hong's narration failed; {HeldBack} more such failures since the last line")]
        public static partial void NarrationFailed(ILogger logger, Exception exception, long heldBack);

        [LoggerMessage(Level = LogLevel.Warning, Message = "A Hac Hong table could not be read: {Reason}; {HeldBack} more such failures since the last line")]
        public static partial void TableUnavailable(ILogger logger, string reason, long heldBack);

        [LoggerMessage(Level = LogLevel.Error, Message = "A Hac Hong table could not be read; {HeldBack} more such failures since the last line")]
        public static partial void TableFailed(ILogger logger, Exception exception, long heldBack);
    }
}
