using System.Security.Cryptography;

namespace Platform.Core.Identity;

/// <summary>
/// A colour the label can name. The words are the player's (<see cref="CaptchaPuzzle.Message"/>), so two colours of one image must never
/// be told apart by a shade: "xanh" alone is both green and blue in Vietnamese, which is why <see cref="CaptchaPuzzle.Pairs"/> never puts
/// <see cref="Green"/> beside <see cref="Blue"/>, nor <see cref="Red"/> beside <see cref="Purple"/>.
/// </summary>
public enum CaptchaColour
{
    Red = 1,
    Green = 2,
    Blue = 3,
    Purple = 4,
}

/// <summary>
/// What one captcha asks of the player (docs/cong/go88/HOP-DONG-DANG-NHAP.md §2.7). Two kinds, as the owner's shots of the real site show
/// (18/12, <c>dangky.png</c> and <c>login.png</c>):
/// <list type="bullet">
/// <item>the PLAIN kind — four symbols, each in its own colour, and the label "Nhập các ký tự bên dưới": type all four;</item>
/// <item>the COLOUR kind — six symbols in two named colours, and the label "Hãy nhập các ký tự màu …": type only the two or three in the
/// colour named.</item>
/// </list>
/// The label is the server's text: the client shows <c>c.message</c> under the image, verbatim ([H] T024/CaptchaManager.ts:119 keeps it,
/// T024/Captcha.ts:42-46 puts it in <c>lbMessage</c>) — nothing of the colour is in the image but the ink, and <c>c.color</c> is read
/// nowhere in either client.
/// <para>
/// Which kind a captcha is, is drawn by the cryptographic generator against <see cref="CaptchaKinds.ColourShare"/>. Neither kind can be
/// answered without reading the image: the share picks a kind, never a way past (<see cref="CaptchaAlphabet.LeastTyped"/> symbols at the
/// very least, whatever the share).
/// </para>
/// </summary>
public sealed class CaptchaPuzzle
{
    /// <summary>Symbols drawn by the colour kind: the plain kind's four would leave too few of the other colour.</summary>
    public const int ColouredLength = 6;

    /// <summary>The fewest and the most symbols of the asked colour: never one (too easy), never all six (then the colour says nothing).</summary>
    public const int LeastAsked = 2;

    public const int MostAsked = 3;

    /// <summary>The label of the plain kind, as the real site's sign-up popup shows it (the owner's <c>dangky.png</c>, 18/12).</summary>
    public const string PlainMessage = "Nhập các ký tự bên dưới";

    /// <summary>The colour kind's label, before the colour's word (the real site's login popup: "Hãy nhập các ký tự màu xanh").</summary>
    public const string ColouredMessagePrefix = "Hãy nhập các ký tự màu ";

    /// <summary>
    /// The pairs of colours one image may hold. Never two that a hurried reader could take for each other: "xanh lá" beside "xanh dương"
    /// (both are spoken "xanh"), or "đỏ" beside "tím".
    /// </summary>
    private static readonly (CaptchaColour One, CaptchaColour Two)[] Pairs =
    [
        (CaptchaColour.Red, CaptchaColour.Green),
        (CaptchaColour.Red, CaptchaColour.Blue),
        (CaptchaColour.Purple, CaptchaColour.Green),
    ];

    private static readonly Dictionary<CaptchaColour, string> Words = new()
    {
        [CaptchaColour.Red] = "đỏ",
        [CaptchaColour.Green] = "xanh lá",
        [CaptchaColour.Blue] = "xanh dương",
        [CaptchaColour.Purple] = "tím",
    };

    private CaptchaPuzzle(string drawn, IReadOnlyList<CaptchaColour> colours, CaptchaColour? ask, string answer, string message)
    {
        Drawn = drawn;
        Colours = colours;
        Ask = ask;
        Answer = answer;
        Message = message;
    }

    /// <summary>The symbols painted, in order, in <see cref="CaptchaAlphabet"/>'s folded form.</summary>
    public string Drawn { get; }

    /// <summary>The colour of each symbol of <see cref="Drawn"/>, or empty for the plain kind (whose colours are the painter's own).</summary>
    public IReadOnlyList<CaptchaColour> Colours { get; }

    /// <summary>The colour the label names, or null for the plain kind.</summary>
    public CaptchaColour? Ask { get; }

    /// <summary>What the player must type: all of <see cref="Drawn"/>, or the symbols of the asked colour, left to right.</summary>
    public string Answer { get; }

    /// <summary>The label under the image (<c>c.message</c>).</summary>
    public string Message { get; }

    /// <summary>A new captcha of either kind, from the cryptographic generator.</summary>
    public static CaptchaPuzzle New(CaptchaKinds kinds)
    {
        ArgumentNullException.ThrowIfNull(kinds);
        return kinds.ColourShare > 0 && RandomNumberGenerator.GetInt32(100) < kinds.ColourShare
            ? NewColoured()
            : Plain(CaptchaAlphabet.NewAnswer());
    }

    /// <summary>The plain kind of <paramref name="drawn"/>: four symbols, every one of them typed.</summary>
    public static CaptchaPuzzle Plain(string drawn)
    {
        if (drawn is not { Length: CaptchaAlphabet.Length } || CaptchaAlphabet.Fold(drawn) != drawn)
        {
            throw new ArgumentException(
                $"The plain kind draws {CaptchaAlphabet.Length} symbols in their folded form (CaptchaAlphabet.Fold).", nameof(drawn));
        }

        return new CaptchaPuzzle(drawn, [], null, drawn, PlainMessage);
    }

    /// <summary>The colour kind: <paramref name="drawn"/> in <paramref name="colours"/>, of which the player types those in <paramref name="ask"/>.</summary>
    public static CaptchaPuzzle Coloured(string drawn, IReadOnlyList<CaptchaColour> colours, CaptchaColour ask)
    {
        ArgumentNullException.ThrowIfNull(colours);
        if (drawn is not { Length: ColouredLength } || !CaptchaAlphabet.AreSymbols(drawn))
        {
            throw new ArgumentException(
                $"The colour kind draws {ColouredLength} symbols of CaptchaAlphabet.Symbols.", nameof(drawn));
        }

        if (colours.Count != drawn.Length)
        {
            throw new ArgumentException("Every symbol drawn has a colour.", nameof(colours));
        }

        if (!Words.TryGetValue(ask, out var word) || colours.Any(colour => !Words.ContainsKey(colour)))
        {
            throw new ArgumentException("A colour of the image is one this captcha has a word for.", nameof(colours));
        }

        var asked = colours.Count(colour => colour == ask);
        if (asked is < LeastAsked or > MostAsked)
        {
            throw new ArgumentException($"The asked colour carries {LeastAsked} to {MostAsked} symbols.", nameof(colours));
        }

        if (colours.Distinct().Count() != 2)
        {
            throw new ArgumentException("The colour kind paints two colours, no more and no fewer.", nameof(colours));
        }

        var answer = new string([.. drawn.Where((_, index) => colours[index] == ask)]);
        return new CaptchaPuzzle(drawn, [.. colours], ask, answer, ColouredMessagePrefix + word);
    }

    /// <summary>The word the label uses for <paramref name="colour"/>.</summary>
    public static string Word(CaptchaColour colour) =>
        Words.TryGetValue(colour, out var word) ? word : throw new ArgumentOutOfRangeException(nameof(colour));

    private static CaptchaPuzzle NewColoured()
    {
        var drawn = new string(RandomNumberGenerator.GetItems<char>(CaptchaAlphabet.Symbols, ColouredLength));
        var (one, two) = Pairs[RandomNumberGenerator.GetInt32(Pairs.Length)];
        var ask = RandomNumberGenerator.GetInt32(2) == 0 ? one : two;
        var other = ask == one ? two : one;

        var places = new int[ColouredLength];
        for (var i = 0; i < places.Length; i++)
        {
            places[i] = i;
        }

        RandomNumberGenerator.Shuffle(places.AsSpan());
        var asked = LeastAsked + RandomNumberGenerator.GetInt32(MostAsked - LeastAsked + 1);
        var colours = new CaptchaColour[ColouredLength];
        Array.Fill(colours, other);
        for (var i = 0; i < asked; i++)
        {
            colours[places[i]] = ask;
        }

        return Coloured(drawn, colours, ask);
    }
}

/// <summary>
/// How often a new captcha is of the colour kind: a percentage, 0 to 100 (<c>Identity:CaptchaColourShare</c>, read once at startup, with
/// the other settings of identity — a host with a value outside that range dies there). 0 means the plain kind alone.
/// <para>
/// It holds this one number and nothing else, on purpose: the captcha's own code reads no setting (Platform.Architecture.Tests,
/// <c>GenerationBCaptchaTests</c>), so there is nothing here to turn the captcha off with — every share draws a captcha the player must
/// read and answer.
/// </para>
/// </summary>
public sealed class CaptchaKinds
{
    public CaptchaKinds(int colourShare)
    {
        if (colourShare is < 0 or > 100)
        {
            throw new ArgumentOutOfRangeException(nameof(colourShare), colourShare, "The colour captcha's share is a percentage, 0 to 100.");
        }

        ColourShare = colourShare;
    }

    /// <summary>Of a hundred captchas, how many are of the colour kind.</summary>
    public int ColourShare { get; }
}
