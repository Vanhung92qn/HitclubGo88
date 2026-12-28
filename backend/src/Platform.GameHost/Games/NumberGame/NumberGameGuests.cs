using Games.NumberGame;
using Npgsql;
using Platform.Core.Time;
using Platform.GameHost.Games.Bots;
using Platform.GameHost.Games.Live;
using Platform.GameHost.Games.Live.Chat;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Bots;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.Crowd;
using Platform.Infrastructure.Games.NumberGame;

namespace Platform.GameHost.Games.NumberGame;

/// <summary>
/// Number Game 609's guests switch (<c>NumberGame:Bots:Enabled</c>, the compose master of docs/THIET-KE-QUAN-LY-BOT.md §16.2): the
/// tickets its guests are shown placing on the page's "Vé cược" board, and their lines in its chat. Off unless set. How many guests,
/// how often one bets and how much they say is the game's row of the bot settings (609, V901), read where it is used.
/// </summary>
internal sealed class NumberGameBotOptions
{
    public const string EnabledKey = "NumberGame:Bots:Enabled";

    /// <summary>Whether the guests show at all.</summary>
    public bool Enabled { get; init; }

    public static NumberGameBotOptions From(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        return new NumberGameBotOptions { Enabled = configuration.GetValue<bool>(EnabledKey) };
    }
}

/// <summary>
/// The crowd's names in Number Game's room, each in one place at a time (CrowdNames over the bot settings' uses): game 609's guests, as
/// many as the hour fills it. Names only: no money, no row, no wallet. The guests' loop alone.
/// </summary>
internal sealed class NumberGameCrowd(NumberGameBotOptions options, CrowdTimeline uses, BusinessCalendar calendar, IBotKnobs knobs)
{
    /// <summary>The guests are worked out again this often: one stays ten minutes, and the page shows no list of them.</summary>
    public static readonly TimeSpan PresentEvery = TimeSpan.FromSeconds(5);

    private IReadOnlyList<CrowdIdentity> _identities = [];
    private Dictionary<long, CrowdName> _names = [];
    private (DateTimeOffset At, IReadOnlyList<CrowdName> Names)? _present;

    public bool Enabled => options.Enabled;

    /// <summary>The game's bot settings now; null without them (a test's configuration).</summary>
    public BotGameSettings? Knobs => knobs.Now(NumberGameGame.GameId);

    /// <summary>The crowd's names as read now (<see cref="CrowdNameStore.ReadAsync"/>).</summary>
    public void Know(IReadOnlyList<CrowdName> names)
    {
        ArgumentNullException.ThrowIfNull(names);
        _identities = [.. names.Select(name => name.Identity)];
        _names = names.ToDictionary(name => name.PlayerId);
        _present = null;
    }

    /// <summary>Who is in the room at <paramref name="at"/>: nobody while off, or while the game's bot settings hide its bots.</summary>
    public IReadOnlyList<CrowdName> GuestsAt(DateTimeOffset at)
    {
        if (!Enabled || !LiveBotKnobs.Shown(Knobs))
        {
            return [];
        }

        if (_present is not { } present || at - present.At >= PresentEvery || at < present.At)
        {
            present = (at, [.. CrowdNames
                .InUse(_identities, NumberGameGame.GameId, CrowdUseKind.Guests, at, uses, calendar)
                .Select(identity => _names[identity.Id])]);
            _present = present;
        }

        return present.Names;
    }
}

/// <summary>
/// Number Game 609's guests: the tickets they are shown placing (<see cref="NumberGameGuestBets"/>) and the lines they say
/// (<see cref="NumberGameGuestTalk"/>), on every host — a page is told by the host it is on, so each host shows its own room, as Lô Đề
/// Siêu Tốc's guests do. A ticket is told and nothing else: no bet, no row, no escrow, no ledger entry (§6).
/// <para>
/// The tickets are drawn only while a page of this game listens here (<see cref="NumberGameChat.Listening"/>): nobody else would see them
/// and they are kept nowhere. The lines go on without one, as every other room's do (<c>talk_unwatched</c>, V1128): the chat keeps the last
/// of them, so whoever opens the page finds a room in conversation and not an empty box (the owner, 2026-12-29).
/// </para>
/// Decoration: a look that fails is logged now and then, and the loop goes on.
/// </summary>
internal sealed partial class NumberGameGuests(
    NumberGameCrowd crowd,
    NumberGameChat chat,
    ILivestreamChat lines,
    INumberGameRoundStore store,
    NpgsqlDataSource dataSource,
    DatabaseWork database,
    BusinessCalendar calendar,
    TimeProvider time,
    ILogger<NumberGameGuests> logger) : BackgroundService
{
    /// <summary>How often the guests look at the tables.</summary>
    public static readonly TimeSpan Tick = TimeSpan.FromSeconds(1);

    /// <summary>How often the crowd's names are read again.</summary>
    public static readonly TimeSpan NamesEvery = TimeSpan.FromMinutes(5);

    /// <summary>How often a guest bets a window without the game's bot settings (a test's configuration), in a hundred.</summary>
    public const int DefaultBetPercent = 3;

    /// <summary>The lines a minute without the game's bot settings: the settings' own 600 an hour (V1128).</summary>
    public const int DefaultPerMinute = 10;

    // The least share of the evening's lines the small hours get.
    private const double LeastFullness = 0.25;

    private readonly NumberGameGuestBets _bets = new(Random.Shared);
    private readonly NumberGameGuestTalk _talk = new(Random.Shared);
    private readonly LogThrottle _failures = new(time, TimeSpan.FromSeconds(30));
    private readonly CrowdNameStore _names = new(dataSource);
    private DateTimeOffset? _namesAt;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!crowd.Enabled)
        {
            return;
        }

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await StepAsync(time.GetUtcNow(), stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                if (_failures.TryWrite(out var heldBack))
                {
                    Log.StepFailed(logger, ex, heldBack);
                }
            }

            try
            {
                await Task.Delay(Tick, time, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }

    private async Task StepAsync(DateTimeOffset now, CancellationToken cancellationToken)
    {
        var knobs = crowd.Knobs;
        if (!LiveBotKnobs.Shown(knobs))
        {
            return;
        }

        var watched = chat.Listening > 0;
        var talks = LiveBotKnobs.Chats(knobs, crowd.Enabled, crowd.Enabled) && LiveBotKnobs.Talks(knobs, () => watched);
        if (!watched && !talks)
        {
            return;
        }

        if (_namesAt is not { } namesAt || now - namesAt >= NamesEvery || now < namesAt)
        {
            if (_namesAt is null)
            {
                // What the chat holds was said by somebody: not again at once after a deploy.
                _talk.Remember(await lines.RecentAsync(NumberGameGame.GameId, cancellationToken));
            }

            crowd.Know(await database.BackgroundAsync(_names.ReadAsync, cancellationToken));
            _namesAt = now;
        }

        var guests = crowd.GuestsAt(now);
        if (guests.Count == 0)
        {
            return;
        }

        var tables = await database.BoundedAsync(ReadTablesAsync, cancellationToken);
        if (watched)
        {
            foreach (var bet in _bets.Look(tables, guests, LiveBotKnobs.BetPercent(knobs, DefaultBetPercent), now))
            {
                chat.TellGuest(bet.Guest.DisplayName, bet.TableId, bet.Label, bet.Amount, now);
            }
        }

        if (talks)
        {
            var fullness = Math.Max(LeastFullness, BotAudience.Fullness(NumberGameGame.GameId, now, calendar.TimeZone, knobs));
            var perMinute = LiveBotKnobs.LinesPerMinute(knobs, DefaultPerMinute) * fullness;
            foreach (var (guest, line) in _talk.Look(tables, guests, perMinute, now))
            {
                lines.Tell(NumberGameGame.GameId, guest.DisplayName, line);
            }
        }
    }

    private async Task<IReadOnlyList<NumberGameRoundState?>> ReadTablesAsync(CancellationToken cancellationToken)
    {
        var tables = new List<NumberGameRoundState?>(NumberGameTable.All.Count);
        foreach (var table in NumberGameTable.All)
        {
            tables.Add(await store.ReadLatestRoundAsync(table.TableId, cancellationToken).ConfigureAwait(false));
        }

        return tables;
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "Number Game 609: its guests skipped a look at the tables; {HeldBack} more since the last")]
        public static partial void StepFailed(ILogger logger, Exception exception, long heldBack);
    }
}
