using System.Text.Json.Nodes;
using Games.XocDia;
using Platform.Core.Identity;
using Platform.GameHost.Games.Bots;
using Platform.GameHost.Games.House;
using Platform.GameHost.Realtime;
using Platform.GameHost.Tables;
using Platform.Infrastructure.Bots;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.Jackpot;
using Platform.Infrastructure.Games.XocDia;
using Platform.Infrastructure.Games.XocDia.SevenGates;
using Platform.Infrastructure.Hosting;
using Platform.Protocol.Tables;
using Platform.Protocol.XocDia.SevenGates;

namespace Platform.GameHost.Games.XocDia.SevenGates;

/// <summary>
/// Tells each of the generation-B Xóc Đĩa's ten rooms (2009, SevenGates: six players' tables, four house rooms) what happens at it, on that client's wire
/// (docs/cong/go88/HOP-DONG-XOC-DIA.md §4–§11). Every game host runs one — whichever host drives the rounds, the database is the
/// truth — and every <see cref="Tick"/> it reads each table's newest round with the database's clock, and tells the sockets
/// bound to the table on THIS host:
/// <list type="bullet">
/// <item>a new round: 904 — with the round's MD5 at a room that shows it (Hổ, Sư, Phụng; §4.1). The client shakes 3 s and counts the betting down itself. A socket that joined during the shake was
///   told to wait: at the start of betting it gets the round in play.</item>
/// <item>while bets are taken: 901 every <see cref="BettingEvery"/> when bets came in — each bettor with what it now holds on the
///   gates it bet on since, and its gold, and the totals of the version's gates — and once more after the close, for the last ones.</item>
/// <item>the round settled: ONE 907 — the result, the payment by uid, every gate the result wins and, at a room that shows the MD5,
///   what hashes to it (<c>rsmd5</c>); the client opens the bowl on it. From then until the next 904 a snapshot shows the bowl open
///   (<c>rsB</c>) and, there, what hashes to the MD5 (<c>rs</c>) — never before (§12).</item>
/// <item>the round refunded: every socket a fresh snapshot (the client has no frame for a refund).</item>
/// <item>who is at the table: 200 as players come into a list and leave it, 206 with the room's count (<c>tTU</c>) when it changes
///   (<see cref="XocDiaSevenGatesSeating"/>); the client seats the seven richest beside itself.</item>
/// <item>"Hũ Phụng", at the Phoenix room while it runs (<see cref="XocDiaSevenGatesJackpot"/>): its meter in every 202 (<c>iJPG</c>,
///   <c>jpa</c>), the meter as last TOLD — it moves only after a 907, by a 917, so that no frame shows a pop before its 907 —; the slot's
///   cells in the 907 and, while the bowl is open, in a 202 (<c>jSRs</c>); a pop's gate and its shares in the 907, the guests' shares
///   added to their money; what the round's virtual table stakes offered to the driver's close (<see cref="XocDiaSevenGatesJackpot.Offer"/>).</item>
/// <item>the chat: 102 for each line written at the table, as <see cref="XocDiaLiveChat"/> lets it be told — as a line
///   (<see cref="XocDiaWatcher.OfferLine"/>) — and the room's last lines in every 202 (<c>cH</c>, <see cref="XocDiaRoomChat"/>).</item>
/// <item>the virtual table (<see cref="XocDiaSevenGatesVirtualTable"/>, OFF for this version — XocDiaSevenGatesHosting): its guests listed and seated with
///   the players, their clicks and the crowd's money told in the 901s and merged into the gates' totals, their payouts in the
///   907, what the seated ones say (<see cref="XocDiaSevenGatesBotChatter"/>) — told, never written: no guest id reaches a store, a
///   balance or the bet writer.</item>
/// </list>
/// A round first seen in its middle (this host started then, or a read came late) is not told as news: its bets are read and the
/// sockets are shown the round as it stands. One table's step that fails holds no other table back, the chat's read that fails
/// holds no table back, and a read that fails is tried at the next tick. Its loop ending while the host runs fails the host
/// (<see cref="BackgroundLoops"/>). It also tells whether its version plays (<see cref="IsOpen"/>), which the lobby and the joins answer from.
/// The game closed by its switch: 910 to the table's sockets (§10) — never Sunwin's 7, a mail notice on this client.
/// </summary>
internal sealed partial class XocDiaSevenGatesNarrator : BackgroundService, IAsyncDisposable
{
    public static readonly TimeSpan Tick = TimeSpan.FromMilliseconds(250);

    /// <summary>How often 901 tells the new bets while a round takes them.</summary>
    public static readonly TimeSpan BettingEvery = TimeSpan.FromMilliseconds(500);

    /// <summary>How often the tables are read while no round plays at any of them (none yet, or the game switched off).</summary>
    public static readonly TimeSpan IdleEvery = TimeSpan.FromSeconds(2);

    /// <summary>How often the virtual table's roster — the crowd's names — is read again: a name made or renamed shows within it.</summary>
    public static readonly TimeSpan RosterEvery = TimeSpan.FromMinutes(5);

    /// <summary>A table's newest round ended this long ago: nothing plays there.</summary>
    private static readonly TimeSpan IdleAfter = TimeSpan.FromSeconds(5);

    /// <summary>The most writers' names kept: past it the names are forgotten and read again as their lines come.</summary>
    private const int NamesKept = 10_000;

    private readonly XocDiaSevenGatesOptions _options;
    private readonly IXocDiaRoundStore _store;
    private readonly IXocDiaChat _chat;
    private readonly IXocDiaSevenGatesNames _names;
    private readonly DatabaseWork _database;
    private readonly BalanceReader _balances;
    private readonly TimeProvider _time;
    private readonly XocDiaMetrics _metrics;
    private readonly ILogger _logger;
    private readonly LogThrottle _failures;
    private readonly LogThrottle _snapshotFailures;
    private readonly LogThrottle _chatSkips;
    private readonly XocDiaLiveChat _liveChat;
    private readonly XocDiaSevenGatesVirtualTable _virtual;
    private readonly XocDiaSevenGatesBotChatter _chatter;
    private readonly XocDiaSevenGatesJackpot _jackpot;
    private readonly IBotKnobs _knobs;
    private readonly CancellationTokenSource _stop = new();
    private readonly Lock _gate = new();
    private readonly Table[] _tables;

    // The chat writers' names (102's dn), under _gate: a player's as its session gives it when it joins here, any other's as the tick
    // read it — "" for an id with no player. Bounded by NamesKept.
    private readonly Dictionary<long, string> _known = [];
    private Task? _loop;
    private Task? _switching;
    private Task? _supervised;

    // The game's switch as this host last read it, refreshed every couple of seconds OFF the narration loop: the close
    // block reads it synchronously. Open until the first read; a failed read keeps the last answer.
    private readonly Platform.GameHost.Tables.GameSwitchCache _switch;
    private int _disposed;
    private long _idleUntil;
    private long _rosterDue;
    private bool _chatBegun;

    // 1 while a table played at the last read of the tables; 0 until one does.
    private int _open;

    public XocDiaSevenGatesNarrator(
        IXocDiaRoundStore store,
        IXocDiaChat chat,
        IXocDiaSevenGatesNames names,
        DatabaseWork database,
        BalanceReader balances,
        IGameSwitches switches,
        XocDiaSevenGatesOptions options,
        XocDiaSevenGatesVirtualTable virtualTable,
        XocDiaSevenGatesBotChatter chatter,
        XocDiaSevenGatesJackpot jackpot,
        TimeProvider time,
        XocDiaMetrics metrics,
        ILogger<XocDiaSevenGatesNarrator> logger,
        BotChatTails tails,
        IBotKnobs knobs)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(virtualTable);
        ArgumentNullException.ThrowIfNull(chatter);
        ArgumentNullException.ThrowIfNull(jackpot);
        options.Owns(store.GameId, "round store");
        options.Owns(chat.GameId, "chat");
        _options = options;
        _store = store;
        _chat = chat;
        _names = names;
        _database = database;
        _switch = new(switches, [options.GameId], time, logger);
        _balances = balances;
        _time = time;
        _metrics = metrics;
        _logger = logger;
        _failures = new LogThrottle(time, TimeSpan.FromSeconds(10));
        _snapshotFailures = new LogThrottle(time, TimeSpan.FromSeconds(10));
        _chatSkips = new LogThrottle(time, TimeSpan.FromSeconds(10));
        _liveChat = new XocDiaLiveChat(time, (short)options.Tables.Count);
        _virtual = virtualTable;
        _chatter = chatter;
        _jackpot = jackpot;
        _knobs = knobs;
        _tables = [.. options.Tables.Select((table, index) => new Table(index, table, options.GateCount, XocDiaRoomChat.Keep(tails, time, options.GameId, index)))];
    }

    /// <summary>
    /// Whether the version plays, as this host last read its tables: a table's newest round live, or ended within the last few seconds
    /// — as it always is while the game's switch is open, a round following the last — and never while it is closed, the driver
    /// opening none. The lobby lists and joins by it; false until a read shows a round, and as it was while a read fails. Read
    /// from the tick's own statement: no read of its own, and none of a database a host without one does not have. Never what
    /// money is decided on — the driver and every bet read the switch and the round.
    /// </summary>
    public bool IsOpen => Volatile.Read(ref _open) == 1;

    public override Task StartAsync(CancellationToken cancellationToken)
    {
        _loop = NarrateAsync(_stop.Token);
        _switching = _switch.RunAsync(_stop.Token);
        _supervised = BackgroundLoops.SuperviseAsync($"{_options.Version.Name}'s narrator", _stop.Token, _loop, _switching);
        return base.StartAsync(cancellationToken);
    }

    /// <summary>Tells the tables until the host is disposed: the sockets still open through the drain still play.</summary>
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

    /// <summary>
    /// Work loop, a join of table <paramref name="table"/> the game accepted: the socket watches the table from now on, and its
    /// first turn is the table's snapshot — after the join's answer, which the socket sends first.
    /// </summary>
    public XocDiaSevenGatesWatcher Join(int table, Session session, IHouseRoomSocket socket)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(socket);
        var state = _tables[table];
        var watcher = new XocDiaSevenGatesWatcher(this, socket, table, session.PlayerId, session.DisplayName, session.AvatarId);
        lock (_gate)
        {
            RememberLocked(session.PlayerId, session.DisplayName);
            state.Watchers.Add(watcher);
            state.PeopleChanged = true;
        }

        _metrics.Watching(1);
        watcher.Stale();
        return watcher;
    }

    /// <summary>A watch disposed: its binding ended. The table forgets it; its player's bets stay in their round.</summary>
    public void Leave(XocDiaSevenGatesWatcher watcher)
    {
        ArgumentNullException.ThrowIfNull(watcher);
        bool left;
        lock (_gate)
        {
            var table = _tables[watcher.Table];
            left = table.Watchers.Remove(watcher);
            table.PeopleChanged |= left;
        }

        if (left)
        {
            _metrics.Watching(-1);
        }
    }

    /// <summary>
    /// Who the lobby's row counts at the table (<c>uC</c>; owner, 2026-10-17: the virtual guests too): the players at it on this
    /// host, each once however many sockets it has there, and the virtual table's guests there now — seated and standing, as the
    /// table shows them since its round began. A count only: a join is decided by the player's gold alone — a guest takes no
    /// player's place — and the client neither blocks nor greys a table by it (TableItemView.ts:120-127, 156-170).
    /// </summary>
    public int PeopleAt(int table)
    {
        lock (_gate)
        {
            var state = _tables[table];
            return state.Watchers.Select(watcher => watcher.PlayerId).Distinct().Count() + state.GuestMoney.Count;
        }
    }

    /// <summary>
    /// The players at the table on this host but <paramref name="except"/>, each once however many sockets it has there: what the
    /// table's 50 places are counted against (docs/cong/go88/HOP-DONG-XOC-DIA.md §2.1) — a guest takes no player's place.
    /// </summary>
    public int PlayersAt(int table, long except)
    {
        lock (_gate)
        {
            return _tables[table].Watchers.Select(watcher => watcher.PlayerId).Where(playerId => playerId != except).Distinct().Count();
        }
    }

    /// <summary>
    /// The jackpot's meter the lobby's row of <paramref name="table"/> shows (300's <c>jpa</c>): at the Phoenix room while "Hũ Phụng" runs, the
    /// meter as last told at the table — none before the table first knew it, nor anywhere else.
    /// </summary>
    public long? JackpotShown(int table)
    {
        if (!_jackpot.ShownAt(table))
        {
            return null;
        }

        lock (_gate)
        {
            return _tables[table].Jackpot;
        }
    }

    /// <summary>
    /// What the virtual table shows at <paramref name="table"/> now, for the admin page: its guests there, and by gate its money — the
    /// guests' clicks and the crowd's, as last told — with how many guests hold some. Null before the table's first round.
    /// </summary>
    public VirtualTableShown? VirtualShown(int table)
    {
        lock (_gate)
        {
            var state = _tables[table];
            if (state.Round is not { } round)
            {
                return null;
            }

            var gates = new List<VirtualGateShown>();
            for (var gate = 0; gate < state.Totals.Length; gate++)
            {
                var money = state.Totals[gate] - state.PlayerTotals.GetValueOrDefault(gate);
                if (money > 0)
                {
                    gates.Add(new VirtualGateShown(gate, money, state.GuestMoney.Keys.Count(guest => state.Stakes.GetValueOrDefault(guest)?.GetValueOrDefault(gate) > 0)));
                }
            }

            return new VirtualTableShown(round.Id, state.GuestMoney.Count, gates);
        }
    }

    /// <summary>
    /// A page of the players' list (915; docs/cong/go88/HOP-DONG-XOC-DIA.md §9): the room as its lists last showed it —
    /// <paramref name="self"/> first, then the richest — page <paramref name="index"/> of <paramref name="size"/>, and how many there
    /// are in all. Memory only: the money a list places its people by, never a balance read.
    /// </summary>
    public (IReadOnlyList<XocDiaSevenGatesPerson> Page, int Total) PeopleListed(int table, long self, int size, int index)
    {
        IReadOnlyList<XocDiaPerson> everyone;
        lock (_gate)
        {
            everyone = _tables[table].Seating.Everyone(self);
        }

        var first = (long)index * size;
        return (
            first >= everyone.Count
                ? []
                : [.. everyone.Skip((int)first).Take(size).Select(person => new XocDiaSevenGatesPerson(person.PlayerId, person.DisplayName, person.Money, Avatars.NameFor(person.PlayerId, person.AvatarId)))],
            everyone.Count);
    }

    /// <summary>The table's round taking bets as this host last read it; null when none (the store decides, under its lock, whatever this says).</summary>
    public XocDiaRoundRecord? OpenRound(int table)
    {
        lock (_gate)
        {
            return _tables[table].Round is { Status: XocDiaRoundStatus.Open } round ? round : null;
        }
    }

    /// <summary>The table's round whose money is not done (open, closed, frozen to void) as this host last read it; null when none.</summary>
    public XocDiaRoundRecord? LiveRound(int table)
    {
        lock (_gate)
        {
            return _tables[table].Round is { IsLive: true } round ? round : null;
        }
    }

    /// <summary>A watcher fell behind (<paramref name="reason"/>: "overflow" or "queue-full"): its next turn is a snapshot.</summary>
    public void FellBehind(string reason) => _metrics.FellBehind(reason);

    public void SnapshotFailed(Exception exception)
    {
        if (_snapshotFailures.TryWrite(out var heldBack))
        {
            Log.SnapshotFailed(_logger, exception, _options.Version.Name, heldBack);
        }
    }

    /// <summary>A pause on the narrator's clock that ends with the host.</summary>
    public Task PauseAsync(TimeSpan pause) => Task.Delay(pause, _time, _stop.Token);

    /// <summary>
    /// The table's snapshot (202) for <paramref name="watcher"/>: the round as the narrator last read it; the socket's own player
    /// first — its stakes read from the database by key, a bet another host took being its own as much — then the others its
    /// list shows, each with its money — a player's read now, a guest's the virtual table's: never a balance read — and, while
    /// the round takes bets, what it holds as last read; everyone in the room counted (<c>tTU</c>).
    /// The round's result is in the soi cầu once its 907 was told, never before: the client opens the bowl on the 907 — and the bowl
    /// shows open (<c>rsB</c>) only while the round of that 907 is the table's newest and settled (docs/cong/go88/HOP-DONG-XOC-DIA.md §12).
    /// At the Phoenix room while "Hũ Phụng" runs: the meter as last told — read now, the first time, before the table knew it — and, with the
    /// bowl open, the slot's cells of that round. And the room's last lines (<c>cH</c>), at every snapshot: the client empties its chat box by it.
    /// </summary>
    public async Task<XocDiaSnapshot> SnapshotAsync(XocDiaSevenGatesWatcher watcher, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(watcher);
        var table = _tables[watcher.Table];
        XocDiaRoundRecord? round;
        DateTimeOffset now;
        long version;
        long[] totals;
        int[] history;
        Dictionary<long, XocDiaSevenGatesStake[]> stakes;
        IReadOnlyList<XocDiaPerson> others;
        long people;
        int? opened;
        IReadOnlyList<int>? openedCells;
        long? jackpot;
        Dictionary<long, long> guestMoney;
        IReadOnlyList<TableChatLine> chat;
        long said;
        bool closing;
        var jackpotShown = _jackpot.ShownAt(watcher.Table);
        lock (_gate)
        {
            round = table.Round;
            now = table.Clock + _time.GetElapsedTime(table.ReadAt);
            version = table.Version;
            totals = [.. table.Totals];
            history = [.. table.History];
            stakes = table.Stakes.ToDictionary(pair => pair.Key, pair => Stakes(pair.Value));
            others = table.Seating.ListOf(watcher.PlayerId);
            people = table.Seating.CountWith(watcher.PlayerId);
            // The bowl its 907 opened, while that round is the newest — never a round that takes bets or is yet to be told.
            opened = round is { Status: XocDiaRoundStatus.Settled } settled && table.Opened is { } bowl && bowl.RoundId == settled.Id ? bowl.WhiteCount : null;
            openedCells = opened is not null && jackpotShown ? table.Opened?.Cells : null;
            jackpot = jackpotShown ? table.Jackpot : null;
            guestMoney = new Dictionary<long, long>(table.GuestMoney);
            // The lines kept up to now, and the newest one's number: those told since follow the snapshot.
            chat = XocDiaRoomChat.History(table.Chat, _knobs.Now(_options.GameId)?.HistoryLines ?? BotChatTails.Keep);
            said = table.Said;
            // The table is closing for its current round: re-offer the closing as a line below, so a socket that
            // overflowed and dropped the Tell-line still leaves after its snapshot (server-39's review).
            closing = round is { } closingRound && table.ClosingToldFor == closingRound.Id;
        }

        var phase = round?.Times.PhaseAt(now);
        var playing = round is { Status: XocDiaRoundStatus.Open } && phase == XocDiaPhase.Betting;
        if (round is { Status: XocDiaRoundStatus.Open } && phase == XocDiaPhase.Shaking)
        {
            // Told to wait; at the start of betting, the round in play with its countdown.
            watcher.WaitsForBettingOf = round.Id;
        }

        // A player waits for this answer: its reads go on the request lane, never the narrator's background one.
        if (jackpotShown && jackpot is null)
        {
            // The table has not known its meter yet (this host's first rounds): the pool now.
            jackpot = await _database.BoundedAsync(token => _jackpot.ReadPoolAsync(token), cancellationToken);
        }

        XocDiaSevenGatesStake[] mine = [];
        if (playing)
        {
            var own = await _database.BoundedAsync(token => _store.ReadPlayerStakesAsync(round!.Id, [watcher.PlayerId], token), cancellationToken);
            if (own.TryGetValue(watcher.PlayerId, out var gates))
            {
                mine = Stakes(gates);
            }
        }

        // The players' money read now; a guest's is the virtual table's — its id never reaches a balance read.
        long[] listed = [watcher.PlayerId, .. others.Select(other => other.PlayerId).Where(playerId => !guestMoney.ContainsKey(playerId))];
        var gold = (await Task.WhenAll(listed.Select(playerId => _balances.AskAsync(playerId, cancellationToken))))
            .ToDictionary(balance => balance.PlayerId, balance => balance.Gold);
        foreach (var (guestId, money) in guestMoney)
        {
            gold[guestId] = money;
        }

        var players = new List<XocDiaSevenGatesPlayer>(listed.Length)
        {
            new(new(watcher.PlayerId, watcher.DisplayName, gold.GetValueOrDefault(watcher.PlayerId), Avatars.NameFor(watcher.PlayerId, watcher.AvatarId)), mine),
        };
        players.AddRange(others.Select(other => new XocDiaSevenGatesPlayer(
            new(other.PlayerId, other.DisplayName, gold.GetValueOrDefault(other.PlayerId), Avatars.NameFor(other.PlayerId, other.AvatarId)),
            playing ? stakes.GetValueOrDefault(other.PlayerId) ?? [] : [])));

        // The newest round's MD5 at a room that shows it; what hashes to it only with that round's bowl open — its 907 told (§12).
        var openBowl = playing ? null : opened;
        var info = new XocDiaSevenGatesTable(
            playing ? XocDiaSevenGatesPhase.Betting : XocDiaSevenGatesPhase.Waiting,
            playing ? Math.Max(0, (long)(round!.Times.Closes - now).TotalMilliseconds) : 0,
            table.Options.Stake,
            totals,
            players,
            people,
            table.Options.Chips,
            history.Length > XocDiaSevenGatesWire.ResultsShown ? history[^XocDiaSevenGatesWire.ResultsShown..] : history,
            openBowl,
            table.Options.Seats,
            table.Options.Md5Shown ? round?.Draw.Md5 : null,
            table.Options.Md5Shown && openBowl is not null ? round!.Draw.Reveal : null,
            jackpot,
            openBowl is not null ? openedCells : null,
            chat);
        if (closing)
        {
            // Offered while the snapshot is read: it survives TakeAsync's RemoveAll (lines are kept) and is taken right
            // after the 202. A duplicate of the Tell-line is harmless — the client leaves on the first.
            watcher.OfferLine(new XocDiaTold(XocDiaSevenGatesFrames.TableClosed()));
        }

        return new XocDiaSnapshot(new XocDiaTold(XocDiaSevenGatesFrames.JoinTableInfo(info)), version, said);
    }

    /// <summary>What a player holds on each gate, as the frames list it: by gate, only what is held.</summary>
    private static XocDiaSevenGatesStake[] Stakes(IReadOnlyDictionary<int, long> gates) =>
        [.. gates.Where(gate => gate.Value > 0).OrderBy(gate => gate.Key).Select(gate => new XocDiaSevenGatesStake(gate.Key, gate.Value))];

    /// <summary>
    /// Every tick ONE permit of the background lane for the tick's two statements (<see cref="ReadAsync"/>): the tables' chat
    /// and their newest rounds. Then the chat is told, and each table's step taken on its read — and
    /// whether any table plays is what <see cref="IsOpen"/> answers. While no round plays at any table, a tick every
    /// <see cref="IdleEvery"/>. Once the host stops, whatever a read in flight then throws ends the loop quietly.
    /// </summary>
    private async Task NarrateAsync(CancellationToken stop)
    {
        using var ticks = new PeriodicTimer(Tick, _time);
        try
        {
            // The tables' lines kept across a deploy, back in their places before the guests say their first.
            foreach (var table in _tables)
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
                    playing = await StepTablesAsync(reads.Tables, stop);
                    Volatile.Write(ref _open, playing ? 1 : 0);
                }
                catch (Exception ex) when (!stop.IsCancellationRequested)
                {
                    if (_failures.TryWrite(out var heldBack))
                    {
                        Log.ReadFailed(_logger, ex, _options.Version.Name, heldBack);
                    }
                }

                if (!playing)
                {
                    _idleUntil = _time.GetTimestamp() + (long)(IdleEvery.TotalSeconds * _time.TimestampFrequency);
                }
            }
            while (await ticks.WaitForNextTickAsync(stop));
        }
        catch (Exception) when (stop.IsCancellationRequested)
        {
            // The host is disposed: a read in flight then may throw its own failure, not a cancellation — never a fault of the host's.
        }
    }

    /// <summary>
    /// The tick's statements, under the one permit of <see cref="NarrateAsync"/>: the chat's, then the six tables'. The chat's
    /// failure is the chat's alone — kept for <see cref="TellChat"/> to log, and the tables read all the same. A narrator that
    /// starts begins the chat at the newest line: the client keeps no chat, and a line is news for a few seconds.
    /// </summary>
    private async Task<TickReads> ReadAsync(CancellationToken token)
    {
        XocDiaChatRead? chat = null;
        Exception? chatFailure = null;
        try
        {
            if (_chatBegun)
            {
                chat = await _chat.ReadUnseenAsync(_liveChat.After, _liveChat.Seen, XocDiaLiveChat.ReadBound, token);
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

        // The names of the lines' writers this host has not named yet, in one statement. Its failure is the names' alone: the lines are
        // told all the same, without a name, and the failure logged (TellChat).
        Exception? namesFailure = null;
        if (chat is { Lines.Count: > 0 } && Unnamed(chat.Lines) is { Length: > 0 } unnamed)
        {
            try
            {
                var names = await _names.ReadAsync(unnamed, token);
                lock (_gate)
                {
                    foreach (var playerId in unnamed)
                    {
                        RememberLocked(playerId, names.GetValueOrDefault(playerId, ""));
                    }
                }
            }
            catch (Exception ex) when (!token.IsCancellationRequested)
            {
                namesFailure = ex;
            }
        }

        return new TickReads(chat, chatFailure, namesFailure, await _store.ReadLatestRoundsSeenAsync(token));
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
                Log.RosterFailed(_logger, ex, _options.Version.Name, heldBack);
            }
        }
    }

    /// <summary>Each table's step on one read of the six, then its lists told, then what its guests say; false when no round plays at any of them.</summary>
    private async Task<bool> StepTablesAsync(XocDiaRoomsSeen seen, CancellationToken stop)
    {
        var playing = false;
        foreach (var table in _tables)
        {
            try
            {
                var plays = await StepAsync(table, seen.Rounds.GetValueOrDefault((short)table.Index), seen.Clock, stop);
                playing |= plays;
                await TellSeatingAsync(table, roundBegins: false, stop);
                TellGuestsChat(table, plays);
            }
            catch (Exception ex) when (!stop.IsCancellationRequested)
            {
                if (_failures.TryWrite(out var heldBack))
                {
                    Log.StepFailed(_logger, ex, _options.Version.Name, table.Name, heldBack);
                }
            }
        }

        return playing;
    }

    /// <summary>
    /// 102 for the lines the tick read, at every table: which are told to their tables now, and which are handed back to their
    /// writers alone, is <see cref="XocDiaLiveChat"/>'s to say. A read that failed is logged here and tried at the next tick.
    /// </summary>
    private void TellChat(TickReads reads)
    {
        if (reads.ChatFailure is { } failure)
        {
            if (_failures.TryWrite(out var heldBack))
            {
                Log.ChatFailed(_logger, failure, _options.Version.Name, heldBack);
            }

            return;
        }

        if (reads.NamesFailure is { } unnamed && _failures.TryWrite(out var namesHeldBack))
        {
            Log.NamesFailed(_logger, unnamed, _options.Version.Name, namesHeldBack);
        }

        if (reads.Chat is not { } read)
        {
            return;
        }

        var turn = _liveChat.Take(read);
        foreach (var line in turn.Live)
        {
            TellChat(_tables[line.Room], line.PlayerId, line.Body, XocDiaRoomChat.OriginOf(line.Id));
        }

        foreach (var line in turn.Held)
        {
            TellPlayer(_tables[line.Room], line.PlayerId, XocDiaSevenGatesFrames.Chat(line.PlayerId, line.Body, NameOf(line.PlayerId)));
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
                Log.ChatSkipped(_logger, _options.Version.Name, turn.Skipped, XocDiaLiveChat.ReadBound, heldBack);
            }
        }
    }

    /// <summary>What a table's newest round, as read at <paramref name="clock"/>, tells; false when no round plays there.</summary>
    private async Task<bool> StepAsync(Table table, XocDiaRoundRecord? newest, DateTimeOffset clock, CancellationToken stop)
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

        if (_jackpot.ShownAt(table.Index) && table.Jackpot is null)
        {
            await KnowJackpotAsync(table, round, stop);
        }

        // The money a list places its people by is read at a round's beginning.
        var players = fresh ? await PeopleAsync(table, anew: true, stop) : [];
        lock (_gate)
        {
            if (fresh)
            {
                table.Totals = new long[_options.GateCount];
                table.PlayerTotals = new Dictionary<int, long>();
                table.Stakes.Clear();
            }

            table.Round = round;
            table.Clock = clock;
            table.ReadAt = readAt;
        }

        if (fresh)
        {
            table.LastBetId = 0;
            // The virtual table's round: its guests for their stay, the seats among them and the table's players by money, and
            // what a round first seen in its middle already bet.
            _virtual.Begin(table.Index, round, clock, players);
            var guests = _virtual.Guests(table.Index);
            lock (_gate)
            {
                table.GuestMoney = guests.ToDictionary(guest => guest.Guest.PlayerId, guest => guest.Money);
            }

            if (_jackpot.ShownAt(table.Index) && round.Status == XocDiaRoundStatus.Open)
            {
                // What the round's virtual table stakes, and whom it names on each gate: the driver's close takes it.
                _jackpot.Offer(round.Id, XocDiaSevenGatesJackpotNames.Of(round.Id, XocDiaSevenGatesJackpot.Salt, _virtual.Planned(table.Index, round.Id), XocDiaSevenGatesWire.Gates));
            }

            if (round.Status == XocDiaRoundStatus.Open && phase == XocDiaPhase.Shaking)
            {
                // The lists change between rounds, as the money moved.
                await TellSeatingAsync(table, roundBegins: true, stop);
                Tell(table, XocDiaSevenGatesFrames.StartGame(table.Options.Md5Shown ? round.Draw.Md5 : null));
            }
            else
            {
                await JoinMidwayAsync(table, round, phase, stop);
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

        if (round.Status == XocDiaRoundStatus.Settled && table.PaidTold != round.Id)
        {
            await TellPayoutAsync(table, round, stop);
        }

        if (round.Status == XocDiaRoundStatus.Voided && table.VoidTold != round.Id)
        {
            table.VoidTold = round.Id;
            // The stakes are back, the guests' as the players': every socket's next snapshot shows the money as it is.
            _virtual.Refunded(table.Index, round.Id);
            var guests = _virtual.Guests(table.Index);
            lock (_gate)
            {
                table.GuestMoney = guests.ToDictionary(guest => guest.Guest.PlayerId, guest => guest.Money);
                table.Version++;
            }

            foreach (var watcher in WatchersOf(table))
            {
                watcher.Stale();
            }
        }

        // The game closed from the operator switch: once this round has shown its result (907 told, or the refund
        // snapshot) and no next round has opened for a while — the game stopped, not a pause between rounds — the sockets
        // at the table are told the game is closing — 910, where the next 904 would have come, its few seconds of grace
        // after (docs/cong/go88/HOP-DONG-XOC-DIA.md §10) — and the client leaves on its popup's OK. Told once per round per
        // table. The switch is read OFF this loop (GameSwitchCache, ~2 s), never in the tick; until the cache has read it once
        // the game is taken as open, so a host that just started never closes a live table on a stale snapshot.
        var resultShown = round.Status == XocDiaRoundStatus.Settled
            ? table.PaidTold == round.Id
            : round.Status == XocDiaRoundStatus.Voided && table.VoidTold == round.Id;
        if (resultShown && table.ClosingToldFor != round.Id && clock > round.Times.Ends + IdleAfter && Watched(table))
        {
            var open = !_switch.ReadClosed(_options.GameId);
            if (!open)
            {
                table.ClosingToldFor = round.Id;
                // As a LINE (version-less, kept through a snapshot refresh like chat): a socket the narrator marks stale
                // still gets the closing after its snapshot. A hard overflow drops lines too, but SnapshotAsync re-offers
                // it (server-39's review); XocDia has no kept-frame path like Bầu Cua's, and refunds rely on the snapshot.
                TellLine(table, XocDiaSevenGatesFrames.TableClosed());
            }
        }

        return round.IsLive || clock <= round.Times.Ends + IdleAfter;
    }

    /// <summary>
    /// A round first seen in its middle: what it holds is known from now on — its bets read, not told — what of it has already
    /// happened is marked told, and the sockets are shown it as it stands.
    /// </summary>
    private async Task JoinMidwayAsync(Table table, XocDiaRoundRecord round, XocDiaPhase phase, CancellationToken stop)
    {
        var bets = await _database.BackgroundAsync(token => _store.ReadNamedBetsAfterAsync(round.Id, 0, token), stop);
        var totals = await _database.BackgroundAsync(token => _store.ReadGateTotalsAsync(round.Id, token), stop);
        long[] bettors = [.. bets.Select(bet => bet.PlayerId).Distinct()];
        var stakes = bettors.Length == 0
            ? new Dictionary<long, IReadOnlyDictionary<int, long>>()
            : await _database.BackgroundAsync(token => _store.ReadPlayerStakesAsync(round.Id, bettors, token), stop);
        var merged = _virtual.Totals(table.Index, totals);
        var clicks = _virtual.Stakes(table.Index, round.Id);
        var guests = _virtual.Guests(table.Index);
        lock (_gate)
        {
            Apply(table, stakes, totals, merged, clicks, guests);
            table.Version++;
        }

        if (bets.Count > 0)
        {
            table.LastBetId = bets[^1].BetId;
        }

        await TellSeatingAsync(table, roundBegins: true, stop);

        table.BettingTold = phase >= XocDiaPhase.Betting ? round.Id : table.BettingTold;
        table.LastBetsTold = round.Status != XocDiaRoundStatus.Open ? round.Id : table.LastBetsTold;
        table.PaidTold = round.Status == XocDiaRoundStatus.Settled ? round.Id : table.PaidTold;
        table.VoidTold = round.Status == XocDiaRoundStatus.Voided ? round.Id : table.VoidTold;
        foreach (var watcher in WatchersOf(table))
        {
            watcher.Stale();
        }
    }

    /// <summary>
    /// 901: the bettors since the last one told, by uid, each with what it now holds on each gate it bet on since — the client flies
    /// the difference with what it drew for a person it lists — and its gold; the virtual table's guests that clicked since, as the
    /// players, their money its own; the seven gates' totals, the players' and the table's — a total's rise no listed person drew
    /// the client flies as an anonymous chip, so the crowd needs no row of its own (docs/cong/go88/HOP-DONG-XOC-DIA.md §7) —; and
    /// everyone in the room (<c>tTU</c>). At <paramref name="lastCall"/> (betting over), every frame of the table left.
    /// The database is read first; a read that fails leaves the bets — and the table's frames — for the next tick.
    /// </summary>
    private async Task TellNewBetsAsync(Table table, XocDiaRoundRecord round, bool lastCall, DateTimeOffset clock, CancellationToken stop)
    {
        var fresh = await _database.BackgroundAsync(token => _store.ReadNamedBetsAfterAsync(round.Id, table.LastBetId, token), stop);
        long[] bettors = [.. fresh.Select(bet => bet.PlayerId).Distinct()];
        IReadOnlyDictionary<int, long> totals;
        IReadOnlyDictionary<long, IReadOnlyDictionary<int, long>> stakes = new Dictionary<long, IReadOnlyDictionary<int, long>>();
        Dictionary<long, long> gold = [];
        if (fresh.Count > 0)
        {
            totals = await _database.BackgroundAsync(token => _store.ReadGateTotalsAsync(round.Id, token), stop);
            stakes = await _database.BackgroundAsync(token => _store.ReadPlayerStakesAsync(round.Id, bettors, token), stop);
            gold = (await _database.BackgroundBalancesAsync(bettors, stop)).ToDictionary(balance => balance.PlayerId, balance => balance.Gold);
        }
        else
        {
            lock (_gate)
            {
                totals = table.PlayerTotals;
            }
        }

        var shown = lastCall ? _virtual.Close(table.Index, round.Id) : _virtual.Take(table.Index, round, clock);
        if (fresh.Count == 0 && shown.Guests.Count == 0 && shown.Crowd.Count == 0)
        {
            return;
        }

        var told = fresh
            .GroupBy(bet => bet.PlayerId)
            .Select(bettor =>
            {
                var held = stakes.GetValueOrDefault(bettor.Key);
                return new XocDiaSevenGatesBettor(
                    bettor.Key,
                    gold.GetValueOrDefault(bettor.Key),
                    [.. bettor.Select(bet => bet.Gate).Distinct().Order()
                        .Select(gate => new XocDiaSevenGatesStake(gate, held?.GetValueOrDefault(gate) ?? 0))
                        .Where(stake => stake.Amount > 0)]);
            })
            .Where(bettor => bettor.Totals.Count > 0)
            .ToList();

        // The guests that clicked since, as the players: each gate clicked with what the guest now holds there in all.
        var guests = _virtual.Guests(table.Index);
        var names = guests.ToDictionary(guest => guest.Guest.PlayerId, guest => guest);
        var clicks = _virtual.Stakes(table.Index, round.Id);
        told.AddRange(shown.Guests
            .GroupBy(click => click.PlayerId)
            .Where(guest => names.ContainsKey(guest.Key) && clicks.ContainsKey(guest.Key))
            .Select(guest => new XocDiaSevenGatesBettor(
                guest.Key,
                names[guest.Key].Money,
                [.. guest.Select(click => click.GateId).Distinct().Order().Select(gate => new XocDiaSevenGatesStake(gate, clicks[guest.Key].GetValueOrDefault(gate)))])));

        var merged = _virtual.Totals(table.Index, totals);
        long[] shownTotals = [.. Enumerable.Range(0, _options.GateCount).Select(gate => merged.GetValueOrDefault(gate))];
        if (fresh.Count > 0)
        {
            table.LastBetId = fresh[^1].BetId;
        }

        int people;
        lock (_gate)
        {
            people = table.Seating.Count;
        }

        Tell(table, XocDiaSevenGatesFrames.OthersBet(shownTotals, told, people), () => Apply(table, stakes, totals, merged, clicks, guests));
        _chatter.Betting(table.Index, round.Id, shown.Guests);
    }

    /// <summary>
    /// 907, once the round is settled: its result (the white coins), each player of the round — found by its uid — with its gold now
    /// and what the round gave it back, each guest of the virtual table that clicked paid on the round's own coins, and every gate the
    /// result wins (docs/cong/go88/HOP-DONG-XOC-DIA.md §8). Then the result joins the table's soi cầu and the bowl shows open until the
    /// next round (<c>rsB</c>). At the Phoenix room while "Hũ Phụng" runs: the slot's cells, and the pop's gate and each payee's share when
    /// the round popped — a guest's added to its money, a guest named only for the crowd's money told as a payee of its share alone —; then
    /// 917, the pool as it stands, the meter told from then on. The database is read first; a read that fails leaves the payout — and the
    /// guests unpaid — for the next tick.
    /// </summary>
    private async Task TellPayoutAsync(Table table, XocDiaRoundRecord round, CancellationToken stop)
    {
        var players = await _database.BackgroundAsync(token => _store.ReadRoundPlayersAsync(round.Id, token), stop);
        var gold = players.Count == 0
            ? []
            : (await _database.BackgroundBalancesAsync([.. players.Select(player => player.PlayerId)], stop))
                .ToDictionary(balance => balance.PlayerId, balance => balance.Gold);

        // The Phoenix room's jackpot: the pop, if the cells pop — the database holds it then (V803) —, and the pool after the round.
        XocDiaSevenGatesSlotShown? slot = null;
        IReadOnlyList<JackpotShare> shares = [];
        long? pot = null;
        if (_jackpot.ShownAt(table.Index))
        {
            int? poppedGate = null;
            if (round.PoppedJackpot)
            {
                var (pop, popShares) = await _database.BackgroundAsync(token => _jackpot.ReadPopAsync(round.Id, token), stop);
                poppedGate = pop.Gate;
                shares = popShares;
            }

            pot = await _database.BackgroundAsync(token => _jackpot.ReadPoolAsync(token), stop);
            slot = new XocDiaSevenGatesSlotShown(XocDiaSevenGatesJackpot.CellsOf(round), poppedGate);
        }

        var walletShares = shares.Where(share => share.Wallet).GroupBy(share => share.PlayerId).ToDictionary(share => share.Key, share => share.Sum(one => one.Won));
        var guestShares = shares.Where(share => !share.Wallet).GroupBy(share => share.PlayerId).ToDictionary(share => share.Key, share => share.Sum(one => one.Won));
        var payees = players
            .Select(player => new XocDiaSevenGatesPayee(
                player.PlayerId, gold.GetValueOrDefault(player.PlayerId), player.Returned ?? 0, walletShares.GetValueOrDefault(player.PlayerId)))
            .ToList();

        // The guests: what they clicked, paid on the round's own coins, once — what it gave them back, the stake included —, and their
        // shares of the pop.
        var clicks = _virtual.Stakes(table.Index, round.Id);
        var outcomes = _virtual.Paid(table.Index, round);
        foreach (var (guestId, won) in guestShares)
        {
            _virtual.Credit(table.Index, round.Id, guestId, won);
        }

        var guests = _virtual.Guests(table.Index);
        var names = guests.ToDictionary(guest => guest.Guest.PlayerId, guest => guest);
        payees.AddRange(outcomes
            .Where(outcome => names.ContainsKey(outcome.PlayerId))
            .Select(outcome => new XocDiaSevenGatesPayee(outcome.PlayerId, names[outcome.PlayerId].Money, outcome.Returned, guestShares.GetValueOrDefault(outcome.PlayerId))));
        payees.AddRange(guestShares
            .Where(share => names.ContainsKey(share.Key) && !outcomes.Any(outcome => outcome.PlayerId == share.Key))
            .OrderBy(share => share.Key)
            .Select(share => new XocDiaSevenGatesPayee(share.Key, names[share.Key].Money, 0, share.Value)));

        // Every gate the result wins, bet on or not: the client sends the chips of a gate not listed to the house.
        int[] winners = [.. Gates.Winning(round.Draw.Coins).Where(gate => _options.Takes(gate)).Select(gate => (int)gate).Order()];
        var rt = round.Draw.Coins.WhiteCount;
        table.PaidTold = round.Id;
        Tell(table, XocDiaSevenGatesFrames.FinishGame(rt, payees, winners, table.Options.Md5Shown ? round.Draw.Reveal : null, slot), () =>
        {
            table.GuestMoney = guests.ToDictionary(guest => guest.Guest.PlayerId, guest => guest.Money);
            table.History.Add(rt);
            if (table.History.Count > XocDiaSevenGatesWire.ResultsShown)
            {
                table.History.RemoveRange(0, table.History.Count - XocDiaSevenGatesWire.ResultsShown);
            }

            // The bowl open, from this 907 until the next round: a snapshot shows it (rsB) — and the slot's cells (jSRs).
            table.Opened = (round.Id, rt, slot?.Cells);
        });
        if (pot is { } after)
        {
            // The meter after the 907, never before it: a pop's pool back to its seed would tell the pop ahead of the bowl.
            Tell(table, XocDiaSevenGatesFrames.JackpotUpdated(after), () => table.Jackpot = after);
        }

        _chatter.Finished(table.Index, round.Id, round.Draw.Coins, outcomes, clicks);
    }

    /// <summary>
    /// The meter the Phoenix room first shows: the pool now — or, when the round that popped it is yet to be told (closed, its 907 to come),
    /// the pot it popped, so that its 907 is what brings the meter down. A read that fails leaves it unknown for the next tick.
    /// </summary>
    private async Task KnowJackpotAsync(Table table, XocDiaRoundRecord round, CancellationToken stop)
    {
        var pot = round is { Status: XocDiaRoundStatus.Closed, PoppedJackpot: true } && table.PaidTold != round.Id
            ? (await _database.BackgroundAsync(token => _jackpot.ReadPopAsync(round.Id, token), stop)).Pop.Amount
                ?? throw new InvalidOperationException($"Xóc Đĩa round {round.Id}'s pop has no amount.")
            : await _database.BackgroundAsync(token => _jackpot.ReadPoolAsync(token), stop);
        lock (_gate)
        {
            table.Jackpot = pot;
        }
    }

    /// <summary>
    /// 102 for what the table's seated guests say now (<see cref="XocDiaSevenGatesBotChatter"/>, <see cref="XocDiaSevenGatesSeating.SeatedGuests"/>):
    /// told to the table's sockets like a player's line — as a line — and kept for a joiner, never written to a store but the room's
    /// tail. A table where no round <paramref name="plays"/>, or nobody watches on this host — unless the bot settings say the guests
    /// talk all the same — is heard by nobody: what waits to be said there is dropped.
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

        foreach (var line in _chatter.Tick(table.Index, roundId, listed, watched, plays, table.History))
        {
            // A guest is named by the virtual table, never read from the players.
            if (_virtual.Guests(table.Index).FirstOrDefault(guest => guest.Guest.PlayerId == line.GuestId) is { } guest)
            {
                lock (_gate)
                {
                    RememberLocked(line.GuestId, guest.Guest.DisplayName);
                }
            }

            TellChat(table, line.GuestId, line.Text, origin: null);
        }
    }

    /// <summary>The writers of <paramref name="lines"/> this host has no name for, at most a read's worth.</summary>
    private long[] Unnamed(IReadOnlyList<XocDiaChatLine> lines)
    {
        lock (_gate)
        {
            return [.. lines.Select(line => line.PlayerId).Distinct().Where(playerId => !_known.ContainsKey(playerId)).Take(XocDiaSevenGatesNameStore.Most)];
        }
    }

    /// <summary>The name a line of <paramref name="playerId"/> is told under: "" for a writer whose name was not read.</summary>
    private string NameOf(long playerId)
    {
        lock (_gate)
        {
            return _known.GetValueOrDefault(playerId, "");
        }
    }

    private void RememberLocked(long playerId, string name)
    {
        if (_known.Count >= NamesKept && !_known.ContainsKey(playerId))
        {
            _known.Clear();
        }

        _known[playerId] = name;
    }

    /// <summary>
    /// What each socket's list shows of the table, told when it changes (<see cref="XocDiaSevenGatesSeating"/>): at a round's
    /// beginning — the money moved, and the guests come and go by their stays, the richest of them listed for the round — and
    /// when a socket came or left. Each socket is told the 200s and the 1105 that take its list
    /// from the last told to this one, all at one version: a snapshot read before it shows the last and gets them after; one
    /// read after shows this one and drops them.
    /// </summary>
    private async Task TellSeatingAsync(Table table, bool roundBegins, CancellationToken stop)
    {
        bool changed;
        XocDiaSevenGatesSeating seating;
        lock (_gate)
        {
            changed = table.PeopleChanged;
            table.PeopleChanged = false;
            seating = table.Seating;
        }

        if (!roundBegins && !changed)
        {
            return;
        }

        try
        {
            // The guests a list may show and the money they sit by: the richest at the round's beginning, as they are then;
            // within the round, the same, less who left.
            var people = await PeopleAsync(table, anew: false, stop);
            var guests = _virtual.Guests(table.Index);
            IReadOnlyList<XocDiaPerson> listed = roundBegins
                ? [.. guests.Take(XocDiaSevenGatesSeating.Listed).Select(guest => new XocDiaPerson(guest.Guest.PlayerId, guest.Guest.DisplayName, guest.Money))]
                : [.. seating.Guests.Where(listedGuest => guests.Any(guest => guest.Guest.PlayerId == listedGuest.PlayerId))];
            var next = new XocDiaSevenGatesSeating(people, listed, guests.Count);
            var offers = new List<(XocDiaSevenGatesWatcher Watcher, List<JsonArray> Frames)>();
            long version;
            lock (_gate)
            {
                foreach (var watcher in table.Watchers)
                {
                    var frames = table.Seating.ChangesTo(next, watcher.PlayerId);
                    if (frames.Count > 0)
                    {
                        offers.Add((watcher, frames));
                    }
                }

                table.Seating = next;
                version = ++table.Version;
            }

            foreach (var (watcher, frames) in offers)
            {
                foreach (var frame in frames)
                {
                    watcher.Offer(version, new XocDiaTold(frame));
                }
            }
        }
        catch (Exception) when (!stop.IsCancellationRequested)
        {
            // Told at the next tick: a socket that came or left is not forgotten.
            lock (_gate)
            {
                table.PeopleChanged |= changed;
            }

            throw;
        }
    }

    /// <summary>
    /// The table's players on this host with the money their places go by: everyone's read now when <paramref name="anew"/> (a
    /// round's beginning), otherwise as read then — a list changes between two rounds, not as the bets move money — and read now
    /// for whoever came since. Who left is forgotten.
    /// </summary>
    private async Task<List<XocDiaPerson>> PeopleAsync(Table table, bool anew, CancellationToken stop)
    {
        List<(long PlayerId, string DisplayName, short? AvatarId)> watching;
        lock (_gate)
        {
            watching = [.. table.Watchers.GroupBy(watcher => watcher.PlayerId).OrderBy(player => player.Key)
                .Select(player => (player.Key, player.First().DisplayName, player.First().AvatarId))];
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

        return [.. watching.Select(player => new XocDiaPerson(
            player.PlayerId, player.DisplayName, table.PeopleMoney.GetValueOrDefault(player.PlayerId), player.AvatarId))];
    }

    /// <summary>The table's settled results for the soi cầu, oldest first — read once; each payout told adds its own.</summary>
    private async Task ReadHistoryAsync(Table table, CancellationToken stop)
    {
        var shown = await _database.BackgroundAsync(token => _store.ReadShownRoundsAsync((short)table.Index, XocDiaSevenGatesWire.ResultsShown, token), stop);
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
    /// Under _gate, for the snapshots to show: the gates' totals — the players' (<paramref name="playerTotals"/>, kept for the next
    /// 901 the virtual table tells alone) and the table's (<paramref name="merged"/>) — what each bettor read and each guest holds,
    /// and the guests' money.
    /// </summary>
    private static void Apply(
        Table table,
        IReadOnlyDictionary<long, IReadOnlyDictionary<int, long>> stakes,
        IReadOnlyDictionary<int, long> playerTotals,
        IReadOnlyDictionary<int, long> merged,
        IReadOnlyDictionary<long, IReadOnlyDictionary<int, long>> clicks,
        IReadOnlyList<XocDiaGuestMoney> guests)
    {
        foreach (var (playerId, gates) in stakes)
        {
            table.Stakes[playerId] = gates;
        }

        foreach (var (guestId, gates) in clicks)
        {
            table.Stakes[guestId] = gates;
        }

        table.PlayerTotals = playerTotals;
        foreach (var (gate, total) in merged)
        {
            if (gate >= 0 && gate < table.Totals.Length)
            {
                table.Totals[gate] = total;
            }
        }

        table.GuestMoney = guests.ToDictionary(guest => guest.Guest.PlayerId, guest => guest.Money);
    }

    /// <summary>
    /// Tells the table one frame: what it changes of the table is applied and the table's version moves in ONE step, so a snapshot
    /// read at any moment shows either both or neither — then every socket of the table is offered it.
    /// </summary>
    private void Tell(Table table, JsonArray frame, Action? apply = null)
    {
        var told = new XocDiaTold(frame);
        XocDiaSevenGatesWatcher[] watchers;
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
    /// Tells the table a chat line: kept for its snapshots' <c>cH</c> (under <paramref name="origin"/>, or a new one of this host's) with
    /// the name it is told under, numbered, and offered to every socket of the table as a line, the table's version untouched. Kept and
    /// numbered under one lock: a socket is given each line once, in a snapshot or as a line.
    /// </summary>
    private void TellChat(Table table, long writerId, string text, string? origin)
    {
        var line = new XocDiaRoomLine(writerId, NameOf(writerId), text);
        var told = new XocDiaTold(XocDiaSevenGatesFrames.Chat(line.PlayerId, line.Text, line.DisplayName));
        XocDiaSevenGatesWatcher[] watchers;
        long said;
        lock (_gate)
        {
            said = ++table.Said;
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
            watcher.OfferLine(told, said);
        }
    }

    /// <summary>Tells the table a line — what no snapshot shows: offered to every socket of the table as a line, the table's version untouched.</summary>
    private void TellLine(Table table, JsonArray frame)
    {
        var told = new XocDiaTold(frame);
        foreach (var watcher in WatchersOf(table))
        {
            watcher.OfferLine(told);
        }
    }

    /// <summary>Tells one player's sockets at the table a chat line handed back to its writer: as a line, the table's version untouched.</summary>
    private void TellPlayer(Table table, long playerId, JsonArray frame)
    {
        XocDiaSevenGatesWatcher[] watchers;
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

    private XocDiaSevenGatesWatcher[] WatchersOf(Table table)
    {
        lock (_gate)
        {
            return [.. table.Watchers];
        }
    }

    private bool Watched(Table table)
    {
        lock (_gate)
        {
            return table.Watchers.Count > 0;
        }
    }

    /// <summary>
    /// What one tick read: the chat's new lines — none on the tick that begins the chat, nor when its read failed
    /// (<paramref name="ChatFailure"/>) —, why their writers' names could not be read (<paramref name="NamesFailure"/>), and the six
    /// tables' newest rounds.
    /// </summary>
    private sealed record TickReads(XocDiaChatRead? Chat, Exception? ChatFailure, Exception? NamesFailure, XocDiaRoomsSeen Tables);

    /// <summary>
    /// One table as the narrator knows it. What a snapshot reads — the round, the clock, the version, the totals, the stakes,
    /// the soi cầu, the sockets, the lists — under the narrator's lock; the rest is the narrator's loop's alone.
    /// </summary>
    private sealed class Table(int index, XocDiaSevenGatesTableOptions options, int gates, KeptChat<XocDiaRoomLine> chat)
    {
        public int Index { get; } = index;

        /// <summary>The table's last lines, kept for a joiner and across a deploy.</summary>
        public KeptChat<XocDiaRoomLine> Chat { get; } = chat;

        /// <summary>The lines told at the table since this host began: the newest one's number.</summary>
        public long Said { get; set; }

        public XocDiaSevenGatesTableOptions Options { get; } = options;

        public string Name { get; } = XocDiaSevenGatesTables.Name(options.Stake);

        public XocDiaRoundRecord? Round { get; set; }

        /// <summary>The database's clock at the last read, and when it was read on this host's monotonic clock.</summary>
        public DateTimeOffset Clock { get; set; }

        public long ReadAt { get; set; }

        public long Version { get; set; }

        /// <summary>The totals of the version's gates as last told, by eid: the players' and the virtual table's.</summary>
        public long[] Totals { get; set; } = new long[gates];

        /// <summary>The players' totals by gate as last read: what a 901 the virtual table tells alone merges with.</summary>
        public IReadOnlyDictionary<int, long> PlayerTotals { get; set; } = new Dictionary<int, long>();

        /// <summary>Each guest of the virtual table's money now, as last told: what a snapshot shows of a listed guest.</summary>
        public Dictionary<long, long> GuestMoney { get; set; } = [];

        /// <summary>What each bettor read — and each guest — holds on each gate this round: what a snapshot shows of the others.</summary>
        public Dictionary<long, IReadOnlyDictionary<int, long>> Stakes { get; } = [];

        public List<int> History { get; set; } = [];

        public HashSet<XocDiaSevenGatesWatcher> Watchers { get; } = [];

        /// <summary>What the sockets' lists show of the table, as last told.</summary>
        public XocDiaSevenGatesSeating Seating { get; set; } = XocDiaSevenGatesSeating.Empty;

        /// <summary>A socket came or left since the lists were last told: the narrator's next tick tells them.</summary>
        public bool PeopleChanged { get; set; }

        // The loop's own.
        public bool HistoryRead { get; set; }

        /// <summary>The money each of the table's players here is placed by: read at the round's beginning, or at its coming since.</summary>
        public Dictionary<long, long> PeopleMoney { get; } = [];

        public long LastBetId { get; set; }

        public long BetsReadAt { get; set; }

        public long BettingTold { get; set; }

        public long LastBetsTold { get; set; }

        public long PaidTold { get; set; }

        public long VoidTold { get; set; }

        /// <summary>The round this table told its closing notice for: once the version is closed, the sockets are told once.</summary>
        public long ClosingToldFor { get; set; }

        /// <summary>
        /// The round whose 907 opened the bowl, its white coins and — at the Phoenix room while its jackpot runs — its slot's cells: what a
        /// snapshot shows open (<c>rsB</c>, <c>jSRs</c>) while that round is the newest.
        /// </summary>
        public (long RoundId, int WhiteCount, IReadOnlyList<int>? Cells)? Opened { get; set; }

        /// <summary>The jackpot's meter as last told at the Phoenix room (202's and 300's <c>jpa</c>): moved by a 917 after a 907 alone; null until known.</summary>
        public long? Jackpot { get; set; }
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "{Game}'s narrator: the tables could not be read; tried again at the next tick; {HeldBack} more since the last line")]
        public static partial void ReadFailed(ILogger logger, Exception exception, string game, long heldBack);

        [LoggerMessage(Level = LogLevel.Warning, Message = "{Game}'s narrator: what {Table} tells could not be read; tried again at the next tick; {HeldBack} more since the last line")]
        public static partial void StepFailed(ILogger logger, Exception exception, string game, string table, long heldBack);

        [LoggerMessage(Level = LogLevel.Warning, Message = "{Game}'s narrator: a socket's snapshot could not be read; tried again after a pause; {HeldBack} more since the last line")]
        public static partial void SnapshotFailed(ILogger logger, Exception exception, string game, long heldBack);

        [LoggerMessage(Level = LogLevel.Warning, Message = "{Game}'s narrator: the chat could not be read; tried again at the next tick; {HeldBack} more since the last line")]
        public static partial void ChatFailed(ILogger logger, Exception exception, string game, long heldBack);

        [LoggerMessage(Level = LogLevel.Warning, Message = "{Game}'s chat is written faster than it can be read: {Skipped} lines were skipped unread to take the newest {Taken}; {HeldBack} more such skips since the last line")]
        public static partial void ChatSkipped(ILogger logger, string game, long skipped, int taken, long heldBack);

        [LoggerMessage(Level = LogLevel.Warning, Message = "{Game}'s narrator: the chat writers' names could not be read; their lines are told without a name and the names read again with their next lines; {HeldBack} more since the last line")]
        public static partial void NamesFailed(ILogger logger, Exception exception, string game, long heldBack);

        [LoggerMessage(Level = LogLevel.Warning, Message = "{Game}'s narrator: the virtual table's crowd names could not be read; the roster stays as it was and is read again soon; {HeldBack} more since the last line")]
        public static partial void RosterFailed(ILogger logger, Exception exception, string game, long heldBack);
    }
}
