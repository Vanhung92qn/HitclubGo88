namespace Platform.Infrastructure.Maintenance;

/// <summary>One alert a page warns of this round, in the pages' words (<see cref="OpsAlertWords"/>): where from ("maintenance" or "server"),
/// what and of what, how loud.</summary>
public sealed record OpsSeenAlert(string Source, string Kind, string? Subject, AlertLevel Level, string Words)
{
    public string Key => OpsAlertPolicy.KeyOf(Source, Kind, Subject);
}

/// <summary>
/// An alert as report.ops_alert keeps it between rounds: what it last said and how loud, when first and last seen, how many rounds in a
/// row seen and missed since, and at what level and when it was last told (null: not told yet).
/// </summary>
public sealed record OpsAlertState(
    string Key,
    string Source,
    string Kind,
    string? Subject,
    AlertLevel Level,
    string Words,
    DateTimeOffset FirstSeenAt,
    DateTimeOffset LastSeenAt,
    int SeenStreak,
    int AbsentStreak,
    AlertLevel? AnnouncedLevel,
    DateTimeOffset? AnnouncedAt);

/// <summary>What a message says of an alert: it is new, it got louder, it is still there, it is over.</summary>
public enum OpsAlertTell
{
    Open,
    Escalate,
    Remind,
    Resolve,
}

/// <summary>One line of a round's message: what is told of which alert (its state as the round leaves it).</summary>
public sealed record OpsAlertItem(OpsAlertTell Tell, OpsAlertState Alert);

/// <summary>
/// What a round decided: the lines of its message (<see cref="Items"/>, empty when there is nothing to tell), whether the message rings
/// (<see cref="Loud"/>), and the alerts' state in both cases — <see cref="IfTold"/> once the message was delivered, <see cref="IfNotTold"/>
/// when it was not (Telegram failed, the hour's cap, no message at all): a line not delivered is planned again next round.
/// </summary>
public sealed record OpsAlertRound(
    IReadOnlyList<OpsAlertItem> Items,
    bool Loud,
    IReadOnlyList<OpsAlertState> IfTold,
    IReadOnlyList<OpsAlertState> IfNotTold);

/// <summary>
/// How the worker tells the owner what the pages warn of (docs/THIET-KE-VONG-DOI-DU-LIEU.md §17), a round a minute — pure: the round's
/// alerts and the state the previous rounds left in, the state this one leaves and what its one message says.
/// <list type="bullet">
/// <item>A new urgent alert is told at once; a new warning once it was seen <see cref="WarningSightings"/> rounds in a row (one minute of a
///   threshold crossed and crossed back says nothing).</item>
/// <item>Told once, an alert is told again only when it gets louder (warning → urgent), or as a reminder every
///   <see cref="UrgentRemindEvery"/> while urgent and every <see cref="WarningRemindEvery"/> while a warning. Getting quieter is not told:
///   the level it was told at stays, so an alert that comes and goes across a threshold does not ring each time.</item>
/// <item>Missed <see cref="ResolveAfter"/> rounds in a row, an alert is over: "đã hết" when it had been told, nothing when it had not.</item>
/// <item>Everything one round tells goes in ONE message. In the quiet hours a message rings only for an urgent alert opened, louder or
///   reminded; out of them every message rings.</item>
/// <item>Nobody to tell (the bot off, no chat, no key): nothing is planned; new alerts wait untold, and those that end go quietly, told
///   before or not. Once the bot can tell again, every alert still open is told.</item>
/// </list>
/// </summary>
public static class OpsAlertPolicy
{
    /// <summary>A new warning is told once seen this many rounds in a row.</summary>
    public const int WarningSightings = 2;

    /// <summary>An alert missed this many rounds in a row is over.</summary>
    public const int ResolveAfter = 3;

    /// <summary>At most this many messages of alerts a rolling hour; the rest wait for room (they are planned again each round).</summary>
    public const int MostMessagesPerHour = 20;

    public static readonly TimeSpan UrgentRemindEvery = TimeSpan.FromHours(2);
    public static readonly TimeSpan WarningRemindEvery = TimeSpan.FromHours(12);

    public const string MaintenanceSource = "maintenance";
    public const string ServerSource = "server";

    // The kinds whose subject names the thing warned of — a retention table, a container, a group not measured: two of them are two
    // alerts. Any other kind's subject is a failure's words, which change from night to night: one alert of that kind.
    private static readonly HashSet<string> NamedBySubject = new(StringComparer.Ordinal)
    {
        MaintenanceVerdict.UnmeasuredKind,
        MaintenanceVerdict.RetentionFailedKind,
        MaintenanceVerdict.RetentionStaleKind,
        ServerVerdict.ContainerRestartingKind,
    };

    /// <summary>An alert's key: <c>source/kind</c>, and <c>/subject</c> for the kinds a subject names.</summary>
    public static string KeyOf(string source, string kind, string? subject)
    {
        ArgumentException.ThrowIfNullOrEmpty(source);
        ArgumentException.ThrowIfNullOrEmpty(kind);
        return NamedBySubject.Contains(kind) && !string.IsNullOrEmpty(subject) ? $"{source}/{kind}/{subject}" : $"{source}/{kind}";
    }

    /// <summary>Whether <paramref name="localHour"/> (Vietnam's) is in the quiet hours <paramref name="from"/>–<paramref name="until"/>, which may
    /// run over midnight (23 → 7); equal hours: none.</summary>
    public static bool InQuietHours(int localHour, int from, int until) =>
        from != until && (from < until ? localHour >= from && localHour < until : localHour >= from || localHour < until);

    public static TimeSpan RemindEvery(AlertLevel level) => level == AlertLevel.Urgent ? UrgentRemindEvery : WarningRemindEvery;

    /// <summary>
    /// The round at <paramref name="now"/> (the database's clock): <paramref name="seen"/>, what the pages warn of now — the first of a key
    /// taken when two share one —; <paramref name="states"/>, what the previous rounds left; <paramref name="canTell"/>, whether there is
    /// anyone to tell; <paramref name="quiet"/>, whether it is the quiet hours.
    /// </summary>
    public static OpsAlertRound Plan(DateTimeOffset now, IReadOnlyList<OpsSeenAlert> seen, IReadOnlyList<OpsAlertState> states, bool canTell, bool quiet)
    {
        ArgumentNullException.ThrowIfNull(seen);
        ArgumentNullException.ThrowIfNull(states);
        var before = states.ToDictionary(s => s.Key, StringComparer.Ordinal);
        var items = new List<OpsAlertItem>();
        var ifTold = new List<OpsAlertState>();
        var ifNotTold = new List<OpsAlertState>();
        var keys = new HashSet<string>(StringComparer.Ordinal);

        foreach (var alert in seen)
        {
            if (!keys.Add(alert.Key))
            {
                continue;
            }

            var state = before.TryGetValue(alert.Key, out var previous)
                ? previous with
                {
                    Source = alert.Source,
                    Kind = alert.Kind,
                    Subject = alert.Subject,
                    Level = alert.Level,
                    Words = alert.Words,
                    LastSeenAt = now,
                    SeenStreak = previous.AbsentStreak > 0 ? 1 : previous.SeenStreak + 1,
                    AbsentStreak = 0,
                }
                : new OpsAlertState(alert.Key, alert.Source, alert.Kind, alert.Subject, alert.Level, alert.Words, now, now, 1, 0, null, null);

            OpsAlertTell? tell = state.AnnouncedLevel switch
            {
                null when state.Level == AlertLevel.Urgent || state.SeenStreak >= WarningSightings => OpsAlertTell.Open,
                null => null,
                { } told when state.Level > told => OpsAlertTell.Escalate,
                _ when now - state.AnnouncedAt!.Value >= RemindEvery(state.Level) => OpsAlertTell.Remind,
                _ => null,
            };

            ifNotTold.Add(state);
            if (tell is { } told2 && canTell)
            {
                var after = state with
                {
                    AnnouncedLevel = state.AnnouncedLevel is { } was && was > state.Level ? was : state.Level,
                    AnnouncedAt = now,
                };
                items.Add(new OpsAlertItem(told2, after));
                ifTold.Add(after);
            }
            else
            {
                ifTold.Add(state);
            }
        }

        foreach (var previous in states)
        {
            if (keys.Contains(previous.Key))
            {
                continue;
            }

            var state = previous with { AbsentStreak = previous.AbsentStreak + 1 };
            if (state.AbsentStreak < ResolveAfter)
            {
                ifNotTold.Add(state);
                ifTold.Add(state);
            }
            else if (state.AnnouncedLevel is not null && canTell)
            {
                // Over, and it had been told: "đã hết" — and the row stays until that is delivered.
                items.Add(new OpsAlertItem(OpsAlertTell.Resolve, state));
                ifNotTold.Add(state);
            }

            // Over and never told, or nobody to tell: it goes quietly (in neither list).
        }

        var loud = items.Count > 0
            && (!quiet || items.Any(i => i.Tell != OpsAlertTell.Resolve && i.Alert.Level == AlertLevel.Urgent));
        return new OpsAlertRound(
            [.. items.OrderBy(i => i.Tell == OpsAlertTell.Resolve).ThenByDescending(i => i.Alert.Level).ThenBy(i => i.Tell)],
            loud,
            ifTold,
            ifNotTold);
    }
}
