using System.Globalization;
using System.Text;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games.TaiXiu;
using Platform.Protocol.TaiXiu;
using Platform.Protocol.TaiXiu.Classic;

namespace Platform.GameHost.Games.TaiXiu;

/// <summary>
/// CHAT 1011, [6,"MiniGame","taixiuPlugin",{cmd:1011,mgs}] (TaiXiuChatView.ts:155-165): the line is written, and the
/// narrator tells it to the zones watching — no more than four lines a second, the oldest waiting line first
/// (<see cref="LiveChat"/>) — and to its writer's own in every case: the client shows nothing of its own until it comes back.
/// Nothing answers a line written. A line the client's chat box could not show as one line of text — with nothing visible
/// in it, with a line break or another control character, with marks piled on one letter or a control that turns the
/// text around — is dropped without a word (<see cref="Showable"/>): the client's own input box, one line of 50
/// characters, sends none of them by typing (review P5.6, N-8). A tab is the exception: the box keeps a pasted one, and
/// it is written as a space.
/// </summary>
internal sealed class TaiXiuChatCommand(ITaiXiuChat chat, DatabaseWork database, ITaiXiuWire wire) : IZoneCommandHandler, IZoneCommandRefusal
{
    /// <summary>The client's input box takes 50 characters (prefab mini_game_node); game.chat_message holds as many.</summary>
    public const int MaxLength = 50;

    // The two separators that break a line without being control characters. Written as numbers, like the fillers below:
    // the characters themselves do not show in a source file.
    private const int LineSeparator = 0x2028;
    private const int ParagraphSeparator = 0x2029;

    // Characters that show as nothing although their category says letter or symbol: Hangul's fillers — its leading and
    // vowel fillers, the filler itself and its half-width form (the four are default-ignorable too) — and the blank
    // Braille pattern, which is not.
    private const int HangulChoseongFiller = 0x115F;
    private const int HangulJungseongFiller = 0x1160;
    private const int HangulFiller = 0x3164;
    private const int HalfwidthHangulFiller = 0xFFA0;
    private const int BraillePatternBlank = 0x2800;

    // The controls that turn the direction of the text after them: the embeddings and overrides (LRE, RLE, PDF, LRO, RLO)
    // and the isolates (LRI, RLI, FSI, PDI). Each chat row is one label: an override reverses the row's text after the
    // writer's name.
    private const int FirstBidiEmbedding = 0x202A;
    private const int LastBidiOverride = 0x202E;
    private const int FirstBidiIsolate = 0x2066;
    private const int LastBidiIsolate = 0x2069;

    /// <summary>
    /// Combining marks that may follow one another. Vietnamese written decomposed needs two (ệ is e, the dot below, the
    /// circumflex); an emoji keycap two; a fourth in a row is a pile on one letter, which a label draws over the rows
    /// above and below it.
    /// </summary>
    public const int MaxMarksInARow = 3;

    /// <summary>
    /// Unicode's Default_Ignorable_Code_Point: the code points a renderer shows as NOTHING when it does not act on them —
    /// the soft hyphen, the zero-width spaces and joiners, the variation selectors, the tags, Hangul's fillers, and the
    /// ranges reserved for more of their kind. Typed from DerivedCoreProperties-16.0.0.txt (Unicode 16.0.0), the ranges
    /// that touch merged: 4,174 code points. .NET has no table of this property (its tables know a code point's category,
    /// and these are of five categories, letters among them): a Unicode version that adds to the property adds here.
    /// </summary>
    internal static readonly (int First, int Last)[] DefaultIgnorable =
    [
        (0x00AD, 0x00AD), (0x034F, 0x034F), (0x061C, 0x061C), (0x115F, 0x1160), (0x17B4, 0x17B5), (0x180B, 0x180F),
        (0x200B, 0x200F), (0x202A, 0x202E), (0x2060, 0x206F), (0x3164, 0x3164), (0xFE00, 0xFE0F), (0xFEFF, 0xFEFF),
        (0xFFA0, 0xFFA0), (0xFFF0, 0xFFF8), (0x1BCA0, 0x1BCA3), (0x1D173, 0x1D17A), (0xE0000, 0xE0FFF),
    ];

    public async Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken)
    {
        // The client never sends an empty line (TaiXiuChatView.ts:156), and its box cannot type a line break: a line that
        // is blank, or that would not show as one line, is dropped without a word.
        if (!FrameValues.TryText(request.Body["mgs"], out var written) || Line(written) is not { } line)
        {
            return null;
        }

        if (line.Length > MaxLength)
        {
            return request.Reply(wire.Error(TaiXiuMessages.ChatTooLong));
        }

        try
        {
            await database.BoundedAsync(
                async token =>
                {
                    await chat.PostAsync(request.Session!.PlayerId, line, token);
                    return true;
                },
                cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            TaiXiuLog.QueryFailed(request.Logger, TaiXiuClassicWire.Chat, ex);
            return request.Reply(wire.Error(TaiXiuMessages.Busy));
        }

        return null;
    }

    /// <summary>
    /// The line as it is stored and told, or null when it is dropped. A tab becomes a space: a single-line input box strips
    /// the line breaks of a pasted text and keeps its tabs, and a line dropped for one emptied the player's box, spent its
    /// chat budget and said nothing (review P5.6 round 2, NR-5). Its length does not change.
    /// </summary>
    internal static string? Line(string written)
    {
        var line = written.Replace('\t', ' ');
        return Showable(line) ? line : null;
    }

    /// <summary>
    /// Whether the client's chat box shows <paramref name="line"/> as one line of text. Read by code point: a character
    /// above U+FFFF is two UTF-16 units, neither of them one.
    /// <list type="bullet">
    /// <item>Not with a control character in it — a line break grows the item (its label wraps and resizes: one line of 49
    /// breaks blanked every player's chat box), a NUL is refused by PostgreSQL — nor a line or paragraph separator.</item>
    /// <item>Not without at least ONE VISIBLE code point: a letter, a number, punctuation or a symbol that is not
    /// default-ignorable (<see cref="DefaultIgnorable"/>) and not a filler. White space, format characters, marks with
    /// nothing under them, private-use and unassigned code points do not make a line: it was stored, told to the room and
    /// kept in the history as a name followed by nothing (round 2, NR-5; a variation selector alone, U+FE0F, is on every
    /// emoji keyboard — the narrator's second batch, N2R-6). Inside a line that shows they pass: a joiner makes an emoji
    /// or a Vietnamese syllable.</item>
    /// <item>Not with more than <see cref="MaxMarksInARow"/> combining marks in a row — a default-ignorable between two
    /// marks does not end the row: a renderer skips it.</item>
    /// <item>Not with a control that turns the direction of the text.</item>
    /// </list>
    /// </summary>
    internal static bool Showable(string line)
    {
        var visible = false;
        var marks = 0;
        foreach (var rune in line.EnumerateRunes())
        {
            var code = rune.Value;
            if (Rune.IsControl(rune) || code is LineSeparator or ParagraphSeparator || IsBidiControl(code))
            {
                return false;
            }

            var ignorable = IsDefaultIgnorable(code);
            switch (Rune.GetUnicodeCategory(rune))
            {
                case UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark or UnicodeCategory.EnclosingMark:
                    if (++marks > MaxMarksInARow)
                    {
                        return false;
                    }

                    break;
                case UnicodeCategory.UppercaseLetter or UnicodeCategory.LowercaseLetter or UnicodeCategory.TitlecaseLetter
                    or UnicodeCategory.ModifierLetter or UnicodeCategory.OtherLetter
                    or UnicodeCategory.DecimalDigitNumber or UnicodeCategory.LetterNumber or UnicodeCategory.OtherNumber
                    or UnicodeCategory.ConnectorPunctuation or UnicodeCategory.DashPunctuation or UnicodeCategory.OpenPunctuation
                    or UnicodeCategory.ClosePunctuation or UnicodeCategory.InitialQuotePunctuation
                    or UnicodeCategory.FinalQuotePunctuation or UnicodeCategory.OtherPunctuation
                    or UnicodeCategory.MathSymbol or UnicodeCategory.CurrencySymbol or UnicodeCategory.ModifierSymbol
                    or UnicodeCategory.OtherSymbol when !ignorable:
                    visible |= !IsFiller(code);
                    marks = 0;
                    break;
                default:
                    if (!ignorable)
                    {
                        marks = 0;
                    }

                    break;
            }
        }

        return visible;
    }

    private static bool IsFiller(int codePoint) =>
        codePoint is HangulChoseongFiller or HangulJungseongFiller or HangulFiller or HalfwidthHangulFiller or BraillePatternBlank;

    private static bool IsBidiControl(int codePoint) =>
        codePoint is (>= FirstBidiEmbedding and <= LastBidiOverride) or (>= FirstBidiIsolate and <= LastBidiIsolate);

    private static bool IsDefaultIgnorable(int codePoint)
    {
        foreach (var (first, last) in DefaultIgnorable)
        {
            if (codePoint <= last)
            {
                return codePoint >= first;
            }
        }

        return false;
    }

    /// <summary>Too fast (E8-g) over the budget; a zone not logged in has nobody to name, and its line is dropped.</summary>
    public Closing? Refuse(ZoneRequest request, Unserved why) =>
        why == Unserved.OverBudget ? request.Reply(wire.Error(TaiXiuMessages.ChatTooFast)) : null;
}
