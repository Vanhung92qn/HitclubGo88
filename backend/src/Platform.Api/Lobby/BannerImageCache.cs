using Platform.Infrastructure.Lobby;

namespace Platform.Api.Lobby;

/// <summary>
/// The banner pictures an Api keeps in memory, by (banner id, hash prefix). A picture never changes under its key — a new picture is a new
/// hash, so a new key — so a kept one is never stale; the database is read only for a picture not kept (V530; the lead's ask, 2026-11-27).
/// </summary>
public interface IBannerImageCache
{
    /// <summary>The picture kept under (<paramref name="id"/>, <paramref name="hashPrefix"/>), or null.</summary>
    BannerImage? Find(long id, string hashPrefix);

    /// <summary>Keeps <paramref name="image"/> under (<paramref name="id"/>, <paramref name="hashPrefix"/>), dropping the least recently used past the bounds.</summary>
    void Keep(long id, string hashPrefix, BannerImage image);
}

/// <summary>
/// <see cref="IBannerImageCache"/> bounded by <see cref="MostEntries"/> pictures and <see cref="MostBytes"/> bytes, the least recently used
/// dropped first. 10 banners of 2 MB at most are shown at a time (V530), so the bounds hold every shown picture with room for a replaced one.
/// </summary>
public sealed class BannerImageCache : IBannerImageCache
{
    /// <summary>Pictures kept at the most.</summary>
    public const int MostEntries = 16;

    /// <summary>Bytes kept at the most.</summary>
    public const long MostBytes = 32L * 1024 * 1024;

    private readonly Lock _lock = new();
    private readonly LinkedList<(long Id, string Hash, BannerImage Image)> _order = new();
    private readonly Dictionary<(long Id, string Hash), LinkedListNode<(long Id, string Hash, BannerImage Image)>> _byKey = [];
    private long _bytes;

    /// <summary>How many pictures are kept now.</summary>
    public int Count
    {
        get
        {
            lock (_lock)
            {
                return _byKey.Count;
            }
        }
    }

    /// <summary>How many bytes are kept now.</summary>
    public long Bytes
    {
        get
        {
            lock (_lock)
            {
                return _bytes;
            }
        }
    }

    /// <inheritdoc />
    public BannerImage? Find(long id, string hashPrefix)
    {
        lock (_lock)
        {
            if (!_byKey.TryGetValue((id, hashPrefix), out var node))
            {
                return null;
            }

            _order.Remove(node);
            _order.AddFirst(node);
            return node.Value.Image;
        }
    }

    /// <inheritdoc />
    public void Keep(long id, string hashPrefix, BannerImage image)
    {
        ArgumentNullException.ThrowIfNull(hashPrefix);
        ArgumentNullException.ThrowIfNull(image);
        if (image.Bytes.Length > MostBytes)
        {
            return;
        }

        lock (_lock)
        {
            if (_byKey.TryGetValue((id, hashPrefix), out var kept))
            {
                _order.Remove(kept);
                _byKey.Remove((id, hashPrefix));
                _bytes -= kept.Value.Image.Bytes.Length;
            }

            _byKey[(id, hashPrefix)] = _order.AddFirst((id, hashPrefix, image));
            _bytes += image.Bytes.Length;
            while (_byKey.Count > MostEntries || _bytes > MostBytes)
            {
                var last = _order.Last!;
                _order.RemoveLast();
                _byKey.Remove((last.Value.Id, last.Value.Hash));
                _bytes -= last.Value.Image.Bytes.Length;
            }
        }
    }
}
