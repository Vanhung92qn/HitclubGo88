using System.Net;
using System.Text.Json;
using Npgsql;
using Platform.Core.Identity;
using Platform.Core.Time;
using Platform.Infrastructure.Backoffice;
using Platform.Infrastructure.Identity;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Identity.Tests;

/// <summary>
/// The admin's view of the players' phones against real PostgreSQL, through the admin host's role and V491's definer functions
/// (docs/THIET-KE-XAC-MINH-SDT.md §9, Phase 2): a number in full only when the caller says so (a superadmin), masked in the list; an
/// admin's unlink once, with a reason, its event waiting for the bot to tell the owner, audited without the number nor the reason; racing a
/// player's own unlink, the link goes once; the bot's business day; and phone_admin a member of nothing, the backoffice reading no table.
/// </summary>
public sealed class PhoneAdminTests(PostgresFixture fixture)
{
    private const string Number = "84912345678";
    private const string OtherNumber = "84387654321";
    private const long Bot = 7_000_000_001;
    private const long Owner = 5_550_001;
    private const string Reason = "Người chơi mất Telegram, gọi tổng đài xác nhận.";

    private static readonly IPAddress Ip = IPAddress.Parse("203.0.113.9");
    private static readonly BusinessCalendar Calendar = BusinessCalendar.FromTimeZoneId(BusinessCalendar.DefaultTimeZoneId);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_page_reads_a_link_in_full_for_a_superadmin_masked_otherwise_and_the_list_masks_and_filters()
    {
        await using var w = await World.CreateAsync(fixture);
        var linked = await w.SignUpAsync("phonead01");
        var bare = await w.SignUpAsync("phonead02");
        await w.LinkAsync(linked, Number);

        var full = await w.Admin.ReadAsync(linked, full: true, Ct);
        Assert.Equal(("0912345678", Owner), (full.Link!.Phone, full.Link.TelegramUserId));
        var link = Assert.Single(full.Events);
        Assert.Equal(((short)1, "0912345678", (long?)null, (string?)null, (short?)null), (link.Kind, link.Phone, link.AdminId, link.Reason, link.Notice));

        var masked = await w.Admin.ReadAsync(linked, full: false, Ct);
        Assert.Equal("*****45678", masked.Link!.Phone);
        Assert.Equal("*****45678", Assert.Single(masked.Events).Phone);
        var none = await w.Admin.ReadAsync(bare, full: false, Ct);
        Assert.Null(none.Link);
        Assert.Empty(none.Events);

        // The list: masked, and the filter both ways.
        var directory = new PlayerDirectory(w.Backoffice);
        var all = await directory.ListAsync(new PlayerFilter(null, null, null, null, 1, 50), Ct);
        Assert.Equal("*****45678", all.Items.Single(p => p.Id == linked).Phone);
        Assert.Null(all.Items.Single(p => p.Id == bare).Phone);
        Assert.Equal([linked], (await directory.ListAsync(new PlayerFilter(null, null, null, null, 1, 50, HasPhone: true), Ct)).Items.Select(p => p.Id));
        Assert.DoesNotContain(linked, (await directory.ListAsync(new PlayerFilter(null, null, null, null, 1, 50, HasPhone: false), Ct)).Items.Select(p => p.Id));
    }

    /// <summary>
    /// A number activated through the player's inbox (PlayerPhoneStore, V823; one home since V824) is on the same page, with no Telegram
    /// user to show: the page reads a null id instead of throwing, and the admin's unlink writes its event with notice 2 — there is no chat
    /// to tell — so the worker never picks it up as a notice waiting.
    /// </summary>
    [Fact]
    public async Task A_number_activated_through_the_inbox_is_on_the_page_with_no_telegram_user_and_its_unlink_tells_nobody()
    {
        await using var w = await World.CreateAsync(fixture);
        var player = await w.SignUpAsync("phonead05");
        var inbox = new PlayerPhoneStore(w.Db.App, w.Clock);
        var typed = PhoneNumbers.Local(Number);
        Assert.Equal(PhoneCodeFate.Sent, (await inbox.SendCodeAsync(player, typed, Ct)).Fate);
        var code = await w.Db.ScalarAsync<string>($"SELECT code FROM identity.player_phone WHERE player_id = {player}");
        Assert.Equal(PhoneActivationFate.Activated, (await inbox.ActivateAsync(player, typed, code, Ct)).Fate);

        var view = await w.Admin.ReadAsync(player, full: true, Ct);
        Assert.Equal((typed, (long?)null), (view.Link!.Phone, view.Link.TelegramUserId));
        Assert.Equal(((short)1, typed, (long?)null), (view.Events[0].Kind, view.Events[0].Phone, view.Events[0].TelegramUserId));

        w.Clock.Advance(TimeSpan.FromMinutes(2));
        Assert.Equal(PhoneUnlinkOutcome.Unlinked, (await w.Admin.UnlinkAsync(player, Reason, w.Actor, Ip, Ct)).Outcome);
        var removed = (await w.Admin.ReadAsync(player, full: true, Ct)).Events[0];
        Assert.Equal(
            ((short)3, (long?)null, (short?)2, (DateTimeOffset?)w.Clock.GetUtcNow()),
            (removed.Kind, removed.TelegramUserId, removed.Notice, removed.NoticeAt));
        Assert.Empty(await w.Phones.ReadNoticesAsync(5, Ct));
        Assert.Null(await w.Phones.ReadPhoneAsync(player, Ct));
    }

    [Fact]
    public async Task An_admin_removes_a_link_once_with_a_reason_its_owner_to_be_told_and_the_audit_holds_neither_number_nor_reason()
    {
        await using var w = await World.CreateAsync(fixture);
        var player = await w.SignUpAsync("phonead03");
        await w.LinkAsync(player, Number);
        Assert.Equal(UnlinkCodeFate.Issued, (await w.Phones.IssueUnlinkCodeAsync(player, Ct)).Fate);

        // No reason, or a reason too long: nothing written.
        foreach (var bad in new[] { null, "", "   ", new string('x', PhoneAdmin.MostReason + 1) })
        {
            Assert.Equal(PhoneUnlinkOutcome.BadReason, (await w.Admin.UnlinkAsync(player, bad, w.Actor, Ip, Ct)).Outcome);
        }

        Assert.Equal(Number, await w.Phones.ReadPhoneAsync(player, Ct));

        w.Clock.Advance(TimeSpan.FromMinutes(3));
        var unlinked = await w.Admin.UnlinkAsync(player, "  " + Reason + " ", w.Actor, Ip, Ct);
        Assert.Equal((PhoneUnlinkOutcome.Unlinked, "*****45678"), (unlinked.Outcome, unlinked.Phone));
        Assert.Null(await w.Phones.ReadPhoneAsync(player, Ct));

        // The event: who, why (trimmed), the chat to tell, at the host's clock, its notice waiting; the player's live unlink code voided.
        var view = await w.Admin.ReadAsync(player, full: true, Ct);
        Assert.Null(view.Link);
        var removed = view.Events[0];
        Assert.Equal(
            (unlinked.EventId!.Value, (short)3, "0912345678", (long?)w.Actor, (string?)Reason, (short?)0, w.Clock.GetUtcNow()),
            (removed.Id, removed.Kind, removed.Phone, removed.AdminId, removed.Reason, removed.Notice, removed.At));
        Assert.Equal(Owner, await w.Db.ScalarAsync<long>($"SELECT telegram_chat_id FROM identity.phone_event WHERE id = {removed.Id}"));
        Assert.Equal(0L, await w.Db.ScalarAsync<long>($"SELECT count(*) FROM identity.phone_code WHERE purpose = 2 AND player_id = {player} AND state = 0"));
        var notice = Assert.Single(await w.Phones.ReadNoticesAsync(5, Ct));
        Assert.Equal((removed.Id, Owner, Number), (notice.EventId, notice.TelegramChatId, notice.Phone));

        // Audited in the same transaction: the player, the event, the number masked and the reason's length — nothing else.
        var detail = JsonDocument.Parse(await w.Db.ScalarAsync<string>(
            $"SELECT detail::text FROM audit.event WHERE action = 'player.phone.unlink' AND target = 'player:{player}' AND actor_user_id = {w.Actor}")).RootElement;
        Assert.Equal((player, removed.Id, "*****45678", Reason.Length), (
            detail.GetProperty("player").GetInt64(), detail.GetProperty("event").GetInt64(), detail.GetProperty("phone").GetString(),
            detail.GetProperty("reasonLength").GetInt32()));
        Assert.Equal(0L, await w.Db.ScalarAsync<long>(
            "SELECT count(*) FROM audit.event WHERE detail::text LIKE '%912345678%' OR detail::text LIKE '%Telegram%'"));

        // A second time: nothing to remove, nothing written.
        Assert.Equal(PhoneUnlinkOutcome.NotLinked, (await w.Admin.UnlinkAsync(player, Reason, w.Actor, Ip, Ct)).Outcome);
        Assert.Equal(1L, await w.Db.ScalarAsync<long>($"SELECT count(*) FROM identity.phone_event WHERE player_id = {player} AND kind = 3"));
        Assert.Equal(1L, await w.Db.ScalarAsync<long>("SELECT count(*) FROM audit.event WHERE action = 'player.phone.unlink'"));

        // The number is free again: another account links it.
        var next = await w.SignUpAsync("phonead04");
        await w.LinkAsync(next, Number);
    }

    [Fact]
    public async Task An_admins_unlink_racing_the_players_own_removes_the_link_once()
    {
        await using var w = await World.CreateAsync(fixture);
        for (var round = 0; round < 6; round++)
        {
            var player = await w.SignUpAsync("phonead1" + round);
            var phone = "8491234560" + round;
            await w.LinkAsync(player, phone, Owner + 10 + round);
            var code = (await w.Phones.IssueUnlinkCodeAsync(player, Ct)).Code!;

            var players = Task.Run(() => w.Phones.UnlinkAsync(player, code, Ct), Ct);
            var admins = Task.Run(() => w.Admin.UnlinkAsync(player, Reason, w.Actor, Ip, Ct), Ct);
            var (mine, theirs) = (await players, (await admins).Outcome);

            Assert.True((mine == UnlinkFate.Unlinked) ^ (theirs == PhoneUnlinkOutcome.Unlinked), $"player {mine}, admin {theirs}");
            Assert.Null(await w.Phones.ReadPhoneAsync(player, Ct));
            Assert.Equal(1L, await w.Db.ScalarAsync<long>($"SELECT count(*) FROM identity.phone_event WHERE player_id = {player} AND kind IN (2, 3)"));
        }
    }

    [Fact]
    public async Task The_bots_day_counts_codes_by_how_they_ended_and_links_made_and_removed()
    {
        await using var w = await World.CreateAsync(fixture);
        var a = await w.SignUpAsync("phonead21");
        var b = await w.SignUpAsync("phonead22");
        await w.LinkAsync(a, Number); // a link code used, a link
        await w.LinkAsync(b, OtherNumber, Owner + 1); // another

        // A dead code: five wrong tries on a third number's live code.
        var c = await w.SignUpAsync("phonead23");
        Assert.Equal(PhoneRequestFate.Requested, (await w.Phones.RequestLinkAsync(c, "84961234567", Ct)).Fate);
        var live = (await w.Phones.IssueLinkCodeAsync(new PhoneShare(Bot, w.NextUpdate(), "84961234567", 5_550_009, 5_550_009), Ct)).Code!;
        for (var i = 0; i < PhonePolicy.WrongTriesPerCode; i++)
        {
            await w.Phones.LinkAsync(c, live == "000000" ? "000001" : "000000", Ct);
        }

        // An unlink code used by the player, one not delivered, and an admin's unlink.
        await w.Phones.UnlinkAsync(a, (await w.Phones.IssueUnlinkCodeAsync(a, Ct)).Code!, Ct);
        Assert.True(await w.Phones.DropUndeliveredAsync((await w.Phones.IssueUnlinkCodeAsync(b, Ct)).CodeId, Ct));
        Assert.Equal(PhoneUnlinkOutcome.Unlinked, (await w.Admin.UnlinkAsync(b, Reason, w.Actor, Ip, Ct)).Outcome);

        var today = await w.Admin.TodayAsync(Ct);
        Assert.Equal(
            new PhoneDayStats(Calendar.BusinessDayOf(w.Clock.GetUtcNow()), 3, 2, 2, 1, 1, 1, 2, 1, 1),
            today);

        // The next business day starts empty.
        w.Clock.Advance(TimeSpan.FromDays(1));
        Assert.Equal(new PhoneDayStats(today.Day.AddDays(1), 0, 0, 0, 0, 0, 0, 0, 0, 0), await w.Admin.TodayAsync(Ct));
    }

    [Fact]
    public async Task Phone_admin_is_a_member_of_nothing_and_the_backoffice_reads_no_phone_table()
    {
        await using var w = await World.CreateAsync(fixture);

        Assert.Equal(0L, await w.Db.ScalarAsync<long>(
            "SELECT count(*) FROM pg_auth_members m WHERE m.member = 'phone_admin'::regrole OR m.roleid = 'phone_admin'::regrole"));
        Assert.Equal(0L, await w.Db.ScalarAsync<long>(
            """
            SELECT count(*) FROM pg_roles WHERE rolname = 'phone_admin'
               AND (rolcanlogin OR rolsuper OR rolcreatedb OR rolcreaterole OR rolreplication OR rolbypassrls OR rolinherit)
            """));

        foreach (var sql in new[]
        {
            "SELECT * FROM identity.phone_link", "SELECT * FROM identity.phone_event", "SELECT * FROM identity.phone_code",
            "DELETE FROM identity.phone_link",
        })
        {
            var refused = await Assert.ThrowsAsync<PostgresException>(() => ExecuteAsync(w.Backoffice, sql));
            Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, refused.SqlState);
        }

        // The runtime role may not call the admin's functions, and writes nothing of an event but its notice.
        foreach (var sql in new[]
        {
            "SELECT * FROM identity.admin_unlink_phone(1, 1, 'x', now())", "SELECT * FROM identity.admin_phone_links()",
            "UPDATE identity.phone_event SET reason = 'x'",
        })
        {
            var refused = await Assert.ThrowsAsync<PostgresException>(() => ExecuteAsync(w.Db.App, sql));
            Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, refused.SqlState);
        }
    }

    /// <summary>
    /// V491 refuses phone_admin with a member or as a member, both ways — the check run again inside a transaction that grants one and is
    /// rolled back, so no other database migrating at the same time ever sees the grant (roles are the cluster's).
    /// </summary>
    [Theory]
    [InlineData("GRANT phone_admin TO phone_admin_probe")]
    [InlineData("GRANT phone_admin_probe TO phone_admin")]
    public async Task The_migration_refuses_phone_admin_with_a_member_or_as_one(string grant)
    {
        await using var w = await World.CreateAsync(fixture);
        var sql = Platform.Infrastructure.Persistence.EmbeddedSql.Read("V491_phone_admin.sql");
        var start = sql.IndexOf("DO $$", StringComparison.Ordinal);
        var check = sql[start..(sql.IndexOf("$$;", start + 5, StringComparison.Ordinal) + 3)];

        await using var connection = await w.Db.Admin.OpenConnectionAsync(Ct);
        await using var transaction = await connection.BeginTransactionAsync(Ct);
        foreach (var step in new[] { "CREATE ROLE phone_admin_probe NOLOGIN", grant })
        {
            await using var command = new NpgsqlCommand(step, connection, transaction);
            await command.ExecuteNonQueryAsync(Ct);
        }

        await using var run = new NpgsqlCommand(check, connection, transaction);
        var refused = await Assert.ThrowsAsync<PostgresException>(() => run.ExecuteNonQueryAsync(Ct));
        Assert.Contains("phone_admin must not be a member of any role, nor have members", refused.MessageText, StringComparison.Ordinal);
        await transaction.RollbackAsync(Ct);
        Assert.Equal(0L, await w.Db.ScalarAsync<long>("SELECT count(*) FROM pg_roles WHERE rolname = 'phone_admin_probe'"));
    }

    private static async Task ExecuteAsync(NpgsqlDataSource source, string sql)
    {
        await using var command = source.CreateCommand(sql);
        await command.ExecuteNonQueryAsync(Ct);
    }

    /// <summary>A database, the runtime's phone store, a backoffice superadmin, and the admin's service as the admin host runs it.</summary>
    private sealed class World : IAsyncDisposable
    {
        private readonly IdentityHarness _h;
        private long _update = 1;

        private World(IdentityHarness h, long actor)
        {
            _h = h;
            Actor = actor;
            Backoffice = NpgsqlDataSource.Create(PostgresFixture.AsBackofficeRole(h.Db.AppConnectionString));
            Phones = new PhoneStore(h.Db.App, h.Clock);
            Admin = new PhoneAdmin(Backoffice, Calendar, h.Clock);
        }

        public TestDatabase Db => _h.Db;

        public ManualClock Clock => _h.Clock;

        public long Actor { get; }

        public NpgsqlDataSource Backoffice { get; }

        public PhoneStore Phones { get; }

        public PhoneAdmin Admin { get; }

        public static async Task<World> CreateAsync(PostgresFixture fixture)
        {
            var h = await IdentityHarness.CreateAsync(fixture);
            await using var insert = h.Db.Admin.CreateCommand(
                """
                INSERT INTO backoffice.admin_user (username, display_name, password_hash, totp_secret, status)
                VALUES ('phoneadmin', 'phoneadmin', 'AQAAAAIAAYagAAAAEPlaceholderHashForGameTestsOnly==', decode(repeat('00', 40), 'hex'), 1)
                RETURNING id
                """);
            return new World(h, (long)(await insert.ExecuteScalarAsync(Ct))!);
        }

        public async Task<long> SignUpAsync(string username) => (await _h.SignUpAsync(username, username + "x")).PlayerId;

        public long NextUpdate() => _update++;

        /// <summary>The player asks for the number, its owner (a Telegram user, its chat the same id) shares it, the player types the code.</summary>
        public async Task LinkAsync(long player, string phone, long telegramUser = Owner)
        {
            Assert.Equal(PhoneRequestFate.Requested, (await Phones.RequestLinkAsync(player, phone, Ct)).Fate);
            var code = (await Phones.IssueLinkCodeAsync(new PhoneShare(Bot, NextUpdate(), phone, telegramUser, telegramUser), Ct)).Code!;
            Assert.Equal(LinkFate.Linked, (await Phones.LinkAsync(player, code, Ct)).Fate);
        }

        public async ValueTask DisposeAsync()
        {
            await Backoffice.DisposeAsync();
            await _h.DisposeAsync();
        }
    }
}
