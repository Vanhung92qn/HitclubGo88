using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Net.WebSockets;
using System.Text.Json.Nodes;
using Games.LongTu;
using Platform.GameHost.Games.Bots;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games.LongTu;
using Platform.Infrastructure.Hosting;
using Platform.Protocol.LongTu;
using static Platform.GameHost.Realtime.SocketConnection;

namespace Platform.GameHost.Games.LongTu;

/// <summary>
/// Tells the minigame zones watching Long Tu what happens to its rounds, on EVERY host (docs/cong/go88/HOP-DONG-LONG-TU.md §4, §6): it
/// follows the round as this host reads it (<see cref="LongTuRoundView"/>) and the database — never another host — and offers each moment
/// to the watchers of this host's sockets (<see cref="LongTuWatcher"/>). Client: LTC = T595/LongTuController.ts.
/// </summary>
/// <remarks>
/// <para>A round is told as the client plays it (§4): 15005 as it opens, with the hash it is committed to, the first card of each side and
/// the first turn's quotes; 15024 as each later turn turns its card over, with that turn's quotes; the table's cells every
/// <see cref="BetsTold"/> while they change (15007); to each zone its own 15006 once the settlement has committed; and 15022 when the
/// result has been shown and the table waits.</para>
/// <para>🔴 Nothing of the result — the fourth card of either side, who won, the round's string, its key — before that 15006 (§7): the deal
/// is drawn at the open and lies in the database through the betting, but the store hands a round's cards over only as the database's clock
/// turns them (<see cref="LongTuRoundRecord.TurnedBlue"/>) and its <see cref="LongTuRoundRecord.Reveal"/> only once it is settled, and this
/// narrator builds a result from nothing else. A round refunded tells each of its bettors here, kept through any table.</para>
/// <para>The table's numbers and its players are read in ONE place (<see cref="ILongTuTableFigures"/>; §6.3): the real players, and with
/// the virtual table on its guests beside them (<see cref="LongTuVirtualTable"/>, §8.4). Its chat is the players watching here and, with
/// the table on, its guests (<see cref="LongTuGuestChatter"/>): a line told to every zone here, kept for a joiner (its last <see cref="ChatShown"/>) and across a deploy
/// with the bot settings in the database.</para>
/// <para>A zone joining (15000), or one that fell behind, gets the table as it stands (<see cref="TableAsync"/>). What it tells is published
/// before the version that tells it: a table read at a version shows every moment told up to it, so what waits up to that version is
/// dropped when it is shown. As Tam Hoa's narrator (itself Bát Môn's, itself Bầu Cua Bonus's), of which it is a copy (CLAUDE.md §2).</para>
/// </remarks>
internal sealed partial class LongTuNarrator(
    LongTuRoundView view,
    ILongTuRoundStore store,
    ILongTuTableFigures figures,
    DatabaseWork database,
    RetryJitter jitter,
    TimeProvider time,
    LongTuMetrics metrics,
    ILogger<LongTuNarrator> logger,
    BotChatTails tails) : BackgroundService, IAsyncDisposable
{
    /// <summary>The chat lines a table carries (<c>cH</c>): what the client's chat holds (<c>countShowChat = 30</c>, LTC:203).</summary>
    public const int ChatShown = LongTuWire.ChatShown;

    /// <summary>How often the table's cells are told while they change (§6.3: every second).</summary>
    public static readonly TimeSpan BetsTold = TimeSpan.FromSeconds(1);

    /// <summary>A moment told later than this after it happened is not told: a table is.</summary>
    public static readonly TimeSpan ToldLateAfter = TimeSpan.FromSeconds(1);

    private static readonly TimeSpan RetryPause = TimeSpan.FromSeconds(1);

    private static readonly TimeSpan LogWindow = TimeSpan.FromSeconds(10);

    private readonly ConcurrentDictionary<LongTuWatcher, byte> _watchers = new();

    // A line is told and kept under _chatGate with the version it is told at; a table reads the version and the lines under it together.
    private readonly Lock _chatGate = new();
    private readonly KeptChat<LongTuChatShown> _chat = new(tails, time, LongTuGame.GameId, "", BotChatTails.Keep, ChatBody, ReadChatBody);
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
    private int _turnsTold;
    private bool _waitTold;
    private long _betsToldAt;
    private long _seatsToldAt;
    private long _stepAt;

    /// <summary>The narrator's monotonic clock: the deadlines of the moments it offers.</summary>
    public long Timestamp => time.GetTimestamp();

    /// <summary>The zones watching here.</summary>
    public int Watching => _watchers.Count;

    /// <summary>The paid rounds the table shows, oldest first — what its road says (<see cref="LongTuGuestChatter"/>); empty until read.</summary>
    public ImmutableArray<LongTuPast> Road => Volatile.Read(ref _told)?.History ?? [];

    /// <summary>Work loop of the zone's socket, its 15000: a watcher for the zone from now on, in place of the one it had.</summary>
    public LongTuWatcher Watch(long playerId, string displayName, short? avatarId, IZoneWatches zone)
    {
        ArgumentNullException.ThrowIfNull(zone);
        var watcher = new LongTuWatcher(this, zone, playerId, displayName, avatarId);
        _watchers[watcher] = 0;
        zone.Watch(watcher);
        return watcher;
    }

    /// <summary>A watcher disposed: the zone left, logged out, or watches through another.</summary>
    public void Leave(LongTuWatcher watcher) => _watchers.TryRemove(watcher, out _);

    /// <summary>
    /// The table as it stands, for one zone (15000), in <paramref name="codec"/>. Null when nothing can be shown yet: the first telling
    /// brings the zone its turn. A round in play shows its hash, the cards turned over, the quotes of the turns that have opened and the
    /// zone's own stakes; its result only once it is settled (§7).
    /// </summary>
    public async Task<Outgoing[]?> TableAsync(LongTuWatcher watcher, WebSocketMessageType codec, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(watcher);
        long version;
        IReadOnlyList<LongTuChatShown> chat;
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
        var phase = LongTuPhase.Waiting;
        var remaining = round is null ? 0 : LongTuClock.MillisecondsTo(now, round.EndsAt);
        var turnRemaining = 0L;
        switch (round)
        {
            case { IsLive: true } live:
                // Betting until the settlement, the client locking each turn's last tFD itself (§6.1).
                phase = LongTuPhase.Betting;
                remaining = LongTuClock.MillisecondsTo(now, live.SettlesAt);
                turnRemaining = LongTuClock.MillisecondsTo(now, LongTuClock.TurnEndsAt(live, now));
                break;
            case { Status: LongTuRoundStatus.Settled, Reveal: not null } settled when now < LongTuClock.ShowsUntil(settled):
                phase = LongTuPhase.Result;
                remaining = LongTuClock.MillisecondsTo(now, LongTuClock.ShowsUntil(settled));
                break;
        }

        var betting = phase == LongTuPhase.Waiting
            ? LongTuBetting.Empty
            : await database.BoundedAsync(token => figures.ReadBettingAsync(round!, now, token), cancellationToken);
        LongTuResult? result = null;
        LongTuOwnResult? own = null;
        if (phase == LongTuPhase.Result)
        {
            var returns = await database.BoundedAsync(token => store.ReadReturnsAsync(round!.Id, token), cancellationToken);
            result = ResultOf(round!);
            own = OwnOf(round!, returns.GetValueOrDefault(watcher.PlayerId));
        }

        // The road as told, the round shown in its result phase included: the client pops the last entry at gS 3 (LTC:313) because the
        // 15006 that brought it adds it, so a zone joining after that 15006 would never have it otherwise.
        var snapshot = new LongTuSnapshot(
            round?.Counter ?? 0,
            phase,
            remaining,
            turnRemaining,
            phase == LongTuPhase.Betting ? round!.Md5 : null,
            phase == LongTuPhase.Waiting ? null : new LongTuCards(round!.TurnedBlue, round.TurnedRed),
            QuotesGoneBy(round, phase, now),
            phase == LongTuPhase.Betting ? QuoteOf(round!, LongTuClock.TurnAt(round!, now)) : null,
            betting.Table.Stakes,
            betting.Of(watcher.PlayerId),
            betting.SeatBets,
            told.Seats,
            AtTable(),
            own,
            result,
            told.History,
            chat);
        watcher.Shown(version);
        return Encode(codec, LongTuFrames.Snapshot(snapshot));
    }

    /// <summary>
    /// Everyone at the table — every player watching here, once, the asker among them —, the richest first (15016, §6.7), as the table's
    /// figures have them. The client says "nobody is here" when the list holds one or none, so the asker is always in it.
    /// </summary>
    public async Task<IReadOnlyList<LongTuSeat>> PlayersAsync(
        long askerId, string askerName, short? askerAvatar, CancellationToken cancellationToken)
    {
        var watching = new Dictionary<long, (string Name, short? Avatar)> { [askerId] = (askerName, askerAvatar) };
        foreach (var watcher in _watchers.Keys)
        {
            watching.TryAdd(watcher.PlayerId, (watcher.DisplayName, watcher.AvatarId));
        }

        return await figures.ReadSeatsAsync(watching, view.Current, view.DatabaseNow ?? time.GetUtcNow(), cancellationToken);
    }

    /// <summary>
    /// A chat line of the table (<see cref="LongTuChatCommand"/>), told under its writer's id and name to every zone watching here — its
    /// writer's too: the client shows a line only when it comes back (LTC:369-385). Any thread. Kept for a joiner's table and across a
    /// deploy; told nowhere else.
    /// </summary>
    public void TellChat(long writerId, string displayName, string line)
    {
        var shown = new LongTuChatShown(writerId, displayName, line);
        var encoded = new Encoded([LongTuFrames.Chat(shown)]);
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
    public void RetryTable(LongTuWatcher watcher)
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
        _supervised = BackgroundLoops.SuperviseAsync("Long Tu's narrator", stop, _loop);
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
            // No round yet: a table can still be shown (the chat and the seats) once the seats were read.
            if (Volatile.Read(ref _told) is null)
            {
                Publish(new Told(0, [], LongTuBetting.Empty, await ReadSeatsAsync(stop)));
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
            case LongTuRoundStatus.Open:
                if (_moment == Moment.Waiting)
                {
                    TellStart(round, now);
                }

                if (_moment == Moment.Started)
                {
                    TellTurns(round, now);
                    if (now < round.ClosesAt && time.GetElapsedTime(_betsToldAt) >= BetsTold)
                    {
                        await TellBetsAsync(round, stop);
                    }
                }

                break;

            case LongTuRoundStatus.Closed or LongTuRoundStatus.Settled:
                if (_moment == Moment.Started)
                {
                    // The bets of its last moments: the cells the table shows hold every bet. Nothing else is told at the close.
                    await TellBetsAsync(round, stop);
                    _moment = Moment.Closed;
                }

                if (round.Status == LongTuRoundStatus.Settled && _moment == Moment.Closed)
                {
                    await TellPaidAsync(round, now, stop);
                }

                break;

            case LongTuRoundStatus.Voided:
                if (_moment < Moment.Refunded)
                {
                    await TellRefundAsync(round, stop);
                }

                break;

            // Voiding: the bets are frozen and the refund comes; nothing to tell yet.
        }

        if (_moment is Moment.Paid or Moment.Refunded && !_waitTold && now >= LongTuClock.ShowsUntil(round))
        {
            TellWaiting(round, now);
        }

        if (time.GetElapsedTime(_seatsToldAt) >= BetsTold)
        {
            await TellSeatsAsync(stop);
        }
    }

    /// <summary>
    /// Who is at the table, read every <see cref="BetsTold"/> whatever the round is doing: 15020 when somebody JOINED or LEFT (§6.8). A
    /// player's gold moves every round, so it alone never sends a frame — the 15007 and the 15000 that follow carry it.
    /// </summary>
    private async Task TellSeatsAsync(CancellationToken stop)
    {
        _seatsToldAt = time.GetTimestamp();
        var seats = await ReadSeatsAsync(stop);

        // Nothing awaited from here.
        var told = Volatile.Read(ref _told)!;
        var same = seats.Select(seat => seat.PlayerId).SequenceEqual(told.Seats.Select(seat => seat.PlayerId));
        Publish(told with { Seats = seats });
        if (!same)
        {
            OfferAll([LongTuFrames.Seats(seats, seats.Length)]);
        }
    }

    /// <summary>
    /// A round this narrator has not followed yet: the road and the seats read again; unless the round before was told to its end and this
    /// one is open, every zone gets the table as it stands. A round before refunded between two reads is told first: the driver opens the
    /// next round the moment it voids one, so the view seldom finds a round Voided — its bettors are told why all the same (§6.9).
    /// </summary>
    private async Task NewRoundAsync(LongTuRoundRecord round, CancellationToken stop)
    {
        var first = _roundId == 0;
        var before = _roundId;
        if (!first && _moment < Moment.Paid
            && await database.BackgroundAsync(token => store.ReadRoundAsync(before, token), stop) is { Status: LongTuRoundStatus.Voided } refunded)
        {
            await TellRefundAsync(refunded, stop);
        }

        var previous = _moment;
        var history = await ReadHistoryAsync(stop);
        var seats = await ReadSeatsAsync(stop);

        // Nothing awaited from here.
        _roundId = round.Id;
        _betsToldAt = 0;
        _turnsTold = 0;
        _waitTold = false;
        Publish(new Told(round.Id, history, LongTuBetting.Empty, seats));
        if (first || previous is not (Moment.Paid or Moment.Refunded) || round.Status != LongTuRoundStatus.Open)
        {
            // First seen mid-way, or something of the round before went untold: a table shows it all.
            _moment = MomentOf(round);
            _turnsTold = round.Turned;
            StaleAll();
            return;
        }

        _moment = Moment.Waiting;
    }

    /// <summary>What of <paramref name="round"/> had happened, for a narrator that saw none of it.</summary>
    private static Moment MomentOf(LongTuRoundRecord round) => round.Status switch
    {
        LongTuRoundStatus.Open or LongTuRoundStatus.Voiding => Moment.Started,
        LongTuRoundStatus.Closed => Moment.Closed,
        LongTuRoundStatus.Settled => Moment.Paid,
        _ => Moment.Refunded,
    };

    /// <summary>
    /// 15005 as the round opens: its hash, the first card of each side and the first turn's quotes. Unless seen too late to count down
    /// with, or already past its first turn — a table then, which shows the cards and the quotes as they stand.
    /// </summary>
    private void TellStart(LongTuRoundRecord round, DateTimeOffset now)
    {
        _moment = Moment.Started;
        _betsToldAt = time.GetTimestamp();
        _turnsTold = round.Turned;
        var late = Late(now, round.OpensAt);
        if (late > ToldLateAfter || now >= round.ClosesAt || round.Turned != 1)
        {
            StaleAll();
            return;
        }

        OfferAll(
            [LongTuFrames.Start(round.Counter, round.Md5, CardsOf(round), QuoteOf(round, 0))],
            staleAfter: Deadline(ToldLateAfter - late));
    }

    /// <summary>
    /// 15024 for each turn whose card the database's clock has turned over since the last telling (§6.4): the cards face up and that
    /// turn's quotes. Seen too late to count down with — a turn is 15 s — a table shows them instead.
    /// </summary>
    private void TellTurns(LongTuRoundRecord round, DateTimeOffset now)
    {
        while (round.Turned > _turnsTold)
        {
            var turn = _turnsTold;
            _turnsTold++;
            var late = Late(now, round.OpensAt + (LongTuClock.Span(round) * turn));
            if (late > ToldLateAfter)
            {
                _turnsTold = round.Turned;
                StaleAll();
                return;
            }

            // The cards of the turns up to this one: a card the clock has not turned over is in no read (§7).
            OfferAll(
                [LongTuFrames.NextTurn(CardsOf(round, turn + 1), QuoteOf(round, turn))],
                staleAfter: Deadline(ToldLateAfter - late));
        }
    }

    /// <summary>15007, the table's cells, its players' bets and its seats — when any of them changed since the last telling (§6.3).</summary>
    private async Task TellBetsAsync(LongTuRoundRecord round, CancellationToken stop)
    {
        _betsToldAt = time.GetTimestamp();
        var now = view.DatabaseNow ?? time.GetUtcNow();
        var read = await database.BackgroundAsync(token => figures.ReadBettingAsync(round, now, token), stop);

        // Nothing awaited from here.
        var told = Volatile.Read(ref _told)!;
        if (read.Table.Stakes.SequenceEqual(told.Betting.Table.Stakes))
        {
            return;
        }

        Publish(told with { Betting = read });
        OfferAll([LongTuFrames.UpdateBetting(read.Table.Stakes, read.SeatBets, told.Seats, told.Seats.Length)]);
    }

    /// <summary>
    /// 15006 once the round is paid — its settlement committed (CLAUDE.md rule 19) —, to each zone its own: all four cards of each side and
    /// the result from its row (<see cref="LongTuRoundRecord.Reveal"/>, there from the settlement on), and what its player got back, stake
    /// included. The round joins the road.
    /// </summary>
    private async Task TellPaidAsync(LongTuRoundRecord round, DateTimeOffset now, CancellationToken stop)
    {
        var reveal = round.Reveal ?? throw new InvalidOperationException($"Long Tu round {round.Id} is settled and its row shows no result.");
        var returns = await database.BackgroundAsync(token => store.ReadReturnsAsync(round.Id, token), stop);

        // Nothing awaited from here.
        _moment = Moment.Paid;
        var told = Volatile.Read(ref _told)!;
        Publish(told with { History = Appended(told.History, PastOf(round, reveal)) });
        var late = Late(now, round.SettledAt ?? round.SettlesAt);
        if (late > ToldLateAfter)
        {
            StaleAll();
            return;
        }

        var version = Interlocked.Increment(ref _version);
        var staleAfter = Deadline(ToldLateAfter - late);
        var cards = CardsOf(round);
        var result = ResultOf(round);
        var nothing = new Encoded([LongTuFrames.End(round.Counter, cards, result, OwnOf(round, null))]);
        foreach (var watcher in _watchers.Keys)
        {
            watcher.Offer(
                version,
                returns.TryGetValue(watcher.PlayerId, out var returned)
                    ? Encode(watcher.Codec, LongTuFrames.End(round.Counter, cards, result, OwnOf(round, returned)))
                    : nothing.For(watcher.Codec),
                staleAfter: staleAfter);
        }
    }

    /// <summary>
    /// 15022 once the result has been shown: the table waits, and the client counts down to the next round. Told late it is told all the
    /// same — its <c>tfS</c> is what is left from here, and a zone with none left reads 0.
    /// </summary>
    private void TellWaiting(LongTuRoundRecord round, DateTimeOffset now)
    {
        _waitTold = true;
        OfferAll([LongTuFrames.Waiting(LongTuClock.MillisecondsTo(now, round.EndsAt))]);
    }

    /// <summary>
    /// A round refunded whole: each player here who bet in it is told why (contract §6.9), kept through any table — no table shows a refund.
    /// Its balance comes by the card socket's 317, as every balance moved.
    /// </summary>
    private async Task TellRefundAsync(LongTuRoundRecord round, CancellationToken stop)
    {
        var bettors = await database.BackgroundAsync(token => store.ReadReturnsAsync(round.Id, token), stop);
        _moment = Moment.Refunded;
        var version = Interlocked.Increment(ref _version);
        var notice = new Encoded([LongTuFrames.Error(LongTuMessages.Voided(round.Counter))]);
        foreach (var watcher in _watchers.Keys.Where(watcher => bettors.ContainsKey(watcher.PlayerId)))
        {
            watcher.Offer(version, notice.For(watcher.Codec), kept: true);
        }
    }

    /// <summary>
    /// A settled round's result, the same for every zone, from its row's <see cref="LongTuRoundRecord.Reveal"/> and the cards it shows
    /// alone: the store fills both only once the round is settled, so nothing here can tell a result before its 15006. The scores are the
    /// SHOWN cards' — a steered round shows other cards than it dealt, and the string names the dealt ones (§7).
    /// </summary>
    private static LongTuResult ResultOf(LongTuRoundRecord round)
    {
        var reveal = round.Reveal ?? throw new InvalidOperationException($"Long Tu round {round.Id} shows no result: it is not settled.");
        return new LongTuResult(
            (int)reveal.Result,
            Deck.ScoreOf(round.TurnedBlue),
            Deck.ScoreOf(round.TurnedRed),
            reveal.ResultText(round.Counter));
    }

    /// <summary>What one zone's player got back (null: it did not bet), and the cells that won — the winning side's three, none on a draw.</summary>
    private static LongTuOwnResult OwnOf(LongTuRoundRecord round, LongTuPlayerReturn? returned)
    {
        var reveal = round.Reveal ?? throw new InvalidOperationException($"Long Tu round {round.Id} shows no result: it is not settled.");
        if (reveal.Result == RoundOutcome.Draw)
        {
            return new LongTuOwnResult(returned?.Returned ?? 0, []);
        }

        var side = reveal.Result == RoundOutcome.Blue ? BetSide.Blue : BetSide.Red;
        return new LongTuOwnResult(
            returned?.Returned ?? 0,
            [.. Enumerable.Range(0, RoundRules.Turns).Select(turn => Cells.EidOf(turn, side))]);
    }

    /// <summary>The round on the road: who won and each side's cards as scores (LTS:24-44).</summary>
    private static LongTuPast PastOf(LongTuRoundRecord round, LongTuReveal reveal) => new(
        round.Counter,
        (int)reveal.Result,
        [.. round.TurnedBlue.Select(Deck.ScoreOf)],
        [.. round.TurnedRed.Select(Deck.ScoreOf)]);

    /// <summary>The cards face up, all of them.</summary>
    private static LongTuCards CardsOf(LongTuRoundRecord round) => new(round.TurnedBlue, round.TurnedRed);

    /// <summary>The first <paramref name="turned"/> cards of each side: what a turn's frame shows, never more.</summary>
    private static LongTuCards CardsOf(LongTuRoundRecord round, int turned) =>
        new([.. round.TurnedBlue.Take(turned)], [.. round.TurnedRed.Take(turned)]);

    /// <summary>A turn's two quotes as the wire carries them, from the quotes the round published when it opened.</summary>
    private static LongTuQuote QuoteOf(LongTuRoundRecord round, int turn)
    {
        var quote = round.Quotes[turn];
        return new LongTuQuote(turn, quote.BlueHundredths, quote.RedHundredths);
    }

    /// <summary>
    /// <c>pBs</c>: the quotes of the turns GONE BY — as many as the running turn's number while betting, all three once the round's result
    /// is shown, none while the table waits. A quote is counted on the cards that are face up when its turn opens, so one of a turn that
    /// has not opened would tell of cards nobody has seen (§7).
    /// </summary>
    private static IReadOnlyList<LongTuQuote> QuotesGoneBy(LongTuRoundRecord? round, LongTuPhase phase, DateTimeOffset now) => phase switch
    {
        LongTuPhase.Betting => [.. Enumerable.Range(0, LongTuClock.TurnAt(round!, now)).Select(turn => QuoteOf(round!, turn))],
        LongTuPhase.Result => [.. Enumerable.Range(0, RoundRules.Turns).Select(turn => QuoteOf(round!, turn))],
        _ => [],
    };

    /// <summary>The paid rounds shown, oldest first, as the database has them: none before its settlement.</summary>
    private async Task<ImmutableArray<LongTuPast>> ReadHistoryAsync(CancellationToken stop)
    {
        var newestFirst = await database.BackgroundAsync(token => store.ReadPaidRoundsAsync(LongTuWire.HistoryShown, token), stop);
        return [.. newestFirst.Reverse().Select(paid => new LongTuPast(paid.Counter, (int)paid.Result, paid.BlueScores, paid.RedScores))];
    }

    /// <summary>
    /// How many are at the table (<c>tTU</c>): the players whose zones watch the game here, counted once each, the asker among them — a
    /// zone that has just subscribed is one of them before any seat is read again, so its own table never says there is nobody
    /// (the client shows one less, <c>setTotalUser</c> LTC:796-800). The seats told beside it (<c>tPs</c>) carry the gold a read brought,
    /// so they can be a second behind this count.
    /// </summary>
    private int AtTable() =>
        _watchers.Keys.Select(watcher => watcher.PlayerId).Distinct().Count()
        + figures.GuestsAt(view.Current, view.DatabaseNow ?? time.GetUtcNow());

    /// <summary>
    /// Who is at the table: the players whose zones watch the game here, as the table's figures have them. NOT through the database's
    /// door — the balances behind it hold their own permits, and a read waiting inside one for another is how a pool locks itself
    /// (CLAUDE.md §4).
    /// </summary>
    private async Task<ImmutableArray<LongTuSeat>> ReadSeatsAsync(CancellationToken stop)
    {
        var watching = new Dictionary<long, (string Name, short? Avatar)>();
        foreach (var watcher in _watchers.Keys)
        {
            watching.TryAdd(watcher.PlayerId, (watcher.DisplayName, watcher.AvatarId));
        }

        return [.. await figures.ReadSeatsAsync(watching, view.Current, view.DatabaseNow ?? time.GetUtcNow(), stop)];
    }

    private static ImmutableArray<LongTuPast> Appended(ImmutableArray<LongTuPast> history, LongTuPast past)
    {
        var added = history.Add(past);
        return added.Length > LongTuWire.HistoryShown ? added.RemoveAt(0) : added;
    }

    /// <summary>How late a moment that happened at <paramref name="at"/> is told now: the view's clock plus the step's own time.</summary>
    private TimeSpan Late(DateTimeOffset now, DateTimeOffset at) => now - at + time.GetElapsedTime(_stepAt);

    private void OfferAll(JsonArray[] frames, long staleAfter = LongTuWatcher.Never)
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

    private async Task RetryLaterAsync(LongTuWatcher watcher)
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
    private static JsonObject ChatBody(LongTuChatShown line) =>
        new() { ["u"] = line.PlayerId, ["n"] = line.DisplayName, ["m"] = line.Text };

    private static bool ReadChatBody(JsonNode body, out LongTuChatShown line)
    {
        if (body is JsonObject kept && kept["u"]?.GetValue<long>() is { } writer && kept["n"]?.GetValue<string>() is { } name
            && kept["m"]?.GetValue<string>() is { } words)
        {
            line = new LongTuChatShown(writer, name, words);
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

    /// <param name="History">The paid rounds shown, oldest first, at most <see cref="LongTuWire.HistoryShown"/>.</param>
    /// <param name="Betting">What the table holds in round <paramref name="RoundId"/>, as last told.</param>
    /// <param name="Seats">Who is at the table, as last read.</param>
    private sealed record Told(
        long RoundId, ImmutableArray<LongTuPast> History, LongTuBetting Betting, ImmutableArray<LongTuSeat> Seats);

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
        [LoggerMessage(Level = LogLevel.Warning, Message = "Long Tu's narration could not read the database: {Reason}; {HeldBack} more such failures since the last line")]
        public static partial void NarrationUnavailable(ILogger logger, string reason, long heldBack);

        [LoggerMessage(Level = LogLevel.Error, Message = "Long Tu's narration failed; {HeldBack} more such failures since the last line")]
        public static partial void NarrationFailed(ILogger logger, Exception exception, long heldBack);

        [LoggerMessage(Level = LogLevel.Warning, Message = "A Long Tu table could not be read: {Reason}; {HeldBack} more such failures since the last line")]
        public static partial void TableUnavailable(ILogger logger, string reason, long heldBack);

        [LoggerMessage(Level = LogLevel.Error, Message = "A Long Tu table could not be read; {HeldBack} more such failures since the last line")]
        public static partial void TableFailed(ILogger logger, Exception exception, long heldBack);
    }
}
