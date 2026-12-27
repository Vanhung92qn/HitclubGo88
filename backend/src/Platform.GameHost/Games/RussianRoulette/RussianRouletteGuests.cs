using Games.RussianRoulette;
using Npgsql;
using Platform.Core.Time;
using Platform.GameHost.Games.Bots;
using Platform.GameHost.Games.Live;
using Platform.Infrastructure.Bots;
using Platform.Infrastructure.Games.Crowd;
using Platform.Infrastructure.Games.RussianRoulette;

namespace Platform.GameHost.Games.RussianRoulette;

/// <summary>A guest of Russian Roulette's virtual table: a crowd name shown betting (no wallet, no bet, no row).</summary>
internal sealed record RussianRouletteGuest(long PlayerId, string DisplayName);

/// <summary>
/// Russian Roulette's virtual table switch (<c>RussianRoulette:Bots:Enabled</c>, the compose master of docs/THIET-KE-QUAN-LY-BOT.md §16.2): its
/// guests shown betting and chatting — display only (docs/cong/go88/HOP-DONG-CO-QUAY-NGA.md §8.5). Off unless set. Everything else — how many
/// guests, how often they bet, their chat and its pace — is the game's row of the bot settings (611, V931), read where it is used; without them
/// (a test's configuration) the options below. Bát Môn's, copied.
/// </summary>
internal sealed class RussianRouletteBotOptions
{
    public const string Section = "RussianRoulette:Bots";

    public const string EnabledKey = Section + ":Enabled";

    /// <summary>The guests' chat without bot settings (a test's configuration): off unless set. With them, their <c>chat_on</c>.</summary>
    public const string ChatEnabledKey = Section + ":ChatEnabled";

    /// <summary>The guests' chat lines a minute without bot settings; with them, their <c>chat_per_hour</c> ÷ 60.</summary>
    public const int DefaultChatPerMinute = 10;

    /// <summary>Whether the virtual table shows its guests.</summary>
    public bool Enabled { get; init; }

    /// <summary>Whether its guests chat, without bot settings: only with the table on — they are its guests.</summary>
    public bool ChatEnabled { get; init; }

    public static RussianRouletteBotOptions From(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        var enabled = configuration.GetValue<bool>(EnabledKey);
        return new RussianRouletteBotOptions { Enabled = enabled, ChatEnabled = enabled && configuration.GetValue<bool>(ChatEnabledKey) };
    }
}

/// <summary>
/// The crowd's names that stand at Russian Roulette's table — the bot layer's "Guests" of game 611 (CrowdNames over the bot settings' uses), as
/// many as its fullness of the hour calls for, each in one place at a time. Names only: no money, no row. Any thread. As Bát Môn's, of which it
/// is a copy (CLAUDE.md §2).
/// </summary>
internal sealed class RussianRouletteCrowd(
    RussianRouletteBotOptions options, CrowdTimeline uses, BusinessCalendar calendar, IBotKnobs? knobs = null)
{
    /// <summary>How often the crowd's names are read again.</summary>
    public static readonly TimeSpan RosterEvery = TimeSpan.FromMinutes(5);

    private Known _known = Known.None;
    private volatile bool _read;

    public bool Enabled => options.Enabled;

    /// <summary>On, with the bot layer's uses read, and none for 611: the table shows nobody — the roster says so, once it knows.</summary>
    public bool Nameless => Enabled && uses.IsKnown && uses.Of(RussianRouletteGame.GameId) is null;

    /// <summary>
    /// Whether this host can say who stands at the table: it has read the bot layer's settings (<see cref="CrowdTimeline.IsKnown"/>) and found
    /// the crowd's names. Before that a round it draws would show nobody while another host shows its guests: it is drawn again once it can — a
    /// read that found no name says nothing yet (a portal whose crowd is made after its host started).
    /// </summary>
    public bool Knows => uses.IsKnown && !ReferenceEquals(Volatile.Read(ref _known), Known.None);

    /// <summary>
    /// Whether this host has read both the settings and the crowd, a name found or none: with none (a portal without a crowd) its table shows
    /// nobody, and that is what it showed. False only as the host starts.
    /// </summary>
    public bool HasRead => uses.IsKnown && _read;

    /// <summary>The game's bot settings now; null without them (a test's configuration).</summary>
    public BotGameSettings? Knobs => knobs?.Now(RussianRouletteGame.GameId);

    /// <summary>The crowd's names as read now; none read says nothing (<see cref="Knows"/>), and the last names read stand.</summary>
    public void Know(IReadOnlyList<RussianRouletteCrowdName> names)
    {
        ArgumentNullException.ThrowIfNull(names);
        if (names.Count > 0)
        {
            Volatile.Write(
                ref _known,
                new Known([.. names.Select(name => name.Identity)], names.ToDictionary(name => name.PlayerId, name => name.DisplayName)));
        }

        _read = true;
    }

    /// <summary>
    /// The guests at the table at <paramref name="at"/>: none while off, or while the game's bot settings hide its bots
    /// (<see cref="LiveBotKnobs.Shown"/>).
    /// </summary>
    public IReadOnlyList<RussianRouletteGuest> GuestsAt(DateTimeOffset at)
    {
        if (!Enabled || !LiveBotKnobs.Shown(Knobs))
        {
            return [];
        }

        var known = Volatile.Read(ref _known);
        return [.. CrowdNames.InUse(known.Identities, RussianRouletteGame.GameId, CrowdUseKind.Guests, at, uses, calendar)
            .Select(identity => new RussianRouletteGuest(identity.Id, known.Names[identity.Id]))];
    }

    private sealed record Known(IReadOnlyList<CrowdIdentity> Identities, IReadOnlyDictionary<long, string> Names)
    {
        public static Known None { get; } = new([], new Dictionary<long, string>());
    }
}

/// <summary>
/// Reads the crowd's names for Russian Roulette's table every <see cref="RussianRouletteCrowd.RosterEvery"/>, while its virtual table is on.
/// </summary>
internal sealed partial class RussianRouletteCrowdRoster(
    RussianRouletteCrowd crowd, NpgsqlDataSource dataSource, TimeProvider time, ILogger<RussianRouletteCrowdRoster> logger)
    : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!crowd.Enabled)
        {
            return;
        }

        var store = new RussianRouletteCrowdStore(dataSource);
        var told = false;
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                crowd.Know(await store.ReadCrowdNamesAsync(stoppingToken).ConfigureAwait(false));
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
                await Task.Delay(RussianRouletteCrowd.RosterEvery, time, stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
        }
    }

    [LoggerMessage(
        Level = LogLevel.Error,
        Message = "Russian Roulette's virtual table is on but the bot settings name no guests for game 611: it shows nobody")]
    private static partial void Nameless(ILogger logger);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Russian Roulette: the crowd's names could not be read; the last ones stand")]
    private static partial void ReadFailed(ILogger logger, Exception exception);
}
