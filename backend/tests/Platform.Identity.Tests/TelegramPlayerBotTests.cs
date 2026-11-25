using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using Platform.Core.Identity;
using Platform.Infrastructure.Identity;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Identity.Tests;

/// <summary>
/// The players' bot against real PostgreSQL and <see cref="FakeTelegram"/> (docs/THIET-KE-XAC-MINH-SDT.md §4, §6.2): what it answers to
/// each kind of message — a code only for the sharer's own Vietnamese number, nothing in a group, the welcome otherwise, each update
/// once — and the poller: idle when off, the token checked per version, nothing at all with a key that does not open it, one poller per
/// database, a revoked token closing the feature.
/// </summary>
public sealed partial class TelegramPlayerBotTests(PostgresFixture fixture)
{
    private const string Token = "123456789:AAEtokentokentokentokentokentoken-_x";
    private const string NewToken = "555666777:AAEnewtokennewtokennewtokennewtoken_";
    private const long BotId = 123456789;
    private const long Owner = 5_550_001;
    private const string Number = "84912345678";

    private static readonly TelegramPollTimings Fast = new(
        Idle: TimeSpan.FromMilliseconds(10), LockRetry: TimeSpan.FromMilliseconds(10), ErrorPause: TimeSpan.FromMilliseconds(10),
        ConflictPause: TimeSpan.FromMilliseconds(10), LongPollSeconds: 1, HeardEvery: TimeSpan.Zero, SweepEvery: TimeSpan.FromHours(1));

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_owner_of_a_number_gets_a_code_that_links_the_account_that_asked_for_it()
    {
        await using var w = await World.CreateAsync(fixture);
        var player = (await w.H.SignUpAsync("botaa01", "botshow01")).PlayerId;
        await w.Phones.RequestLinkAsync(player, Number, Ct);

        await w.HandleAsync(FakeTelegram.Contact(1, Owner, "+84912345678", Owner));

        var sent = Assert.Single(w.Fake.Messages);
        Assert.Equal(Owner, sent.ChatId);
        Assert.True(sent.ShareButton);
        Assert.Contains("09•••••678", sent.Text, StringComparison.Ordinal);
        Assert.Equal(LinkFate.Linked, (await w.Phones.LinkAsync(player, CodeIn(sent.Text), Ct)).Fate);
    }

    [Theory]
    [InlineData(5_550_099L)] // a contact of someone else, forwarded from the address book
    [InlineData(null)] // a contact typed by hand: Telegram knows no user for it
    public async Task Only_the_sharers_own_number_is_taken(long? contactUser)
    {
        await using var w = await World.CreateAsync(fixture);

        await w.HandleAsync(FakeTelegram.Contact(1, Owner, Number, contactUser));

        Assert.Equal(PhoneBotWords.NotYours, Assert.Single(w.Fake.Messages).Text);
        Assert.Equal(0L, await w.H.Db.ScalarAsync<long>("SELECT count(*) FROM identity.phone_code"));
    }

    [Fact]
    public async Task A_group_gets_nothing_and_a_foreign_number_is_refused()
    {
        await using var w = await World.CreateAsync(fixture);

        await w.HandleAsync(FakeTelegram.Contact(1, Owner, Number, Owner, chatType: "group", chat: -100_123));
        await w.HandleAsync(FakeTelegram.Text(2, Owner, "/start", chatType: "supergroup"));
        Assert.Empty(w.Fake.Messages);
        Assert.Equal(0L, await w.H.Db.ScalarAsync<long>("SELECT count(*) FROM identity.telegram_update"));

        await w.HandleAsync(FakeTelegram.Contact(3, Owner, "+14155550100", Owner));
        Assert.Equal(PhoneBotWords.NotVietnamese, Assert.Single(w.Fake.Messages).Text);
    }

    [Fact]
    public async Task Anything_else_gets_the_welcome_once_per_update_and_a_flood_gets_no_echo()
    {
        await using var w = await World.CreateAsync(fixture);

        await w.HandleAsync(FakeTelegram.Text(1, Owner, "/start otp"));
        await w.HandleAsync(FakeTelegram.Text(1, Owner, "/start otp")); // Telegram sent it again
        Assert.Equal(PhoneBotWords.Welcome("game.test"), Assert.Single(w.Fake.Messages).Text);

        const long flooder = 5_550_007;
        for (var i = 2; i < 40; i++)
        {
            await w.HandleAsync(FakeTelegram.Text(i, flooder, "alo"));
        }

        Assert.Equal(TelegramPlayerBot.MessagesPerMinute, w.Fake.Messages.Count(m => m.ChatId == flooder));

        w.H.Clock.Advance(TimeSpan.FromMinutes(1));
        await w.HandleAsync(FakeTelegram.Text(40, flooder, "alo"));
        Assert.Equal(TelegramPlayerBot.MessagesPerMinute + 1, w.Fake.Messages.Count(m => m.ChatId == flooder));
    }

    [Fact]
    public async Task A_code_telegram_refused_is_dead_and_one_it_may_have_delivered_is_kept()
    {
        await using var w = await World.CreateAsync(fixture);

        w.Fake.Fail("sendMessage", 403, "Forbidden: bot was blocked by the user");
        await w.HandleAsync(FakeTelegram.Contact(1, Owner, Number, Owner));
        Assert.Equal((short)4, await w.H.Db.ScalarAsync<short>("SELECT state FROM identity.phone_code ORDER BY id DESC LIMIT 1"));

        w.Fake.Fail("sendMessage", 500, "Internal Server Error");
        await w.HandleAsync(FakeTelegram.Contact(2, Owner, Number, Owner)); // at once: the refused one does not hold it back
        Assert.Equal((short)0, await w.H.Db.ScalarAsync<short>("SELECT state FROM identity.phone_code ORDER BY id DESC LIMIT 1"));

        w.Fake.Heal("sendMessage");
        await w.HandleAsync(FakeTelegram.Contact(3, Owner, Number, Owner));
        Assert.Equal(PhoneBotWords.TooSoon, w.Fake.Messages[^1].Text); // the one that may have arrived holds the next back
    }

    [Fact]
    public async Task A_linked_number_is_told_to_its_owner_only_and_gets_no_code()
    {
        await using var w = await World.CreateAsync(fixture);
        var player = (await w.H.SignUpAsync("botaa02", "botshow02")).PlayerId;
        await w.Phones.RequestLinkAsync(player, Number, Ct);
        await w.HandleAsync(FakeTelegram.Contact(1, Owner, Number, Owner));
        await w.Phones.LinkAsync(player, CodeIn(w.Fake.Messages[^1].Text), Ct);

        w.H.Clock.Advance(PhonePolicy.LeastBetweenCodes);
        await w.HandleAsync(FakeTelegram.Contact(2, Owner, Number, Owner));

        Assert.Equal(PhoneBotWords.LinkedElsewhere, w.Fake.Messages[^1].Text);
        Assert.Equal(1L, await w.H.Db.ScalarAsync<long>("SELECT count(*) FROM identity.phone_code"));
    }

    /// <summary>
    /// An admin's unlink (V491, the owner's "bot báo") is told by the poller's next turn to the chat the link was made from: neutral words
    /// in Telegram HTML, never the admin's reason, once. Telegram saying no for good marks it not sent; a failing Telegram leaves it for a
    /// later turn and the poll still goes on; a day-old one is not told.
    /// </summary>
    [Fact]
    public async Task An_admins_unlink_is_told_to_its_chat_once_and_never_with_the_reason()
    {
        await using var w = await World.CreateAsync(fixture);
        var poller = w.Poller();
        await w.SetTokenAsync(Token, enable: true);
        Assert.Equal(TimeSpan.Zero, await poller.TurnAsync(Ct)); // the check, then a first poll
        const string Reason = "Mất Telegram <b>&</b> gọi tổng đài";

        var told = await w.LinkedAsync("botun01", "84912345601", Owner + 1);
        var eventId = await w.AdminUnlinkAsync(told, Reason);
        Assert.Equal(TimeSpan.Zero, await poller.TurnAsync(Ct));
        var sent = Assert.Single(w.Fake.Messages);
        Assert.Equal((Owner + 1, PhoneBotWords.AdminUnlinked("09•••••601"), false), (sent.ChatId, sent.Text, sent.ShareButton));
        Assert.DoesNotContain("tổng đài", sent.Text, StringComparison.Ordinal);
        Assert.Equal((short)1, await w.H.Db.ScalarAsync<short>($"SELECT notice FROM identity.phone_event WHERE id = {eventId}"));
        Assert.Equal(TimeSpan.Zero, await poller.TurnAsync(Ct));
        Assert.Single(w.Fake.Messages); // once

        // The bot blocked: not sent, for good.
        var blocked = await w.AdminUnlinkAsync(await w.LinkedAsync("botun02", "84912345602", Owner + 2), Reason);
        w.Fake.Fail("sendMessage", 403, "Forbidden: bot was blocked by the user");
        await poller.TurnAsync(Ct);
        Assert.Equal((short)2, await w.H.Db.ScalarAsync<short>($"SELECT notice FROM identity.phone_event WHERE id = {blocked}"));

        // Telegram failing: left for a later turn, and the turn still polled.
        var later = await w.AdminUnlinkAsync(await w.LinkedAsync("botun03", "84912345603", Owner + 3), Reason);
        w.Fake.Fail("sendMessage", 502, "Bad Gateway");
        var polls = w.Fake.Calls.Count(c => c.Method == "getUpdates");
        await poller.TurnAsync(Ct);
        Assert.Equal(polls + 1, w.Fake.Calls.Count(c => c.Method == "getUpdates"));
        Assert.Equal((short)0, await w.H.Db.ScalarAsync<short>($"SELECT notice FROM identity.phone_event WHERE id = {later}"));
        w.Fake.Heal("sendMessage");
        await poller.TurnAsync(Ct);
        Assert.Equal((short)1, await w.H.Db.ScalarAsync<short>($"SELECT notice FROM identity.phone_event WHERE id = {later}"));
        Assert.Equal(Owner + 3, w.Fake.Messages[^1].ChatId);

        // A day old (the bot was off meanwhile): not told.
        var old = await w.AdminUnlinkAsync(await w.LinkedAsync("botun04", "84912345604", Owner + 4), Reason);
        var messages = w.Fake.Messages.Count;
        w.H.Clock.Advance(TelegramPlayerBotService.NoticeLife + TimeSpan.FromMinutes(1));
        await poller.TurnAsync(Ct);
        Assert.Equal((short)3, await w.H.Db.ScalarAsync<short>($"SELECT notice FROM identity.phone_event WHERE id = {old}"));
        Assert.Equal(messages, w.Fake.Messages.Count);
        Assert.Equal(0L, await w.H.Db.ScalarAsync<long>("SELECT count(*) FROM identity.phone_event WHERE notice = 0"));
    }

    [Fact]
    public async Task While_the_bot_is_off_a_new_token_is_checked_but_nothing_polls()
    {
        await using var w = await World.CreateAsync(fixture);
        var poller = w.Poller();

        Assert.Equal(Fast.Idle, await poller.TurnAsync(Ct)); // no token
        Assert.Empty(w.Fake.Calls);

        // The page asks the admin to wait for the bot's name before turning it on: the token is checked while off (e2e 1e caught it).
        await w.SetTokenAsync(Token);
        Assert.Equal(TimeSpan.Zero, await poller.TurnAsync(Ct));
        var state = await w.Bots.ReadAsync(Ct);
        Assert.Equal(("lienhe_test_bot", false, false), (state.Username, state.Enabled, state.IsOpen));

        Assert.Equal(Fast.Idle, await poller.TurnAsync(Ct)); // checked, off: idle
        Assert.Equal(["getMe"], w.Fake.Calls.Select(c => c.Method));
    }

    [Fact]
    public async Task The_poller_checks_a_new_token_then_polls_and_answers_from_the_next_offset()
    {
        await using var w = await World.CreateAsync(fixture);
        var poller = w.Poller();
        await w.SetTokenAsync(Token, enable: true);

        Assert.Equal(TimeSpan.Zero, await poller.TurnAsync(Ct));
        var state = await w.Bots.ReadAsync(Ct);
        Assert.True(state.IsOpen);
        Assert.Equal(("lienhe_test_bot", BotId), (state.Username, state.BotId));

        w.Fake.Queue(FakeTelegram.Text(500, Owner, "/start"));
        Assert.Equal(TimeSpan.Zero, await poller.TurnAsync(Ct));
        Assert.Equal(PhoneBotWords.Welcome("game.test"), Assert.Single(w.Fake.Messages).Text);

        Assert.Equal(TimeSpan.Zero, await poller.TurnAsync(Ct)); // confirms 500, waits a second, nothing new
        var polls = w.Fake.Calls.Where(c => c.Method == "getUpdates").Select(c => c.Body.GetProperty("offset").GetInt64()).ToList();
        Assert.Equal([0L, 501L], polls);
        Assert.Single(w.Fake.Calls, c => c.Method == "deleteWebhook");
        Assert.Single(w.Fake.Messages); // the update was not answered twice
        Assert.True(await w.H.Db.ScalarAsync<bool>("SELECT last_poll_at IS NOT NULL AND poll_error IS NULL FROM identity.telegram_bot"));
    }

    [Fact]
    public async Task A_new_token_is_checked_again_and_used_from_its_own_offset()
    {
        await using var w = await World.CreateAsync(fixture);
        w.Fake.Bot(NewToken, 555666777, "lienhe_new_bot");
        var poller = w.Poller();
        await w.SetTokenAsync(Token, enable: true);
        await poller.TurnAsync(Ct);
        await poller.TurnAsync(Ct);

        await w.SetTokenAsync(NewToken);
        Assert.False((await w.Bots.ReadAsync(Ct)).IsOpen); // "đang kiểm": not open with the old bot's name
        await poller.TurnAsync(Ct);
        await poller.TurnAsync(Ct);

        var state = await w.Bots.ReadAsync(Ct);
        Assert.Equal(("lienhe_new_bot", 555666777L, 2), (state.Username, state.BotId, state.Version));
        var last = w.Fake.Calls.Last(c => c.Method == "getUpdates");
        Assert.Equal((NewToken, 0L), (last.Token, last.Body.GetProperty("offset").GetInt64()));
    }

    [Fact]
    public async Task A_token_the_hosts_key_cannot_open_closes_everything_and_tells_the_page()
    {
        await using var w = await World.CreateAsync(fixture);
        var otherKey = new TelegramTokenSealer(World.Options(Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32))));
        await w.SetSealedAsync(otherKey.Seal(Token), enable: true);

        Assert.Equal(Fast.Idle, await w.Poller().TurnAsync(Ct));

        var state = await w.Bots.ReadAsync(Ct);
        Assert.Equal((1, TelegramPlayerBotService.KeyError), (state.CheckedVersion, state.CheckError));
        Assert.False(state.IsOpen);
        Assert.Empty(w.Fake.Calls); // the token was never sent anywhere
    }

    [Fact]
    public async Task A_token_telegram_does_not_know_closes_the_feature()
    {
        await using var w = await World.CreateAsync(fixture);
        await w.SetTokenAsync("987654321:AAEanotherbotanotherbotanotherbot-1", enable: true);

        await w.Poller().TurnAsync(Ct);

        var state = await w.Bots.ReadAsync(Ct);
        Assert.Equal(TelegramPlayerBotService.UnauthorizedError, state.CheckError);
        Assert.False(state.IsOpen);
        Assert.DoesNotContain(w.Fake.Calls, c => c.Method == "getUpdates");
    }

    [Fact]
    public async Task One_poller_per_database_and_the_lock_passes_on_when_its_holder_lets_go()
    {
        await using var w = await World.CreateAsync(fixture);
        await w.SetTokenAsync(Token, enable: true);
        var first = w.Poller();
        var second = w.Poller();
        await first.TurnAsync(Ct); // the check

        var turns = await Task.WhenAll(first.TurnAsync(Ct), second.TurnAsync(Ct));

        Assert.Equal(1, turns.Count(t => t == Fast.LockRetry));
        Assert.Equal(1, w.Fake.MostPolling);
        var (holder, waiter) = turns[0] == TimeSpan.Zero ? (first, second) : (second, first);
        Assert.Equal(Fast.LockRetry, await waiter.TurnAsync(Ct));

        await holder.ReleaseLockAsync();
        Assert.Equal(TimeSpan.Zero, await waiter.TurnAsync(Ct));
        Assert.Equal(1, w.Fake.MostPolling);
        await waiter.ReleaseLockAsync();
    }

    [Fact]
    public async Task An_update_that_always_fails_is_passed_over_after_three_turns_and_the_next_one_is_answered()
    {
        await using var w = await World.CreateAsync(fixture);
        await w.SetTokenAsync(Token, enable: true);
        var poller = w.Poller((token, bot, update, ct) => update.UpdateId == 700
            ? throw new InvalidOperationException("an update no answer is written for")
            : w.Bot.HandleAsync(token, bot, update, ct));
        await poller.TurnAsync(Ct); // the check
        w.Fake.Queue(FakeTelegram.Text(700, Owner, "?"));
        w.Fake.Queue(FakeTelegram.Text(701, Owner, "/start"));

        for (var turn = 1; turn < TelegramPlayerBotService.PoisonTries; turn++)
        {
            await Assert.ThrowsAsync<InvalidOperationException>(() => poller.TurnAsync(Ct));
            Assert.Empty(w.Fake.Messages); // 701 waits behind 700
        }

        Assert.Equal(TimeSpan.Zero, await poller.TurnAsync(Ct)); // third time: 700 passed over, 701 answered
        Assert.Equal(PhoneBotWords.Welcome("game.test"), Assert.Single(w.Fake.Messages).Text);
        Assert.Equal(TimeSpan.Zero, await poller.TurnAsync(Ct));
        Assert.Equal(702L, w.Fake.Calls.Last(c => c.Method == "getUpdates").Body.GetProperty("offset").GetInt64());
    }

    [Fact]
    public async Task The_worker_registrations_resolve_the_poller_and_without_a_key_it_stays_closed()
    {
        await using var w = await World.CreateAsync(fixture);
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:Platform"] = w.H.Db.AppConnectionString,
                [TelegramOptions.ApiBaseConfigKey] = w.Fake.Base.ToString(),
                ["Platform:PublicOrigin"] = "https://game.test",
            })
            .Build();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<IConfiguration>(configuration);
        services.AddSingleton(w.H.Db.App);
        services.AddSingleton<TimeProvider>(w.H.Clock);
        services.AddPhoneVerification(configuration);
        services.AddTelegramPlayerBot(Fast);
        await using var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });

        var poller = Assert.Single(provider.GetServices<Microsoft.Extensions.Hosting.IHostedService>().OfType<TelegramPlayerBotService>());
        await w.SetTokenAsync(Token, enable: true); // sealed under the World's key; this host has none
        Assert.Equal(Fast.Idle, await poller.TurnAsync(Ct));
        Assert.Equal(TelegramPlayerBotService.KeyError, (await w.Bots.ReadAsync(Ct)).CheckError);
        Assert.Empty(w.Fake.Calls);
    }

    private static string CodeIn(string text) => CodePattern().Match(text) is { Success: true } m ? m.Groups[1].Value : throw new InvalidOperationException(text);

    [GeneratedRegex(@"MÃ XÁC MINH[\s\S]*<code>([0-9]{6})</code>")]
    private static partial Regex CodePattern();

    /// <summary>A database, a fake Bot API, the stores and the bot, on the harness's clock.</summary>
    private sealed class World : IAsyncDisposable
    {
        private readonly ServiceProvider _services;
        private readonly NpgsqlDataSource _admin;
        private readonly NpgsqlDataSource _lock;
        private long _update = 9_000;

        private World(IdentityHarness h, FakeTelegram fake)
        {
            H = h;
            Fake = fake;
            _services = TelegramBotApiTests.Services(fake.Base, new CapturedLogs());
            Api = _services.GetRequiredService<TelegramBotApi>();
            Phones = new PhoneStore(h.Db.App, h.Clock);
            Bots = new TelegramBotStore(h.Db.App, h.Clock);
            Sealer = new TelegramTokenSealer(Options(Key));
            Bot = new TelegramPlayerBot(Phones, Api, h.Clock, NullLogger<TelegramPlayerBot>.Instance, "game.test");
            _admin = NpgsqlDataSource.Create(PostgresFixture.AsBackofficeRole(h.Db.AppConnectionString));
            _lock = NpgsqlDataSource.Create(new NpgsqlConnectionStringBuilder(h.Db.AppConnectionString) { Pooling = false }.ConnectionString);
            fake.Bot(Token, BotId, "lienhe_test_bot");
        }

        public static string Key { get; } = Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32));

        public IdentityHarness H { get; }

        public FakeTelegram Fake { get; }

        public TelegramBotApi Api { get; }

        public PhoneStore Phones { get; }

        public TelegramBotStore Bots { get; }

        public TelegramTokenSealer Sealer { get; }

        public TelegramPlayerBot Bot { get; }

        public static async Task<World> CreateAsync(PostgresFixture fixture) =>
            new(await IdentityHarness.CreateAsync(fixture), await FakeTelegram.StartAsync());

        public static TelegramOptions Options(string key) => TelegramOptions.FromConfiguration(new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { [TelegramOptions.BotKeyConfigKey] = key })
            .Build());

        public Task HandleAsync(JsonObject update) =>
            Bot.HandleAsync(Token, BotId, JsonSerializer.Deserialize<TelegramUpdate>(update.ToJsonString())!, Ct);

        public TelegramPlayerBotService Poller(Func<string, long, TelegramUpdate, CancellationToken, Task>? handle = null) => new(
            Bots, Sealer, Api, handle ?? Bot.HandleAsync, Phones, _lock, Options(Key), Fast, H.Clock, NullLogger<TelegramPlayerBotService>.Instance);

        public Task SetTokenAsync(string token, bool enable = false) => SetSealedAsync(Sealer.Seal(token), enable);

        /// <summary>A new account linked to <paramref name="phone"/>, shared by the Telegram user <paramref name="chat"/> (its chat the same id).</summary>
        public async Task<long> LinkedAsync(string name, string phone, long chat)
        {
            var player = (await H.SignUpAsync(name, name + "x")).PlayerId;
            Assert.Equal(PhoneRequestFate.Requested, (await Phones.RequestLinkAsync(player, phone, Ct)).Fate);
            var code = (await Phones.IssueLinkCodeAsync(new PhoneShare(BotId, ++_update, phone, chat, chat), Ct)).Code!;
            Assert.Equal(LinkFate.Linked, (await Phones.LinkAsync(player, code, Ct)).Fate);
            return player;
        }

        /// <summary>As the admin's page does it (V491): the definer function, at the harness's clock; the event's id.</summary>
        public async Task<long> AdminUnlinkAsync(long player, string reason)
        {
            await using var unlink = _admin.CreateCommand("SELECT event_id FROM identity.admin_unlink_phone(7, $1, $2, $3)");
            unlink.Parameters.Add(new NpgsqlParameter { Value = player });
            unlink.Parameters.Add(new NpgsqlParameter { Value = reason });
            unlink.Parameters.Add(new NpgsqlParameter { Value = H.Clock.GetUtcNow() });
            return (long)(await unlink.ExecuteScalarAsync(Ct))!;
        }

        /// <summary>As the admin's page does it: through its role's functions, the token sealed before the call.</summary>
        public async Task SetSealedAsync(byte[] sealedToken, bool enable)
        {
            await using (var set = _admin.CreateCommand("SELECT identity.admin_set_telegram_bot_token(7, $1)"))
            {
                set.Parameters.Add(new NpgsqlParameter { Value = sealedToken });
                await set.ExecuteScalarAsync(Ct);
            }

            if (enable)
            {
                await using var on = _admin.CreateCommand("SELECT identity.admin_set_telegram_bot_enabled(7, true)");
                await on.ExecuteNonQueryAsync(Ct);
            }
        }

        public async ValueTask DisposeAsync()
        {
            await _services.DisposeAsync();
            await _admin.DisposeAsync();
            await _lock.DisposeAsync();
            await Fake.DisposeAsync();
            await H.DisposeAsync();
        }
    }
}
