using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Platform.Core.Time;
using Platform.GameHost.Games.Bots;
using Platform.GameHost.Games.TaiXiu;
using Platform.GameHost.Games.XocDia.TuLinh;
using Platform.GameHost.Tests.Rooms;
using Platform.Infrastructure.Games.Crowd;

namespace Platform.GameHost.Tests;

/// <summary>Xóc Đĩa's switches as the host reads them (<see cref="XocDiaTuLinhHosting"/>): its virtual table's, and its guests' chat.</summary>
public sealed class XocDiaTuLinhHostingTests
{
    /// <summary>Game 14's crowd names, as production sets them aside (deploy/compose.yml, Crowd__Uses__14__*).</summary>
    private static readonly (string Key, string? Value)[] NamesForXocDia =
    [
        (CrowdUses.ReserveKey, "15000"),
        ("Crowd:Uses:14:Seats:Size", "74"), ("Crowd:Uses:14:Seats:StayMinutes", "5"),
        ("Crowd:Uses:14:Guests:Size", "91"), ("Crowd:Uses:14:Guests:StayMinutes", "4"),
        ("Crowd:Uses:14:Racers:Size", "120"),
    ];

    /// <summary>Crowd names set aside for another game only.</summary>
    private static readonly (string Key, string? Value)[] NamesForSicboOnly =
    [
        (CrowdUses.ReserveKey, "15000"), ("Crowd:Uses:407:Guests:Size", "100"), ("Crowd:Uses:407:Guests:StayMinutes", "5"),
    ];

    /// <summary>
    /// One name in one place at a time (owner, 2026-10-16): the virtual table is on only while the crowd's names set some aside
    /// for game 14 — its guests are those, never names another game shows — and only when switched on.
    /// </summary>
    [Theory]
    [InlineData(true, true)]
    [InlineData(false, false)]
    public void The_virtual_table_is_on_only_while_crowd_names_are_set_aside_for_game_14(bool forXocDia, bool on)
    {
        var names = forXocDia ? NamesForXocDia : NamesForSicboOnly;
        var (table, chatter) = Read([(XocDiaTuLinhHosting.VirtualEnabledKey, "true"), (XocDiaTuLinhHosting.VirtualChatEnabledKey, "true"), .. names]);
        Assert.Equal(on, table.Enabled);
        Assert.Equal(on, chatter.Enabled);

        // Off unless switched on, whatever the names; and on with no name set aside at all, off.
        Assert.False(Read(names).Table.Enabled);
        Assert.False(Read((XocDiaTuLinhHosting.VirtualEnabledKey, "true")).Table.Enabled);
    }

    /// <summary>
    /// A table switched off says nothing, whatever the names (lead, 2026-10-16: it ships off, and no Crowd__Uses__14 line with it);
    /// switched on with no name set aside, it says once why it stays off.
    /// </summary>
    [Fact]
    public void A_table_switched_off_says_nothing_and_one_switched_on_without_names_says_why_it_stays_off()
    {
        Assert.Empty(ErrorsOf());
        Assert.Empty(ErrorsOf((XocDiaTuLinhHosting.VirtualEnabledKey, "false")));
        Assert.Empty(ErrorsOf(NamesForSicboOnly));
        Assert.Empty(ErrorsOf([(XocDiaTuLinhHosting.VirtualEnabledKey, "true"), .. NamesForXocDia]));
        Assert.Contains("Crowd:Uses:14", Assert.Single(ErrorsOf([(XocDiaTuLinhHosting.VirtualEnabledKey, "true"), .. NamesForSicboOnly])), StringComparison.Ordinal);
    }

    [Fact]
    public void Chat_is_off_by_default_at_tai_xius_lines_a_minute_and_a_wrong_setting_stops_the_host()
    {
        var chatter = Read().Chatter;
        Assert.False(chatter.Enabled);
        Assert.Equal(TaiXiuBotOptions.DefaultChatPerMinute, chatter.PerMinute);
        Assert.Equal(20, chatter.PerMinute);

        // On with the virtual table and its chat both on: either alone is not enough.
        Assert.True(Read([(XocDiaTuLinhHosting.VirtualEnabledKey, "true"), (XocDiaTuLinhHosting.VirtualChatEnabledKey, "true"), (XocDiaTuLinhHosting.VirtualChatPerMinuteKey, "12"), .. NamesForXocDia]).Chatter is { Enabled: true, PerMinute: 12 });
        Assert.False(Read([(XocDiaTuLinhHosting.VirtualChatEnabledKey, "true"), .. NamesForXocDia]).Chatter.Enabled);
        Assert.False(Read([(XocDiaTuLinhHosting.VirtualEnabledKey, "true"), .. NamesForXocDia]).Chatter.Enabled);

        foreach (var (key, wrong) in new[]
        {
            (XocDiaTuLinhHosting.VirtualChatEnabledKey, "yes"), (XocDiaTuLinhHosting.VirtualChatPerMinuteKey, "-1"),
            (XocDiaTuLinhHosting.VirtualChatPerMinuteKey, "601"), (XocDiaTuLinhHosting.VirtualChatPerMinuteKey, "fast"),
            (XocDiaTuLinhHosting.VirtualEnabledKey, "yes"), ("Crowd:Uses:14:Seats:StayMinutes", "21"),
        })
        {
            Assert.Throws<InvalidOperationException>(() => Read([.. NamesForXocDia.Where(setting => setting.Key != key), (key, wrong)]));
        }
    }

    /// <summary>The virtual table and the chatter as the host makes them of <paramref name="settings"/>.</summary>
    private static (XocDiaTuLinhVirtualTable Table, XocDiaTuLinhBotChatter Chatter) Read(params (string Key, string? Value)[] settings) => Read(new RoomLogs(), settings);

    /// <summary>The Error lines the host writes as it makes the virtual table of <paramref name="settings"/>.</summary>
    private static IReadOnlyList<string> ErrorsOf(params (string Key, string? Value)[] settings)
    {
        var logs = new RoomLogs();
        Read(logs, settings);
        return logs.Errors;
    }

    private static (XocDiaTuLinhVirtualTable Table, XocDiaTuLinhBotChatter Chatter) Read(RoomLogs logs, (string Key, string? Value)[] settings)
    {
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
        return (provider.GetRequiredService<XocDiaTuLinhVirtualTable>(), provider.GetRequiredService<XocDiaTuLinhBotChatter>());
    }
}
