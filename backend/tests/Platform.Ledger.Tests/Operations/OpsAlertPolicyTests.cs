using Platform.Infrastructure.Maintenance;

namespace Platform.Ledger.Tests.Operations;

/// <summary>
/// How the worker tells the owner what the pages warn of (docs/THIET-KE-VONG-DOI-DU-LIEU.md §17; <see cref="OpsAlertPolicy.Plan"/>): an
/// urgent alert at once and a warning on its second round; told once, again only louder or as a reminder; over after three rounds missed,
/// said only when it had been told; nobody to tell — nothing planned, and everything still open told once there is; the quiet hours ring
/// only for an urgent line.
/// </summary>
public sealed class OpsAlertPolicyTests
{
    private static readonly DateTimeOffset Start = new(2026, 12, 11, 3, 0, 0, TimeSpan.Zero);

    private static readonly OpsSeenAlert Disk = new(OpsAlertPolicy.MaintenanceSource, MaintenanceVerdict.DiskKind, null, AlertLevel.Warning, "Ổ đĩa 80 %");
    private static readonly OpsSeenAlert DiskUrgent = Disk with { Level = AlertLevel.Urgent, Words = "Ổ đĩa 90 %" };
    private static readonly OpsSeenAlert Failed = new(OpsAlertPolicy.MaintenanceSource, MaintenanceVerdict.CompactionFailedKind, "PostgresException 23503", AlertLevel.Urgent, "Nén hỏng");

    [Fact]
    public void An_urgent_alert_is_told_at_once_and_a_warning_on_its_second_round()
    {
        var first = OpsAlertPolicy.Plan(Start, [Disk, Failed], [], canTell: true, quiet: false);
        var told = Assert.Single(first.Items);
        Assert.Equal((OpsAlertTell.Open, Failed.Key), (told.Tell, told.Alert.Key));
        Assert.True(first.Loud);
        Assert.Equal(2, first.IfTold.Count);
        Assert.Null(first.IfTold.Single(s => s.Key == Disk.Key).AnnouncedLevel);

        var second = OpsAlertPolicy.Plan(Start.AddMinutes(1), [Disk, Failed], first.IfTold, canTell: true, quiet: false);
        var warning = Assert.Single(second.Items);
        Assert.Equal((OpsAlertTell.Open, Disk.Key, 2), (warning.Tell, warning.Alert.Key, warning.Alert.SeenStreak));
        Assert.Equal(Start, warning.Alert.FirstSeenAt);

        // A warning seen once, missed once, seen again starts over: one minute across a threshold and back says nothing.
        var flicker = OpsAlertPolicy.Plan(Start.AddMinutes(1), [], first.IfTold.Where(s => s.Key == Disk.Key).ToList(), true, false);
        var again = OpsAlertPolicy.Plan(Start.AddMinutes(2), [Disk], flicker.IfTold, true, false);
        Assert.Empty(again.Items);
        Assert.Equal(1, again.IfTold.Single().SeenStreak);
    }

    [Fact]
    public void Told_once_an_alert_is_told_again_only_louder_or_as_a_reminder()
    {
        var states = OpsAlertPolicy.Plan(Start, [Failed], [], true, false).IfTold;
        Assert.Empty(OpsAlertPolicy.Plan(Start.AddMinutes(1), [Failed], states, true, false).Items);
        Assert.Empty(OpsAlertPolicy.Plan(Start + OpsAlertPolicy.UrgentRemindEvery - TimeSpan.FromSeconds(1), [Failed], states, true, false).Items);
        var remind = Assert.Single(OpsAlertPolicy.Plan(Start + OpsAlertPolicy.UrgentRemindEvery, [Failed], states, true, false).Items);
        Assert.Equal(OpsAlertTell.Remind, remind.Tell);

        // A warning told, then urgent: told at once as louder; then a warning again: not told (it stays told as urgent).
        var warned = OpsAlertPolicy.Plan(Start.AddMinutes(1), [Disk], OpsAlertPolicy.Plan(Start, [Disk], [], true, false).IfTold, true, false).IfTold;
        var louder = OpsAlertPolicy.Plan(Start.AddMinutes(2), [DiskUrgent], warned, true, false);
        Assert.Equal(OpsAlertTell.Escalate, Assert.Single(louder.Items).Tell);
        var quieter = OpsAlertPolicy.Plan(Start.AddMinutes(3), [Disk], louder.IfTold, true, false);
        Assert.Empty(quieter.Items);
        Assert.Equal(AlertLevel.Urgent, quieter.IfTold.Single().AnnouncedLevel);

        // A warning is reminded after twelve hours (counted from its last telling, at the level it is now).
        var later = Start.AddMinutes(2) + OpsAlertPolicy.WarningRemindEvery;
        Assert.Empty(OpsAlertPolicy.Plan(later - TimeSpan.FromMinutes(1), [Disk], quieter.IfTold, true, false).Items);
        Assert.Equal(OpsAlertTell.Remind, Assert.Single(OpsAlertPolicy.Plan(later, [Disk], quieter.IfTold, true, false).Items).Tell);
    }

    [Fact]
    public void Missed_three_rounds_an_alert_is_over_said_only_when_it_had_been_told_and_kept_until_that_is_delivered()
    {
        var told = OpsAlertPolicy.Plan(Start, [Failed, Disk], [], true, false).IfTold; // the failure told, the warning not yet
        var one = OpsAlertPolicy.Plan(Start.AddMinutes(1), [], told, true, false);
        var two = OpsAlertPolicy.Plan(Start.AddMinutes(2), [], one.IfTold, true, false);
        Assert.Empty(one.Items);
        Assert.Empty(two.Items);
        Assert.Equal([2, 2], two.IfTold.Select(s => s.AbsentStreak));

        var three = OpsAlertPolicy.Plan(Start.AddMinutes(3), [], two.IfTold, true, false);
        var over = Assert.Single(three.Items);
        Assert.Equal((OpsAlertTell.Resolve, Failed.Key), (over.Tell, over.Alert.Key));
        Assert.Empty(three.IfTold); // delivered: both gone
        Assert.Equal([Failed.Key], three.IfNotTold.Select(s => s.Key)); // not delivered: the "over" is planned again
        Assert.Equal(OpsAlertTell.Resolve, Assert.Single(OpsAlertPolicy.Plan(Start.AddMinutes(4), [], three.IfNotTold, true, false).Items).Tell);

        // Seen again before the third round missed: the same alert, still told — nothing new is said.
        var back = OpsAlertPolicy.Plan(Start.AddMinutes(3), [Failed], two.IfTold, true, false);
        Assert.Empty(back.Items);
        Assert.Equal((0, Start), (back.IfTold.Single(s => s.Key == Failed.Key).AbsentStreak, back.IfTold.Single(s => s.Key == Failed.Key).FirstSeenAt));
    }

    [Fact]
    public void With_nobody_to_tell_nothing_is_planned_and_every_alert_still_open_is_told_once_there_is()
    {
        var waiting = OpsAlertPolicy.Plan(Start, [Failed, Disk], [], canTell: false, quiet: false);
        Assert.Empty(waiting.Items);
        Assert.False(waiting.Loud);
        var later = OpsAlertPolicy.Plan(Start.AddMinutes(1), [Failed, Disk], waiting.IfTold, false, false);
        Assert.All(later.IfTold, s => Assert.Null(s.AnnouncedLevel));

        var told = OpsAlertPolicy.Plan(Start.AddMinutes(2), [Failed, Disk], later.IfTold, canTell: true, quiet: false);
        Assert.Equal([Failed.Key, Disk.Key], told.Items.Select(i => i.Alert.Key)); // urgent first
        Assert.All(told.Items, i => Assert.Equal(OpsAlertTell.Open, i.Tell));

        // An alert told, then nobody to tell when it ends: it goes quietly.
        var gone = OpsAlertPolicy.Plan(Start.AddMinutes(5), [], told.IfTold.Select(s => s with { AbsentStreak = 2 }).ToList(), canTell: false, quiet: false);
        Assert.Empty(gone.Items);
        Assert.Empty(gone.IfTold);
        Assert.Empty(gone.IfNotTold);
    }

    [Fact]
    public void In_the_quiet_hours_a_message_rings_only_for_an_urgent_line_that_is_not_an_end()
    {
        var warned = OpsAlertPolicy.Plan(Start, [Disk], [], true, quiet: true);
        var warning = OpsAlertPolicy.Plan(Start.AddMinutes(1), [Disk], warned.IfTold, true, quiet: true);
        Assert.Single(warning.Items);
        Assert.False(warning.Loud);
        Assert.True(OpsAlertPolicy.Plan(Start.AddMinutes(1), [Disk], warned.IfTold, true, quiet: false).Loud);
        Assert.True(OpsAlertPolicy.Plan(Start, [Failed], [], true, quiet: true).Loud);

        var told = OpsAlertPolicy.Plan(Start, [Failed], [], true, false).IfTold.Select(s => s with { AbsentStreak = 2 }).ToList();
        var end = OpsAlertPolicy.Plan(Start.AddMinutes(3), [], told, true, quiet: true);
        Assert.Equal(OpsAlertTell.Resolve, Assert.Single(end.Items).Tell);
        Assert.False(end.Loud);

        Assert.True(OpsAlertPolicy.InQuietHours(23, 23, 7));
        Assert.True(OpsAlertPolicy.InQuietHours(0, 23, 7));
        Assert.True(OpsAlertPolicy.InQuietHours(6, 23, 7));
        Assert.False(OpsAlertPolicy.InQuietHours(7, 23, 7));
        Assert.False(OpsAlertPolicy.InQuietHours(22, 23, 7));
        Assert.True(OpsAlertPolicy.InQuietHours(13, 12, 14));
        Assert.False(OpsAlertPolicy.InQuietHours(14, 12, 14));
        Assert.False(OpsAlertPolicy.InQuietHours(5, 7, 7));
    }

    [Fact]
    public void An_alert_is_one_per_key_a_subject_names_one_only_where_it_names_the_thing()
    {
        // A failure's words change from night to night: one alert of that kind, whatever they say.
        Assert.Equal("maintenance/compaction_failed", OpsAlertPolicy.KeyOf(OpsAlertPolicy.MaintenanceSource, MaintenanceVerdict.CompactionFailedKind, "PostgresException 23503"));
        Assert.Equal("maintenance/retention_stale/chat_message", OpsAlertPolicy.KeyOf(OpsAlertPolicy.MaintenanceSource, MaintenanceVerdict.RetentionStaleKind, "chat_message"));
        Assert.Equal("server/container_restarting/platform-api-1", OpsAlertPolicy.KeyOf(OpsAlertPolicy.ServerSource, ServerVerdict.ContainerRestartingKind, "platform-api-1"));
        Assert.Equal("server/unmeasured/network", OpsAlertPolicy.KeyOf(OpsAlertPolicy.ServerSource, ServerVerdict.UnmeasuredKind, ServerVerdict.NetworkSubject));

        var twice = OpsAlertPolicy.Plan(Start, [Failed, Failed with { Subject = "TimeoutException", Words = "khác" }], [], true, false);
        Assert.Equal("Nén hỏng", Assert.Single(twice.Items).Alert.Words);
        Assert.Single(twice.IfTold);
    }
}
