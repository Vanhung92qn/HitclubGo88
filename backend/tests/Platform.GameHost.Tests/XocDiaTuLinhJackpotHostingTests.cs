using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Platform.Core.Time;
using Platform.GameHost.Games.XocDia.TuLinh;
using Platform.GameHost.Tests.Rooms;
using Platform.Infrastructure.Games.Jackpot;
using Platform.Infrastructure.Games.XocDia;
using Platform.Infrastructure.Identity;

namespace Platform.GameHost.Tests;

/// <summary>
/// Tứ Linh's jackpot as the host reads its switch (<see cref="JackpotSwitch"/> — LAB ONLY): off unless switched on AND
/// public sign-up closed — open, or its setting missing, keeps it off and says why — and a wrong value stops the host.
/// </summary>
public sealed class XocDiaTuLinhJackpotHostingTests
{
    [Fact]
    public void It_ships_off_and_runs_only_switched_on_with_public_sign_up_closed()
    {
        Assert.False(Read().Jackpot.Enabled);
        Assert.False(Read((JackpotSwitch.EnabledKey(XocDiaJackpotRoom.GameId), "true")).Jackpot.Enabled);
        Assert.False(Read((JackpotSwitch.EnabledKey(XocDiaJackpotRoom.GameId), "true"), (IdentityOptions.RegistrationOpenKey, "true")).Jackpot.Enabled);
        Assert.False(Read((JackpotSwitch.EnabledKey(XocDiaJackpotRoom.GameId), "false"), (IdentityOptions.RegistrationOpenKey, "false")).Jackpot.Enabled);
        Assert.True(Read((JackpotSwitch.EnabledKey(XocDiaJackpotRoom.GameId), "true"), (IdentityOptions.RegistrationOpenKey, "false")).Jackpot.Enabled);
    }

    [Fact]
    public void Switched_on_with_sign_up_open_it_says_why_it_stays_off_and_on_it_says_it_is_lab_only()
    {
        Assert.Empty(Read().Logs.Errors);
        var open = Read((JackpotSwitch.EnabledKey(XocDiaJackpotRoom.GameId), "true"));
        Assert.Contains("sign-up is open", Assert.Single(open.Logs.Errors), StringComparison.Ordinal);

        var on = Read((JackpotSwitch.EnabledKey(XocDiaJackpotRoom.GameId), "true"), (IdentityOptions.RegistrationOpenKey, "false"));
        Assert.Empty(on.Logs.Errors);
        Assert.Contains(on.Logs.AtLevel(LogLevel.Warning), line => line.Contains("LAB ONLY", StringComparison.Ordinal));
    }

    [Fact]
    public void A_wrong_value_stops_the_host()
    {
        Assert.Throws<InvalidOperationException>(() => Read((JackpotSwitch.EnabledKey(XocDiaJackpotRoom.GameId), "yes")));
        Assert.Throws<InvalidOperationException>(() => Read((JackpotSwitch.EnabledKey(XocDiaJackpotRoom.GameId), "true"), (IdentityOptions.RegistrationOpenKey, "no")));
    }

    private static (XocDiaTuLinhJackpot Jackpot, RoomLogs Logs) Read(params (string Key, string? Value)[] settings)
    {
        var logs = new RoomLogs();
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(settings.Select(setting => new KeyValuePair<string, string?>(setting.Key, setting.Value)))
            .Build();
        using var provider = new ServiceCollection()
            .AddSingleton<IConfiguration>(configuration)
            .AddSingleton(TimeProvider.System)
            .AddSingleton(BusinessCalendar.FromTimeZoneId(BusinessCalendar.DefaultTimeZoneId))
            .AddLogging(logging => logging.AddProvider(logs))
            .AddXocDiaTuLinh()
            .BuildServiceProvider();
        return (provider.GetRequiredService<XocDiaTuLinhJackpot>(), logs);
    }
}
