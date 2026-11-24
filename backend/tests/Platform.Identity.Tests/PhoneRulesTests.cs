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
        ];

        Assert.All(messages, m => Assert.Null(TelegramHtml.Problem(m)));
        Assert.Contains("<code>012345</code>", PhoneBotWords.LinkCode("012345", "09•••••678"), StringComparison.Ordinal);
        Assert.Contains("<code>012345</code>", PhoneBotWords.UnlinkCode("012345"), StringComparison.Ordinal);
        Assert.Contains("<b>09•••••678</b>", PhoneBotWords.LinkCode("012345", "09•••••678"), StringComparison.Ordinal);
        Assert.Contains("<b>GAME.TEST</b>", PhoneBotWords.Welcome("game.test"), StringComparison.Ordinal);
        Assert.Equal("HTML", PhoneBotWords.ParseMode);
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
        Assert.NotNull(TelegramHtml.Problem("<b>" + Hostile + "</b>")); // the check sees what escaping prevents
    }

    private static TelegramOptions Options(string? key) =>
        TelegramOptions.FromConfiguration(new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { [TelegramOptions.BotKeyConfigKey] = key })
            .Build());
}
