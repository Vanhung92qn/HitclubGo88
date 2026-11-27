using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Platform.Core.Identity;
using Platform.Infrastructure.Hosting;
using Platform.Infrastructure.Lobby;
using Platform.Infrastructure.Persistence;

namespace Platform.Api.Lobby;

/// <summary>
/// The lobby's banners and the live-chat button's VIP question (V530, V531; the owner 2026-11-27, docs/HOP-DONG-TAI-KHOAN-SANH.md):
/// <list type="bullet">
/// <item>fetchBanner (services.sa, after a login; BannerView.ts:286-338): the banners shown now, in order — <c>image</c> the URL of its picture,
///   <c>url</c> its click command (<see cref="BannerCommands"/>).</item>
/// <item><see cref="BannerPath"/>: a picture by the file name fetchBanner gave — no login (an image request carries no Authorization); the
///   banner id AND its hash must match the table now, else 404 with nothing said, so no picture is found by trying ids and a replaced or
///   removed one is gone at once. Cached for good: a new picture is a new name. The bytes come from memory (<see cref="IBannerImageCache"/>).</item>
/// <item><see cref="DefaultBannerPath"/>: the picture the client asks before any login (BannerView.ts:63-65, 218-256: rs_domain +
///   "static/sun_default_banner/" + banner0.png for brand sun.win, game.prefab:3543-3551) — the FIRST banner shown now (the owner, Q1), else
///   the release's plain placeholder. Revalidated: its ETag is the picture's hash, so an unchanged one is a 304 with no bytes read. The
///   database out of reach: the placeholder, not stored.</item>
/// <item><see cref="VipPath"/>: the live-chat button's question of a logged-in player (LobbyViewController.ts:495-525,
///   GameConfigManager.ts:962-964): <c>data.result[0].is_vip</c>, the player's VIP label.</item>
/// </list>
/// </summary>
public static partial class LobbyEndpoints
{
    /// <summary>A banner's picture: api100 + this + the file name (Caddy's /api100/* reaches the Api).</summary>
    public const string BannerPath = "/api100/gameapi/public/banner/";

    /// <summary>The picture of the client's default banner, at rs_domain ("./rs/") + "static/sun_default_banner/" + its name.</summary>
    public const string DefaultBannerPath = "/rs/static/sun_default_banner/";

    /// <summary>GameConfigManager.ts:962-964: api100 + "/gameapi/public/user/vip".</summary>
    public const string VipPath = "/api100/gameapi/public/user/vip";

    /// <summary>
    /// The release's placeholder of the default banner (tools/client_release.py placeholder_png: 64 × 32, one colour), byte for byte: what the
    /// client showed before any banner was set, and still shows while none is shown.
    /// </summary>
    private static readonly byte[] Placeholder = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAEAAAAAgCAIAAAAt/+nTAAAAN0lEQVR42u3PMQ0AAAgDsMnZiX91aOAkaVIDTTuvRUBAQEBAQEBAQEBAQEBAQEBAQEBAQEDgGlir/gA9qmiXLQAAAABJRU5ErkJggg==");

    private static readonly string PlaceholderTag = "\"placeholder-" + Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(Placeholder))[..16] + "\"";

    private static WebApplicationBuilder AddLobbyBanners(WebApplicationBuilder builder)
    {
        var origin = PublicOrigin.Parse(builder.Configuration[PublicOrigin.ConfigurationKey]);
        builder.Services.AddSingleton<IBannerImageCache, BannerImageCache>();
        builder.Services.AddSingleton(provider => new LobbyBanners(
            provider.GetRequiredService<LobbyBannerStore>(), provider.GetRequiredService<IBannerImageCache>(), origin));
        return builder;
    }

    private static void MapLobbyBanners(WebApplication app, IIdentityService identity, ILogger logger)
    {
        var banners = app.Services.GetRequiredService<LobbyBanners>();
        app.MapGet(BannerPath + "{file}", (HttpContext http, string file) => BannerImageAsync(http, banners, file, logger));
        app.MapGet(DefaultBannerPath + "{file}", (HttpContext http, string file) => DefaultBannerAsync(http, banners, file, logger));
        app.MapGet(VipPath, (HttpContext http) => AuthenticatedAsync(http, identity, logger, VipAnswer(banners, http)));
    }

    /// <summary>fetchBanner's answer: the banners shown now.</summary>
    private static async Task<object> BannersAsync(LobbyBanners banners, CancellationToken cancellationToken) =>
        new Reply<ItemsData>(0, new ItemsData([.. await banners.ItemsAsync(cancellationToken)]));

    private static Func<Session, Task<object>> VipAnswer(LobbyBanners banners, HttpContext http) =>
        async session => new Reply<VipData>(0, new VipData([new VipLine(await banners.IsVipAsync(session.PlayerId, http.RequestAborted))]));

    private static async Task BannerImageAsync(HttpContext http, LobbyBanners banners, string file, ILogger logger)
    {
        if (BannerCommands.ReadFileName(file) is not { } named)
        {
            http.Response.StatusCode = StatusCodes.Status404NotFound;
            return;
        }

        BannerImage? image;
        try
        {
            image = await banners.ImageAsync(named.Id, named.Hash, http.RequestAborted);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !http.RequestAborted.IsCancellationRequested)
        {
            Unavailable(http, logger, ex);
            return;
        }

        // The kind in the name is the kind of the bytes, as FileNameOf wrote it: any other spelling of the name is no name.
        if (image is null || image.Type != named.Type)
        {
            http.Response.StatusCode = StatusCodes.Status404NotFound;
            return;
        }

        http.Response.Headers.CacheControl = "public, max-age=31536000, immutable";
        await WritePictureAsync(http, image.Bytes, image.MediaType, "\"" + Convert.ToHexStringLower(image.Hash) + "\"");
    }

    private static async Task DefaultBannerAsync(HttpContext http, LobbyBanners banners, string file, ILogger logger)
    {
        if (!DefaultBannerName().IsMatch(file))
        {
            http.Response.StatusCode = StatusCodes.Status404NotFound;
            return;
        }

        http.Response.Headers.CacheControl = "no-cache";
        ShownBanner? first;
        try
        {
            first = await banners.FirstAsync(http.RequestAborted);
            var tag = first is null ? PlaceholderTag : "\"" + Convert.ToHexStringLower(first.Hash) + "\"";
            if (Matches(http.Request.Headers.IfNoneMatch, tag))
            {
                http.Response.Headers.ETag = tag;
                http.Response.StatusCode = StatusCodes.Status304NotModified;
                return;
            }

            var image = first is null ? null : await banners.ImageAsync(first.Id, Convert.ToHexStringLower(first.Hash)[..BannerCommands.HashDigits], http.RequestAborted);
            if (image is null)
            {
                // None shown, or the first gone between the two reads: the placeholder, as before any banner.
                await WritePictureAsync(http, Placeholder, "image/png", PlaceholderTag);
                return;
            }

            await WritePictureAsync(http, image.Bytes, image.MediaType, tag);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !http.RequestAborted.IsCancellationRequested)
        {
            // The login screen keeps a picture through a database blip: the placeholder, as before any banner, never stored (no ETag,
            // no-store), so the next page asks again.
            Told(logger, ex);
            var response = http.Response;
            response.Headers.CacheControl = "no-store";
            response.StatusCode = StatusCodes.Status200OK;
            response.ContentType = "image/png";
            response.ContentLength = Placeholder.Length;
            await response.Body.WriteAsync(Placeholder, http.RequestAborted);
        }
    }

    // If-None-Match names the tag (one of a list, or "*").
    private static bool Matches(Microsoft.Extensions.Primitives.StringValues ifNoneMatch, string tag) =>
        ifNoneMatch.Any(value => value is not null && value.Split(',').Any(one => one.Trim() is var t && (t == tag || t == "*")));

    private static Task WritePictureAsync(HttpContext http, byte[] bytes, string mediaType, string tag)
    {
        var response = http.Response;
        response.StatusCode = StatusCodes.Status200OK;
        response.ContentType = mediaType;
        response.ContentLength = bytes.Length;
        response.Headers.ETag = tag;
        return response.Body.WriteAsync(bytes, http.RequestAborted).AsTask();
    }

    // A picture that could not be read: 503, never cached — the client's loader leaves the frame as it was and the next page tries again.
    private static void Unavailable(HttpContext http, ILogger logger, Exception ex)
    {
        Told(logger, ex);
        http.Response.Headers.CacheControl = "no-store";
        http.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
    }

    private static void Told(ILogger logger, Exception ex)
    {
        if (DatabaseErrors.IsTransient(ex))
        {
            Log.AnswerUnavailable(logger, DatabaseErrors.Describe(ex));
        }
        else
        {
            Log.AnswerFailed(logger, ex);
        }
    }

    // The names of game.prefab:3543-3551, one a brand: the client asks banner0.png (sun.win), the rest only under other brands.
    [GeneratedRegex(@"^banner[0-6]\.png\z", RegexOptions.CultureInvariant)]
    private static partial Regex DefaultBannerName();

    private sealed record BannerItem([property: JsonPropertyName("image")] string Image, [property: JsonPropertyName("url")] string Url);

    private sealed record VipData([property: JsonPropertyName("result")] IReadOnlyList<VipLine> Result);

    private sealed record VipLine([property: JsonPropertyName("is_vip")] bool IsVip);

    /// <summary>The banners as the Api serves them: the store for what is shown, the kept pictures for their bytes.</summary>
    private sealed class LobbyBanners(LobbyBannerStore store, IBannerImageCache cache, PublicOrigin origin)
    {
        public async Task<IReadOnlyList<object>> ItemsAsync(CancellationToken cancellationToken) =>
            [.. (await store.ReadShownAsync(cancellationToken)).Select(banner => (object)new BannerItem(origin.Https(BannerPath + banner.FileName), banner.Command))];

        public async Task<ShownBanner?> FirstAsync(CancellationToken cancellationToken)
        {
            var shown = await store.ReadShownAsync(cancellationToken);
            return shown.Count > 0 ? shown[0] : null;
        }

        // The name is checked against the table each time (a small read, no picture), so a picture replaced or removed is 404 at once; only
        // the bytes come from memory.
        public async Task<BannerImage?> ImageAsync(long id, string hashPrefix, CancellationToken cancellationToken)
        {
            BannerImageType? type;
            try
            {
                type = await store.ReadImageTypeAsync(id, hashPrefix, cancellationToken);
            }
            catch (Exception ex) when (DatabaseErrors.IsTransient(ex) && cache.Find(id, hashPrefix) is not null)
            {
                // The table cannot be asked, but these bytes are the name's for good: a picture the lobby was given keeps loading through a
                // database blip, and its carousel does not stop on it (BannerView.ts:326-330 moves on only once every picture loaded).
                return cache.Find(id, hashPrefix);
            }

            if (type is null)
            {
                return null;
            }

            if (cache.Find(id, hashPrefix) is { } kept)
            {
                return kept;
            }

            var image = await store.ReadImageAsync(id, hashPrefix, cancellationToken);
            if (image is not null)
            {
                cache.Keep(id, hashPrefix, image);
            }

            return image;
        }

        public Task<bool> IsVipAsync(long playerId, CancellationToken cancellationToken) => store.IsVipAsync(playerId, cancellationToken);
    }
}
