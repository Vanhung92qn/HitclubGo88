using Games.DaoVang;
using Npgsql;
using Platform.Core.Time;
using Platform.GameHost.Games.Bots;
using Platform.GameHost.Games.Live;
using Platform.Infrastructure.Bots;
using Platform.Infrastructure.Games.Crowd;

namespace Platform.GameHost.Games.DaoVang;

/// <summary>A guest of Đào Vàng: a crowd name shown having dug and taken the money — no wallet, no session row, no ledger entry.</summary>
internal sealed record DaoVangGuest(long PlayerId, string DisplayName);

/// <summary>
/// Đào Vàng's virtual people switch (<c>DaoVang:Bots:Enabled</c>, the compose master of docs/THIET-KE-QUAN-LY-BOT.md §16.2): the names its
/// "who is playing" list shows and the count beside them — display only (docs/cong/go88/HOP-DONG-DAO-VANG.md §9). Off unless set. How many
/// names, how often each finishes a turn and how full the game looks are the game's row of the bot settings (607, V881), read where they are
/// used; without them (a test's configuration) the plan's own numbers.
/// </summary>
/// <remarks>The game has no chat of its own (nothing on the wire carries one), so there is no chat switch here.</remarks>
internal sealed class DaoVangBotOptions
{
    public const string Section = "DaoVang:Bots";

    public const string EnabledKey = Section + ":Enabled";

    /// <summary>Whether the game shows virtual people at all.</summary>
    public bool Enabled { get; init; }

    public static DaoVangBotOptions From(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        return new DaoVangBotOptions { Enabled = configuration.GetValue<bool>(EnabledKey) };
    }
}

/// <summary>
/// The crowd's names that are in Đào Vàng — the bot layer's "Guests" of game 607 (CrowdNames over the bot settings' uses), as many as the hour's
/// fullness calls for, each in one place at a time. Names only: no money, no row. Any thread. As Bát Môn's, of which it is a copy (CLAUDE.md §2),
/// but reading the shared <see cref="CrowdNameStore"/> rather than a store of its own.
/// </summary>
internal sealed class DaoVangCrowd(DaoVangBotOptions options, CrowdTimeline uses, BusinessCalendar calendar, IBotKnobs? knobs = null)
{
    /// <summary>How often the crowd's names are read again.</summary>
    public static readonly TimeSpan RosterEvery = TimeSpan.FromMinutes(5);

    private Known _known = Known.None;
    private volatile bool _read;

    public bool Enabled => options.Enabled;

    /// <summary>On, with the bot layer's uses read, and none for 607: the game shows nobody — the roster says so, once it knows.</summary>
    public bool Nameless => Enabled && uses.IsKnown && uses.Of(DaoVangGame.GameId) is null;

    /// <summary>
    /// Whether this host can say who is in the game: it has read the bot layer's settings (<see cref="CrowdTimeline.IsKnown"/>) and found the
    /// crowd's names. Before that its feed shows nobody while another host shows its guests; a read that found no name says nothing yet (a portal
    /// whose crowd is made after its host started).
    /// </summary>
    public bool Knows => uses.IsKnown && !ReferenceEquals(Volatile.Read(ref _known), Known.None);

    /// <summary>The game's bot settings now; null without them (a test's configuration).</summary>
    public BotGameSettings? Knobs => knobs?.Now(DaoVangGame.GameId);

    /// <summary>The crowd's names as read now; none read says nothing (<see cref="Knows"/>), and the last names read stand.</summary>
    public void Know(IReadOnlyList<CrowdName> names)
    {
        ArgumentNullException.ThrowIfNull(names);
        if (names.Count > 0)
        {
            Volatile.Write(ref _known, new Known([.. names.Select(name => name.Identity)], names.ToDictionary(name => name.PlayerId, name => name.DisplayName)));
        }

        _read = true;
    }

    /// <summary>Whether this host has read both the settings and the crowd, a name found or none. False only as the host starts.</summary>
    public bool HasRead => uses.IsKnown && _read;

    /// <summary>
    /// The guests in the game at <paramref name="at"/>: none while off, or while the game's bot settings hide its bots
    /// (<see cref="LiveBotKnobs.Shown"/>).
    /// </summary>
    public IReadOnlyList<DaoVangGuest> GuestsAt(DateTimeOffset at)
    {
        if (!Enabled || !LiveBotKnobs.Shown(Knobs))
        {
            return [];
        }

        var known = Volatile.Read(ref _known);
        return [.. CrowdNames.InUse(known.Identities, DaoVangGame.GameId, CrowdUseKind.Guests, at, uses, calendar)
            .Select(identity => new DaoVangGuest(identity.Id, known.Names[identity.Id]))];
    }

    private sealed record Known(IReadOnlyList<CrowdIdentity> Identities, IReadOnlyDictionary<long, string> Names)
    {
        public static Known None { get; } = new([], new Dictionary<long, string>());
    }
}

/// <summary>Reads the crowd's names for Đào Vàng every <see cref="DaoVangCrowd.RosterEvery"/>, while its virtual people are on.</summary>
internal sealed partial class DaoVangCrowdRoster(DaoVangCrowd crowd, NpgsqlDataSource dataSource, TimeProvider time, ILogger<DaoVangCrowdRoster> logger)
    : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!crowd.Enabled)
        {
            return;
        }

        var store = new CrowdNameStore(dataSource);
        var told = false;
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                crowd.Know(await store.ReadAsync(stoppingToken).ConfigureAwait(false));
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
                await Task.Delay(DaoVangCrowd.RosterEvery, time, stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Đào Vàng's virtual people are on but the bot settings name no guests for game 607: it shows nobody")]
    private static partial void Nameless(ILogger logger);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Đào Vàng: the crowd's names could not be read; the last ones stand")]
    private static partial void ReadFailed(ILogger logger, Exception exception);
}
