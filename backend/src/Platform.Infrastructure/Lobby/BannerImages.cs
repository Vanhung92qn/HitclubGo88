using System.Buffers.Binary;

namespace Platform.Infrastructure.Lobby;

/// <summary>A banner picture's kind, as game.lobby_banner.image_type stores it (V530).</summary>
public enum BannerImageType : short
{
    Png = 1,
    Jpeg = 2,
}

/// <summary>What a banner picture's bytes are: its kind and size in pixels.</summary>
public sealed record BannerPicture(BannerImageType Type, int Width, int Height)
{
    /// <summary>The picture's media type, as it is served.</summary>
    public string MediaType => MediaTypeOf(Type);

    /// <summary>The media type of <paramref name="type"/>.</summary>
    public static string MediaTypeOf(BannerImageType type) => type == BannerImageType.Png ? "image/png" : "image/jpeg";
}

/// <summary>
/// The ONE rule for a banner picture (V530; the owner 2026-11-27): PNG or JPEG by their own bytes, at most <see cref="MostBytes"/>, each side
/// <see cref="LeastSide"/>..<see cref="MostSide"/> — read from the header, never from a name or a claimed type, with no image library. The
/// table's CHECKs say the same of the size and the magic bytes; the sides are read here only.
/// </summary>
/// <remarks>
/// The lobby draws a banner in a frame whose sprite is CUSTOM-sized (Sprite _sizeMode 0): any picture is STRETCHED to it. A picture off
/// <see cref="FrameWidth"/>:<see cref="FrameHeight"/> by more than <see cref="FramePercent"/> % is still taken (the owner, Q2), the page
/// warns; <see cref="SuggestedWidth"/> × <see cref="SuggestedHeight"/> is the frame at twice its points. Every phone that opens the lobby
/// downloads every banner once: past <see cref="HeavyBytes"/> the page warns.
/// </remarks>
public static class BannerImages
{
    /// <summary>The hard ceiling of one picture, as ck_lobby_banner_size.</summary>
    public const int MostBytes = 2 * 1024 * 1024;

    /// <summary>Past this the page warns that phones load it slowly.</summary>
    public const int HeavyBytes = 500 * 1024;

    /// <summary>A side's least and most pixels, as ck_lobby_banner_sides.</summary>
    public const int LeastSide = 100;

    public const int MostSide = 2048;

    /// <summary>
    /// The lobby's banner frame, in points: the generation-B clients' (V831) — the five <c>page_N</c> nodes of their lobby prefab's Banner
    /// node (<c>_frompack/NewLobby.prefab</c>), 253 × 399 in Hitclub and 254 × 396 in Go88, so this one frame is within
    /// <see cref="FramePercent"/> % of both. Sunwin's lobby, whose banners this line does not serve, draws 258 × 423.
    /// </summary>
    public const int FrameWidth = 254;

    public const int FrameHeight = 397;

    /// <summary>The size the page suggests: the frame at twice its points.</summary>
    public const int SuggestedWidth = 508;

    public const int SuggestedHeight = 794;

    /// <summary>How far the picture's proportions may stray from the frame's before the page warns, in percent.</summary>
    public const int FramePercent = 3;

    /// <summary>
    /// The event popup's picture, in points: the <c>content_event</c> node of both clients' quest popup
    /// (<c>_frompack/PopupEventsDaily.prefab</c>, 706 × 441 in each). Unlike a banner's, that sprite is sized RAW (Sprite
    /// <c>_sizeMode</c> 2), so the picture is NOT stretched: its own pixels are its size on screen, centred in the popup. A smaller one
    /// simply draws smaller; a larger one spills out of the popup, so <see cref="IsPastEventFrame"/> refuses it.
    /// </summary>
    public const int EventWidth = 706;

    /// <inheritdoc cref="EventWidth" />
    public const int EventHeight = 441;

    private static ReadOnlySpan<byte> PngSignature => [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    /// <summary>
    /// The picture <paramref name="bytes"/> are, or why they cannot be a banner: <c>empty</c>, <c>too_large</c>, <c>not_an_image</c> (neither
    /// PNG nor JPEG), <c>unreadable</c> (a header cut short or broken), <c>bad_size</c> (a side out of bounds).
    /// </summary>
    public static (BannerPicture? Picture, string? Refusal) Read(ReadOnlySpan<byte> bytes)
    {
        if (bytes.IsEmpty)
        {
            return (null, "empty");
        }

        if (bytes.Length > MostBytes)
        {
            return (null, "too_large");
        }

        BannerPicture? picture;
        if (bytes.StartsWith(PngSignature))
        {
            picture = ReadPng(bytes);
        }
        else if (bytes.Length >= 3 && bytes[0] == 0xFF && bytes[1] == 0xD8 && bytes[2] == 0xFF)
        {
            picture = ReadJpeg(bytes);
        }
        else
        {
            return (null, "not_an_image");
        }

        if (picture is null)
        {
            return (null, "unreadable");
        }

        return picture.Width is < LeastSide or > MostSide || picture.Height is < LeastSide or > MostSide ? (null, "bad_size") : (picture, null);
    }

    /// <summary>
    /// Whether a picture of <paramref name="width"/> × <paramref name="height"/> is larger than the event popup draws
    /// (<see cref="EventWidth"/> × <see cref="EventHeight"/>) in either direction, and so would spill out of it.
    /// </summary>
    public static bool IsPastEventFrame(int width, int height) => width > EventWidth || height > EventHeight;

    /// <summary>Whether a picture of <paramref name="width"/> × <paramref name="height"/> strays from the frame's proportions past <see cref="FramePercent"/> %.</summary>
    public static bool IsOffFrame(int width, int height) =>
        // |w/h − W/H| > P % of W/H (W × H the frame, P its percent), in integers: |w·H − h·W| · 100 > P · h·W.
        Math.Abs(((long)width * FrameHeight) - ((long)height * FrameWidth)) * 100 > (long)FramePercent * height * FrameWidth;

    // The IHDR chunk comes first, right after the signature: length 13, type, width, height (big-endian).
    private static BannerPicture? ReadPng(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length < 24 || BinaryPrimitives.ReadInt32BigEndian(bytes[8..12]) != 13 || !bytes[12..16].SequenceEqual("IHDR"u8))
        {
            return null;
        }

        var width = BinaryPrimitives.ReadInt32BigEndian(bytes[16..20]);
        var height = BinaryPrimitives.ReadInt32BigEndian(bytes[20..24]);
        return width > 0 && height > 0 ? new BannerPicture(BannerImageType.Png, width, height) : null;
    }

    // The markers after SOI up to the first frame header (SOF0..SOF15 but DHT C4, JPG C8, DAC CC): its height and width. Fill bytes (FF FF…),
    // markers without a length (TEM, RST0..7), and segments with one are walked; reaching the scan (SOS) or the end first is unreadable.
    private static BannerPicture? ReadJpeg(ReadOnlySpan<byte> bytes)
    {
        var at = 2;
        while (at < bytes.Length)
        {
            if (bytes[at] != 0xFF)
            {
                return null;
            }

            while (at < bytes.Length && bytes[at] == 0xFF)
            {
                at++;
            }

            if (at >= bytes.Length)
            {
                return null;
            }

            var marker = bytes[at++];
            if (marker == 0x01 || marker is >= 0xD0 and <= 0xD7)
            {
                continue;
            }

            if (marker is 0xD9 or 0xDA || at + 2 > bytes.Length)
            {
                return null;
            }

            var length = BinaryPrimitives.ReadUInt16BigEndian(bytes[at..(at + 2)]);
            if (length < 2 || at + length > bytes.Length)
            {
                return null;
            }

            if (marker is >= 0xC0 and <= 0xCF and not 0xC4 and not 0xC8 and not 0xCC)
            {
                if (length < 7)
                {
                    return null;
                }

                var height = BinaryPrimitives.ReadUInt16BigEndian(bytes[(at + 3)..(at + 5)]);
                var width = BinaryPrimitives.ReadUInt16BigEndian(bytes[(at + 5)..(at + 7)]);
                return width > 0 && height > 0 ? new BannerPicture(BannerImageType.Jpeg, width, height) : null;
            }

            at += length;
        }

        return null;
    }
}
