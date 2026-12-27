using Npgsql;
using Platform.Infrastructure.Hosting;
using Platform.Infrastructure.Identity;
using Platform.Infrastructure.Lobby;

namespace Platform.Api.Dialects.SimmsJson;

/// <summary>
/// The profiles the pages load (<see cref="SimmsJsonProfile"/>), dressed as the admin set the lobby (V830, V530, V831, V483, V834): built for
/// the look, banners, event news and ticker lines last read, and again when any changes. A page reads its profile once, as it loads, so a
/// change reaches a player at their next load. All five are an extra and the profile is what a page starts from, so nothing about them makes a
/// profile fail or wait: a read is used <see cref="Fresh"/>, the five together waited for <see cref="Budget"/> at most, and one that fails
/// leaves what was last read — the default look, the embedded banners, no event, no ticker line before the first, and the phone code coming
/// through the inbox —, logged at most once every <see cref="WarnEvery"/> by the error's type and SQLSTATE alone.
/// <para>The fifth is which way a phone code comes (V824): the activation popup's own line says the bot or the inbox, and a gate that
/// cannot be read counts as closed, like everywhere else phone verification is read (CLAUDE.md rule 16).</para>
/// </summary>
internal sealed partial class SimmsJsonProfiles(
    SimmsJsonSite site,
    LobbyLookStore looks,
    LobbyBannerStore banners,
    LobbyTickerStore ticker,
    TelegramBotGate bot,
    TimeProvider time,
    ILogger<SimmsJsonProfiles> logger)
{
    /// <summary>How long a read of the look, banners, events and ticker lines is used before the next page reads them again.</summary>
    public static readonly TimeSpan Fresh = TimeSpan.FromSeconds(5);

    /// <summary>How long a page waits for the database, every read together, when they are stale.</summary>
    public static readonly TimeSpan Budget = TimeSpan.FromSeconds(1);

    /// <summary>At most one warning line this often, however many pages fail to read them.</summary>
    public static readonly TimeSpan WarnEvery = TimeSpan.FromMinutes(1);

    private volatile Built _built = Built.Of(site.Origin, LobbyLook.Default, [], [], [], false, DateTimeOffset.MinValue);
    private long _warnedAtTicks = long.MinValue;

    /// <summary>The profile at <paramref name="path"/>, one of <see cref="SimmsJsonProfile.Paths"/>. Throws only when <paramref name="aborted"/> fired: the page is gone.</summary>
    public async Task<byte[]> ReadAsync(string path, CancellationToken aborted)
    {
        var built = _built;
        var now = time.GetUtcNow();
        if (now - built.At >= Fresh)
        {
            // Stamped whether the reads answered or not: a database out of reach delays one page in Fresh, not every one.
            var (look, shown, events, lines, phoneByBot) = await DressAsync(built, aborted).ConfigureAwait(false);
            _built = built = look == built.Look && Same(shown, built.Banners) && Same(events, built.Events)
                && lines.SequenceEqual(built.Ticker, StringComparer.Ordinal) && phoneByBot == built.PhoneByBot
                ? built with { At = now }
                : Built.Of(site.Origin, look, shown, events, lines, phoneByBot, now);
        }

        return built.Profiles[path];
    }

    // The look, the banners, the event news, the ticker lines and the way a phone code comes now; what was last read for whichever the
    // database does not answer. They share one budget: a page waits Budget in all, not once over for each.
    private async Task<(LobbyLook Look, IReadOnlyList<ShownBanner> Banners, IReadOnlyList<ShownEvent> Events, IReadOnlyList<string> Ticker, bool PhoneByBot)> DressAsync(
        Built last,
        CancellationToken aborted)
    {
        using var timeout = new CancellationTokenSource(Budget, time);
        using var budget = CancellationTokenSource.CreateLinkedTokenSource(aborted, timeout.Token);
        var look = await OrLastAsync(() => looks.ReadAsync(budget.Token), last.Look, aborted).ConfigureAwait(false);
        var shown = await OrLastAsync(() => banners.ReadShownAsync(budget.Token), last.Banners, aborted).ConfigureAwait(false);
        var events = await OrLastAsync(() => banners.ReadEventsAsync(budget.Token), last.Events, aborted).ConfigureAwait(false);
        var lines = await OrLastAsync(() => TickerAsync(budget.Token), last.Ticker, aborted).ConfigureAwait(false);
        var phoneByBot = await OrLastAsync(() => PhoneByBotAsync(budget.Token), last.PhoneByBot, aborted).ConfigureAwait(false);
        return (look, shown, events, lines, phoneByBot);
    }

    // Whether the players' Telegram bot is open here: its own copy is 10 s old at most (TelegramBotGate.Fresh), so this is a read of the
    // database only now and then.
    private async Task<bool> PhoneByBotAsync(CancellationToken budget) =>
        await bot.OpenAsync(budget).ConfigureAwait(false) is not null;

    // The ticker lines as the game hosts build them (LobbyTickerPump): the maintenance windows to come or running first, then the admin's
    // enabled lines, each with DOMAIN.COM put as this portal's host — one list, so a page and a push never say different things.
    private async Task<IReadOnlyList<string>> TickerAsync(CancellationToken budget)
    {
        var maintenance = await ticker.ReadMaintenanceLinesAsync(budget).ConfigureAwait(false);
        var admin = await ticker.ReadLinesAsync(budget).ConfigureAwait(false);
        return LobbyTickerLines.Build([.. maintenance, .. admin], site.Origin.Host.ToUpperInvariant());
    }

    private async Task<T> OrLastAsync<T>(Func<Task<T>> read, T last, CancellationToken aborted)
    {
        try
        {
            return await read().ConfigureAwait(false);
        }
        catch (Exception ex) when (!aborted.IsCancellationRequested)
        {
            Warn(ex);
            return last;
        }
    }

    // What the profile draws from a banner: its order, the name its picture is served under, and what a tap does. Compared by hand because
    // ShownBanner carries its hash as an array, which a record compares by reference — two equal reads would otherwise rebuild every profile
    // every Fresh.
    private static bool Same(IReadOnlyList<ShownBanner> read, IReadOnlyList<ShownBanner> built)
    {
        if (read.Count != built.Count)
        {
            return false;
        }

        for (var i = 0; i < read.Count; i++)
        {
            var (a, b) = (read[i], built[i]);
            if (a.Id != b.Id || a.Type != b.Type || a.Action != b.Action || a.Tap != b.Tap
                || !string.Equals(a.TapArgument, b.TapArgument, StringComparison.Ordinal)
                || !a.Hash.AsSpan().SequenceEqual(b.Hash))
            {
                return false;
            }
        }

        return true;
    }

    // The same for an event: its order, its line, the name its picture is served under, and what its button opens.
    private static bool Same(IReadOnlyList<ShownEvent> read, IReadOnlyList<ShownEvent> built)
    {
        if (read.Count != built.Count)
        {
            return false;
        }

        for (var i = 0; i < read.Count; i++)
        {
            var (a, b) = (read[i], built[i]);
            if (a.Id != b.Id || a.Type != b.Type || a.Tap != b.Tap
                || !string.Equals(a.Title, b.Title, StringComparison.Ordinal)
                || !string.Equals(a.TapArgument, b.TapArgument, StringComparison.Ordinal)
                || !a.Hash.AsSpan().SequenceEqual(b.Hash))
            {
                return false;
            }
        }

        return true;
    }

    private void Warn(Exception error)
    {
        var now = time.GetUtcNow().UtcTicks;
        var last = Interlocked.Read(ref _warnedAtTicks);
        if (last != long.MinValue && now - last < WarnEvery.Ticks)
        {
            return;
        }

        // One page wins the minute: the others saw the same "last" and lose the exchange.
        if (Interlocked.CompareExchange(ref _warnedAtTicks, now, last) == last)
        {
            // The type and SQLSTATE only: nothing the error carries.
            LookLog.Unread(logger, error.GetType().Name, (error as NpgsqlException)?.SqlState ?? "-");
        }
    }

    /// <summary>
    /// The profiles of one look, one set of banners, one of events, one of ticker lines and one way to a phone code, by path;
    /// <see cref="At"/>: when they were last read, or tried.
    /// </summary>
    private sealed record Built(
        LobbyLook Look,
        IReadOnlyList<ShownBanner> Banners,
        IReadOnlyList<ShownEvent> Events,
        IReadOnlyList<string> Ticker,
        bool PhoneByBot,
        IReadOnlyDictionary<string, byte[]> Profiles,
        DateTimeOffset At)
    {
        public static Built Of(
            PublicOrigin origin,
            LobbyLook look,
            IReadOnlyList<ShownBanner> banners,
            IReadOnlyList<ShownEvent> events,
            IReadOnlyList<string> ticker,
            bool phoneByBot,
            DateTimeOffset at) =>
            new(
                look,
                banners,
                events,
                ticker,
                phoneByBot,
                SimmsJsonProfile.Paths.ToDictionary(
                    path => path,
                    path => SimmsJsonProfile.Build(origin, path, look, banners, events, ticker, phoneByBot),
                    StringComparer.Ordinal),
                at);
    }

    private static partial class LookLog
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "The lobby's season, links, banners, events or ticker lines could not be read ({ErrorType}, SQLSTATE {SqlState}): the profile keeps the ones last read (at most one line a minute)")]
        public static partial void Unread(ILogger logger, string errorType, string sqlState);
    }
}
