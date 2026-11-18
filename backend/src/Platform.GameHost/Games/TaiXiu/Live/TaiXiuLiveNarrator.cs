using System.Collections.Concurrent;
using System.Net.WebSockets;
using System.Text.Json.Nodes;
using Games.TaiXiu.Live;
using Platform.GameHost.Games.Live.Chat;
using Platform.GameHost.Games.Live.Shell;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games.Live.Chat;
using Platform.Infrastructure.Games.Live.Money;
using Platform.Infrastructure.Games.TaiXiu.Live;
using Platform.Protocol.TaiXiu.Live;
using static Platform.GameHost.Realtime.SocketConnection;

namespace Platform.GameHost.Games.TaiXiu.Live;

/// <summary>
/// Tells the zones watching Tài Xỉu Live what happens at its table, on EVERY host (docs/THIET-KE-TAI-XIU-LIVE.md §4.3): it follows the table as
/// this host's core reads it (<see cref="ILiveBetDesk.WaitForChangeAsync"/>: the Dealer's newest round, ours on it, our players' totals, the
/// last results) and offers each moment to the watchers of this host's sockets (<see cref="TaiXiuLiveWatcher"/>) — a new round (1955), the
/// totals (1957), the result (1956, each player's own line read after the COMMIT that paid it), a refund (1964), the room (1967) — and the
/// room's chat (1958), its players' lines and its guests'.
/// </summary>
/// <remarks>
/// What a 1950 shows is what was TOLD (<see cref="Told"/>: a version and the table it told, swapped whole): a moment told at version V and a
/// table shown at V never both reach a zone, so no result enters the client's road twice and no 1955 clears what the zone bet. A round's
/// result is told once ours on it has ended (settled or refunded), or <see cref="FinishGrace"/> after the Dealer's, whichever is first.
/// The table is our own (§14; the owner, 2026-11-13): beside our players, the virtual table's guests (<see cref="TaiXiuLiveVirtualTable"/>) —
/// told how long our round has been open, never its result: their bets come into the totals and the room's count before our close, and they
/// are paid only after the result frame told the dice.
/// </remarks>
internal sealed partial class TaiXiuLiveNarrator(
    ILiveBetDesk desk,
    DatabaseWork database,
    BalanceReader balances,
    RetryJitter jitter,
    TimeProvider time,
    ILivestreamChat chat,
    LiveJackpotStore jackpots,
    TaiXiuLiveCrowd crowd,
    TaiXiuLiveCrowdStore crowdStore,
    TaiXiuLiveVirtualTable guests,
    TaiXiuLiveBotChatter chatter,
    ILogger<TaiXiuLiveNarrator> logger) : BackgroundService, ILivestreamChatListener
{
    /// <summary>Tài Xỉu Live's game id.</summary>
    internal const short GameId = TaiXiuLiveRules.Gid;

    /// <summary>The longest the narrator sleeps when the table does not change: what is due by the clock (a start, a result) is told by then.</summary>
    public static readonly TimeSpan Tick = TimeSpan.FromMilliseconds(250);

    /// <summary>
    /// How long a new Dealer round waits for ours before its start is told without it (ours opened late, or the switch is closed): longer than
    /// the driver's turn (1 s) and the table's read (500 ms) together. Ours opening after that is told again (<see cref="_startedBare"/>).
    /// </summary>
    public static readonly TimeSpan StartGrace = TimeSpan.FromSeconds(3);

    /// <summary>How long a Dealer's result waits for ours to end before it is told without our money.</summary>
    public static readonly TimeSpan FinishGrace = TimeSpan.FromSeconds(10);

    /// <summary>How often the totals may be told again while bets come.</summary>
    public static readonly TimeSpan TotalsEvery = TimeSpan.FromMilliseconds(500);

    /// <summary>How often the room's count may be told again when it changes.</summary>
    public static readonly TimeSpan RoomEvery = TimeSpan.FromSeconds(5);

    private static readonly TimeSpan RetryPause = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan LogWindow = TimeSpan.FromSeconds(10);
    private static readonly IReadOnlyDictionary<short, long> NoStakes = new Dictionary<short, long>();

    private readonly ConcurrentDictionary<TaiXiuLiveWatcher, byte> _watchers = new();
    private readonly ConcurrentQueue<(TaiXiuLiveWatcher Watcher, long RoundId)> _owed = new();
    private readonly LogThrottle _failures = new(time, LogWindow);
    private readonly LogThrottle _tableFailures = new(time, LogWindow);
    private readonly LogThrottle _chatFailures = new(time, LogWindow);

    // What tables show: swapped whole, its version first.
    private Told? _told;
    private long _version;

    // The narration loop's own.
    private long _viewVersion;
    private long _session;
    private bool _started;

    // The start was told while no round of ours took bets (countdown 0): told again, once, when ours opens — nobody could bet before.
    private bool _startedBare;
    private bool _finished;
    private long _sessionSeenAt;
    private long _resultSeenAt;
    private long _refundTold;
    private long _totalsToldAt;
    private IReadOnlyList<TaiXiuLiveGateTotal>? _totalsTold;
    private long _roomTold = -1;
    private long _roomToldAt;
    private long _guestRound;
    private long _rosterReadAt;

    /// <summary>How many are in the room on this host: its different players, and the virtual table's guests.</summary>
    public long InRoom => _watchers.Keys.Select(watcher => watcher.PlayerId).Distinct().LongCount() + guests.InRoom;

    /// <summary>The table as last told, or null before the first telling: what the commands answer from (the analytics' results).</summary>
    public Told? LastTold => Volatile.Read(ref _told);

    /// <summary>Work loop of the zone's socket, its 1950: a watcher for the zone from now on, in place of the one it had.</summary>
    public TaiXiuLiveWatcher Watch(long playerId, string displayName, IZoneWatches zone)
    {
        ArgumentNullException.ThrowIfNull(zone);
        var watcher = new TaiXiuLiveWatcher(this, zone, playerId, displayName);
        _watchers[watcher] = 0;
        zone.Watch(watcher);
        return watcher;
    }

    /// <summary>A watcher disposed: the zone left, logged out, or watches through another.</summary>
    public void Leave(TaiXiuLiveWatcher watcher) => _watchers.TryRemove(watcher, out _);

    /// <summary>
    /// A bet of this zone whose outcome nobody knows (§4.6, the core's <c>MayBeTaken</c>): at the narrator's next turn, what the database holds
    /// of the player on that round, and its gold, go to the zone as a 1952 — the truth, never a guess, never a resend.
    /// </summary>
    public void Owe(IZoneWatches? zone, long roundId)
    {
        if (zone?.Watching(TaiXiuLiveWire.Plugin) is TaiXiuLiveWatcher watcher)
        {
            _owed.Enqueue((watcher, roundId));
        }
    }

    /// <summary>
    /// The table as told, for one zone (1950), with what the zone's player holds on our round read now, the guests' totals beside our players',
    /// and the room's count; null before the first telling: the first one brings the zone its turn.
    /// </summary>
    public async Task<Outgoing[]?> TableAsync(TaiXiuLiveWatcher watcher, WebSocketMessageType codec, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(watcher);
        if (Volatile.Read(ref _told) is not { } told)
        {
            return null;
        }

        var round = TaiXiuLiveNarration.RoundOf(told.View.Table);
        var own = round is null
            ? NoStakes
            : (await database.BoundedAsync(token => desk.StandingAsync(round.Id, watcher.PlayerId, token), cancellationToken)).Stakes;
        // The meter: the jackpot Sunwin's newest round opened with (live-core-4), left out while none is known.
        var table = TaiXiuLiveNarration.TableOf(told.View.Table, told.View.Results, told.ResultTold, own, time.GetUtcNow(), jackpot: told.View.Table.Dealer?.JackpotAmount);
        if (round is not null)
        {
            table = table with { Gates = TaiXiuLiveVirtualTable.Merged(table.Gates, guests.TotalsOf(round.Id)) };
        }

        watcher.Shown(told.Version);
        return Encode(codec, TaiXiuLiveFrames.Table(table), TaiXiuLiveFrames.UserCount(false, InRoom));
    }

    /// <summary>
    /// The room's chat (§12; the core's room, live-core-3): a line it kept — a player's of any host, a tip's — or a line of this host's guests,
    /// told to every zone watching here, its writer's too: the client shows a line only when it comes back. On the chat's pump: never blocks,
    /// never throws. 🔴 A Dealer's chat view puts the name and the line into a rich text unescaped (TXLiveStreamChatItem.ts:106-110): no line
    /// is told with a tag's brackets (<see cref="TaiXiuLiveNarration.ChatLineOf"/>).
    /// </summary>
    public void Heard(LivestreamChatLine line)
    {
        try
        {
            var encoded = new Encoded([TaiXiuLiveFrames.Chat(TaiXiuLiveNarration.ChatLineOf(line, LastTold?.View.Table.Dealer?.DealerName))]);
            foreach (var watcher in _watchers.Keys)
            {
                watcher.OfferAside(encoded.For(watcher.Codec));
            }
        }
        catch (Exception ex)
        {
            if (_chatFailures.TryWrite(out var heldBack))
            {
                Log.ChatNotTold(logger, ex, heldBack);
            }
        }
    }

    /// <summary>A zone that watches already and asks for the table again: its next turn is a table, of what was told.</summary>
    public void Refresh(IZoneWatches? zone)
    {
        if (zone?.Watching(TaiXiuLiveWire.Plugin) is TaiXiuLiveWatcher watcher)
        {
            // The version told, never one ahead of it: a table shows what was told, and one ahead would leave the zone waiting for another.
            watcher.Stale(ToldVersion());
        }
    }

    public void FellBehind() => Log.FellBehind(logger);

    public void TableFailed(Exception exception)
    {
        if (_tableFailures.TryWrite(out var heldBack))
        {
            Log.TableFailed(logger, exception, heldBack);
        }
    }

    /// <summary>A zone's table could not be read: its turn comes again after a pause, once at a time.</summary>
    public void RetryTable(TaiXiuLiveWatcher watcher)
    {
        if (watcher.TryBeginRetry())
        {
            _ = RetryLaterAsync(watcher);
        }
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (crowd.Nameless)
        {
            Log.Nameless(logger, GameId);
        }

        // The room's lines, as long as the narrator runs: the zones here are told each one (Heard).
        using var listening = chat.Listen(GameId, this);
        while (!stoppingToken.IsCancellationRequested)
        {
            LiveTableView? view = null;
            try
            {
                view = desk.TableOf(GameId);
                if (view is not null)
                {
                    await NarrateAsync(view, stoppingToken);
                    _viewVersion = view.Version;
                }

                await TellOwedAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                // Told nothing more this turn: the next one tries again from where this one stood.
                if (_failures.TryWrite(out var heldBack))
                {
                    Log.NarrationFailed(logger, ex, heldBack);
                }
            }

            try
            {
                var tick = Task.Delay(Tick, time, stoppingToken);
                await (view is null ? tick : Task.WhenAny(desk.WaitForChangeAsync(GameId, _viewVersion, stoppingToken), tick));
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }

    /// <summary>One look at the table: what is due since the last is told, in order.</summary>
    internal async Task NarrateAsync(LiveTableView view, CancellationToken stop)
    {
        var table = view.Table;
        var now = time.GetUtcNow();
        if (table.Dealer is not { } dealer)
        {
            PublishIfNew(view);
            return;
        }

        // The guests speak to the Dealer at the table now by its name.
        chatter.SeeDealer(dealer.DealerName);
        var round = TaiXiuLiveNarration.RoundOf(table);
        if (dealer.SessionId != _session)
        {
            if (_session == 0)
            {
                // The first Dealer round this host sees: every zone gets a table of it. Under way — ours takes bets, or the result is out —
                // nothing of it is told again as news, the guests' bets so far neither, caught up without a word. Ours not open yet: nobody
                // could bet, and its start is told as any round's (1955) once ours opens — or the zones would sit out the round on a
                // countdown of 0 (a host that just started, a table that had no round yet).
                _session = dealer.SessionId;
                _started = dealer.ResultIn || TaiXiuLiveNarration.TakesBets(table, now);
                _finished = dealer.ResultIn;
                _sessionSeenAt = time.GetTimestamp();
                await FollowGuestsAsync(round, now, tell: false, stop);
                StaleAll(Publish(view));
                if (_started)
                {
                    return;
                }
            }
            else
            {
                if (!_finished)
                {
                    // The last round's result was not told — the Dealer moved on first: it goes now, from the results, before the new round.
                    await TellPreviousResultAsync(view, stop);
                }

                _session = dealer.SessionId;
                _started = false;
                _startedBare = false;
                _finished = false;
                _sessionSeenAt = time.GetTimestamp();
                _resultSeenAt = 0;
                _totalsTold = null;
            }
        }

        await FollowGuestsAsync(round, now, tell: true, stop);
        var takesBets = TaiXiuLiveNarration.TakesBets(table, now);
        if (!dealer.ResultIn && (!_started ? takesBets || time.GetElapsedTime(_sessionSeenAt) >= StartGrace : _startedBare && takesBets))
        {
            _started = true;
            _startedBare = !takesBets;
            var countdown = takesBets ? TaiXiuLiveNarration.CountdownOf(round!.DealerClosesAt, now) : 0;
            TellAll(view, [TaiXiuLiveFrames.StartGame(dealer.SessionId, TaiXiuLiveNarration.StartOf(table, now), countdown, dealer.DealerName, dealer.JackpotAmount ?? 0)]);
        }
        else if (dealer.ResultIn)
        {
            _started = true;
            _startedBare = false;
        }

        // While ours takes bets, and once more after its close: the guests' last bets, all put down before it, caught up.
        if (_started && !_finished && !dealer.ResultIn && round is { Status: LiveBetRoundStatus.Open or LiveBetRoundStatus.Closed })
        {
            TellTotals(view, round);
        }

        if (!_finished && dealer.ResultIn)
        {
            _resultSeenAt = _resultSeenAt == 0 ? time.GetTimestamp() : _resultSeenAt;
            if (round is null or { Status: LiveBetRoundStatus.Settled or LiveBetRoundStatus.Voided } || time.GetElapsedTime(_resultSeenAt) >= FinishGrace)
            {
                _finished = true;
                await TellFinishAsync(view, dealer.SessionId, dealer.ResultRaw, dealer.DealerName, TaiXiuLiveNarration.StartOf(table, now), round, stop);
            }
        }

        // A refund of our newest round, whatever Dealer round is newest: told to its bettors once.
        if (table.Round is { Status: LiveBetRoundStatus.Voided } voided && voided.Id != _refundTold)
        {
            _refundTold = voided.Id;
            await TellRefundAsync(view, voided, stop);
        }

        TellGuestChat();
        TellRoom(view);
        PublishIfNew(view);
    }

    /// <summary>
    /// The virtual table follows our round on the newest Dealer round: a round of ours not seen yet seats its guests (the crowd's names read
    /// again when due; a read that fails leaves the last ones), then their bets come due by the clock, never past our close — a few call their
    /// gate, only while ours takes bets and <paramref name="tell"/> says so. Nothing while the table is off.
    /// </summary>
    private async Task FollowGuestsAsync(LiveBetRoundRecord? round, DateTimeOffset now, bool tell, CancellationToken stop)
    {
        if (!guests.Enabled || round is null)
        {
            return;
        }

        if (round.Id != _guestRound)
        {
            _guestRound = round.Id;
            await ReadRosterIfDueAsync(stop);
            guests.Begin(round.Id, round.SessionId, round.ClosesAt - round.OpensAt, crowd.GuestsAt(round.OpensAt));
        }

        var open = (now < round.ClosesAt ? now : round.ClosesAt) - round.OpensAt;
        var placed = guests.Advance(round.Id, (long)Math.Max(0, open.TotalMilliseconds));
        if (tell && placed.Count > 0 && round.Status == LiveBetRoundStatus.Open)
        {
            chatter.Placed(round.SessionId, placed);
        }
    }

    private async Task ReadRosterIfDueAsync(CancellationToken stop)
    {
        if (crowd.KnowsAny && _rosterReadAt != 0 && time.GetElapsedTime(_rosterReadAt) < TaiXiuLiveCrowd.RosterEvery)
        {
            return;
        }

        try
        {
            crowd.Know(await database.BackgroundAsync(crowdStore.ReadCrowdNamesAsync, stop));
            _rosterReadAt = time.GetTimestamp();
        }
        catch (Exception ex) when (!stop.IsCancellationRequested)
        {
            Log.RosterUnread(logger, DatabaseWork.Describe(ex));
        }
    }

    /// <summary>What the guests say now: told by the room to this host's zones as a player's line is, and kept in this host's memory only (live-core-3 §2.7).</summary>
    private void TellGuestChat()
    {
        if (!chatter.Enabled)
        {
            return;
        }

        var lines = chatter.Tick(_session, guests.Guests);
        if (!chatter.Talks(() => !_watchers.IsEmpty))
        {
            // The bot settings say not to talk to nobody, and nobody watches here: what came due is said to nobody — not told, not kept.
            return;
        }

        foreach (var line in lines)
        {
            try
            {
                // A guest's tip is the room's own look (t: "TIP"), shown only: kept in this host's memory, never a row, never the ledger (live-shared-1).
                if (line.TipAmount is { } amount)
                {
                    // The dealer the tip names is this table's now (owner 2026-11-17), so the frame shows "<User> đã tip <dealer>", not a fallback.
                    chat.TellTip(GameId, line.DisplayName, amount, LastTold?.View.Table.Dealer?.DealerName);
                }
                else
                {
                    chat.Tell(GameId, line.DisplayName, line.Text);
                }
            }
            catch (Exception ex)
            {
                // Chat is decoration: a line not told costs the narration nothing.
                if (_chatFailures.TryWrite(out var heldBack))
                {
                    Log.ChatNotTold(logger, ex, heldBack);
                }
            }
        }
    }

    /// <summary>The result of the round the Dealer left before its result was told: from the table's results, ours if it is still the newest.</summary>
    private async Task TellPreviousResultAsync(LiveTableView view, CancellationToken stop)
    {
        _finished = true;
        if (view.Results.FirstOrDefault(result => result.SessionId == _session) is not { } result)
        {
            return;
        }

        var ours = view.Table.Round is { } round && round.SessionId == _session ? round : null;
        await TellFinishAsync(view, _session, result.ResultRaw, view.Table.Dealer?.DealerName, result.OpensAt ?? result.RecordedAt, ours, stop);
    }

    /// <summary>
    /// 1956: the dice to every zone; to each player paid by our settled round, its own line — what came back and its gold, read after the COMMIT,
    /// kept through any table. A result the rules cannot read is not told: its round is refunded, and the client would draw no dice from it.
    /// 🔴 The guests learn the dice only now, the result told: those on a winning gate are paid at its odds, and a few say how they did.
    /// </summary>
    /// <param name="ours">Our round on that Dealer round, whatever it came to; its money is told only once settled.</param>
    private async Task TellFinishAsync(LiveTableView view, long sessionId, string? resultRaw, string? dealerName, DateTimeOffset startTime, LiveBetRoundRecord? ours, CancellationToken stop)
    {
        if (resultRaw is null || TaiXiuLiveRules.TryReadDice(resultRaw) is null)
        {
            Publish(view);
            return;
        }

        var settled = ours is { Status: LiveBetRoundStatus.Settled } ? ours : null;
        var wins = settled is null ? [] : await WinsAsync(settled, stop);
        // Sunwin's jackpot on the round, decided before our settlement (live-core-4): shown when it was shared here, each player its own share.
        var pop = settled is null ? null : await PopAsync(settled, stop);
        var popped = TaiXiuLiveNarration.PoppedAmount(pop);
        var finish = new TaiXiuLiveFinish(sessionId, resultRaw, dealerName, startTime, TaiXiuLiveNarration.WinningEids(resultRaw), popped, null, null);
        var version = Publish(view);
        var plain = new Encoded([TaiXiuLiveFrames.Finish(finish)]);
        foreach (var watcher in _watchers.Keys)
        {
            var win = wins.GetValueOrDefault(watcher.PlayerId);
            var share = TaiXiuLiveNarration.OwnJackpot(pop, watcher.PlayerId);
            if (win is not null || share is not null)
            {
                watcher.Offer(version, Encode(watcher.Codec, TaiXiuLiveFrames.Finish(finish with { Own = win, OwnJackpot = share })), kept: true);
            }
            else
            {
                watcher.Offer(version, plain.For(watcher.Codec));
            }
        }

        // Ours refunded (a result before our close): the guests get their stakes back with the players' refund, never the dice's pay.
        if (guests.Enabled && ours is { Status: not (LiveBetRoundStatus.Voided or LiveBetRoundStatus.Voiding) })
        {
            chatter.Finished(guests.Finish(ours.Id, resultRaw), TaiXiuLiveNarration.RoadOf(view.Results));
        }
    }

    /// <summary>The pop of our settled round, or null — none, or a read that failed: the result is told without it, the wallets are right all the same.</summary>
    private async Task<LiveJackpotPop?> PopAsync(LiveBetRoundRecord settled, CancellationToken stop)
    {
        try
        {
            return await database.BackgroundAsync(token => jackpots.ReadPopAsync(GameId, settled.SessionId, token), stop);
        }
        catch (Exception ex) when (!stop.IsCancellationRequested)
        {
            Log.PopUnread(logger, settled.Id, DatabaseWork.Describe(ex));
            return null;
        }
    }

    /// <summary>What our settled round paid each player watching here, and their gold after; none when a read fails — their wallet is right, the label catches up.</summary>
    private async Task<Dictionary<long, TaiXiuLiveWin>> WinsAsync(LiveBetRoundRecord settled, CancellationToken stop)
    {
        try
        {
            var paid = new Dictionary<long, long>();
            foreach (var player in _watchers.Keys.Select(watcher => watcher.PlayerId).Distinct())
            {
                var standing = await database.BackgroundAsync(token => desk.StandingAsync(settled.Id, player, token), stop);
                if (standing.Returned is > 0 and var returned)
                {
                    paid[player] = returned;
                }
            }

            if (paid.Count == 0)
            {
                return [];
            }

            var golds = (await database.BackgroundBalancesAsync([.. paid.Keys], stop)).ToDictionary(balance => balance.PlayerId, balance => balance.Gold);
            return paid.Where(win => golds.ContainsKey(win.Key))
                .ToDictionary(win => win.Key, win => new TaiXiuLiveWin(win.Key, win.Value, golds[win.Key]));
        }
        catch (Exception ex) when (!stop.IsCancellationRequested)
        {
            Log.WinsUnread(logger, settled.Id, DatabaseWork.Describe(ex));
            return [];
        }
    }

    /// <summary>1964 to each player watching here who had a stake in the refunded round: the notice and its gold, kept through any table. The guests get theirs back.</summary>
    private async Task TellRefundAsync(LiveTableView view, LiveBetRoundRecord voided, CancellationToken stop)
    {
        guests.Refund(voided.Id);
        var version = Publish(view);
        try
        {
            var bettors = new List<long>();
            foreach (var player in _watchers.Keys.Select(watcher => watcher.PlayerId).Distinct())
            {
                if ((await database.BackgroundAsync(token => desk.StandingAsync(voided.Id, player, token), stop)).Stake > 0)
                {
                    bettors.Add(player);
                }
            }

            if (bettors.Count == 0)
            {
                return;
            }

            var golds = (await database.BackgroundBalancesAsync(bettors, stop)).ToDictionary(balance => balance.PlayerId, balance => balance.Gold);
            var words = TaiXiuLiveWords.Voided(voided.SessionId);
            foreach (var watcher in _watchers.Keys)
            {
                if (golds.TryGetValue(watcher.PlayerId, out var gold))
                {
                    watcher.Offer(version, Encode(watcher.Codec, TaiXiuLiveFrames.SessionInfo(words, gold, view.Table.Dealer?.JackpotAmount ?? 0)), kept: true);
                }
            }
        }
        catch (Exception ex) when (!stop.IsCancellationRequested)
        {
            Log.RefundUnread(logger, voided.Id, DatabaseWork.Describe(ex));
        }
    }

    /// <summary>1957 when the totals of our round — our players' and the guests' — or its bettors changed, at most every <see cref="TotalsEvery"/>.</summary>
    private void TellTotals(LiveTableView view, LiveBetRoundRecord round)
    {
        var totals = TaiXiuLiveVirtualTable.Merged(TaiXiuLiveNarration.Totals(view.Table), guests.TotalsOf(round.Id));
        if ((_totalsTold is { } told && told.SequenceEqual(totals)) || (_totalsToldAt != 0 && time.GetElapsedTime(_totalsToldAt) < TotalsEvery))
        {
            return;
        }

        _totalsTold = totals;
        _totalsToldAt = time.GetTimestamp();
        TellAll(view, [TaiXiuLiveFrames.BetInfo(totals)]);
    }

    /// <summary>1967 when the room's count changed, at most every <see cref="RoomEvery"/>.</summary>
    private void TellRoom(LiveTableView view)
    {
        var inRoom = InRoom;
        if (inRoom == _roomTold || (_roomToldAt != 0 && time.GetElapsedTime(_roomToldAt) < RoomEvery))
        {
            return;
        }

        _roomTold = inRoom;
        _roomToldAt = time.GetTimestamp();
        TellAll(view, [TaiXiuLiveFrames.UserCount(false, inRoom)]);
    }

    /// <summary>The bets nobody knew the fate of: what the database holds, told to their zones as a 1952 (§4.6).</summary>
    private async Task TellOwedAsync(CancellationToken stop)
    {
        while (_owed.TryDequeue(out var owed))
        {
            try
            {
                var standing = await database.BackgroundAsync(token => desk.StandingAsync(owed.RoundId, owed.Watcher.PlayerId, token), stop);
                var gold = (await balances.AskAsync(owed.Watcher.PlayerId, stop)).Gold;
                // Kept, at the version told: no table shows it, and a version ahead of what was told would leave the zone's next table waiting for another.
                owed.Watcher.Offer(
                    ToldVersion(),
                    Encode(owed.Watcher.Codec, TaiXiuLiveFrames.Bet(TaiXiuLiveNarration.Held(standing.Stakes), gold)),
                    kept: true);
            }
            catch (Exception ex) when (!stop.IsCancellationRequested)
            {
                // The next 1950 of the zone shows what it holds: never a guess in the meantime.
                Log.TruthUnread(logger, owed.RoundId, DatabaseWork.Describe(ex));
            }
        }
    }

    private void TellAll(LiveTableView view, JsonArray[] frames)
    {
        var version = Publish(view);
        var encoded = new Encoded(frames);
        foreach (var watcher in _watchers.Keys)
        {
            watcher.Offer(version, encoded.For(watcher.Codec));
        }
    }

    /// <summary>Every zone's next turn is a table told at <paramref name="version"/>.</summary>
    private void StaleAll(long version)
    {
        foreach (var watcher in _watchers.Keys)
        {
            watcher.Stale(version);
        }
    }

    private void PublishIfNew(LiveTableView view)
    {
        if (Volatile.Read(ref _told) is not { } told || told.View.Version != view.Version || told.ResultTold != ResultToldOf(view))
        {
            Publish(view);
        }
    }

    /// <summary>
    /// A new version, and the table as it now stands told, swapped together: a table shown at it shows what it told. The first one brings every zone
    /// that came before it its table — they asked when there was none to show (<see cref="TableAsync"/>), whatever the Dealer has yet. The loop's only.
    /// </summary>
    private long Publish(LiveTableView view)
    {
        var version = Interlocked.Increment(ref _version);
        var first = Volatile.Read(ref _told) is null;
        Volatile.Write(ref _told, new Told(version, view, ResultToldOf(view)));
        if (first)
        {
            StaleAll(version);
        }

        return version;
    }

    /// <summary>The version of the table as told: what a zone shown a table now has seen.</summary>
    private long ToldVersion() => Volatile.Read(ref _told)?.Version ?? 0;

    /// <summary>Whether the view's newest Dealer round is the one narrated and its result told — never another round's flag.</summary>
    private bool ResultToldOf(LiveTableView view) => _finished && view.Table.Dealer?.SessionId == _session;

    private async Task RetryLaterAsync(TaiXiuLiveWatcher watcher)
    {
        try
        {
            await Task.Delay(jitter.Spread(RetryPause), time);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        watcher.Retry();
    }

    /// <summary>The table as told: its version, the core's view it told, and whether the newest Dealer round's result was told.</summary>
    internal sealed record Told(long Version, LiveTableView View, bool ResultTold);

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
        [LoggerMessage(Level = LogLevel.Warning, Message = "Tai Xiu Live: a zone fell behind and gets a table in place of what waited")]
        public static partial void FellBehind(ILogger logger);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Tai Xiu Live: the narration failed; the next turn tries again ({HeldBack} more held back)")]
        public static partial void NarrationFailed(ILogger logger, Exception exception, long heldBack);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Tai Xiu Live: a zone's table could not be read; it is tried again ({HeldBack} more held back)")]
        public static partial void TableFailed(ILogger logger, Exception exception, long heldBack);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Tai Xiu Live: what round {RoundId} paid could not be read ({Reason}); its result goes without the players' lines")]
        public static partial void WinsUnread(ILogger logger, long roundId, string reason);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Tai Xiu Live: round {RoundId}'s bettors could not be read ({Reason}); its refund is not told")]
        public static partial void RefundUnread(ILogger logger, long roundId, string reason);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Tai Xiu Live: a bet of round {RoundId} whose fate was not known could not be read back ({Reason})")]
        public static partial void TruthUnread(ILogger logger, long roundId, string reason);

        [LoggerMessage(Level = LogLevel.Error, Message = "Tai Xiu Live's virtual table is on and Crowd:Uses names no place for game {GameId}: the table shows nobody")]
        public static partial void Nameless(ILogger logger, short gameId);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Tai Xiu Live's virtual table could not read the crowd's names; it goes on with the last ones: {Reason}")]
        public static partial void RosterUnread(ILogger logger, string reason);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Tai Xiu Live: a chat line was not told; the room goes on ({HeldBack} more held back)")]
        public static partial void ChatNotTold(ILogger logger, Exception exception, long heldBack);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Tai Xiu Live: round {RoundId}'s jackpot pop could not be read ({Reason}); its result goes without it")]
        public static partial void PopUnread(ILogger logger, long roundId, string reason);
    }
}
