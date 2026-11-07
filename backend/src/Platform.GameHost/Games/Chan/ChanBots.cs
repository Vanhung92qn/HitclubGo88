using Games.Chan;
using Platform.Infrastructure.Games.Chan;
using Platform.Infrastructure.Tables;

namespace Platform.GameHost.Games.Chan;

/// <summary>
/// Chắn's bots (docs/THIET-KE-CHAN.md §10, owner decision Q13), run by the driver while it holds the lease: a bot of the card reserve (a
/// kind 2 player, its own wallet) sits at a public table where a person has waited alone, gets ready, starts when it owns the table, plays
/// its seat with the Mốc brain (<see cref="ChanBrain"/>) from that seat's sight only (<see cref="SeatSight"/>, CLAUDE.md rule 17), and leaves
/// a table no person sits at any more. Every action goes through the store as a person's does — the same locks, the same refusals; a bot's
/// move names its command "bot-round-move" (the command ids V320 takes) so a step taken twice applies once. Nothing here is kept but timers: a host that takes the lease
/// over starts them afresh.
/// </summary>
internal sealed partial class ChanBots(
    ChanRoundStore store,
    ICardBotReserve reserve,
    IRandomSource random,
    IConfiguration configuration,
    TimeProvider time,
    ILogger<ChanBots> logger)
{
    /// <summary>How long a person waits alone before a bot sits down with it.</summary>
    public static readonly TimeSpan JoinAfter = TimeSpan.FromSeconds(4);

    /// <summary>How long a bot "thinks" before a move or a word: at least, and at most (never past its clock).</summary>
    public const int ThinkLeastMs = 700;

    public const int ThinkMostMs = 2_500;

    private static readonly TimeSpan LookEvery = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan SwitchEvery = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan ReserveEvery = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan TouchEvery = TimeSpan.FromSeconds(10);

    private readonly Dictionary<long, long> _aloneSince = [];
    private readonly Dictionary<string, long> _due = new(StringComparer.Ordinal);
    private IReadOnlyList<CardBotRow> _reserve = [];
    private HashSet<long> _botIds = [];
    private long _lookDue;
    private long _reserveDue;
    private long _touchDue;
    private long _switchDue;
    private bool _switchOn;

    /// <summary>
    /// Whether the host lets the bots play at all (configuration <c>Chan:Bots:Enabled</c>, on unless set off). The admin page's switch
    /// (<c>game.chan_settings.bots</c>, V322, owner decision Q21) is read every few seconds on top: off, no bot sits down, the bots at a
    /// waiting table leave it, and a bot in a round plays it to its end.
    /// </summary>
    public bool Enabled => configuration.GetValue("Chan:Bots:Enabled", true);

    /// <summary>One look at the tables, at most once a <see cref="LookEvery"/>; true when something was written.</summary>
    public async Task<bool> StepAsync(CancellationToken stop)
    {
        if (!Enabled || time.GetTimestamp() < _lookDue)
        {
            return false;
        }

        _lookDue = time.GetTimestamp() + Ticks(LookEvery);
        if (time.GetTimestamp() >= _switchDue)
        {
            _switchDue = time.GetTimestamp() + Ticks(SwitchEvery);
            _switchOn = await store.ReadBotsOnAsync(stop);
        }

        if (time.GetTimestamp() >= _reserveDue)
        {
            _reserveDue = time.GetTimestamp() + Ticks(ReserveEvery);
            _reserve = await reserve.ReadAsync(stop);
            _botIds = [.. _reserve.Select(bot => bot.PlayerId)];
        }

        var moved = false;
        var seatedBots = new List<long>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var table in await store.ReadOpenTablesAsync(stop))
        {
            if (table.Seated == 0 || table.Kind != ChanTableRow.Public)
            {
                continue;
            }

            try
            {
                moved |= await TableAsync(table.Id, seatedBots, seen, stop);
            }
            catch (Exception ex) when (!stop.IsCancellationRequested && ex is not OperationCanceledException)
            {
                Log.TableFailed(logger, ex, table.Id);
            }
        }

        foreach (var key in _due.Keys.Where(key => !seen.Contains(key)).ToList())
        {
            _due.Remove(key);
        }

        if (seatedBots.Count > 0 && time.GetTimestamp() >= _touchDue)
        {
            // A bot has no socket to keep its seat alive: the driver would release it as gone (ChanDriver.SeatKept).
            _touchDue = time.GetTimestamp() + Ticks(TouchEvery);
            await store.TouchAsync(seatedBots, stop);
        }

        return moved;
    }

    private async Task<bool> TableAsync(long tableId, List<long> seatedBots, HashSet<string> seen, CancellationToken stop)
    {
        if (await store.ReadTableAsync(tableId, stop) is not { } read)
        {
            return false;
        }

        var nowMs = read.Clock.ToUnixTimeMilliseconds();
        var bots = read.Seats.Where(seat => _botIds.Contains(seat.PlayerId)).ToList();
        var people = read.Seats.Count - bots.Count;
        seatedBots.AddRange(bots.Select(seat => seat.PlayerId));
        if (read.Round is { Status: ChanRoundRead.Playing } live)
        {
            _aloneSince.Remove(tableId);
            var moved = false;
            foreach (var bot in bots)
            {
                moved |= await PlayAsync(read, live, bot.PlayerId, nowMs, seen, stop);
            }

            return moved;
        }

        if (ChanTimeline.Shown(read, nowMs) is not null)
        {
            return false;
        }

        // The table waits. No person (or the bots switched off): its bots go. A person alone long enough: a bot sits down.
        if (people == 0 || !_switchOn)
        {
            var left = false;
            foreach (var bot in bots)
            {
                left |= (await store.LeaveAsync(bot.PlayerId, stop)).Done;
            }

            return left;
        }

        if (read.Seats.Count == 1)
        {
            if (!_aloneSince.TryGetValue(tableId, out var since))
            {
                _aloneSince[tableId] = nowMs;
                return false;
            }

            if (nowMs - since < (long)JoinAfter.TotalMilliseconds)
            {
                return false;
            }

            _aloneSince.Remove(tableId);
            return await SeatABotAsync(read, stop);
        }

        _aloneSince.Remove(tableId);
        var acted = false;
        foreach (var bot in bots)
        {
            var owner = read.Owner?.PlayerId == bot.PlayerId;
            if (!owner && !bot.Ready && Due($"ready:{tableId}:{bot.SeatId}", nowMs, seen))
            {
                acted |= (await store.ReadyAsync(bot.PlayerId, stop)).Done;
            }

            if (owner && ChanRoundStore.CanStart(read.Seats, read.Round, bot.PlayerId, nowMs) && Due($"start:{tableId}:{bot.SeatId}", nowMs, seen))
            {
                acted |= (await store.StartAsync(tableId, bot.PlayerId, random, stop)).Answer.Done;
            }
        }

        return acted;
    }

    /// <summary>A bot of the reserve whose wallet covers the table, seated there (one not seated elsewhere: the store refuses the others).</summary>
    private async Task<bool> SeatABotAsync(ChanTableRead read, CancellationToken stop)
    {
        var fitting = _reserve.Where(bot => bot.Balance >= read.Table.Entry * 2).ToList();
        for (var attempt = 0; attempt < 5 && fitting.Count > 0; attempt++)
        {
            var bot = fitting[random.NextBelow(fitting.Count)];
            var answer = await store.JoinTableAsync(read.Table.Id, bot.PlayerId, bot.Balance, stop);
            if (answer.Done)
            {
                Log.Seated(logger, bot.PlayerId, read.Table.Id);
                return true;
            }

            fitting.Remove(bot);
        }

        return false;
    }

    /// <summary>A bot's seat in a round in play: when the round waits for it, its move after a moment to think — from its own sight.</summary>
    private async Task<bool> PlayAsync(ChanTableRead read, ChanRoundRead live, long botId, long nowMs, HashSet<string> seen, CancellationToken stop)
    {
        var place = live.PlaceOf(botId);
        var round = live.Round;
        if (place < 0 || round.Stage == Stage.Ended || round.Awaited.FirstOrDefault(entry => entry.Seat == place) is not { } awaited)
        {
            return false;
        }

        var key = $"move:{live.Id}:{live.Moves.Count}:{place}";
        if (!Due(key, nowMs, seen, awaited.Deadline))
        {
            return false;
        }

        if (ChanBrain.Decide(SeatSight.Of(round, place), random) is not { } move)
        {
            return false;
        }

        var result = await store.MoveAsync(read.Table.Id, botId, $"bot-{live.Id}-{live.Moves.Count}", move, stop);
        return result.Outcome == ChanMoveOutcome.Applied;
    }

    /// <summary>Whether a scheduled action is due: the first look schedules it a moment to think ahead (before its clock), a later look takes it.</summary>
    private bool Due(string key, long nowMs, HashSet<string> seen, long? deadline = null)
    {
        seen.Add(key);
        if (!_due.TryGetValue(key, out var at))
        {
            var think = ThinkLeastMs + random.NextBelow(ThinkMostMs - ThinkLeastMs);
            at = deadline is { } until ? Math.Min(nowMs + think, until - 1_000) : nowMs + think;
            _due[key] = at;
        }

        return at <= nowMs;
    }

    private long Ticks(TimeSpan span) => (long)(span.TotalSeconds * time.TimestampFrequency);

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Information, Message = "Chan: bot {BotId} sat down at table {TableId}")]
        public static partial void Seated(ILogger logger, long botId, long tableId);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Chan: the bots of table {TableId} could not act this look; tried again at the next")]
        public static partial void TableFailed(ILogger logger, Exception exception, long tableId);
    }
}
