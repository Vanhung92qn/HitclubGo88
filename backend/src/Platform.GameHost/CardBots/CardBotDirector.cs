using System.Collections.Frozen;
using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using Platform.GameHost.Tables;
using Platform.Infrastructure.Tables;

namespace Platform.GameHost.CardBots;

/// <summary>
/// The card-game bots of ONE table host (docs/THIET-KE-BOT-GAME-BAI.md §4.1, §4.2). Every <see cref="Tick"/> it looks at the
/// host's tables: where a person waits at a table with a free place, of a game whose bots are on, at a stake the admin
/// allows, it sits a bot down after a person's pause — one at a time, up to the admin's number; and it asks a bot to leave,
/// at the end of its round, once it has played its rounds, its table has nobody left, or its game is off. The settings are
/// read every <see cref="SettingsEvery"/> and the reserve every <see cref="ReserveEvery"/>, off every table's loop.
/// </summary>
/// <remarks>
/// It fails CLOSED: settings it cannot read are no game's — no new bot sits down and every seated bot leaves after its
/// round; and before the reserve is read nobody can be told from a bot, so no bot sits down either. A bot is nothing but a
/// player to the tables: it joins a pool as a page does (<see cref="CardBotSeat"/>), and the table decides — its money
/// above all, read again under the table's own lock.
/// </remarks>
internal sealed class CardBotDirector(
    ICardBotSettings settings,
    ICardBotReserve reserve,
    Func<IReadOnlyList<TableLook>> tables,
    ITableRooms rooms,
    IEnumerable<ITableGame> tableGames,
    IEnumerable<ICardBotGame> botGames,
    TimeProvider time,
    ILogger logger) : BackgroundService
{
    public static readonly TimeSpan Tick = TimeSpan.FromSeconds(1);
    public static readonly TimeSpan SettingsEvery = TimeSpan.FromSeconds(2);
    public static readonly TimeSpan ReserveEvery = TimeSpan.FromSeconds(30);

    // A bot sits down with this many holds of its table in its wallet at least: a few rounds' worth.
    private const int HoldsInWallet = 3;

    private readonly FrozenDictionary<int, ITableGame> _tableGames = tableGames.ToFrozenDictionary(game => game.GameId);
    private readonly FrozenDictionary<int, ICardBotGame> _botGames = botGames.ToFrozenDictionary(game => game.GameId);
    private readonly Dictionary<long, CardBotSeat> _seats = [];
    private readonly Dictionary<long, DateTimeOffset> _planned = [];
    private readonly List<Task> _running = [];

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

        // A bot that has played its part leaves at the end of its round.
        foreach (var seat in _seats.Values)
        {
            if (seat.TableId != 0
                && (!IsOn(seat.GameId, out _) || !byTable.TryGetValue(seat.TableId, out var at) || PeopleAt(at) == 0 || seat.RoundsPlayed >= seat.RoundsTarget))
            {
                seat.Leave();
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
    }

    private void SeatABotAt(TableLook look, DateTimeOffset now)
    {
        if (!IsOn(look.GameId, out var on)
            || !_botGames.TryGetValue(look.GameId, out var botGame)
            || !_tableGames.TryGetValue(look.GameId, out var tableGame)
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
        var stakeIndex = tableGame.Rules.Stakes.IndexOf(look.Stake);
        if (stakeIndex < 0)
        {
            return;
        }

        // A game of the table stack holds nothing per round: the bot buys chips — the admin's number of stakes, within the
        // table's bounds — and comes with twice that, for a top-up. It books the very table (315), as its page does.
        long buyIn = 0;
        long need;
        if (tableGame.Rules.BuyIn is { } rules)
        {
            buyIn = Math.Clamp(checked(look.Stake * Random.Shared.Next(on.BuyInMinStakes, on.BuyInMaxStakes + 1)), rules.LeastBuyIn(look.Stake), rules.MostBuyIn(look.Stake));
            need = checked(buyIn * 2);
        }
        else
        {
            need = checked(tableGame.HoldFor(look.Stake, look.Places) * HoldsInWallet);
        }

        var free = _reserve.Where(bot => !_seats.ContainsKey(bot.PlayerId) && !look.Glance.Holds(bot.PlayerId) && bot.Balance >= need).ToList();
        if (free.Count == 0)
        {
            CardBotLog.NoBotWithMoney(logger, look.TableId, need);
            return;
        }

        var bot = free[Random.Shared.Next(free.Count)];
        var seat = new CardBotSeat(
            bot,
            look.GameId,
            look.TableId,
            buyIn > 0 ? look.TableId : new PoolNumber(look.GameId, stakeIndex, look.Places, CreateNew: false).Encode(),
            book: buyIn > 0,
            botGame,
            botGame.NewPlayer(bot.PlayerId, (CardBotSkill)on.Skill, buyIn),
            rooms,
            new CardBotTiming(Milliseconds(on.ThinkMinMs), Milliseconds(on.ThinkMaxMs), Milliseconds(on.ArrangeMinMs), Milliseconds(on.ArrangeMaxMs)),
            Random.Shared.Next(on.RoundsMin, on.RoundsMax + 1),
            IsSeatedBot,
            time,
            logger);
        _seats[bot.PlayerId] = seat;
        _running.Add(seat.RunAsync(_stopping));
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

    private static TimeSpan Milliseconds(int ms) => TimeSpan.FromMilliseconds(ms);
}
