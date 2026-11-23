using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Platform.Core.Ledger;
using Platform.Core.Time;
using Platform.Infrastructure.Hosting;

namespace Platform.Infrastructure.Lobby;

/// <summary>What the automatic mails need of the configuration: the site's host in capitals for the welcome (null: not configured).</summary>
public sealed record LobbyAutoMailOptions(string? Domain);

/// <summary>
/// The automatic mails (News &amp; Mail lane, Phase 3; V487) in the worker: every <see cref="Period"/>, for each mail whose switch is on, the
/// welcomes owed and the paid jackpot shares; every <see cref="BigWinEvery"/>, the big wins — each exactly once by its marker
/// (<see cref="LobbyAutoMailStore"/>), and only for what happened at or after its switch was turned on. One kind failing never stops the
/// others; its failure is reported and the mail sent at a later pass (its marker is written only with it).
/// </summary>
public sealed partial class LobbyAutoMailService(
    LobbyAutoMailStore store,
    GameHistory history,
    BusinessCalendar calendar,
    LobbyAutoMailOptions options,
    TimeProvider time,
    ILogger<LobbyAutoMailService> logger) : BackgroundService
{
    public static readonly TimeSpan Period = TimeSpan.FromSeconds(10);

    /// <summary>How often the big wins are scanned: person by person over the ledger, so not every pass.</summary>
    public static readonly TimeSpan BigWinEvery = TimeSpan.FromSeconds(60);

    /// <summary>How far back a big-win scan looks: a round that ends after its last movement is still caught (its marker keeps it once).</summary>
    public static readonly TimeSpan BigWinLookback = TimeSpan.FromHours(1);

    private DateTimeOffset _nextBigWin = DateTimeOffset.MinValue;

    /// <summary>One pass: how many mails it sent. A kind that failed is reported after every other kind had its turn.</summary>
    public async Task<int> PassAsync(CancellationToken cancellationToken)
    {
        var settings = await store.ReadSettingsAsync(cancellationToken).ConfigureAwait(false);
        var now = time.GetUtcNow();
        var sent = 0;
        List<Exception>? failures = null;

        async Task TurnAsync(Func<Task<int>> kind)
        {
            try
            {
                sent += await kind().ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
            {
                (failures ??= []).Add(ex);
            }
        }

        if (settings.WelcomeSince is { } welcomeSince)
        {
            await TurnAsync(() => WelcomesAsync(welcomeSince, cancellationToken)).ConfigureAwait(false);
        }

        if (settings.JackpotSince is { } jackpotSince)
        {
            await TurnAsync(() => JackpotSharesAsync(jackpotSince, cancellationToken)).ConfigureAwait(false);
        }

        if (settings.BigWinSince is { } bigWinSince && now >= _nextBigWin)
        {
            _nextBigWin = now + BigWinEvery;
            await TurnAsync(() => BigWinsAsync(bigWinSince, settings.BigWinThreshold, now, cancellationToken)).ConfigureAwait(false);
        }

        return failures switch
        {
            null => sent,
            [var only] => throw new InvalidOperationException($"Auto mail: a kind failed ({sent} mail(s) sent).", only),
            _ => throw new AggregateException($"Auto mail: {failures.Count} kinds failed ({sent} mail(s) sent).", failures),
        };
    }

    private async Task<int> WelcomesAsync(DateTimeOffset since, CancellationToken cancellationToken)
    {
        var sent = 0;
        foreach (var due in await store.ReadWelcomesDueAsync(since, cancellationToken).ConfigureAwait(false))
        {
            var (title, content) = AutoMail.Welcome(due.Name, options.Domain);
            if (await store.SendWelcomeAsync(due, title, content, cancellationToken).ConfigureAwait(false))
            {
                sent++;
                Log.Welcomed(logger, due.PlayerId);
            }
        }

        return sent;
    }

    private async Task<int> JackpotSharesAsync(DateTimeOffset since, CancellationToken cancellationToken)
    {
        var sent = 0;
        foreach (var due in await store.ReadJackpotSharesDueAsync(since, cancellationToken).ConfigureAwait(false))
        {
            var (title, content) = AutoMail.Jackpot(due.Won, JackpotCodes.NameOf(due.Code), due.Gn);
            if (await store.SendJackpotAsync(due, title, content, cancellationToken).ConfigureAwait(false))
            {
                sent++;
                Log.JackpotMailed(logger, due.PopId, due.PlayerId, due.Won);
            }
        }

        return sent;
    }

    // Every real player's rounds that ended in the window, at or over the threshold. A paid jackpot share is a line of its own in the
    // history (DayRound of kind JackpotPop) and has its own mail: it is never a big win too — the round's own net never holds it.
    private async Task<int> BigWinsAsync(DateTimeOffset since, long threshold, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var from = since > now - BigWinLookback ? since : now - BigWinLookback;
        var sent = 0;
        foreach (var playerId in await store.ReadPeopleAsync(cancellationToken).ConfigureAwait(false))
        {
            var big = (await history.ReadRoundsAsync(playerId, from, now, cancellationToken).ConfigureAwait(false))
                .Where(round => round.Kind != LedgerReferenceKind.JackpotPop && round.Net >= threshold)
                .ToList();
            if (big.Count == 0)
            {
                continue;
            }

            var mailed = await store.ReadBigWinsMailedAsync(playerId, cancellationToken).ConfigureAwait(false);
            foreach (var round in big.Where(round => !mailed.Contains((round.Kind, round.Id))))
            {
                var (title, content) = AutoMail.BigWin(round.Net, round.Service, TimeZoneInfo.ConvertTime(round.At, calendar.TimeZone).DateTime);
                if (await store.SendBigWinAsync(playerId, round, title, content, cancellationToken).ConfigureAwait(false))
                {
                    sent++;
                    Log.BigWinMailed(logger, playerId, round.Kind, round.Id, round.Net);
                }
            }
        }

        return sent;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(Period, time);
        try
        {
            do
            {
                try
                {
                    await PassAsync(stoppingToken).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is not OperationCanceledException || !stoppingToken.IsCancellationRequested)
                {
                    Log.PassFailed(logger, ex, Period);
                }
            }
            while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false));
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Shutdown.
        }
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Information, Message = "Auto mail: player {PlayerId} welcomed")]
        public static partial void Welcomed(ILogger logger, long playerId);

        [LoggerMessage(Level = LogLevel.Information, Message = "Auto mail: jackpot pop {PopId} share of player {PlayerId} ({Won}) mailed")]
        public static partial void JackpotMailed(ILogger logger, long popId, long playerId, long won);

        [LoggerMessage(Level = LogLevel.Information, Message = "Auto mail: big win of player {PlayerId}, round {Kind}:{RoundId} ({Net}) mailed")]
        public static partial void BigWinMailed(ILogger logger, long playerId, short kind, long roundId, long net);

        [LoggerMessage(Level = LogLevel.Error, Message = "Auto mail: the pass failed; the next in {Period}")]
        public static partial void PassFailed(ILogger logger, Exception exception, TimeSpan period);
    }
}

public static class LobbyAutoMailServiceCollectionExtensions
{
    /// <summary>
    /// The worker's automatic mails (<see cref="LobbyAutoMailService"/>, V487): a welcome, a jackpot share paid, a big win. The welcome names
    /// the site by <c>Platform:PublicOrigin</c>. Requires <c>AddPlatformDefaults</c> (NpgsqlDataSource, TimeProvider, BusinessCalendar).
    /// </summary>
    public static IServiceCollection AddLobbyAutoMail(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        services.AddSingleton(new LobbyAutoMailOptions(LobbyTickerLines.DomainOf(configuration[PublicOrigin.ConfigurationKey])));
        services.AddSingleton<LobbyAutoMailStore>();
        // The big win reads each person's rounds as the golden board does (GameHistory.ReadRoundsAsync).
        services.TryAddSingleton<GameHistory>();
        services.AddHostedService<LobbyAutoMailService>();
        return services;
    }
}
