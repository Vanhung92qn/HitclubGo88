using System.Text.Json;
using System.Text.RegularExpressions;
using Platform.Infrastructure.Backoffice;
using Platform.Infrastructure.Giftcodes;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.MoneyAdjustments;
using Platform.Ledger.Tests.TaiXiu;
using static Platform.Ledger.Tests.Giftcodes.GiftcodeStoreTests;

namespace Platform.Ledger.Tests.Giftcodes;

/// <summary>
/// The admin's giftcode page (V521; docs/THIET-KE-GIFTCODE.md §8) as the admin host writes it (backoffice_app through giftcode_admin's
/// functions, one audit row a write): a click sent again is the same campaign, another content under it is refused; a typed code that
/// exists, a username that is not a person, an account named twice are refused by name and write nothing; caps never go below what is
/// used; what the page reads is what the database holds.
/// </summary>
public sealed partial class GiftcodeAdminTests(PostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_same_click_is_the_same_campaign_and_another_content_under_it_is_a_conflict()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var backoffice = MoneyAdjustmentTests.Backoffice(db);
        var admin = Admin(backoffice);
        var actor = await MoneyAdjustmentTests.AdminUserAsync(db);
        var request = Guid.NewGuid();
        var input = new GiftcodeCampaignInput("Lô", null, GiftcodeKind.Batch, await RulesAsync(db, 10_000), true, new GiftcodeCodesInput(null, 50, 10, "lo-", 1, null));

        var first = await admin.CreateAsync(request, input, actor, "owner", null, Ct);
        var again = await admin.CreateAsync(request, input, actor, "owner", null, Ct);
        var other = await admin.CreateAsync(request, input with { Name = "Lô khác" }, actor, "owner", null, Ct);

        Assert.Equal((GiftcodeAdminResult.Done, 50), (first.Result, first.Codes));
        Assert.Equal((GiftcodeAdminResult.Done, first.CampaignId, 50), (again.Result, again.CampaignId, again.Codes));
        Assert.Equal(GiftcodeAdminResult.Conflict, other.Result);
        Assert.Equal("1 50", await db.ScalarAsync<string>("SELECT (SELECT count(*) FROM game.giftcode_campaign) || ' ' || (SELECT count(*) FROM game.giftcode_code)"));
        Assert.Equal(1L, await db.ScalarAsync<long>("SELECT count(*) FROM audit.event WHERE action = 'giftcode.campaign.create'"));
        // Fifty distinct codes of the prefix and the alphabet without 0, 1, I, O.
        var codes = await CodesOfAsync(db, first.CampaignId!.Value);
        Assert.Equal(50, codes.Distinct().Count());
        Assert.All(codes, code => Assert.Matches(Generated(), code));
    }

    [Fact]
    public async Task A_typed_code_that_exists_is_named_and_nothing_is_written()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var backoffice = MoneyAdjustmentTests.Backoffice(db);
        await CampaignAsync(db, "Một", Shared("TET2027", uses: 10), await RulesAsync(db, 1_000));

        var made = await Admin(backoffice).CreateAsync(
            Guid.NewGuid(), new GiftcodeCampaignInput("Hai", null, GiftcodeKind.Shared, await RulesAsync(db, 1_000), true, Shared("tet 2027", 10)),
            await MoneyAdjustmentTests.AdminUserAsync(db), "owner", null, Ct);

        Assert.Equal(GiftcodeAdminResult.CodeTaken, made.Result);
        Assert.Equal(["TET2027"], made.Names);
        Assert.Equal(1L, await db.ScalarAsync<long>("SELECT count(*) FROM game.giftcode_campaign"));
    }

    [Fact]
    public async Task A_personal_campaign_names_persons_once_each()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var backoffice = MoneyAdjustmentTests.Backoffice(db);
        var admin = Admin(backoffice);
        var actor = await MoneyAdjustmentTests.AdminUserAsync(db);
        var world = new TaiXiuWorld(db);
        var ann = await world.PlayerAsync(0, Ct);
        var bob = await world.PlayerAsync(0, Ct);
        var bot = await world.PlayerAsync(0, Ct);
        await db.ScalarAsync<int>($"WITH x AS (UPDATE identity.player SET kind = 2 WHERE id = {bot.Id}) SELECT 1");
        var rules = await RulesAsync(db, 1_000);

        var strangers = await admin.CreateAsync(
            Guid.NewGuid(), new GiftcodeCampaignInput("Riêng", null, GiftcodeKind.Personal, rules, true, new GiftcodeCodesInput(null, 0, 10, null, 1, [$"user{ann.Id}", $"user{bot.Id}", "nobody00"])),
            actor, "owner", null, Ct);
        Assert.Equal(GiftcodeAdminResult.NotPersons, strangers.Result);
        Assert.Equal(["nobody00", $"user{bot.Id}"], strangers.Names);
        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM game.giftcode_campaign"));

        var made = await admin.CreateAsync(
            Guid.NewGuid(), new GiftcodeCampaignInput("Riêng", null, GiftcodeKind.Personal, rules, true, new GiftcodeCodesInput(null, 0, 10, null, 1, [$"user{ann.Id}", $" USER{ann.Id}"])),
            actor, "owner", null, Ct);
        Assert.Equal((GiftcodeAdminResult.Done, 1), (made.Result, made.Codes));

        var twice = await admin.AddCodesAsync(Guid.NewGuid(), made.CampaignId!.Value, new GiftcodeCodesInput(null, 0, 10, null, 1, [$"user{ann.Id}", $"user{bob.Id}"]), actor, "owner", null, Ct);
        Assert.Equal(GiftcodeAdminResult.AlreadyNamed, twice.Result);
        Assert.Equal([$"user{ann.Id}"], twice.Names);

        var request = Guid.NewGuid();
        var added = await admin.AddCodesAsync(request, made.CampaignId!.Value, new GiftcodeCodesInput(null, 0, 10, null, 1, [$"user{bob.Id}"]), actor, "owner", null, Ct);
        var replayed = await admin.AddCodesAsync(request, made.CampaignId!.Value, new GiftcodeCodesInput(null, 0, 10, null, 1, [$"user{bob.Id}"]), actor, "owner", null, Ct);
        Assert.Equal((GiftcodeAdminResult.Done, 1), (added.Result, added.Codes));
        Assert.Equal((GiftcodeAdminResult.Done, 1), (replayed.Result, replayed.Codes));
        Assert.Equal(
            $"{ann.Id},{bob.Id}",
            await db.ScalarAsync<string>($"SELECT string_agg(player_id::text, ',' ORDER BY player_id) FROM game.giftcode_code WHERE campaign_id = {made.CampaignId}"));
    }

    /// <summary>A cap below what is used or paid is refused by its name; a change never touches the amounts (they are not its to change).</summary>
    [Fact]
    public async Task A_change_keeps_the_amounts_and_never_goes_below_what_is_used()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var backoffice = MoneyAdjustmentTests.Backoffice(db);
        var admin = Admin(backoffice);
        var actor = await MoneyAdjustmentTests.AdminUserAsync(db);
        var world = new TaiXiuWorld(db);
        var rules = await RulesAsync(db, 10_000);
        var campaign = await CampaignAsync(db, "Đổi", Shared("EDIT2027", uses: 10), rules);
        Assert.IsType<GiftcodeOutcome.Taken>(await TakeAsync(db, (await world.PlayerAsync(0, Ct)).Id, "EDIT2027"));
        Assert.IsType<GiftcodeOutcome.Taken>(await TakeAsync(db, (await world.PlayerAsync(0, Ct)).Id, "EDIT2027"));

        var uses = await admin.ChangeAsync(campaign, new GiftcodeCampaignChange("Đổi", null, rules with { MostUses = 1 }, true), actor, "owner", null, Ct);
        var budget = await admin.ChangeAsync(campaign, new GiftcodeCampaignChange("Đổi", null, rules with { Budget = 15_000 }, true), actor, "owner", null, Ct);
        var changed = await admin.ChangeAsync(
            campaign, new GiftcodeCampaignChange("Đổi tên", "ghi chú", rules with { AmountLeast = 1, AmountMost = 900_000, MostUses = 5, DailyFrom = 60, DailyTo = 120 }, false), actor, "owner", null, Ct);

        Assert.Equal((GiftcodeAdminResult.BelowUsed, "uses"), (uses.Result, uses.Problem));
        Assert.Equal((GiftcodeAdminResult.BelowUsed, "budget"), (budget.Result, budget.Problem));
        Assert.Equal(GiftcodeAdminResult.Done, changed.Result);
        Assert.Equal("Đổi tên ghi chú 10000 10000 5 60 120 f", await db.ScalarAsync<string>(
            "SELECT concat_ws(' ', name, note, amount_least, amount_most, most_uses, daily_from, daily_to, mail) FROM game.giftcode_campaign"));
        Assert.Equal(1L, await db.ScalarAsync<long>("SELECT count(*) FROM audit.event WHERE action = 'giftcode.campaign.change'"));
    }

    /// <summary>
    /// Codes a player never below what a player took (review 1, finding 1): it would leave GiftcodeWithinItsLimits failing for ever, and the
    /// books not clean stop the nightly compaction. Down to what was taken is allowed, and the books stay clean (mutation: drop GFT08).
    /// </summary>
    [Fact]
    public async Task Codes_a_player_never_go_below_what_a_player_took()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var backoffice = MoneyAdjustmentTests.Backoffice(db);
        var admin = Admin(backoffice);
        var actor = await MoneyAdjustmentTests.AdminUserAsync(db);
        var player = await new TaiXiuWorld(db).PlayerAsync(0, Ct);
        var rules = await RulesAsync(db, 1_000) with { PerPlayer = 3 };
        var campaign = await CampaignAsync(db, "Ba mã", new GiftcodeCodesInput(null, 3, 10, "PP", 5, null), rules, GiftcodeKind.Batch);
        var codes = await CodesOfAsync(db, campaign);
        Assert.IsType<GiftcodeOutcome.Taken>(await TakeAsync(db, player.Id, codes[0]));
        Assert.IsType<GiftcodeOutcome.Taken>(await TakeAsync(db, player.Id, codes[1]));

        var below = await admin.ChangeAsync(campaign, new GiftcodeCampaignChange("Ba mã", null, rules with { PerPlayer = 1 }, true), actor, "owner", null, Ct);
        var down = await admin.ChangeAsync(campaign, new GiftcodeCampaignChange("Ba mã", null, rules with { PerPlayer = 2 }, true), actor, "owner", null, Ct);

        Assert.Equal((GiftcodeAdminResult.BelowUsed, "per_player"), (below.Result, below.Problem));
        Assert.Equal(GiftcodeAdminResult.Done, down.Result);
        Assert.Equal(2, await db.ScalarAsync<short>($"SELECT per_player FROM game.giftcode_campaign WHERE id = {campaign}"));
        Assert.Equal(GiftcodeRefusal.PlayerLimit, Assert.IsType<GiftcodeOutcome.Refused>(await TakeAsync(db, player.Id, codes[2])).Why);
        var report = await new Platform.Infrastructure.Reconciliation.LedgerReconciler(
            db.App, new Platform.Infrastructure.Outbox.OutboxMonitor(db.App),
            Microsoft.Extensions.Options.Options.Create(new Platform.Infrastructure.Reconciliation.ReconciliationOptions { OutboxLagThreshold = TimeSpan.FromMinutes(5) }),
            new Platform.Ledger.Tests.Outbox.RecordingLogger<Platform.Infrastructure.Reconciliation.LedgerReconciler>()).RunAsync(Ct);
        Assert.True(report.IsClean, string.Join("; ", report.Violations.Select(v => $"{v.Check} {v.Subject}: {v.Detail}")));
    }

    /// <summary>
    /// GFT08 counts a player's uses under the campaign's lock: a use in flight (it holds the campaign) commits while the change waits, and
    /// the change sees it (mutation: count before the lock, and the change goes through under a player's two codes).
    /// </summary>
    [Fact]
    public async Task Codes_a_player_are_counted_after_a_use_in_flight()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var backoffice = MoneyAdjustmentTests.Backoffice(db);
        var admin = Admin(backoffice);
        var actor = await MoneyAdjustmentTests.AdminUserAsync(db);
        var player = await new TaiXiuWorld(db).PlayerAsync(0, Ct);
        var rules = await RulesAsync(db, 1_000) with { PerPlayer = 3 };
        var campaign = await CampaignAsync(db, "Đang nhận", new GiftcodeCodesInput(null, 2, 10, "FL", 5, null), rules, GiftcodeKind.Batch);
        var ids = await CodeIdsAsync(db, campaign);
        Assert.IsType<GiftcodeOutcome.Taken>(await TakeAsync(db, player.Id, (await CodesOfAsync(db, campaign))[0]));

        // The second use in flight, as the store writes it: the campaign locked, the use's row and counters written, not committed.
        await using var holder = await db.Admin.OpenConnectionAsync(Ct);
        await using var inFlight = await holder.BeginTransactionAsync(Ct);
        await using (var use = new Npgsql.NpgsqlCommand(
            $"""
            SELECT 1 FROM game.giftcode_campaign WHERE id = {campaign} FOR UPDATE;
            UPDATE game.giftcode_campaign SET used = used + 1, paid = paid + 1000 WHERE id = {campaign};
            UPDATE game.giftcode_code SET used = used + 1 WHERE id = {ids[1]};
            INSERT INTO game.giftcode_redemption (campaign_id, code_id, player_id, amount) VALUES ({campaign}, {ids[1]}, {player.Id}, 1000);
            """, holder, inFlight))
        {
            await use.ExecuteNonQueryAsync(Ct);
        }

        var change = admin.ChangeAsync(campaign, new GiftcodeCampaignChange("Đang nhận", null, rules with { PerPlayer = 1 }, true), actor, "owner", null, Ct);
        await LockWaits.UntilOneAsync(db, Ct);
        await inFlight.CommitAsync(Ct);

        Assert.Equal((GiftcodeAdminResult.BelowUsed, "per_player"), ((await change).Result, (await change).Problem));
        Assert.Equal(3, await db.ScalarAsync<short>($"SELECT per_player FROM game.giftcode_campaign WHERE id = {campaign}"));
    }

    /// <summary>
    /// One click's request id sent to two campaigns at once is one addition: the second waits on the request's lock, then finds the codes of
    /// the first and is refused as another addition (mutation: drop the lock, and both campaigns get codes under one request).
    /// </summary>
    [Fact]
    public async Task One_request_adds_codes_to_one_campaign()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var backoffice = MoneyAdjustmentTests.Backoffice(db);
        var admin = Admin(backoffice);
        var actor = await MoneyAdjustmentTests.AdminUserAsync(db);
        var first = await CampaignAsync(db, "Một", new GiftcodeCodesInput(null, 1, 10, "AA", 1, null), await RulesAsync(db, 1_000), GiftcodeKind.Batch);
        var second = await CampaignAsync(db, "Hai", new GiftcodeCodesInput(null, 1, 10, "BB", 1, null), await RulesAsync(db, 1_000), GiftcodeKind.Batch);
        var request = Guid.NewGuid();

        // The first addition in flight, as V521 writes it: the request's lock, a code under it, not committed.
        await using var holder = await db.Admin.OpenConnectionAsync(Ct);
        await using var inFlight = await holder.BeginTransactionAsync(Ct);
        await using (var add = new Npgsql.NpgsqlCommand(
            $"""
            SELECT pg_advisory_xact_lock(hashtextextended('giftcode-request:' || '{request}', 0));
            INSERT INTO game.giftcode_code (campaign_id, kind, code, most_uses, request_id) VALUES ({first}, 2, 'AAFLIGHT27', 1, '{request}');
            """, holder, inFlight))
        {
            await add.ExecuteNonQueryAsync(Ct);
        }

        var racing = admin.AddCodesAsync(request, second, new GiftcodeCodesInput(null, 1, 10, "BB", 1, null), actor, "owner", null, Ct);
        await LockWaits.UntilOneAsync(db, Ct);
        await inFlight.CommitAsync(Ct);

        Assert.Equal(GiftcodeAdminResult.Conflict, (await racing).Result);
        Assert.Equal(0L, await db.ScalarAsync<long>($"SELECT count(*) FROM game.giftcode_code WHERE campaign_id = {second} AND request_id = '{request}'"));
    }

    [Fact]
    public async Task Rules_that_cannot_be_are_refused_before_the_database()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var backoffice = MoneyAdjustmentTests.Backoffice(db);
        var admin = Admin(backoffice);
        var actor = await MoneyAdjustmentTests.AdminUserAsync(db);
        var rules = await RulesAsync(db, 10_000);

        async Task<string?> ProblemAsync(GiftcodeCampaignInput input) => (await admin.CreateAsync(Guid.NewGuid(), input, actor, "owner", null, Ct)).Problem;

        Assert.Equal("amount_step", await ProblemAsync(new("A", null, GiftcodeKind.Shared, rules with { AmountMost = 10_500 }, true, Shared("STEP2027", 1))));
        Assert.Equal("time", await ProblemAsync(new("A", null, GiftcodeKind.Shared, rules with { EndsAt = rules.StartsAt }, true, Shared("TIME2027", 1))));
        Assert.Equal("name", await ProblemAsync(new(" ", null, GiftcodeKind.Shared, rules, true, Shared("NAME2027", 1))));
        Assert.Equal("code", await ProblemAsync(new("A", null, GiftcodeKind.Shared, rules, true, Shared("ab", 1))));
        Assert.Equal("count", await ProblemAsync(new("A", null, GiftcodeKind.Batch, rules, true, new GiftcodeCodesInput(null, 5_001, 10, null, 1, null))));
        Assert.Equal("players", await ProblemAsync(new("A", null, GiftcodeKind.Personal, rules, true, new GiftcodeCodesInput(null, 0, 10, null, 1, []))));
        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM game.giftcode_campaign"));
    }

    /// <summary>What the page reads: the campaign's counters and today's, its codes (found by text or username), its uses.</summary>
    [Fact]
    public async Task The_page_reads_counters_codes_and_uses()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var backoffice = MoneyAdjustmentTests.Backoffice(db);
        var admin = Admin(backoffice);
        var player = await new TaiXiuWorld(db).PlayerAsync(0, Ct);
        var campaign = await CampaignAsync(db, "Đọc", Shared("READ2027", uses: 10), await RulesAsync(db, 3_000));
        Assert.IsType<GiftcodeOutcome.Taken>(await TakeAsync(db, player.Id, "READ2027"));

        using var line = JsonDocument.Parse((await admin.CampaignAsync(campaign, Ct))!);
        var root = line.RootElement;
        Assert.Equal("1 3000 1 1 3000", string.Join(' ', root.GetProperty("used"), root.GetProperty("paid"), root.GetProperty("codes"), root.GetProperty("usedToday"), root.GetProperty("paidToday")));

        using var codes = JsonDocument.Parse(await admin.CodesAsync(campaign, "ead2", null, 100, Ct));
        Assert.Equal("READ2027 1", string.Join(' ', codes.RootElement[0].GetProperty("code"), codes.RootElement[0].GetProperty("used")));
        using var none = JsonDocument.Parse(await admin.CodesAsync(campaign, "zzz", null, 100, Ct));
        Assert.Equal(0, none.RootElement.GetArrayLength());

        // V522: each code says who took it last and when — the codes handed out by hand (the owner, 2026-11-27) — and a taker finds it.
        Assert.Equal($"user{player.Id}", codes.RootElement[0].GetProperty("takenBy").GetString());
        Assert.Equal(
            await db.ScalarAsync<DateTime>("SELECT redeemed_at FROM game.giftcode_redemption"),
            codes.RootElement[0].GetProperty("takenAt").GetDateTimeOffset().UtcDateTime);
        using var byTaker = JsonDocument.Parse(await admin.CodesAsync(campaign, $"USER{player.Id}", null, 100, Ct));
        Assert.Equal("READ2027", byTaker.RootElement[0].GetProperty("code").GetString());
        var fresh = await CampaignAsync(db, "Chưa ai", Shared("NONE2027", uses: 10), await RulesAsync(db, 1_000));
        using var untaken = JsonDocument.Parse(await admin.CodesAsync(fresh, null, null, 100, Ct));
        Assert.Equal(JsonValueKind.Null, untaken.RootElement[0].GetProperty("takenBy").ValueKind);

        using var uses = JsonDocument.Parse(await admin.RedemptionsAsync(campaign, null, null, 100, Ct));
        Assert.Equal($"READ2027 {player.Id} 3000", string.Join(' ', uses.RootElement[0].GetProperty("code"), uses.RootElement[0].GetProperty("playerId"), uses.RootElement[0].GetProperty("amount")));
        Assert.Null(await admin.CampaignAsync(campaign + 1_000, Ct));
    }

    [GeneratedRegex("^LO[23456789ABCDEFGHJKLMNPQRSTUVWXYZ]{10}$")]
    private static partial Regex Generated();
}
