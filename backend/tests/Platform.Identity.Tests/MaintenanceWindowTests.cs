using System.Net;
using Npgsql;
using NpgsqlTypes;
using Platform.Core.Cluster;
using Platform.Core.Identity;
using Platform.Core.Time;
using Platform.Infrastructure.Backoffice;
using Platform.Infrastructure.Maintenance;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Identity.Tests;

/// <summary>
/// The maintenance schedule (B10, V561, docs/THIET-KE-VONG-DOI-DU-LIEU.md §23) against real PostgreSQL: the page writes a window once per
/// request and refuses one that cannot run; two windows of one target never overlap while in force, whoever writes them; the worker closes a
/// game at its window's start through the one switch path and opens it again at its end only while that close is still its own; the site's
/// window ends the login of every person off the pass list — never a bot's or a crowd pool's — and the sign-in refuses such a person by the
/// database's clock, the worker running or not; the pass list holds persons by their exact name; the roles are what V561 says.
/// </summary>
public sealed class MaintenanceWindowTests(PostgresFixture fixture)
{
    private static readonly IPAddress Ip = IPAddress.Parse("203.0.113.11");

    private static readonly BusinessCalendar Calendar = BusinessCalendar.FromTimeZoneId(BusinessCalendar.DefaultTimeZoneId);

    private static readonly MaintenancePass Nothing = new(0, 0, 0, 0, 0, 0, 0, 0);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_roles_are_what_V561_says()
    {
        await using var w = await World.CreateAsync(fixture);
        Assert.Equal(0L, await w.Db.ScalarAsync<long>(
            "SELECT count(*) FROM pg_auth_members AS m WHERE m.member = 'maintenance_admin'::regrole OR m.roleid = 'maintenance_admin'::regrole"));
        Assert.Equal(0L, await w.Db.ScalarAsync<long>(
            """
            SELECT count(*) FROM pg_roles WHERE rolname = 'maintenance_admin'
               AND (rolcanlogin OR rolsuper OR rolcreatedb OR rolcreaterole OR rolreplication OR rolbypassrls OR rolinherit)
            """));
        Assert.Equal(4L, await w.Db.ScalarAsync<long>(
            """
            SELECT count(*) FROM pg_proc AS p
             WHERE p.pronamespace = 'game'::regnamespace AND p.proname LIKE 'admin\_%maintenance\_%' AND p.prosecdef
               AND p.proowner = 'maintenance_admin'::regrole AND p.proconfig = ARRAY['search_path=pg_catalog, pg_temp']
               AND has_function_privilege('backoffice_app', p.oid, 'EXECUTE')
               AND NOT has_function_privilege('platform_app', p.oid, 'EXECUTE')
               AND NOT EXISTS (SELECT 1 FROM aclexplode(p.proacl) AS a WHERE a.grantee = 0)
            """));

        // The runtime role (the worker, the sign-in, the ticker) reads both and writes a window's progress — never its content, a cancel, a
        // window of its own or the pass list.
        foreach (var sql in new[]
                 {
                     "INSERT INTO game.maintenance_window (request_id, starts_at, ends_at, created_by, created_by_name) VALUES (gen_random_uuid(), now() + interval '1 hour', now() + interval '2 hours', 1, 'x')",
                     "UPDATE game.maintenance_window SET ends_at = now()",
                     "UPDATE game.maintenance_window SET cancelled_at = now()",
                     "DELETE FROM game.maintenance_window",
                     "INSERT INTO game.maintenance_pass (player_id, added_by_name) VALUES (1, 'x')",
                     "DELETE FROM game.maintenance_pass",
                     "SELECT game.admin_remove_maintenance_pass(1, 1)",
                 })
        {
            await using var command = w.Db.App.CreateCommand(sql);
            Assert.Equal("42501", (await Assert.ThrowsAsync<PostgresException>(() => command.ExecuteNonQueryAsync(Ct))).SqlState);
        }

        // The admin host reads both and writes them only through the functions (audited by the page).
        foreach (var sql in new[]
                 {
                     "INSERT INTO game.maintenance_window (request_id, starts_at, ends_at, created_by, created_by_name) VALUES (gen_random_uuid(), now() + interval '1 hour', now() + interval '2 hours', 1, 'x')",
                     "UPDATE game.maintenance_window SET cancelled_at = now()",
                     "UPDATE game.maintenance_window SET began_at = now()",
                     "INSERT INTO game.maintenance_pass (player_id, added_by_name) VALUES (1, 'x')",
                     "DELETE FROM game.maintenance_pass",
                 })
        {
            await using var command = w.Backoffice.CreateCommand(sql);
            Assert.Equal("42501", (await Assert.ThrowsAsync<PostgresException>(() => command.ExecuteNonQueryAsync(Ct))).SqlState);
        }

        await using (var reads = w.Backoffice.CreateCommand(
            "SELECT (SELECT count(*) FROM game.maintenance_window) + (SELECT count(*) FROM game.maintenance_pass)"))
        {
            Assert.Equal(0L, await reads.ExecuteScalarAsync(Ct));
        }

        // A bot is never on the pass list, whoever writes it: its row is no person's, and the list says kind 1.
        var bot = await w.H.Service.ProvisionBotAsync("botpassx01", "botpassshow1", Ct);
        Assert.True(bot.Succeeded, bot.Error?.Message);
        await using (var asPerson = w.Db.Admin.CreateCommand($"INSERT INTO game.maintenance_pass (player_id, added_by_name) VALUES ({bot.Value}, 'test')"))
        {
            Assert.Equal("fk_maintenance_pass_player", (await Assert.ThrowsAsync<PostgresException>(() => asPerson.ExecuteNonQueryAsync(Ct))).ConstraintName);
        }

        await using (var asBot = w.Db.Admin.CreateCommand($"INSERT INTO game.maintenance_pass (player_id, kind, added_by_name) VALUES ({bot.Value}, 2, 'test')"))
        {
            Assert.Equal("ck_maintenance_pass_person", (await Assert.ThrowsAsync<PostgresException>(() => asBot.ExecuteNonQueryAsync(Ct))).ConstraintName);
        }
    }

    [Fact]
    public async Task The_seed_lets_in_the_owners_accounts_by_their_exact_names_alone()
    {
        // Mutations: a pattern for the names (LIKE 'admingame%') lets admingame5, admingame10 and admingame44 in; dropping "kind = 1" fails
        // the migration on the bot named admingame3 (its row is no person's: the foreign key refuses it).
        await fixture.MigrateThroughAsync(
            "20261212100000_BackgroundTasks",
            async owner =>
            {
                await using var insert = owner.CreateCommand(
                    """
                    WITH v AS MATERIALIZED (
                        SELECT nextval('identity.player_id_seq') AS id, t.kind, t.username, t.code
                          FROM (VALUES (1, 'admingame', 'seedaa22'), (1, 'admingame2', 'seedaa23'), (2, 'admingame3', 'seedaa24'),
                                       (1, 'admingame4', 'seedaa25'), (1, 'admingame5', 'seedaa26'), (1, 'admingame10', 'seedaa27'),
                                       (1, 'admingame44', 'seedaa28'), (1, 'xadmingame', 'seedaa29')) AS t (kind, username, code))
                    INSERT INTO identity.player (id, kind, username, display_name, password_hash, invite_code, referral_path)
                    SELECT v.id, v.kind::smallint, v.username, v.username || 'x', 'AQAAAAIAAYagAAAAEPlaceholderHashForSeedTestsOnly==', v.code,
                           text2ltree(v.id::text)
                      FROM v
                    """);
                Assert.Equal(8, await insert.ExecuteNonQueryAsync(Ct));
            },
            async owner =>
            {
                await using var read = owner.CreateCommand(
                    """
                    SELECT string_agg(p.username || ' ' || coalesce(mp.added_by::text, '-') || ' ' || mp.added_by_name, ',' ORDER BY p.username)
                      FROM game.maintenance_pass AS mp
                      JOIN identity.player AS p ON p.id = mp.player_id
                    """);
                Assert.Equal("admingame - migration V561,admingame2 - migration V561,admingame4 - migration V561", await read.ExecuteScalarAsync(Ct));
            });
    }

    [Fact]
    public async Task A_window_is_written_once_for_its_request_and_refused_when_it_cannot_run()
    {
        await using var w = await World.CreateAsync(fixture);
        var t = Soon();
        Assert.Equal(MaintenanceCreateOutcome.StartsPast, (await w.CreateAsync(Guid.NewGuid(), 2, t.AddHours(-2), t.AddHours(1))).Outcome);
        Assert.Equal(MaintenanceCreateOutcome.BadPeriod, (await w.CreateAsync(Guid.NewGuid(), 2, t.AddHours(2), t.AddHours(1))).Outcome);
        Assert.Equal(MaintenanceCreateOutcome.BadPeriod, (await w.CreateAsync(Guid.NewGuid(), 2, t.AddHours(1), t.AddHours(1))).Outcome);
        Assert.Equal(MaintenanceCreateOutcome.BadPeriod, (await w.CreateAsync(Guid.NewGuid(), null, t.AddHours(1), t.AddHours(1).AddDays(7).AddSeconds(1))).Outcome);
        Assert.Equal(MaintenanceCreateOutcome.NoGame, (await w.CreateAsync(Guid.NewGuid(), 9999, t.AddHours(1), t.AddHours(2))).Outcome);
        Assert.Equal(MaintenanceCreateOutcome.BadNote, (await w.CreateAsync(Guid.NewGuid(), 2, t.AddHours(1), t.AddHours(2), new string('x', 201))).Outcome);
        Assert.Equal(0L, await w.Db.ScalarAsync<long>("SELECT count(*) FROM game.maintenance_window"));

        var request = Guid.NewGuid();
        var created = await w.CreateAsync(request, 2, t.AddHours(1), t.AddHours(3), "  Nâng cấp bàn  ");
        Assert.Equal(MaintenanceCreateOutcome.Created, created.Outcome);
        var window = created.Window!;
        Assert.Equal(
            ((short?)2, "Sâm Lốc", "Nâng cấp bàn", "scheduled", World.AdminName, t.AddHours(1), t.AddHours(3)),
            (window.GameId, window.Target, window.Note, window.State, window.CreatedBy, window.StartsAt, window.EndsAt));

        // Sent again unchanged: the first answer. Another window under its request id: refused, whatever differs.
        var replayed = await w.CreateAsync(request, 2, t.AddHours(1), t.AddHours(3), "  Nâng cấp bàn  ");
        Assert.Equal((MaintenanceCreateOutcome.Replayed, window.Id), (replayed.Outcome, replayed.Window!.Id));
        Assert.Equal(MaintenanceCreateOutcome.Conflict, (await w.CreateAsync(request, 2, t.AddHours(1), t.AddHours(4), "Nâng cấp bàn")).Outcome);
        Assert.Equal(MaintenanceCreateOutcome.Conflict, (await w.CreateAsync(request, 4, t.AddHours(1), t.AddHours(3), "Nâng cấp bàn")).Outcome);
        Assert.Equal(MaintenanceCreateOutcome.Conflict, (await w.CreateAsync(request, 2, t.AddHours(1), t.AddHours(3), null)).Outcome);

        // The whole site's, an empty note none.
        var site = await w.CreateAsync(Guid.NewGuid(), null, t.AddHours(5), t.AddHours(6), "   ");
        Assert.Equal((MaintenanceCreateOutcome.Created, "Toàn hệ thống", (string?)null), (site.Outcome, site.Window!.Target, site.Window.Note));

        // Audited once each, by the admin; neither the replay nor a refusal.
        Assert.Equal(
            $"maintenance.window.create maintenance_window:{window.Id},maintenance.window.create maintenance_window:{site.Window.Id}",
            await w.AuditAsync());
    }

    [Fact]
    public async Task Two_windows_of_one_target_never_overlap_while_in_force()
    {
        // Mutation: dropping ex_maintenance_window_overlap turns the first refusal into a second window of game 2.
        await using var w = await World.CreateAsync(fixture);
        await w.SwitchByHandAsync(7, open: true, "test");
        var t = Soon();
        var first = (await w.CreateAsync(Guid.NewGuid(), 2, t.AddHours(1), t.AddHours(3))).Window!.Id;
        Assert.Equal((MaintenanceCreateOutcome.Overlaps, (long?)first), Of(await w.CreateAsync(Guid.NewGuid(), 2, t.AddHours(2), t.AddHours(4))));
        Assert.Equal(MaintenanceCreateOutcome.Created, (await w.CreateAsync(Guid.NewGuid(), 4, t.AddHours(2), t.AddHours(4))).Outcome); // another game
        var site = (await w.CreateAsync(Guid.NewGuid(), null, t.AddHours(2), t.AddHours(4))).Window!.Id;                         // the site: its own
        Assert.Equal((MaintenanceCreateOutcome.Overlaps, (long?)site), Of(await w.CreateAsync(Guid.NewGuid(), null, t.AddHours(3), t.AddHours(5))));
        Assert.Equal(MaintenanceCreateOutcome.Created, (await w.CreateAsync(Guid.NewGuid(), 2, t.AddHours(3), t.AddHours(5))).Outcome); // back to back

        // Written as the owner, past the page and its functions: the same constraint.
        var exception = await Assert.ThrowsAsync<PostgresException>(() => w.InsertAsync(null, t.AddHours(3), t.AddHours(4)));
        Assert.Equal("ex_maintenance_window_overlap", exception.ConstraintName);

        // Cancelled before its start: its time is free again.
        Assert.Equal(MaintenanceCancelOutcome.Cancelled, (await w.Page.CancelAsync(first, w.Admin, Ip, Ct)).Outcome);
        Assert.Equal(MaintenanceCreateOutcome.Created, (await w.CreateAsync(Guid.NewGuid(), 2, t.AddHours(1), t.AddHours(2))).Outcome);

        // Cancelled while it runs: its time is held until the worker has ended it — its game's switch waits for it to be opened again.
        var running = await w.WindowAsync(7, "-1 minute", "2 hours");
        Assert.Equal(Nothing with { Closed = 1 }, await w.PassAsync());
        Assert.Equal(MaintenanceCancelOutcome.Cancelled, (await w.Page.CancelAsync(running, w.Admin, Ip, Ct)).Outcome);
        Assert.Equal((MaintenanceCreateOutcome.Overlaps, (long?)running), Of(await w.CreateAsync(Guid.NewGuid(), 7, t.AddHours(1), t.AddHours(1.5))));
        Assert.Equal(Nothing with { Reopened = 1 }, await w.PassAsync());
        Assert.Equal(MaintenanceCreateOutcome.Created, (await w.CreateAsync(Guid.NewGuid(), 7, t.AddHours(1), t.AddHours(1.5))).Outcome);
    }

    [Fact]
    public async Task A_game_window_closes_its_game_at_its_start_and_opens_it_again_at_its_end()
    {
        // Mutation: reading the note as a string that is always there (the worker before its fix) throws at the first pass on the bare
        // window — its game stays open through the whole window.
        await using var w = await World.CreateAsync(fixture);
        await w.SwitchByHandAsync(2, open: true, "test");
        await w.SwitchByHandAsync(4, open: true, "test");
        var bare = await w.WindowAsync(2, "-1 minute", "1 hour"); // no note: the page sends none for an empty field
        var noted = await w.WindowAsync(4, "-1 minute", "1 hour", "Nâng cấp");

        Assert.Equal(Nothing with { Closed = 2 }, await w.PassAsync());
        Assert.Equal((false, $"schedule:{bare}", $"Lịch bảo trì (#{bare})"), await w.SwitchAsync(2));
        Assert.Equal((false, $"schedule:{noted}", $"Lịch bảo trì: Nâng cấp (#{noted})"), await w.SwitchAsync(4));
        Assert.True(await w.Db.ScalarAsync<bool>("SELECT bool_and(began_at IS NOT NULL AND closed_switch AND ended_at IS NULL) FROM game.maintenance_window"));
        Assert.Equal(Nothing, await w.PassAsync()); // made again: nothing more

        await w.OwnerAsync($"UPDATE game.maintenance_window SET ends_at = clock_timestamp() - interval '1 second' WHERE id IN ({bare}, {noted})");
        Assert.Equal(Nothing with { Reopened = 2 }, await w.PassAsync());
        Assert.Equal((true, $"schedule:{bare}", $"Hết lịch bảo trì (#{bare})"), await w.SwitchAsync(2));
        Assert.Equal((true, $"schedule:{noted}", $"Hết lịch bảo trì (#{noted})"), await w.SwitchAsync(4));
        Assert.Equal(Nothing, await w.PassAsync());
        Assert.Equal(["ended", "ended"], (await w.Page.ReadAsync(Ct)).Windows.Select(line => line.State));
    }

    [Fact]
    public async Task A_game_closed_or_changed_by_hand_is_left_as_it_is()
    {
        // Mutation: dropping the "still closed by this window" check reopens game 4, which an admin closed again by hand.
        await using var w = await World.CreateAsync(fixture);
        await w.SwitchByHandAsync(2, open: false, "admin:owner"); // closed before its window: not the window's to open again
        await w.SwitchByHandAsync(4, open: true, "test");
        await w.SwitchByHandAsync(5, open: true, "test");
        var before = await w.WindowAsync(2, "-1 minute", "1 hour");
        await w.WindowAsync(4, "-1 minute", "1 hour");
        await w.WindowAsync(5, "-1 minute", "1 hour");

        Assert.Equal(Nothing with { Closed = 2, FoundClosed = 1 }, await w.PassAsync());
        Assert.Equal((false, "admin:owner", ""), await w.SwitchAsync(2));
        Assert.False(await w.Db.ScalarAsync<bool>($"SELECT closed_switch FROM game.maintenance_window WHERE id = {before}"));

        await w.SwitchByHandAsync(4, open: true, "admin:owner");  // opened by hand, and closed again
        await w.SwitchByHandAsync(4, open: false, "admin:owner");
        await w.SwitchByHandAsync(5, open: true, "admin:owner");  // opened by hand
        await w.OwnerAsync("UPDATE game.maintenance_window SET ends_at = clock_timestamp() - interval '1 second'");

        Assert.Equal(Nothing with { LeftAlone = 3 }, await w.PassAsync());
        Assert.Equal((false, "admin:owner", ""), await w.SwitchAsync(2));
        Assert.Equal((false, "admin:owner", ""), await w.SwitchAsync(4));
        Assert.Equal((true, "admin:owner", ""), await w.SwitchAsync(5));
    }

    [Fact]
    public async Task A_window_cancelled_before_its_start_never_runs_one_cancelled_while_it_runs_ends_at_the_next_pass_and_one_never_seen_is_missed()
    {
        await using var w = await World.CreateAsync(fixture);
        foreach (short game in (short[])[2, 4, 5])
        {
            await w.SwitchByHandAsync(game, open: true, "test");
        }

        var t = Soon();
        var early = (await w.CreateAsync(Guid.NewGuid(), 2, t.AddHours(1), t.AddHours(2))).Window!.Id;
        Assert.Equal(MaintenanceCancelOutcome.Cancelled, (await w.Page.CancelAsync(early, w.Admin, Ip, Ct)).Outcome);
        Assert.Equal(MaintenanceCancelOutcome.AlreadyCancelled, (await w.Page.CancelAsync(early, w.Admin, Ip, Ct)).Outcome);
        await w.OwnerAsync($"UPDATE game.maintenance_window SET starts_at = clock_timestamp() - interval '1 minute' WHERE id = {early}"); // its start comes

        var running = await w.WindowAsync(4, "-1 minute", "1 hour");
        var missed = await w.WindowAsync(5, "-2 hours", "-1 hour"); // its time went by while no worker ran
        Assert.Equal(Nothing with { Closed = 1, Missed = 1 }, await w.PassAsync());
        Assert.Equal((true, "test", ""), await w.SwitchAsync(2));
        Assert.Equal((true, "test", ""), await w.SwitchAsync(5));

        var (cancelled, line) = await w.Page.CancelAsync(running, w.Admin, Ip, Ct);
        Assert.Equal((MaintenanceCancelOutcome.Cancelled, "ending"), (cancelled, line!.State));
        Assert.Equal(Nothing with { Reopened = 1 }, await w.PassAsync());
        Assert.True((await w.SwitchAsync(4)).Open);

        Assert.Equal(MaintenanceCancelOutcome.AlreadyOver, (await w.Page.CancelAsync(missed, w.Admin, Ip, Ct)).Outcome);
        Assert.Equal(MaintenanceCancelOutcome.AlreadyCancelled, (await w.Page.CancelAsync(running, w.Admin, Ip, Ct)).Outcome);
        Assert.Equal(MaintenanceCancelOutcome.NotFound, (await w.Page.CancelAsync(999_999, w.Admin, Ip, Ct)).Outcome);
        var states = (await w.Page.ReadAsync(Ct)).Windows.ToDictionary(window => window.Id, window => window.State);
        Assert.Equal(("cancelled", "ended", "missed"), (states[early], states[running], states[missed]));
        Assert.Equal(
            $"maintenance.window.create maintenance_window:{early},maintenance.window.cancel maintenance_window:{early},maintenance.window.cancel maintenance_window:{running}",
            await w.AuditAsync());
    }

    [Fact]
    public async Task The_sites_window_ends_every_persons_login_off_the_pass_list_and_refuses_their_sign_in_whether_the_worker_runs_or_not()
    {
        // Mutations: dropping "p.kind = 1" ends the bot's and the crowd pool's logins; dropping the pass list's NOT EXISTS ends the owner's
        // (in the worker) or refuses the owner's sign-in (in the sign-in).
        await using var w = await World.CreateAsync(fixture);
        var ann = await w.H.SignUpAsync("annmaint01", "annshow001");
        var bob = await w.H.SignUpAsync("bobmaint01", "bobshow001");
        await w.OwnerAsync($"UPDATE identity.player SET username = 'e2e' || lpad(id::text, 9, '0'), is_test_account = true WHERE id = {bob.PlayerId}");
        var own = await w.H.SignUpAsync("ownmaint01", "ownshow001");
        Assert.Equal(MaintenancePassOutcome.Done, (await w.Page.AddPassAsync("  OWNMAINT01 ", "chủ", w.Admin, Ip, Ct)).Outcome);
        var bot = await w.H.Service.ProvisionBotAsync("botmaint01", "botshow001", Ct);
        var pool = await w.H.Service.ProvisionCrowdPoolAsync("poolmaint01", "poolshow01", Ct);
        Assert.True(bot.Succeeded && pool.Succeeded);
        var annLogin = await w.LiveLoginAsync(ann.PlayerId);
        var bobLogin = await w.LiveLoginAsync(bob.PlayerId); // a test account: not let in either, unless the owner adds it
        var site = await w.WindowAsync(null, "-1 minute", "1 hour");
        var ends = new DateTimeOffset(DateTime.SpecifyKind(
            await w.Db.ScalarAsync<DateTime>($"SELECT ends_at FROM game.maintenance_window WHERE id = {site}"), DateTimeKind.Utc));

        // Before any pass: the sign-in judges the window by the database's clock — after the password, and only for whoever is not let in.
        var refused = await w.H.Service.SignInAsync("annmaint01", "secret123", IdentityHarness.Client, Ct);
        Assert.Equal((IdentityFailure.Maintenance, IdentityMessages.MaintenanceUntil(ends, Calendar)), (refused.Error!.Failure, refused.Error.Message));
        Assert.Equal(IdentityFailure.WrongCredentials, (await w.H.Service.SignInAsync("annmaint01", "wrong1234", IdentityHarness.Client, Ct)).Error!.Failure);
        Assert.True((await w.H.Service.SignInAsync("ownmaint01", "secret123", IdentityHarness.Client, Ct)).Succeeded);
        long[] untouched = [await w.LiveLoginAsync(own.PlayerId), await w.LiveLoginAsync(bot.Value), await w.LiveLoginAsync(pool.Value)];

        Assert.Equal(Nothing with { SiteBegun = 1, Revoked = 2 }, await w.PassAsync());
        Assert.Equal("9,9", await w.Db.ScalarAsync<string>(
            $"SELECT string_agg(revoke_reason::text, ',' ORDER BY id) FROM identity.login WHERE id IN ({annLogin}, {bobLogin}) AND revoked_at IS NOT NULL"));
        Assert.Equal(3L, await w.Db.ScalarAsync<long>(
            $"SELECT count(*) FROM identity.login WHERE id IN ({string.Join(", ", untouched)}) AND revoked_at IS NULL"));
        var told = Assert.Single(w.H.Bus.Published.OfType<LoginsEnded>(), e => e.Reason == LoginEnd.Maintenance);
        Assert.Equal([annLogin, bobLogin], told.LoginIds.Order());
        Assert.Equal(LoginEnd.Maintenance, (await w.H.Service.CheckLoginsAsync([annLogin], Ct))[annLogin]);

        Assert.Equal(Nothing, await w.PassAsync()); // nothing more to end, nothing told again
        Assert.Single(w.H.Bus.Published.OfType<LoginsEnded>(), e => e.Reason == LoginEnd.Maintenance);

        // Cancelled while it runs: in at once, before any pass; the next pass ends it.
        Assert.Equal(MaintenanceCancelOutcome.Cancelled, (await w.Page.CancelAsync(site, w.Admin, Ip, Ct)).Outcome);
        Assert.True((await w.H.Service.SignInAsync("annmaint01", "secret123", IdentityHarness.Client, Ct)).Succeeded);
        Assert.Equal(Nothing with { SiteEnded = 1 }, await w.PassAsync());
    }

    [Fact]
    public async Task The_pass_list_holds_persons_by_their_name_and_each_change_is_audited()
    {
        await using var w = await World.CreateAsync(fixture);
        var ann = await w.H.SignUpAsync("annpass001", "annpshow01");
        var bob = await w.H.SignUpAsync("bobpass001", "bobpshow01");
        var bot = await w.H.Service.ProvisionBotAsync("botpass001", "botpshow01", Ct);
        Assert.True(bot.Succeeded, bot.Error?.Message);

        Assert.Equal((MaintenancePassOutcome.Done, (long?)ann.PlayerId), Of(await w.Page.AddPassAsync("  ANNPASS001\t", "  chủ  ", w.Admin, Ip, Ct)));
        Assert.Equal((MaintenancePassOutcome.Unchanged, (long?)ann.PlayerId), Of(await w.Page.AddPassAsync("annpass001", null, w.Admin, Ip, Ct)));
        Assert.Equal(MaintenancePassOutcome.NotFound, (await w.Page.AddPassAsync("nobody0001", null, w.Admin, Ip, Ct)).Outcome);
        Assert.Equal(MaintenancePassOutcome.NotFound, (await w.Page.AddPassAsync("botpass001", null, w.Admin, Ip, Ct)).Outcome); // a bot is no person
        Assert.Equal(MaintenancePassOutcome.BadRequest, (await w.Page.AddPassAsync("  ", null, w.Admin, Ip, Ct)).Outcome);
        Assert.Equal(MaintenancePassOutcome.BadRequest, (await w.Page.AddPassAsync("annpass001", new string('x', 201), w.Admin, Ip, Ct)).Outcome);

        var view = await w.Page.ReadAsync(Ct);
        var pass = Assert.Single(view.Passes);
        Assert.Equal((ann.PlayerId, "annpass001", World.AdminName, "chủ"), (pass.PlayerId, pass.Username, pass.AddedBy, pass.Note));
        Assert.Contains(view.Others, other => other.PlayerId == bob.PlayerId);
        Assert.DoesNotContain(view.Others, other => other.PlayerId == ann.PlayerId || other.PlayerId == bot.Value);
        Assert.Equal(view.Others.Count, view.OthersCount);

        Assert.Equal(MaintenancePassOutcome.Done, (await w.Page.RemovePassAsync(ann.PlayerId, w.Admin, Ip, Ct)).Outcome);
        Assert.Equal(MaintenancePassOutcome.Unchanged, (await w.Page.RemovePassAsync(ann.PlayerId, w.Admin, Ip, Ct)).Outcome);
        Assert.Empty((await w.Page.ReadAsync(Ct)).Passes);
        Assert.Equal($"maintenance.pass.add player:{ann.PlayerId},maintenance.pass.remove player:{ann.PlayerId}", await w.AuditAsync());
    }

    [Fact]
    public void A_windows_state_is_read_from_its_row()
    {
        var now = new DateTimeOffset(2026, 12, 12, 10, 0, 0, TimeSpan.Zero);
        DateTimeOffset At(int hours) => now.AddHours(hours);
        Assert.Equal(MaintenanceWindowState.Scheduled, MaintenanceScheduleAdmin.StateOf(now, At(1), At(2), null, null, null));
        Assert.Equal(MaintenanceWindowState.Running, MaintenanceScheduleAdmin.StateOf(now, At(-1), At(1), null, null, null)); // the clock says so
        Assert.Equal(MaintenanceWindowState.Running, MaintenanceScheduleAdmin.StateOf(now, At(-1), At(1), null, At(-1), null));
        Assert.Equal(MaintenanceWindowState.Ending, MaintenanceScheduleAdmin.StateOf(now, At(-2), At(-1), null, At(-2), null)); // the worker to end it
        Assert.Equal(MaintenanceWindowState.Ending, MaintenanceScheduleAdmin.StateOf(now, At(-1), At(1), At(0), At(-1), null)); // cancelled running
        Assert.Equal(MaintenanceWindowState.Cancelled, MaintenanceScheduleAdmin.StateOf(now, At(1), At(2), At(0), null, null));
        Assert.Equal(MaintenanceWindowState.Missed, MaintenanceScheduleAdmin.StateOf(now, At(-2), At(-1), null, null, null));
        Assert.Equal(MaintenanceWindowState.Missed, MaintenanceScheduleAdmin.StateOf(now, At(-2), At(-1), null, null, At(0)));
        Assert.Equal(MaintenanceWindowState.Ended, MaintenanceScheduleAdmin.StateOf(now, At(-2), At(-1), null, At(-2), At(0)));
        Assert.Equal(MaintenanceWindowState.Ended, MaintenanceScheduleAdmin.StateOf(now, At(-2), At(1), At(-1), At(-2), At(0))); // ran, cancelled
    }

    /// <summary>A whole second just after now: the base of a test's times, so two of them made apart are the same instant.</summary>
    private static DateTimeOffset Soon() => DateTimeOffset.FromUnixTimeSeconds(DateTimeOffset.UtcNow.ToUnixTimeSeconds() + 1);

    private static (MaintenanceCreateOutcome, long?) Of(MaintenanceCreateResult result) => (result.Outcome, result.Overlapping);

    private static (MaintenancePassOutcome, long?) Of(MaintenancePassResult result) => (result.Outcome, result.PlayerId);

    /// <summary>A migrated database, the page's service as the admin host's role, the worker's store as the runtime role.</summary>
    private sealed class World : IAsyncDisposable
    {
        public const string AdminName = "scheduleadmin";

        private World(IdentityHarness h, AdminPrincipal admin)
        {
            H = h;
            Admin = admin;
            Backoffice = NpgsqlDataSource.Create(PostgresFixture.AsBackofficeRole(h.Db.AppConnectionString));
            Page = new MaintenanceScheduleAdmin(Backoffice);
            Store = new MaintenanceWindowStore(h.Db.App, h.Bus);
        }

        public IdentityHarness H { get; }

        public TestDatabase Db => H.Db;

        public AdminPrincipal Admin { get; }

        public NpgsqlDataSource Backoffice { get; }

        public MaintenanceScheduleAdmin Page { get; }

        public MaintenanceWindowStore Store { get; }

        public static async Task<World> CreateAsync(PostgresFixture fixture)
        {
            var h = await IdentityHarness.CreateAsync(fixture);
            await using var insert = h.Db.Admin.CreateCommand(
                $"""
                INSERT INTO backoffice.admin_user (username, display_name, password_hash, totp_secret, status)
                VALUES ('{AdminName}', '{AdminName}', 'AQAAAAIAAYagAAAAEPlaceholderHashForGameTestsOnly==', decode(repeat('00', 40), 'hex'), 1)
                RETURNING id
                """);
            return new World(h, new AdminPrincipal((long)(await insert.ExecuteScalarAsync(Ct))!, AdminName, AdminName, IsSuperadmin: true));
        }

        public Task<MaintenanceCreateResult> CreateAsync(Guid request, short? game, DateTimeOffset startsAt, DateTimeOffset endsAt, string? note = null) =>
            Page.CreateAsync(request, game, startsAt, endsAt, note, Admin, Ip, Ct);

        /// <summary>A window written as the owner, its times from the database's clock: one the page could not write (its start gone by).</summary>
        public async Task<long> WindowAsync(short? game, string startsIn, string endsIn, string? note = null)
        {
            await using var command = Db.Admin.CreateCommand(
                """
                INSERT INTO game.maintenance_window (request_id, game_id, starts_at, ends_at, note, created_by, created_by_name)
                VALUES (gen_random_uuid(), $1, clock_timestamp() + $2::interval, clock_timestamp() + $3::interval, $4, $5, $6)
                RETURNING id
                """);
            command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = game is { } id ? id : DBNull.Value });
            command.Parameters.Add(new NpgsqlParameter<string> { TypedValue = startsIn });
            command.Parameters.Add(new NpgsqlParameter<string> { TypedValue = endsIn });
            command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = (object?)note ?? DBNull.Value });
            command.Parameters.Add(new NpgsqlParameter<long> { TypedValue = Admin.UserId });
            command.Parameters.Add(new NpgsqlParameter<string> { TypedValue = AdminName });
            return (long)(await command.ExecuteScalarAsync(Ct))!;
        }

        /// <summary>A window written as the owner at these times.</summary>
        public async Task InsertAsync(short? game, DateTimeOffset startsAt, DateTimeOffset endsAt)
        {
            await using var command = Db.Admin.CreateCommand(
                """
                INSERT INTO game.maintenance_window (request_id, game_id, starts_at, ends_at, created_by, created_by_name)
                VALUES (gen_random_uuid(), $1, $2, $3, $4, 'test')
                """);
            command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = game is { } id ? id : DBNull.Value });
            command.Parameters.Add(new NpgsqlParameter<DateTimeOffset> { TypedValue = startsAt });
            command.Parameters.Add(new NpgsqlParameter<DateTimeOffset> { TypedValue = endsAt });
            command.Parameters.Add(new NpgsqlParameter<long> { TypedValue = Admin.UserId });
            await command.ExecuteNonQueryAsync(Ct);
        }

        public async Task OwnerAsync(string sql)
        {
            await using var command = Db.Admin.CreateCommand(sql);
            await command.ExecuteNonQueryAsync(Ct);
        }

        /// <summary>A game's switch set as an admin sets it by hand (its note none).</summary>
        public Task SwitchByHandAsync(short game, bool open, string by) => OwnerAsync(
            $"UPDATE game.game_switch SET open = {(open ? "true" : "false")}, changed_at = clock_timestamp(), changed_by = '{by}', note = NULL WHERE game_id = {game}");

        /// <summary>A game's switch: open, by whom, its note ("" for none).</summary>
        public async Task<(bool Open, string By, string Note)> SwitchAsync(short game)
        {
            await using var command = Db.Admin.CreateCommand($"SELECT open, coalesce(changed_by, ''), coalesce(note, '') FROM game.game_switch WHERE game_id = {game}");
            await using var reader = await command.ExecuteReaderAsync(Ct);
            Assert.True(await reader.ReadAsync(Ct));
            return (reader.GetBoolean(0), reader.GetString(1), reader.GetString(2));
        }

        public Task<long> LiveLoginAsync(long player) =>
            Db.ScalarAsync<long>($"SELECT id FROM identity.login WHERE player_id = {player} AND revoked_at IS NULL");

        /// <summary>The schedule's audit rows by this world's admin: "action target", in order.</summary>
        public Task<string> AuditAsync() => Db.ScalarAsync<string>(
            $"""
            SELECT coalesce(string_agg(action || ' ' || target, ',' ORDER BY id), '')
              FROM audit.event
             WHERE action LIKE 'maintenance.%' AND actor_user_id = {Admin.UserId}
            """);

        public Task<MaintenancePass> PassAsync() => Store.PassAsync(Ct);

        public async ValueTask DisposeAsync()
        {
            await Backoffice.DisposeAsync();
            await H.DisposeAsync();
        }
    }
}
