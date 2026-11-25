using Microsoft.Extensions.Configuration;
using Platform.Core.Identity;
using Platform.Infrastructure.Identity;

namespace Platform.Identity.Tests;

/// <summary>The pure rules of the phone verification (docs/THIET-KE-XAC-MINH-SDT.md §6): numbers, codes, the bot token's seal and shape.</summary>
public sealed class PhoneRulesTests
{
    [Theory]
    [InlineData("0912345678", "84912345678")]
    [InlineData("84912345678", "84912345678")]
    [InlineData("+84912345678", "84912345678")]
    [InlineData(" 84912345678", "84912345678")] // the client does not encode the query (GameHTTPNetwork.ts:28): '+' arrives as a space
    [InlineData("0084912345678", "84912345678")]
    [InlineData("091 234 5678", "84912345678")]
    [InlineData("091.234.5678", "84912345678")]
    [InlineData("(091) 234-5678", "84912345678")]
    [InlineData("0321234567", "84321234567")]
    [InlineData("0561234567", "84561234567")]
    [InlineData("0701234567", "84701234567")]
    [InlineData("0861234567", "84861234567")]
    public void A_vietnamese_mobile_number_is_read_in_every_way_a_player_or_telegram_writes_it(string raw, string stored) =>
        Assert.Equal(stored, PhoneNumbers.Normalize(raw));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("091234567")] // nine digits
    [InlineData("09123456789")] // eleven
    [InlineData("0212345678")] // a landline (02x)
    [InlineData("0112345678")]
    [InlineData("0412345678")]
    [InlineData("0612345678")]
    [InlineData("8491234567")] // 84 and eight digits
    [InlineData("+0912345678")]
    [InlineData("+1 415 555 0100")] // another country
    [InlineData("4915123456789")]
    [InlineData("09123456a8")]
    [InlineData("0912345678 ext 1")]
    [InlineData("++84912345678")]
    [InlineData("84 912345678 84")]
    public void Anything_else_is_not_a_number(string? raw) => Assert.Null(PhoneNumbers.Normalize(raw));

    [Fact]
    public void A_number_is_shown_as_the_profile_shows_it_and_never_whole_on_the_wire()
    {
        Assert.Equal("0912345678", PhoneNumbers.Local("84912345678"));
        Assert.Equal("*****45678", PhoneNumbers.Masked("84912345678")); // ProfilesPopup.ts:432-437 keeps the last five
        Assert.Equal("09•••••678", PhoneNumbers.Hinted("84912345678"));
        Assert.Throws<ArgumentException>(() => PhoneNumbers.Masked("0912345678")); // only the stored form
    }

    [Fact]
    public void A_code_is_six_digits_and_is_kept_only_as_its_salted_hash()
    {
        var codes = Enumerable.Range(0, 2_000).Select(_ => PhoneCodes.NewCode()).ToList();
        Assert.All(codes, code => Assert.Matches("^[0-9]{6}$", code));
        Assert.True(codes.Distinct().Count() > 1_900);

        var salt = PhoneCodes.NewSalt();
        var hash = PhoneCodes.Hash(salt, "004217");
        Assert.Equal(32, hash.Length);
        Assert.True(PhoneCodes.Matches(salt, hash, "004217"));
        Assert.False(PhoneCodes.Matches(salt, hash, "004218"));
        Assert.False(PhoneCodes.Matches(PhoneCodes.NewSalt(), hash, "004217"));
    }

    [Theory]
    [InlineData("004217", "004217")]
    [InlineData(" 004217 ", "004217")]
    [InlineData("04217", null)]
    [InlineData("0042170", null)]
    [InlineData("00421a", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void A_typed_code_is_six_digits_or_nothing(string? typed, string? code) => Assert.Equal(code, PhoneCodes.Read(typed));

    [Fact]
    public void The_token_opens_only_under_its_key_and_its_purpose()
    {
        var key = Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32));
        var sealer = new TelegramTokenSealer(Options(key));
        const string token = "123456789:AAEexampleexampleexampleexample-_x";

        var sealedToken = sealer.Seal(token);
        Assert.Equal(token, sealer.Open(sealedToken));
        Assert.DoesNotContain(token, System.Text.Encoding.UTF8.GetString(sealedToken), StringComparison.Ordinal);
        Assert.NotEqual(sealedToken, sealer.Seal(token)); // a fresh nonce every time

        Assert.Null(new TelegramTokenSealer(Options(Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32)))).Open(sealedToken));
        sealedToken[20] ^= 1;
        Assert.Null(sealer.Open(sealedToken));

        // Sealed the TOTP way (no associated data), under the same key: not a token.
        var keyBytes = Convert.FromHexString(key);
        var plain = System.Text.Encoding.UTF8.GetBytes(token);
        var other = new byte[12 + plain.Length + 16];
        using (var aes = new System.Security.Cryptography.AesGcm(keyBytes, 16))
        {
            aes.Encrypt(other.AsSpan(0, 12), plain, other.AsSpan(12, plain.Length), other.AsSpan(12 + plain.Length, 16));
        }

        Assert.Null(sealer.Open(other));
    }

    [Theory]
    [InlineData(null, false, null)]
    [InlineData("", false, null)]
    [InlineData("zz", false, "not hexadecimal")]
    [InlineData("00ff", false, "is 2 bytes")]
    public void Without_a_usable_key_the_feature_is_closed_and_nothing_crashes(string? key, bool hasKey, string? problem)
    {
        var options = Options(key);
        Assert.Equal(hasKey, new TelegramTokenSealer(options).HasKey);
        if (problem is null)
        {
            Assert.Null(options.KeyProblem);
        }
        else
        {
            Assert.Contains(problem, options.KeyProblem, StringComparison.Ordinal);
        }

        Assert.Throws<InvalidOperationException>(() => new TelegramTokenSealer(options).Seal("123456789:AAEexampleexampleexampleexample-_x"));
        Assert.Null(new TelegramTokenSealer(options).Open(new byte[64]));
    }

    [Theory]
    [InlineData("123456789:AAEexampleexampleexampleexample-_x", true)]
    [InlineData("1234567890:AAHabcdefghijklmnopqrstuvwxyz012345", true)]
    [InlineData("123456789:short", false)]
    [InlineData("bot123456789:AAEexampleexampleexampleexample-_x", false)]
    [InlineData("123456789 AAEexampleexampleexampleexample-_x", false)]
    [InlineData("123456789:AAEexampleexampleexampleexample-_x\n", false)]
    [InlineData(null, false)]
    public void A_token_has_the_shape_botfather_gives(string? token, bool wellFormed)
    {
        Assert.Equal(wellFormed, TelegramTokens.IsWellFormed(token));
        if (wellFormed)
        {
            Assert.True(TelegramTokens.BotIdOf(token!) > 0);
        }
    }

    [Fact]
    public void The_bot_is_open_only_when_on_with_a_token_checked_for_its_current_version()
    {
        var good = new TelegramBotState { Enabled = true, Version = 2, SealedToken = new byte[64], CheckedVersion = 2, BotId = 9, Username = "some_bot" };
        Assert.True(good.IsOpen);
        Assert.False(new TelegramBotState { Enabled = false, Version = 2, SealedToken = new byte[64], CheckedVersion = 2, BotId = 9, Username = "some_bot" }.IsOpen);
        Assert.False(new TelegramBotState { Enabled = true, Version = 3, SealedToken = new byte[64], CheckedVersion = 2, BotId = 9, Username = "some_bot" }.IsOpen);
        Assert.False(new TelegramBotState { Enabled = true, Version = 2, SealedToken = new byte[64], CheckedVersion = 2, CheckError = "unauthorized" }.IsOpen);
        Assert.False(new TelegramBotState { Enabled = true, Version = 2, CheckedVersion = 2, BotId = 9, Username = "some_bot" }.IsOpen);
        Assert.False(TelegramBotState.Closed.IsOpen);
        Assert.DoesNotContain("AA", good.ToString(), StringComparison.Ordinal);
    }

    /// <summary>
    /// Every message the bot can send is Telegram HTML it parses (TelegramHtml): a broken one is a 400 and the code never arrives — for
    /// an unlink code, the game says "không gửi được" and drops it. The code sits in &lt;code&gt; (a tap copies it).
    /// </summary>
    [Fact]
    public void Every_bot_message_is_html_telegram_parses_and_shows_the_code_to_copy()
    {
        string[] messages =
        [
            PhoneBotWords.NotYours, PhoneBotWords.NotVietnamese, PhoneBotWords.LinkedElsewhere, PhoneBotWords.TooSoon, PhoneBotWords.TooMany,
            PhoneBotWords.Welcome(null), PhoneBotWords.Welcome("game.test"),
            PhoneBotWords.LinkCode("012345", PhoneNumbers.Hinted("84912345678")), PhoneBotWords.UnlinkCode("012345"),
            PhoneBotWords.AdminUnlinked(PhoneNumbers.Hinted("84912345678")),
            PhoneBotWords.Greeting("botshow21", PhoneNumbers.Hinted("84912345678")), PhoneBotWords.StartSpent,
            PhoneBotWords.WrongNumber(PhoneNumbers.Hinted("84987654321"), PhoneNumbers.Hinted("84912345678")),
            PhoneBotWords.LinkCode("012345", PhoneNumbers.Hinted("84912345678"), "botshow21"),
        ];

        Assert.All(messages, m => Assert.Null(TelegramHtml.Problem(m)));
        Assert.Contains("<code>012345</code>", PhoneBotWords.LinkCode("012345", "09•••••678"), StringComparison.Ordinal);
        Assert.Contains("<code>012345</code>", PhoneBotWords.UnlinkCode("012345"), StringComparison.Ordinal);
        Assert.Contains("<b>09•••••678</b>", PhoneBotWords.LinkCode("012345", "09•••••678"), StringComparison.Ordinal);
        Assert.Contains("<b>GAME.TEST</b>", PhoneBotWords.Welcome("game.test"), StringComparison.Ordinal);
        Assert.Equal("HTML", PhoneBotWords.ParseMode);
    }

    /// <summary>A start code: 32 base64url characters of 24 random bytes, its hash the one a /start of it finds; anything else is no code.</summary>
    [Fact]
    public void A_start_code_is_random_its_hash_is_what_is_kept_and_nothing_else_is_a_code()
    {
        var (code, hash) = PhoneStarts.New();
        Assert.Matches("^[A-Za-z0-9_-]{32}$", code);
        Assert.Equal(32, hash.Length);
        Assert.Equal(hash, PhoneStarts.HashOf(code));
        Assert.NotEqual(code, PhoneStarts.New().Code);

        Assert.Null(PhoneStarts.HashOf(null));
        Assert.Null(PhoneStarts.HashOf(PhoneStarts.Plain));
        Assert.Null(PhoneStarts.HashOf(code[..31]));
        Assert.Null(PhoneStarts.HashOf(code + "A"));
        Assert.Null(PhoneStarts.HashOf("!" + code[1..]));
        Assert.Null(PhoneStarts.HashOf("+" + code[1..])); // base64 but not base64url

        Assert.Equal(code, PhoneStarts.PayloadOf("/start " + code));
        Assert.Equal("otp", PhoneStarts.PayloadOf("/start otp"));
        Assert.Null(PhoneStarts.PayloadOf("/start"));
        Assert.Null(PhoneStarts.PayloadOf("/start   "));
        Assert.Null(PhoneStarts.PayloadOf("/startotp"));
        Assert.Null(PhoneStarts.PayloadOf("alo"));
        Assert.Null(PhoneStarts.PayloadOf(null));
    }

    /// <summary>The stored form of an email (trimmed, the domain in lower case) and the client's StringUtils.maskEmail.</summary>
    [Theory]
    [InlineData("NguyenVanA@Gmail.COM", "NguyenVanA@gmail.com", "N***A@gmail.com")]
    [InlineData("  ab@mail.vn ", "ab@mail.vn", "a***@mail.vn")]
    [InlineData("a@mail.vn", "a@mail.vn", "a***@mail.vn")]
    [InlineData("abc@mail.vn", "abc@mail.vn", "a***c@mail.vn")]
    [InlineData("first.last+tag@sub.mail-x.com.vn", "first.last+tag@sub.mail-x.com.vn", "f***g@sub.mail-x.com.vn")]
    public void An_email_is_kept_in_one_form_and_shown_masked(string typed, string stored, string shown)
    {
        Assert.Equal(stored, EmailAddresses.Normalize(typed));
        Assert.Equal(shown, EmailAddresses.Wire(stored));
        Assert.Equal(EmailAddresses.Normalize(stored), stored); // the stored form is its own form
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("abc")]
    [InlineData("@mail.com")]
    [InlineData("a@")]
    [InlineData("a@b")]
    [InlineData("a@.com")]
    [InlineData("a@b..com")]
    [InlineData("a@b.c")]
    [InlineData("a b@mail.com")]
    [InlineData("a@mail\ncom")]
    [InlineData("<b>@mail.com")]
    [InlineData("ạ@mail.com")]
    public void What_is_not_an_address_has_no_stored_form(string? typed)
    {
        Assert.Null(EmailAddresses.Normalize(typed));
    }

    [Fact]
    public void An_address_is_at_most_254_characters_and_64_before_the_at()
    {
        var local64 = new string('a', 64);
        Assert.NotNull(EmailAddresses.Normalize(local64 + "@mail.com"));
        Assert.Null(EmailAddresses.Normalize(local64 + "a@mail.com"));
        var longest = local64 + "@" + string.Join('.', Enumerable.Repeat(new string('b', 60), 3)) + ".commmm";
        Assert.Equal(254, longest.Length);
        Assert.NotNull(EmailAddresses.Normalize(longest));
        Assert.Null(EmailAddresses.Normalize(longest + "m"));
        Assert.Equal(string.Empty, EmailAddresses.Wire(null));
    }

    /// <summary>Whatever goes into a message is escaped — the domain, the masked number, the code — even what "cannot" hold markup.</summary>
    [Fact]
    public void What_goes_into_a_bot_message_never_becomes_markup()
    {
        const string Hostile = "a<b>&c</code>";

        Assert.Equal("a&lt;b&gt;&amp;c&lt;/code&gt;", PhoneBotWords.Html(Hostile));
        Assert.Null(TelegramHtml.Problem(PhoneBotWords.Welcome(Hostile)));
        Assert.Null(TelegramHtml.Problem(PhoneBotWords.LinkCode(Hostile, Hostile)));
        Assert.Null(TelegramHtml.Problem(PhoneBotWords.UnlinkCode(Hostile)));
        Assert.Null(TelegramHtml.Problem(PhoneBotWords.AdminUnlinked(Hostile)));
        Assert.Null(TelegramHtml.Problem(PhoneBotWords.Greeting(Hostile, Hostile)));
        Assert.Null(TelegramHtml.Problem(PhoneBotWords.WrongNumber(Hostile, Hostile)));
        Assert.Null(TelegramHtml.Problem(PhoneBotWords.LinkCode(Hostile, Hostile, Hostile)));
        Assert.NotNull(TelegramHtml.Problem("<b>" + Hostile + "</b>")); // the check sees what escaping prevents
    }

    private static TelegramOptions Options(string? key) =>
        TelegramOptions.FromConfiguration(new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { [TelegramOptions.BotKeyConfigKey] = key })
            .Build());
}
