using Platform.Infrastructure.Lobby;
using Platform.Infrastructure.Persistence;

namespace Platform.Api.Lobby;

/// <summary>
/// A banner's picture by the id and hash prefix its file name carries (<see cref="BannerCommands.ReadFileName"/>), for every wire that
/// serves one: Sunwin's <c>/api100/gameapi/public/banner/</c> and the generation-B clients' <c>/banner/</c>. The name is checked against
/// the table each time (a small read, no picture), so a picture replaced or removed is gone at once; only the bytes come from memory
/// (<see cref="IBannerImageCache"/>).
/// </summary>
public sealed class BannerPictureReader(LobbyBannerStore store, IBannerImageCache cache)
{
    /// <summary>
    /// The picture of banner <paramref name="id"/> whose hash starts with <paramref name="hashPrefix"/>, or null when no banner carries
    /// that picture now.
    /// </summary>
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
            // database blip, and its carousel does not stop on it (Sunwin BannerView.ts:326-330 moves on only once every picture loaded;
            // the generation-B controller leaves the frame it already drew, BannerController.ts:123-135).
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
}
