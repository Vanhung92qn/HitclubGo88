using Games.XocDia;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Platform.Core.Time;
using Platform.GameHost.Games.Bots;
using Platform.GameHost.Games.House;
using Platform.GameHost.Games.TaiXiu;
using Platform.GameHost.Games.XocDia.Classic;
using Platform.GameHost.Games.XocDia.SevenGates;
using Platform.GameHost.Games.XocDia.TuLinh;
using Platform.GameHost.Realtime;
using Platform.GameHost.Tests.Rooms;
using Platform.Infrastructure.Games.Crowd;

namespace Platform.GameHost.Tests;

/// <summary>
/// The classic game's switches as the host reads them (<see cref="XocDiaClassicHosting"/>): its virtual table's and its guests'
/// chat — its own (owner, 2026-10-17: the classic game and Tứ Linh are independent): Tứ Linh's switches and names turn none of
/// them on, nor its turn Tứ Linh's.
/// </summary>
public sealed class XocDiaClassicHostingTests
{
    /// <summary>Game 9's crowd names, as the classic table's proposals size them.</summary>
    private static readonly (string Key, string? Value)[] NamesForClassic =
    [
        (CrowdUses.ReserveKey, "15000"),
        ("Crowd:Uses:9:Seats:Size", "120"), ("Crowd:Uses:9:Seats:StayMinutes", "5"),
        ("Crowd:Uses:9:Guests:Size", "63"), ("Crowd:Uses:9:Guests:StayMinutes", "4"),
    ];

    /// <summary>Tứ Linh's names alone (deploy/compose.yml, Crowd__Uses__14__*).</summary>
    private static readonly (string Key, string? Value)[] NamesForTuLinhOnly =
    [
        (CrowdUses.ReserveKey, "15000"),
        ("Crowd:Uses:14:Seats:Size", "74"), ("Crowd:Uses:14:Seats:StayMinutes", "5"),
        ("Crowd:Uses:14:Guests:Size", "91"), ("Crowd:Uses:14:Guests:StayMinutes", "4"),
    ];

    [Fact]
    public void It_ships_off_and_is_on_only_when_switched_on_with_names_for_game_9()
    {
        Assert.False(Read().Table.Enabled);
        Assert.False(Read(NamesForClassic).Table.Enabled);
        Assert.True(Read([(XocDiaClassicHosting.VirtualEnabledKey, "true"), .. NamesForClassic]).Table.Enabled);
        Assert.False(Read([(XocDiaClassicHosting.VirtualEnabledKey, "true"), .. NamesForTuLinhOnly]).Table.Enabled);
        Assert.False(Read((XocDiaClassicHosting.VirtualEnabledKey, "true")).Table.Enabled);
    }

    /// <summary>Independent: Tứ Linh's switch on, with names for both games, leaves the classic table off; the classic's on leaves Tứ Linh's off.</summary>
    [Fact]
    public void Tu_linhs_switches_never_turn_the_classic_table_on_nor_the_classics_tu_linhs()
    {
        (string Key, string? Value)[] both =
        [
            (CrowdUses.ReserveKey, "15000"),
            ("Crowd:Uses:9:Seats:Size", "120"), ("Crowd:Uses:9:Guests:Size", "63"),
            ("Crowd:Uses:14:Seats:Size", "74"), ("Crowd:Uses:14:Guests:Size", "91"),
        ];

        var tuLinhOn = Read([(XocDiaTuLinhHosting.VirtualEnabledKey, "true"), (XocDiaTuLinhHosting.VirtualChatEnabledKey, "true"), .. both]);
        Assert.False(tuLinhOn.Table.Enabled);
        Assert.False(tuLinhOn.Chatter.Enabled);
        Assert.True(tuLinhOn.TuLinh.Enabled);

        var classicOn = Read([(XocDiaClassicHosting.VirtualEnabledKey, "true"), (XocDiaClassicHosting.VirtualChatEnabledKey, "true"), .. both]);
        Assert.True(classicOn.Table.Enabled);
        Assert.True(classicOn.Chatter.Enabled);
        Assert.False(classicOn.TuLinh.Enabled);
    }

    /// <summary>Switched off, it says nothing, whatever the names; switched on with none for game 9, it says once why it stays off.</summary>
    [Fact]
    public void A_table_switched_off_says_nothing_and_one_switched_on_without_names_says_why_it_stays_off()
    {
        Assert.Empty(ErrorsOf());
        Assert.Empty(ErrorsOf((XocDiaClassicHosting.VirtualEnabledKey, "false")));
        Assert.Empty(ErrorsOf(NamesForClassic));
        Assert.Empty(ErrorsOf([(XocDiaClassicHosting.VirtualEnabledKey, "true"), .. NamesForClassic]));
        Assert.Contains("Crowd:Uses:9", Assert.Single(ErrorsOf([(XocDiaClassicHosting.VirtualEnabledKey, "true"), .. NamesForTuLinhOnly])), StringComparison.Ordinal);
    }

    [Fact]
    public void Chat_is_off_by_default_at_tai_xius_lines_a_minute_and_a_wrong_setting_stops_the_host()
    {
        var chatter = Read().Chatter;
        Assert.False(chatter.Enabled);
        Assert.Equal(TaiXiuBotOptions.DefaultChatPerMinute, chatter.PerMinute);

        Assert.True(Read([(XocDiaClassicHosting.VirtualEnabledKey, "true"), (XocDiaClassicHosting.VirtualChatEnabledKey, "true"), (XocDiaClassicHosting.VirtualChatPerMinuteKey, "12"), .. NamesForClassic]).Chatter is { Enabled: true, PerMinute: 12 });
        Assert.False(Read([(XocDiaClassicHosting.VirtualChatEnabledKey, "true"), .. NamesForClassic]).Chatter.Enabled);
        Assert.False(Read([(XocDiaClassicHosting.VirtualEnabledKey, "true"), .. NamesForClassic]).Chatter.Enabled);

        foreach (var (key, wrong) in new[]
        {
            (XocDiaClassicHosting.VirtualChatEnabledKey, "yes"), (XocDiaClassicHosting.VirtualChatPerMinuteKey, "-1"),
            (XocDiaClassicHosting.VirtualChatPerMinuteKey, "601"), (XocDiaClassicHosting.VirtualEnabledKey, "yes"),
        })
        {
            Assert.Throws<InvalidOperationException>(() => Read([.. NamesForClassic.Where(setting => setting.Key != key), (key, wrong)]));
        }
    }

    [Fact]
    public void Two_versions_side_by_side_each_run_their_own_parts_under_their_own_switches_and_names()
    {
        // A second version as the host registers one (2009's own comes with its wire): its own gid, switches and migration.
        var second = new XocDiaSevenGatesVersion(
            XocDiaVariants.SevenGates,
            "Xóc Đĩa (second)",
            "V-test",
            "Test:Second:Virtual:Enabled",
            "Test:Second:Virtual:ChatEnabled",
            "Test:Second:Virtual:ChatPerMinute");
        // Seat names only: standing guests scale by an audience curve of the game's own (CrowdDay), which 2009 has none of yet.
        (string Key, string? Value)[] namesForSecond = [("Crowd:Uses:2009:Seats:Size", "120"), ("Crowd:Uses:2009:Seats:StayMinutes", "5")];

        var one = Compose([]);
        var both = Compose([second]);

        // Every part of each started: its driver, its writer and its narrator — none dropped, as AddHostedService drops a second
        // of one type —, its drain and its house game.
        Assert.Equal(Count<IHostedService>(one) + 3, Count<IHostedService>(both));
        Assert.Equal(Count<IDrainParticipant>(one) + 1, Count<IDrainParticipant>(both));
        Assert.Equal(Count<IHouseRoomGame>(one) + 1, Count<IHouseRoomGame>(both));

        // The second's switches and names turn its table and chat on, never game 9's; game 9's never the second's.
        using (var provider = Provider(both, [(second.VirtualEnabledKey, "true"), (second.VirtualChatEnabledKey, "true"), (CrowdUses.ReserveKey, "15000"), .. namesForSecond]))
        {
            Assert.True(provider.GetRequiredKeyedService<XocDiaSevenGatesVirtualTable>(second.GameId).Enabled);
            Assert.True(provider.GetRequiredKeyedService<XocDiaSevenGatesBotChatter>(second.GameId).Enabled);
            Assert.False(provider.GetRequiredKeyedService<XocDiaSevenGatesVirtualTable>(XocDiaClassicHosting.Version.GameId).Enabled);
            Assert.False(provider.GetRequiredKeyedService<XocDiaSevenGatesBotChatter>(XocDiaClassicHosting.Version.GameId).Enabled);
            Assert.Equal(second.GameId, provider.GetRequiredKeyedService<XocDiaSevenGatesOptions>(second.GameId).GameId);
        }

        using (var provider = Provider(both, [(XocDiaClassicHosting.VirtualEnabledKey, "true"), (second.VirtualEnabledKey, "true"), .. NamesForClassic]))
        {
            // Game 9's names only: the second's table has none of its own, and shows none of game 9's.
            Assert.True(provider.GetRequiredKeyedService<XocDiaSevenGatesVirtualTable>(XocDiaClassicHosting.Version.GameId).Enabled);
            Assert.False(provider.GetRequiredKeyedService<XocDiaSevenGatesVirtualTable>(second.GameId).Enabled);
        }

        static ServiceCollection Compose(IReadOnlyList<XocDiaSevenGatesVersion> more)
        {
            var services = new ServiceCollection();
            services.AddXocDiaClassic(XocDiaClassicHosting.Version);
            foreach (var version in more)
            {
                services.AddXocDiaClassic(version);
            }

            return services;
        }

        static int Count<T>(ServiceCollection services) => services.Count(descriptor => descriptor.ServiceType == typeof(T) && !descriptor.IsKeyedService);

        static ServiceProvider Provider(ServiceCollection versions, (string Key, string? Value)[] settings)
        {
            var services = new ServiceCollection()
                .AddSingleton<IConfiguration>(new ConfigurationBuilder()
                    .AddInMemoryCollection(settings.Select(setting => new KeyValuePair<string, string?>(setting.Key, setting.Value)))
                    .Build())
                .AddSingleton(TimeProvider.System)
                .AddSingleton(BusinessCalendar.FromTimeZoneId(BusinessCalendar.DefaultTimeZoneId))
                .AddLogging();
            foreach (var descriptor in versions)
            {
                services.Add(descriptor);
            }

            return services.BuildServiceProvider();
        }
    }

    [Fact]
    public void A_version_handed_another_games_part_refuses_it()
    {
        XocDiaClassicHosting.Options.Owns(XocDiaClassicHosting.Version.GameId, "round store");
        var refused = Assert.Throws<ArgumentException>(() => XocDiaClassicHosting.Options.Owns(XocDiaTuLinhOptions.GameId, "round store"));
        Assert.Contains("round store of game 14", refused.Message, StringComparison.Ordinal);
    }

    private static (XocDiaSevenGatesVirtualTable Table, XocDiaSevenGatesBotChatter Chatter, XocDiaTuLinhVirtualTable TuLinh) Read(params (string Key, string? Value)[] settings) =>
        Read(new RoomLogs(), settings);

    private static IReadOnlyList<string> ErrorsOf(params (string Key, string? Value)[] settings)
    {
        var logs = new RoomLogs();
        Read(logs, settings);
        return logs.Errors;
    }

    private static (XocDiaSevenGatesVirtualTable Table, XocDiaSevenGatesBotChatter Chatter, XocDiaTuLinhVirtualTable TuLinh) Read(RoomLogs logs, (string Key, string? Value)[] settings)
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
            .AddXocDiaClassic(XocDiaClassicHosting.Version)
            .BuildServiceProvider();
        var game = XocDiaClassicHosting.Version.GameId;
        return (provider.GetRequiredKeyedService<XocDiaSevenGatesVirtualTable>(game), provider.GetRequiredKeyedService<XocDiaSevenGatesBotChatter>(game), provider.GetRequiredService<XocDiaTuLinhVirtualTable>());
    }
}
