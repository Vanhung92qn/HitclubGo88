using Platform.Core.Identity;
using Platform.Infrastructure.Identity;

namespace Platform.Identity.Tests;

/// <summary>
/// The game's own link of a request (client patch #64, V492; docs/THIET-KE-XAC-MINH-SDT.md §2.8): <c>/start &lt;code&gt;</c> greets the
/// account by name while the request is open and unexpired; a code given through it spends it; the latest opener wins, so a link someone
/// else opened is not burnt for its owner, and that someone gets no code for the owner's number; a bare /start and the old fixed "otp"
/// still get the welcome.
/// </summary>
public sealed partial class TelegramPlayerBotTests
{
    private const long Stranger = 5_550_002;
    private const string StrangersNumber = "84987654321";

    [Fact]
    public async Task The_games_link_greets_its_account_by_name_and_a_code_given_through_it_spends_the_link()
    {
        await using var w = await World.CreateAsync(fixture);
        var player = (await w.H.SignUpAsync("botaa21", "botshow21")).PlayerId;
        var start = (await w.Phones.RequestLinkAsync(player, Number, Ct)).Start!;

        await w.HandleAsync(FakeTelegram.Text(1, Owner, "/start " + start));

        var greeting = Assert.Single(w.Fake.Messages);
        Assert.Equal(PhoneBotWords.Greeting("botshow21", "09•••••678"), greeting.Text);
        Assert.True(greeting.ShareButton);

        await w.HandleAsync(FakeTelegram.Contact(2, Owner, "+84912345678", Owner));
        var sent = w.Fake.Messages[^1];
        Assert.Contains("👤 Tài khoản: <b>botshow21</b>", sent.Text, StringComparison.Ordinal);
        var code = CodeIn(sent.Text);

        // The link gave its code: it opens no more (the request is still open, the code still good).
        Assert.Equal(0L, await w.H.Db.ScalarAsync<long>("SELECT count(*) FROM identity.phone_request WHERE start_hash IS NOT NULL"));
        await w.HandleAsync(FakeTelegram.Text(3, Owner, "/start " + start));
        Assert.Equal(PhoneBotWords.StartSpent, w.Fake.Messages[^1].Text);

        Assert.Equal(LinkFate.Linked, (await w.Phones.LinkAsync(player, code, Ct)).Fate);
    }

    [Fact]
    public async Task A_link_dies_with_its_request_and_a_new_answer_replaces_it()
    {
        await using var w = await World.CreateAsync(fixture);
        var player = (await w.H.SignUpAsync("botaa22", "botshow22")).PlayerId;
        var first = (await w.Phones.RequestLinkAsync(player, Number, Ct)).Start!;

        // getOTPCode again: the same request is kept, with a new code; the first link opens nothing.
        var second = (await w.Phones.RequestLinkAsync(player, Number, Ct)).Start!;
        Assert.NotEqual(first, second);
        await w.HandleAsync(FakeTelegram.Text(1, Owner, "/start " + first));
        Assert.Equal(PhoneBotWords.StartSpent, w.Fake.Messages[^1].Text);
        await w.HandleAsync(FakeTelegram.Text(2, Owner, "/start " + second));
        Assert.Equal(PhoneBotWords.Greeting("botshow22", "09•••••678"), w.Fake.Messages[^1].Text);

        // Past the request's life, the link is dead even unused.
        w.H.Clock.Advance(PhonePolicy.RequestLife + TimeSpan.FromSeconds(1));
        await w.HandleAsync(FakeTelegram.Text(3, Owner, "/start " + second));
        Assert.Equal(PhoneBotWords.StartSpent, w.Fake.Messages[^1].Text);
    }

    [Fact]
    public async Task Someone_else_opening_a_link_gets_no_code_for_its_number_and_does_not_spend_it_for_its_owner()
    {
        await using var w = await World.CreateAsync(fixture);
        var player = (await w.H.SignUpAsync("botaa23", "botshow23")).PlayerId;
        var start = (await w.Phones.RequestLinkAsync(player, Number, Ct)).Start!;

        // B got hold of A's link (A shared it): B is greeted with what A typed — and shares B's own number, the only one Telegram lets B share.
        await w.HandleAsync(FakeTelegram.Text(1, Stranger, "/start " + start));
        Assert.Equal(PhoneBotWords.Greeting("botshow23", "09•••••678"), w.Fake.Messages[^1].Text);
        await w.HandleAsync(FakeTelegram.Contact(2, Stranger, "+84987654321", Stranger));
        Assert.Equal(PhoneBotWords.WrongNumber("09•••••321", "09•••••678"), w.Fake.Messages[^1].Text);
        Assert.Equal(0L, await w.H.Db.ScalarAsync<long>("SELECT count(*) FROM identity.phone_code"));

        // A opens the same link: greeted, not burnt — the latest opener wins — and A's own number gets A's code.
        await w.HandleAsync(FakeTelegram.Text(3, Owner, "/start " + start));
        Assert.Equal(PhoneBotWords.Greeting("botshow23", "09•••••678"), w.Fake.Messages[^1].Text);
        await w.HandleAsync(FakeTelegram.Contact(4, Owner, "+84912345678", Owner));
        Assert.Equal(LinkFate.Linked, (await w.Phones.LinkAsync(player, CodeIn(w.Fake.Messages[^1].Text), Ct)).Fate);

        // B, no longer the link's opener, sharing again is the plain bot: a code for B's own number, never for A's.
        await w.HandleAsync(FakeTelegram.Contact(5, Stranger, "+84987654321", Stranger));
        Assert.Equal(StrangersNumber, await w.H.Db.ScalarAsync<string>(
            "SELECT phone FROM identity.phone_code WHERE telegram_user_id = " + Stranger));
        Assert.DoesNotContain("botshow23", w.Fake.Messages[^1].Text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("/start")]
    [InlineData("/start otp")]
    [InlineData("/start  ")]
    public async Task A_bare_start_and_the_old_fixed_payload_get_the_welcome(string text)
    {
        await using var w = await World.CreateAsync(fixture);

        await w.HandleAsync(FakeTelegram.Text(1, Owner, text));

        Assert.Equal(PhoneBotWords.Welcome("game.test"), Assert.Single(w.Fake.Messages).Text);
    }

    [Theory]
    [InlineData("/start abc")]
    [InlineData("/start AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA")] // the form of a code, but no request's
    [InlineData("/start AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA!")]
    public async Task A_start_that_is_no_open_requests_code_is_told_it_opens_nothing_once(string text)
    {
        await using var w = await World.CreateAsync(fixture);
        var player = (await w.H.SignUpAsync("botaa24", "botshow24")).PlayerId;
        await w.Phones.RequestLinkAsync(player, Number, Ct);

        await w.HandleAsync(FakeTelegram.Text(1, Owner, text));
        await w.HandleAsync(FakeTelegram.Text(1, Owner, text)); // Telegram sent it again

        Assert.Equal(PhoneBotWords.StartSpent, Assert.Single(w.Fake.Messages).Text);
        Assert.Equal(0L, await w.H.Db.ScalarAsync<long>("SELECT count(*) FROM identity.phone_request WHERE telegram_user_id IS NOT NULL"));
    }

    [Fact]
    public async Task A_greeting_telegram_sent_again_is_answered_once()
    {
        await using var w = await World.CreateAsync(fixture);
        var player = (await w.H.SignUpAsync("botaa25", "botshow25")).PlayerId;
        var start = (await w.Phones.RequestLinkAsync(player, Number, Ct)).Start!;

        await w.HandleAsync(FakeTelegram.Text(1, Owner, "/start " + start));
        await w.HandleAsync(FakeTelegram.Text(1, Owner, "/start " + start));

        Assert.Single(w.Fake.Messages);
    }
}
