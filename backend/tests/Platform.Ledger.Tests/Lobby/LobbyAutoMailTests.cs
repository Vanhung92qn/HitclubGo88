using System.Globalization;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Npgsql;
using NpgsqlTypes;
using Platform.Core.Ledger;
using Platform.Core.Time;
using Platform.Infrastructure.Backoffice;
using Platform.Infrastructure.Games.Jackpot;
using Platform.Infrastructure.Games.TaiXiu;
using Platform.Infrastructure.Lobby;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.Sicbo;
using Platform.Ledger.Tests.TaiXiu;
using SicboDice = Games.Sicbo.Dice;
using TaiXiuDice = Games.TaiXiu.Dice;
using TaiXiuSide = Games.TaiXiu.Side;

namespace Platform.Ledger.Tests.Lobby;

/// <summary>
/// The automatic mails (News &amp; Mail lane, Phase 3; V487) against real PostgreSQL, over rounds and pops settled by the games' own stores:
/// a welcome to a new account that logged in (never an older one, a bot, one never logged in); a jackpot share only once its payment
/// committed (never a virtual name's); a big win per round at or over the threshold, never one from before the switch went on, never a
/// paid jackpot share; each exactly once by its marker; the admin's switches through its own role, each with the instant it went on.
/// </summary>
public sealed class LobbyAutoMailTests(PostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static readonly BusinessCalendar Calendar = BusinessCalendar.FromTimeZoneId(BusinessCalendar.DefaultTimeZoneId);

    /// <summary>Tài: 2 + 5 + 6 = 13.</summary>
    private static readonly TaiXiuDice Thirteen = new(2, 5, 6);

    private const string Domain = "GAME.TEST";

    /// <summary>
    /// Tài Xỉu's own jackpot (game 100): its pop has no round code or gate in the history popup's words, so a reckoning that needed
    /// them threw on its share (the lane's finding of 2026-12-18) — the pop these tests pay is one of those.
    /// </summary>
    private const short Code = 100;

    [Fact]
    public void The_words_follow_the_owners_rules()
    {
        Assert.Equal(("Chào mừng bạn đến với GAME.TEST", "Chào name12, cảm ơn bạn đã tham gia GAME.TEST. Chúc bạn chơi vui vẻ!"), AutoMail.Welcome("name12", Domain));
        Assert.Equal(("Chào mừng bạn", "Chào name12, cảm ơn bạn đã tham gia. Chúc bạn chơi vui vẻ!"), AutoMail.Welcome("name12", null));
        Assert.Equal(("Chúc mừng bạn trúng hũ", "Bạn nhận 3.000.000đ từ hũ Rồng Hổ (phiên #42). Tiền đã vào tài khoản."), AutoMail.Jackpot(3_000_000, "Rồng Hổ", 42));
        Assert.Equal("Bạn nhận 1.500đ từ hũ (phiên #7). Tiền đã vào tài khoản.", AutoMail.Jackpot(1_500, null, 7).Content);
        Assert.Equal(("Chúc mừng bạn thắng lớn", "Bạn vừa thắng 12.345.678đ ở Sicbo lúc 09:05 23/11."), AutoMail.BigWin(12_345_678, "Sicbo", new DateTime(2026, 11, 23, 9, 5, 0)));

        foreach (var (title, content) in new[] { AutoMail.Welcome("a", Domain), AutoMail.Jackpot(1, "b", 1), AutoMail.BigWin(1, "c", DateTime.MinValue) })
        {
            Assert.DoesNotContain("xu", title + " " + content, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("duyệt", title + " " + content, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public async Task A_new_account_is_welcomed_once_and_never_an_older_one_a_bot_or_one_never_logged_in()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = (await SicboWorld.CreateAsync(db, Ct)).Players;
        var older = await world.PlayerAsync(1_000, Ct);
        var service = Service(db, await ClockAsync(db));

        Assert.Equal(0, await service.PassAsync(Ct)); // off by default
        await SetMailAsync(db, welcome: true);

        var fresh = await world.PlayerAsync(1_000, Ct);
        var never = await world.PlayerAsync(1_000, Ct);
        await ExecuteAsync(db, $"DELETE FROM identity.login WHERE player_id = {never.Id}");
        var bot = await world.PlayerAsync(1_000, Ct);
        await ExecuteAsync(db, $"UPDATE identity.player SET kind = 2 WHERE id = {bot.Id}");

        Assert.Equal(1, await service.PassAsync(Ct));
        Assert.Equal(0, await service.PassAsync(Ct)); // once
        Assert.Equal([AutoMail.Welcome($"name{fresh.Id}", Domain)], await MailsAsync(db, fresh.Id));
        Assert.Empty(await MailsAsync(db, older.Id)); // created before the switch went on
        Assert.Empty(await MailsAsync(db, bot.Id));
        Assert.Empty(await MailsAsync(db, never.Id));

        // Its first login comes later: welcomed then.
        await world.LoginAsync(never.Id, Ct);
        Assert.Equal(1, await service.PassAsync(Ct));
        Assert.Single(await MailsAsync(db, never.Id));
    }

    [Fact]
    public async Task A_jackpot_share_is_mailed_once_after_its_payment_committed_and_never_a_virtual_name()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = (await SicboWorld.CreateAsync(db, Ct)).Players;
        var early = await world.PlayerAsync(1_000, Ct);
        var winner = await world.PlayerAsync(1_000, Ct);
        var service = Service(db, await ClockAsync(db));

        // A pop paid before the switch went on: never mailed.
        await PayAsync(db, await PopAsync(db, 41, (early.Id, 500_000, true)));
        Assert.Equal(0, await service.PassAsync(Ct)); // off by default
        await SetMailAsync(db, jackpot: true);

        var round = await PopAsync(db, 42, (winner.Id, 3_000_000, true), (9_000_001, 1_000_000, false));
        Assert.Equal(0, await service.PassAsync(Ct)); // popped, its payment not committed: no mail before the money (rule 19)

        await PayAsync(db, round);
        Assert.Equal(1, await service.PassAsync(Ct));
        Assert.Equal(0, await service.PassAsync(Ct)); // once
        Assert.Equal([AutoMail.Jackpot(3_000_000, JackpotCodes.NameOf(Code), 42)], await MailsAsync(db, winner.Id));
        // The pool's game by name: a Tài Xỉu share's mail was "từ hũ (phiên #42)" before (the lead, 2026-12-18).
        Assert.Equal(
            ("Chúc mừng bạn trúng hũ", "Bạn nhận 3.000.000đ từ hũ Tài Xỉu (phiên #42). Tiền đã vào tài khoản."), Assert.Single(await MailsAsync(db, winner.Id)));
        Assert.Empty(await MailsAsync(db, early.Id));
        Assert.Equal(1L, await db.ScalarAsync<long>("SELECT count(*) FROM game.lobby_jackpot_mail")); // the virtual name: none
    }

    [Fact]
    public async Task A_big_win_is_mailed_once_per_round_at_or_over_the_threshold_and_never_one_before_the_switch()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var sicbo = await SicboWorld.CreateAsync(db, Ct);
        var world = sicbo.Players;
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var tai = await world.PlayerAsync(100_000, Ct);
        var xiu = await world.PlayerAsync(100_000, Ct);

        await TaiXiuRoundAsync(world, lease, tai, xiu); // +2,940 for Tài — before the switch went on: never mailed
        await SetMailAsync(db, bigWin: true, threshold: 2_500);
        await TaiXiuRoundAsync(world, lease, tai, xiu); // +2,940 again — at/over the threshold

        // A Sicbo winner under the threshold.
        var sbLease = await sicbo.LeaseAsync(cancellationToken: Ct);
        var small = await world.PlayerAsync(100_000, Ct);
        var table = await sicbo.BettingAsync(sbLease, SicboWorld.Draw(new SicboDice(2, 2, 5)), Ct);
        await sicbo.BetAsync(table.Id, Ct, SicboWorld.Request(small, 1, (4, 2_000)));
        await sicbo.ShiftAsync(table.Id, TimeSpan.FromSeconds(32), Ct);
        Assert.True(await sicbo.Store.CloseAsync(sbLease, table.Id, Ct));
        await sicbo.ShiftAsync(table.Id, TimeSpan.FromSeconds(26), Ct);
        Assert.True(await sicbo.Store.SettleAsync(sbLease, table.Id, Ct));
        Assert.InRange(await sicbo.BalanceAsync(small.Main, Ct) - 100_000, 1, 2_499);

        var time = await ClockAsync(db);
        var service = Service(db, time);
        var sent = await service.PassAsync(Ct);

        // The round's time in Vietnam's (fixed +07:00), not the server's UTC.
        var since = (await new LobbyAutoMailStore(db.App).ReadSettingsAsync(Ct)).BigWinSince!.Value;
        var won = Assert.Single(await new GameHistory(db.App).ReadRoundsAsync(tai.Id, since, time.GetUtcNow(), Ct));
        var local = won.At.ToOffset(TimeSpan.FromHours(7)).ToString("HH:mm dd/MM", CultureInfo.InvariantCulture);
        Assert.Equal([("Chúc mừng bạn thắng lớn", $"Bạn vừa thắng 2.940đ ở Tài Xỉu lúc {local}.")], await MailsAsync(db, tai.Id));
        Assert.Empty(await MailsAsync(db, small.Id));
        Assert.Empty(await MailsAsync(db, xiu.Id));
        Assert.Equal(1, sent);

        time.Advance(LobbyAutoMailService.BigWinEvery);
        Assert.Equal(0, await service.PassAsync(Ct)); // once
    }

    [Fact]
    public async Task A_paid_jackpot_share_is_not_a_big_win()
    {
        // The lead's case (2026-11-23): a share is paid by its pop's own ledger transaction (reference JackpotPop), which the history shows as
        // a line of its own — never in a round's net. A round under the threshold and a share over it: the jackpot mail only.
        await using var db = await fixture.CreateDatabaseAsync();
        var world = (await SicboWorld.CreateAsync(db, Ct)).Players;
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var tai = await world.PlayerAsync(100_000, Ct);
        var xiu = await world.PlayerAsync(100_000, Ct);
        await SetMailAsync(db, jackpot: true, bigWin: true, threshold: 1_000_000);

        await TaiXiuRoundAsync(world, lease, tai, xiu); // +2,940: under the threshold
        await PayAsync(db, await PopAsync(db, 7, (tai.Id, 3_000_000, true))); // over it

        var time = await ClockAsync(db);
        Assert.Equal(1, await Service(db, time).PassAsync(Ct));
        Assert.Equal([AutoMail.Jackpot(3_000_000, JackpotCodes.NameOf(Code), 7)], await MailsAsync(db, tai.Id));
        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM game.lobby_big_win_mail"));

        // The pass's window held the paid share — Tài Xỉu's, of the pop's own kind — and mailed no big win for it: a clock behind the
        // database's would leave the share out, and the test prove nothing.
        var since = (await new LobbyAutoMailStore(db.App).ReadSettingsAsync(Ct)).BigWinSince!.Value;
        var share = Assert.Single(
            await new GameHistory(db.App).ReadRoundsAsync(tai.Id, since, time.GetUtcNow(), Ct), round => round.Kind == LedgerReferenceKind.JackpotPop);
        Assert.Equal(("Tài Xỉu", 3_000_000L), (share.Service, share.Net));
    }

    [Fact]
    public async Task Two_sends_racing_welcome_once()
    {
        // The marker's key is the exactly-once guarantee: the read already skips a welcomed account, so only a race proves the key.
        await using var db = await fixture.CreateDatabaseAsync();
        var player = await (await SicboWorld.CreateAsync(db, Ct)).Players.PlayerAsync(1_000, Ct);
        var store = new LobbyAutoMailStore(db.App);
        var due = new LobbyWelcomeDue(player.Id, "a");

        Assert.True(await store.SendWelcomeAsync(due, "t", "c", Ct));
        Assert.False(await store.SendWelcomeAsync(due, "t", "c", Ct));
        Assert.Single(await MailsAsync(db, player.Id));
    }

    [Fact]
    public async Task Two_sends_racing_mail_a_jackpot_share_once()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var player = await (await SicboWorld.CreateAsync(db, Ct)).Players.PlayerAsync(1_000, Ct);
        var store = new LobbyAutoMailStore(db.App);
        var due = new LobbyJackpotShareDue(77, player.Id, 1_000, Code, 1);

        Assert.True(await store.SendJackpotAsync(due, "t", "c", Ct));
        Assert.False(await store.SendJackpotAsync(due, "t", "c", Ct));
        Assert.Single(await MailsAsync(db, player.Id));
    }

    [Fact]
    public async Task Two_sends_racing_mail_a_big_win_once()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var player = await (await SicboWorld.CreateAsync(db, Ct)).Players.PlayerAsync(1_000, Ct);
        var store = new LobbyAutoMailStore(db.App);
        var round = new DayRound(DateTimeOffset.UtcNow, LedgerReferenceKind.GameRound, 123, "Tài Xỉu", 5_000);

        Assert.True(await store.SendBigWinAsync(player.Id, round, "t", "c", Ct));
        Assert.False(await store.SendBigWinAsync(player.Id, round, "t", "c", Ct));
        Assert.Single(await MailsAsync(db, player.Id));
    }

    [Fact]
    public async Task The_admin_turns_a_mail_on_and_off_and_its_instant_follows()
    {
        // Through the admin host's own role (backoffice_app → news_mail_writer's function, with its audit row) — V486's lesson.
        await using var db = await fixture.CreateDatabaseAsync();
        await using var backoffice = Backoffice(db);
        var actor = await AdminUserAsync(db);
        var admin = new LobbyPostingAdmin(backoffice);
        var store = new LobbyAutoMailStore(db.App);

        Assert.True(await admin.SetAutoMailSettingsAsync(true, false, false, 10_000_000, actor, "owner", null, Ct));
        var first = (await store.ReadSettingsAsync(Ct)).WelcomeSince!.Value;

        Assert.True(await admin.SetAutoMailSettingsAsync(true, true, false, 20_000_000, actor, "owner", null, Ct));
        var kept = await store.ReadSettingsAsync(Ct);
        Assert.Equal(first, kept.WelcomeSince); // kept on: its instant stays
        Assert.NotNull(kept.JackpotSince);
        Assert.Null(kept.BigWinSince);
        Assert.Equal(20_000_000, kept.BigWinThreshold);

        Assert.True(await admin.SetAutoMailSettingsAsync(false, true, false, 20_000_000, actor, "owner", null, Ct));
        Assert.Null((await store.ReadSettingsAsync(Ct)).WelcomeSince); // off: cleared
        Assert.True(await admin.SetAutoMailSettingsAsync(true, true, false, 20_000_000, actor, "owner", null, Ct));
        Assert.True((await store.ReadSettingsAsync(Ct)).WelcomeSince > first); // on again: a new instant — nothing of the time it was off

        Assert.False(await admin.SetAutoMailSettingsAsync(true, true, true, 0, actor, "owner", null, Ct));
        Assert.Equal(4L, await db.ScalarAsync<long>("SELECT count(*) FROM audit.event WHERE action = 'lobby.auto_mail.settings'"));
        Assert.Contains("\"welcomeOn\": true", await admin.AutoMailSettingsAsync(Ct), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_switch_on_without_its_instant_is_refused_by_the_database()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        foreach (var column in new[] { "welcome_on", "jackpot_mail_on", "big_win_on" })
        {
            var refused = await Assert.ThrowsAsync<PostgresException>(() => ExecuteAsync(db, $"UPDATE game.lobby_auto_mail_settings SET {column} = true"));
            Assert.Equal(PostgresErrorCodes.CheckViolation, refused.SqlState);
        }
    }

    // ---------------------------------------------------------------------------------------------------
    // Helpers
    // ---------------------------------------------------------------------------------------------------

    private static LobbyAutoMailService Service(TestDatabase db, TimeProvider time) =>
        new(new LobbyAutoMailStore(db.App), new GameHistory(db.App), Calendar, new LobbyAutoMailOptions(Domain), time,
            NullLogger<LobbyAutoMailService>.Instance);

    /// <summary>
    /// The service's clock: the database's own instant, a second on. The ledger stamps a movement by the database's clock and a pass reads
    /// up to its own "now" — the host's clock, behind the database's, left the round or share just paid out of the window (the test then
    /// proved nothing), and ahead of it let it in: the test flipped with the two clocks (2026-12-18).
    /// </summary>
    private static async Task<FakeTimeProvider> ClockAsync(TestDatabase db) =>
        new(new DateTimeOffset(DateTime.SpecifyKind(await db.ScalarAsync<DateTime>("SELECT clock_timestamp()"), DateTimeKind.Utc)) + TimeSpan.FromSeconds(1));

    private static NpgsqlDataSource Backoffice(TestDatabase db) => NpgsqlDataSource.Create(PostgresFixture.AsBackofficeRole(db.AppConnectionString));

    /// <summary>The switches as the admin turns them, through its own function.</summary>
    private static async Task SetMailAsync(TestDatabase db, bool welcome = false, bool jackpot = false, bool bigWin = false, long threshold = 10_000_000)
    {
        await using var backoffice = Backoffice(db);
        Assert.True(await new LobbyPostingAdmin(backoffice).SetAutoMailSettingsAsync(
            welcome, jackpot, bigWin, threshold, await AdminUserAsync(db), "owner", null, Ct));
    }

    /// <summary>A Tài Xỉu round, Tài 6,000 against Xỉu 3,000, Tài wins (+2,940), settled by the game's own store.</summary>
    private static async Task TaiXiuRoundAsync(TaiXiuWorld world, TaiXiuLease lease, TestPlayer tai, TestPlayer xiu)
    {
        var round = await world.OpenAsync(lease, Ct);
        await world.Store.PostBetBatchAsync(TaiXiuWorld.Batch(round.Id, TaiXiuWorld.Bet(tai, TaiXiuSide.Tai, 6_000), TaiXiuWorld.Bet(xiu, TaiXiuSide.Xiu, 3_000)), Ct);
        await world.MakeDueAsync(round.Id, Ct);
        Assert.True(await world.Store.CloseAsync(lease, round.Id, Thirteen, Ct));
        Assert.True(await world.Store.SettleAsync(lease, round.Id, Ct));
    }

    private static long _round = 900_000;

    /// <summary>A popped jackpot of <see cref="Code"/> numbered <paramref name="gn"/>, with its shares (a real player's wallet share, or a virtual name's).</summary>
    private static async Task<long> PopAsync(TestDatabase db, long gn, params (long PlayerId, long Won, bool Wallet)[] shares)
    {
        var round = Interlocked.Increment(ref _round);
        await ExecuteAsync(db, $"INSERT INTO game.jackpot_pool (game_id, amount, seed, contribution_bps, updated_at) VALUES ({Code}, 1, 1, 0, now()) ON CONFLICT (game_id) DO NOTHING");
        var pop = await db.ScalarAsync<long>(
            $"""
            INSERT INTO game.jackpot_pop (game_id, round_id, gn, gate, asked_at, asked_by, status, decided_at, amount, results)
            VALUES ({Code}, {round}, {gn}, 1, now(), 'test', 2, now(), {shares.Sum(share => share.Won)}, ARRAY[1,2,3]::smallint[])
            RETURNING id
            """);
        foreach (var (playerId, won, wallet) in shares)
        {
            await ExecuteAsync(db,
                $"INSERT INTO game.jackpot_share (pop_id, player_id, display_name, stake, won, wallet) VALUES ({pop}, {playerId}, 'n{playerId}', 1000, {won}, {wallet})");
        }

        return round;
    }

    /// <summary>The pop of <paramref name="round"/> paid to its real players, as the game's settlement does (JackpotStore).</summary>
    private static async Task PayAsync(TestDatabase db, long round) =>
        Assert.NotNull(await JackpotStore.PayWalletSharesAsync(db.App, db.Ledger, Code, round, Ct));

    private static async Task<List<(string Title, string Content)>> MailsAsync(TestDatabase db, long playerId)
    {
        await using var command = db.Admin.CreateCommand("SELECT title, content FROM lobby.mail WHERE player_id = $1 ORDER BY id");
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = playerId });
        var mails = new List<(string, string)>();
        await using var reader = await command.ExecuteReaderAsync(Ct);
        while (await reader.ReadAsync(Ct))
        {
            mails.Add((reader.GetString(0), reader.GetString(1)));
        }

        return mails;
    }

    private static async Task ExecuteAsync(TestDatabase db, string sql)
    {
        await using var command = db.Admin.CreateCommand(sql);
        await command.ExecuteNonQueryAsync(Ct);
    }

    private static async Task<long> AdminUserAsync(TestDatabase db) =>
        await db.ScalarAsync<long>(
            """
            WITH made AS (
                INSERT INTO backoffice.admin_user (username, display_name, password_hash, totp_secret)
                VALUES ('owner', 'Owner', repeat('h', 20), decode(repeat('00', 40), 'hex'))
                ON CONFLICT (username) DO NOTHING
                RETURNING id)
            SELECT id FROM made UNION ALL SELECT id FROM backoffice.admin_user WHERE username = 'owner' LIMIT 1
            """);
}
