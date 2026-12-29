using System.Collections.Frozen;
using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using Platform.GameHost.Tables;
using Platform.Infrastructure.Tables;

namespace Platform.GameHost.CardBots;

/// <summary>
/// The card-game bots of ONE table host (docs/THIET-KE-BOT-GAME-BAI.md §4.1, §4.2, §4.7). Every <see cref="Tick"/> it looks at
/// the host's tables and does three things. It keeps each POOL of a game whose bots are on — a stake and a table size, at a
/// stake the admin allows — holding the bots the presence names for it (<see cref="CardBotPresence"/>, scaled so that the
/// evening's peak fits the reserve): they sit at ONE table no person sits at, one bot to one fewer than its places, and wait, so
/// that the tile of the pool shows who a person sits down with (§4.9); a bot leaves after its time there, and another sits down.
/// Where a person sits at a table with a free place, it sits bots down beside them after a person's pause — one at a time, up
/// to the admin's number —, each leaving once it has played its rounds. And each pool of tables of three places or more now and
/// then has its table play a round staged for a person (part E): its bots deal themselves a round, play it near its end and
/// hold it there a while, so that a person who comes about one time in three finds them at it; a person who has just left a
/// table finds the bots left there playing on. The settings are read every <see cref="SettingsEvery"/> and the reserve every
/// <see cref="ReserveEvery"/>, off every table's loop.
/// </summary>
/// <remarks>
/// It fails CLOSED: settings it cannot read are no game's — no new bot sits down and every seated bot leaves (at the end of
/// its round); before the reserve is read nobody can be told from a bot, so no bot sits down either. A bot is nothing but a
/// player to the tables: it books the very table it is sent to and joins it, or joins a pool for a new table of it
/// (<see cref="CardBotSeat"/>); the table decides — its money above all, read again under the table's own lock — and, the bot
/// being a machine (<see cref="IMachineWatch"/>), deals no round that deals no person in.
/// </remarks>
internal sealed class CardBotDirector(
    ICardBotSettings settings,
    ICardBotReserve reserve,
    Func<IReadOnlyList<TableLook>> tables,
    ITableRooms rooms,
    ITableStaging staging,
    IEnumerable<ITableGame> tableGames,
    IEnumerable<ICardBotGame> botGames,
    CardBotPresence presence,
    Func<bool> takesNewSeats,
    Func<int, bool> gameIsOpen,
    TimeProvider time,
    ILogger logger,
    TimeSpan? stagePause = null,
    CardBotTalk? talk = null) : BackgroundService
{
    public static readonly TimeSpan Tick = TimeSpan.FromSeconds(1);
    public static readonly TimeSpan SettingsEvery = TimeSpan.FromSeconds(2);
    public static readonly TimeSpan ReserveEvery = TimeSpan.FromSeconds(30);

    /// <summary>How long a bot sits at a table no person sits at before it makes room for another: the least.</summary>
    public static readonly TimeSpan SitLeast = TimeSpan.FromMinutes(20);

    /// <inheritdoc cref="SitLeast"/>
    public static readonly TimeSpan SitMost = TimeSpan.FromMinutes(90);

    // At a cheap stake bots come and go by the minute (§4.10; the owner 2026-11-01: "có vào có ra"): a sitting is short.
    private static readonly TimeSpan CheapSitLeast = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan CheapSitMost = TimeSpan.FromMinutes(25);

    // Before a bot sits down in a pool: a pause, so that the pools do not fill in lockstep; a pool that no free bot of the
    // reserve can sit at is asked again after a minute.
    private static readonly TimeSpan PoolPauseLeast = TimeSpan.FromMilliseconds(500);
    private static readonly TimeSpan PoolPauseMost = TimeSpan.FromSeconds(4);
    private static readonly TimeSpan NoBotPause = TimeSpan.FromMinutes(1);

    // The most bots that sit down in pools, and that leave tables no person sits at, in one look: a start-up fills the pools
    // over a minute or two, not in one burst on the database.
    private const int MostSeatedATick = 4;
    private const int MostLeavingATick = 4;

    // The bots of the reserve the pools never take, for the tables people sit at: a tenth, ten at least.
    private const int SpareShare = 10;
    private const int LeastSpare = 10;

    // A bot sits down with this many holds of its table in its wallet at least: a few rounds' worth.
    private const int HoldsInWallet = 3;

    // A round staged for a person (part E): only at tables of this many places or more — two bots and a place for a person —;
    // after a pause once a pool's last one is under way no more; and the bots let start it for this long, inside the table's
    // own permit (TablePolicy.StagePermit, a minute): a bot never starts a round the table no longer lets it deal.
    private const int LeastStagedPlaces = 3;

    /// <summary>The pause before a pool's next staged round, the least: with its play and its hold, its table is at a round about a third of the time.</summary>
    public static readonly TimeSpan StagePauseLeast = TimeSpan.FromMinutes(8);

    /// <inheritdoc cref="StagePauseLeast"/>
    public static readonly TimeSpan StagePauseMost = TimeSpan.FromMinutes(25);

    // At a cheap stake a round is on most of the time (§4.10; the owner 2026-11-01: "làm gì thấy ván chơi dở"): with its play and
    // its hold (CardBotSeat.HoldMost), a pool's table is at a round about three quarters of the time.
    private static readonly TimeSpan CheapStagePauseLeast = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan CheapStagePauseMost = TimeSpan.FromMinutes(4);

    // The first stakes of a game that have those short sittings and short pauses.
    private const int CheapStakes = 5;

    // A pool's first staged round comes within minutes of its table's filling: the pools do not go in step.
    private static readonly TimeSpan FirstStageLeast = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan FirstStageMost = TimeSpan.FromMinutes(3);

    // How soon the bots a person left go on playing among themselves: as players would.
    private static readonly TimeSpan AfterPersonLeast = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan AfterPersonMost = TimeSpan.FromSeconds(6);
    public static readonly TimeSpan StageWindow = TimeSpan.FromSeconds(50);

    private readonly FrozenDictionary<int, ITableGame> _tableGames = tableGames.ToFrozenDictionary(game => game.GameId);
    private readonly FrozenDictionary<int, ICardBotGame> _botGames = botGames.ToFrozenDictionary(game => game.GameId);
    private readonly Dictionary<long, CardBotSeat> _seats = [];
    private readonly List<Task> _running = [];

    // A bot due to sit beside the person at a table, by the table; one due to sit in a pool, by the pool.
    private readonly Dictionary<long, DateTimeOffset> _planned = [];
    private readonly Dictionary<PoolKey, DateTimeOffset> _pooled = [];

    // Of a pool: the table whose bots were let deal a round staged for a person, until when they may start it; when the pool,
    // with no such round under way, is next given one; and the pools given one so far. And the tables a person sat at, a look ago.
    private readonly Dictionary<PoolKey, (long TableId, DateTimeOffset Until)> _staged = [];
    private readonly Dictionary<PoolKey, DateTimeOffset> _stageDue = [];
    private readonly HashSet<PoolKey> _stagedBefore = [];
    private readonly HashSet<long> _peopled = [];

    private Dictionary<int, CardBotSettingsRow> _settings = [];
    private IReadOnlyList<CardBotRow> _reserve = [];
    private HashSet<long> _bots = [];

    // Every bot this director knows — the reserve's and the seats' — as one set never changed once written: what its seats
    // ask from their own threads (IsSeatedBot).
    private HashSet<long> _known = [];
    private DateTimeOffset _settingsDue;
    private DateTimeOffset _reserveDue;
    private int _settingsFailures;
    private int _reserveFailures;
    private CancellationToken _stopping;

    /// <summary>The bots this director has seated, or is seating, now.</summary>
    public IReadOnlyCollection<CardBotSeat> Seats => _seats.Values;

    /// <summary>
    /// A game's settings as the director last read them; null for a game without a row, and for every game while they cannot
    /// be read (closed). Any thread: a read replaces the whole map, never changes one.
    /// </summary>
    public CardBotSettingsRow? SettingsOf(int gameId) => Volatile.Read(ref _settings).GetValueOrDefault(gameId);

    /// <summary>Every game's settings as the director last read them; none while they cannot be read (closed). Any thread.</summary>
    public IReadOnlyCollection<CardBotSettingsRow> Settings() => Volatile.Read(ref _settings).Values;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _stopping = stoppingToken;
        using var timer = new PeriodicTimer(Tick, time);
        try
        {
            do
            {
                try
                {
                    await TickAsync(stoppingToken).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is not OperationCanceledException || !stoppingToken.IsCancellationRequested)
                {
                    CardBotLog.TickFailed(logger, TableLog.Describe(ex));
                }
            }
            while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false));
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // The host stops; its seats end on the same token.
        }
        finally
        {
            await Task.WhenAll(_running).ConfigureAwait(false);
        }
    }

    /// <summary>One look at the tables: what <see cref="ExecuteAsync"/> does every <see cref="Tick"/>. One caller at a time.</summary>
    internal async Task TickAsync(CancellationToken stop)
    {
        var now = time.GetUtcNow();
        await RefreshAsync(now, stop).ConfigureAwait(false);
        foreach (var gone in _seats.Values.Where(seat => seat.Gone).ToList())
        {
            _seats.Remove(gone.PlayerId);
        }

        Volatile.Write(ref _known, [.. _bots, .. _seats.Keys]);
        _running.RemoveAll(task => task.IsCompleted);
        var looks = tables();
        var byTable = looks.ToDictionary(look => look.TableId);
        foreach (var closed in _peopled.Concat(_planned.Keys).Where(table => !byTable.ContainsKey(table)).ToList())
        {
            _peopled.Remove(closed);
            _planned.Remove(closed);
        }

        // A bot of a game that is off leaves; one at a person's table leaves once it has played its rounds there; one at a
        // table no person sits at leaves after its time there, a few a look — not while that table plays a round staged for a
        // person (part E: asked to leave, the bot would play it out at once). Each at the end of its round, if it plays one.
        var leaving = 0;
        foreach (var seat in _seats.Values)
        {
            if (seat.TableId == 0 || seat.Leaving || !byTable.TryGetValue(seat.TableId, out var at))
            {
                continue;
            }

            if (!IsOn(seat.GameId, out _))
            {
                seat.Leave();
            }
            else if (PeopleAt(at) > 0)
            {
                if (seat.RoundsPlayed >= seat.RoundsTarget)
                {
                    seat.Leave();
                }
            }
            else if (now >= seat.SitUntil && !at.Glance.InPlay && leaving < MostLeavingATick)
            {
                seat.Leave();
                leaving++;
            }
        }

        // Before the reserve is read nobody can be told from a bot.
        if (_bots.Count == 0)
        {
            return;
        }

        foreach (var look in looks)
        {
            SeatABotAt(look, now);
        }

        if (takesNewSeats())
        {
            var kept = KeepThePools(looks, now, leaving);
            await StageRoundsAsync(looks, kept, now, stop).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Part E (§4.7, §4.9; the owner 2026-10-29: "khoảng 30% lần vào thấy bot đang chơi dở gần hết"): each pool the bots wait at —
    /// one <see cref="KeepThePools"/> holds bots in — of tables of three places or more now and then plays a round staged for a
    /// person. With none under way there — no round of bots alone in play, no permit still running — after a pause the director
    /// picks a table of the pool no person sits at, with two bots at least, none of them leaving, a place free and no round of bots
    /// alone since a person last sat there; asks the table for its permit; and lets its bots start that one round. They play it to
    /// near its end and hold it there a while (the seat: <see cref="CardBotSeat"/>; the table: its permit and its hold). A table a
    /// person has just left is next, within seconds: the bots a person leaves go on playing, as players would (§4.9), and whoever
    /// comes back to look finds them at it.
    /// </summary>
    private async Task StageRoundsAsync(IReadOnlyList<TableLook> looks, HashSet<PoolKey> kept, DateTimeOffset now, CancellationToken stop)
    {
        foreach (var look in looks)
        {
            if (PeopleAt(look) > 0)
            {
                _peopled.Add(look.TableId);
            }
            else if (_peopled.Remove(look.TableId))
            {
                var soon = now + Between(AfterPersonLeast, AfterPersonMost);
                if (!_stageDue.TryGetValue(PoolOf(look), out var due) || soon < due)
                {
                    _stageDue[PoolOf(look)] = soon;
                }
            }
        }

        foreach (var pool in kept.Where(pool => pool.Seats >= LeastStagedPlaces).ToList())
        {
            var ofPool = looks.Where(look => PoolOf(look) == pool).ToList();
            if (ofPool.Any(look => look.Glance.InPlay && PeopleAt(look) == 0)
                || (_staged.TryGetValue(pool, out var staged) && now < staged.Until && ofPool.Any(look => look.TableId == staged.TableId && !look.Glance.Closed)))
            {
                // The pool's staged round is played, or held — or its bots may still start it.
                continue;
            }

            _staged.Remove(pool);
            if (!_stageDue.TryGetValue(pool, out var due))
            {
                _stageDue[pool] = now + (!_stagedBefore.Contains(pool) ? Between(FirstStageLeast, FirstStageMost) : stagePause ?? (IsCheap(pool) ? Between(CheapStagePauseLeast, CheapStagePauseMost) : Between(StagePauseLeast, StagePauseMost)));
                continue;
            }

            if (now < due)
            {
                continue;
            }

            var ready = ofPool
                .Where(look => !look.Glance.Closed && look.Glance.TakesSeats && !look.Glance.InPlay
                    && look.Glance.Free > 0 && look.Glance.Reserved.IsEmpty && PeopleAt(look) == 0)
                .Select(look => (look.TableId, Bots: _seats.Values.Where(seat => seat.TableId == look.TableId).ToList()))
                .Where(table => table.Bots.Count >= 2 && table.Bots.TrueForAll(seat => !seat.Leaving))
                .ToList();
            if (ready.Count == 0)
            {
                // A lone bot, one on its way out: the pool's round comes when its table is ready for one.
                continue;
            }

            _stageDue.Remove(pool);
            var (tableId, bots) = ready[Random.Shared.Next(ready.Count)];
            if (!await staging.StageAsync(tableId, stop).ConfigureAwait(false))
            {
                continue;
            }

            var until = now + StageWindow;
            foreach (var bot in bots)
            {
                bot.Stage(until);
            }

            _stagedBefore.Add(pool);
            _staged[pool] = (tableId, until);
            CardBotLog.Staged(logger, tableId, bots.Count);
        }
    }

    private static PoolKey PoolOf(TableLook look) => new(look.GameId, look.Stake, look.Places);

    private bool IsCheap(PoolKey pool) => _tableGames.TryGetValue(pool.GameId, out var game) && game.Rules.Stakes.IndexOf(pool.Stake) is >= 0 and < CheapStakes;

    /// <summary>A bot beside the person at <paramref name="look"/>: one at a time, after a person's pause, up to the admin's number.</summary>
    private void SeatABotAt(TableLook look, DateTimeOffset now)
    {
        if (!IsOn(look.GameId, out var on)
            || !_botGames.TryGetValue(look.GameId, out var botGame)
            || !_tableGames.TryGetValue(look.GameId, out var tableGame)
            || !gameIsOpen(look.GameId)
            || look.Glance.Closed
            || !look.Glance.TakesSeats
            || look.Glance.Free <= 0
            || (on.StakeMin is { } least && look.Stake < least)
            || (on.StakeMax is { } most && look.Stake > most)
            || PeopleAt(look) == 0
            || BotsAt(look) >= on.BotsPerTable)
        {
            _planned.Remove(look.TableId);
            return;
        }

        if (!_planned.TryGetValue(look.TableId, out var due))
        {
            _planned[look.TableId] = now + Between(on.JoinMinMs, on.JoinMaxMs);
            return;
        }

        if (now < due)
        {
            return;
        }

        _planned.Remove(look.TableId);
        var pool = new PoolKey(look.GameId, look.Stake, look.Places);
        if (FreeBot(tableGame, on, pool, out var buyIn, out var need) is not { } bot)
        {
            CardBotLog.NoBotWithMoney(logger, look.TableId, need);
            return;
        }

        Sit(bot, pool, look.TableId, look.TableId, book: true, botGame, on, buyIn, now);
    }

    /// <summary>
    /// Each pool holds the bots the presence names for it now, the shape scaled so that the evening's peak fits the reserve
    /// (less its spare): one more sits down in a pool that holds fewer, after a pause; one at a table no person sits at leaves
    /// a pool that holds too many, and a table more than the pool's bots need gives way. Returns the pools that are to hold a bot
    /// at least now.
    /// </summary>
    private HashSet<PoolKey> KeepThePools(IReadOnlyList<TableLook> looks, DateTimeOffset now, int leaving)
    {
        var pools = new List<(PoolKey Pool, double Now, int StakeIndex)>();
        var peak = 0.0;
        foreach (var (gameId, game) in _tableGames)
        {
            if (!_botGames.ContainsKey(gameId) || !IsOn(gameId, out var on) || !gameIsOpen(gameId))
            {
                continue;
            }

            foreach (var stake in game.Rules.Stakes)
            {
                foreach (var seats in game.Rules.TableSizes)
                {
                    var atPeak = presence.AtPeak(game, on, stake, seats);
                    if (atPeak > 0)
                    {
                        peak += Math.Min(atPeak, CardBotPresence.MostInPool(game.Rules.Stakes.IndexOf(stake)));
                        pools.Add((new PoolKey(gameId, stake, seats), presence.Wanted(game, on, stake, seats, now), game.Rules.Stakes.IndexOf(stake)));
                    }
                }
            }
        }

        var room = Math.Max(0, _reserve.Count - Math.Max(LeastSpare, _reserve.Count / SpareShare));
        var scale = peak <= room ? 1.0 : room / peak;
        var held = _seats.Values.CountBy(seat => seat.Pool).ToDictionary(count => count.Key, count => count.Value);
        var wanted = new HashSet<PoolKey>();
        var wants = new Dictionary<PoolKey, int>();
        foreach (var (pool, now0, stakeIndex) in pools)
        {
            var want = presence.InPool(now0 * scale, pool.GameId, stakeIndex, pool.Seats, now);
            var have = held.GetValueOrDefault(pool);
            wants[pool] = want;
            if (want > 0)
            {
                wanted.Add(pool);
            }

            if (have < want)
            {
                _pooled.TryAdd(pool, now + Between(PoolPauseLeast, PoolPauseMost));
            }
            else
            {
                _pooled.Remove(pool);
                if (have > want && leaving < MostLeavingATick && LongestSitting(pool, looks, alsoInPlay: false) is { } trimmed)
                {
                    trimmed.Leave();
                    leaving++;
                }
            }
        }

        // A pool no longer wanted — its game's number set to 0, its switch closed, its stake out of the admin's range: nobody
        // sits down there, and the bots that wait there go, a few a look.
        foreach (var pool in _pooled.Keys.Where(pool => !wanted.Contains(pool)).ToList())
        {
            _pooled.Remove(pool);
        }

        var kept = pools.Select(wants => wants.Pool).ToHashSet();
        foreach (var pool in held.Keys.Where(pool => !kept.Contains(pool)))
        {
            if (leaving < MostLeavingATick && LongestSitting(pool, looks, alsoInPlay: true) is { } unwanted)
            {
                unwanted.Leave();
                leaving++;
            }
        }

        leaving = SpareTablesGiveWay(looks, wants, leaving);
        var seated = 0;
        foreach (var (pool, due) in _pooled.Where(plan => now >= plan.Value).ToList())
        {
            if (seated == MostSeatedATick)
            {
                break;
            }

            _pooled.Remove(pool);
            var before = _seats.Count;
            if (!SeatInPool(pool, looks, now))
            {
                _pooled[pool] = now + NoBotPause;
            }

            seated += _seats.Count - before;
        }

        return wanted;
    }

    /// <summary>
    /// A pool has the tables no person sits at that its bots need (§4.10), each as full as a table is let be. One more — a table a
    /// person left, beside those that waited — gives way to the fullest: its bots leave, a few a look, each table's round played
    /// out first. Returns the bots asked to leave in this look so far.
    /// </summary>
    private int SpareTablesGiveWay(IReadOnlyList<TableLook> looks, Dictionary<PoolKey, int> wants, int leaving)
    {
        foreach (var pool in looks.Where(look => !look.Glance.Closed && PeopleAt(look) == 0).GroupBy(PoolOf))
        {
            var kept = pool
                .OrderByDescending(look => (look.Glance.InPlay, _seats.Values.Count(seat => seat.TableId == look.TableId && !seat.Leaving), -look.TableId))
                .Take(Math.Max(1, CardBotPresence.TablesFor(wants.GetValueOrDefault(pool.Key), pool.Key.Seats)))
                .Select(look => look.TableId)
                .ToHashSet();
            foreach (var look in pool.Where(look => !kept.Contains(look.TableId) && !look.Glance.InPlay))
            {
                foreach (var seat in _seats.Values.Where(seat => seat.TableId == look.TableId && !seat.Leaving))
                {
                    if (leaving == MostLeavingATick)
                    {
                        return leaving;
                    }

                    seat.Leave();
                    leaving++;
                }
            }
        }

        return leaving;
    }

    /// <summary>
    /// A bot sits down in <paramref name="pool"/>: at its fullest table that takes one — or, with none, at a new one. Never at a
    /// person's table (those fill by <see cref="SeatABotAt"/>), never at a table in play (it waits for the round's end, not at
    /// another table), and never so that a table no person sits at has no place left for one.
    /// False when no bot of the reserve can sit there: the pool is asked again later.
    /// </summary>
    private bool SeatInPool(PoolKey pool, IReadOnlyList<TableLook> looks, DateTimeOffset now)
    {
        if (!IsOn(pool.GameId, out var on) || !_botGames.TryGetValue(pool.GameId, out var botGame) || !_tableGames.TryGetValue(pool.GameId, out var game))
        {
            return true;
        }

        var stakeIndex = game.Rules.Stakes.IndexOf(pool.Stake);
        if (stakeIndex < 0)
        {
            return true;
        }

        var ofPool = looks.Where(look => PoolOf(look) == pool && !look.Glance.Closed && look.Glance.TakesSeats).ToList();
        var open = ofPool
            .Where(look => !look.Glance.InPlay && look.Glance.Free > 1 && PeopleAt(look) == 0 && BotsAt(look) < CardBotPresence.MostAt(look.Places))
            .ToList();

        // A bot on its way to the pool's new table: the next sits with it, once the table is there. A table in play with room for
        // one more: the bot waits for its round's end.
        if (_seats.Values.Any(seat => seat.Pool == pool && seat.TableId == 0 && seat.PlannedTable == 0)
            || (open.Count == 0 && ofPool.Exists(look => look.Glance.InPlay && PeopleAt(look) == 0 && BotsAt(look) < CardBotPresence.MostAt(look.Places))))
        {
            return true;
        }

        if (FreeBot(game, on, pool, out var buyIn, out var need) is not { } bot)
        {
            CardBotLog.NoBotForPool(logger, pool.GameId, pool.Stake, pool.Seats, need);
            return false;
        }

        if (open.Count > 0)
        {
            var at = open.MaxBy(BotsAt);
            Sit(bot, pool, at.TableId, at.TableId, book: true, botGame, on, buyIn, now);
        }
        else
        {
            Sit(bot, pool, plannedTable: 0, new PoolNumber(pool.GameId, stakeIndex, pool.Seats, CreateNew: true).Encode(), book: false, botGame, on, buyIn, now);
        }

        return true;
    }

    // The bot of the pool that has sat longest at a table no person sits at, and is not leaving yet: the one to make room. A
    // pool that holds too many trims at tables that wait — one playing a round staged for a person keeps its bots to its end —;
    // a pool no longer held empties them too, the staged round played out first (part E).
    private CardBotSeat? LongestSitting(PoolKey pool, IReadOnlyList<TableLook> looks, bool alsoInPlay)
    {
        var waiting = looks.Where(look => PeopleAt(look) == 0 && (alsoInPlay || !look.Glance.InPlay)).Select(look => look.TableId).ToHashSet();
        return _seats.Values
            .Where(seat => seat.Pool == pool && !seat.Leaving && seat.TableId != 0 && waiting.Contains(seat.TableId))
            .MinBy(seat => seat.SitUntil);
    }

    private void Sit(CardBotRow bot, PoolKey pool, long plannedTable, long roomId, bool book, ICardBotGame botGame, CardBotSettingsRow on, long buyIn, DateTimeOffset now)
    {
        var seat = new CardBotSeat(
            bot,
            pool,
            plannedTable,
            roomId,
            book,
            botGame,
            botGame.NewPlayer(bot.PlayerId, (CardBotSkill)on.Skill, buyIn),
            rooms,
            staging,
            new CardBotTiming(Milliseconds(on.ThinkMinMs), Milliseconds(on.ThinkMaxMs), Milliseconds(on.ArrangeMinMs), Milliseconds(on.ArrangeMaxMs)),
            Random.Shared.Next(on.RoundsMin, on.RoundsMax + 1),
            now + (IsCheap(pool) ? Between(CheapSitLeast, CheapSitMost) : Between(SitLeast, SitMost)),
            IsSeatedBot,
            time,
            logger,
            talk);
        _seats[bot.PlayerId] = seat;
        _running.Add(seat.RunAsync(_stopping));
    }

    // A bot of the reserve that sits nowhere, with what sitting in the pool takes; and the chips it buys at a game of the table
    // stack — the admin's number of stakes, within the table's bounds — coming with twice that, for a top-up.
    private CardBotRow? FreeBot(ITableGame game, CardBotSettingsRow on, PoolKey pool, out long buyIn, out long need)
    {
        var least = need = Need(game, on, pool, out buyIn);
        var free = _reserve.Where(bot => !_seats.ContainsKey(bot.PlayerId) && bot.Balance >= least).ToList();
        return free.Count == 0 ? null : free[Random.Shared.Next(free.Count)];
    }

    private static long Need(ITableGame game, CardBotSettingsRow on, PoolKey pool, out long buyIn)
    {
        if (game.Rules.BuyIn is { } rules)
        {
            buyIn = Math.Clamp(checked(pool.Stake * Random.Shared.Next(on.BuyInMinStakes, on.BuyInMaxStakes + 1)), rules.LeastBuyIn(pool.Stake), rules.MostBuyIn(pool.Stake));
            return checked(buyIn * 2);
        }

        buyIn = 0;
        return checked(game.HoldFor(pool.Stake, pool.Seats) * HoldsInWallet);
    }

    private async Task RefreshAsync(DateTimeOffset now, CancellationToken stop)
    {
        if (now >= _settingsDue)
        {
            _settingsDue = now + SettingsEvery;
            try
            {
                Volatile.Write(ref _settings, (await settings.ReadAsync(stop).ConfigureAwait(false)).ToDictionary(row => (int)row.GameId));
                _settingsFailures = 0;
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !stop.IsCancellationRequested)
            {
                // Closed: no game's bots are on while the admin's word cannot be read.
                Volatile.Write(ref _settings, []);
                if (BitOperations.IsPow2(++_settingsFailures))
                {
                    CardBotLog.SettingsNotRead(logger, _settingsFailures, TableLog.Describe(ex));
                }
            }
        }

        if (now >= _reserveDue)
        {
            _reserveDue = now + ReserveEvery;
            try
            {
                _reserve = await reserve.ReadAsync(stop).ConfigureAwait(false);
                _bots = [.. _reserve.Select(bot => bot.PlayerId)];
                _reserveFailures = 0;
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !stop.IsCancellationRequested)
            {
                // The last reserve read stands: it only picks a bot, and the table reads the money again.
                if (BitOperations.IsPow2(++_reserveFailures))
                {
                    CardBotLog.ReserveNotRead(logger, _reserveFailures, TableLog.Describe(ex));
                }
            }
        }
    }

    private bool IsOn(int gameId, [NotNullWhen(true)] out CardBotSettingsRow? on) =>
        _settings.TryGetValue(gameId, out on) && on.Enabled;

    private bool IsBot(long playerId) => _bots.Contains(playerId) || _seats.ContainsKey(playerId);

    // IsBot as the director last wrote it: for its seats, from any thread.
    private bool IsSeatedBot(long playerId) => Volatile.Read(ref _known).Contains(playerId);

    // Somebody who is not a bot sits at the table, or has a place kept there.
    private int PeopleAt(TableLook look) => look.Glance.Seated.Concat(look.Glance.Reserved).Distinct().Count(player => !IsBot(player));

    // The bots seated or kept a place at the table, and those on their way to it.
    private int BotsAt(TableLook look) =>
        look.Glance.Seated.Concat(look.Glance.Reserved).Where(IsBot)
            .Concat(_seats.Values.Where(seat => seat.TableId == 0 && seat.PlannedTable == look.TableId).Select(seat => seat.PlayerId))
            .Distinct()
            .Count();

    private static TimeSpan Between(int leastMs, int mostMs) => Milliseconds(Random.Shared.Next(leastMs, mostMs + 1));

    private static TimeSpan Between(TimeSpan least, TimeSpan most) => least + ((most - least) * Random.Shared.NextDouble());

    private static TimeSpan Milliseconds(int ms) => TimeSpan.FromMilliseconds(ms);
}
