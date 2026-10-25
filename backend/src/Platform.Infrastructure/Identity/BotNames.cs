using System.Globalization;
using Platform.Core.Identity;

namespace Platform.Infrastructure.Identity;

/// <summary>
/// Names for bots that read like the names real players pick (P7, owner's decision 2026-10-13: the old generator made
/// every bot two syllables and two or three random digits — one formula a player could spot). Calibrated against the old
/// system's 722 organic players, from aggregate statistics only (docs/NHAT-KY.md 2026-10-13; no name was copied): how long
/// a name is, whether it ends in digits, how many and what they mean (a birth year, a lucky number, a repeat, a run…),
/// whether a digit sits elsewhere (9x, 2k), doubled letters. What a name is made of is a mix of the habits people name
/// themselves by — a given name, a full name, a kin word and a name, a nickname, a word worn with a name, a plain word, a
/// gambler's boast, a mood, English, a keyboard mash, a star, a little crudeness — weighted toward what the old players
/// used most: Vietnamese names and words.
/// <para>
/// Every name obeys the identity rules (<see cref="IdentityRules"/>): a display name is 6-15 and a username 6-20 lowercase
/// letters and digits, and the two differ. Pure: the caller's <see cref="Random"/> decides everything, so a seed gives the
/// same names. Names only — whether one is free is the database's to say; <see cref="AfterTaken"/> is what a person does
/// when theirs is not.
/// </para>
/// </summary>
public static class BotNames
{
    public const int DisplayNameMaxLength = 15;
    public const int UsernameMaxLength = 20;

    private const int MinLength = 6;

    /// <summary>A stem has this many letters at the least before its digits (a design choice, not a measurement).</summary>
    private const int MinStem = 2;

    /// <summary>Tries for a stem of the exact length wanted before a near one is padded the way a person pads it.</summary>
    private const int StemTries = 60;

    /// <summary>A display name's length, 6-15 (old players: 11.5% 14.8 18.3 17.0 12.3 10.4 6.4 4.0 3.0, and 2.2% at 15+).</summary>
    private static readonly Weighted<int> DisplayLength = new([
        (6, 115), (7, 148), (8, 183), (9, 170), (10, 123), (11, 104), (12, 64), (13, 40), (14, 30), (15, 22)]);

    /// <summary>The run of digits a name ends with (old players: none 57.2%, 1 6.2, 2 13.4, 3 11.4, 4 8.6, 5 1.2, 6 1.4, 7 0.3, 8 0.3).</summary>
    private static readonly Weighted<int> TrailingDigits = new([
        (0, 572), (1, 62), (2, 134), (3, 114), (4, 86), (5, 12), (6, 14), (7, 3), (8, 3)]);

    /// <summary>
    /// Of the names that do not end in a digit, those that carry one elsewhere — 9x, 8x, 2k, a digit between two parts —
    /// per mille (old players: 52.5% hold a digit, 42.8% end in one ⇒ 9.7% of all names, 17% of those ending in a letter).
    /// </summary>
    private const int EmbeddedDigitPerMille = 170;

    /// <summary>How often a stem's last letter is said twice (tuann, hungg); with the doubles names already have, 17.7%.</summary>
    private const int DoubleLastPerMille = 10;

    /// <summary>
    /// How often an ending is stretched the way people type it (anhhh, emmm) or given a laugh or a snore (kkk, zzz): with the
    /// repeated digits, the old players had a character three times in a row in 7.9% of names.
    /// </summary>
    private const int StretchPerMille = 40;

    /// <summary>The share of names drawn from men's names, per hundred — assumed: a gambling room skews male (not measured).</summary>
    private const int MalePercent = 72;

    private enum Habit
    {
        Given,
        FullName,
        Kin,
        Nickname,
        NameWithWord,
        PlainWord,
        Gambler,
        Mood,
        English,
        Keyboard,
        Star,
        Crude,
    }

    /// <summary>The habits a name is made by, per mille. The old players' names were mostly Vietnamese names and words.</summary>
    private static readonly Weighted<Habit> Habits = new([
        (Habit.Given, 250), (Habit.FullName, 80), (Habit.Kin, 90), (Habit.Nickname, 90), (Habit.NameWithWord, 120),
        (Habit.PlainWord, 80), (Habit.Gambler, 90), (Habit.Mood, 50), (Habit.English, 60), (Habit.Keyboard, 40),
        (Habit.Star, 30), (Habit.Crude, 20)]);

    // ---- what a trailing number means, by its length (old players, of names ending in digits: single 14.6%, year 8.4,
    // lucky 12.6, repeated 10.7, run 11.7, anything else 42.1) ----

    private static readonly Weighted<string> SingleDigit = new([
        ("1", 14), ("2", 10), ("3", 9), ("4", 5), ("5", 9), ("6", 10), ("7", 12), ("8", 12), ("9", 14), ("0", 5)]);

    private static readonly Weighted<string> LuckyTwo = new([
        ("68", 20), ("86", 18), ("88", 18), ("99", 16), ("79", 12), ("39", 8), ("38", 6), ("66", 8), ("69", 5),
        ("96", 5), ("89", 4), ("98", 4)]);

    private static readonly Weighted<string> LuckyThree = new([("666", 3), ("888", 4), ("999", 4), ("777", 2)]);

    private static readonly Weighted<string> LuckyFour = new([
        ("8888", 4), ("6868", 3), ("9999", 3), ("1368", 2), ("6789", 2), ("8686", 2), ("7777", 2)]);

    private static readonly string[] RepeatedTwo = ["11", "22", "33", "44", "55", "77", "00"];
    private static readonly string[] RepeatedThree = ["111", "222", "333", "444", "555", "000"];
    private static readonly string[] RepeatedFour = ["1111", "2222", "3333", "4444", "5555", "6666", "0000"];

    private static readonly Weighted<string> RunThree = new([
        ("123", 10), ("234", 2), ("345", 2), ("456", 2), ("567", 1), ("678", 1), ("789", 2), ("012", 1)]);

    private static readonly Weighted<string> RunFour = new([("1234", 8), ("2345", 1), ("3456", 1), ("4567", 1), ("5678", 1), ("0123", 1)]);

    private static readonly char[] DigitChars = ['0', '1', '2', '3', '4', '5', '6', '7', '8', '9'];

    private static readonly string[] RunLong = ["12345", "123456", "1234567", "12345678", "23456", "34567", "45678", "56789"];

    /// <summary>Words a name must not contain: they belong to the house and its staff, or say what a bot is.</summary>
    private static readonly string[] Reserved =
    [
        "admin", "cskh", "hotro", "support", "system", "staff", "dealer", "nhacai", "test", "guest", "demo", "bot", "user",
        "moderator", "quantri",
    ];

    /// <summary>A username and a display name for a new bot, as a person would choose the pair.</summary>
    public static (string Username, string DisplayName) NewPair(Random random)
    {
        ArgumentNullException.ThrowIfNull(random);
        var display = NewDisplayName(random);
        return (NewUsername(display, random), display);
    }

    /// <summary>A display name: what other players see.</summary>
    public static string NewDisplayName(Random random)
    {
        ArgumentNullException.ThrowIfNull(random);
        while (true)
        {
            var length = DisplayLength.Pick(random);
            var digits = TrailingDigits.Pick(random);
            if (length - digits < MinStem)
            {
                continue;
            }

            string name;
            if (digits == 0 && random.Next(1000) < EmbeddedDigitPerMille)
            {
                name = WithEmbeddedDigit(length, random);
            }
            else
            {
                var stem = Stem(length - digits, random);
                name = stem is null ? "" : stem + TrailingNumber(digits, random);
            }

            if (Acceptable(name, DisplayNameMaxLength))
            {
                return name;
            }
        }
    }

    /// <summary>
    /// A username for the display name: a login, never shown to other players. People most often reuse their name with a
    /// year or a few digits, or log in with their full or given name.
    /// </summary>
    public static string NewUsername(string displayName, Random random)
    {
        ArgumentNullException.ThrowIfNull(displayName);
        ArgumentNullException.ThrowIfNull(random);
        while (true)
        {
            var stem = displayName.TrimEnd(DigitChars);
            var candidate = random.Next(100) < 45 && stem.Length >= 3
                ? stem + LoginSuffix(random)
                : (random.Next(100) < 60 ? FullName(PickGender(random), random) : Given(PickGender(random), random))
                  + (random.Next(100) < 65 ? LoginSuffix(random) : "");
            if (Acceptable(candidate, UsernameMaxLength) && candidate != displayName)
            {
                return candidate;
            }
        }
    }

    /// <summary>
    /// What a person does when the name they want is taken: adds a digit or two, says the last letter twice, or tacks on
    /// "vn", "x", "pro"… Null when nothing of the kind fits within <paramref name="maxLength"/> — the caller picks anew.
    /// </summary>
    public static string? AfterTaken(string taken, int maxLength, Random random)
    {
        ArgumentNullException.ThrowIfNull(taken);
        ArgumentNullException.ThrowIfNull(random);
        for (var attempt = 0; attempt < 8; attempt++)
        {
            var roll = random.Next(100);
            var candidate = roll switch
            {
                < 45 => taken + SingleDigit.Pick(random),
                < 65 => taken + SingleDigit.Pick(random) + SingleDigit.Pick(random),
                < 85 => taken + taken[^1],
                _ => taken + BotNameWords.Filler.Pick(random),
            };
            if (candidate != taken && Acceptable(candidate, maxLength))
            {
                return candidate;
            }
        }

        return null;
    }

    /// <summary>Whether a name holds a word that belongs to the house, its staff, or says "bot".</summary>
    internal static bool IsReserved(string name)
    {
        foreach (var word in Reserved)
        {
            if (name.Contains(word, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    private static bool Acceptable(string name, int maxLength) =>
        name.Length >= MinLength && name.Length <= maxLength
        && (maxLength == DisplayNameMaxLength ? IdentityRules.IsValidDisplayName(name) : IdentityRules.IsValidUsername(name))
        && !IsReserved(name);

    /// <summary>
    /// A letters-only stem of exactly <paramref name="length"/>: drawn by habit until one fits; failing that, the nearest
    /// shorter one padded the way people pad a name (the last letter twice, "vn", "xx", "pro"…). Null if none can be had.
    /// </summary>
    private static string? Stem(int length, Random random, bool pad = true)
    {
        string? nearest = null;
        for (var attempt = 0; attempt < StemTries; attempt++)
        {
            var stem = Decorate(ByHabit(Habits.Pick(random), random), random);
            if (stem.Length == length)
            {
                return stem;
            }

            if (stem.Length < length && (nearest is null || stem.Length > nearest.Length))
            {
                nearest = stem;
            }
        }

        return nearest is null || !pad ? null : PadTo(nearest, length, random);
    }

    /// <summary>A nickname already said twice (bonbon, titi): said twice again, it is no nickname anyone uses.</summary>
    private static bool IsDoubled(string word) =>
        word.Length % 2 == 0 && word.AsSpan(0, word.Length / 2).SequenceEqual(word.AsSpan(word.Length / 2));

    private static string? PadTo(string stem, int length, Random random)
    {
        for (var attempt = 0; attempt < 12 && stem.Length < length; attempt++)
        {
            var missing = length - stem.Length;
            var doubled = stem.Length >= 2 && stem[^1] == stem[^2];
            var pad = !doubled && missing == 1 ? stem[^1..] : BotNameWords.Filler.Pick(random);
            if (pad.Length <= missing)
            {
                stem += pad;
            }
        }

        return stem.Length == length ? stem : null;
    }

    /// <summary>Now and then the last letter is said twice (tuann), or stretched further (anhhh) or followed by kkk/zzz.</summary>
    private static string Decorate(string stem, Random random)
    {
        if (stem.Length == 0 || !char.IsAsciiLetter(stem[^1]))
        {
            return stem;
        }

        var roll = random.Next(1000);
        if (roll < StretchPerMille)
        {
            return roll < StretchPerMille * 7 / 10 ? stem + stem[^1] + stem[^1] : stem + (random.Next(3) switch { 0 => "kkk", 1 => "zzz", _ => "xxx" });
        }

        return roll < StretchPerMille + DoubleLastPerMille ? stem + stem[^1] : stem;
    }

    /// <summary>9x, 8x or 2k worn after (or, now and then, before) a stem, or one digit between a stem and a short tail.</summary>
    private static string WithEmbeddedDigit(int length, Random random)
    {
        var roll = random.Next(100);
        if (roll < 80)
        {
            var era = random.Next(100) switch
            {
                < 45 => "9x",
                < 70 => "8x",
                < 80 => "7x",
                _ => "2k",
            };
            var stem = Stem(length - era.Length, random, pad: false);
            if (stem is null)
            {
                return "";
            }

            // Mostly after the name (hung9x); a quarter of these go first (9xhung) — 1.7% of the old names began with a digit.
            return roll < 60 ? stem + era : era + stem;
        }

        var tail = random.Next(100) switch
        {
            < 40 => "x",
            < 60 => "vn",
            < 80 => "dz",
            _ => "pro",
        };
        var head = Stem(length - 1 - tail.Length, random, pad: false);
        return head is null ? "" : head + SingleDigit.Pick(random) + tail;
    }

    private static string ByHabit(Habit habit, Random random)
    {
        var male = PickGender(random);
        return habit switch
        {
            Habit.Given => Given(male, random),
            Habit.FullName => FullName(male, random),
            Habit.Kin => Kin(male, random),
            Habit.Nickname => Nickname(random),
            Habit.NameWithWord => NameWithWord(male, random),
            Habit.PlainWord => PlainWord(random),
            Habit.Gambler => Gambler(male, random),
            Habit.Mood => Mood(male, random),
            Habit.English => English(male, random),
            Habit.Keyboard => Keyboard(random),
            Habit.Star => Star(random),
            Habit.Crude => Crude(male, random),
            _ => throw new ArgumentOutOfRangeException(nameof(habit), habit, null),
        };
    }

    /// <summary>True for a man's name.</summary>
    private static bool PickGender(Random random) => random.Next(100) < MalePercent;

    /// <summary>A given name: one syllable (tuan) or two (tuananh).</summary>
    private static string Given(bool male, Random random) => random.Next(100) < 60
        ? (male ? BotNameWords.MaleGiven : BotNameWords.FemaleGiven).Pick(random)
        : (male ? BotNameWords.MaleCompound : BotNameWords.FemaleCompound).Pick(random);

    /// <summary>A full name in one of the ways people write it: nguyentuan, nguyenvantuan, nvtuan, tuannguyen, tuannv.</summary>
    private static string FullName(bool male, Random random)
    {
        var family = BotNameWords.Family.Pick(random);
        var middle = (male ? BotNameWords.MaleMiddle : BotNameWords.FemaleMiddle).Pick(random);
        var given = (male ? BotNameWords.MaleGiven : BotNameWords.FemaleGiven).Pick(random);
        return random.Next(100) switch
        {
            < 35 => family + given,
            < 60 => family + middle + given,
            < 70 => family + (male ? BotNameWords.MaleCompound : BotNameWords.FemaleCompound).Pick(random),
            < 90 => string.Concat(family.AsSpan(0, 1), middle.AsSpan(0, 1), given),
            < 95 => given + family,
            _ => given + family[0] + middle[0],
        };
    }

    /// <summary>A kin word and a name or nickname: anhtuan, thangbin, chilan, bena.</summary>
    private static string Kin(bool male, Random random)
    {
        var kin = (male ? BotNameWords.MaleKin : BotNameWords.FemaleKin).Pick(random);
        var name = random.Next(100) < 55 ? (male ? BotNameWords.MaleGiven : BotNameWords.FemaleGiven).Pick(random) : BotNameWords.Nickname.Pick(random);
        return kin + name;
    }

    /// <summary>A home nickname: alone, said twice, with a kin word, or an animal with "con" (gacon).</summary>
    private static string Nickname(Random random)
    {
        var nickname = BotNameWords.Nickname.Pick(random);
        return random.Next(100) switch
        {
            < 45 => nickname,
            < 63 => IsDoubled(nickname) ? nickname : nickname + nickname,
            < 88 => (random.Next(2) == 0 ? "be" : "cu") + nickname,
            < 94 => BotNameWords.Animal.Pick(random) + "con",
            < 97 => BotNameWords.Animal.Pick(random) + BotNameWords.Descriptor.Pick(random),
            _ => BotNameWords.Animal.Pick(random) + nickname,
        };
    }

    /// <summary>A name or nickname worn with a word: hungdz, tuanbeo, kinghoang, binkute.</summary>
    private static string NameWithWord(bool male, Random random)
    {
        var name = random.Next(100) < 70 ? Given(male, random) : BotNameWords.Nickname.Pick(random);
        var word = BotNameWords.Descriptor.Pick(random);
        return random.Next(100) < 75 ? name + word : word + name;
    }

    /// <summary>A plain word, alone or worn with another or a name: camap, langtu, daigiavip, camaphung.</summary>
    private static string PlainWord(Random random)
    {
        var word = BotNameWords.Word.Pick(random);
        return random.Next(100) switch
        {
            < 55 => word,
            < 80 => word + BotNameWords.Descriptor.Pick(random),
            _ => word + Given(PickGender(random), random),
        };
    }

    /// <summary>A gambler's boast (thanbai, vebo, allin), or a name worn with a gambler's word (hungbac, locphat).</summary>
    private static string Gambler(bool male, Random random)
    {
        var roll = random.Next(100);
        if (roll < 35)
        {
            return BotNameWords.Gambler.Pick(random);
        }

        var name = (male ? BotNameWords.MaleGiven : BotNameWords.FemaleGiven).Pick(random);
        if (roll < 55)
        {
            return BotNameWords.Gambler.Pick(random) + name;
        }

        var token = BotNameWords.GamblerToken.Pick(random);
        return roll < 82 ? name + token : token + name;
    }

    /// <summary>A mood or a sweetheart (yeuem, codon), now and then with a name (nhoem + lan).</summary>
    private static string Mood(bool male, Random random)
    {
        var mood = BotNameWords.Mood.Pick(random);
        return random.Next(100) < 50 ? mood : mood + (male ? BotNameWords.FemaleGiven : BotNameWords.MaleGiven).Pick(random);
    }

    /// <summary>English: a word, a pair people wear (darkangel), mr/miss and a name, or a word with a name.</summary>
    private static string English(bool male, Random random)
    {
        var roll = random.Next(100);
        if (roll < 25)
        {
            return BotNameWords.English.Pick(random);
        }

        if (roll < 45)
        {
            return BotNameWords.EnglishPair.Pick(random);
        }

        var name = (male ? BotNameWords.MaleGiven : BotNameWords.FemaleGiven).Pick(random);
        if (roll < 70)
        {
            return (male ? "mr" : "miss") + name;
        }

        var word = BotNameWords.English.Pick(random);
        return roll < 85 ? word + name : name + word;
    }

    /// <summary>A keyboard mash or a laugh, now and then with a nickname or a name after it (hihibin, hahalan).</summary>
    private static string Keyboard(Random random)
    {
        var mash = BotNameWords.Keyboard.Pick(random);
        return random.Next(100) switch
        {
            < 70 => mash,
            < 85 => mash + BotNameWords.Nickname.Pick(random),
            _ => mash + Given(PickGender(random), random),
        };
    }

    /// <summary>A star or hero: alone, as a fan, or with "vn".</summary>
    private static string Star(Random random)
    {
        var star = BotNameWords.Star.Pick(random);
        return random.Next(100) switch
        {
            < 50 => star,
            < 75 => "fan" + star,
            _ => star + "vn",
        };
    }

    /// <summary>A name or a word with a crude word after it (hungvl, thuavl), now and then before (dmthua).</summary>
    private static string Crude(bool male, Random random)
    {
        var crude = BotNameWords.Crude.Pick(random);
        var roll = random.Next(100);
        if (roll < 45)
        {
            return (male ? BotNameWords.MaleGiven : BotNameWords.FemaleGiven).Pick(random) + crude;
        }

        var about = BotNameWords.CrudeAbout.Pick(random);
        return roll < 80 ? about + crude : crude + about;
    }

    /// <summary>A trailing number of <paramref name="digits"/> digits, meaning what such numbers meant to the old players.</summary>
    private static string TrailingNumber(int digits, Random random) => digits switch
    {
        0 => "",
        1 => SingleDigit.Pick(random),
        2 => random.Next(1000) switch
        {
            < 196 => YearTwo(random),
            < 433 => LuckyTwo.Pick(random),
            < 639 => RepeatedTwo[random.Next(RepeatedTwo.Length)],
            _ => OtherTwo(random),
        },
        3 => random.Next(1000) switch
        {
            < 73 => LuckyThree.Pick(random),
            < 195 => RepeatedThree[random.Next(RepeatedThree.Length)],
            < 439 => RunThree.Pick(random),
            _ => Other(3, random),
        },
        4 => random.Next(1000) switch
        {
            < 113 => BirthYear(random).ToString(CultureInfo.InvariantCulture),
            < 274 => LuckyFour.Pick(random),
            < 322 => RepeatedFour[random.Next(RepeatedFour.Length)],
            < 499 => RunFour.Pick(random),
            < 650 => DayAndMonth(random),
            _ => Other(4, random),
        },
        _ => random.Next(100) < 22 && Array.Find(RunLong, r => r.Length == digits) is { } run ? run : Other(digits, random),
    };

    /// <summary>A birth year a player of 18 to 50 might have, the eighties and nineties most of all.</summary>
    private static int BirthYear(Random random) => random.Next(100) switch
    {
        < 15 => random.Next(1975, 1985),
        < 85 => random.Next(1985, 2000),
        _ => random.Next(2000, 2008),
    };

    /// <summary>
    /// Two digits that are no year, no lucky number and no repeat (13-59 but 22, 33, 38, 39, 44, 55): jersey numbers,
    /// house numbers, a day of the month.
    /// </summary>
    private static string OtherTwo(Random random)
    {
        while (true)
        {
            var n = random.Next(13, 60);
            if (n is not (22 or 33 or 38 or 39 or 44 or 55))
            {
                return n.ToString(CultureInfo.InvariantCulture);
            }
        }
    }

    /// <summary>Two digits of a birth year — but none that reads as a lucky number or a repeat (88, 99, 77): those have their own share.</summary>
    private static string YearTwo(Random random)
    {
        while (true)
        {
            var year = BirthYear(random).ToString("D4", CultureInfo.InvariantCulture)[2..];
            if (!LuckyTwo.Contains(year) && Array.IndexOf(RepeatedTwo, year) < 0)
            {
                return year;
            }
        }
    }

    /// <summary>A birthday written ddmm (0312), never one that reads as a year (2001-2012).</summary>
    private static string DayAndMonth(Random random)
    {
        while (true)
        {
            var date = random.Next(1, 29).ToString("D2", CultureInfo.InvariantCulture) + random.Next(1, 13).ToString("D2", CultureInfo.InvariantCulture);
            if (int.Parse(date, CultureInfo.InvariantCulture) is < 1960 or > 2012)
            {
                return date;
            }
        }
    }

    /// <summary>Digits with no pattern a person would name — a phone fragment, a code — that are none of the kinds above.</summary>
    private static string Other(int digits, Random random)
    {
        while (true)
        {
            var chars = new char[digits];
            for (var i = 0; i < digits; i++)
            {
                chars[i] = (char)('0' + random.Next(10));
            }

            var number = new string(chars);
            var allSame = number.AsSpan().TrimStart(number[0]).IsEmpty;
            var year = digits == 4 && int.Parse(number, CultureInfo.InvariantCulture) is >= 1960 and <= 2012;
            if (!allSame && !year && !"0123456789".Contains(number, StringComparison.Ordinal)
                && !LuckyThree.Contains(number) && !LuckyFour.Contains(number))
            {
                return number;
            }
        }
    }

    /// <summary>What a person adds to a login name: a birth year, two digits of it, a lucky number, a few digits.</summary>
    private static string LoginSuffix(Random random) => random.Next(100) switch
    {
        < 40 => BirthYear(random).ToString(CultureInfo.InvariantCulture),
        < 65 => BirthYear(random).ToString("D4", CultureInfo.InvariantCulture)[2..],
        < 85 => LuckyTwo.Pick(random),
        _ => Other(random.Next(2, 5), random),
    };
}

/// <summary>An immutable weighted list: <see cref="Pick"/> draws an item with a chance proportional to its weight.</summary>
internal sealed class Weighted<T>
{
    private readonly T[] _items;
    private readonly int[] _cumulative;

    public Weighted(IReadOnlyList<(T Item, int Weight)> entries)
    {
        ArgumentNullException.ThrowIfNull(entries);
        if (entries.Count == 0)
        {
            throw new ArgumentException("A weighted list needs an item.", nameof(entries));
        }

        _items = new T[entries.Count];
        _cumulative = new int[entries.Count];
        var total = 0;
        for (var i = 0; i < entries.Count; i++)
        {
            if (entries[i].Weight <= 0)
            {
                throw new ArgumentException($"The weight of {entries[i].Item} must be positive.", nameof(entries));
            }

            total = checked(total + entries[i].Weight);
            _items[i] = entries[i].Item;
            _cumulative[i] = total;
        }
    }

    public IReadOnlyList<T> Items => _items;

    public T Pick(Random random)
    {
        var roll = random.Next(_cumulative[^1]);
        var index = Array.BinarySearch(_cumulative, roll + 1);
        return _items[index >= 0 ? index : ~index];
    }

    public bool Contains(T item) => Array.IndexOf(_items, item) >= 0;
}
