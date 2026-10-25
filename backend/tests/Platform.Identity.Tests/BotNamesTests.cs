using System.Globalization;
using Platform.Core.Identity;
using Platform.Infrastructure.Identity;

namespace Platform.Identity.Tests;

/// <summary>
/// Bot names that read like real players' (P7, owner's decision 2026-10-13). The targets are the old system's 722 organic
/// players, measured from aggregate statistics only (docs/NHAT-KY.md 2026-10-13), with the very classifier of that
/// measurement: a generator can be tuned toward them, and a change that brings back one formula — every name two syllables
/// and two or three random digits — fails here.
/// </summary>
public sealed class BotNamesTests
{
    private const int Sample = 50_000;

    /// <summary>How many organic players the old system measured, and how many of their names ended in digits.</summary>
    private const int OldPlayers = 722;
    private const int OldEndingInDigits = 309;

    // Measured on the old system's organic players (percent).
    private static readonly double[] LengthShare = [11.5, 14.8, 18.3, 17.0, 12.3, 10.4, 6.4, 4.0, 3.0, 2.2]; // 6..15 (15 holds 15+)
    private static readonly double[] TrailingShare = [57.2, 6.2, 13.4, 11.4, 8.6]; // a run of 0..4 digits; 5+ is 3.2

    private static readonly HashSet<string> Lucky =
        ["68", "86", "88", "99", "79", "39", "38", "66", "666", "888", "8888", "6868", "9999", "999", "1368", "6789", "8686", "777", "7777", "69", "96", "89", "98"];

    /// <summary>The old generator's syllables: a name of two of them and two or three digits was every bot's name.</summary>
    private static readonly string OldFormula =
        "^(an|bao|chau|cuong|dat|duc|dung|giang|hai|hieu|hoa|hoang|hung|huy|khoa|kien|lam|linh|loc|long|mai|minh|nam|nga|ngoc|nhung|" +
        "phong|phuc|quan|quang|son|tai|tam|thang|thanh|thao|trang|trung|tuan|tung|viet|vu|yen){2}[0-9]{2,3}$";

    [Fact]
    public void Every_pair_obeys_the_identity_rules_and_never_holds_a_reserved_word()
    {
        var random = new Random(1);
        for (var i = 0; i < 100_000; i++)
        {
            var (username, display) = BotNames.NewPair(random);

            Assert.True(IdentityRules.IsValidDisplayName(display), display);
            Assert.True(IdentityRules.IsValidUsername(username), username);
            Assert.NotEqual(username, display);
            Assert.False(BotNames.IsReserved(display), display);
            Assert.False(BotNames.IsReserved(username), username);
        }
    }

    [Fact]
    public void Display_names_are_as_long_as_real_players_names()
    {
        var names = Names(2);

        for (var length = 6; length <= 15; length++)
        {
            Near(LengthShare[length - 6], OldPlayers, Percent(names, name => name.Length == length), $"length {length}");
        }
    }

    [Fact]
    public void Most_names_end_without_a_digit_and_a_run_of_digits_is_as_long_as_real_players_runs()
    {
        var names = Names(3);

        for (var digits = 0; digits <= 4; digits++)
        {
            Near(TrailingShare[digits], OldPlayers, Percent(names, name => TrailingDigits(name).Length == digits), $"{digits} trailing digits");
        }

        Near(3.2, OldPlayers, Percent(names, name => TrailingDigits(name).Length >= 5), "5+ trailing digits");
    }

    [Fact]
    public void A_trailing_number_means_what_it_meant_to_real_players()
    {
        var numbers = Names(4).Select(TrailingDigits).Where(t => t.Length > 0).ToList();

        // Of the old names that ended in digits: one digit 14.6%, a birth year 8.4, a lucky number 12.6, a repeat 10.7,
        // a run 11.7, anything else 42.1.
        foreach (var (kind, measured) in new[] { ("single", 14.6), ("year", 8.4), ("lucky", 12.6), ("repeated", 10.7), ("run", 11.7), ("other", 42.1) })
        {
            Near(measured, OldEndingInDigits, Percent(numbers, t => KindOf(t) == kind), kind);
        }
    }

    [Fact]
    public void Digits_elsewhere_and_doubled_letters_are_as_common_as_with_real_players()
    {
        var names = Names(5);

        Near(52.5, OldPlayers, Percent(names, name => name.Any(char.IsAsciiDigit)), "a digit anywhere");
        Near(42.8, OldPlayers, Percent(names, name => char.IsAsciiDigit(name[^1])), "a digit at the end");
        Near(1.7, OldPlayers, Percent(names, name => char.IsAsciiDigit(name[0])), "a digit first");
        Near(17.7, OldPlayers, Percent(names, name => Repeats(name, 2, letters: true)), "a doubled letter");
        Near(7.9, OldPlayers, Percent(names, name => Repeats(name, 3, letters: false)), "a character three times");
    }

    [Fact]
    public void No_formula_shows_through()
    {
        var names = Names(6);
        var formula = new System.Text.RegularExpressions.Regex(OldFormula, System.Text.RegularExpressions.RegexOptions.CultureInvariant);

        // Real names fall into the old shape now and then (thanhlong88); a generator stuck in it would be all of them.
        Assert.True(Percent(names, name => formula.IsMatch(name)) < 3.0);
        // No stem and no beginning stands out: a player scrolling a list sees no family of names.
        var stems = names.GroupBy(name => name.TrimEnd("0123456789".ToCharArray())).Max(group => group.Count());
        Assert.True(100.0 * stems / names.Count < 1.5, $"one stem is {stems} of {names.Count} names");
        var prefixes = names.GroupBy(name => name[..4]).Max(group => group.Count());
        Assert.True(100.0 * prefixes / names.Count < 6.0, $"one 4-letter beginning is {prefixes} of {names.Count} names");
    }

    [Fact]
    public void A_gamblers_flavour_is_there_without_taking_over()
    {
        var names = Names(7);
        var phrases = BotNameWords.Gambler.Items;

        var share = Percent(names, name => phrases.Any(phrase => name.Contains(phrase, StringComparison.Ordinal)));

        Assert.InRange(share, 2.0, 12.0);
    }

    /// <summary>
    /// What a crowd of thousands wants is mostly different; a popular name wanted by about 1 in 1,000 (hoanganh, anhtuan) is
    /// natural — on a real site the first gets it and the rest change theirs (<see cref="BotNames.AfterTaken"/>). These are
    /// guards, not measurements: a hot spot such as an early draft's animal + "con" (12 words for 2.25% of all names, about 1
    /// in 450 each) breaks the cap, and a habit stuck on one output breaks the floor.
    /// </summary>
    [Fact]
    public void A_crowd_wants_mostly_different_names_and_no_name_stands_out()
    {
        var random = new Random(8);
        var names = Enumerable.Range(0, 20_000).Select(_ => BotNames.NewDisplayName(random)).ToList();

        var distinct = names.Distinct(StringComparer.Ordinal).Count();
        var groups = names.GroupBy(name => name).OrderByDescending(group => group.Count()).ToList();
        var most = string.Join(", ", groups.Take(10).Select(group => $"{group.Key}×{group.Count()}"));
        Assert.True(distinct >= 0.80 * names.Count, $"{distinct} distinct of {names.Count}; most wanted: {most}");
        Assert.True(groups[0].Count() <= names.Count / 800, $"most wanted: {most}");
    }

    [Fact]
    public void The_same_seed_gives_the_same_names()
    {
        var first = new Random(9);
        var second = new Random(9);

        for (var i = 0; i < 1_000; i++)
        {
            Assert.Equal(BotNames.NewPair(first), BotNames.NewPair(second));
        }
    }

    [Fact]
    public void A_taken_name_is_changed_the_way_a_person_changes_it()
    {
        var random = new Random(10);
        for (var i = 0; i < 1_000; i++)
        {
            var changed = BotNames.AfterTaken("hungdz", BotNames.DisplayNameMaxLength, random);

            Assert.NotNull(changed);
            Assert.NotEqual("hungdz", changed);
            // What a person does keeps the name they wanted: a digit or two, a letter again, vn/x/pro… after it.
            Assert.StartsWith("hungdz", changed, StringComparison.Ordinal);
            Assert.True(IdentityRules.IsValidDisplayName(changed), changed);
        }

        // Nothing can be added to a name already as long as a name goes: the caller picks a new one.
        Assert.Null(BotNames.AfterTaken("thanhhuongxinh9", BotNames.DisplayNameMaxLength, random));
    }

    [Fact]
    public void Every_word_a_name_is_made_of_is_lowercase_letters()
    {
        var lists = new[]
        {
            BotNameWords.MaleGiven, BotNameWords.FemaleGiven, BotNameWords.MaleCompound, BotNameWords.FemaleCompound,
            BotNameWords.Family, BotNameWords.MaleMiddle, BotNameWords.FemaleMiddle, BotNameWords.MaleKin, BotNameWords.FemaleKin,
            BotNameWords.Nickname, BotNameWords.Animal, BotNameWords.Descriptor, BotNameWords.Word, BotNameWords.Gambler,
            BotNameWords.GamblerToken, BotNameWords.Mood, BotNameWords.English, BotNameWords.EnglishPair, BotNameWords.Keyboard,
            BotNameWords.Star, BotNameWords.Crude, BotNameWords.CrudeAbout, BotNameWords.Filler,
        };

        var words = lists.SelectMany(list => list.Items).ToList();

        Assert.True(words.Count > 600, $"{words.Count} words");
        Assert.All(words, word => Assert.Matches("^[a-z]+$", word));
    }

    [Theory]
    [InlineData("botuan", true)] // bo + tuan: a nickname and a name can spell "bot"
    [InlineData("hungadmin", true)]
    [InlineData("cskhvip", true)]
    [InlineData("tuananh", false)]
    [InlineData("thanbai68", false)]
    public void A_reserved_word_is_caught_anywhere_in_a_name(string name, bool reserved)
    {
        Assert.Equal(reserved, BotNames.IsReserved(name));
    }

    private static List<string> Names(int seed)
    {
        var random = new Random(seed);
        return [.. Enumerable.Range(0, Sample).Select(_ => BotNames.NewDisplayName(random))];
    }

    /// <summary>
    /// Within the old measurement's own 95% band: a share p measured on n names is only known to ±2σ = 2·√(p(1−p)/n) — a
    /// generator inside it cannot be told apart from those players at that size.
    /// </summary>
    private static void Near(double measuredPercent, int measuredOn, double actualPercent, string what)
    {
        var p = measuredPercent / 100;
        var band = 200 * Math.Sqrt(p * (1 - p) / measuredOn);
        Assert.True(Math.Abs(actualPercent - measuredPercent) <= band, $"{what}: {actualPercent:F1}% against the old players' {measuredPercent}% ± {band:F1}");
    }

    private static double Percent(List<string> items, Func<string, bool> holds) => 100.0 * items.Count(holds) / items.Count;

    private static string TrailingDigits(string name)
    {
        var start = name.Length;
        while (start > 0 && char.IsAsciiDigit(name[start - 1]))
        {
            start--;
        }

        return name[start..];
    }

    /// <summary>A character said <paramref name="times"/> times in a row: letters only, or any character.</summary>
    private static bool Repeats(string name, int times, bool letters)
    {
        for (var i = 0; i + times <= name.Length; i++)
        {
            if ((!letters || char.IsAsciiLetter(name[i])) && name.AsSpan(i, times).TrimStart(name[i]).IsEmpty)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>What a trailing number means — the measurement's own classifier, in its order.</summary>
    private static string KindOf(string digits)
    {
        if (Lucky.Contains(digits))
        {
            return "lucky";
        }

        if (digits.Length >= 2 && digits.AsSpan().TrimStart(digits[0]).IsEmpty)
        {
            return "repeated";
        }

        if (digits.Length >= 3 && "0123456789".Contains(digits, StringComparison.Ordinal))
        {
            return "run";
        }

        var value = long.Parse(digits, CultureInfo.InvariantCulture);
        if ((digits.Length == 4 && value is >= 1960 and <= 2012) || (digits.Length == 2 && (value >= 60 || value <= 12)))
        {
            return "year";
        }

        return digits.Length == 1 ? "single" : "other";
    }
}
