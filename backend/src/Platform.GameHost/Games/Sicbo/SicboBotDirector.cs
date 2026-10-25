using System.Globalization;
using Platform.Core.Ledger;
using Platform.GameHost.Games.Bots;

namespace Platform.GameHost.Games.Sicbo;

/// <summary>
/// What is left of Sicbo's bot director: house_capital's top-up. Sicbo's bots place no bet since 2026-10-13 (owner, "Ảo toàn
/// bộ": every Sicbo bot is display-only, <see cref="SicboVirtualTable"/>) — no bet writer, no bot bet budget, no bot refill.
/// Sicbo is house-banked: every bet is against house_capital, which a round that pays out more than it took sends below
/// zero (V002:107 lets it). So, as long as Sicbo runs — with the virtual table on or off — the host that holds the round
/// lease (<see cref="SicboDriver.Lease"/>) tops house_capital up to <see cref="HouseTarget"/> from coin_issuance whenever
/// it is below <see cref="HouseFloor"/> (owner's decision 2026-10-12, tidy books), once a minute, OUTSIDE any settlement
/// (<see cref="BotFund.TopUpSystemAsync"/>, keyed by the minute: two hosts never both mint).
/// </summary>
internal sealed partial class SicboBotDirector(SicboDriver driver, BotFund fund, TimeProvider time, ILogger<SicboBotDirector> logger)
    : BackgroundService
{
    /// <summary>Keep house_capital above this much, topping it up to the target — a comfortable buffer for a sandbox.</summary>
    private const long HouseFloor = 100_000_000;
    private const long HouseTarget = 1_000_000_000;

    private static readonly TimeSpan Poll = TimeSpan.FromMilliseconds(500);
    private static readonly TimeSpan FundEvery = TimeSpan.FromMinutes(1);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var nextFund = time.GetUtcNow() + FundEvery;
        using var ticks = new PeriodicTimer(Poll, time);
        while (await ticks.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false))
        {
            var now = time.GetUtcNow();
            if (driver.Lease is null || now < nextFund)
            {
                continue;
            }

            await TopUpAsync((now.ToUnixTimeSeconds() / 60).ToString(CultureInfo.InvariantCulture), stoppingToken).ConfigureAwait(false);
            nextFund = now + FundEvery;
        }
    }

    private async Task TopUpAsync(string cycle, CancellationToken stop)
    {
        try
        {
            if (await fund.TopUpSystemAsync(AccountKind.HouseCapital, HouseFloor, HouseTarget, cycle, stop).ConfigureAwait(false))
            {
                Log.HouseToppedUp(logger);
            }
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
            // The host is stopping; the next lease-holder tops up on its own cadence.
        }
        catch (Exception ex)
        {
            Log.TopUpCycleFailed(logger, ex);
        }
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Information, Message = "Sicbo: house_capital topped up")]
        public static partial void HouseToppedUp(ILogger logger);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Sicbo: house_capital's top-up could not run; retrying next cycle")]
        public static partial void TopUpCycleFailed(ILogger logger, Exception exception);
    }
}
