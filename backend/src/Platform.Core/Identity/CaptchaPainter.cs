namespace Platform.Core.Identity;

/// <summary>
/// The image of a captcha (docs/cong/go88/HOP-DONG-DANG-NHAP.md §2.7; option A2, the owner 2026-12-13): 200 × 50 on a
/// transparent background, the symbols as solid DejaVu Sans glyphs — each letter in upper or lower case, each symbol its own
/// colour, size, height and tilt — over one or two thin waves and scattered dots, as the owner's samples of the real Hitclub show.
/// Pure: the layout comes from <see cref="ICaptchaRandom"/>, and only IEEE arithmetic is used (no <see cref="Math.Sin"/>, whose last
/// bit differs between C runtimes), so a fixed source paints the same pixels on every machine.
/// <para>
/// The colour kind (<see cref="CaptchaPuzzle"/>) paints the same way with two differences: six narrower symbols instead of four, each in
/// the colour the puzzle gives it — from <see cref="Named"/>, brighter than the palette below, since the player has to name it — and
/// its waves and dots in grey, so nothing but a symbol carries a named colour.
/// </para>
/// </summary>
public static class CaptchaPainter
{
    public const int Width = 200;
    public const int Height = 50;

    /// <summary>Samples per pixel side when filling a glyph (4 × 4 per pixel): the edge's coverage becomes its alpha.</summary>
    private const int Supersample = 4;

    /// <summary>Glyphs are drawn this much narrower than the font, so four large ones fit 200 pixels.</summary>
    private const double Condense = 0.82;

    private const int Dots = 170;

    private const double Tau = 2 * Math.PI;

    /// <summary>Dark, saturated colours: each reads on the white of the owner's samples and on the popup's dark brown alike.</summary>
    private static readonly Colour[] Palette =
    [
        new(0.13, 0.55, 0.20), new(0.16, 0.55, 0.62), new(0.18, 0.25, 0.75), new(0.55, 0.15, 0.62), new(0.55, 0.30, 0.20),
        new(0.55, 0.55, 0.12), new(0.70, 0.18, 0.18), new(0.10, 0.45, 0.40), new(0.35, 0.20, 0.70),
    ];

    /// <summary>The ink of the colour kind: brighter than <see cref="Palette"/>, because the player must put a name to it.</summary>
    private static readonly Dictionary<CaptchaColour, Colour> Named = new()
    {
        [CaptchaColour.Red] = new(0.85, 0.12, 0.12),
        [CaptchaColour.Green] = new(0.10, 0.65, 0.18),
        [CaptchaColour.Blue] = new(0.15, 0.40, 0.95),
        [CaptchaColour.Purple] = new(0.65, 0.20, 0.80),
    };

    /// <summary>The waves and dots of the colour kind: grey, so only a symbol carries a colour the label can name.</summary>
    private static readonly Colour Grey = new(0.42, 0.42, 0.42);

    /// <summary>The PNG of the plain kind of <paramref name="answer"/> (in <see cref="CaptchaAlphabet"/>'s folded form).</summary>
    public static byte[] Png(string answer, ICaptchaRandom random) => Png(CaptchaPuzzle.Plain(answer), random);

    /// <summary>The PNG of <paramref name="puzzle"/>'s image.</summary>
    public static byte[] Png(CaptchaPuzzle puzzle, ICaptchaRandom random) =>
        PngEncoder.EncodeRgba(Width, Height, PaintRgba(puzzle, random));

    /// <summary>The straight RGBA pixels of the plain kind of <paramref name="answer"/>, row by row.</summary>
    public static byte[] PaintRgba(string answer, ICaptchaRandom random) => PaintRgba(CaptchaPuzzle.Plain(answer), random);

    /// <summary>The straight RGBA pixels of <paramref name="puzzle"/>'s image, row by row.</summary>
    public static byte[] PaintRgba(CaptchaPuzzle puzzle, ICaptchaRandom random)
    {
        ArgumentNullException.ThrowIfNull(puzzle);
        ArgumentNullException.ThrowIfNull(random);
        var drawn = puzzle.Drawn;
        var canvas = new double[Width * Height * 4];
        for (var i = 0; i < drawn.Length; i++)
        {
            DrawSymbol(canvas, i, drawn[i], random, drawn.Length, puzzle.Colours.Count == 0 ? null : Named[puzzle.Colours[i]]);
        }

        var noise = puzzle.Ask is null ? (Colour?)null : Grey;
        var waves = 1 + random.NextBelow(2);
        for (var w = 0; w < waves; w++)
        {
            DrawWave(canvas, random, noise);
        }

        for (var d = 0; d < Dots; d++)
        {
            var colour = noise ?? Palette[random.NextBelow(Palette.Length)];
            var x = random.NextBelow(Width);
            var y = random.NextBelow(Height);
            Blend(canvas, x, y, colour, 0.55 + random.NextUnit() * 0.45);
        }

        var rgba = new byte[canvas.Length];
        for (var i = 0; i < canvas.Length; i += 4)
        {
            var alpha = ToByte(canvas[i + 3]);
            if (alpha == 0)
            {
                // A pixel that rounds to transparent keeps no colour.
                continue;
            }

            rgba[i] = ToByte(canvas[i]);
            rgba[i + 1] = ToByte(canvas[i + 1]);
            rgba[i + 2] = ToByte(canvas[i + 2]);
            rgba[i + 3] = alpha;
        }

        return rgba;
    }

    /// <param name="count">How many symbols share the 200 pixels: four of the plain kind, six of the colour kind, drawn narrower.</param>
    /// <param name="ink">The colour the puzzle gives this symbol, or null to draw one from <see cref="Palette"/>.</param>
    private static void DrawSymbol(double[] canvas, int index, char symbol, ICaptchaRandom random, int count, Colour? ink)
    {
        var wide = count <= CaptchaAlphabet.Length;
        var form = char.IsAsciiLetterLower(symbol) && random.NextBelow(2) == 0 ? char.ToUpperInvariant(symbol) : symbol;
        var glyph = CaptchaGlyphs.Of(form);
        var size = wide ? 40 + random.NextUnit() * 16 : 30 + random.NextUnit() * 12;
        var left = wide ? 12 + index * 46 + (random.NextUnit() - 0.5) * 8 : 7 + index * 32 + (random.NextUnit() - 0.5) * 6;
        var baseline = 39 + random.NextUnit() * 4;
        var angle = (random.NextUnit() - 0.5) * 0.45;
        var colour = ink ?? Palette[random.NextBelow(Palette.Length)];

        // Scaled (y down), condensed, then turned by the angle about a point near the glyph's middle.
        var scale = size / CaptchaGlyphs.UnitsPerEm;
        var cx = left + glyph.Advance * scale * Condense / 2;
        var cy = baseline - size * 0.35;
        var sin = Sine(angle);
        var cos = Sine(angle + Math.PI / 2);
        var polygons = new (double X, double Y)[glyph.Contours.Length][];
        for (var c = 0; c < glyph.Contours.Length; c++)
        {
            var points = glyph.Contours[c];
            var polygon = new (double X, double Y)[points.Length / 2];
            for (var p = 0; p < polygon.Length; p++)
            {
                var x = left + points[2 * p] * scale * Condense - cx;
                var y = baseline - points[(2 * p) + 1] * scale - cy;
                polygon[p] = (cx + (x * cos) - (y * sin), cy + (x * sin) + (y * cos));
            }

            polygons[c] = polygon;
        }

        Fill(canvas, ShiftInside(polygons), colour);
    }

    /// <summary>
    /// The glyph moved, not resized, so that it lies a pixel inside the frame: a tall capital or a descender at the edge of its
    /// random place would be cut. Centred on an axis it cannot fit.
    /// </summary>
    private static (double X, double Y)[][] ShiftInside((double X, double Y)[][] polygons)
    {
        const double margin = 1;
        var points = polygons.SelectMany(p => p).ToList();
        if (points.Count == 0)
        {
            return polygons;
        }

        var dx = Shift(points.Min(p => p.X), points.Max(p => p.X), Width);
        var dy = Shift(points.Min(p => p.Y), points.Max(p => p.Y), Height);
        if (dx == 0 && dy == 0)
        {
            return polygons;
        }

        return [.. polygons.Select(polygon => polygon.Select(p => (p.X + dx, p.Y + dy)).ToArray())];

        static double Shift(double low, double high, int size) =>
            high - low > size - (2 * margin) ? ((size - high - low) / 2)
            : low < margin ? margin - low
            : high > size - margin ? size - margin - high
            : 0;
    }

    /// <summary>Fills the polygons by the nonzero winding rule, sampling each pixel 4 × 4; the share of samples inside is the alpha.</summary>
    private static void Fill(double[] canvas, (double X, double Y)[][] polygons, Colour colour)
    {
        var edges = new List<(double X0, double Y0, double X1, double Y1)>();
        var top = double.MaxValue;
        var bottom = double.MinValue;
        foreach (var polygon in polygons)
        {
            for (var k = 0; k < polygon.Length; k++)
            {
                var a = polygon[k];
                var b = polygon[(k + 1) % polygon.Length];
                if (a.Y != b.Y)
                {
                    edges.Add((a.X, a.Y, b.X, b.Y));
                    top = Math.Min(top, Math.Min(a.Y, b.Y));
                    bottom = Math.Max(bottom, Math.Max(a.Y, b.Y));
                }
            }
        }

        if (edges.Count == 0)
        {
            return;
        }

        var coverage = new double[Width * Height];
        var crossings = new List<(double X, int Direction)>();
        var firstRow = Math.Max(0, (int)Math.Floor(top * Supersample));
        var lastRow = Math.Min((Height * Supersample) - 1, (int)Math.Ceiling(bottom * Supersample));
        for (var sy = firstRow; sy <= lastRow; sy++)
        {
            var y = (sy + 0.5) / Supersample;
            crossings.Clear();
            foreach (var (x0, y0, x1, y1) in edges)
            {
                if ((y >= y0 && y < y1) || (y >= y1 && y < y0))
                {
                    crossings.Add((x0 + ((y - y0) / (y1 - y0) * (x1 - x0)), y1 > y0 ? 1 : -1));
                }
            }

            crossings.Sort((p, q) => p.X.CompareTo(q.X));
            var row = sy / Supersample * Width;
            var winding = 0;
            for (var k = 0; k < crossings.Count - 1; k++)
            {
                winding += crossings[k].Direction;
                if (winding == 0)
                {
                    continue;
                }

                var to = crossings[k + 1].X;
                for (var sx = Math.Max(0, (int)Math.Ceiling((crossings[k].X * Supersample) - 0.5)); sx < Width * Supersample; sx++)
                {
                    if ((sx + 0.5) / Supersample >= to)
                    {
                        break;
                    }

                    coverage[row + (sx / Supersample)] += 1.0 / (Supersample * Supersample);
                }
            }
        }

        for (var i = 0; i < coverage.Length; i++)
        {
            if (coverage[i] > 0)
            {
                Blend(canvas, i % Width, i / Width, colour, Math.Min(1, coverage[i]));
            }
        }
    }

    /// <summary>A thin sine wave across the image: each pixel takes the most a pen of radius 0.6 covers it, once.</summary>
    private static void DrawWave(double[] canvas, ICaptchaRandom random, Colour? ink)
    {
        var colour = ink ?? Palette[random.NextBelow(Palette.Length)];
        var middle = 22 + random.NextUnit() * 16;
        var amplitude = 3 + random.NextUnit() * 6;
        var length = 120 + random.NextUnit() * 140;
        var phase = random.NextUnit() * Tau;
        const double radius = 0.6;

        var cover = new double[Width * Height];
        for (var step = 0; step < Width * 4; step++)
        {
            var px = step / 4.0;
            var py = middle + (amplitude * Sine((Tau * px / length) + phase));
            for (var y = (int)Math.Floor(py - radius - 1); y <= (int)Math.Ceiling(py + radius + 1); y++)
            {
                for (var x = (int)Math.Floor(px - radius - 1); x <= (int)Math.Ceiling(px + radius + 1); x++)
                {
                    if (x < 0 || y < 0 || x >= Width || y >= Height)
                    {
                        continue;
                    }

                    var dx = x + 0.5 - px;
                    var dy = y + 0.5 - py;
                    var share = Math.Clamp(radius + 0.5 - Math.Sqrt((dx * dx) + (dy * dy)), 0, 1);
                    cover[(y * Width) + x] = Math.Max(cover[(y * Width) + x], share);
                }
            }
        }

        for (var i = 0; i < cover.Length; i++)
        {
            if (cover[i] > 0)
            {
                Blend(canvas, i % Width, i / Width, colour, 0.8 * cover[i]);
            }
        }
    }

    private static byte ToByte(double value) => (byte)Math.Round(Math.Clamp(value, 0, 1) * 255);

    /// <summary>Paints <paramref name="colour"/> at <paramref name="alpha"/> over the pixel (straight alpha, "over").</summary>
    private static void Blend(double[] canvas, int x, int y, Colour colour, double alpha)
    {
        var i = ((y * Width) + x) * 4;
        var below = canvas[i + 3];
        var outAlpha = alpha + (below * (1 - alpha));
        if (outAlpha <= 0)
        {
            return;
        }

        canvas[i] = ((colour.R * alpha) + (canvas[i] * below * (1 - alpha))) / outAlpha;
        canvas[i + 1] = ((colour.G * alpha) + (canvas[i + 1] * below * (1 - alpha))) / outAlpha;
        canvas[i + 2] = ((colour.B * alpha) + (canvas[i + 2] * below * (1 - alpha))) / outAlpha;
        canvas[i + 3] = outAlpha;
    }

    /// <summary>
    /// sin x by IEEE arithmetic alone: x brought into [-π/2, π/2], then its Taylor series to x^17 (error under 1e-11 there). The
    /// same bits on every machine, which <see cref="Math.Sin"/> does not promise.
    /// </summary>
    private static double Sine(double x)
    {
        x -= Tau * Math.Round(x / Tau);
        if (x > Math.PI / 2)
        {
            x = Math.PI - x;
        }
        else if (x < -Math.PI / 2)
        {
            x = -Math.PI - x;
        }

        var square = x * x;
        var term = x;
        var sum = x;
        for (var n = 1; n <= 8; n++)
        {
            term *= -square / ((2 * n) * ((2 * n) + 1));
            sum += term;
        }

        return sum;
    }

    private readonly record struct Colour(double R, double G, double B);
}
