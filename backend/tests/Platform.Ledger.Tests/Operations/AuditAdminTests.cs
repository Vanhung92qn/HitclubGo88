using Npgsql;
using Platform.Core.Time;
using Platform.Infrastructure.Backoffice;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.Operations;

/// <summary>
/// The page "Nhật ký kiểm toán" over real PostgreSQL (B8, docs/THIET-KE-VONG-DOI-DU-LIEU.md §21): audit.event read as the admin host's role,
/// filtered by admin, action (a code, or a family with its dot), target (exactly, or by its kind) and business days — Vietnam's: an act at
/// 23:59:59.999999 there is that day's, one at 00:00 the next day's. Pages follow each other newest first with no gap and no repeat; only
/// the first carries the counts. A query the page cannot read is refused before anything is read.
/// </summary>
public sealed class AuditAdminTests(PostgresFixture fixture)
{
    private static readonly BusinessCalendar Calendar = BusinessCalendar.FromTimeZoneId(BusinessCalendar.DefaultTimeZoneId);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_filters_narrow_the_acts_each_alone_and_all_together_and_a_family_ends_with_its_dot()
    {
        await using var w = await World.CreateAsync(fixture);
        var acts = await w.SeedAsync();

        var all = await w.ReadAsync(new AuditQuery());
        Assert.Equal(Enumerable.Reverse(acts.All).ToArray(), Ids(all));
        Assert.Equal((7L, (long?)null), (all.Matched!.Value, all.Next));
        var facets = all.Facets!;
        Assert.Equal(
            ["game.result.clear:1", "game.result.set:1", "login.failure:1", "login.success:1", "loginbot.set:1", "player.lock:1", "player.money.adjust:1"],
            facets.Actions.Select(f => $"{f.Name}:{f.Count}"));
        Assert.Equal(["game:2", "player:2", "username:1"], facets.TargetKinds.Select(f => $"{f.Name}:{f.Count}"));
        Assert.Equal(["auditadmin:4", "otheradmin:2", "quietadmin:0"], facets.Admins.Select(a => $"{a.Username}:{a.Count}"));
        Assert.Equal((1L, 7L), (facets.NoActor, facets.Total));

        // One act as it was written: who, what, on what, the detail, from where.
        var set = all.Rows.Single(r => r.Id == acts.GameSet);
        Assert.Equal(("otheradmin", "game.result.set", "game:9", "10.1.2.3"), (set.Actor, set.Action, set.Target, set.Ip));
        Assert.Equal("[1,2,3]", set.Detail!["dice"]!.ToJsonString());
        Assert.Equal(new DateTimeOffset(2026, 12, 11, 1, 0, 0, TimeSpan.Zero), set.At);
        var unknown = all.Rows.Single(r => r.Id == acts.LoginFailed);
        Assert.Equal(((long?)null, (string?)null, "username:ghost"), (unknown.ActorId, unknown.Actor, unknown.Target));

        await w.ExpectAsync(new AuditQuery(Actor: w.Auditor), acts.LoginBot, acts.Adjust, acts.GameClear, acts.LoggedIn);
        await w.ExpectAsync(new AuditQuery(NoActor: true), acts.LoginFailed);
        await w.ExpectAsync(new AuditQuery(Actor: w.Quiet));
        await w.ExpectAsync(new AuditQuery(Action: "login.success"), acts.LoggedIn);
        await w.ExpectAsync(new AuditQuery(Action: "login."), acts.LoginFailed, acts.LoggedIn);
        await w.ExpectAsync(new AuditQuery(Action: "game."), acts.GameClear, acts.GameSet);
        await w.ExpectAsync(new AuditQuery(Action: "login"));
        await w.ExpectAsync(new AuditQuery(Target: "player:12"), acts.Adjust);
        await w.ExpectAsync(new AuditQuery(Target: "game:9"), acts.GameSet);
        await w.ExpectAsync(new AuditQuery(TargetKind: "player"), acts.Lock, acts.Adjust);
        await w.ExpectAsync(new AuditQuery(TargetKind: "game"), acts.GameClear, acts.GameSet);
        await w.ExpectAsync(new AuditQuery(TargetKind: "gam"));

        // Business days in Vietnam: 11/12 runs from 10/12 17:00 UTC to 11/12 17:00 UTC.
        var eleventh = new DateOnly(2026, 12, 11);
        await w.ExpectAsync(new AuditQuery(From: eleventh, To: eleventh), acts.Adjust, acts.GameClear, acts.GameSet);
        await w.ExpectAsync(new AuditQuery(From: eleventh.AddDays(1)), acts.LoginBot, acts.Lock);
        await w.ExpectAsync(new AuditQuery(To: eleventh.AddDays(-1)), acts.LoginFailed, acts.LoggedIn);

        await w.ExpectAsync(
            new AuditQuery(Actor: w.Auditor, Action: "game.", TargetKind: "game", From: eleventh, To: eleventh), acts.GameClear);
        await w.ExpectAsync(new AuditQuery(Actor: w.Other, Action: "game.", To: eleventh.AddDays(-1)));
    }

    [Fact]
    public async Task Pages_follow_each_other_with_no_gap_and_no_repeat_and_only_the_first_carries_the_counts()
    {
        await using var w = await World.CreateAsync(fixture);
        var acts = await w.SeedAsync();
        var newest = Enumerable.Reverse(acts.All).ToArray();

        var first = await w.ReadAsync(new AuditQuery(Limit: 3));
        Assert.Equal(newest[..3], Ids(first));
        Assert.Equal(newest[2], first.Next);
        Assert.Equal(7L, first.Matched);
        Assert.NotNull(first.Facets);

        var second = await w.ReadAsync(new AuditQuery(Before: first.Next, Limit: 3));
        Assert.Equal(newest[3..6], Ids(second));
        Assert.Equal(newest[5], second.Next);
        Assert.Null(second.Matched);
        Assert.Null(second.Facets);

        var last = await w.ReadAsync(new AuditQuery(Before: second.Next, Limit: 3));
        Assert.Equal(newest[6..], Ids(last));
        Assert.Null(last.Next);

        // A page exactly as long as what is left: no next page to ask for.
        var whole = await w.ReadAsync(new AuditQuery(Limit: 7));
        Assert.Equal((7, (long?)null), (whole.Rows.Count, whole.Next));
        var allButOne = await w.ReadAsync(new AuditQuery(Limit: 6));
        Assert.Equal(newest[5], allButOne.Next);

        // Filtered pages: the filter holds on every page, and the count is the filter's.
        var logins = await w.ReadAsync(new AuditQuery(Action: "login.", Limit: 1));
        Assert.Equal([acts.LoginFailed], Ids(logins));
        Assert.Equal(acts.LoginFailed, logins.Next);
        Assert.Equal(2L, logins.Matched);
        var rest = await w.ReadAsync(new AuditQuery(Action: "login.", Before: logins.Next, Limit: 1));
        Assert.Equal([acts.LoggedIn], Ids(rest));
        Assert.Null(rest.Next);
    }

    [Fact]
    public async Task A_query_the_page_cannot_read_is_refused_before_anything_is_read()
    {
        Assert.Equal(AuditRefusal.None, AuditAdmin.RefusalOf(new AuditQuery()));
        Assert.Equal(AuditRefusal.None, AuditAdmin.RefusalOf(new AuditQuery(Target: new string('x', AuditAdmin.MostTarget), Limit: AuditAdmin.MostPage)));
        Assert.Equal(AuditRefusal.None, AuditAdmin.RefusalOf(new AuditQuery(TargetKind: "giftcode-code", Action: "step_up.")));

        (AuditQuery Query, AuditRefusal Refusal)[] cases =
        [
            (new AuditQuery(Actor: 0), AuditRefusal.BadActor),
            (new AuditQuery(Actor: -1), AuditRefusal.BadActor),
            (new AuditQuery(Actor: 1, NoActor: true), AuditRefusal.BadActor),
            (new AuditQuery(Action: "Login.success"), AuditRefusal.BadAction),
            (new AuditQuery(Action: "login success"), AuditRefusal.BadAction),
            (new AuditQuery(Action: "login'--"), AuditRefusal.BadAction),
            (new AuditQuery(Action: new string('a', 65)), AuditRefusal.BadAction),
            (new AuditQuery(Action: ""), AuditRefusal.BadAction),
            (new AuditQuery(Target: ""), AuditRefusal.BadTarget),
            (new AuditQuery(Target: new string('x', AuditAdmin.MostTarget + 1)), AuditRefusal.BadTarget),
            (new AuditQuery(TargetKind: "a b"), AuditRefusal.BadTargetKind),
            (new AuditQuery(TargetKind: "player:"), AuditRefusal.BadTargetKind),
            (new AuditQuery(From: new DateOnly(2026, 12, 12), To: new DateOnly(2026, 12, 11)), AuditRefusal.BadRange),
            (new AuditQuery(Before: 0), AuditRefusal.BadPage),
            (new AuditQuery(Limit: 0), AuditRefusal.BadPage),
            (new AuditQuery(Limit: AuditAdmin.MostPage + 1), AuditRefusal.BadPage),
        ];

        await using var w = await World.CreateAsync(fixture);
        foreach (var (query, refusal) in cases)
        {
            Assert.Equal(refusal, AuditAdmin.RefusalOf(query));
            Assert.Null(await w.Page.ReadAsync(query, Ct));
        }
    }

    [Fact]
    public async Task The_page_reads_as_the_admin_host_s_role_which_can_only_add_to_the_log()
    {
        await using var w = await World.CreateAsync(fixture);
        await w.SeedAsync();

        Assert.Equal(
            "true|true|false|false|false",
            await w.Db.ScalarAsync<string>(
                """
                SELECT has_table_privilege('backoffice_app', 'audit.event', 'SELECT') || '|'
                    || has_column_privilege('backoffice_app', 'audit.event', 'action', 'INSERT') || '|'
                    || has_column_privilege('backoffice_app', 'audit.event', 'occurred_at', 'INSERT') || '|'
                    || has_table_privilege('backoffice_app', 'audit.event', 'UPDATE') || '|'
                    || has_table_privilege('backoffice_app', 'audit.event', 'DELETE')
                """));

        foreach (var sql in new[] { "UPDATE audit.event SET action = 'login.success'", "DELETE FROM audit.event" })
        {
            await using var command = w.Backoffice.CreateCommand(sql);
            var refused = await Assert.ThrowsAsync<PostgresException>(() => command.ExecuteNonQueryAsync(Ct));
            Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, refused.SqlState);
        }

        Assert.Equal(7L, (await w.ReadAsync(new AuditQuery())).Matched);
    }

    private static long[] Ids(AuditPage page) => page.Rows.Select(r => r.Id).ToArray();

    /// <summary>The acts the tests read, by what they are; <see cref="All"/> in the order they were written (their ids rise).</summary>
    private sealed record Acts(long LoggedIn, long LoginFailed, long GameSet, long GameClear, long Adjust, long Lock, long LoginBot)
    {
        public long[] All => [LoggedIn, LoginFailed, GameSet, GameClear, Adjust, Lock, LoginBot];
    }

    /// <summary>A migrated database, three admins (one who never acted), the page as the admin host's role.</summary>
    private sealed class World : IAsyncDisposable
    {
        private World(TestDatabase db, long auditor, long other, long quiet)
        {
            Db = db;
            Auditor = auditor;
            Other = other;
            Quiet = quiet;
            Backoffice = NpgsqlDataSource.Create(PostgresFixture.AsBackofficeRole(db.AppConnectionString));
            Page = new AuditAdmin(Backoffice, Calendar);
        }

        public TestDatabase Db { get; }

        public long Auditor { get; }

        public long Other { get; }

        public long Quiet { get; }

        public NpgsqlDataSource Backoffice { get; }

        public AuditAdmin Page { get; }

        public static async Task<World> CreateAsync(PostgresFixture fixture)
        {
            var db = await fixture.CreateDatabaseAsync();
            return new World(db, await AdminAsync(db, "auditadmin"), await AdminAsync(db, "otheradmin"), await AdminAsync(db, "quietadmin"));
        }

        /// <summary>
        /// Seven acts, written by the owner with their times (the admin host's role cannot set one): two on 10/12 in Vietnam, three on
        /// 11/12 — the last at 23:59:59.999999 there —, one at 00:00 on 12/12, one later that day under a family that starts like "login".
        /// </summary>
        public async Task<Acts> SeedAsync() => new(
            await ActAsync(Auditor, "login.success", null, null, "2026-12-10 10:00:00+00"),
            await ActAsync(null, "login.failure", "username:ghost", null, "2026-12-10 11:00:00+00"),
            await ActAsync(Other, "game.result.set", "game:9", """{"dice": [1, 2, 3]}""", "2026-12-11 01:00:00+00"),
            await ActAsync(Auditor, "game.result.clear", "game:90", null, "2026-12-11 02:00:00+00"),
            await ActAsync(Auditor, "player.money.adjust", "player:12", """{"amount": 5000}""", "2026-12-11 16:59:59.999999+00"),
            await ActAsync(Other, "player.lock", "player:120", null, "2026-12-11 17:00:00+00"),
            await ActAsync(Auditor, "loginbot.set", null, null, "2026-12-12 03:00:00+00"));

        public async Task<AuditPage> ReadAsync(AuditQuery query) =>
            await Page.ReadAsync(query, Ct) ?? throw new InvalidOperationException($"The page refused {query}.");

        public async Task ExpectAsync(AuditQuery query, params long[] newestFirst)
        {
            var page = await ReadAsync(query);
            Assert.True(newestFirst.SequenceEqual(Ids(page)), $"{query}: expected [{string.Join(", ", newestFirst)}], got [{string.Join(", ", Ids(page))}]");
            Assert.Equal(newestFirst.Length, page.Matched);
            Assert.Null(page.Next);
        }

        public async ValueTask DisposeAsync()
        {
            await Backoffice.DisposeAsync();
            await Db.DisposeAsync();
        }

        private async Task<long> ActAsync(long? actor, string action, string? target, string? detail, string at)
        {
            await using var insert = Db.Admin.CreateCommand(
                """
                INSERT INTO audit.event (actor_user_id, action, target, detail, client_ip, occurred_at)
                VALUES ($1, $2, $3, $4::jsonb, '10.1.2.3', $5::timestamptz)
                RETURNING id
                """);
            insert.Parameters.Add(new NpgsqlParameter { Value = actor ?? (object)DBNull.Value, NpgsqlDbType = NpgsqlTypes.NpgsqlDbType.Bigint });
            insert.Parameters.Add(new NpgsqlParameter { Value = action });
            insert.Parameters.Add(new NpgsqlParameter { Value = target ?? (object)DBNull.Value, NpgsqlDbType = NpgsqlTypes.NpgsqlDbType.Text });
            insert.Parameters.Add(new NpgsqlParameter { Value = detail ?? (object)DBNull.Value, NpgsqlDbType = NpgsqlTypes.NpgsqlDbType.Text });
            insert.Parameters.Add(new NpgsqlParameter { Value = at });
            return (long)(await insert.ExecuteScalarAsync(Ct))!;
        }

        private static async Task<long> AdminAsync(TestDatabase db, string username)
        {
            await using var insert = db.Admin.CreateCommand(
                $"""
                INSERT INTO backoffice.admin_user (username, display_name, password_hash, totp_secret, status)
                VALUES ('{username}', '{username}', 'AQAAAAIAAYagAAAAEPlaceholderHashForGameTestsOnly==', decode(repeat('00', 40), 'hex'), 1)
                RETURNING id
                """);
            return (long)(await insert.ExecuteScalarAsync(Ct))!;
        }
    }
}
