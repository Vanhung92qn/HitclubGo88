using System.Text.Json;
using Platform.Core.Identity;
using Platform.Core.Time;
using Platform.Infrastructure.Backoffice;
using Platform.Infrastructure.Bots;
using Platform.Infrastructure.Games.Crowd;

namespace Platform.Admin;

/// <summary>
/// The admin page "Bot & bàn ảo" (docs/THIET-KE-QUAN-LY-BOT.md §9, §10): one read for the whole page — the settings in force and
/// waiting, every host's read, the crowd's stock now and its curve over the day, the wallet bots, Tài Xỉu's crowd, the log — and the
/// three writes: a preview of a new version, its save, and the cancel of a version waiting for its time.
/// </summary>
public static class AdminBotEndpoints
{
    public const string PagePath = "/api/admin/bots";
    public const string PreviewPath = "/api/admin/bots/preview";
    public const string SavePath = "/api/admin/bots/save";
    public const string CancelPath = "/api/admin/bots/cancel/{version:long}";
    public const string CrowdPath = "/api/admin/bots/crowd";

    /// <summary>How many versions the page lists in its log.</summary>
    private const int Logged = 60;

    public static WebApplication MapAdminBotEndpoints(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);
        app.MapGet(PagePath, PageAsync).Access(AdminLevel.Read).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapPost(PreviewPath, PreviewAsync).Access(AdminLevel.Write).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapPost(SavePath, SaveAsync).Access(AdminLevel.SuperadminWrite).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapPost(CancelPath, CancelAsync).Access(AdminLevel.SuperadminWrite).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapPost(CrowdPath, CrowdAsync).Access(AdminLevel.SuperadminWrite).RequireRateLimiting(AdminHttp.AddressPolicy);
        return app;
    }

    private static async Task<IResult> PageAsync(
        HttpContext http, BackofficeAuth auth, BotAdmin bots, BotOverviewCache overview, BusinessCalendar calendar, TimeProvider time, CancellationToken ct)
    {
        if (await AdminHttp.SessionAsync(http, auth, ct).ConfigureAwait(false) is null)
        {
            return AdminHttp.Error(StatusCodes.Status401Unauthorized, "unauthenticated");
        }

        var now = time.GetUtcNow();
        var versions = await bots.VersionsAsync(Logged, ct).ConfigureAwait(false);
        var names = await bots.AdminNamesAsync(ct).ConfigureAwait(false);
        var hosts = await bots.HostsAsync(ct).ConfigureAwait(false);
        var wallets = await bots.WalletsAsync(LoginPolicy.IdleLimit, ct).ConfigureAwait(false);
        var pools = await bots.CrowdPoolsAsync(ct).ConfigureAwait(false);
        var crowd = await overview.ReadAsync(versions, now, ct).ConfigureAwait(false);

        var standing = versions.Where(version => !version.Cancelled && version.Settings.Problems().Count == 0).Select(version => version.Settings).ToList();
        var history = standing.Count == 0 ? null : new BotSettingsHistory(standing);
        var current = history?.SettingsAt(now);
        string? By(long? id) => id is { } admin ? names.GetValueOrDefault(admin, $"#{admin}") : null;

        return TypedResults.Ok(new PageResponse(
            now,
            calendar.StartOf(calendar.BusinessDayOf(now)),
            versions.Count == 0 ? 0 : versions[0].Settings.Version,
            current is null ? null : Version(current, false, By),
            [.. versions.Where(version => !version.Cancelled && version.Settings.EffectiveAt > now && version.Settings.Version > (current?.Version ?? 0))
                .OrderBy(version => version.Settings.Version).Select(version => Version(version.Settings, false, By))],
            [.. versions.Select((version, index) => new LogDto(
                version.Settings.Version, version.Settings.CreatedAt, version.Settings.EffectiveAt, By(version.Settings.CreatedBy), version.Settings.Note,
                version.Cancelled,
                [.. (index + 1 < versions.Count ? BotAdmin.Changes(versions[index + 1].Settings, version.Settings) : [])
                    .Select(change => new ChangeDto(change.GameId, change.Knob, change.From, change.To))]))],
            [.. hosts.Select(host => new HostDto(host.Host, host.AppliedVersion, host.NewestSeen, host.Refused, host.SeenAt))],
            crowd,
            new WalletsDto(wallets.Total, wallets.Live, wallets.Coins, wallets.BusyBots, wallets.Idle, wallets.Busy,
                [.. wallets.Bands.Select(band => new BandDto(band.Least, band.Most, band.Bots, band.Coins))]),
            new PoolsDto(pools.Settings, [.. pools.Pools.Select(pool => new PoolDto(pool.GameId, pool.Side, pool.PlayerId, pool.Name, pool.Balance))])));
    }

    private static async Task<IResult> PreviewAsync(
        HttpContext http, BackofficeAuth auth, BotAdmin bots, BusinessCalendar calendar, TimeProvider time, CancellationToken ct)
    {
        var session = await AdminHttp.SessionAsync(http, auth, ct).ConfigureAwait(false);
        if (session is null)
        {
            return AdminHttp.Error(StatusCodes.Status401Unauthorized, "unauthenticated");
        }

        if (!AdminHttp.CsrfOk(http, session))
        {
            return AdminHttp.Error(StatusCodes.Status403Forbidden, "csrf");
        }

        if (await ReadAsync(http, ct).ConfigureAwait(false) is not { } request || Games(request.Games) is not { } games)
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
        }

        var versions = await bots.VersionsAsync(20, ct).ConfigureAwait(false);
        if (versions.Count == 0 || versions[0].Settings.Version != request.BaseVersion || versions.FirstOrDefault(version => !version.Cancelled) is not { } standing)
        {
            return AdminHttp.Error(StatusCodes.Status409Conflict, "conflict");
        }

        var at = time.GetUtcNow() + BotAdmin.HoldsAfter;
        var proposed = BotAdmin.Proposed(standing.Settings, games, request.Reserve, at, request.BaseVersion);
        var identities = await bots.CrowdNamesAsync(ct).ConfigureAwait(false);
        var preview = BotPreview.Of(standing.Settings, proposed, identities, at, calendar);
        return TypedResults.Ok(new PreviewResponse(
            preview.Problems,
            preview.PlacedBefore,
            preview.PlacedAfter,
            preview.Placeable,
            preview.MovesNames,
            preview.RacersChange,
            [.. preview.Places.Select(place => new PlaceChangeDto(place.GameId, place.Kind == CrowdUseKind.Seats ? "seats" : "guests", place.Kept, place.Left, place.Came))],
            [.. BotAdmin.Changes(standing.Settings, proposed).Select(change => new ChangeDto(change.GameId, change.Knob, change.From, change.To))]));
    }

    private static async Task<IResult> SaveAsync(HttpContext http, BackofficeAuth auth, BotAdmin bots, CancellationToken ct)
    {
        var session = await AdminHttp.SessionAsync(http, auth, ct).ConfigureAwait(false);
        if (session is null)
        {
            return AdminHttp.Error(StatusCodes.Status401Unauthorized, "unauthenticated");
        }

        if (!session.Principal.IsSuperadmin)
        {
            return AdminHttp.Error(StatusCodes.Status403Forbidden, "forbidden");
        }

        if (!AdminHttp.CsrfOk(http, session))
        {
            return AdminHttp.Error(StatusCodes.Status403Forbidden, "csrf");
        }

        if (await ReadAsync(http, ct).ConfigureAwait(false) is not { } request || Games(request.Games) is not { } games)
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
        }

        var saved = await bots.SaveAsync(
            request.BaseVersion, games, request.Reserve, request.Note, session.Principal.UserId, session.Principal.Username, http.Connection.RemoteIpAddress, ct)
            .ConfigureAwait(false);
        return saved.Outcome switch
        {
            BotSettingsSaveOutcome.Saved => TypedResults.Ok(new SaveResponse(saved.Version!.Value, saved.EffectiveAt!.Value)),
            BotSettingsSaveOutcome.Conflict => AdminHttp.Error(StatusCodes.Status409Conflict, "conflict"),
            BotSettingsSaveOutcome.Unchanged => AdminHttp.Error(StatusCodes.Status400BadRequest, "unchanged"),
            _ => TypedResults.UnprocessableEntity(new RefusedResponse("refused", saved.Problems)),
        };
    }

    private static async Task<IResult> CancelAsync(long version, HttpContext http, BackofficeAuth auth, BotAdmin bots, CancellationToken ct)
    {
        var session = await AdminHttp.SessionAsync(http, auth, ct).ConfigureAwait(false);
        if (session is null)
        {
            return AdminHttp.Error(StatusCodes.Status401Unauthorized, "unauthenticated");
        }

        if (!session.Principal.IsSuperadmin)
        {
            return AdminHttp.Error(StatusCodes.Status403Forbidden, "forbidden");
        }

        if (!AdminHttp.CsrfOk(http, session))
        {
            return AdminHttp.Error(StatusCodes.Status403Forbidden, "csrf");
        }

        return await bots.CancelAsync(version, session.Principal.UserId, session.Principal.Username, http.Connection.RemoteIpAddress, ct).ConfigureAwait(false)
            ? TypedResults.Ok(new CancelResponse(version))
            : AdminHttp.Error(StatusCodes.Status409Conflict, "too_late");
    }

    private static async Task<IResult> CrowdAsync(HttpContext http, BackofficeAuth auth, BotAdmin bots, CancellationToken ct)
    {
        var session = await AdminHttp.SessionAsync(http, auth, ct).ConfigureAwait(false);
        if (session is null)
        {
            return AdminHttp.Error(StatusCodes.Status401Unauthorized, "unauthenticated");
        }

        if (!session.Principal.IsSuperadmin)
        {
            return AdminHttp.Error(StatusCodes.Status403Forbidden, "forbidden");
        }

        if (!AdminHttp.CsrfOk(http, session))
        {
            return AdminHttp.Error(StatusCodes.Status403Forbidden, "csrf");
        }

        CrowdRequest? request;
        try
        {
            request = await http.Request.ReadFromJsonAsync<CrowdRequest>(AdminHttp.Json, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is JsonException or BadHttpRequestException or NotSupportedException or InvalidOperationException)
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
        }

        if (request?.HourlyPercent is not { Count: CrowdDay.Hours } hourly || hourly.Any(value => value is < short.MinValue or > short.MaxValue)
            || request.BigEntriesPeak is < short.MinValue or > short.MaxValue)
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
        }

        return await bots.SetCrowdAsync(
            request.PeakBettors, [.. hourly.Select(value => (short)value)], (short)request.BigEntriesPeak,
            session.Principal.UserId, session.Principal.Username, http.Connection.RemoteIpAddress, ct).ConfigureAwait(false)
            ? TypedResults.Ok(new CrowdResponse(true))
            : AdminHttp.Error(StatusCodes.Status400BadRequest, "out_of_bounds");
    }

    private static async Task<EditRequest?> ReadAsync(HttpContext http, CancellationToken ct)
    {
        try
        {
            return await http.Request.ReadFromJsonAsync<EditRequest>(AdminHttp.Json, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is JsonException or BadHttpRequestException or NotSupportedException or InvalidOperationException)
        {
            return null;
        }
    }

    // The games of a request as settings; null when one cannot even be a game (its bounds are the rules' to say).
    private static List<BotGameSettings>? Games(IReadOnlyList<GameDto>? games)
    {
        if (games is null || games.Count > 200 || games.Select(game => game.GameId).Distinct().Count() != games.Count)
        {
            return null;
        }

        var settings = new List<BotGameSettings>();
        foreach (var game in games)
        {
            if (game.GameId < 1 || game.Day is null || game.Day.Count != CrowdDay.Hours || !double.IsFinite(game.SeatsStay) || !double.IsFinite(game.GuestsStay))
            {
                return null;
            }

            settings.Add(new BotGameSettings(
                game.GameId, game.Visible, new CrowdPlace(game.SeatsSize, game.SeatsStay), new CrowdPlace(game.GuestsSize, game.GuestsStay), [.. game.Day],
                game.Racers, game.PerDeskMost, game.BetPercent, game.AudiencePeak, game.ChatOn, game.ChatPerHour, game.IconPermille, game.TalkUnwatched,
                game.HistoryLines, game.TipEverySeconds, game.TipsPerMinute, game.TopOn, game.LeaderLeast, game.LeaderMost));
        }

        return settings;
    }

    private static VersionDto Version(BotSettings settings, bool cancelled, Func<long?, string?> by) => new(
        settings.Version,
        settings.EffectiveAt,
        settings.Reserve,
        settings.CreatedAt,
        by(settings.CreatedBy),
        settings.Note,
        cancelled,
        BotPreview.Placed(settings.Crowd),
        settings.Crowd.Placeable,
        [.. settings.Games.Values.OrderBy(game => game.GameId).Select(Game)]);

    private static GameDto Game(BotGameSettings game) => new(
        game.GameId, game.Visible, game.Seats.Size, game.Seats.StayMinutes, game.Guests.Size, game.Guests.StayMinutes, [.. game.Day], game.Racers,
        game.PerDeskMost, game.BetPercent, game.AudiencePeak, game.ChatOn, game.ChatPerHour, game.IconPermille, game.TalkUnwatched, game.HistoryLines,
        game.TipEverySeconds, game.TipsPerMinute, game.TopOn, game.LeaderLeast, game.LeaderMost);

    public sealed record GameDto(
        short GameId, bool Visible, long SeatsSize, double SeatsStay, long GuestsSize, double GuestsStay, IReadOnlyList<short> Day, long Racers,
        short? PerDeskMost, short? BetPercent, int? AudiencePeak, bool? ChatOn, int? ChatPerHour, short? IconPermille, bool? TalkUnwatched,
        short? HistoryLines, short? TipEverySeconds, short? TipsPerMinute, bool? TopOn, long? LeaderLeast, long? LeaderMost);

    public sealed record VersionDto(
        long Version, DateTimeOffset EffectiveAt, long Reserve, DateTimeOffset CreatedAt, string? By, string? Note, bool Cancelled,
        double Placed, double Placeable, IReadOnlyList<GameDto> Games);

    public sealed record ChangeDto(short GameId, string Knob, string? From, string? To);

    public sealed record LogDto(long Version, DateTimeOffset CreatedAt, DateTimeOffset EffectiveAt, string? By, string? Note, bool Cancelled, IReadOnlyList<ChangeDto> Changes);

    public sealed record HostDto(string Host, long? AppliedVersion, long? NewestSeen, string? Refused, DateTimeOffset SeenAt);

    public sealed record BandDto(long Least, long? Most, long Bots, long Coins);

    public sealed record WalletsDto(long Total, long Live, long Coins, long BusyBots, long Idle, IReadOnlyDictionary<string, long> Busy, IReadOnlyList<BandDto> Bands);

    public sealed record PoolDto(short GameId, short Side, long PlayerId, string Name, long Balance);

    public sealed record PoolsDto(JsonElement? Settings, IReadOnlyList<PoolDto> Pools);

    public sealed record PageResponse(
        DateTimeOffset Now, DateTimeOffset DayStart, long NewestVersion, VersionDto? Current, IReadOnlyList<VersionDto> Pending, IReadOnlyList<LogDto> Log,
        IReadOnlyList<HostDto> Hosts, BotOverviewCache.CrowdDto Crowd, WalletsDto Wallets, PoolsDto Pools);

    public sealed record EditRequest(long BaseVersion, IReadOnlyList<GameDto>? Games, long? Reserve, string? Note);

    public sealed record PlaceChangeDto(short GameId, string Place, int Kept, int Left, int Came);

    public sealed record PreviewResponse(
        IReadOnlyList<string> Problems, double PlacedBefore, double PlacedAfter, double Placeable, bool MovesNames, bool RacersChange,
        IReadOnlyList<PlaceChangeDto> Places, IReadOnlyList<ChangeDto> Changes);

    public sealed record SaveResponse(long Version, DateTimeOffset EffectiveAt);

    public sealed record RefusedResponse(string Error, IReadOnlyList<string> Problems);

    public sealed record CancelResponse(long Version);

    public sealed record CrowdRequest(int PeakBettors, IReadOnlyList<int>? HourlyPercent, int BigEntriesPeak);

    public sealed record CrowdResponse(bool Saved);
}
