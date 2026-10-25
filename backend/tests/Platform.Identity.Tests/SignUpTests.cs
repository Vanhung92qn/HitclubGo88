using Microsoft.Extensions.Logging;
using Npgsql;
using Platform.Core.Identity;
using Platform.Core.Ledger;
using Platform.Infrastructure.Identity;
using Platform.Infrastructure.Ledger;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Identity.Tests;

/// <summary>
/// Sign-up (P3 verify table): the player, its two ledger accounts and the sign-up grant exist together or not at all,
/// whatever point a crash hits; names follow the rules; a name is taken once even under a race.
/// </summary>
public sealed class SignUpTests(PostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>Every fault point the ledger declares: a point added later is covered without touching this file.</summary>
    public static TheoryData<LedgerFaultPoint> EveryFaultPoint => new(Enum.GetValues<LedgerFaultPoint>());

    [Fact]
    public async Task Sign_up_creates_the_player_its_two_accounts_and_the_grant_in_one_ledger_transaction()
    {
        await using var h = await IdentityHarness.CreateAsync(fixture);

        var signedIn = await h.SignUpAsync("Alice001", "AliceShow1");

        var id = signedIn.PlayerId;
        Assert.Equal("alice001", signedIn.Username);
        Assert.Equal("aliceshow1", signedIn.DisplayName);
        Assert.Equal(1, await h.CountAsync($"SELECT count(*) FROM identity.player WHERE id = {id} AND kind = 1 AND username = 'alice001' AND display_name = 'aliceshow1' AND referrer_id IS NULL AND referral_path = '{id}'"));
        Assert.Equal(IdentityHarness.Grant, await h.CountAsync($"SELECT balance FROM ledger.account WHERE kind = 1 AND owner_id = {id}"));
        Assert.Equal(0, await h.CountAsync($"SELECT balance FROM ledger.account WHERE kind = 2 AND owner_id = {id}"));
        // One transaction, named after the player, referencing it, minting the grant.
        Assert.Equal(1, await h.CountAsync(
            $"SELECT count(*) FROM ledger.transaction WHERE idempotency_key = 'signup:{id}' AND kind = 10 AND reference_kind = 1 AND reference_id = {id}"));
        Assert.Equal(1, await h.CountAsync("SELECT count(*) FROM ledger.transaction"));
        Assert.Equal(0, await h.CountAsync("SELECT sum(balance)::bigint FROM ledger.account"));
        // The player row and the ledger transaction were written by ONE database transaction (CLAUDE.md 3.3).
        Assert.Equal(1, await h.CountAsync(
            $"SELECT count(*) FROM identity.player AS p JOIN ledger.transaction AS t ON t.idempotency_key = 'signup:' || p.id WHERE p.id = {id} AND p.xmin = t.xmin"));
        // Signed in at once: one login whose handle is the wsToken.
        Assert.Equal(1, await h.CountAsync($"SELECT count(*) FROM identity.login WHERE player_id = {id} AND handle = '{signedIn.Tokens.WsToken}'"));
        await AssertEveryPlayerIsWholeAsync(h, expectedPlayers: 1);
    }

    [Theory]
    [InlineData("abc12", "display1", "secret123", IdentityFailure.InvalidUsername)]
    [InlineData("dealer_sun_xd", "display1", "secret123", IdentityFailure.InvalidUsername)]
    [InlineData("abcdefghijklmnopqrstu", "display1", "secret123", IdentityFailure.InvalidUsername)]
    [InlineData("player01", "ab", "secret123", IdentityFailure.InvalidDisplayName)]
    [InlineData("player01", "dis play1", "secret123", IdentityFailure.InvalidDisplayName)]
    [InlineData("player01", "PLAYER01", "secret123", IdentityFailure.DisplayNameSameAsUsername)]
    [InlineData("player01", "display1", "abcdefgh", IdentityFailure.InvalidPassword)]
    [InlineData("player01", "display1", "12345", IdentityFailure.InvalidPassword)]
    [InlineData("player01", "display1", "abc 1234", IdentityFailure.InvalidPassword)]
    [InlineData("player01", "display1", "mậtkhẩu1", IdentityFailure.InvalidPassword)]
    [InlineData("player01", "display1", "a1234567890123456789012345678901", IdentityFailure.InvalidPassword)]
    public async Task Input_outside_the_rules_is_refused_and_writes_nothing(string username, string displayName, string password, IdentityFailure expected)
    {
        await using var h = await IdentityHarness.CreateAsync(fixture);

        var result = await h.Service.SignUpAsync(new SignupRequest(username, password, displayName, null, IdentityHarness.Client), Ct);

        Assert.Equal(expected, result.Error?.Failure);
        Assert.Equal(0, await h.CountAsync("SELECT count(*) FROM identity.player"));
        Assert.Equal(0, await h.CountAsync("SELECT count(*) FROM ledger.transaction"));
    }

    [Fact]
    public async Task A_taken_username_or_display_name_is_refused_with_the_clients_wording_and_moves_no_money()
    {
        await using var h = await IdentityHarness.CreateAsync(fixture);
        await h.SignUpAsync("taken001", "takenshow1");

        var sameUsername = await h.Service.SignUpAsync(new SignupRequest("TAKEN001", "secret123", "othershow1", null, IdentityHarness.Client), Ct);
        var sameDisplayName = await h.Service.SignUpAsync(new SignupRequest("other001", "secret123", "takenshow1", null, IdentityHarness.Client), Ct);

        Assert.Equal(IdentityFailure.UsernameTaken, sameUsername.Error?.Failure);
        // LobbyViewController.ts:1156 compares the message to exactly this text.
        Assert.Equal("Tên đăng nhập đã tồn tại", sameUsername.Error?.Message);
        Assert.Equal(IdentityFailure.DisplayNameTaken, sameDisplayName.Error?.Failure);
        Assert.Equal("Tên hiển thị đã tồn tại!", sameDisplayName.Error?.Message);
        Assert.Equal(1, await h.CountAsync("SELECT count(*) FROM ledger.transaction"));
        await AssertEveryPlayerIsWholeAsync(h, expectedPlayers: 1);
    }

    [Fact]
    public async Task Concurrent_sign_ups_of_one_username_create_exactly_one_player_and_one_grant()
    {
        await using var h = await IdentityHarness.CreateAsync(fixture);
        const int racers = 16;

        var results = await Task.WhenAll(Enumerable.Range(0, racers).Select(i =>
            Task.Run(() => h.Service.SignUpAsync(new SignupRequest("racer001", "secret123", $"racershow{i:00}", null, IdentityHarness.Client), Ct), Ct)));

        Assert.Single(results, r => r.Succeeded);
        Assert.Equal(racers - 1, results.Count(r => r.Error?.Failure == IdentityFailure.UsernameTaken));
        Assert.Equal(1, await h.CountAsync("SELECT count(*) FROM ledger.transaction"));
        await AssertEveryPlayerIsWholeAsync(h, expectedPlayers: 1);
    }

    [Fact]
    public async Task An_invite_code_makes_its_owner_the_referrer_and_extends_the_owners_path()
    {
        await using var h = await IdentityHarness.CreateAsync(fixture);
        var a = await h.SignUpAsync("referrer01", "refshow01");
        var aCode = await InviteCodeAsync(h, a.PlayerId);

        // affId arrives as typed into a URL: case does not matter.
        var b = await h.SignUpAsync("referred01", "refshow02", inviteCode: aCode.ToUpperInvariant());
        var c = await h.SignUpAsync("referred02", "refshow03", inviteCode: await InviteCodeAsync(h, b.PlayerId));
        var unknown = await h.SignUpAsync("referred03", "refshow04", inviteCode: "zzzzzzzz");
        var malformed = await h.SignUpAsync("referred04", "refshow05", inviteCode: "../../x");

        Assert.Equal(1, await h.CountAsync($"SELECT count(*) FROM identity.player WHERE id = {b.PlayerId} AND referrer_id = {a.PlayerId} AND referral_path = '{a.PlayerId}.{b.PlayerId}'"));
        Assert.Equal(1, await h.CountAsync($"SELECT count(*) FROM identity.player WHERE id = {c.PlayerId} AND referrer_id = {b.PlayerId} AND referral_path = '{a.PlayerId}.{b.PlayerId}.{c.PlayerId}'"));
        Assert.Equal(2, await h.CountAsync(
            $"SELECT count(*) FROM identity.player WHERE id IN ({unknown.PlayerId}, {malformed.PlayerId}) AND referrer_id IS NULL AND referral_path = id::text::ltree"));
        // "Everyone below A" is one comparison on the path.
        Assert.Equal(2, await h.CountAsync($"SELECT count(*) FROM identity.player WHERE referral_path <@ '{a.PlayerId}' AND id <> {a.PlayerId}"));
        await AssertEveryPlayerIsWholeAsync(h, expectedPlayers: 5);
    }

    [Theory]
    [MemberData(nameof(EveryFaultPoint))]
    public async Task An_exception_anywhere_in_sign_up_leaves_no_trace_and_signing_up_again_works(LedgerFaultPoint point)
    {
        await using var h = await IdentityHarness.CreateAsync(fixture);
        var injected = new InvalidOperationException($"Injected fault at {point}.");
        var fault = new OneShotFault(point, (_, _) => Task.FromException(injected));
        h.Db.Ledger.FaultInjector = fault.InjectAsync;

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => h.Service.SignUpAsync(Request("crash0001"), Ct));

        Assert.Same(injected, error);
        Assert.True(fault.Fired, $"Sign-up never reached {point}.");
        await AssertNothingAsync(h);

        var retry = await h.Service.SignUpAsync(Request("crash0001"), Ct);
        Assert.True(retry.Succeeded, retry.Error?.Message);
        await AssertEveryPlayerIsWholeAsync(h, expectedPlayers: 1);
    }

    [Theory]
    [MemberData(nameof(EveryFaultPoint))]
    public async Task A_session_killed_anywhere_in_sign_up_is_retried_with_the_same_key_and_creates_exactly_one_player(LedgerFaultPoint point)
    {
        await using var h = await IdentityHarness.CreateAsync(fixture);
        var terminated = false;
        var fault = new OneShotFault(point, async (connection, ct) =>
        {
            await using var kill = h.Db.Admin.CreateCommand("SELECT pg_terminate_backend($1)");
            kill.Parameters.Add(new NpgsqlParameter { Value = connection.ProcessID });
            terminated = (bool)(await kill.ExecuteScalarAsync(ct))!;
        });
        h.Db.Ledger.FaultInjector = fault.InjectAsync;

        var result = await h.Service.SignUpAsync(Request("killed001"), Ct);

        Assert.True(fault.Fired, $"Sign-up never reached {point}.");
        // A kill that silently failed would leave this test green without any retry having happened.
        Assert.True(terminated, "The session was still alive after pg_terminate_backend.");
        Assert.True(result.Succeeded, result.Error?.Message);
        Assert.Equal(1, await h.CountAsync("SELECT count(*) FROM ledger.transaction"));
        await AssertEveryPlayerIsWholeAsync(h, expectedPlayers: 1);
    }

    [Fact]
    public async Task A_sign_up_whose_commit_reply_is_lost_finds_itself_applied_and_signs_in_exactly_once()
    {
        await using var h = await IdentityHarness.CreateAsync(fixture);
        await using var proxy = await SeverableTcpProxy.StartAsync(h.Db.AppConnectionString, Ct);
        var builder = new NpgsqlConnectionStringBuilder(h.Db.AppConnectionString);
        proxy.Route(builder);
        builder.Pooling = false;
        await using var dataSource = NpgsqlDataSource.Create(builder);
        var ledger = TestDatabase.LedgerOver(dataSource);
        var fault = new OneShotFault(LedgerFaultPoint.BeforeCommit, (_, _) =>
        {
            proxy.SeverOnNextReply();
            return Task.CompletedTask;
        });
        var claims = 0;
        ledger.FaultInjector = (point, connection, ct) =>
        {
            if (point == LedgerFaultPoint.AfterKeyClaimed)
            {
                Interlocked.Increment(ref claims);
            }

            return fault.InjectAsync(point, connection, ct);
        };

        var result = await h.ServiceOver(ledger).SignUpAsync(Request("lostreply1"), Ct);

        // ONE claim: the retry found the key applied (review round 2: a cut that never happened, or happened before the
        // COMMIT reached the server, would also end in one transaction — through a second claim).
        Assert.Equal(1, claims);
        // The COMMIT applied and its answer was lost: the same key then finds it applied — a new key or an intent that
        // changed between attempts would have told this player "busy" or "username taken" for their own account.
        Assert.True(fault.Fired, "Sign-up never reached the commit.");
        Assert.True(result.Succeeded, result.Error?.Message);
        Assert.Equal(1, await h.CountAsync("SELECT count(*) FROM ledger.transaction"));
        Assert.Equal(1, await h.CountAsync($"SELECT count(*) FROM identity.login WHERE player_id = {result.Value!.PlayerId}"));
        await AssertEveryPlayerIsWholeAsync(h, expectedPlayers: 1);
    }

    [Fact]
    public async Task A_player_id_handed_out_twice_never_signs_the_registrant_into_the_player_who_has_it()
    {
        await using var h = await IdentityHarness.CreateAsync(fixture);
        var alice = await h.SignUpAsync("alice0001", "aliceshow1");
        // The sequence falls behind the ids in use: a restore, a promoted replica, a RESTART.
        await using (var rewind = h.Db.Admin.CreateCommand($"SELECT setval('identity.player_id_seq', {alice.PlayerId}, false)"))
        {
            await rewind.ExecuteScalarAsync(Ct);
        }

        var logs = new CapturedLogger<PostgresIdentityService>();

        var bob = await h.ServiceOver(h.Db.Ledger, logs).SignUpAsync(new SignupRequest("bob000001", "secret123", "bobshow01", null, IdentityHarness.Client), Ct);

        // The operator hears of it: the id sequence is behind the ids in use.
        Assert.Single(logs.Lines, l => l.Level == LogLevel.Critical && l.Text.Contains($"Player id {alice.PlayerId} was handed out again", StringComparison.Ordinal));
        // Before review round 1, bob's sign-up found alice's key "already applied" and got a login to alice's account.
        Assert.True(bob.Succeeded, bob.Error?.Message);
        Assert.NotEqual(alice.PlayerId, bob.Value!.PlayerId);
        Assert.Equal(1, await h.CountAsync($"SELECT count(*) FROM identity.login WHERE player_id = {alice.PlayerId}"));
        Assert.Equal(1, await h.CountAsync($"SELECT count(*) FROM identity.player WHERE id = {bob.Value.PlayerId} AND username = 'bob000001'"));
        await AssertEveryPlayerIsWholeAsync(h, expectedPlayers: 2);
    }

    [Fact]
    public async Task A_copycat_with_the_same_names_on_a_reused_id_is_told_the_name_is_taken_never_signed_in()
    {
        await using var h = await IdentityHarness.CreateAsync(fixture);
        var alice = await h.SignUpAsync("alice0001", "aliceshow1");
        await using (var rewind = h.Db.Admin.CreateCommand($"SELECT setval('identity.player_id_seq', {alice.PlayerId}, false)"))
        {
            await rewind.ExecuteScalarAsync(Ct);
        }

        // Every name the same as alice's: only the per-request values (salted password hash, invite code) tell the two
        // sign-ups apart — without them the key would read "already applied" and hand over alice's account.
        var copycat = await h.Service.SignUpAsync(new SignupRequest("alice0001", "secret123", "aliceshow1", null, IdentityHarness.Client), Ct);

        Assert.Equal(IdentityFailure.UsernameTaken, copycat.Error?.Failure);
        Assert.Equal(1, await h.CountAsync($"SELECT count(*) FROM identity.login WHERE player_id = {alice.PlayerId}"));
        await AssertEveryPlayerIsWholeAsync(h, expectedPlayers: 1);
    }

    [Fact]
    public async Task An_id_taken_by_a_row_made_another_way_takes_a_new_id_and_is_reported()
    {
        await using var h = await IdentityHarness.CreateAsync(fixture);
        var taken = await h.Db.ScalarAsync<long>("SELECT nextval('identity.player_id_seq')");
        // A player row without a sign-up key (seeded by an operator, a future bot): its id is handed out again.
        await using (var seed = h.Db.Admin.CreateCommand(
            $"""
            INSERT INTO identity.player (id, kind, username, display_name, password_hash, invite_code, referral_path)
            VALUES ({taken}, 1, 'seeded001', 'seededshow1', 'AQAAAAIAAYagAAAAEPlaceholderHashForSeededTestsOnly==', 'zzzzzzzz', '{taken}');
            SELECT setval('identity.player_id_seq', {taken}, false);
            """))
        {
            await seed.ExecuteNonQueryAsync(Ct);
        }

        var logs = new CapturedLogger<PostgresIdentityService>();

        var result = await h.ServiceOver(h.Db.Ledger, logs).SignUpAsync(Request("afterseed1"), Ct);

        Assert.True(result.Succeeded, result.Error?.Message);
        Assert.NotEqual(taken, result.Value!.PlayerId);
        Assert.Single(logs.Lines, l => l.Level == LogLevel.Critical && l.Text.Contains($"Player id {taken} was handed out again", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_referrer_younger_than_every_id_drawn_gives_up_as_busy_and_is_reported()
    {
        await using var h = await IdentityHarness.CreateAsync(fixture);
        await using (var ahead = h.Db.Admin.CreateCommand("SELECT setval('identity.player_id_seq', 1000, false)"))
        {
            await ahead.ExecuteScalarAsync(Ct);
        }

        var referrer = await h.SignUpAsync("younger01", "youngershow1");
        await using (var behind = h.Db.Admin.CreateCommand("SELECT setval('identity.player_id_seq', 500, false)"))
        {
            await behind.ExecuteScalarAsync(Ct);
        }

        var logs = new CapturedLogger<PostgresIdentityService>();

        // ck_player_referrer_is_older refuses ids 500, 501, 502: the sequence is behind the referrer it found.
        var result = await h.ServiceOver(h.Db.Ledger, logs).SignUpAsync(
            new SignupRequest("referred1", "secret123", "referredshow", await InviteCodeAsync(h, referrer.PlayerId), IdentityHarness.Client), Ct);

        Assert.Equal(IdentityFailure.Busy, result.Error?.Failure);
        Assert.Equal(3, logs.Lines.Count(l => l.Level == LogLevel.Critical));
        await AssertEveryPlayerIsWholeAsync(h, expectedPlayers: 1);
    }

    [Fact]
    public async Task An_idempotency_conflict_about_another_key_is_not_read_as_a_reused_id()
    {
        await using var h = await IdentityHarness.CreateAsync(fixture);
        var foreign = new IdempotencyConflictException(IdempotencyKey.From("another:key"), 1);
        var fault = new OneShotFault(LedgerFaultPoint.AfterKeyClaimed, (_, _) => Task.FromException(foreign));
        h.Db.Ledger.FaultInjector = fault.InjectAsync;

        // Only a conflict on THIS sign-up's key means its id was handed out twice.
        var error = await Assert.ThrowsAsync<IdempotencyConflictException>(() => h.Service.SignUpAsync(Request("foreign02"), Ct));

        Assert.Same(foreign, error);
        await AssertNothingAsync(h);
    }

    [Theory]
    [InlineData(2, true)]
    [InlineData(3, false)]
    public async Task Invite_code_collisions_take_a_new_id_and_code_and_give_up_as_busy_after_three(int collisions, bool succeeds)
    {
        await using var h = await IdentityHarness.CreateAsync(fixture);
        var first = await h.SignUpAsync("first0001", "firstshow1");
        await ForceInviteCodeCollisionsAsync(h, collisions);
        var logs = new CapturedLogger<PostgresIdentityService>();

        var result = await h.ServiceOver(h.Db.Ledger, logs).SignUpAsync(Request("second001"), Ct);

        // A colliding invite code is chance, not a fault: no Critical (that one says the id sequence is behind).
        Assert.DoesNotContain(logs.Lines, l => l.Level == LogLevel.Critical);
        if (succeeds)
        {
            Assert.True(result.Succeeded, result.Error?.Message);
            Assert.NotEqual(await InviteCodeAsync(h, first.PlayerId), await InviteCodeAsync(h, result.Value!.PlayerId));
            await AssertEveryPlayerIsWholeAsync(h, expectedPlayers: 2);
        }
        else
        {
            // Not an exception out of the service: an answer the player can act on.
            Assert.Equal(IdentityFailure.Busy, result.Error?.Failure);
            await AssertEveryPlayerIsWholeAsync(h, expectedPlayers: 1);
        }
    }

    [Fact]
    public async Task A_referral_chain_stops_at_its_deepest_level_and_that_players_code_signs_up_without_a_referrer()
    {
        await using var h = await IdentityHarness.CreateAsync(fixture);
        var chain = await h.BuildReferralChainAsync(IdentityRules.MaxReferralDepth);

        var last = await h.SignUpAsync("under0001", "undershow1", inviteCode: await InviteCodeAsync(h, chain[^2]));
        var beyond = await h.SignUpAsync("under0002", "undershow2", inviteCode: await InviteCodeAsync(h, chain[^1]));

        Assert.Equal(1, await h.CountAsync(
            $"SELECT count(*) FROM identity.player WHERE id = {last.PlayerId} AND referrer_id = {chain[^2]} AND nlevel(referral_path) = {IdentityRules.MaxReferralDepth}"));
        Assert.Equal(1, await h.CountAsync(
            $"SELECT count(*) FROM identity.player WHERE id = {beyond.PlayerId} AND referrer_id IS NULL AND referral_path = id::text::ltree"));
    }

    [Fact]
    public async Task A_player_row_that_a_trigger_swallows_never_lets_its_grant_commit()
    {
        await using var h = await IdentityHarness.CreateAsync(fixture);
        // Test-only: a BEFORE trigger returning NULL makes the INSERT write nothing, without any error.
        await using (var swallow = h.Db.Admin.CreateCommand(
            """
            CREATE FUNCTION public.swallow() RETURNS trigger LANGUAGE plpgsql AS $body$ BEGIN RETURN NULL; END $body$;
            CREATE TRIGGER a_swallow BEFORE INSERT ON identity.player FOR EACH ROW EXECUTE FUNCTION public.swallow();
            """))
        {
            await swallow.ExecuteNonQueryAsync(Ct);
        }

        await Assert.ThrowsAsync<InvalidOperationException>(() => h.Service.SignUpAsync(Request("swallow01"), Ct));

        // Not a grant, not an account, not a login: the transaction never committed.
        await AssertNothingAsync(h);
    }

    [Fact]
    public async Task A_ledger_error_about_another_key_is_not_retried_as_this_sign_ups()
    {
        await using var h = await IdentityHarness.CreateAsync(fixture);
        var foreign = new LedgerUnavailableException(IdempotencyKey.From("another:key"), new TimeoutException("Injected."));
        var fault = new OneShotFault(LedgerFaultPoint.AfterKeyClaimed, (_, _) => Task.FromException(foreign));
        h.Db.Ledger.FaultInjector = fault.InjectAsync;

        // Only an answer about THIS key means "retry with the same key" (review round 1).
        var error = await Assert.ThrowsAsync<LedgerUnavailableException>(() => h.Service.SignUpAsync(Request("foreign01"), Ct));

        Assert.Same(foreign, error);
        await AssertNothingAsync(h);
    }

    [Fact]
    public void The_sign_up_intent_names_every_value_the_work_writes()
    {
        var player = new PostgresIdentityService.NewPlayer(7, 1, "alice0001", "aliceshow1", "hash-AAAA", "abcdefgh", 3, System.Net.IPAddress.Parse("203.0.113.7"));
        var intent = PostgresIdentityService.SignupIntent(player, 10_000_000);

        // Change any one value: the intent must change, or a reused key with that value different would read "applied".
        Assert.NotEqual(intent, PostgresIdentityService.SignupIntent(player with { Id = 8 }, 10_000_000));
        Assert.NotEqual(intent, PostgresIdentityService.SignupIntent(player with { Username = "alice0002" }, 10_000_000));
        Assert.NotEqual(intent, PostgresIdentityService.SignupIntent(player with { DisplayName = "aliceshow2" }, 10_000_000));
        Assert.NotEqual(intent, PostgresIdentityService.SignupIntent(player with { PasswordHash = "hash-BBBB" }, 10_000_000));
        Assert.NotEqual(intent, PostgresIdentityService.SignupIntent(player with { InviteCode = "abcdefgj" }, 10_000_000));
        Assert.NotEqual(intent, PostgresIdentityService.SignupIntent(player with { ReferrerId = null }, 10_000_000));
        Assert.NotEqual(intent, PostgresIdentityService.SignupIntent(player with { Ip = System.Net.IPAddress.Parse("203.0.113.8") }, 10_000_000));
        Assert.NotEqual(intent, PostgresIdentityService.SignupIntent(player, 10_000_001));
    }

    private static async Task ForceInviteCodeCollisionsAsync(IdentityHarness h, int count)
    {
        // Test-only: the next <count> player inserts take the oldest player's invite code. A sequence counts them — a
        // counter in a table would roll back with each failed attempt.
        await using var command = h.Db.Admin.CreateCommand(
            $$"""
            CREATE SEQUENCE public.collisions;
            CREATE FUNCTION public.force_collision() RETURNS trigger LANGUAGE plpgsql SECURITY DEFINER AS $body$
            BEGIN
                IF nextval('public.collisions') <= {{count}} THEN
                    NEW.invite_code := (SELECT p.invite_code FROM identity.player AS p ORDER BY p.id LIMIT 1);
                END IF;
                RETURN NEW;
            END
            $body$;
            CREATE TRIGGER a_force_collision BEFORE INSERT ON identity.player FOR EACH ROW EXECUTE FUNCTION public.force_collision();
            """);
        await command.ExecuteNonQueryAsync(Ct);
    }

    private static SignupRequest Request(string username) =>
        new(username, "secret123", username + "x", null, IdentityHarness.Client);

    private static async Task<string> InviteCodeAsync(IdentityHarness h, long playerId) =>
        await h.Db.ScalarAsync<string>($"SELECT invite_code FROM identity.player WHERE id = {playerId}");

    private static async Task AssertNothingAsync(IdentityHarness h)
    {
        Assert.Equal(0, await h.CountAsync("SELECT count(*) FROM identity.player"));
        Assert.Equal(0, await h.CountAsync("SELECT count(*) FROM ledger.account WHERE kind IN (1, 2)"));
        Assert.Equal(0, await h.CountAsync("SELECT count(*) FROM ledger.transaction"));
        Assert.Equal(0, await h.CountAsync("SELECT count(*) FROM identity.login"));
    }

    /// <summary>
    /// The sign-up invariant, both ways: every player has its two accounts and exactly one grant of the configured
    /// amount, and no account or grant exists without its player. <paramref name="expectedPlayers"/> proves the check
    /// looked at rows (a check of an empty table also finds no offender).
    /// </summary>
    internal static async Task AssertEveryPlayerIsWholeAsync(IdentityHarness h, long expectedPlayers)
    {
        Assert.Equal(expectedPlayers, await h.CountAsync("SELECT count(*) FROM identity.player"));
        // Who pays: every sign-up is exactly +grant to the player's main account and -grant to coin_issuance — never
        // house capital or any other account (review round 1: nothing checked the paying leg).
        Assert.Equal(0, await h.CountAsync(
            $"""
            SELECT count(*)
              FROM ledger.transaction AS t
             WHERE t.idempotency_key LIKE 'signup:%'
               AND ((SELECT count(*) FROM ledger.entry AS e WHERE e.transaction_id = t.id) <> 2
                    OR NOT EXISTS (SELECT 1
                                     FROM ledger.entry AS e
                                     JOIN ledger.account AS a ON a.id = e.account_id
                                    WHERE e.transaction_id = t.id AND a.kind = {(short)AccountKind.CoinIssuance}
                                      AND e.amount = -{IdentityHarness.Grant}))
            """));
        Assert.Equal(
            -IdentityHarness.Grant * await h.CountAsync("SELECT count(*) FROM ledger.transaction WHERE idempotency_key LIKE 'signup:%'"),
            await h.CountAsync($"SELECT coalesce(sum(balance), 0)::bigint FROM ledger.account WHERE kind = {(short)AccountKind.CoinIssuance}"));
        Assert.Equal(0, await h.CountAsync(
            $"""
            SELECT count(*)
              FROM identity.player AS p
             WHERE (SELECT count(*) FROM ledger.account AS a WHERE a.owner_id = p.id AND a.kind IN (1, 2)) <> 2
                OR (SELECT count(*)
                      FROM ledger.transaction AS t
                      JOIN ledger.entry AS e ON e.transaction_id = t.id
                      JOIN ledger.account AS a ON a.id = e.account_id
                     WHERE t.idempotency_key = 'signup:' || p.id AND t.kind = 10
                       AND a.kind = 1 AND a.owner_id = p.id AND e.amount = {IdentityHarness.Grant}) <> 1
            """));
        Assert.Equal(0, await h.CountAsync(
            """
            SELECT count(*)
              FROM ledger.account AS a
             WHERE a.kind IN (1, 2) AND NOT EXISTS (SELECT 1 FROM identity.player AS p WHERE p.id = a.owner_id)
            """));
        Assert.Equal(0, await h.CountAsync(
            """
            SELECT count(*)
              FROM ledger.transaction AS t
             WHERE t.idempotency_key LIKE 'signup:%'
               AND NOT EXISTS (SELECT 1 FROM identity.player AS p WHERE 'signup:' || p.id = t.idempotency_key)
            """));
    }
}

/// <summary>A ledger fault that fires ONCE at one point, so the retry that follows runs clean.</summary>
internal sealed class OneShotFault(LedgerFaultPoint target, Func<NpgsqlConnection, CancellationToken, Task> fault)
{
    private int _fired;

    public bool Fired => Volatile.Read(ref _fired) == 1;

    public Task InjectAsync(LedgerFaultPoint point, NpgsqlConnection connection, CancellationToken cancellationToken) =>
        point == target && Interlocked.Exchange(ref _fired, 1) == 0 ? fault(connection, cancellationToken) : Task.CompletedTask;
}
