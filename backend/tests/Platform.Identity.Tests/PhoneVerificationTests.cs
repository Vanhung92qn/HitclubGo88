using Npgsql;
using Platform.Core.Identity;
using Platform.Infrastructure.Identity;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Identity.Tests;

/// <summary>
/// The phone verification's rows against real PostgreSQL, through the runtime role (V490; docs/THIET-KE-XAC-MINH-SDT.md §3, §6, §7):
/// a link made only with the live code of the number the account asked for; one account per number by the UNIQUE constraint, even when
/// accounts race; a code used once; its fifth wrong try kills it; ten misses an hour lock the account; codes and requests expire on the
/// application's clock; the bot's limits; unlinking with a code from the linked chat; a bot or a crowd name never holds a number; and
/// what each role may touch.
/// </summary>
public sealed class PhoneVerificationTests(PostgresFixture fixture)
{
    private const string Number = "84912345678";
    private const string OtherNumber = "84387654321";
    private const long Bot = 7_000_000_001;
    private const long Owner = 5_550_001;
    private const long Stranger = 5_550_002;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private long _update = 1;

    [Fact]
    public async Task An_account_gets_the_number_it_asked_for_with_the_code_the_bot_gave_its_owner()
    {
        await using var h = await IdentityHarness.CreateAsync(fixture);
        var store = Store(h);
        var player = (await h.SignUpAsync("phoneaa01", "phoneshow01")).PlayerId;

        Assert.Equal(PhoneRequestFate.Requested, (await store.RequestLinkAsync(player, Number, Ct)).Fate);
        var code = await IssueAsync(store, Number);

        Assert.Equal(new LinkResult(LinkFate.Linked, Number), await store.LinkAsync(player, code, Ct));
        Assert.Equal(Number, await store.ReadPhoneAsync(player, Ct));
        Assert.Equal(
            (Owner, Owner),
            await ReadPairAsync(h, $"SELECT telegram_user_id, telegram_chat_id FROM identity.phone_link WHERE player_id = {player}"));
        Assert.Equal(1L, await h.Db.ScalarAsync<long>($"SELECT count(*) FROM identity.phone_event WHERE player_id = {player} AND kind = 1"));
        Assert.Equal((short)1, await h.Db.ScalarAsync<short>($"SELECT state FROM identity.phone_request WHERE player_id = {player}"));

        // The same activePhone asked again finds its own answer; another code does not.
        Assert.Equal(new LinkResult(LinkFate.Linked, Number), await store.LinkAsync(player, code, Ct));
        Assert.Equal(new LinkResult(LinkFate.AlreadyLinked), await store.LinkAsync(player, Other(code), Ct));

        // Owner's Q1: an account with a number asks for another only after unlinking.
        Assert.Equal(PhoneRequestFate.AlreadyLinked, (await store.RequestLinkAsync(player, OtherNumber, Ct)).Fate);
    }

    [Fact]
    public async Task A_sockets_session_carries_the_linked_number_read_at_each_login_and_an_access_tokens_does_not()
    {
        await using var h = await IdentityHarness.CreateAsync(fixture);
        var store = Store(h);
        var signed = await h.SignUpAsync("phoneaa21", "phoneshow21");

        Assert.Null((await h.Service.AuthenticateSocketAsync(signed.Tokens.Signature, Ct))!.Phone);
        await LinkAsync(store, signed.PlayerId, Number);

        Assert.Equal(Number, (await h.Service.AuthenticateSocketAsync(signed.Tokens.Signature, Ct))!.Phone);
        Assert.Null((await h.Service.AuthenticateAccessTokenAsync(signed.Tokens.AccessToken, Ct))!.Phone); // the Api never needs it
    }

    [Fact]
    public async Task The_code_must_be_for_the_number_the_account_typed()
    {
        await using var h = await IdentityHarness.CreateAsync(fixture);
        var store = Store(h);
        var player = (await h.SignUpAsync("phoneaa02", "phoneshow02")).PlayerId;

        Assert.Equal(new LinkResult(LinkFate.NoRequest), await store.LinkAsync(player, "123456", Ct));

        await store.RequestLinkAsync(player, OtherNumber, Ct);
        var code = await IssueAsync(store, Number); // the player shared another number with the bot

        Assert.Equal(new LinkResult(LinkFate.WrongCode), await store.LinkAsync(player, code, Ct));
        Assert.Null(await store.ReadPhoneAsync(player, Ct));
    }

    [Fact]
    public async Task Sharing_with_the_bot_first_and_asking_in_the_game_after_works_while_the_code_lives()
    {
        await using var h = await IdentityHarness.CreateAsync(fixture);
        var store = Store(h);
        var player = (await h.SignUpAsync("phoneaa03", "phoneshow03")).PlayerId;

        var code = await IssueAsync(store, Number);
        h.Clock.Advance(TimeSpan.FromMinutes(2));
        await store.RequestLinkAsync(player, Number, Ct);

        Assert.Equal(LinkFate.Linked, (await store.LinkAsync(player, code, Ct)).Fate);
    }

    [Fact]
    public async Task A_code_and_a_request_expire_on_the_applications_clock()
    {
        await using var h = await IdentityHarness.CreateAsync(fixture);
        var store = Store(h);
        var player = (await h.SignUpAsync("phoneaa04", "phoneshow04")).PlayerId;

        await store.RequestLinkAsync(player, Number, Ct);
        var code = await IssueAsync(store, Number);
        h.Clock.Advance(PhonePolicy.CodeLife);
        Assert.Equal(LinkFate.WrongCode, (await store.LinkAsync(player, code, Ct)).Fate);

        h.Clock.Advance(PhonePolicy.RequestLife);
        Assert.Equal(LinkFate.NoRequest, (await store.LinkAsync(player, code, Ct)).Fate);

        // A new request and a new code: the expired ones were still "live" in the table and are replaced, not in the way.
        await store.RequestLinkAsync(player, Number, Ct);
        h.Clock.Advance(PhonePolicy.LeastBetweenCodes);
        Assert.Equal(LinkFate.Linked, (await store.LinkAsync(player, await IssueAsync(store, Number), Ct)).Fate);
    }

    [Fact]
    public async Task Asking_again_for_the_same_number_keeps_the_live_code_since_the_popup_closes_after_every_try()
    {
        await using var h = await IdentityHarness.CreateAsync(fixture);
        var store = Store(h);
        var player = (await h.SignUpAsync("phoneaa05", "phoneshow05")).PlayerId;

        await store.RequestLinkAsync(player, Number, Ct);
        var code = await IssueAsync(store, Number);
        Assert.Equal(LinkFate.WrongCode, (await store.LinkAsync(player, Other(code), Ct)).Fate);

        Assert.Equal(PhoneRequestFate.Requested, (await store.RequestLinkAsync(player, Number, Ct)).Fate);
        Assert.Equal(1L, await h.Db.ScalarAsync<long>($"SELECT count(*) FROM identity.phone_request WHERE player_id = {player}"));
        Assert.Equal(LinkFate.Linked, (await store.LinkAsync(player, code, Ct)).Fate);
    }

    [Fact]
    public async Task Asking_for_another_number_closes_the_open_request()
    {
        await using var h = await IdentityHarness.CreateAsync(fixture);
        var store = Store(h);
        var player = (await h.SignUpAsync("phoneaa06", "phoneshow06")).PlayerId;

        await store.RequestLinkAsync(player, Number, Ct);
        var code = await IssueAsync(store, Number);
        await store.RequestLinkAsync(player, OtherNumber, Ct);

        Assert.Equal(LinkFate.WrongCode, (await store.LinkAsync(player, code, Ct)).Fate);
        Assert.Equal(1L, await h.Db.ScalarAsync<long>($"SELECT count(*) FROM identity.phone_request WHERE player_id = {player} AND state = 0"));
    }

    [Fact]
    public async Task A_code_is_used_once()
    {
        await using var h = await IdentityHarness.CreateAsync(fixture);
        var store = Store(h);
        var first = (await h.SignUpAsync("phoneaa07", "phoneshow07")).PlayerId;
        var second = (await h.SignUpAsync("phoneaa08", "phoneshow08")).PlayerId;

        await store.RequestLinkAsync(first, Number, Ct);
        await store.RequestLinkAsync(second, Number, Ct);
        var code = await IssueAsync(store, Number);
        Assert.Equal(LinkFate.Linked, (await store.LinkAsync(first, code, Ct)).Fate);

        // The other account that asked for the number holds the very code: it is spent.
        Assert.Equal(LinkFate.WrongCode, (await store.LinkAsync(second, code, Ct)).Fate);

        // Unlinked and asked again: the old link code does not come back to life.
        var unlink = await store.IssueUnlinkCodeAsync(first, Ct);
        Assert.Equal(UnlinkFate.Unlinked, await store.UnlinkAsync(first, unlink.Code, Ct));
        await store.RequestLinkAsync(first, Number, Ct);
        Assert.Equal(LinkFate.WrongCode, (await store.LinkAsync(first, code, Ct)).Fate);
    }

    [Fact]
    public async Task Accounts_racing_for_one_number_leave_exactly_one_link()
    {
        await using var h = await IdentityHarness.CreateAsync(fixture);
        var store = Store(h);
        var players = new List<long>();
        for (var i = 0; i < 12; i++)
        {
            players.Add((await h.SignUpAsync($"phonerace{i:D2}", $"phoneracer{i:D2}")).PlayerId);
        }

        foreach (var player in players)
        {
            await store.RequestLinkAsync(player, Number, Ct);
        }

        var code = await IssueAsync(store, Number);
        var results = await Task.WhenAll(players.Select(player => Task.Run(() => store.LinkAsync(player, code, Ct), Ct)));

        Assert.Single(results, r => r.Fate == LinkFate.Linked);
        Assert.All(results, r => Assert.Contains(r.Fate, new[] { LinkFate.Linked, LinkFate.WrongCode, LinkFate.NumberTaken }));
        Assert.Equal(1L, await h.Db.ScalarAsync<long>($"SELECT count(*) FROM identity.phone_link WHERE phone = '{Number}'"));
    }

    [Fact]
    public async Task One_account_per_number_is_the_constraints_not_a_check_in_the_code()
    {
        await using var h = await IdentityHarness.CreateAsync(fixture);
        var store = Store(h);
        var first = (await h.SignUpAsync("phoneaa09", "phoneshow09")).PlayerId;
        var second = (await h.SignUpAsync("phoneaa10", "phoneshow10")).PlayerId;

        await store.RequestLinkAsync(first, Number, Ct);
        await store.RequestLinkAsync(second, Number, Ct);
        Assert.Equal(LinkFate.Linked, (await store.LinkAsync(first, await IssueAsync(store, Number), Ct)).Fate);

        // The bot refuses a linked number — but its check may have run before the link committed: a second live code got out.
        Assert.Equal(LinkCodeFate.LinkedElsewhere, (await store.IssueLinkCodeAsync(Share(Number), Ct)).Fate);
        var late = await ForgeLiveLinkCodeAsync(h, Number);

        Assert.Equal(new LinkResult(LinkFate.NumberTaken), await store.LinkAsync(second, late, Ct));
        Assert.Null(await store.ReadPhoneAsync(second, Ct));
        Assert.Equal((short)0, await h.Db.ScalarAsync<short>($"SELECT state FROM identity.phone_request WHERE player_id = {second}")); // rolled back
    }

    [Fact]
    public async Task The_fifth_wrong_try_kills_the_code()
    {
        await using var h = await IdentityHarness.CreateAsync(fixture);
        var store = Store(h);
        var player = (await h.SignUpAsync("phoneaa11", "phoneshow11")).PlayerId;

        await store.RequestLinkAsync(player, Number, Ct);
        var code = await IssueAsync(store, Number);
        for (var i = 0; i < PhonePolicy.WrongTriesPerCode; i++)
        {
            Assert.Equal(LinkFate.WrongCode, (await store.LinkAsync(player, i % 2 == 0 ? Other(code) : "12x", Ct)).Fate);
        }

        Assert.Equal(LinkFate.WrongCode, (await store.LinkAsync(player, code, Ct)).Fate);
        Assert.Equal((short)2, await h.Db.ScalarAsync<short>($"SELECT state FROM identity.phone_code WHERE phone = '{Number}'"));
    }

    [Fact]
    public async Task Ten_misses_in_an_hour_lock_the_account_until_the_oldest_leaves_the_hour()
    {
        await using var h = await IdentityHarness.CreateAsync(fixture);
        var store = Store(h);
        var player = (await h.SignUpAsync("phoneaa12", "phoneshow12")).PlayerId;

        await store.RequestLinkAsync(player, Number, Ct);
        for (var i = 0; i < PhonePolicy.MissesPerWindow; i++)
        {
            Assert.Equal(LinkFate.WrongCode, (await store.LinkAsync(player, "000000", Ct)).Fate);
        }

        Assert.Equal(LinkFate.Locked, (await store.LinkAsync(player, "000000", Ct)).Fate);
        Assert.Equal(PhoneRequestFate.Locked, (await store.RequestLinkAsync(player, Number, Ct)).Fate);
        Assert.Equal(10L, await h.Db.ScalarAsync<long>($"SELECT count(*) FROM identity.phone_miss WHERE player_id = {player}")); // a refusal is not a miss

        h.Clock.Advance(PhonePolicy.MissWindow);
        Assert.Equal(PhoneRequestFate.Requested, (await store.RequestLinkAsync(player, Number, Ct)).Fate);
    }

    [Fact]
    public async Task The_bot_gives_a_code_at_most_every_30_seconds_and_5_an_hour_and_none_for_a_linked_number()
    {
        await using var h = await IdentityHarness.CreateAsync(fixture);
        var store = Store(h);

        Assert.Equal(LinkCodeFate.Issued, (await store.IssueLinkCodeAsync(Share(Number), Ct)).Fate);
        Assert.Equal(LinkCodeFate.TooSoon, (await store.IssueLinkCodeAsync(Share(Number), Ct)).Fate);
        for (var i = 1; i < PhonePolicy.LinkCodesPerWindow; i++)
        {
            h.Clock.Advance(PhonePolicy.LeastBetweenCodes);
            Assert.Equal(LinkCodeFate.Issued, (await store.IssueLinkCodeAsync(Share(Number), Ct)).Fate);
        }

        h.Clock.Advance(PhonePolicy.LeastBetweenCodes);
        Assert.Equal(LinkCodeFate.TooMany, (await store.IssueLinkCodeAsync(Share(Number), Ct)).Fate);
        Assert.Equal(LinkCodeFate.TooMany, (await store.IssueLinkCodeAsync(Share(Number, Stranger), Ct)).Fate); // the number's count

        // Only the newest code of a number is live.
        Assert.Equal(1L, await h.Db.ScalarAsync<long>($"SELECT count(*) FROM identity.phone_code WHERE phone = '{Number}' AND state = 0"));

        h.Clock.Advance(PhonePolicy.CodeWindow);
        var player = (await h.SignUpAsync("phoneaa13", "phoneshow13")).PlayerId;
        await store.RequestLinkAsync(player, Number, Ct);
        Assert.Equal(LinkFate.Linked, (await store.LinkAsync(player, await IssueAsync(store, Number), Ct)).Fate);
        h.Clock.Advance(PhonePolicy.LeastBetweenCodes);
        Assert.Equal(LinkCodeFate.LinkedElsewhere, (await store.IssueLinkCodeAsync(Share(Number), Ct)).Fate);
    }

    [Fact]
    public async Task A_link_code_that_never_reached_the_chat_is_dead_and_does_not_hold_the_next_one_back()
    {
        await using var h = await IdentityHarness.CreateAsync(fixture);
        var store = Store(h);
        var player = (await h.SignUpAsync("phoneaa20", "phoneshow20")).PlayerId;
        await store.RequestLinkAsync(player, Number, Ct);

        var lost = await store.IssueLinkCodeAsync(Share(Number), Ct);
        Assert.True(await store.DropUndeliveredAsync(lost.CodeId, Ct));
        var next = await store.IssueLinkCodeAsync(Share(Number), Ct); // at once: the lost one does not count as "just sent"

        Assert.Equal(LinkCodeFate.Issued, next.Fate);
        Assert.Equal(LinkFate.WrongCode, (await store.LinkAsync(player, lost.Code, Ct)).Fate);
        Assert.Equal(LinkFate.Linked, (await store.LinkAsync(player, next.Code, Ct)).Fate);
    }

    [Fact]
    public async Task An_update_telegram_sends_again_is_handled_once_per_bot()
    {
        await using var h = await IdentityHarness.CreateAsync(fixture);
        var store = Store(h);

        var share = Share(Number);
        Assert.Equal(LinkCodeFate.Issued, (await store.IssueLinkCodeAsync(share, Ct)).Fate);
        h.Clock.Advance(PhonePolicy.LeastBetweenCodes);
        Assert.Equal(LinkCodeFate.AlreadyHandled, (await store.IssueLinkCodeAsync(share, Ct)).Fate);
        Assert.Equal(1L, await h.Db.ScalarAsync<long>($"SELECT count(*) FROM identity.phone_code WHERE phone = '{Number}'"));

        Assert.True(await store.ClaimUpdateAsync(Bot, 999, Ct));
        Assert.False(await store.ClaimUpdateAsync(Bot, 999, Ct));
        Assert.True(await store.ClaimUpdateAsync(Bot + 1, 999, Ct)); // another bot numbers its own updates
    }

    [Fact]
    public async Task Unlinking_takes_the_code_sent_to_the_linked_chat()
    {
        await using var h = await IdentityHarness.CreateAsync(fixture);
        var store = Store(h);
        var player = (await h.SignUpAsync("phoneaa14", "phoneshow14")).PlayerId;

        Assert.Equal(new UnlinkCodeIssue(UnlinkCodeFate.NotLinked), await store.IssueUnlinkCodeAsync(player, Ct));
        await LinkAsync(store, player, Number);

        var issue = await store.IssueUnlinkCodeAsync(player, Ct);
        Assert.Equal(UnlinkCodeFate.Issued, issue.Fate);
        Assert.Equal(Owner, issue.TelegramChatId);
        Assert.Equal(UnlinkFate.WrongCode, await store.UnlinkAsync(player, Other(issue.Code!), Ct));
        Assert.Equal(UnlinkFate.Unlinked, await store.UnlinkAsync(player, issue.Code, Ct));

        Assert.Null(await store.ReadPhoneAsync(player, Ct));
        Assert.Equal(1L, await h.Db.ScalarAsync<long>($"SELECT count(*) FROM identity.phone_event WHERE player_id = {player} AND kind = 2"));
        Assert.Equal(UnlinkFate.NotLinked, await store.UnlinkAsync(player, issue.Code, Ct));

        // The number is free again, for this account or another.
        var other = (await h.SignUpAsync("phoneaa15", "phoneshow15")).PlayerId;
        h.Clock.Advance(PhonePolicy.LeastBetweenCodes);
        await LinkAsync(store, other, Number);
    }

    [Fact]
    public async Task An_unlink_code_telegram_did_not_take_is_dead_and_three_an_hour_at_most()
    {
        await using var h = await IdentityHarness.CreateAsync(fixture);
        var store = Store(h);
        var player = (await h.SignUpAsync("phoneaa16", "phoneshow16")).PlayerId;
        await LinkAsync(store, player, Number);

        var lost = await store.IssueUnlinkCodeAsync(player, Ct);
        Assert.True(await store.DropUndeliveredAsync(lost.CodeId, Ct));
        Assert.False(await store.DropUndeliveredAsync(lost.CodeId, Ct));
        Assert.Equal(UnlinkFate.WrongCode, await store.UnlinkAsync(player, lost.Code, Ct));

        var replaced = await store.IssueUnlinkCodeAsync(player, Ct);
        var newest = await store.IssueUnlinkCodeAsync(player, Ct);
        Assert.Equal(UnlinkFate.WrongCode, await store.UnlinkAsync(player, replaced.Code, Ct)); // only the newest is live
        Assert.Equal(UnlinkCodeFate.TooMany, (await store.IssueUnlinkCodeAsync(player, Ct)).Fate);
        Assert.Equal(UnlinkFate.Unlinked, await store.UnlinkAsync(player, newest.Code, Ct));
    }

    [Fact]
    public async Task A_bot_or_a_crowd_name_never_holds_a_number()
    {
        await using var h = await IdentityHarness.CreateAsync(fixture);
        var store = Store(h);
        var bot = (await h.SignUpAsync("phonebot01", "phonebotshow1")).PlayerId;
        var crowd = (await h.SignUpAsync("phonecrowd01", "phonecrowdsh1")).PlayerId;
        await ExecuteAsync(h.Db.Admin, $"UPDATE identity.player SET kind = 2 WHERE id = {bot}");
        await ExecuteAsync(h.Db.Admin, $"UPDATE identity.player SET kind = 3 WHERE id = {crowd}");

        Assert.Equal(PhoneRequestFate.NotAPerson, (await store.RequestLinkAsync(bot, Number, Ct)).Fate);
        Assert.Equal(LinkFate.NotAPerson, (await store.LinkAsync(crowd, "123456", Ct)).Fate);

        foreach (var (player, kind) in new[] { (bot, 2), (crowd, 3), (bot, 1) })
        {
            var refused = await Assert.ThrowsAsync<PostgresException>(() => ExecuteAsync(
                h.Db.Admin,
                $"INSERT INTO identity.phone_link (player_id, kind, phone, telegram_user_id, telegram_chat_id, linked_at) VALUES ({player}, {kind}, '{Number}', 1, 1, now())"));
            Assert.Contains(refused.SqlState, new[] { PostgresErrorCodes.CheckViolation, PostgresErrorCodes.ForeignKeyViolation });
        }

        // A linked person cannot be turned into a bot under its number.
        var person = (await h.SignUpAsync("phoneaa17", "phoneshow17")).PlayerId;
        await LinkAsync(store, person, Number);
        var turned = await Assert.ThrowsAsync<PostgresException>(() => ExecuteAsync(h.Db.Admin, $"UPDATE identity.player SET kind = 2 WHERE id = {person}"));
        Assert.Equal(PostgresErrorCodes.ForeignKeyViolation, turned.SqlState);
    }

    [Theory]
    [InlineData("UPDATE identity.phone_link SET phone = '84387654321'")]
    [InlineData("UPDATE identity.phone_link SET telegram_user_id = 1")]
    [InlineData("UPDATE identity.phone_event SET phone = '84387654321'")]
    [InlineData("DELETE FROM identity.phone_event")]
    [InlineData("UPDATE identity.phone_code SET hash = salt || salt")]
    [InlineData("UPDATE identity.phone_code SET expires_at = expires_at + interval '1 day'")]
    [InlineData("UPDATE identity.phone_request SET phone = '84387654321'")]
    [InlineData("UPDATE identity.telegram_bot SET enabled = true")]
    [InlineData("UPDATE identity.telegram_bot SET token_sealed = NULL")]
    [InlineData("UPDATE identity.telegram_bot SET version = version + 1")]
    [InlineData("SELECT identity.admin_set_telegram_bot_enabled(1, false)")]
    [InlineData("SELECT * FROM identity.admin_telegram_bot()")]
    public async Task The_runtime_role_cannot_edit_a_link_an_event_a_code_or_the_bots_token(string sql)
    {
        await using var h = await IdentityHarness.CreateAsync(fixture);
        var refused = await Assert.ThrowsAsync<PostgresException>(() => ExecuteAsync(h.Db.App, sql));
        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, refused.SqlState);
    }

    [Fact]
    public async Task The_admin_sets_the_bots_token_sealed_only_through_its_role_and_never_reads_it_back()
    {
        await using var h = await IdentityHarness.CreateAsync(fixture);
        await using var admin = NpgsqlDataSource.Create(PostgresFixture.AsBackofficeRole(h.Db.AppConnectionString));
        var bots = new TelegramBotStore(h.Db.App, h.Clock);
        var sealedToken = Enumerable.Range(0, 80).Select(i => (byte)i).ToArray();

        // Not without a token; then a token, a new version each time.
        var off = await Assert.ThrowsAsync<PostgresException>(() => ExecuteAsync(admin, "SELECT identity.admin_set_telegram_bot_enabled(7, true)"));
        Assert.Equal(PostgresErrorCodes.CheckViolation, off.SqlState);
        Assert.Equal(1, await ScalarAsync<int>(admin, "SELECT identity.admin_set_telegram_bot_token(7, $1)", sealedToken));
        Assert.Equal(2, await ScalarAsync<int>(admin, "SELECT identity.admin_set_telegram_bot_token(7, $1)", sealedToken));
        await ExecuteAsync(admin, "SELECT identity.admin_set_telegram_bot_enabled(7, true)");

        var state = await bots.ReadAsync(Ct);
        Assert.True(state.Enabled);
        Assert.Equal(2, state.Version);
        Assert.Equal(sealedToken, state.SealedToken);
        Assert.False(state.IsOpen); // not checked yet

        // The worker's check of an older version is dropped; of the current one, written.
        Assert.False(await bots.RecordCheckAsync(1, 123456789, "old_bot", null, Ct));
        Assert.True(await bots.RecordCheckAsync(2, 123456789, "lienhe_bot", null, Ct));
        Assert.True((await bots.ReadAsync(Ct)).IsOpen);
        Assert.Equal(3, await ScalarAsync<int>(admin, "SELECT identity.admin_set_telegram_bot_token(7, $1)", sealedToken));
        Assert.False((await bots.ReadAsync(Ct)).IsOpen); // a new token closes until it is checked
        Assert.True(await bots.RecordCheckAsync(3, null, null, "unauthorized", Ct));
        Assert.False((await bots.ReadAsync(Ct)).IsOpen);

        // The page's read has everything but the token; the admin's role reads nothing else.
        await using (var read = admin.CreateCommand("SELECT * FROM identity.admin_telegram_bot()"))
        await using (var reader = await read.ExecuteReaderAsync(Ct))
        {
            Assert.True(await reader.ReadAsync(Ct));
            var columns = Enumerable.Range(0, reader.FieldCount).Select(reader.GetName).ToList();
            Assert.Contains("has_token", columns);
            Assert.DoesNotContain(columns, c => c.Contains("sealed", StringComparison.Ordinal) || c == "token");
            Assert.Equal(3, reader.GetInt32(columns.IndexOf("version")));
            Assert.Equal("unauthorized", reader.GetString(columns.IndexOf("check_error")));
        }

        foreach (var sql in new[] { "SELECT token_sealed FROM identity.telegram_bot", "UPDATE identity.telegram_bot SET enabled = false", "SELECT * FROM identity.phone_link" })
        {
            var refused = await Assert.ThrowsAsync<PostgresException>(() => ExecuteAsync(admin, sql));
            Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, refused.SqlState);
        }

        // The role the page writes through is nobody's member and has no member.
        Assert.Equal(0L, await h.Db.ScalarAsync<long>(
            "SELECT count(*) FROM pg_auth_members m WHERE m.member = 'telegram_bot_admin'::regrole OR m.roleid = 'telegram_bot_admin'::regrole"));
        Assert.False(await h.Db.ScalarAsync<bool>("SELECT rolcanlogin FROM pg_roles WHERE rolname = 'telegram_bot_admin'"));
    }

    [Fact]
    public async Task The_sweep_removes_only_what_outlived_its_retention()
    {
        await using var h = await IdentityHarness.CreateAsync(fixture);
        var store = Store(h);
        var player = (await h.SignUpAsync("phoneaa18", "phoneshow18")).PlayerId;

        await LinkAsync(store, player, Number);
        var fresh = (await h.SignUpAsync("phoneaa19", "phoneshow19")).PlayerId;
        await store.RequestLinkAsync(fresh, OtherNumber, Ct);
        await store.LinkAsync(fresh, "000000", Ct);

        Assert.Equal(0, await store.SweepAsync(Ct));
        h.Clock.Advance(PhoneStore.RequestRetention + TimeSpan.FromMinutes(1));
        Assert.Equal(5, await store.SweepAsync(Ct)); // two requests, one code, one miss, one update

        Assert.Equal(0L, await h.Db.ScalarAsync<long>("SELECT count(*) FROM identity.phone_request"));
        Assert.Equal(0L, await h.Db.ScalarAsync<long>("SELECT count(*) FROM identity.phone_code"));
        Assert.Equal(0L, await h.Db.ScalarAsync<long>("SELECT count(*) FROM identity.phone_miss"));
        Assert.Equal(0L, await h.Db.ScalarAsync<long>("SELECT count(*) FROM identity.telegram_update"));
        Assert.Equal(Number, await store.ReadPhoneAsync(player, Ct)); // links and events stay
        Assert.Equal(1L, await h.Db.ScalarAsync<long>("SELECT count(*) FROM identity.phone_event"));
    }

    private static PhoneStore Store(IdentityHarness h) => new(h.Db.App, h.Clock);

    private PhoneShare Share(string phone, long telegramUser = Owner) => new(Bot, _update++, phone, telegramUser, telegramUser);

    private async Task<string> IssueAsync(PhoneStore store, string phone)
    {
        var issue = await store.IssueLinkCodeAsync(Share(phone), Ct);
        Assert.Equal(LinkCodeFate.Issued, issue.Fate);
        return issue.Code!;
    }

    private async Task LinkAsync(PhoneStore store, long player, string phone)
    {
        Assert.Equal(PhoneRequestFate.Requested, (await store.RequestLinkAsync(player, phone, Ct)).Fate);
        Assert.Equal(LinkFate.Linked, (await store.LinkAsync(player, await IssueAsync(store, phone), Ct)).Fate);
    }

    /// <summary>A second live link code, written as if the bot's "is it linked?" ran before a link committed.</summary>
    private static async Task<string> ForgeLiveLinkCodeAsync(IdentityHarness h, string phone)
    {
        var code = PhoneCodes.NewCode();
        var salt = PhoneCodes.NewSalt();
        await using var command = h.Db.Admin.CreateCommand(
            """
            INSERT INTO identity.phone_code (purpose, phone, telegram_user_id, telegram_chat_id, salt, hash, created_at, expires_at)
            VALUES (1, $1, $2, $2, $3, $4, $5, $5 + interval '5 minutes')
            """);
        command.Parameters.Add(new NpgsqlParameter { Value = phone });
        command.Parameters.Add(new NpgsqlParameter { Value = Owner });
        command.Parameters.Add(new NpgsqlParameter { Value = salt });
        command.Parameters.Add(new NpgsqlParameter { Value = PhoneCodes.Hash(salt, code) });
        command.Parameters.Add(new NpgsqlParameter { Value = h.Clock.GetUtcNow() });
        await command.ExecuteNonQueryAsync(Ct);
        return code;
    }

    /// <summary>A well-formed code that is not <paramref name="code"/>.</summary>
    private static string Other(string code) => code == "000000" ? "000001" : "000000";

    private static async Task ExecuteAsync(NpgsqlDataSource source, string sql)
    {
        await using var command = source.CreateCommand(sql);
        await command.ExecuteNonQueryAsync(Ct);
    }

    private static async Task<T> ScalarAsync<T>(NpgsqlDataSource source, string sql, byte[] parameter)
    {
        await using var command = source.CreateCommand(sql);
        command.Parameters.Add(new NpgsqlParameter { Value = parameter });
        return (T)(await command.ExecuteScalarAsync(Ct))!;
    }

    private static async Task<(long, long)> ReadPairAsync(IdentityHarness h, string sql)
    {
        await using var command = h.Db.Admin.CreateCommand(sql);
        await using var reader = await command.ExecuteReaderAsync(Ct);
        Assert.True(await reader.ReadAsync(Ct));
        return (reader.GetInt64(0), reader.GetInt64(1));
    }
}
