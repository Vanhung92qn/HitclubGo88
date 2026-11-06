using System.Collections.Immutable;
using System.Numerics;
using Games.Poker;
using Games.Poker.Aof;
using Platform.GameHost.Games.Bots;
using Platform.Infrastructure.Games.Poker;
using Platform.Infrastructure.Tables;

namespace Platform.GameHost.Games.Poker.Aof;

/// <summary>
/// Poker AOF's bots (docs/THIET-KE-POKER-AOF.md §10), stepped by the driver on the host that holds the game's lease. A bot is a player of the
/// card-game reserve (<see cref="ICardBotReserve"/>: a live login and its own main wallet in the same ledger) that sits with the same buy-in as
/// a person, at a table of the family's store (<c>machine</c>):
/// <list type="bullet">
/// <item>at each group (level and size) where nobody plays, <see cref="PokerBotSettings.WaitingPerGroup"/> bots wait at a table without people
/// — the lobby shows them, and a person who comes sits with one at once (the store's newcomer goes to the fullest table). A table of bots alone
/// deals nothing (<see cref="PokerTableStore.DealAsync"/>);</item>
/// <item>at a table where people play, as many as <see cref="Wanted"/> — one opponent for a person alone, more at four seats by the hour;</item>
/// <item>a bot leaves after the hands drawn for it, when its table has more bots than it wants, when it sits out, or when the settings are off
/// or cannot be read (CLOSED: no bot sits down then; a bot in a hand plays it out and leaves after it).</item>
/// </list>
/// When the table asks a bot to move, its move comes from <see cref="AofBrain"/> on <see cref="AofBotView"/> — its own two cards and the
/// public facts of the hand, never another's hole (rule 17) — after a think drawn inside its turn; it is sent as a person's is
/// (<see cref="PokerTableStore.ActAsync"/>), its command id fixed by the hand and the seat, so a step that is tried again applies once.
/// </summary>
internal sealed partial class PokerAofBots
{
    /// <summary>How often the settings are read.</summary>
    public static readonly TimeSpan SettingsEvery = TimeSpan.FromSeconds(5);

    /// <summary>How often the tables are looked at for bots to sit down or leave.</summary>
    public static readonly TimeSpan SeatingEvery = TimeSpan.FromSeconds(2);

    /// <summary>How often the reserve is read.</summary>
    public static readonly TimeSpan ReserveEvery = TimeSpan.FromSeconds(30);

    /// <summary>A bot's move is sent at least this long before its turn runs out.</summary>
    public static readonly TimeSpan TurnMargin = TimeSpan.FromSeconds(2);

    /// <summary>A bot sits at a level only with this many buy-ins in its main wallet: it can be topped up after a lost hand or two.</summary>
    public const int BuyInsInWallet = 4;

    // At most so many bots sit down a look: a burst of them is a machine's tell.
    private const int MostSeatedALook = 4;

    private readonly PokerTableStore _store;
    private readonly ICardBotReserve _reserve;
    private readonly IShuffleSource _random;
    private readonly TimeZoneInfo _zone;
    private readonly ILogger _logger;
    private readonly Dictionary<(long Hand, short Seat), Planned> _planned = [];
    private readonly Dictionary<long, DateTimeOffset> _tableNeeds = [];
    private readonly Dictionary<(short Level, short Capacity), DateTimeOffset> _groupNeeds = [];
    private readonly Dictionary<long, int> _quota = [];
    private PokerBotSettings? _settings;
    private DateTimeOffset _settingsDue = DateTimeOffset.MinValue;
    private DateTimeOffset _seatingDue = DateTimeOffset.MinValue;
    private DateTimeOffset _reserveDue = DateTimeOffset.MinValue;
    private IReadOnlyList<CardBotRow> _bots = [];
    private ImmutableArray<PokerLevelRow> _levels = [];
    private int _failures;

    public PokerAofBots(PokerTableStore store, ICardBotReserve reserve, IShuffleSource random, TimeZoneInfo zone, ILogger logger)
    {
        _store = store;
        _reserve = reserve;
        _random = random;
        _zone = zone;
        _logger = logger;
    }

    private sealed record Planned(long TableId, long PlayerId, AofMove Move, DateTimeOffset Due, string CommandId);

    /// <summary>One step at <paramref name="clock"/> (the database's): the bots whose turn it is move when their think is over; every
    /// <see cref="SeatingEvery"/>, bots sit down and leave. True when something was written.</summary>
    public async Task<bool> StepAsync(ImmutableArray<PokerTableLook> tables, DateTimeOffset clock, CancellationToken stop)
    {
        await RefreshAsync(clock, stop);
        var moved = await MoveAsync(tables, clock, stop);
        if (clock >= _seatingDue)
        {
            _seatingDue = clock + SeatingEvery;
            moved |= await SeatAsync(clock, stop);
        }

        return moved;
    }

    /// <summary>How many bots a table where people play wants: an opponent for a person alone; at four seats, a second by the hour.</summary>
    public static int Wanted(int capacity, int people, double fullness) => (capacity, people) switch
    {
        (_, <= 0) => 0,
        (2, 1) => 1,
        (2, _) => 0,
        (_, 1) => fullness >= 0.5 ? 2 : 1,
        (_, 2) => fullness >= 0.75 ? 1 : 0,
        _ => 0,
    };

    private async Task RefreshAsync(DateTimeOffset clock, CancellationToken stop)
    {
        if (clock >= _settingsDue)
        {
            _settingsDue = clock + SettingsEvery;
            try
            {
                _settings = await _store.ReadBotSettingsAsync(stop);
                if (_levels.IsDefaultOrEmpty)
                {
                    _levels = await _store.ReadLevelsAsync(stop);
                }

                _failures = 0;
            }
            catch (Exception ex) when (!stop.IsCancellationRequested)
            {
                // Closed: no bot sits down while the settings cannot be read, and the seated ones leave after their hand.
                _settings = null;
                if (BitOperations.IsPow2(++_failures))
                {
                    Log.SettingsNotRead(_logger, _failures, ex);
                }
            }
        }

        if (_settings is { Enabled: true } && clock >= _reserveDue)
        {
            _reserveDue = clock + ReserveEvery;
            try
            {
                _bots = await _reserve.ReadAsync(stop);
            }
            catch (Exception ex) when (!stop.IsCancellationRequested)
            {
                // The last read stands: it only picks a bot, and the buy-in reads the money again under its lock.
                Log.ReserveNotRead(_logger, ex);
            }
        }
    }

    // The bots whose turn it is: a move planned once a turn (the think drawn), sent when it is due.
    private async Task<bool> MoveAsync(ImmutableArray<PokerTableLook> tables, DateTimeOffset clock, CancellationToken stop)
    {
        var moved = false;
        var live = new HashSet<(long, short)>();
        foreach (var table in tables)
        {
            if (table is not { Status: PokerHandStatus.Acting, HandId: { } handId, TurnSeat: { } seat, TurnMachine: true, TurnPlayer: { } player, TurnEndsAt: { } ends })
            {
                continue;
            }

            var key = (handId, seat);
            live.Add(key);
            if (!_planned.TryGetValue(key, out var planned))
            {
                if (await PlanAsync(table.TableId, handId, seat, player, ends, clock, stop) is not { } made)
                {
                    continue;
                }

                _planned[key] = planned = made;
            }

            if (clock < planned.Due)
            {
                continue;
            }

            var answer = await _store.ActAsync(planned.TableId, planned.PlayerId, planned.CommandId, planned.Move, stop);
            moved |= answer.IsDone;
            _planned.Remove(key);
        }

        foreach (var gone in _planned.Keys.Where(key => !live.Contains(key)).ToList())
        {
            _planned.Remove(gone);
        }

        return moved;
    }

    private async Task<Planned?> PlanAsync(long tableId, long handId, short seat, long player, DateTimeOffset ends, DateTimeOffset clock, CancellationToken stop)
    {
        if (await _store.ReadHandAsync(handId, stop) is not { } hand)
        {
            return null;
        }

        var played = hand.Replay();
        if (played.TurnSeat != seat)
        {
            return null;
        }

        // Rule 17: the view is the hand's public facts and this seat's own hole — the other holes stay in the row it was read from.
        var view = AofBotView.Of(played, seat, hand.SeatOf(seat).Hole);
        var skill = (AofSkill)(_settings?.Skill ?? (short)AofSkill.Baseline);
        var move = AofBrain.Decide(view, skill, _random);
        var think = TimeSpan.FromMilliseconds(Draw(_settings?.ThinkMinMs ?? 1_000, _settings?.ThinkMaxMs ?? 4_000));
        // The think runs from the start of the turn; planned late (another host's turn taken over), it is due at once.
        var due = Min(ends - AofClock.Turn + think, ends - TurnMargin);
        return new Planned(tableId, player, move, due, $"bot-{handId}-{seat}");
    }

    // Who sits down and who leaves: every look, the tables and the bots as the database has them.
    private async Task<bool> SeatAsync(DateTimeOffset clock, CancellationToken stop)
    {
        var look = await _store.ReadBotLookAsync(stop);
        var on = _settings is { Enabled: true } settings ? settings : null;
        var fullness = BotAudience.OfDay(clock, _zone);
        var moved = false;

        // Leavings first: what a table keeps is counted from the bots that stay.
        var staying = new List<PokerBotSitting>();
        var tables = look.Tables.ToDictionary(t => t.TableId);
        foreach (var group in look.Bots.GroupBy(b => b.TableId))
        {
            var table = tables.GetValueOrDefault(group.Key);
            var keep = table is null || on is null ? 0 : table.People > 0 ? Wanted(table.Capacity, table.People, fullness) : int.MaxValue;
            foreach (var bot in group.OrderBy(b => b.SatAt))
            {
                var quota = QuotaOf(bot.SeatId, on);
                if (!bot.LeaveAfterHand && (bot.SittingOut || bot.Hands >= quota || keep <= 0))
                {
                    moved |= await LeaveAsync(bot, stop);
                    continue;
                }

                if (!bot.LeaveAfterHand)
                {
                    keep--;
                    staying.Add(bot);
                }
            }
        }

        foreach (var seatId in _quota.Keys.Where(id => !look.Bots.Any(b => b.SeatId == id)).ToList())
        {
            _quota.Remove(seatId);
        }

        if (on is null)
        {
            _tableNeeds.Clear();
            _groupNeeds.Clear();
            return moved;
        }

        // The waiting bots of each group: at tables without people; beyond the settings' count, the newest leave.
        var seatedNow = 0;
        var busy = new HashSet<long>(look.Sitting);
        foreach (var level in _levels)
        {
            var group = (level.Level, level.Capacity);
            var waiting = staying.Where(b => tables.GetValueOrDefault(b.TableId) is { People: 0 } t && t.Level == level.Level && t.Capacity == level.Capacity).ToList();
            foreach (var extra in waiting.OrderByDescending(b => b.SatAt).Take(Math.Max(0, waiting.Count - on.WaitingPerGroup)))
            {
                moved |= await LeaveAsync(extra, stop);
            }

            if (waiting.Count >= on.WaitingPerGroup)
            {
                _groupNeeds.Remove(group);
                continue;
            }

            if (!Due(_groupNeeds, group, clock, on) || seatedNow >= MostSeatedALook)
            {
                continue;
            }

            if (await _store.TableForAsync(level.Level, level.Capacity, withoutPeople: true, stop) is { } tableId
                && await SitAsync(tableId, level, busy, stop))
            {
                seatedNow++;
                moved = true;
                _groupNeeds.Remove(group);
            }
        }

        // The tables where people play: as many bots as each wants, after the join delay.
        foreach (var table in look.Tables.Where(t => t.People > 0))
        {
            var bots = staying.Count(b => b.TableId == table.TableId);
            if (bots >= Wanted(table.Capacity, table.People, fullness) || table.Seated >= table.Capacity)
            {
                _tableNeeds.Remove(table.TableId);
                continue;
            }

            if (!Due(_tableNeeds, table.TableId, clock, on) || seatedNow >= MostSeatedALook
                || _levels.FirstOrDefault(l => l.Level == table.Level && l.Capacity == table.Capacity) is not { } level)
            {
                continue;
            }

            if (await SitAsync(table.TableId, level, busy, stop))
            {
                seatedNow++;
                moved = true;
                _tableNeeds.Remove(table.TableId);
            }
        }

        foreach (var tableId in _tableNeeds.Keys.Where(id => !tables.ContainsKey(id)).ToList())
        {
            _tableNeeds.Remove(tableId);
        }

        return moved;
    }

    // A free bot of the reserve — sitting nowhere, with enough in its main wallet for the level — sat at the table.
    private async Task<bool> SitAsync(long tableId, PokerLevelRow level, HashSet<long> busy, CancellationToken stop)
    {
        var least = checked(level.MinAmount * BuyInsInWallet);
        var free = _bots.Where(b => !busy.Contains(b.PlayerId) && b.Balance >= least).ToList();
        if (free.Count == 0)
        {
            return false;
        }

        var bot = free[_random.NextBelow(free.Count)];
        busy.Add(bot.PlayerId);
        var sitting = await _store.SitAsync(tableId, bot.PlayerId, 0, machine: true, stop);
        return sitting.Answer.IsDone;
    }

    private async Task<bool> LeaveAsync(PokerBotSitting bot, CancellationToken stop)
    {
        if (!bot.InHand)
        {
            var ended = await _store.EndSittingAsync(bot.SeatId, PokerLeft.LeftTable, stop);
            if (ended.IsDone)
            {
                return true;
            }
        }

        // In a hand (or one dealt meanwhile): it leaves after it, as a person who asks to.
        return (await _store.LeaveAfterHandAsync(bot.PlayerId, leave: true, stop)).IsDone;
    }

    // A need is due once its join delay — drawn when it is first seen — has passed.
    private bool Due<TKey>(Dictionary<TKey, DateTimeOffset> needs, TKey key, DateTimeOffset clock, PokerBotSettings on)
        where TKey : notnull
    {
        if (!needs.TryGetValue(key, out var at))
        {
            needs[key] = at = clock + TimeSpan.FromMilliseconds(Draw(on.JoinMinMs, on.JoinMaxMs));
        }

        return clock >= at;
    }

    private int QuotaOf(long seatId, PokerBotSettings? on)
    {
        if (!_quota.TryGetValue(seatId, out var quota))
        {
            _quota[seatId] = quota = Draw(on?.HandsMin ?? 1, on?.HandsMax ?? 1);
        }

        return quota;
    }

    private int Draw(int least, int most) => least + _random.NextBelow(Math.Max(1, most - least + 1));

    private static DateTimeOffset Min(DateTimeOffset a, DateTimeOffset b) => a < b ? a : b;

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "Poker AOF's bot settings could not be read ({Failures} times): no bot sits down, the seated ones leave after their hand")]
        public static partial void SettingsNotRead(ILogger logger, int failures, Exception exception);

        [LoggerMessage(Level = LogLevel.Warning, Message = "The bots' reserve could not be read for Poker AOF; the last read stands")]
        public static partial void ReserveNotRead(ILogger logger, Exception exception);
    }
}
