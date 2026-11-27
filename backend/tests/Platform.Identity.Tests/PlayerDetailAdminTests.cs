using System.Text.Json.Nodes;
using Games.Slots;
using Games.Slots.MiniPoker;
using Microsoft.Extensions.Configuration;
using Npgsql;
using Platform.Core.Identity;
using Platform.Core.Time;
using Platform.Infrastructure.Backoffice;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.Slots;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.TaiXiu;

namespace Platform.Identity.Tests;

/// <summary>
/// The admin's player detail page, part A, against real PostgreSQL through the admin host's role and V540's functions
/// (docs/THIET-KE-CHI-TIET-NGUOI-CHOI.md §2): one player whole — the number, the email and the addresses in full for a superadmin only;
/// its main account's entries each named by its game; its nets by game since an instant; and the functions the page's role alone runs.
/// </summary>
public sealed class PlayerDetailAdminTests(PostgresFixture fixture)
{
    private const string Number = "84912345678";
    private const string Email = "nguyenvana@gmail.com";

    private static readonly BusinessCalendar Calendar = BusinessCalendar.FromTimeZoneId(BusinessCalendar.DefaultTimeZoneId);
    private static readonly int[] OneLine = [0];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_page_reads_one_player_whole_in_full_for_a_superadmin_and_masked_without_addresses_for_an_admin()
    {
        await using var h = await IdentityHarness.CreateAsync(fixture);
        await using var backoffice = NpgsqlDataSource.Create(PostgresFixture.AsBackofficeRole(h.Db.AppConnectionString));
        var admin = new PlayerDetailAdmin(backoffice, Calendar, h.Clock);
        var player = (await h.SignUpAsync("detail01", "detailname1")).PlayerId;
        var other = (await h.SignUpAsync("detail02", "detailname2")).PlayerId;
        await OwnerAsync(h.Db, $"INSERT INTO identity.phone_link (player_id, kind, phone, telegram_user_id, telegram_chat_id, linked_at) VALUES ({player}, 1, '{Number}', 5550001, 5550001, now())");
        await OwnerAsync(h.Db, $"INSERT INTO identity.player_email (player_id, email, set_at) VALUES ({player}, '{Email}', now())");
        await OwnerAsync(h.Db, $"INSERT INTO lobby.mail (player_id, sender, title, content, sent_by) VALUES ({player}, 'Hệ thống', 'Chào mừng', 'Nội dung', 'the tests'), ({other}, 'Hệ thống', 'Thư khác', 'Nội dung', 'the tests')");
        await OwnerAsync(h.Db, $"INSERT INTO audit.event (action, target, detail, client_ip) VALUES ('player.label.set', 'player:{player}', '{{\"label\":3}}', '198.51.100.4'), ('player.label.set', 'player:{other}', NULL, NULL)");

        // A superadmin: everything, in full.
        var full = (await admin.DetailAsync(player, superadmin: true, Ct))!;
        var profile = full["profile"]!.AsObject();
        Assert.Equal(("detail01", "detailname1", (short)1), (Text(profile["username"]), Text(profile["displayName"]), profile["status"]!.GetValue<short>()));
        Assert.Equal("0912345678", Text(profile["phone"]!["phone"]));
        Assert.Equal(Email, Text(profile["email"]!["email"]));
        Assert.Equal(IdentityHarness.Client.Ip!.ToString(), Text(profile["createdIp"]));
        Assert.True(profile["login"]!["live"]!.GetValue<bool>());
        var main = full["money"]!["accounts"]!.AsArray().Single(a => a!["kind"]!.GetValue<short>() == 1)!;
        Assert.Equal(IdentityHarness.Grant, main["balance"]!.GetValue<long>());
        Assert.Empty(full["seats"]!.AsArray());
        // The sign-up's grant is today's one move, of no game.
        var net = Assert.Single(full["today"]!["nets"]!.AsArray())!;
        Assert.Equal((IdentityHarness.Grant, true), (net["net"]!.GetValue<long>(), net["gameId"] is null));

        // An admin: the number and the email masked, no address.
        var masked = (await admin.DetailAsync(player, superadmin: false, Ct))!["profile"]!;
        Assert.Equal(PhoneNumbers.Masked(Number), Text(masked["phone"]!["phone"]));
        Assert.Equal(EmailAddresses.Masked(Email), Text(masked["email"]!["email"]));
        Assert.NotEqual(Email, Text(masked["email"]!["email"]));
        Assert.Null(masked["createdIp"]);

        // Its logins: the address and the device for a superadmin only.
        var login = Assert.Single(await admin.LoginsAsync(player, null, 50, superadmin: true, Ct))!;
        Assert.Equal((IdentityHarness.Client.Ip!.ToString(), IdentityHarness.Client.DeviceId, IdentityHarness.Client.UserAgent),
            (Text(login["ip"]), Text(login["deviceId"]), Text(login["userAgent"])));
        var plain = Assert.Single(await admin.LoginsAsync(player, null, 50, superadmin: false, Ct))!;
        Assert.Equal((null, null, null), (Text(plain["ip"]), Text(plain["deviceId"]), Text(plain["userAgent"])));

        // Its main account's one entry; its mail and its trail, not the other's; the admin's own address for a superadmin only.
        var entry = Assert.Single(await admin.StatementAsync(player, null, 50, Ct))!;
        Assert.Equal((IdentityHarness.Grant, IdentityHarness.Grant), (entry["amount"]!.GetValue<long>(), entry["balanceAfter"]!.GetValue<long>()));
        Assert.Equal("Chào mừng", Text(Assert.Single(await admin.MailAsync(player, null, 50, Ct))!["title"]));
        var act = Assert.Single(await admin.AuditAsync(player, null, 50, superadmin: true, Ct))!;
        Assert.Equal(("player.label.set", "198.51.100.4", 3), (Text(act["action"]), Text(act["ip"]), act["detail"]!["label"]!.GetValue<int>()));
        Assert.Null(Assert.Single(await admin.AuditAsync(player, null, 50, superadmin: false, Ct))!["ip"]);

        Assert.Null(await admin.DetailAsync(player + 1_000_000, superadmin: true, Ct));
    }

    [Fact]
    public async Task The_statement_names_the_game_of_each_entry_and_the_nets_add_up_by_game_since_an_instant()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var backoffice = NpgsqlDataSource.Create(PostgresFixture.AsBackofficeRole(db.AppConnectionString));
        var admin = new PlayerDetailAdmin(backoffice, Calendar, TimeProvider.System);
        Assert.NotNull(await new GameSwitchStore(db.App).SetAsync(MiniPokerMachine.Gid, open: true, "the tests", null, Ct));
        var configuration = new ConfigurationBuilder().Build();
        var store = new SlotSpinStore(db.App, db.Ledger, TimeProvider.System, new CryptoRandomSource(), configuration);
        var player = await new TaiXiuWorld(db).PlayerAsync(10_000_000, Ct);

        var spin = await store.SpinAsync(
            new SlotSpinOrder(await store.NextSpinIdAsync(Ct), Guid.NewGuid(), MiniPokerMachine.Gid, player.Id, player.LoginId, 100, OneLine), Ct);
        Assert.NotNull(spin.Taken);

        // Newest first: the spin, named Mini Poker, then the funds, of no game.
        var statement = await admin.StatementAsync(player.Id, null, 50, Ct);
        Assert.Equal(2, statement.Count);
        Assert.Equal((15, (short?)MiniPokerMachine.Gid), (statement[0]!["refKind"]!.GetValue<int>(), statement[0]!["gameId"]?.GetValue<short>()));
        Assert.Null(statement[1]!["gameId"]);
        var seqOfSpin = statement[0]!["seq"]!.GetValue<long>();
        Assert.Equal(statement[1]!["seq"]!.GetValue<long>(), Assert.Single(await admin.StatementAsync(player.Id, seqOfSpin, 50, Ct))!["seq"]!.GetValue<long>());

        // The nets since this business day: one row a game, the spin's net under Mini Poker.
        var detail = (await admin.DetailAsync(player.Id, superadmin: false, Ct))!;
        var nets = detail["today"]!["nets"]!.AsArray();
        var poker = Assert.Single(nets, n => n!["gameId"]?.GetValue<short>() == MiniPokerMachine.Gid)!;
        Assert.Equal((1L, statement[0]!["amount"]!.GetValue<long>()), (poker["references"]!.GetValue<long>(), poker["net"]!.GetValue<long>()));
        Assert.Equal(10_000_000 + statement[0]!["amount"]!.GetValue<long>(), nets.Sum(n => n!["net"]!.GetValue<long>()));

        // Since a later instant: nothing.
        await using var later = await backoffice.OpenConnectionAsync(Ct);
        await using var command = new NpgsqlCommand("SELECT game.admin_player_nets($1, now() + interval '1 hour')::text", later);
        command.Parameters.AddWithValue(player.Id);
        Assert.Equal("[]", (string)(await command.ExecuteScalarAsync(Ct))!);
    }

    [Fact]
    public async Task Only_the_page_role_runs_the_reads_and_the_game_of_a_reference_is_its_owners_alone()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        foreach (var call in new[]
                 {
                     "identity.admin_player_profile(1)", "game.admin_player_money(1)", "game.admin_player_seats(1)",
                     "identity.admin_player_logins(1, NULL, 1)", "game.admin_player_statement(1, NULL, 1)", "game.admin_player_nets(1, now())",
                     "game.admin_player_lifetime(1)", "game.admin_player_mail(1, NULL, 1)", "game.admin_player_giftcodes(1, NULL, 1)",
                 })
        {
            // The runtime role of the hosts: refused; the admin host's role: runs it.
            await Assert.ThrowsAsync<PostgresException>(() => ScalarAsync(db.App, "SELECT " + call));
            await using var backoffice = NpgsqlDataSource.Create(PostgresFixture.AsBackofficeRole(db.AppConnectionString));
            await ScalarAsync(backoffice, "SELECT " + call);
        }

        await using (var backoffice = NpgsqlDataSource.Create(PostgresFixture.AsBackofficeRole(db.AppConnectionString)))
        {
            var refused = await Assert.ThrowsAsync<PostgresException>(() => ScalarAsync(backoffice, "SELECT game.admin_reference_game(15::smallint, 1)"));
            Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, refused.SqlState);
        }

        // Every function of the page is admin_board_reader's, a definer whose path is pinned.
        var owners = await db.ScalarAsync<string>(
            """
            SELECT string_agg(DISTINCT pg_get_userbyid(p.proowner) || ':' || p.prosecdef || ':' || (p.proconfig IS NOT NULL), ',')
              FROM pg_proc AS p
             WHERE p.proname IN ('admin_player_profile', 'admin_player_money', 'admin_player_seats', 'admin_player_logins', 'admin_player_statement',
                                 'admin_player_nets', 'admin_player_lifetime', 'admin_player_mail', 'admin_player_giftcodes', 'admin_reference_game')
            """);
        Assert.Equal("admin_board_reader:true:true", owners);
    }

    private static string? Text(JsonNode? node) => node?.GetValue<string>();

    private static async Task OwnerAsync(TestDatabase db, string sql)
    {
        await using var command = db.Admin.CreateCommand(sql);
        await command.ExecuteNonQueryAsync(Ct);
    }

    private static async Task<object?> ScalarAsync(NpgsqlDataSource source, string sql)
    {
        await using var command = source.CreateCommand(sql);
        return await command.ExecuteScalarAsync(Ct);
    }
}
