using Games.Aviator.Classic;
using Platform.Core.Time;
using Platform.GameHost.Games.Bots;
using Platform.GameHost.Games.Live;
using Platform.Infrastructure.Bots;
using Platform.Infrastructure.Games.Aviator;
using Platform.Infrastructure.Games.Crowd;

namespace Platform.GameHost.Games.Aviator.Classic;

/// <summary>A guest of Classic's virtual table: a crowd name shown betting (no wallet, no bet, no row).</summary>
internal sealed record AviatorClassicGuest(long PlayerId, string DisplayName);

/// <summary>
/// Classic's virtual table switch (<c>Aviator:Classic:Bots:Enabled</c>, the compose master of docs/THIET-KE-QUAN-LY-BOT.md §16.2): its
/// guests shown betting — display only (docs/cong/go88/HOP-DONG-AVIATOR.md §5.8). Off unless set. How many guests and how often they bet is
/// the game's row of the bot settings (2506, V990), read where it is used.
/// </summary>
internal sealed class AviatorClassicBotOptions
{
    public const string EnabledKey = "Aviator:Classic:Bots:Enabled";

    /// <summary>Whether the virtual table shows its guests.</summary>
    public bool Enabled { get; init; }

    public static AviatorClassicBotOptions From(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        return new AviatorClassicBotOptions { Enabled = configuration.GetValue<bool>(EnabledKey) };
    }
}

/// <summary>
/// The crowd's names at Classic's table, each in one place at a time (CrowdNames over the bot settings' uses): game 2506's "Seats" are its
/// regulars, as many at any hour — the table has no seat —, its "Guests" as many more as the hour fills it. Names only: no money, no row.
/// Any thread.
/// </summary>
internal sealed class AviatorClassicCrowd(AviatorClassicBotOptions options, CrowdTimeline uses, BusinessCalendar calendar, IBotKnobs? knobs = null)
{
    /// <summary>How often the crowd's names are read again.</summary>
    public static readonly TimeSpan RosterEvery = TimeSpan.FromMinutes(5);

    private Known? _known;

    public bool Enabled => options.Enabled;

    /// <summary>On, with the bot layer's uses read, and none for 2506: the table shows nobody — the roster says so, once it knows.</summary>
    public bool Nameless => Enabled && uses.IsKnown && uses.Of(ClassicRules.GameId) is null;

    /// <summary>
    /// Whether this host can say who is at the table: it has read the bot layer's settings (<see cref="CrowdTimeline.IsKnown"/>) and the
    /// crowd's names, none included — a portal without a crowd has a table without guests, and its jackpot still grows by its players' bets.
    /// </summary>
    public bool Knows => uses.IsKnown && Volatile.Read(ref _known) is not null;

    /// <summary>The game's bot settings now; null without them (a test's configuration).</summary>
    public BotGameSettings? Knobs => knobs?.Now(ClassicRules.GameId);

    /// <summary>The crowd's names as read now.</summary>
    public void Know(IReadOnlyList<AviatorCrowdName> names)
    {
        ArgumentNullException.ThrowIfNull(names);
        Volatile.Write(ref _known, new Known([.. names.Select(name => name.Identity)], names.ToDictionary(name => name.PlayerId, name => name.DisplayName)));
    }

    /// <summary>
    /// Who is at the table at <paramref name="at"/>: nobody while off, while the game's bot settings hide its bots
    /// (<see cref="LiveBotKnobs.Shown"/>), or before the names are read.
    /// </summary>
    public IReadOnlyList<AviatorClassicGuest> GuestsAt(DateTimeOffset at)
    {
        if (!Enabled || !LiveBotKnobs.Shown(Knobs) || Volatile.Read(ref _known) is not { } known)
        {
            return [];
        }

        return
        [
            .. new[] { CrowdUseKind.Seats, CrowdUseKind.Guests }
                .SelectMany(kind => CrowdNames.InUse(known.Identities, ClassicRules.GameId, kind, at, uses, calendar))
                .Select(identity => new AviatorClassicGuest(identity.Id, known.Names[identity.Id])),
        ];
    }

    private sealed record Known(IReadOnlyList<CrowdIdentity> Identities, IReadOnlyDictionary<long, string> Names);
}

/// <summary>Reads the crowd's names for Classic's table every <see cref="AviatorClassicCrowd.RosterEvery"/>, while its virtual table is on.</summary>
internal sealed partial class AviatorClassicCrowdRoster(
    AviatorClassicCrowd crowd,
    [FromKeyedServices(ClassicRules.GameId)] AviatorHistoryStore history,
    TimeProvider time,
    ILogger<AviatorClassicCrowdRoster> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!crowd.Enabled)
        {
            return;
        }

        var told = false;
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                crowd.Know(await history.ReadCrowdNamesAsync(stoppingToken).ConfigureAwait(false));
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !stoppingToken.IsCancellationRequested)
            {
                ReadFailed(logger, ex);
            }

            // Asked after a read, never at startup: the bot settings are read beside this, and a host that has not read them yet knows no
            // game's names — an error then would be a false one at every deploy (docs/THIET-KE-QUAN-LY-BOT.md §16.2).
            if (!told && crowd.Nameless)
            {
                told = true;
                Nameless(logger);
            }

            try
            {
                await Task.Delay(AviatorClassicCrowd.RosterEvery, time, stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Aviator Classic's virtual table is on but the bot settings name no guests for game 2506: it shows nobody")]
    private static partial void Nameless(ILogger logger);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Aviator Classic: the crowd's names could not be read; the last ones stand")]
    private static partial void ReadFailed(ILogger logger, Exception exception);
}
