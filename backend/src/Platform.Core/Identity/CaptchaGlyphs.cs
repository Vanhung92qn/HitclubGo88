namespace Platform.Core.Identity;

/// <summary>
/// One form a captcha can draw: its advance and its outline as polygons, in font units (y up). Each contour is x, y pairs; the
/// fill closes it and decides inside by the nonzero winding rule, as the font does.
/// </summary>
internal sealed record CaptchaGlyph(int Advance, short[][] Contours);

/// <summary>
/// The 54 forms of <see cref="CaptchaAlphabet"/>: digits 2-9, and each of its letters in upper and in lower case. The outlines are
/// DejaVu Sans's (CaptchaGlyphs.g.cs, written by tools/captcha/extract_glyphs.py; its license beside it, verbatim).
/// </summary>
internal static partial class CaptchaGlyphs
{
    public static CaptchaGlyph Of(char form) => All[form];

    public static bool Has(char form) => All.ContainsKey(form);

    public static int Count => All.Count;
}
