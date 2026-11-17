using System.Globalization;
using System.Text.Json.Nodes;
using Games.XocDia;
using Platform.Core.Identity;
using Platform.GameHost.Games.Bots;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games.Jackpot;
using Platform.Infrastructure.Games.XocDia;
using Platform.Infrastructure.Hosting;
using Platform.Protocol.Jackpot;
using Platform.Protocol.XocDia.TuLinh;

namespace Platform.GameHost.Games.XocDia.TuLinh;

/// <summary>The four rooms by the plugin the client names each by (XocDiaTuLinhGameView.ts:2564-2567).</summary>
internal static class XocDiaTuLinhPlugins
{
    public static IReadOnlyList<string> Rooms { get; } = [.. XocDiaTuLinhOptions.AllRooms.Select(Of)];

    public static string Of(XocDiaTuLinhRoom room) => room switch
    {
        XocDiaTuLinhRoom.HoangKimLong => XocDiaTuLinhWire.HoangKimLong,
        XocDiaTuLinhRoom.HoaChuTuoc => XocDiaTuLinhWire.HoaChuTuoc,
        XocDiaTuLinhRoom.HaiHuyenVu => XocDiaTuLinhWire.HaiHuyenVu,
        XocDiaTuLinhRoom.PhongBachHo => XocDiaTuLinhWire.PhongBachHo,
        _ => throw new ArgumentOutOfRangeException(nameof(room), room, "Not one of the four rooms."),
    };

    /// <summary>The client's uid of a player: its id as text, as the lobby gave it (ServerFrames.UserInfo) — the client finds itself by it.</summary>
    public static string Uid(long playerId) => playerId.ToString(CultureInfo.InvariantCulture);
}

/// <summary>
/// Tells each of the four rooms what happens in it (docs/THIET-KE-XOC-DIA.md §4.8; frames: docs/HOP-DONG-XOC-DIA.md §5). Every
/// game host runs one — whichever host drives the rounds, the database is the truth — and every <see cref="Tick"/> it reads
/// each room's newest round with the database's clock, and tells the zones watching the room on THIS host:
/// <list type="bullet">
/// <item>a new round: 904, with the commitment in a room that shows MD5. The client shakes for 3 s and counts the betting
///   down itself. A zone that joined during the shake was told to wait: at the start of betting it gets the round in play.</item>
/// <item>while bets are taken: 901 every <see cref="BettingEvery"/> when bets came in — each bettor's new chips under its
///   display name and its money, and the gates' totals — and once more after the close, for the last ones.</item>
/// <item>the plate opened: 907, the result, and in an MD5 room what was hashed.</item>
/// <item>the round settled: 908, each player's money and win, and each winning gate's winners.</item>
/// <item>the round refunded: every zone a fresh snapshot (the client has no frame for a refund).</item>
/// <item>the chat: 102 for each line written in the room, as <see cref="XocDiaTuLinhLiveChat"/> lets it be told — and for what the
///   virtual table's listed guests say (<see cref="XocDiaTuLinhBotChatter"/>), told and never written.</item>
/// </list>
/// A round first seen in its middle (this host started then, or a read came late) is not told as news: its bets are read and
/// the zones are shown the round as it stands. One room's step that fails holds no other room back, the chat's read that
/// fails holds no room back, and a read that fails is tried at the next tick. Its loop ending while the host runs fails the
/// host (<see cref="BackgroundLoops"/>).
/// </summary>
internal sealed partial class XocDiaTuLinhNarrator : BackgroundService, IAsyncDisposable
{
    public static readonly TimeSpan Tick = TimeSpan.FromMilliseconds(250);

    /// <summary>How often 901 tells the new bets while a round takes them.</summary>
    public static readonly TimeSpan BettingEvery = TimeSpan.FromMilliseconds(500);

    /// <summary>How often a room is read while no round plays in it (none yet, or the game switched off).</summary>
    public static readonly TimeSpan IdleEvery = TimeSpan.FromSeconds(2);

    /// <summary>A room's newest round ended this long ago: nothing plays there.</summary>
    private static readonly TimeSpan IdleAfter = TimeSpan.FromSeconds(5);

    /// <summary>
    /// Results in a snapshot's trend: the client never clears its trend when it changes rooms, and keeps the last 84 of a room
    /// of seven gates (52 of six) — fewer, and the last room's results show among this one's (docs/HOP-DONG-XOC-DIA.md §5.1).
    /// </summary>
    public const int HistoryLength = 84;

    /// <summary>
    /// How often every zone of the room is told its hidden users (1105), changed or not: the audience's count moves slowly, and
    /// a client that took its room in again (its showFull, GV:1074, 1228-1254) shows its list's count without them until told.
    /// </summary>
    public static readonly TimeSpan HiddenEvery = TimeSpan.FromSeconds(5);

    /// <summary>
    /// A zone that came is told its hidden users again this long after: once its client took the room in — a fade of 0.2 s after
    /// the 1950's answer, then showFull drops them from the count it shows (GV:538-542, 1326-1348, 1771) — so that it never
    /// shows 0 until the next 1105.
    /// </summary>
    public static readonly TimeSpan HiddenAgainAfter = TimeSpan.FromSeconds(1);

    /// <summary>How often the virtual table's roster of crowd names is read again: a name made or renamed shows within this.</summary>
    public static readonly TimeSpan RosterEvery = TimeSpan.FromMinutes(5);

    /// <summary>The uid of the crowd's chips in 901: no player's — the client flies them from its hidden players (GV:2351-2368).</summary>
    public const string CrowdUid = "0";

    private readonly IXocDiaRoundStore _store;
    private readonly IXocDiaChat _chat;
    private readonly DatabaseWork _database;
    private readonly BalanceReader _balances;
    private readonly XocDiaTuLinhVirtualTable _virtual;
    private readonly XocDiaTuLinhBotChatter _chatter;
    private readonly IBotKnobs _knobs;
    private readonly XocDiaTuLinhJackpot _jackpot;
    private readonly XocDiaTuLinhOptions _options;
    private readonly TimeProvider _time;
    private readonly XocDiaMetrics _metrics;
    private readonly ILogger _logger;
    private readonly LogThrottle _failures;
    private readonly LogThrottle _snapshotFailures;
    private readonly LogThrottle _chatSkips;
    private readonly XocDiaTuLinhLiveChat _liveChat;
    private readonly CancellationTokenSource _stop = new();
    private readonly Lock _gate = new();
    private readonly Dictionary<XocDiaTuLinhRoom, Table> _tables;
    private Task? _loop;
    private Task? _supervised;
    private int _disposed;
    private long _idleUntil;
    private bool _chatBegun;
    private long _rosterDue;

    public XocDiaTuLinhNarrator(
        [FromKeyedServices(XocDiaTuLinhOptions.GameId)] IXocDiaRoundStore store,
        [FromKeyedServices(XocDiaTuLinhOptions.GameId)] IXocDiaChat chat,
        DatabaseWork database,
        BalanceReader balances,
        XocDiaTuLinhVirtualTable virtualTable,
        XocDiaTuLinhBotChatter chatter,
        XocDiaTuLinhJackpot jackpot,
        XocDiaTuLinhOptions options,
        TimeProvider time,
        XocDiaMetrics metrics,
        ILogger<XocDiaTuLinhNarrator> logger,
        BotChatTails tails,
        IBotKnobs knobs)
    {
        _store = store;
        _chat = chat;
        _database = database;
        _balances = balances;
        _virtual = virtualTable;
        _chatter = chatter;
        _jackpot = jackpot;
        _options = options;
        _time = time;
        _metrics = metrics;
        _logger = logger;
        _failures = new LogThrottle(time, TimeSpan.FromSeconds(10));
        _snapshotFailures = new LogThrottle(time, TimeSpan.FromSeconds(10));
        _chatSkips = new LogThrottle(time, TimeSpan.FromSeconds(10));
        _liveChat = new XocDiaTuLinhLiveChat(time);
        _knobs = knobs;
        _tables = XocDiaTuLinhOptions.AllRooms.ToDictionary(
            room => room,
            room => new Table(room, XocDiaTuLinhPlugins.Of(room), options.Of(room), XocDiaRoomChat.Keep(tails, time, XocDiaTuLinhOptions.GameId, (int)room)));
    }

    public override Task StartAsync(CancellationToken cancellationToken)
    {
        _loop = NarrateAsync(_stop.Token);
        _supervised = BackgroundLoops.SuperviseAsync("Xóc Đĩa's narrator", _stop.Token, _loop);
        return base.StartAsync(cancellationToken);
    }

    /// <summary>Tells the rooms until the host is disposed: the sockets still open through the drain still play.</summary>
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

    /// <summary>
    /// Work loop, a 1950 on a room's plugin: the zone watches the room from now on — in the zone first (in place of what it
    /// watched of that room), then here — and its first turn is the room's snapshot.
    /// </summary>
    public XocDiaTuLinhWatcher Watch(XocDiaTuLinhRoom room, Session session, IZoneWatches zone)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(zone);
        var table = _tables[room];
        var watcher = new XocDiaTuLinhWatcher(this, zone, room, table.Plugin, session.PlayerId, session.DisplayName);
        zone.Watch(watcher);
        lock (_gate)
        {
            // The room's last lines after its first snapshot — those kept up to now: a line told from now on reaches it as any line.
            watcher.Recall([.. table.Chat.Last(_knobs.Now(XocDiaTuLinhOptions.GameId)?.HistoryLines ?? 0)
                .Select(line => new XocDiaTold(XocDiaTuLinhFrames.Chat(XocDiaTuLinhPlugins.Uid(line.PlayerId), line.Text)))]);
            table.Watchers.Add(watcher);
            table.PeopleChanged = true;
            // The room's zones told their hidden users again once this one's client took the room in.
            table.HiddenAgainAt = Math.Max(table.HiddenAgainAt, _time.GetTimestamp() + (long)(HiddenAgainAfter.TotalSeconds * _time.TimestampFrequency));
        }

        _metrics.Watching(1);
        watcher.Stale();
        return watcher;
    }

    public void Leave(XocDiaTuLinhWatcher watcher)
    {
        ArgumentNullException.ThrowIfNull(watcher);
        bool left;
        lock (_gate)
        {
            var table = _tables[watcher.Room];
            left = table.Watchers.Remove(watcher);
            table.PeopleChanged |= left;
        }

        if (left)
        {
            _metrics.Watching(-1);
        }
    }

    /// <summary>
    /// The table list (1950 to ShakeDiskPlugin): each room and the people in it — its players on this host, the virtual table's
    /// guests and audience — as its list last told them; and Hoàng Kim Long's jackpot as last read while it runs (the client
    /// reads the jackpot of that room alone, TableListViewTuLinh.ts:186), 0 otherwise.
    /// </summary>
    public IReadOnlyList<XocDiaTuLinhTableItem> TableList()
    {
        lock (_gate)
        {
            return [.. _tables.Values.Select(table => new XocDiaTuLinhTableItem(table.Plugin, table.Seating.Count, JackpotRoom(table) ? table.Jackpot ?? 0 : 0))];
        }
    }

    /// <summary>
    /// The room's people that <paramref name="self"/>'s list does not show — what its hidden players' page (1106) is cut from:
    /// its players on this host, each once however many sockets it has there, and the guests, each with its money when it is a
    /// guest (a player's is read by the caller).
    /// </summary>
    public IReadOnlyList<(XocDiaPerson Person, long? GuestMoney)> HiddenOf(XocDiaTuLinhRoom room, long self)
    {
        lock (_gate)
        {
            var table = _tables[room];
            var listed = table.Seating.ListOf(self).Select(person => person.PlayerId).ToHashSet();
            listed.Add(self);
            return
            [
                .. table.Seating.People.Where(person => !listed.Contains(person.PlayerId)).Select(person => (person, (long?)null)),
                .. table.Guests.Where(guest => !listed.Contains(guest.Guest.PlayerId))
                    .Select(guest => (new XocDiaPerson(guest.Guest.PlayerId, guest.Guest.DisplayName, guest.Money), (long?)guest.Money)),
            ];
        }
    }

    /// <summary>The room's round taking bets as this host last read it; null when none (the store decides, under its lock, whatever this says).</summary>
    public XocDiaRoundRecord? OpenRound(XocDiaTuLinhRoom room)
    {
        lock (_gate)
        {
            return _tables[room].Round is { Status: XocDiaRoundStatus.Open } round ? round : null;
        }
    }

    /// <summary>A watcher fell behind (<paramref name="reason"/>: "overflow" or "queue-full"): its next turn is a snapshot.</summary>
    public void FellBehind(string reason) => _metrics.FellBehind(reason);

    public void SnapshotFailed(Exception exception)
    {
        if (_snapshotFailures.TryWrite(out var heldBack))
        {
            Log.SnapshotFailed(_logger, exception, heldBack);
        }
    }

    /// <summary>A pause on the narrator's clock that ends with the host.</summary>
    public Task PauseAsync(TimeSpan pause) => Task.Delay(pause, _time, _stop.Token);

    /// <summary>
    /// The room's snapshot (202) for <paramref name="watcher"/>: the round as the narrator last read it, the zone's player
    /// first — its chips read from the database by key, a bet another host took being its own as much — then the others its
    /// list shows (<see cref="XocDiaTuLinhSeating"/>: the room's other players on this host, with their money read now, then the
    /// richest guests of the virtual table, with theirs), and everyone else as hidden users.
    /// </summary>
    public async Task<XocDiaSnapshot> SnapshotAsync(XocDiaTuLinhWatcher watcher, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(watcher);
        var table = _tables[watcher.Room];
        XocDiaRoundRecord? round;
        DateTimeOffset now;
        long version;
        long[] totals;
        List<int> history;
        Dictionary<long, XocDiaTuLinhChip[]> chips;
        IReadOnlyList<XocDiaPerson> others;
        Dictionary<long, long> guests;
        long hidden;
        bool paid;
        IReadOnlyList<int>? dice;
        lock (_gate)
        {
            round = table.Round;
            now = table.Clock + _time.GetElapsedTime(table.ReadAt);
            version = table.Version;
            totals = [.. table.Totals];
            history = [.. table.History];
            paid = round is not null && table.PaidTold == round.Id;
            chips = table.Chips.ToDictionary(pair => pair.Key, pair => pair.Value.ToArray());
            others = table.Seating.ListOf(watcher.PlayerId);
            hidden = table.Seating.HiddenOf(watcher.PlayerId);
            guests = table.Guests.ToDictionary(guest => guest.Guest.PlayerId, guest => guest.Money);
            dice = JackpotRoom(table) ? table.Dice : null;
        }

        var phase = round?.Times.PhaseAt(now);
        var playing = round is { Status: XocDiaRoundStatus.Open } && phase == XocDiaPhase.Betting;
        if (round is { Status: XocDiaRoundStatus.Open } && phase == XocDiaPhase.Shaking)
        {
            // Told to wait; at the start of betting, the round in play with its countdown.
            watcher.WaitsForBettingOf = round.Id;
        }

        // A player waits for this answer: its reads go on the request lane, never the narrator's background one.
        IReadOnlyList<XocDiaTuLinhChip> mine = [];
        if (playing)
        {
            var stakes = await _database.BoundedAsync(token => _store.ReadPlayerStakesAsync(round!.Id, [watcher.PlayerId], token), cancellationToken);
            if (stakes.TryGetValue(watcher.PlayerId, out var own))
            {
                mine = [.. own.OrderBy(gate => gate.Key).Select(gate => new XocDiaTuLinhChip(gate.Key, gate.Value))];
            }
        }

        // The players' money is read now; the guests' is the virtual table's, as last told.
        long[] listed = [watcher.PlayerId, .. others.Select(other => other.PlayerId).Where(id => !guests.ContainsKey(id))];
        var balances = (await Task.WhenAll(listed.Select(playerId => _balances.AskAsync(playerId, cancellationToken))))
            .ToDictionary(balance => balance.PlayerId, balance => balance.Gold);
        foreach (var (guestId, money) in guests)
        {
            balances[guestId] = money;
        }

        var shown = new List<XocDiaTuLinhShownPlayer>(others.Count + 1)
        {
            Shown(watcher.PlayerId, watcher.DisplayName, balances, playing ? mine : []),
        };
        shown.AddRange(others.Select(other => Shown(other.PlayerId, other.DisplayName, balances, playing ? chips.GetValueOrDefault(other.PlayerId) ?? [] : [])));

        var revealed = round is { Status: XocDiaRoundStatus.Closed or XocDiaRoundStatus.Settled } && phase >= XocDiaPhase.Revealing;
        if (revealed && !paid)
        {
            // Opened and not yet in the trend (it joins it with its payout): the last result is this one.
            history.Add(round!.Draw.Coins.WhiteCount);
        }

        var info = new XocDiaTuLinhTableInfo(
            [.. totals.Take(table.Options.Gates)],
            table.Options.Md5Shown && round is not null && !revealed ? round.Draw.Md5 : null,
            table.Options.Md5Shown && revealed ? RevealOf(round!) : null,
            playing,
            playing ? Math.Max(0, (long)(round!.Times.Closes - now).TotalMilliseconds) : 0,
            history.Count > HistoryLength ? history[^HistoryLength..] : history,
            shown,
            hidden,
            // The slot machine where it last stopped, while no round takes bets — while one does, the client spins it.
            playing ? null : dice);
        return new XocDiaSnapshot(new XocDiaTold(XocDiaTuLinhFrames.TableInfo(info)), version);
    }

    // Whether the room shows the jackpot: Hoàng Kim Long, while it runs.
    private bool JackpotRoom(Table table) => _jackpot.Enabled && (short)table.Room == XocDiaJackpotRoom.Room;

    /// <summary>
    /// Hoàng Kim Long's slot machine in <paramref name="round"/>, opened, from the tick's own read (<paramref name="jackpot"/>):
    /// the round's pop when it popped — decided in the transaction that closed it, read with the round — and the faces it stops
    /// on. No read of its own: the narrator's loop awaits none for the jackpot.
    /// </summary>
    private static (IReadOnlyList<int> Dice, XocDiaJackpotPopSeen? Popped) SlotOf(XocDiaRoundRecord round, XocDiaJackpotSeen? jackpot)
    {
        var popped = jackpot?.Popped is { } pop && pop.RoundId == round.Id ? pop : null;
        return (popped?.Results ?? XocDiaTuLinhJackpot.DiceOf(round.Id, null), popped);
    }

    private static XocDiaTuLinhShownPlayer Shown(long playerId, string displayName, Dictionary<long, long> balances, IReadOnlyList<XocDiaTuLinhChip> chips) =>
        new(XocDiaTuLinhPlugins.Uid(playerId), displayName, balances.GetValueOrDefault(playerId), Avatars.UrlFor(playerId), chips);

    private static (string Hashed, string Title) RevealOf(XocDiaRoundRecord round) =>
        (Commitment.RevealOf(round.Draw.Coins, round.Draw.Key), Commitment.KeyROf(round.Draw.Coins));

    /// <summary>
    /// Every tick ONE permit of the background lane for the tick's two statements (<see cref="ReadAsync"/>): the four rooms'
    /// chat and their newest rounds. The lane is two permits for the host's whole background work — the sweep shares it — so
    /// one statement a room, or one permit a statement, would be that many times the load; and each permit is one budget on
    /// the host's clock. Then the chat is told, and each room's step taken on its read — a room's step that fails holds no
    /// other back. While no round plays in any room, a tick every <see cref="IdleEvery"/>. The chat is read first: the
    /// narrator's first tick begins it before it tells any round.
    /// </summary>
    private async Task NarrateAsync(CancellationToken stop)
    {
        using var ticks = new PeriodicTimer(Tick, _time);
        try
        {
            // The rooms' lines kept across a deploy, back in their places before the guests say their first.
            foreach (var table in _tables.Values)
            {
                await table.Chat.ReadBackAsync(stop);
            }

            do
            {
                if (_time.GetTimestamp() < _idleUntil)
                {
                    continue;
                }

                if (_virtual.Enabled && _time.GetTimestamp() >= _rosterDue)
                {
                    await ReadRosterAsync(stop);
                }

                // A read that failed is tried at the next tick, not after an idle pause.
                var playing = true;
                try
                {
                    var reads = await _database.BackgroundAsync(ReadAsync, stop);
                    TellChat(reads);
                    playing = await StepRoomsAsync(reads.Rooms, stop);
                }
                catch (Exception ex) when (!stop.IsCancellationRequested)
                {
                    if (_failures.TryWrite(out var heldBack))
                    {
                        Log.ReadFailed(_logger, ex, heldBack);
                    }
                }

                if (!playing)
                {
                    _idleUntil = _time.GetTimestamp() + (long)(IdleEvery.TotalSeconds * _time.TimestampFrequency);
                }
            }
            while (await ticks.WaitForNextTickAsync(stop));
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
            // The host is disposed.
        }
    }

    /// <summary>
    /// The tick's statements, under the one permit and budget of <see cref="NarrateAsync"/>: the chat's, then the four rooms'.
    /// The chat's failure is the chat's alone — kept for <see cref="TellChat"/> to log, and the rooms read all the same; its
    /// lines are read again at the next tick, since only a turn taken moves where reading goes on. A narrator that starts
    /// begins the chat at the newest line: the client keeps no chat, and a line is news for a few seconds.
    /// </summary>
    private async Task<TickReads> ReadAsync(CancellationToken token)
    {
        XocDiaChatRead? chat = null;
        Exception? chatFailure = null;
        try
        {
            if (_chatBegun)
            {
                chat = await _chat.ReadUnseenAsync(_liveChat.After, _liveChat.Seen, XocDiaTuLinhLiveChat.ReadBound, token);
            }
            else
            {
                _liveChat.Begin(await _chat.ReadNewestIdAsync(token));
                _chatBegun = true;
            }
        }
        catch (Exception ex) when (!token.IsCancellationRequested)
        {
            chatFailure = ex;
        }

        return new TickReads(chat, chatFailure, await _store.ReadLatestRoundsSeenAsync(token));
    }

    /// <summary>
    /// The virtual table's roster — the crowd's names its guests are drawn from — read again every <see cref="RosterEvery"/>: a
    /// name made or renamed shows within it. A read that fails keeps the roster as it was and is tried again soon.
    /// </summary>
    private async Task ReadRosterAsync(CancellationToken stop)
    {
        try
        {
            _virtual.Roster(await _database.BackgroundAsync(_store.ReadCrowdNamesAsync, stop));
            _rosterDue = _time.GetTimestamp() + (long)(RosterEvery.TotalSeconds * _time.TimestampFrequency);
        }
        catch (Exception ex) when (!stop.IsCancellationRequested)
        {
            _rosterDue = _time.GetTimestamp() + (long)(IdleEvery.TotalSeconds * 5 * _time.TimestampFrequency);
            if (_failures.TryWrite(out var heldBack))
            {
                Log.RosterFailed(_logger, ex, heldBack);
            }
        }
    }

    /// <summary>
    /// Each room's step on one read of the four, then its list told, then what its guests say; false when no round plays in
    /// any of them.
    /// </summary>
    private async Task<bool> StepRoomsAsync(XocDiaRoomsSeen seen, CancellationToken stop)
    {
        var playing = false;
        foreach (var table in _tables.Values)
        {
            try
            {
                var plays = await StepAsync(table, seen.Rounds.GetValueOrDefault((short)table.Room), seen.Clock, JackpotRoom(table) ? seen.Jackpot : null, stop);
                playing |= plays;
                await TellSeatingAsync(table, roundBegins: false, seen.Clock, stop);
                TellGuestsChat(table, plays);
            }
            catch (Exception ex) when (!stop.IsCancellationRequested)
            {
                if (_failures.TryWrite(out var heldBack))
                {
                    Log.StepFailed(_logger, ex, table.Room, heldBack);
                }
            }
        }

        return playing;
    }

    /// <summary>
    /// 102 for the lines the tick read, in every room: which are told to their rooms now, and which are handed back to their
    /// writers alone, is <see cref="XocDiaTuLinhLiveChat"/>'s to say (<c>xocdia.chat.held</c> counts the latter). A read that
    /// failed is logged here and tried at the next tick.
    /// </summary>
    private void TellChat(TickReads reads)
    {
        if (reads.ChatFailure is { } failure)
        {
            if (_failures.TryWrite(out var heldBack))
            {
                Log.ChatFailed(_logger, failure, heldBack);
            }

            return;
        }

        if (reads.Chat is not { } read)
        {
            return;
        }

        var turn = _liveChat.Take(read);
        foreach (var line in turn.Live)
        {
            TellChat(_tables[(XocDiaTuLinhRoom)line.Room], new XocDiaRoomLine(line.PlayerId, line.Body), XocDiaRoomChat.OriginOf(line.Id));
        }

        foreach (var line in turn.Held)
        {
            TellPlayer(_tables[(XocDiaTuLinhRoom)line.Room], line.PlayerId, XocDiaTuLinhFrames.Chat(XocDiaTuLinhPlugins.Uid(line.PlayerId), line.Body));
        }

        if (turn.Held.Count > 0)
        {
            _metrics.ChatHeld(turn.Held.Count);
        }

        if (turn.Skipped > 0)
        {
            _metrics.ChatSkipped(turn.Skipped);
            if (_chatSkips.TryWrite(out var heldBack))
            {
                Log.ChatSkipped(_logger, turn.Skipped, XocDiaTuLinhLiveChat.ReadBound, heldBack);
            }
        }
    }

    /// <summary>What a room's newest round, as read at <paramref name="clock"/>, tells; false when no round plays there.</summary>
    /// <param name="jackpot">Hoàng Kim Long's jackpot as the tick's statement read it; null in another room, or while it does not run.</param>
    private async Task<bool> StepAsync(Table table, XocDiaRoundRecord? newest, DateTimeOffset clock, XocDiaJackpotSeen? jackpot, CancellationToken stop)
    {
        if (newest is not { } round)
        {
            return false;
        }

        var readAt = _time.GetTimestamp();
        var phase = round.Times.PhaseAt(clock);
        bool fresh;
        lock (_gate)
        {
            fresh = table.Round?.Id != round.Id;
        }

        // Read before the round is marked seen: a read that fails leaves it new for the next tick.
        if (!table.HistoryRead)
        {
            await ReadHistoryAsync(table, stop);
        }

        var players = fresh ? await PeopleAsync(table, anew: true, stop) : [];
        if (table.Jackpot is null && jackpot is { } known)
        {
            // The jackpot's amount, as the tick read it: the table list and the counter show it before the first payout tells it.
            lock (_gate)
            {
                table.Jackpot = known.Pool;
            }
        }

        lock (_gate)
        {
            if (fresh)
            {
                table.Totals = new long[Gates.All.Count];
                table.PlayerTotals = new Dictionary<int, long>();
                table.Chips.Clear();
            }

            table.Round = round;
            table.Clock = clock;
            table.ReadAt = readAt;
        }

        if (fresh)
        {
            table.LastBetId = 0;
            // The virtual table's round: its guests for the session, the seats among them and the room's players by money,
            // and what a round first seen in its middle already bet.
            _virtual.Begin(table.Room, round, clock, players);
            if (JackpotRoom(table))
            {
                // What the virtual table stakes in the round and whom it names on each gate: what the driver's close counts
                // into the jackpot, and shares a pop to — this host's narrator being the table's one reader.
                _jackpot.Offer(round.Id, XocDiaJackpotNames.Of(round.Id, XocDiaTuLinhJackpot.Salt, _virtual.Planned(table.Room, round.Id), XocDiaJackpotRoom.Gates));
            }

            if (round.Status == XocDiaRoundStatus.Open && phase == XocDiaPhase.Shaking)
            {
                // The seats change between rounds, as the guests come and go by session.
                await TellSeatingAsync(table, roundBegins: true, clock, stop);
                Tell(table, XocDiaTuLinhFrames.StartGame(table.Options.Md5Shown ? round.Draw.Md5 : null));
            }
            else
            {
                await JoinMidwayAsync(table, round, phase, clock, jackpot, stop);
            }
        }

        if (phase >= XocDiaPhase.Betting && table.BettingTold != round.Id)
        {
            table.BettingTold = round.Id;
            foreach (var watcher in WatchersOf(table))
            {
                if (watcher.WaitsForBettingOf == round.Id)
                {
                    watcher.WaitsForBettingOf = 0;
                    watcher.Stale();
                }
            }
        }

        if (phase >= XocDiaPhase.Betting)
        {
            var lastCall = round.Status is XocDiaRoundStatus.Closed or XocDiaRoundStatus.Settled && table.LastBetsTold != round.Id;
            if (lastCall || (round.Status == XocDiaRoundStatus.Open && _time.GetElapsedTime(table.BetsReadAt) >= BettingEvery))
            {
                table.BetsReadAt = _time.GetTimestamp();
                if (lastCall)
                {
                    table.LastBetsTold = round.Id;
                }

                await TellNewBetsAsync(table, round, lastCall, clock, stop);
            }
        }

        if (round.Status is XocDiaRoundStatus.Closed or XocDiaRoundStatus.Settled && phase >= XocDiaPhase.Revealing && table.RevealTold != round.Id)
        {
            // Hoàng Kim Long's slot machine stops with the plate: four of the popped gate's face, or the round's own draw.
            (IReadOnlyList<int> Dice, XocDiaJackpotPopSeen? Popped)? slot = JackpotRoom(table) ? SlotOf(round, jackpot) : null;
            table.RevealTold = round.Id;
            Tell(
                table,
                XocDiaTuLinhFrames.FinishGame(round.Draw.Coins.WhiteCount, table.Options.Md5Shown ? RevealOf(round) : null, slot?.Dice),
                slot is { } stopped ? () => (table.Dice, table.Popped) = (stopped.Dice, stopped.Popped) : null);
        }

        if (round.Status == XocDiaRoundStatus.Settled && table.PaidTold != round.Id)
        {
            await TellPayoutAsync(table, round, jackpot, stop);
        }

        if (round.Status == XocDiaRoundStatus.Voided && table.VoidTold != round.Id)
        {
            table.VoidTold = round.Id;
            // The guests' stakes back, as the players': every zone's next snapshot shows the money as it is.
            _virtual.Refunded(table.Room, round.Id);
            var guests = _virtual.Guests(table.Room);
            lock (_gate)
            {
                table.Guests = guests;
                table.Version++;
            }

            foreach (var watcher in WatchersOf(table))
            {
                watcher.Stale();
            }
        }

        return round.IsLive || clock <= round.Times.Ends + IdleAfter;
    }

    /// <summary>
    /// A round first seen in its middle: what it holds is known from now on — its bets read, not told — what of it has
    /// already happened is marked told, and the zones are shown it as it stands.
    /// </summary>
    private async Task JoinMidwayAsync(Table table, XocDiaRoundRecord round, XocDiaPhase phase, DateTimeOffset clock, XocDiaJackpotSeen? jackpot, CancellationToken stop)
    {
        var bets = await _database.BackgroundAsync(token => _store.ReadNamedBetsAfterAsync(round.Id, 0, token), stop);
        var totals = await _database.BackgroundAsync(token => _store.ReadGateTotalsAsync(round.Id, token), stop);
        // Opened already: Hoàng Kim Long's slot machine where the round stopped it, for the snapshots and the payout.
        var slot = JackpotRoom(table) && round.Status is XocDiaRoundStatus.Closed or XocDiaRoundStatus.Settled && phase >= XocDiaPhase.Revealing
            ? SlotOf(round, jackpot)
            : ((IReadOnlyList<int> Dice, XocDiaJackpotPopSeen? Popped)?)null;
        var merged = _virtual.Totals(table.Room, totals);
        var clicks = _virtual.Stakes(table.Room, round.Id);
        var guests = _virtual.Guests(table.Room);
        lock (_gate)
        {
            Apply(table, bets, totals, merged, clicks, guests);
            if (slot is { } stopped)
            {
                (table.Dice, table.Popped) = (stopped.Dice, stopped.Popped);
            }

            table.Version++;
        }

        if (bets.Count > 0)
        {
            table.LastBetId = bets[^1].BetId;
        }

        await TellSeatingAsync(table, roundBegins: true, clock, stop);

        table.BettingTold = phase >= XocDiaPhase.Betting ? round.Id : table.BettingTold;
        table.LastBetsTold = round.Status != XocDiaRoundStatus.Open ? round.Id : table.LastBetsTold;
        table.RevealTold = round.Status is XocDiaRoundStatus.Closed or XocDiaRoundStatus.Settled && phase >= XocDiaPhase.Revealing ? round.Id : table.RevealTold;
        table.PaidTold = round.Status == XocDiaRoundStatus.Settled ? round.Id : table.PaidTold;
        table.VoidTold = round.Status == XocDiaRoundStatus.Voided ? round.Id : table.VoidTold;
        foreach (var watcher in WatchersOf(table))
        {
            watcher.Stale();
        }
    }

    /// <summary>
    /// 901: the bets since the last one told — one chip each, under its bettor's name and money — the virtual table's new ones
    /// with them — the seated guests' under their ids, the crowd's last, under no player's (<see cref="CrowdUid"/>), so that
    /// the client flies them from its hidden players and its own chips for each gate's new money too (GV:2344-2396) — and the
    /// gates' totals, the players' and the table's. At <paramref name="lastCall"/> (betting over), every frame of the table
    /// left. The database is read first: a read that fails leaves the virtual table's frames for the next tick.
    /// </summary>
    private async Task TellNewBetsAsync(Table table, XocDiaRoundRecord round, bool lastCall, DateTimeOffset clock, CancellationToken stop)
    {
        var fresh = await _database.BackgroundAsync(token => _store.ReadNamedBetsAfterAsync(round.Id, table.LastBetId, token), stop);
        IReadOnlyDictionary<int, long> totals;
        Dictionary<long, long> money = [];
        if (fresh.Count > 0)
        {
            totals = await _database.BackgroundAsync(token => _store.ReadGateTotalsAsync(round.Id, token), stop);
            money = (await _database.BackgroundBalancesAsync([.. fresh.Select(bet => bet.PlayerId).Distinct()], stop))
                .ToDictionary(balance => balance.PlayerId, balance => balance.Gold);
        }
        else
        {
            lock (_gate)
            {
                totals = table.PlayerTotals;
            }
        }

        var shown = lastCall ? _virtual.Close(table.Room, round.Id) : _virtual.Take(table.Room, round, clock);
        if (fresh.Count == 0 && shown.Guests.Count == 0 && shown.Crowd.Count == 0)
        {
            return;
        }

        var guests = _virtual.Guests(table.Room);
        var names = guests.ToDictionary(guest => guest.Guest.PlayerId, guest => guest);
        var told = fresh
            .GroupBy(bet => bet.PlayerId)
            .Select(group => new XocDiaTuLinhBettor(
                XocDiaTuLinhPlugins.Uid(group.Key),
                group.First().DisplayName,
                money.GetValueOrDefault(group.Key),
                [.. group.Select(bet => new XocDiaTuLinhChip(bet.Gate, bet.Amount))]))
            .ToList();
        told.AddRange(shown.Guests
            .GroupBy(click => click.PlayerId)
            .Where(guest => names.ContainsKey(guest.Key))
            .Select(guest => new XocDiaTuLinhBettor(
                XocDiaTuLinhPlugins.Uid(guest.Key),
                names[guest.Key].Guest.DisplayName,
                names[guest.Key].Money,
                [.. guest.Select(click => new XocDiaTuLinhChip(click.GateId, click.Amount))])));
        if (shown.Crowd.Count > 0)
        {
            told.Add(new XocDiaTuLinhBettor(CrowdUid, string.Empty, 0, [.. shown.Crowd.OrderBy(gate => gate.Key).Select(gate => new XocDiaTuLinhChip(gate.Key, gate.Value))]));
        }

        var merged = _virtual.Totals(table.Room, totals);
        var clicks = _virtual.Stakes(table.Room, round.Id);
        var shownTotals = Enumerable.Range(0, table.Options.Gates).Select(gate => merged.GetValueOrDefault(gate)).ToList();
        if (fresh.Count > 0)
        {
            table.LastBetId = fresh[^1].BetId;
        }

        Tell(table, XocDiaTuLinhFrames.OthersBet(told, shownTotals), () => Apply(table, fresh, totals, merged, clicks, guests));
        _chatter.Betting(table.Room, round.Id, shown.Guests);
    }

    /// <summary>
    /// 908: each player of the round — found by its display name — its money now and what it won (its returns less its
    /// stakes, nothing when it lost), and each guest of the virtual table that clicked, paid on the round's own coins; each
    /// winning gate the room shows, with the players and guests paid on it (by uid). Then the result joins the room's trend.
    /// The database is read first: a read that fails leaves the guests unpaid for the next tick.
    /// </summary>
    private async Task TellPayoutAsync(Table table, XocDiaRoundRecord round, XocDiaJackpotSeen? jackpot, CancellationToken stop)
    {
        var players = await _database.BackgroundAsync(token => _store.ReadRoundPlayersAsync(round.Id, token), stop);
        var bets = await _database.BackgroundAsync(token => _store.ReadRoundBetsAsync(round.Id, token), stop);
        var money = players.Count == 0
            ? []
            : (await _database.BackgroundBalancesAsync([.. players.Select(player => player.PlayerId)], stop))
                .ToDictionary(balance => balance.PlayerId, balance => balance.Gold);

        // Hoàng Kim Long's jackpot as the tick read it: its amount now — the round in it — and, when the round popped it, who it
        // was shared to. The round is the room's newest still: the next opens at its end, after this payout's tick.
        var popped = jackpot?.Popped is { } pop && pop.RoundId == round.Id ? pop : null;

        var payouts = players
            .Select(player => new XocDiaTuLinhPayout(player.DisplayName, money.GetValueOrDefault(player.PlayerId), Math.Max(0, (player.Returned ?? 0) - player.Stake)))
            .ToList();

        // The guests: what they clicked, paid on the round's own coins, once.
        var clicks = _virtual.Stakes(table.Room, round.Id);
        var outcomes = _virtual.Paid(table.Room, round);
        var guests = _virtual.Guests(table.Room);
        var names = guests.ToDictionary(guest => guest.Guest.PlayerId, guest => guest);
        payouts.AddRange(outcomes
            .Where(outcome => names.ContainsKey(outcome.PlayerId))
            .Select(outcome => new XocDiaTuLinhPayout(names[outcome.PlayerId].Guest.DisplayName, names[outcome.PlayerId].Money, Math.Max(0, outcome.Net))));

        var winners = Gates.Winning(round.Draw.Coins)
            .Where(eid => table.Options.Shows(eid))
            .Select(eid => new XocDiaTuLinhGateWinners(
                eid,
                [
                    .. bets.Where(bet => bet.GateId == eid).Select(bet => bet.PlayerId).Distinct()
                        .Concat(clicks.Where(guest => guest.Value.ContainsKey(eid)).Select(guest => guest.Key))
                        .Select(XocDiaTuLinhPlugins.Uid),
                ]))
            .ToList();
        var rt = round.Draw.Coins.WhiteCount;
        table.PaidTold = round.Id;
        Tell(table, XocDiaTuLinhFrames.PayMoney(rt, payouts, winners), () =>
        {
            table.Guests = guests;
            table.History.Add(rt);
            if (table.History.Count > HistoryLength)
            {
                table.History.RemoveRange(0, table.History.Count - HistoryLength);
            }
        });
        if (jackpot is { Pool: var amount })
        {
            // After the payout, which sets every seat's win: a popped jackpot's share then shows as its seat's win (GV:1564, 1677).
            Tell(
                table,
                popped is null
                    ? XocDiaTuLinhFrames.JackpotAmount(amount)
                    : XocDiaTuLinhFrames.JackpotPopped(amount, [.. popped.Shares.Select(share => new JackpotWinnerShown(share.PlayerId, share.Won))]),
                () => table.Jackpot = amount);
        }

        _chatter.Finished(table.Room, round.Id, round.Draw.Coins, outcomes, clicks);
    }

    /// <summary>
    /// 102 for what the room's seated guests say now (<see cref="XocDiaTuLinhBotChatter"/>, <see cref="XocDiaTuLinhSeating.SeatedGuests"/>):
    /// told to the room's zones like a player's line, and never written. A room where no round <paramref name="plays"/> is
    /// heard by nobody: what waits to be said there is dropped, as in a room nobody watches.
    /// </summary>
    private void TellGuestsChat(Table table, bool plays)
    {
        if (!_chatter.Enabled)
        {
            return;
        }

        long roundId;
        long[] listed;
        bool watched;
        lock (_gate)
        {
            roundId = table.Round?.Id ?? 0;
            listed = [.. table.Seating.SeatedGuests()];
            watched = table.Watchers.Count > 0;
        }

        foreach (var line in _chatter.Tick(table.Room, roundId, listed, watched, plays))
        {
            TellChat(table, new XocDiaRoomLine(line.GuestId, line.Text), origin: null);
        }
    }

    /// <summary>
    /// What each zone's list shows of the room, told when it changes (<see cref="XocDiaTuLinhSeating"/>): at a round's beginning —
    /// the guests come and go by session, and the richest of them are the ones listed for the round — and when a zone came or
    /// left; and every zone its hidden users, changed or not, every <see cref="HiddenEvery"/> and <see cref="HiddenAgainAfter"/>
    /// after a zone came. Each zone is told the 200s and the 1105 that take its list from the last told to this one, all at one
    /// version: a snapshot read before it shows the last, and gets them after; one read after shows this, and drops them. The
    /// money of a player who comes into a list is read first.
    /// </summary>
    private async Task TellSeatingAsync(Table table, bool roundBegins, DateTimeOffset clock, CancellationToken stop)
    {
        XocDiaTuLinhSeating seating;
        bool changed;
        bool hiddenAgain;
        lock (_gate)
        {
            seating = table.Seating;
            changed = table.PeopleChanged;
            table.PeopleChanged = false;
            hiddenAgain = _time.GetElapsedTime(table.HiddenToldAt) >= HiddenEvery || (table.HiddenAgainAt != 0 && _time.GetTimestamp() >= table.HiddenAgainAt);
        }

        if (!roundBegins && !changed && !hiddenAgain)
        {
            return;
        }

        try
        {
            await TellSeatingAsync(table, seating, roundBegins, hiddenAgain, clock, stop);
        }
        catch (Exception) when (!stop.IsCancellationRequested)
        {
            // Told at the next tick: a zone that came or left is not forgotten.
            lock (_gate)
            {
                table.PeopleChanged |= changed;
            }

            throw;
        }
    }

    private async Task TellSeatingAsync(Table table, XocDiaTuLinhSeating seating, bool roundBegins, bool hiddenAgain, DateTimeOffset clock, CancellationToken stop)
    {
        var at = _time.GetTimestamp();
        var people = await PeopleAsync(table, anew: false, stop);
        var guests = _virtual.Guests(table.Room);
        // The guests a list may show and the money they sit by: the richest at the round's beginning, as they are then; within
        // the round, the same, less who left.
        IReadOnlyList<XocDiaPerson> listed = roundBegins
            ? [.. guests.Take(XocDiaTuLinhSeating.Listed).Select(guest => new XocDiaPerson(guest.Guest.PlayerId, guest.Guest.DisplayName, guest.Money))]
            : [.. seating.Guests.Where(listedGuest => guests.Any(guest => guest.Guest.PlayerId == listedGuest.PlayerId))];
        var audience = (int)Math.Round(_virtual.Audience(clock) * XocDiaTuLinhVirtualShape.Of(table.Room).AudienceShare);
        var next = new XocDiaTuLinhSeating(people, listed, guests.Count, audience);

        // The players coming into a list: their money read; the guests', the virtual table's.
        var money = guests.ToDictionary(guest => guest.Guest.PlayerId, guest => guest.Money);
        long[] arriving;
        lock (_gate)
        {
            arriving = [.. table.Watchers.SelectMany(watcher => seating.Arriving(next, watcher.PlayerId))
                .Select(person => person.PlayerId).Where(id => !money.ContainsKey(id)).Distinct()];
        }

        if (arriving.Length > 0)
        {
            foreach (var balance in await _database.BackgroundBalancesAsync(arriving, stop))
            {
                money[balance.PlayerId] = balance.Gold;
            }
        }

        var offers = new List<(XocDiaTuLinhWatcher Watcher, List<JsonArray> Frames)>();
        long version;
        XocDiaTold? counter = null;
        XocDiaTuLinhWatcher[] counted = [];
        lock (_gate)
        {
            foreach (var watcher in table.Watchers)
            {
                var frames = seating.ChangesTo(next, watcher.PlayerId, id => money.GetValueOrDefault(id), hiddenAgain);
                if (frames.Count > 0)
                {
                    offers.Add((watcher, frames));
                }
            }

            table.Seating = next;
            table.Guests = guests;
            version = ++table.Version;
            if (hiddenAgain)
            {
                // A zone that came since the decision is told again at its own time.
                table.HiddenToldAt = at;
                table.HiddenAgainAt = table.HiddenAgainAt <= at ? 0 : table.HiddenAgainAt;

                // Hoàng Kim Long's jackpot counter with them: the client never asks for it (its 317 is never sent), so a zone
                // that came is told it here, and every zone again as the hidden users.
                if (JackpotRoom(table) && table.Jackpot is { } amount)
                {
                    counter = new XocDiaTold(XocDiaTuLinhFrames.JackpotAmount(amount));
                    counted = [.. table.Watchers];
                }
            }
        }

        foreach (var (watcher, frames) in offers)
        {
            foreach (var frame in frames)
            {
                watcher.Offer(version, new XocDiaTold(frame));
            }
        }

        foreach (var watcher in counted)
        {
            watcher.Offer(version, counter!);
        }
    }

    /// <summary>
    /// The room's players on this host with the money their places go by: everyone's read now when <paramref name="anew"/> (a
    /// round's beginning), otherwise as read then — a seat changes between two rounds, not as the bets move money — and read
    /// now for whoever came since. Who left is forgotten.
    /// </summary>
    private async Task<List<XocDiaPerson>> PeopleAsync(Table table, bool anew, CancellationToken stop)
    {
        List<(long PlayerId, string DisplayName)> watching;
        lock (_gate)
        {
            watching = [.. table.Watchers.GroupBy(watcher => watcher.PlayerId).OrderBy(player => player.Key)
                .Select(player => (player.Key, player.First().DisplayName))];
        }

        long[] unread = [.. watching.Select(player => player.PlayerId).Where(playerId => anew || !table.PeopleMoney.ContainsKey(playerId))];
        if (unread.Length > 0)
        {
            foreach (var balance in await _database.BackgroundBalancesAsync(unread, stop))
            {
                table.PeopleMoney[balance.PlayerId] = balance.Gold;
            }
        }

        var here = watching.Select(player => player.PlayerId).ToHashSet();
        foreach (var gone in table.PeopleMoney.Keys.Where(playerId => !here.Contains(playerId)).ToList())
        {
            table.PeopleMoney.Remove(gone);
        }

        return [.. watching.Select(player => new XocDiaPerson(player.PlayerId, player.DisplayName, table.PeopleMoney.GetValueOrDefault(player.PlayerId)))];
    }

    /// <summary>The room's settled results, oldest first — read once; each payout told adds its own.</summary>
    private async Task ReadHistoryAsync(Table table, CancellationToken stop)
    {
        var shown = await _database.BackgroundAsync(token => _store.ReadShownRoundsAsync((short)table.Room, HistoryLength, token), stop);
        var history = shown
            .Where(round => round.Status == XocDiaRoundStatus.Settled)
            .Select(round => round.Draw.Coins.WhiteCount)
            .Reverse()
            .ToList();
        lock (_gate)
        {
            table.History = history;
        }

        table.HistoryRead = true;
    }

    /// <summary>
    /// Under _gate, for the snapshots to show: the round's bets as read and the players' totals, the room's totals — theirs and
    /// the virtual table's — and the guests' clicks (each guest's stake on each gate) and money.
    /// </summary>
    private static void Apply(
        Table table,
        IReadOnlyList<XocDiaNamedBet> bets,
        IReadOnlyDictionary<int, long> playerTotals,
        IReadOnlyDictionary<int, long> totals,
        IReadOnlyDictionary<long, IReadOnlyDictionary<int, long>> clicks,
        IReadOnlyList<XocDiaGuestMoney> guests)
    {
        foreach (var bet in bets)
        {
            if (!table.Chips.TryGetValue(bet.PlayerId, out var chips))
            {
                chips = [];
                table.Chips[bet.PlayerId] = chips;
            }

            chips.Add(new XocDiaTuLinhChip(bet.Gate, bet.Amount));
        }

        foreach (var (guest, gates) in clicks)
        {
            table.Chips[guest] = [.. gates.OrderBy(gate => gate.Key).Select(gate => new XocDiaTuLinhChip(gate.Key, gate.Value))];
        }

        foreach (var (gate, total) in totals)
        {
            if (gate >= 0 && gate < table.Totals.Length)
            {
                table.Totals[gate] = total;
            }
        }

        table.PlayerTotals = playerTotals;
        table.Guests = guests;
    }

    /// <summary>
    /// Tells the room one frame: what it changes of the room is applied and the room's version moves in ONE step, so a
    /// snapshot read at any moment shows either both or neither — then every zone of the room is offered it.
    /// </summary>
    private void Tell(Table table, JsonArray frame, Action? apply = null)
    {
        var told = new XocDiaTold(frame);
        XocDiaTuLinhWatcher[] watchers;
        long version;
        lock (_gate)
        {
            apply?.Invoke();
            version = ++table.Version;
            watchers = [.. table.Watchers];
        }

        foreach (var watcher in watchers)
        {
            watcher.Offer(version, told);
        }
    }

    /// <summary>
    /// Tells the room a chat line — what no snapshot shows, the client keeping no chat: kept for a joiner (under
    /// <paramref name="origin"/>, or a new one of this host's) and offered to every zone of the room as a line
    /// (<see cref="XocDiaWatcher.OfferLine"/>), the room's version untouched. Kept and offered under one lock: a joiner is given each
    /// line once, after its snapshot or as a line.
    /// </summary>
    private void TellChat(Table table, XocDiaRoomLine line, string? origin)
    {
        var told = new XocDiaTold(XocDiaTuLinhFrames.Chat(XocDiaTuLinhPlugins.Uid(line.PlayerId), line.Text));
        XocDiaTuLinhWatcher[] watchers;
        lock (_gate)
        {
            if (origin is null)
            {
                table.Chat.Say(line);
            }
            else
            {
                table.Chat.Say(origin, line);
            }

            watchers = [.. table.Watchers];
        }

        foreach (var watcher in watchers)
        {
            watcher.OfferLine(told);
        }
    }

    /// <summary>Tells one player's zones in the room a chat line handed back to its writer: as a line, the room's version untouched.</summary>
    private void TellPlayer(Table table, long playerId, JsonArray frame)
    {
        XocDiaTuLinhWatcher[] watchers;
        lock (_gate)
        {
            watchers = [.. table.Watchers.Where(watcher => watcher.PlayerId == playerId)];
        }

        if (watchers.Length == 0)
        {
            return;
        }

        var told = new XocDiaTold(frame);
        foreach (var watcher in watchers)
        {
            watcher.OfferLine(told);
        }
    }

    private XocDiaTuLinhWatcher[] WatchersOf(Table table)
    {
        lock (_gate)
        {
            return [.. table.Watchers];
        }
    }

    /// <summary>
    /// What one tick read: the chat's new lines — none on the tick that begins the chat, nor when its read failed
    /// (<paramref name="ChatFailure"/>) — and the four rooms' newest rounds.
    /// </summary>
    private sealed record TickReads(XocDiaChatRead? Chat, Exception? ChatFailure, XocDiaRoomsSeen Rooms);

    /// <summary>
    /// One room as the narrator knows it. What a snapshot reads — the round, the clock, the version, the totals, the chips,
    /// the trend, the zones — under the narrator's lock; the rest is the narrator's loop's alone.
    /// </summary>
    private sealed class Table(XocDiaTuLinhRoom room, string plugin, XocDiaTuLinhRoomOptions options, KeptChat<XocDiaRoomLine> chat)
    {
        /// <summary>The room's last lines, kept for a joiner and across a deploy.</summary>
        public KeptChat<XocDiaRoomLine> Chat { get; } = chat;

        public XocDiaTuLinhRoom Room { get; } = room;

        public string Plugin { get; } = plugin;

        public XocDiaTuLinhRoomOptions Options { get; } = options;

        public XocDiaRoundRecord? Round { get; set; }

        /// <summary>The database's clock at the last read, and when it was read on this host's monotonic clock.</summary>
        public DateTimeOffset Clock { get; set; }

        public long ReadAt { get; set; }

        public long Version { get; set; }

        /// <summary>The room's totals by gate as shown: the players' and the virtual table's.</summary>
        public long[] Totals { get; set; } = new long[Gates.All.Count];

        /// <summary>The players' own totals by gate, as last read: the virtual table's are added to them.</summary>
        public IReadOnlyDictionary<int, long> PlayerTotals { get; set; } = new Dictionary<int, long>();

        /// <summary>The round's chips by player — the guests' by gate — as read: what a snapshot shows of the other players.</summary>
        public Dictionary<long, List<XocDiaTuLinhChip>> Chips { get; } = [];

        public List<int> History { get; set; } = [];

        public HashSet<XocDiaTuLinhWatcher> Watchers { get; } = [];

        /// <summary>What the zones' lists show of the room, as last told: its players, the listed guests, the hidden users.</summary>
        public XocDiaTuLinhSeating Seating { get; set; } = XocDiaTuLinhSeating.Empty;

        /// <summary>The virtual table's guests in the room and their money, as last told, the richest first.</summary>
        public IReadOnlyList<XocDiaGuestMoney> Guests { get; set; } = [];

        /// <summary>A zone came or left since the lists were last told: the narrator's next tick tells them.</summary>
        public bool PeopleChanged { get; set; }

        /// <summary>When (this host's monotonic clock) every zone is next told its hidden users, a zone having come: 0 for none.</summary>
        public long HiddenAgainAt { get; set; }

        // The loop's own.
        public bool HistoryRead { get; set; }

        /// <summary>The money each of the room's players here is placed by: read at the round's beginning, or at its coming since.</summary>
        public Dictionary<long, long> PeopleMoney { get; } = [];

        /// <summary>When every zone was last told its hidden users.</summary>
        public long HiddenToldAt { get; set; }

        public long LastBetId { get; set; }

        public long BetsReadAt { get; set; }

        public long BettingTold { get; set; }

        public long LastBetsTold { get; set; }

        public long RevealTold { get; set; }

        public long PaidTold { get; set; }

        public long VoidTold { get; set; }

        /// <summary>Hoàng Kim Long's slot machine as it last stopped — the newest round told opened — while the jackpot runs.</summary>
        public IReadOnlyList<int>? Dice { get; set; }

        /// <summary>The newest opened round's popped ask, if it popped: who its payout tells the jackpot was shared to.</summary>
        public XocDiaJackpotPopSeen? Popped { get; set; }

        /// <summary>The jackpot's amount as last read: the table list's and the counter's; null until read.</summary>
        public long? Jackpot { get; set; }
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "Xóc Đĩa's narrator: the rooms could not be read; tried again at the next tick; {HeldBack} more since the last line")]
        public static partial void ReadFailed(ILogger logger, Exception exception, long heldBack);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Xóc Đĩa's narrator: what {Room} tells could not be read; tried again at the next tick; {HeldBack} more since the last line")]
        public static partial void StepFailed(ILogger logger, Exception exception, XocDiaTuLinhRoom room, long heldBack);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Xóc Đĩa's narrator: a zone's snapshot could not be read; tried again after a pause; {HeldBack} more since the last line")]
        public static partial void SnapshotFailed(ILogger logger, Exception exception, long heldBack);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Xóc Đĩa's narrator: the chat could not be read; tried again at the next tick; {HeldBack} more since the last line")]
        public static partial void ChatFailed(ILogger logger, Exception exception, long heldBack);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Xóc Đĩa's narrator: the virtual table's crowd names could not be read; the roster stays as it was and is read again soon; {HeldBack} more since the last line")]
        public static partial void RosterFailed(ILogger logger, Exception exception, long heldBack);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Xóc Đĩa's chat is written faster than it can be read: {Skipped} lines were skipped unread to take the newest {Taken}; {HeldBack} more such skips since the last line")]
        public static partial void ChatSkipped(ILogger logger, long skipped, int taken, long heldBack);
    }
}
