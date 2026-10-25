using System.Text.Json.Nodes;
using Platform.GameHost.Realtime;
using Platform.GameHost.Tables;
using Platform.Infrastructure.Tables;
using Platform.Protocol.Tables;

namespace Platform.GameHost.Tests.Tables;

/// <summary>
/// No deadlock at "ready" and "start" (docs/THIET-KE-P6.md §8, check V14). The real client decides what a player CAN
/// press from the frames it has read, and it looks at its buttons at very few moments (TLFS:614-633, 1460-1477; observed
/// by probe S1). The frame core is played here against a model of those buttons: every order of joining, pressing
/// "ready", leaving, dropping, coming back and taking the seat over on a new socket, to a given depth, for tables of two
/// to four — and from EVERY state reached, players who press what their screens show them get a round dealt.
/// </summary>
/// <remarks>
/// A START that is REFUSED is an action of the search too (review FC-1): the click hides the button before the server
/// has said a word (TLFS:250-254), an error frame is a toast and nothing else, and the page looks at the button again
/// only when a "ready" of somebody else ARRIVES (TLFS:631) — which is why the table tells the owner the ready marks
/// again after every refusal that leaves it waiting (observed on the real client by probe S11). Two refusals are
/// played: the game's switch closed by the operator, and a pool with no round id (the database was away).
/// <para>A page that falls SILENT is an action of a second search (review FC2-2): its tab is hidden — no ping any more
/// (probe S2), every frame still read, a snapshot still answered with a cmd 5 when "auto ready" is on (probe S11-g), and
/// nothing pressed. When its player comes back to the tab at a waiting table the client leaves the table by itself
/// (TLFS:520-521): "leave" is that. There the claim is about the pages somebody is behind.</para>
/// <para>And TIME PASSING is an action of that second search (step P6.4b, the idle policy): a little over a minute in
/// which nobody presses anything — the table looks at itself, takes the marks and then the seats of the pages that are
/// not there, puts out a page that is there and never said "ready", and gives itself to another seat when its owner
/// does not start. A page reads what that tells it as it reads everything else: a leave frame puts it at the table
/// list.</para>
/// </remarks>
public sealed class TableReadyStartModelTests
{
    /// <summary>The longest order of actions tried, by the number of players: the widest tree is the shallowest.</summary>
    private static readonly (int Players, int Places, int Depth)[] Trees = [(2, 2, 7), (3, 4, 6), (4, 4, 5)];

    /// <summary>The same for the search with silent pages. Two alive pages beside a silent one need three players: the depth goes there.</summary>
    private static readonly (int Players, int Places, int Depth)[] SilentTrees = [(2, 2, 6), (3, 4, 7), (4, 4, 5)];

    /// <summary>What refuses a start in a run of the search.</summary>
    public enum Refusal
    {
        /// <summary>The operator closes the game's switch, and opens it again: an action each, at any state.</summary>
        GameClosed,

        /// <summary>The pool has no round id from the start — the database was away — until it fills: an action, once.</summary>
        NoRoundId,
    }

    [Theory]
    [InlineData(false, Refusal.GameClosed)]
    [InlineData(true, Refusal.GameClosed)]
    [InlineData(false, Refusal.NoRoundId)]
    [InlineData(true, Refusal.NoRoundId)]
    public async Task From_every_state_a_waiting_table_can_reach_players_who_press_what_they_are_shown_get_a_round_dealt(bool autoReady, Refusal refusal)
    {
        var states = 0;
        var driven = 0;
        var refused = 0;
        var afterRefusal = 0;
        foreach (var (players, places, depth) in Trees)
        {
            var paths = new Stack<string[]>();
            paths.Push([]);
            while (paths.TryPop(out var path))
            {
                var table = await Table.ReplayAsync(path, players, places, autoReady, refusal);
                await using var world = table.World;
                states++;
                refused += table.RefusedLast ? 1 : 0;
                var where = $"{players} player(s), auto ready {autoReady}, {refusal}, after [{string.Join(", ", path)}]";
                Assert.True(table.Violations.Count == 0, $"{where}: {string.Join("; ", table.Violations)}");

                if (path.Length < depth)
                {
                    foreach (var action in table.Enabled())
                    {
                        paths.Push([.. path, action]);
                    }
                }

                // From here, everybody presses what their screen shows — and a table with two present gets its round.
                if (table.Present >= 2)
                {
                    driven++;
                    afterRefusal += table.Refusals > 0 ? 1 : 0;
                    Assert.True(await table.DriveToADealAsync(), $"{where}: nobody can press anything that gets a round dealt. {table.Describe()}");
                    Assert.True(table.Violations.Count == 0, $"{where}: {string.Join("; ", table.Violations)}");
                }
            }
        }

        // The search saw what it claims: thousands of states, a deal to reach from hundreds of them — and, among those,
        // hundreds that lie behind a start the table REFUSED while somebody was ready.
        Assert.True(states > 5_000 && driven > states / 5, $"{states} states, {driven} driven to a deal");
        Assert.True(refused > 100 && afterRefusal > 100, $"{refused} paths end in a refused start; {afterRefusal} states driven to a deal lie behind one");
    }

    /// <summary>
    /// With seats nobody is behind (review FC2-2). From every state the search reaches, when TWO pages or more are alive
    /// — bound, and pinging — and each presses what it is shown, a round is dealt: a seat that is ready and silent holds
    /// nobody up, and a table whose owner is silent passes to somebody who is there at its next turn.
    /// </summary>
    /// <remarks>
    /// In ONE state nobody alive has anything to press, and the search pins it exactly: the OWNER is silent and no alive
    /// page is shown a button — every one of them said "ready" before the owner went. No frame of a player reaches such
    /// a table. Its own clock ends it (step P6.4b): time passes, the table looks at itself, finds its owner gone and
    /// gives itself to a seat somebody is behind — and from there the round is dealt, nobody having done anything but
    /// wait.
    /// <para>And WHAT THE OWNER SEES IS WHAT A START DEALS. That claim does not need two alive pages — the stuck table of
    /// the review was an owner alone with seats that were ready and silent — so it is checked apart, from every state in
    /// which an alive owner is shown START over the mark of a seat nobody is behind: the owner presses. Either a round is
    /// dealt, or — the start refused — its page shows no such mark any more, and START only if an alive seat is marked.
    /// A hidden page that answers the fresh snapshot with a "ready" of its own ("auto ready") does not bring its mark
    /// back. Nor is a hand ever dealt to a page nobody is behind.</para>
    /// </remarks>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task With_silent_seats_everybody_alive_who_presses_what_they_are_shown_gets_a_round_dealt_whenever_two_of_them_are_there(bool autoReady)
    {
        var states = 0;
        var withSilence = 0;
        var driven = 0;
        var idleOwner = 0;
        var startsOverASilentMark = 0;
        var refusedOverASilentMark = 0;
        foreach (var (players, places, depth) in SilentTrees)
        {
            var paths = new Stack<string[]>();
            paths.Push([]);
            while (paths.TryPop(out var path))
            {
                var table = await Table.ReplayAsync(path, players, places, autoReady, Refusal.GameClosed, silence: true);
                await using var world = table.World;
                states++;
                var where = $"{players} player(s), auto ready {autoReady}, after [{string.Join(", ", path)}]";
                Assert.True(table.Violations.Count == 0, $"{where}: {string.Join("; ", table.Violations)}");

                if (path.Length < depth)
                {
                    foreach (var action in table.Enabled())
                    {
                        paths.Push([.. path, action]);
                    }
                }

                // What the owner sees is what a start deals: from the state itself, on a table of its own.
                if (table.AliveOwner is var owner and >= 0 && table.ShowsStartOverASilentMark(owner))
                {
                    startsOverASilentMark++;
                    var probe = await Table.ReplayAsync(path, players, places, autoReady, Refusal.GameClosed, silence: true);
                    await using var probed = probe.World;
                    if (!await probe.StartAsync(owner))
                    {
                        refusedOverASilentMark++;
                        Assert.False(probe.ShowsASilentSeatAsReady(owner), $"{where}: after a start that dealt nothing the owner's page still shows as ready a seat nobody is behind. {probe.Describe()}");
                        Assert.True(!probe.ShowsStart(owner) || probe.ShowsAnAliveSeatAsReady(owner), $"{where}: after a start that dealt nothing the owner is shown START again with nobody to deal to. {probe.Describe()}");
                    }

                    Assert.True(probe.Violations.Count == 0, $"{where}: {string.Join("; ", probe.Violations)}");
                }

                if (table.Alive < 2)
                {
                    continue;
                }

                withSilence += table.Silent > 0 ? 1 : 0;
                driven++;
                if (!await table.DriveToADealAsync())
                {
                    // The one state the frame's core leaves to the idle policy — and nothing else.
                    idleOwner++;
                    Assert.True(table.OwnerIsSilent && !table.AnybodyAliveIsShownAButton, $"{where}: two alive pages, nobody can press anything that gets a round dealt, and it is not the silent owner's table. {table.Describe()}");

                    // Nobody does anything: the table's own clock gives it to somebody who is there.
                    await table.DoAsync("wait");
                    Assert.True(table.Alive >= 2 && await table.DriveToADealAsync(), $"{where}: a silent owner's table did not pass to an alive seat by its own clock. {table.Describe()}");
                }

                Assert.True(table.Violations.Count == 0, $"{where}: {string.Join("; ", table.Violations)}");
            }
        }

        // The search saw what it claims: tens of thousands of states, thousands of them driven to a deal with a silent
        // page at the table, and the silent owner's table among them (98,631 / 34,445 / 6,197 / 31 without "auto ready";
        // 110,545 / 41,506 / 6,668 / 760 with it).
        Assert.True(states > 80_000 && driven > states / 4 && withSilence > 5_000 && idleOwner > 20, $"{states} states, {driven} driven to a deal, {withSilence} of them with a silent page, {idleOwner} tables of a silent owner");

        // And the owner's start over the mark of a silent seat was pressed, and refused, often enough to mean something
        // (965 pressed / 903 refused without "auto ready"; 6,060 / 4,155 with it — fewer a state than before the idle
        // policy: the table's own look takes such a mark back at its next turn).
        Assert.True(startsOverASilentMark > 500 && refusedOverASilentMark > 500, $"{startsOverASilentMark} starts pressed over the mark of a silent seat, {refusedOverASilentMark} of them refused");
    }

    /// <summary>What ONE page shows and may press, as the client decides it from the frames it has read.</summary>
    private sealed class Page(long playerId, bool autoReady)
    {
        private readonly string _me = TableWire.Uid(playerId);
        private readonly Dictionary<string, bool> _ready = [];
        private int _read;
        private bool _playing;
        private bool _watching;

        public long PlayerId { get; } = playerId;

        /// <summary>The uid the frames name this page's player by.</summary>
        public string Uid => _me;

        /// <summary>The seats this page shows as ready, by uid.</summary>
        public IEnumerable<string> Marked => _ready.Where(mark => mark.Value).Select(mark => mark.Key);

        public TestSeat? Seat { get; private set; }

        /// <summary>The page is at the table, and its socket is the one bound to its seat.</summary>
        public bool Bound { get; private set; }

        /// <summary>The tab is hidden: the page reads every frame, pings no more and presses nothing.</summary>
        public bool Hidden { get; private set; }

        /// <summary>Somebody is behind the page: at the table, bound, and pinging.</summary>
        public bool Alive => AtTable && Bound && !Hidden;

        public bool AtTable { get; private set; }

        public bool IsOwner { get; private set; }

        public bool ReadyButton { get; private set; }

        public bool StartButton { get; private set; }

        /// <summary>"Auto ready" is on and the page decided to say "ready" by itself.</summary>
        public bool WantsReady { get; set; }

        /// <summary>Hands the page was dealt since this was last asked.</summary>
        public int Dealt { get; set; }

        /// <summary>Error frames the page has read: each is a toast.</summary>
        public int Toasts { get; private set; }

        public List<string> Violations { get; } = [];

        /// <summary>A new socket: the client wipes its table (initUI) and waits for the snapshot.</summary>
        public void Open(TestSeat seat)
        {
            Seat = seat;
            Bound = true;
            AtTable = true;
            _read = 0;
            _ready.Clear();
            ReadyButton = false;
            StartButton = false;
            _playing = false;
            _watching = false;
            IsOwner = false;
            Hidden = false;
        }

        /// <summary>The tab was hidden long enough ago: its socket's last ping is older than the table's policy allows.</summary>
        public void Hide()
        {
            Hidden = true;
            Seat!.Watch.LastPingAgo = TablePolicy.Default.AliveWithin + TimeSpan.FromMilliseconds(1);
        }

        public void Dropped() => Bound = false;

        public void Left()
        {
            Bound = false;
            AtTable = false;
        }

        /// <summary>The click hides the button; the command it sends is the same as "ready".</summary>
        public void PressedStart() => StartButton = false;

        /// <summary>The page's own end-of-result timer: back to "waiting", before the server's result phase is over.</summary>
        public void ResultShown()
        {
            // A hidden page's engine is paused (probe S2): its timer does not run.
            if (AtTable && Bound && !Hidden)
            {
                _playing = false;
                _watching = false;
                PrepareNewGame();
            }
        }

        /// <summary>Reads what its socket was told since the last time.</summary>
        public void Read()
        {
            if (Seat is null || !Bound)
            {
                return;
            }

            for (; _read < Seat.Watch.Frames.Count; _read++)
            {
                var frame = Seat.Watch.Frames[_read];
                if ((long)frame[0]! == TableWire.LeaveRoomResponse)
                {
                    Left();
                    return;
                }

                if (frame[1] is JsonObject body && FrameValues.TryInteger(body["cmd"], out var command))
                {
                    On(command, body);
                }
            }
        }

        private void On(long command, JsonObject body)
        {
            switch (command)
            {
                case TableWire.Snapshot:
                    // Every seat and every ready mark is drawn anew; the start button is NOT looked at (probe S1).
                    _ready.Clear();
                    foreach (var row in body["ps"]!.AsArray())
                    {
                        _ready[(string)row!["uid"]!] = false;
                        if ((string)row["uid"]! == _me)
                        {
                            IsOwner = (bool)row["C"]!;
                        }
                    }

                    _watching = (long)body["gS"]! == (long)TablePhase.Playing;
                    _playing = false;
                    PrepareNewGame();
                    break;
                case TableWire.SeatChange when (long)body["t"]! == 1:
                    _ready.TryAdd((string)body["p"]!["uid"]!, false);
                    break;
                case TableWire.SeatChange:
                    _ready.Remove((string)body["p"]!["uid"]!);
                    CheckStartButton();
                    break;
                case TableWire.OwnerChange:
                    // The page's own ready button goes at EVERY 203; the start button is looked at only when it names this page.
                    IsOwner = (string)body["uid"]! == _me;
                    ReadyButton = false;
                    _ready[(string)body["uid"]!] = false;
                    if (IsOwner)
                    {
                        CheckStartButton();
                    }

                    break;
                case TableWire.Ready:
                    _ready[(string)body["uid"]!] = true;
                    if ((string)body["uid"]! == _me)
                    {
                        ReadyButton = false;
                    }
                    else if (IsOwner)
                    {
                        CheckStartButton();
                    }

                    break;
                case LowCardPays.Hand:
                    // The page counts itself in for a round by its OWN ready mark (or by owning the table): without it the
                    // client stays "waiting" and deals itself the result's cards a second time.
                    if (!IsOwner && !_ready.GetValueOrDefault(_me))
                    {
                        Violations.Add($"player {PlayerId} was dealt a hand while its own page did not show it as ready");
                    }

                    if (Hidden)
                    {
                        Violations.Add($"player {PlayerId} was dealt a hand while nobody was behind its page");
                    }

                    Dealt++;
                    _playing = true;
                    StartButton = false;
                    ReadyButton = false;
                    foreach (var uid in _ready.Keys.ToList())
                    {
                        _ready[uid] = false;
                    }

                    break;
                case TableWire.Error:
                    // A toast, and nothing else: no button is looked at (TLFS:790).
                    Toasts++;
                    break;
                default:
                    break;
            }
        }

        private void PrepareNewGame()
        {
            if (!IsOwner && !_playing && !_watching)
            {
                if (autoReady)
                {
                    WantsReady = true;
                }
                else
                {
                    ReadyButton = true;
                }
            }
        }

        private void CheckStartButton() => StartButton = IsOwner && !_playing && _ready.Any(seat => seat.Key != _me && seat.Value);
    }

    /// <summary>One table of the card toy, its players' pages, and the actions a state allows.</summary>
    private sealed class Table
    {
        private readonly List<Page> _pages = [];
        private readonly int _players;
        private readonly bool _autoReady;
        private readonly Refusal _refusal;

        // The search with silent pages: "hide" is an action, and the store's own are not (the tree stays affordable).
        private readonly bool _silence;

        // The store deals: the switch is open and the pool has ids.
        private bool _healthy;

        // Whether time has passed on the way here: once a path (the tree stays affordable).
        private int _waits;

        private Table(TableWorld world, int players, bool autoReady, Refusal refusal, bool silence)
        {
            World = world;
            _players = players;
            _autoReady = autoReady;
            _refusal = refusal;
            _silence = silence;
            _healthy = refusal == Refusal.GameClosed;
        }

        /// <summary>Starts the table refused while a seat other than the owner was ready: the dead end of FC-1, each one.</summary>
        public int Refusals { get; private set; }

        /// <summary>The last action was such a start.</summary>
        public bool RefusedLast { get; private set; }

        public TableWorld World { get; }

        public List<string> Violations => [.. _pages.SelectMany(page => page.Violations), .. _own];

        /// <summary>Pages at the table whose socket is bound to their seat.</summary>
        public int Present => _pages.Count(page => page.AtTable && page.Bound);

        /// <summary>Pages somebody is behind.</summary>
        public int Alive => _pages.Count(page => page.Alive);

        /// <summary>Pages at the table, bound, whose tab is hidden.</summary>
        public int Silent => _pages.Count(page => page is { AtTable: true, Bound: true, Hidden: true });

        /// <summary>The page that owns the table — by the frames it has read itself — is hidden.</summary>
        public bool OwnerIsSilent => _pages.Any(page => page is { AtTable: true, Bound: true, Hidden: true, IsOwner: true });

        public bool AnybodyAliveIsShownAButton => _pages.Any(page => page.Alive && (page.ReadyButton || page.StartButton));

        public int FirstAlive => _pages.FindIndex(page => page.Alive);

        /// <summary>The page that owns the table — by the frames it has read itself — when somebody is behind it; or -1.</summary>
        public int AliveOwner => _pages.FindIndex(page => page is { Alive: true, IsOwner: true });

        public bool ShowsStart(int who) => _pages[who].StartButton;

        /// <summary>The page shows as ready a seat nobody is behind: bound, and hidden.</summary>
        public bool ShowsASilentSeatAsReady(int who) =>
            _pages[who].Marked.Any(uid => _pages.Any(page => page.Uid == uid && page is { AtTable: true, Bound: true, Hidden: true }));

        public bool ShowsAnAliveSeatAsReady(int who) =>
            _pages[who].Marked.Any(uid => _pages.Any(page => page.Uid == uid && page.Alive && page != _pages[who]));

        public bool ShowsStartOverASilentMark(int who) => ShowsStart(who) && ShowsASilentSeatAsReady(who);

        /// <summary>The page presses START. True when a round was dealt by it.</summary>
        public async Task<bool> StartAsync(int who)
        {
            _dealt = false;
            await DoAsync($"start {who}");
            return _dealt;
        }

        public static async Task<Table> ReplayAsync(string[] path, int players, int places, bool autoReady, Refusal refusal, bool silence = false)
        {
            var world = await TableWorld.CreateAsync(new LowCardPays(), stake: 100, seats: places, withIds: refusal != Refusal.NoRoundId);
            var table = new Table(world, players, autoReady, refusal, silence);
            foreach (var action in path)
            {
                await table.DoAsync(action);
            }

            return table;
        }

        /// <summary>What somebody can do now: sit down, press a button that shows, leave, lose the socket, come back, open a second tab.</summary>
        public IEnumerable<string> Enabled()
        {
            if (World.Table.Glance.Closed)
            {
                // Everybody left: the table is gone, and whoever comes next gets another.
                yield break;
            }

            if (_pages.Count < _players)
            {
                yield return "join";
            }

            if (_silence && _waits < 1 && _pages.Count > 0)
            {
                yield return "wait";
            }

            // The store: the operator closes the switch and opens it again; the database comes back, once.
            if (_silence)
            {
                // Not in the search with silent pages.
            }
            else if (!_healthy)
            {
                yield return "heal";
            }
            else if (_refusal == Refusal.GameClosed)
            {
                yield return "shut";
            }

            foreach (var page in _pages.Where(page => page.AtTable))
            {
                var who = _pages.IndexOf(page);
                if (!page.Bound)
                {
                    yield return $"return {who}";
                    continue;
                }

                if (page.Hidden)
                {
                    // Nothing is pressed on a hidden page. Its player comes back to the tab — at a waiting table the
                    // client then leaves by itself (TLFS:520-521) —, its socket dies, or it opens the game anew.
                    yield return $"leave {who}";
                    yield return $"drop {who}";
                    yield return $"replace {who}";
                    continue;
                }

                if (_silence)
                {
                    yield return $"hide {who}";
                }

                if (page.ReadyButton)
                {
                    yield return $"ready {who}";
                }

                if (page.StartButton)
                {
                    yield return $"start {who}";
                }

                yield return $"leave {who}";
                yield return $"drop {who}";
                yield return $"replace {who}";
            }
        }

        public async Task DoAsync(string action)
        {
            var parts = action.Split(' ');
            var page = parts.Length > 1 ? _pages[int.Parse(parts[1], System.Globalization.CultureInfo.InvariantCulture)] : null;
            RefusedLast = false;
            switch (parts[0])
            {
                case "shut":
                    World.Store.SetSwitch(LowCardPays.Id, open: false);
                    _healthy = false;
                    break;
                case "heal":
                    await HealAsync();
                    break;
                case "join":
                    var joined = new Page(1001 + _pages.Count, _autoReady);
                    _pages.Add(joined);
                    joined.Open(await World.SitAsync(joined.PlayerId));
                    break;
                case "ready":
                    await World.ReadyAsync(page!.Seat!);
                    break;
                case "start":
                    var toasts = page!.Toasts;
                    var rounds = World.Store.Rounds.Count;
                    var calls = World.Store.Calls.Count;
                    page.PressedStart();
                    await World.ReadyAsync(page.Seat!);
                    page.Read();

                    // No money is held for a seat nobody is behind — not even for a round that is then voided before a card.
                    foreach (var held in World.Store.Calls.Skip(calls).Where(call => call.What == "hold").SelectMany(call => ((HoldRequest)call.Request!).Seats))
                    {
                        if (_pages.Any(other => other.PlayerId == held.PlayerId && other is { AtTable: true, Hidden: true }))
                        {
                            _own.Add($"a hold named player {held.PlayerId}, whose page nobody is behind");
                        }
                    }

                    // Refused, and the table still waits with somebody ready: the page hid its button at the click.
                    if (!_healthy && page.Toasts > toasts && World.Store.Rounds.Count == rounds && page is { AtTable: true, Bound: true })
                    {
                        Refusals++;
                        RefusedLast = true;
                    }

                    break;
                case "leave":
                    Assert.True((await World.LeaveAsync(page!.Seat!)).Answer.Left);
                    page.Left();
                    break;
                case "drop":
                    await World.DetachAsync(page!.Seat!);
                    page.Dropped();
                    break;
                case "hide":
                    // No frame, no turn of the table: nothing tells a table that a page went silent.
                    page!.Hide();
                    break;
                case "wait":
                    // Sixty-five seconds in which nobody presses anything, in five steps: at each the table's own look has
                    // come due, and each page reads — and, with "auto ready" on, answers — what it is told meanwhile.
                    // Long enough for every count of the idle policy but the quarter of an hour of a seat alone.
                    _waits++;
                    for (var step = 0; step < 5; step++)
                    {
                        await World.AdvanceAsync(TimeSpan.FromSeconds(13));
                        await SettleAsync();
                    }

                    break;
                default:
                    // "return" after a drop, "replace" with the old socket still open: a new socket either way.
                    if (await World.TryRejoinAsync(page!.Seat!) is { } back)
                    {
                        page.Open(back);
                    }
                    else
                    {
                        page.Left();
                    }

                    break;
            }

            await SettleAsync();
        }

        /// <summary>
        /// Everybody presses what their screen shows — every ready button, then every start button — a few times over.
        /// True when a round was dealt.
        /// </summary>
        public async Task<bool> DriveToADealAsync()
        {
            // A round dealt on the way HERE proves nothing about here: only one dealt from now on counts (review FC-3).
            // And the store deals again: what a refusal left on the pages must be enough to get there (review FC-1).
            _dealt = false;
            await HealAsync();
            for (var pass = 0; pass < 3; pass++)
            {
                // Only a page somebody is behind presses anything, and only a button it shows at that very moment.
                foreach (var page in _pages.ToList())
                {
                    if (page is { Alive: true, ReadyButton: true })
                    {
                        await DoAsync($"ready {_pages.IndexOf(page)}");
                    }
                }

                foreach (var page in _pages.ToList())
                {
                    if (page is { Alive: true, StartButton: true })
                    {
                        await DoAsync($"start {_pages.IndexOf(page)}");
                        if (_dealt)
                        {
                            return true;
                        }
                    }
                }
            }

            return _dealt;
        }

        public string Describe() => string.Join(
            " | ",
            _pages.Select(page => $"{page.PlayerId}: {(page.AtTable ? page.Bound ? page.Hidden ? "hidden" : "bound" : "dropped" : "gone")}{(page.IsOwner ? ", owner" : "")}{(page.ReadyButton ? ", READY shown" : "")}{(page.StartButton ? ", START shown" : "")}"));

        private bool _dealt;

        // What the table itself did wrong, as the search sees it (the pages keep their own).
        private readonly List<string> _own = [];

        /// <summary>The switch is open and the pool has its ids. Nothing is told to anybody: no page hears of it.</summary>
        private async Task HealAsync()
        {
            if (_healthy)
            {
                return;
            }

            if (_refusal == Refusal.GameClosed)
            {
                World.Store.SetSwitch(LowCardPays.Id, open: true);
            }
            else
            {
                await World.FillIdsAsync();
            }

            _healthy = true;
        }

        /// <summary>
        /// Every page reads what it was told and acts by itself where the client does: "auto ready" says ready; and a
        /// round that was dealt is played to the end of its result phase, each page's own result timer running out first.
        /// </summary>
        private async Task SettleAsync()
        {
            var laps = 0;
            for (var again = true; again;)
            {
                // A handful of laps settle any action. A table that answers every "ready" of an "auto ready" page with a
                // new snapshot never does: that is a failure of the search, said at once — not a run that never ends.
                if (++laps > 64)
                {
                    _own.Add("the table and its pages never came to rest: each frame of the one was answered by a frame of the other");
                    return;
                }

                again = false;
                foreach (var page in _pages)
                {
                    page.Read();
                }

                foreach (var page in _pages.Where(page => page is { WantsReady: true, AtTable: true, Bound: true }).ToList())
                {
                    page.WantsReady = false;
                    await World.ReadyAsync(page.Seat!);
                    again = true;
                }

                if (_pages.Any(page => page.Dealt > 0))
                {
                    _dealt = true;
                    foreach (var page in _pages)
                    {
                        page.Dealt = 0;
                    }

                    await World.AdvanceAsync(LowCardPays.TableClock);
                    foreach (var page in _pages)
                    {
                        page.Read();
                        page.ResultShown();
                    }

                    await FlushAutoReadyAsync();
                    await World.AdvanceAsync(LowCardPays.ResultPhaseOf(5));
                    again = true;
                }
            }
        }

        private async Task FlushAutoReadyAsync()
        {
            foreach (var page in _pages.Where(page => page is { WantsReady: true, AtTable: true, Bound: true }).ToList())
            {
                page.WantsReady = false;
                await World.ReadyAsync(page.Seat!);
            }
        }
    }
}
