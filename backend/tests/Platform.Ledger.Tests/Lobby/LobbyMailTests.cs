using System.Text.Json;
using Platform.Infrastructure.Lobby;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.TaiXiu;

namespace Platform.Ledger.Tests.Lobby;

/// <summary>
/// The lobby's mail and news (docs/HOP-DONG-TAI-KHOAN-SANH.md §3) against real PostgreSQL, as the runtime role: a mail goes to
/// the one player named, from "Hệ thống", and only that player reads, marks and deletes it — hidden, never removed; the news
/// shows the newest twenty in view, a retracted item hidden from everyone; and the operator's two commands answer one line.
/// </summary>
public sealed class LobbyMailTests(PostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // ---- Mail ----

    [Fact]
    public async Task A_mail_goes_to_the_named_player_alone_from_the_system_and_unread()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var players = new TaiXiuWorld(db);
        var (a, b) = (await players.PlayerAsync(0, Ct), await players.PlayerAsync(0, Ct));
        var mailbox = new LobbyMailbox(db.App);
        var before = DateTimeOffset.UtcNow;

        var sent = Assert.IsType<MailSending.Sent>(await mailbox.SendAsync(Username(a), "Chào bạn", "Nội dung thư", "hung", Ct));

        Assert.Equal(a.Id, sent.PlayerId);
        var inbox = await mailbox.ReadInboxAsync(a.Id, Ct);
        var mail = Assert.Single(inbox.Mails);
        Assert.Equal((sent.MailId, "Hệ thống", "Chào bạn", "Nội dung thư", false), (mail.Id, mail.Sender, mail.Title, mail.Content, mail.Read));
        Assert.InRange(mail.SentAt, before.AddSeconds(-5), DateTimeOffset.UtcNow.AddSeconds(5));
        Assert.Equal(1, inbox.Unread);
        var others = await mailbox.ReadInboxAsync(b.Id, Ct);
        Assert.Empty(others.Mails);
        Assert.Equal(0, others.Unread);
        Assert.Equal("hung", await db.ScalarAsync<string>($"SELECT sent_by FROM lobby.mail WHERE id = {sent.MailId}"));
    }

    [Fact]
    public async Task A_username_no_player_has_writes_nothing()
    {
        await using var db = await fixture.CreateDatabaseAsync();

        Assert.IsType<MailSending.NoSuchPlayer>(await new LobbyMailbox(db.App).SendAsync("nobody123", "Chào", "Thư", "hung", Ct));

        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM lobby.mail"));
    }

    [Fact]
    public async Task The_inbox_lists_the_fifty_newest_and_counts_every_unread_mail()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var a = await new TaiXiuWorld(db).PlayerAsync(0, Ct);
        var mailbox = new LobbyMailbox(db.App);
        var ids = new List<long>();
        for (var i = 1; i <= 55; i++)
        {
            ids.Add(Assert.IsType<MailSending.Sent>(await mailbox.SendAsync(Username(a), $"thư {i}", "nội dung", "hung", Ct)).MailId);
        }

        foreach (var id in ids.Take(3))
        {
            Assert.True(await mailbox.MarkReadAsync(a.Id, id, Ct));
        }

        var inbox = await mailbox.ReadInboxAsync(a.Id, Ct);

        Assert.Equal(LobbyMailbox.InboxSize, inbox.Mails.Count);
        Assert.Equal(Enumerable.Range(6, 50).Reverse().Select(i => $"thư {i}"), inbox.Mails.Select(mail => mail.Title));
        Assert.Equal(52, inbox.Unread);
    }

    [Fact]
    public async Task A_mail_is_marked_read_and_deleted_by_its_player_alone()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var players = new TaiXiuWorld(db);
        var (a, b) = (await players.PlayerAsync(0, Ct), await players.PlayerAsync(0, Ct));
        var mailbox = new LobbyMailbox(db.App);
        var first = Assert.IsType<MailSending.Sent>(await mailbox.SendAsync(Username(a), "một", "nội dung", "hung", Ct)).MailId;
        var second = Assert.IsType<MailSending.Sent>(await mailbox.SendAsync(Username(a), "hai", "nội dung", "hung", Ct)).MailId;
        var others = Assert.IsType<MailSending.Sent>(await mailbox.SendAsync(Username(b), "của b", "nội dung", "hung", Ct)).MailId;

        // Another player can neither read nor delete it.
        Assert.False(await mailbox.MarkReadAsync(b.Id, first, Ct));
        Assert.False(await mailbox.DeleteAsync(b.Id, second, Ct));
        Assert.Equal(2, (await mailbox.ReadInboxAsync(a.Id, Ct)).Unread);

        // Read once, read again: the first time stays.
        Assert.True(await mailbox.MarkReadAsync(a.Id, first, Ct));
        var readAt = await db.ScalarAsync<DateTime>($"SELECT read_at FROM lobby.mail WHERE id = {first}");
        Assert.True(await mailbox.MarkReadAsync(a.Id, first, Ct));
        Assert.Equal(readAt, await db.ScalarAsync<DateTime>($"SELECT read_at FROM lobby.mail WHERE id = {first}"));

        // Deleted, deleted again: hidden from its player, never removed; a deleted mail cannot be read.
        Assert.True(await mailbox.DeleteAsync(a.Id, second, Ct));
        Assert.True(await mailbox.DeleteAsync(a.Id, second, Ct));
        Assert.False(await mailbox.MarkReadAsync(a.Id, second, Ct));
        var inbox = await mailbox.ReadInboxAsync(a.Id, Ct);
        Assert.Equal([(first, true)], inbox.Mails.Select(mail => (mail.Id, mail.Read)));
        Assert.Equal(0, inbox.Unread);
        Assert.Equal(3L, await db.ScalarAsync<long>("SELECT count(*) FROM lobby.mail"));

        // The other player's mail is as it was.
        Assert.Equal([(others, false)], (await mailbox.ReadInboxAsync(b.Id, Ct)).Mails.Select(mail => (mail.Id, mail.Read)));
    }

    [Theory]
    [InlineData("", "nội dung", "hung")]
    [InlineData("   ", "nội dung", "hung")]
    [InlineData("tiêu đề", "", "hung")]
    [InlineData("tiêu đề", "nội dung", " ")]
    public async Task A_mail_with_a_blank_text_is_refused_before_the_database(string title, string content, string sentBy)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var a = await new TaiXiuWorld(db).PlayerAsync(0, Ct);

        await Assert.ThrowsAsync<ArgumentException>(() => new LobbyMailbox(db.App).SendAsync(Username(a), title, content, sentBy, Ct));

        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM lobby.mail"));
    }

    [Fact]
    public async Task A_mail_past_its_lengths_is_refused_and_one_at_them_is_sent()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var a = await new TaiXiuWorld(db).PlayerAsync(0, Ct);
        var mailbox = new LobbyMailbox(db.App);

        await Assert.ThrowsAsync<ArgumentException>(() => mailbox.SendAsync(Username(a), new string('t', 201), "nội dung", "hung", Ct));
        await Assert.ThrowsAsync<ArgumentException>(() => mailbox.SendAsync(Username(a), "tiêu đề", new string('c', 4_001), "hung", Ct));
        await Assert.ThrowsAsync<ArgumentException>(() => mailbox.SendAsync(Username(a), "tiêu đề", "nội dung", new string('h', 101), Ct));

        // At the limits: the database's CHECKs take what the service let through.
        Assert.IsType<MailSending.Sent>(await mailbox.SendAsync(Username(a), " " + new string('t', 200) + " ", new string('c', 4_000), new string('h', 100), Ct));
    }

    // ---- News ----

    [Fact]
    public async Task The_news_shows_the_twenty_newest_in_view_and_a_retracted_item_to_nobody()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var news = new LobbyNews(db.App);
        var ids = new List<long>();
        for (var i = 1; i <= 22; i++)
        {
            ids.Add(await news.PublishAsync($"tin {i}", $"nội dung {i}", i % 2 == 0 ? $"https://varder4.online/tin/{i}" : null, "hung", Ct));
        }

        Assert.True(await news.RetractAsync(ids[^1], "hung", Ct));
        Assert.False(await news.RetractAsync(ids[^1], "hung", Ct));
        Assert.False(await news.RetractAsync(ids[^1] + 1_000, "hung", Ct));

        var shown = await news.ReadShownAsync(Ct);

        Assert.Equal(Enumerable.Range(2, 20).Reverse().Select(i => $"tin {i}"), shown.Select(item => item.Title));
        Assert.Equal("https://varder4.online/tin/20", shown[1].Url);
        Assert.Equal("", shown[0].Url);
        Assert.Equal("hung", await db.ScalarAsync<string>($"SELECT retracted_by FROM lobby.news WHERE id = {ids[^1]}"));
        Assert.Equal(22L, await db.ScalarAsync<long>("SELECT count(*) FROM lobby.news"));
    }

    /// <summary>The player's read of the news is the instant from which later news is new to it (cmd 104 na); other players untouched.</summary>
    [Fact]
    public async Task Reading_the_news_marks_it_seen_for_that_player_alone()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var players = new TaiXiuWorld(db);
        var (a, b) = (await players.PlayerAsync(0, Ct), await players.PlayerAsync(0, Ct));
        var news = new LobbyNews(db.App);
        await news.PublishAsync("tin", "nội dung", null, "hung", Ct);

        Assert.Equal(["tin"], (await news.ReadForPlayerAsync(a.Id, Ct)).Select(item => item.Title));
        var seen = await db.ScalarAsync<DateTime>($"SELECT news_seen_at FROM lobby.player_setting WHERE player_id = {a.Id}");
        await news.ReadForPlayerAsync(a.Id, Ct);

        Assert.True(await db.ScalarAsync<DateTime>($"SELECT news_seen_at FROM lobby.player_setting WHERE player_id = {a.Id}") >= seen);
        Assert.Equal(0L, await db.ScalarAsync<long>($"SELECT count(*) FROM lobby.player_setting WHERE player_id = {b.Id}"));
    }

    [Fact]
    public async Task A_news_item_with_a_blank_text_or_an_empty_url_is_refused()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var news = new LobbyNews(db.App);

        await Assert.ThrowsAsync<ArgumentException>(() => news.PublishAsync(" ", "nội dung", null, "hung", Ct));
        await Assert.ThrowsAsync<ArgumentException>(() => news.PublishAsync("tin", "nội dung", "", "hung", Ct));
        await Assert.ThrowsAsync<ArgumentException>(() => news.PublishAsync("tin", "nội dung", new string('u', 501), "hung", Ct));
        await Assert.ThrowsAsync<ArgumentException>(() => news.RetractAsync(1, "", Ct));

        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM lobby.news"));
    }

    // ---- The operator's commands ----

    [Fact]
    public async Task Lobby_mail_answers_one_line_and_its_codes()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var a = await new TaiXiuWorld(db).PlayerAsync(0, Ct);
        var mailbox = new LobbyMailbox(db.App);

        var (code, output, errors) = await MailAsync(mailbox, Username(a), "--by", "hung", "--title", "Chào bạn", "--content", "Xin chào, đây là thư.");
        Assert.Equal(LobbyCommands.Done, code);
        using var line = JsonDocument.Parse(output);
        Assert.Equal(a.Id, line.RootElement.GetProperty("player").GetInt64());
        Assert.Equal(Username(a), line.RootElement.GetProperty("username").GetString());
        Assert.Equal(line.RootElement.GetProperty("mail").GetInt64(), Assert.Single((await mailbox.ReadInboxAsync(a.Id, Ct)).Mails).Id);
        Assert.Equal("", errors);

        Assert.Equal(LobbyCommands.Unknown, (await MailAsync(mailbox, "nobody123", "--by", "hung", "--title", "t", "--content", "c")).Code);
        string[][] refused =
        [
            [],
            [Username(a)],
            [Username(a), "--by", "hung", "--title", "t"],
            [Username(a), "--by", "hung", "--title", "t", "--content"],
            [Username(a), "--by", "hung", "--title", "t", "--content", "c", "--by", "khác"],
            [Username(a), "--by", "hung", "--title", "t", "--content", "c", "--note", "x"],
            ["--by", "hung", "--title", "t", "--content", "c"],
            [Username(a), "--by", "hung", "--title", new string('t', 201), "--content", "c"],
        ];
        foreach (var arguments in refused)
        {
            var (refusedCode, refusedOutput, refusedErrors) = await MailAsync(mailbox, arguments);
            Assert.Equal(LobbyCommands.CouldNotRun, refusedCode);
            Assert.Equal("", refusedOutput);
            Assert.NotEqual("", refusedErrors);
        }

        Assert.Single((await mailbox.ReadInboxAsync(a.Id, Ct)).Mails);
    }

    [Fact]
    public async Task Lobby_news_publishes_lists_and_retracts_with_its_codes()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var news = new LobbyNews(db.App);

        var (code, output, _) = await NewsAsync(news, "publish", "--by", "hung", "--title", "Khai trương", "--content", "Chào mừng!", "--url", "https://varder4.online");
        Assert.Equal(LobbyCommands.Done, code);
        var id = JsonDocument.Parse(output).RootElement.GetProperty("news").GetInt64();

        (code, output, _) = await NewsAsync(news, "list");
        Assert.Equal(LobbyCommands.Done, code);
        var listed = Assert.Single(JsonDocument.Parse(output).RootElement.GetProperty("news").EnumerateArray());
        Assert.Equal((id, "Khai trương"), (listed.GetProperty("id").GetInt64(), listed.GetProperty("title").GetString()));

        (code, output, _) = await NewsAsync(news, "retract", id.ToString(System.Globalization.CultureInfo.InvariantCulture), "--by", "hung");
        Assert.Equal(LobbyCommands.Done, code);
        Assert.True(JsonDocument.Parse(output).RootElement.GetProperty("retracted").GetBoolean());
        Assert.Equal(LobbyCommands.Unknown, (await NewsAsync(news, "retract", id.ToString(System.Globalization.CultureInfo.InvariantCulture), "--by", "hung")).Code);
        Assert.Empty(await news.ReadShownAsync(Ct));

        string[][] refused =
        [
            [],
            ["publish", "--by", "hung", "--title", "t"],
            ["publish", "--by", "hung", "--title", "t", "--content", "c", "--url", ""],
            ["retract", "abc", "--by", "hung"],
            ["retract", "0", "--by", "hung"],
            ["retract", "1"],
            ["list", "extra"],
            ["remove", "1"],
        ];
        foreach (var arguments in refused)
        {
            Assert.Equal(LobbyCommands.CouldNotRun, (await NewsAsync(news, arguments)).Code);
        }
    }

    private static string Username(TestPlayer player) => "user" + player.Id;

    private static async Task<(int Code, string Output, string Errors)> MailAsync(LobbyMailbox mailbox, params string[] arguments)
    {
        using var output = new StringWriter();
        using var errors = new StringWriter();
        var code = await LobbyCommands.MailAsync(mailbox, arguments, output, errors, Ct);
        return (code, output.ToString(), errors.ToString());
    }

    private static async Task<(int Code, string Output, string Errors)> NewsAsync(LobbyNews news, params string[] arguments)
    {
        using var output = new StringWriter();
        using var errors = new StringWriter();
        var code = await LobbyCommands.NewsAsync(news, arguments, output, errors, Ct);
        return (code, output.ToString(), errors.ToString());
    }
}
