using Games.LoDe;
using Platform.Core.Time;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games.LoDe;

namespace Platform.GameHost.Games.LoDe.Classic;

/// <summary>
/// What drives <see cref="LoDeClassicBotChatter"/> on every host (docs/THIET-KE-LO-DE.md §19): a tick every
/// <see cref="TickEvery"/> with the stations on sale (today's before their cutoff, then the next day's); the crowd's names read
/// again every <see cref="NamesEvery"/>, the stations' calendar and what each region sells every <see cref="StationsEvery"/>; and today's kept sheets every
/// <see cref="SheetsEvery"/>, each station's first seen told to the chatter. The sheets kept before this host's first look get
/// no reaction: it would come late. Off while the chat is off. Chat is decoration: a failure is logged now and then and the
/// loop goes on; nothing it does touches money or writes a row.
/// </summary>
internal sealed partial class LoDeClassicBotChatterLoop(
    LoDeClassicBotChatter chatter,
    LoDeHistoryStore history,
    LoDeClassicStore classic,
    LoDeDrawStore draws,
    DatabaseWork database,
    LoDeClassicOptions game,
    BusinessCalendar calendar,
    TimeProvider time,
    ILogger<LoDeClassicBotChatterLoop> logger) : BackgroundService
{
    public static readonly TimeSpan TickEvery = TimeSpan.FromSeconds(1);

    public static readonly TimeSpan NamesEvery = TimeSpan.FromMinutes(5);

    public static readonly TimeSpan StationsEvery = TimeSpan.FromMinutes(10);

    public static readonly TimeSpan SheetsEvery = TimeSpan.FromSeconds(10);

    private readonly LogThrottle _failures = new(time, TimeSpan.FromSeconds(30));
    private readonly HashSet<(string Station, DateOnly Day)> _seen = [];
    private DateTimeOffset? _namesAt;
    private (DateTimeOffset At, IReadOnlyList<LoDeStation> Stations)? _stations;
    private DateTimeOffset? _sheetsAt;
    private bool _looked;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // Always running: the chat's switch is read at each tick (the bot settings turn it on and off live); off, a tick does nothing.
        var namelessTold = false;
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                if (chatter.On)
                {
                    if (!namelessTold && chatter.Nameless)
                    {
                        Log.Nameless(logger, LoDeClassicOptions.GameId);
                    }

                    namelessTold = true;
                    await StepAsync(time.GetUtcNow(), stoppingToken);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception exception)
            {
                if (_failures.TryWrite(out var heldBack))
                {
                    Log.Failed(logger, exception, heldBack);
                }
            }

            try
            {
                await Task.Delay(TickEvery, time, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }

    /// <summary>One step at <paramref name="now"/>: the names and the calendar when due, today's sheets kept since the last look, then the chatter's tick.</summary>
    internal async Task StepAsync(DateTimeOffset now, CancellationToken cancellationToken)
    {
        if (_namesAt is not { } namesAt || now - namesAt >= NamesEvery || now < namesAt)
        {
            chatter.Know(await database.BoundedAsync(history.ReadCrowdNamesAsync, cancellationToken));
            _namesAt = now;
        }

        if (_stations is not { } known || now - known.At >= StationsEvery || now < known.At)
        {
            known = (now, await database.BoundedAsync(classic.ReadStationsAsync, cancellationToken));
            _stations = known;
            var catalog = new Dictionary<Region, IReadOnlyList<LoDeCategory>>();
            foreach (var region in known.Stations.Select(station => station.Region).Distinct())
            {
                catalog[region] = await database.BoundedAsync(ct => draws.ReadCatalogAsync(LoDeClassicOptions.GameId, region, ct), cancellationToken);
            }

            chatter.Sells(catalog);
        }

        var today = calendar.BusinessDayOf(now);
        if (_sheetsAt is not { } sheetsAt || now - sheetsAt >= SheetsEvery || now < sheetsAt)
        {
            _sheetsAt = now;
            var stations = known.Stations.ToDictionary(station => station.Code, StringComparer.Ordinal);
            foreach (var kept in await database.BoundedAsync(ct => classic.ReadSheetsOfDayAsync(today, ct), cancellationToken))
            {
                if (_seen.Add((kept.Station, today)) && _looked && stations.TryGetValue(kept.Station, out var station))
                {
                    chatter.Kept(station, today, kept.Sheet, now);
                }
            }

            _looked = true;
            _seen.RemoveWhere(seen => seen.Day < today);
        }

        chatter.Tick(now, OnSale(game, calendar, known.Stations, today, now));
    }

    /// <summary>The stations on sale at <paramref name="now"/>: today's before their cutoff; once the day's sale is over, the next day's.</summary>
    internal static IReadOnlyList<SaleStation> OnSale(LoDeClassicOptions game, BusinessCalendar calendar, IReadOnlyList<LoDeStation> stations, DateOnly today, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(game);
        ArgumentNullException.ThrowIfNull(stations);
        for (var day = today; day <= today.AddDays(1); day = day.AddDays(1))
        {
            var onSale = stations.Where(station => station.DrawsOn(day))
                .Select(station => new SaleStation(station, day, game.PlanOf(station, day, now, calendar).ClosesAt))
                .Where(sale => now < sale.ClosesAt)
                .ToList();
            if (onSale.Count > 0)
            {
                return onSale;
            }
        }

        return [];
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "Lô Đề bot chat failed a step; the room goes on without it ({HeldBack} more failures since the last line)")]
        public static partial void Failed(ILogger logger, Exception exception, long heldBack);

        [LoggerMessage(Level = LogLevel.Error, Message = "Lô Đề bot chat is on and Crowd:Uses:{GameId} names no guests: nobody talks in the room")]
        public static partial void Nameless(ILogger logger, short gameId);
    }
}
