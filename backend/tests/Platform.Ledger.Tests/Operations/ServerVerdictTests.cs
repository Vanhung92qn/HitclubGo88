using Platform.Infrastructure.Maintenance;

namespace Platform.Ledger.Tests.Operations;

/// <summary>
/// What the page "Máy chủ" warns of (docs/THIET-KE-VONG-DOI-DU-LIEU.md §15), from the database's clock and the newest sample: no sample or
/// none within five minutes is red; CPU is judged on the last ten minutes' average, once three samples are there, never on one minute;
/// memory, swap, load and zombies on the newest sample; a container restarting is red, docker not answering yellow. Each threshold is met
/// by its edge: at it, calm; past it, the alert.
/// </summary>
public sealed class ServerVerdictTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 27, 10, 0, 0, TimeSpan.Zero);

    // Production on 2026-11-27, a minute old: calm.
    private static HostSample Calm => ProductionSample.Read(Now.AddMinutes(-1));

    private static ServerFacts Facts(HostSample? latest, int? recentCpu = 3648, int recentSamples = 10) => new(Now, latest, recentCpu, recentSamples);

    [Fact]
    public void Production_s_machine_is_calm()
    {
        Assert.Empty(ServerVerdict.Of(Facts(Calm)));
    }

    [Fact]
    public void No_sample_or_none_within_five_minutes_is_urgent()
    {
        var none = Assert.Single(ServerVerdict.Of(Facts(null)));
        Assert.Equal((AlertLevel.Urgent, ServerVerdict.NoSampleKind), (none.Level, none.Kind));
        Assert.Empty(ServerVerdict.Of(Facts(Calm with { TakenAt = Now - ServerVerdict.Stale })));
        var stale = Assert.Single(ServerVerdict.Of(Facts(Calm with { TakenAt = Now - ServerVerdict.Stale - TimeSpan.FromSeconds(1) })));
        Assert.Equal((AlertLevel.Urgent, ServerVerdict.SampleStaleKind, 5.0), (stale.Level, stale.Kind, stale.Amount));
    }

    [Fact]
    public void Cpu_is_judged_on_the_windows_average_once_three_samples_are_there()
    {
        // 85 % of 8 cores is 6,800: at it, calm; past it, yellow; past 95 % (7,600), red.
        Assert.Empty(ServerVerdict.Of(Facts(Calm, recentCpu: 6800)));
        var high = Assert.Single(ServerVerdict.Of(Facts(Calm, recentCpu: 6801)));
        Assert.Equal((AlertLevel.Warning, ServerVerdict.CpuHighKind), (high.Level, high.Kind));
        Assert.Equal(AlertLevel.Warning, Assert.Single(ServerVerdict.Of(Facts(Calm, recentCpu: 7600))).Level);
        Assert.Equal(AlertLevel.Urgent, Assert.Single(ServerVerdict.Of(Facts(Calm, recentCpu: 7601))).Level);
        // One minute at full tilt is not the window: the newest sample's own CPU is not judged.
        Assert.Empty(ServerVerdict.Of(Facts(Calm with { CpuMilli = 8000 }, recentCpu: 3000)));
        Assert.Empty(ServerVerdict.Of(Facts(Calm, recentCpu: 8000, recentSamples: 2)));
        Assert.Empty(ServerVerdict.Of(Facts(Calm, recentCpu: null, recentSamples: 0)));
    }

    [Fact]
    public void Memory_swap_load_and_zombies_are_judged_on_the_newest_sample()
    {
        var memory = Calm.MemoryBytes;
        Assert.Empty(ServerVerdict.Of(Facts(Calm with { MemoryAvailableBytes = memory / 10 })));
        Assert.Equal((AlertLevel.Warning, ServerVerdict.MemoryLowKind),
            Single(Calm with { MemoryAvailableBytes = memory / 10 - 1 }));
        Assert.Equal((AlertLevel.Urgent, ServerVerdict.MemoryLowKind),
            Single(Calm with { MemoryAvailableBytes = memory / 20 - 1 }));

        Assert.Empty(ServerVerdict.Of(Facts(Calm with { SwapFreeBytes = Calm.SwapBytes / 2 })));
        Assert.Equal((AlertLevel.Warning, ServerVerdict.SwapHighKind), Single(Calm with { SwapFreeBytes = Calm.SwapBytes / 2 - 1 }));
        Assert.Empty(ServerVerdict.Of(Facts(Calm with { SwapBytes = 0, SwapFreeBytes = 0 })));

        // Twice the cores: 16.00 on eight is calm, 16.01 is not (22/11 ran at 21).
        Assert.Empty(ServerVerdict.Of(Facts(Calm with { Load15Hundredths = 1600 })));
        Assert.Equal((AlertLevel.Warning, ServerVerdict.LoadHighKind), Single(Calm with { Load15Hundredths = 1601 }));

        Assert.Empty(ServerVerdict.Of(Facts(Calm with { Zombies = 99 })));
        Assert.Equal((AlertLevel.Warning, ServerVerdict.ZombiesKind), Single(Calm with { Zombies = 100 }));
    }

    [Fact]
    public void A_container_restarting_is_urgent_by_its_name_and_docker_not_answering_a_warning()
    {
        var restarting = Calm with { Containers = [.. Calm.Containers!.Select(c => c.Name == "platform-worker-1" ? c with { State = "restarting" } : c)] };
        var alert = Assert.Single(ServerVerdict.Of(Facts(restarting)));
        Assert.Equal((AlertLevel.Urgent, ServerVerdict.ContainerRestartingKind, "platform-worker-1"), (alert.Level, alert.Kind, alert.Subject));
        // Stopped ones (an idle colour, a keeper left off) are not alerts.
        Assert.Contains(Calm.Containers!, c => c.State is "exited" or "created");
        Assert.Equal((AlertLevel.Warning, ServerVerdict.ContainersUnmeasuredKind), Single(Calm with { Containers = null }));
    }

    [Fact]
    public void A_group_not_measured_is_a_warning_by_its_subject()
    {
        Assert.Equal((AlertLevel.Warning, ServerVerdict.UnmeasuredKind, ServerVerdict.NetworkSubject), SingleOf(Calm with { Network = null }));
        Assert.Equal((AlertLevel.Warning, ServerVerdict.UnmeasuredKind, ServerVerdict.DiskIoSubject), SingleOf(Calm with { DiskIo = null }));
        // A running container whose cgroup could not be read; the stopped ones, with nothing to read, are not alerts.
        var unread = Calm with { Containers = [.. Calm.Containers!.Select(c => c.Name == "platform-api-1" ? c with { CpuMilli = null, MemoryBytes = null } : c)] };
        Assert.Equal((AlertLevel.Warning, ServerVerdict.UnmeasuredKind, ServerVerdict.CgroupSubject), SingleOf(unread));
        // A container new since the previous run: no CPU yet, its memory read now — measured.
        var fresh = Calm with { Containers = [.. Calm.Containers!.Select(c => c.Name == "platform-api-1" ? c with { CpuMilli = null } : c)] };
        Assert.Empty(ServerVerdict.Of(Facts(fresh)));
    }

    [Fact]
    public void Samples_ahead_of_the_clock_are_said_and_a_page_without_any_other_is_red()
    {
        var ahead = Assert.Single(ServerVerdict.Of(Facts(Calm) with { AheadMinutes = 3.04 }));
        Assert.Equal((AlertLevel.Warning, ServerVerdict.ClockAheadKind, 3.0), (ahead.Level, ahead.Kind, ahead.Amount));
        Assert.Equal([ServerVerdict.NoSampleKind, ServerVerdict.ClockAheadKind], ServerVerdict.Of(Facts(null) with { AheadMinutes = 3 }).Select(a => a.Kind));
    }

    [Fact]
    public void The_most_urgent_comes_first()
    {
        var alerts = ServerVerdict.Of(Facts(Calm with { Zombies = 500, MemoryAvailableBytes = 1 }, recentCpu: 7900));
        Assert.Equal([AlertLevel.Urgent, AlertLevel.Urgent, AlertLevel.Warning], alerts.Select(a => a.Level));
        Assert.Equal([ServerVerdict.CpuHighKind, ServerVerdict.MemoryLowKind, ServerVerdict.ZombiesKind], alerts.Select(a => a.Kind));
    }

    [Fact]
    public void The_thresholds_the_page_draws_are_the_ones_judged()
    {
        Assert.Equal(new ServerThresholds(5, 85, 95, 10, 10, 5, 50, 2, 100), ServerVerdict.Thresholds);
    }

    private static (AlertLevel, string) Single(HostSample latest)
    {
        var alert = Assert.Single(ServerVerdict.Of(Facts(latest)));
        return (alert.Level, alert.Kind);
    }

    private static (AlertLevel, string, string?) SingleOf(HostSample latest)
    {
        var alert = Assert.Single(ServerVerdict.Of(Facts(latest)));
        return (alert.Level, alert.Kind, alert.Subject);
    }
}
