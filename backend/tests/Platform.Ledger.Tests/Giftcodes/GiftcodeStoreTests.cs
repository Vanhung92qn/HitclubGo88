using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using NpgsqlTypes;
using Platform.Core.Ledger;
using Platform.Core.Time;
using Platform.Infrastructure.Ledger;
using Platform.Ledger.Tests.Correctness;
using Platform.Infrastructure.Backoffice;
using Platform.Infrastructure.Giftcodes;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.MoneyAdjustments;
using Platform.Ledger.Tests.TaiXiu;

namespace Platform.Ledger.Tests.Giftcodes;

/// <summary>
/// A player takes a giftcode (V520; docs/THIET-KE-GIFTCODE.md §4, §7) against real PostgreSQL, as the real roles: the admin host
/// (backoffice_app) makes the campaign through V521's function; the API (the runtime role) takes the code in ONE coin issue from
/// coin_issuance into the main account, with the use's row, the counters and the mail in the same transaction. Every refusal moves
/// nothing; a code typed again is told as it was; two at once take what the caps allow and never more.
/// </summary>
public sealed class GiftcodeStoreTests(PostgresFixture fixture)
{
    internal static readonly BusinessCalendar Calendar = BusinessCalendar.FromTimeZoneId(BusinessCalendar.DefaultTimeZoneId);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_shared_code_is_one_coin_issue_into_the_main_account_with_its_use_its_counters_and_its_mail()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var player = await new TaiXiuWorld(db).PlayerAsync(10_000, Ct);
        var campaign = await CampaignAsync(db, "Lì xì Tết", Shared("tet-2027", uses: 100), await RulesAsync(db, 50_000));
        var issuedBefore = await IssuanceAsync(db);

        var taken = Assert.IsType<GiftcodeOutcome.Taken>(await TakeAsync(db, player.Id, " tet 2027 "));

        Assert.Equal(new GiftcodeOutcome.Taken(50_000, 60_000), taken);
        Assert.Equal(60_000L, await MoneyAdjustmentTests.MainAsync(db, player.Id));
        Assert.Equal(issuedBefore - 50_000, await IssuanceAsync(db));
        var code = await CodeIdAsync(db, "TET2027");
        Assert.Equal(
            $"kind 10, key giftcode:{code}:{player.Id}, reference 36:{code}, entries [1:{player.Id}:50000, 90::-50000]",
            await TransactionOfAsync(db, code));
        Assert.Equal($"{campaign} {code} {player.Id} 50000", await db.ScalarAsync<string>(
            "SELECT r.campaign_id || ' ' || r.code_id || ' ' || r.player_id || ' ' || r.amount FROM game.giftcode_redemption AS r"));
        Assert.Equal("1 50000 1", await db.ScalarAsync<string>(
            $"SELECT c.used || ' ' || c.paid || ' ' || x.used FROM game.giftcode_campaign AS c JOIN game.giftcode_code AS x ON x.campaign_id = c.id WHERE c.id = {campaign}"));
        Assert.Equal(
            "Hệ thống|Nhận giftcode thành công|Bạn đã nhận giftcode TET2027 của chương trình \"Lì xì Tết\": +50.000đ. Số dư hiện tại: 60.000đ. Chúc bạn chơi vui vẻ!",
            await db.ScalarAsync<string>($"SELECT sender || '|' || title || '|' || content FROM lobby.mail WHERE player_id = {player.Id}"));
        // Its outbox message: the lobbies are pushed the new balance (cmd 310) as for any posting.
        Assert.Equal(1L, await db.ScalarAsync<long>(
            $"SELECT count(*) FROM outbox.message WHERE (payload::jsonb ->> 'transactionId')::bigint = (SELECT t.id FROM ledger.transaction AS t WHERE t.reference_kind = 36 AND t.reference_id = {code})"));
        Assert.Empty((await LedgerInvariants.CheckAsync(db, Ct)).Violations);
    }

    /// <summary>Typing the code again tells what was taken and when — no second transaction, no second mail, no second count.</summary>
    [Fact]
    public async Task A_code_typed_again_is_told_as_it_was_taken()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var player = await new TaiXiuWorld(db).PlayerAsync(0, Ct);
        await CampaignAsync(db, "Mừng", Shared("MUNG2027", uses: 100), await RulesAsync(db, 20_000));
        Assert.IsType<GiftcodeOutcome.Taken>(await TakeAsync(db, player.Id, "MUNG2027"));
        var at = await db.ScalarAsync<DateTime>("SELECT redeemed_at FROM game.giftcode_redemption");

        var again = Assert.IsType<GiftcodeOutcome.AlreadyTaken>(await TakeAsync(db, player.Id, "mung2027"));

        Assert.Equal(20_000, again.Amount);
        Assert.Equal(new DateTimeOffset(at, TimeSpan.Zero), again.At.ToUniversalTime());
        Assert.Equal(1L, await db.ScalarAsync<long>("SELECT count(*) FROM ledger.transaction WHERE reference_kind = 36"));
        Assert.Equal(1L, await db.ScalarAsync<long>($"SELECT count(*) FROM lobby.mail WHERE player_id = {player.Id}"));
        Assert.Equal(1, await db.ScalarAsync<int>("SELECT used FROM game.giftcode_campaign"));
        Assert.Equal(20_000L, await MoneyAdjustmentTests.MainAsync(db, player.Id));
    }

    /// <summary>A drawn amount is the campaign secret's draw for the code and the player: a step of 1.000 within the range.</summary>
    [Fact]
    public async Task A_drawn_amount_is_the_secrets_draw_for_the_code_and_the_player()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = new TaiXiuWorld(db);
        var players = new[] { await world.PlayerAsync(0, Ct), await world.PlayerAsync(0, Ct), await world.PlayerAsync(0, Ct) };
        var rules = await RulesAsync(db, 10_000) with { AmountMost = 100_000 };
        var campaign = await CampaignAsync(db, "Ngẫu nhiên", Shared("RANDOM27", uses: 100), rules);
        var secret = await db.ScalarAsync<byte[]>($"SELECT secret FROM game.giftcode_campaign WHERE id = {campaign}");
        var code = await CodeIdAsync(db, "RANDOM27");

        foreach (var player in players)
        {
            var taken = Assert.IsType<GiftcodeOutcome.Taken>(await TakeAsync(db, player.Id, "RANDOM27"));
            Assert.Equal(GiftcodeAmount.Of(10_000, 100_000, secret, code, player.Id), taken.Amount);
            Assert.InRange(taken.Amount, 10_000, 100_000);
            Assert.Equal(0, taken.Amount % 1_000);
            Assert.Equal(taken.Amount, Assert.IsType<GiftcodeOutcome.AlreadyTaken>(await TakeAsync(db, player.Id, "RANDOM27")).Amount);
        }

        Assert.Equal(await db.ScalarAsync<long>("SELECT sum(amount)::bigint FROM game.giftcode_redemption"), await db.ScalarAsync<long>("SELECT paid FROM game.giftcode_campaign"));
    }

    /// <summary>Each rule of a campaign refuses by its own name from the database, and a refusal moves nothing at all.</summary>
    [Theory]
    [InlineData("not_yet")]
    [InlineData("ended")]
    [InlineData("expired")]
    [InlineData("paused")]
    [InlineData("outside_hours")]
    [InlineData("not_new")]
    [InlineData("needs_phone")]
    [InlineData("needs_deposit")]
    [InlineData("wrong_label")]
    [InlineData("bot")]
    public async Task Each_rule_refuses_from_the_database_and_moves_nothing(string rule)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var player = await new TaiXiuWorld(db).PlayerAsync(10_000, Ct);
        var now = await NowAsync(db);
        var rules = await RulesAsync(db, 5_000);
        var minute = (int)TimeZoneInfo.ConvertTime(now, Calendar.TimeZone).TimeOfDay.TotalMinutes;
        rules = rule switch
        {
            "not_yet" => rules with { StartsAt = now.AddHours(2), EndsAt = now.AddDays(2) },
            "outside_hours" => rules with { DailyFrom = (short)((minute + 60) % 1440), DailyTo = (short)((minute + 120) % 1440) },
            "not_new" => rules with { NewWithinDays = 7 },
            "needs_phone" => rules with { NeedsPhone = true },
            "needs_deposit" => rules with { LeastDeposit = 100_000 },
            "wrong_label" => rules with { Labels = [7] },
            _ => rules,
        };
        var campaign = await CampaignAsync(db, "Thử", Shared("RULE2027", uses: 100), rules);
        switch (rule)
        {
            case "ended":
                await StatusAsync(db, campaign, GiftcodeCampaignStatus.Ended);
                break;
            case "expired":
                await db.ScalarAsync<int>($"WITH x AS (UPDATE game.giftcode_campaign SET starts_at = now() - interval '2 days', ends_at = now() - interval '1 second' WHERE id = {campaign}) SELECT 1");
                break;
            case "paused":
                await StatusAsync(db, campaign, GiftcodeCampaignStatus.Paused);
                break;
            case "not_new":
                await db.ScalarAsync<int>($"WITH x AS (UPDATE identity.player SET created_at = now() - interval '8 days' WHERE id = {player.Id}) SELECT 1");
                break;
            case "needs_deposit":
                // An approved deposit request of 99.999đ: one short.
                await db.ScalarAsync<int>(
                    $"""
                    WITH x AS (INSERT INTO game.admin_money_adjust (request_id, player_id, amount, reason, source, requested_by, created_by, status,
                                                                    balance_after, done_at, decision, decided_by, decided_at, bank_key)
                               VALUES (gen_random_uuid(), {player.Id}, 99999, 'nạp', 2, {player.Id}, 'player', 2, 99999, now(), 1, 'admin:owner', now(), 'vcb'))
                    SELECT 1
                    """);
                break;
            case "bot":
                await db.ScalarAsync<int>($"WITH x AS (UPDATE identity.player SET kind = 2 WHERE id = {player.Id}) SELECT 1");
                break;
        }

        var refused = Assert.IsType<GiftcodeOutcome.Refused>(await TakeAsync(db, player.Id, "RULE2027"));

        Assert.Equal(
            rule switch
            {
                "not_yet" => GiftcodeRefusal.NotYet,
                "ended" or "expired" => GiftcodeRefusal.Expired,
                "paused" => GiftcodeRefusal.Paused,
                "outside_hours" => GiftcodeRefusal.OutsideHours,
                "not_new" => GiftcodeRefusal.NotNew,
                "needs_phone" => GiftcodeRefusal.NeedsPhone,
                "needs_deposit" => GiftcodeRefusal.NeedsDeposit,
                "wrong_label" => GiftcodeRefusal.WrongLabel,
                _ => GiftcodeRefusal.NotAPerson,
            },
            refused.Why);
        await NothingMovedAsync(db, player.Id, 10_000);
    }

    /// <summary>The caps: a code's uses, a campaign's uses, its budget, its uses of the day, codes per player — each refuses by name.</summary>
    [Theory]
    [InlineData("code_uses", GiftcodeRefusal.UsedUp)]
    [InlineData("campaign_uses", GiftcodeRefusal.UsedUp)]
    [InlineData("budget", GiftcodeRefusal.UsedUp)]
    [InlineData("daily", GiftcodeRefusal.DailyUsedUp)]
    [InlineData("per_player", GiftcodeRefusal.PlayerLimit)]
    public async Task Each_cap_refuses_the_use_beyond_it(string cap, GiftcodeRefusal expected)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = new TaiXiuWorld(db);
        var first = await world.PlayerAsync(0, Ct);
        var second = await world.PlayerAsync(0, Ct);
        var rules = await RulesAsync(db, 10_000);
        rules = cap switch
        {
            "campaign_uses" => rules with { MostUses = 1 },
            "budget" => rules with { Budget = 15_000 },
            "daily" => rules with { DailyMost = 1 },
            _ => rules,
        };
        var codes = cap == "per_player"
            ? new GiftcodeCodesInput(null, 2, 10, "PP", 5, null)
            : Shared("CAP2027", uses: cap == "code_uses" ? 1 : 100);
        var campaign = await CampaignAsync(db, "Trần", codes, rules, cap == "per_player" ? GiftcodeKind.Batch : GiftcodeKind.Shared);
        var texts = await CodesOfAsync(db, campaign);

        Assert.IsType<GiftcodeOutcome.Taken>(await TakeAsync(db, first.Id, texts[0]));
        var beyond = cap == "per_player" ? await TakeAsync(db, first.Id, texts[1]) : await TakeAsync(db, second.Id, texts[0]);

        Assert.Equal(expected, Assert.IsType<GiftcodeOutcome.Refused>(beyond).Why);
        Assert.Equal(1L, await db.ScalarAsync<long>("SELECT count(*) FROM ledger.transaction WHERE reference_kind = 36"));
        Assert.Equal("1 10000", await db.ScalarAsync<string>($"SELECT used || ' ' || paid FROM game.giftcode_campaign WHERE id = {campaign}"));
    }

    /// <summary>
    /// A code that is not one, revoked, or another's personal code: the same words, a miss written. Ten misses of a player (or thirty of an
    /// address) refuse even a good code, without looking it up; misses older than the window do not count, and those older than a day are
    /// deleted as new ones are written.
    /// </summary>
    [Fact]
    public async Task Misses_say_not_found_and_too_many_of_them_refuse_any_code()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = new TaiXiuWorld(db);
        var player = await world.PlayerAsync(0, Ct);
        var owner = await world.PlayerAsync(0, Ct);
        await CampaignAsync(db, "Chung", Shared("GOOD2027", uses: 100), await RulesAsync(db, 1_000));
        var personal = await CampaignAsync(db, "Riêng", new GiftcodeCodesInput(null, 0, 10, "VIP", 1, [$"user{owner.Id}"]), await RulesAsync(db, 1_000), GiftcodeKind.Personal);
        var theirs = (await CodesOfAsync(db, personal))[0];
        var revoked = await CampaignAsync(db, "Thu hồi", Shared("GONE2027", uses: 100), await RulesAsync(db, 1_000));
        await RevokeAsync(db, (await CodeIdsAsync(db, revoked))[0]);

        foreach (var text in new[] { "NOPE2027", "!!", "", theirs, "GONE2027" })
        {
            Assert.Equal(GiftcodeRefusal.NotFound, Assert.IsType<GiftcodeOutcome.Refused>(await TakeAsync(db, player.Id, text)).Why);
        }

        Assert.Equal(5L, await db.ScalarAsync<long>($"SELECT count(*) FROM game.giftcode_miss WHERE player_id = {player.Id}"));
        Assert.Equal("Mã giftcode không đúng. Vui lòng kiểm tra lại.", GiftcodeWords.Refused(GiftcodeRefusal.NotFound, null, Calendar.TimeZone));

        for (var miss = 5; miss < GiftcodeStore.MostMissesPerPlayer; miss++)
        {
            await TakeAsync(db, player.Id, "NOPE2027");
        }

        Assert.Equal(GiftcodeRefusal.TooManyMisses, Assert.IsType<GiftcodeOutcome.Refused>(await TakeAsync(db, player.Id, "GOOD2027")).Why);
        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM game.giftcode_redemption"));

        // The window passes: the misses are 16 minutes old, and the good code is taken.
        await db.ScalarAsync<int>($"WITH x AS (UPDATE game.giftcode_miss SET missed_at = now() - interval '16 minutes' WHERE player_id = {player.Id}) SELECT 1");
        Assert.IsType<GiftcodeOutcome.Taken>(await TakeAsync(db, player.Id, "GOOD2027"));

        // An address: thirty misses of several players refuse a fresh player of that address.
        var fresh = await world.PlayerAsync(0, Ct);
        await db.ScalarAsync<int>($"WITH x AS (INSERT INTO game.giftcode_miss (player_id, address) SELECT {owner.Id}, '10.0.0.9' FROM generate_series(1, {GiftcodeStore.MostMissesPerAddress})) SELECT 1");
        Assert.Equal(GiftcodeRefusal.TooManyMisses, Assert.IsType<GiftcodeOutcome.Refused>(await TakeAsync(db, fresh.Id, "GOOD2027", "10.0.0.9")).Why);
        Assert.IsType<GiftcodeOutcome.Taken>(await TakeAsync(db, fresh.Id, "GOOD2027", "10.0.0.10"));

        // Misses older than a day: up to 100 deleted by each miss written.
        await db.ScalarAsync<int>($"WITH x AS (INSERT INTO game.giftcode_miss (player_id, address, missed_at) SELECT {owner.Id}, '10.0.0.8', now() - interval '25 hours' FROM generate_series(1, 150)) SELECT 1");
        await TakeAsync(db, fresh.Id, "NOPE2027", "10.0.0.10");
        Assert.Equal(50L, await db.ScalarAsync<long>("SELECT count(*) FROM game.giftcode_miss WHERE missed_at < now() - interval '1 day'"));
    }

    /// <summary>A personal code is its account's: taken by it, and "not found" (a miss) to anyone else.</summary>
    [Fact]
    public async Task A_personal_code_is_taken_by_its_account_only()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = new TaiXiuWorld(db);
        var owner = await world.PlayerAsync(0, Ct);
        var other = await world.PlayerAsync(0, Ct);
        var campaign = await CampaignAsync(db, "Riêng", new GiftcodeCodesInput(null, 0, 10, null, 1, [$"USER{owner.Id} "]), await RulesAsync(db, 7_000), GiftcodeKind.Personal);
        var code = (await CodesOfAsync(db, campaign))[0];

        Assert.Equal(GiftcodeRefusal.NotFound, Assert.IsType<GiftcodeOutcome.Refused>(await TakeAsync(db, other.Id, code)).Why);
        Assert.IsType<GiftcodeOutcome.Taken>(await TakeAsync(db, owner.Id, code));
        Assert.Equal(7_000L, await MoneyAdjustmentTests.MainAsync(db, owner.Id));
        Assert.Equal(0L, await MoneyAdjustmentTests.MainAsync(db, other.Id));
    }

    /// <summary>
    /// Two players at once on the last use of a shared code: exactly one takes it, the other is told it is used up — under the campaign's
    /// and the code's locks (mutation: read them without FOR UPDATE, and both take it — then the CHECK refuses one, which is no answer).
    /// </summary>
    [Fact]
    public async Task Two_players_on_the_last_use_take_it_once()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = new TaiXiuWorld(db);
        for (var round = 0; round < 10; round++)
        {
            var first = await world.PlayerAsync(0, Ct);
            var second = await world.PlayerAsync(0, Ct);
            var text = $"LAST{round:00}X";
            await CampaignAsync(db, "Cuối", Shared(text, uses: 1), await RulesAsync(db, 3_000));

            var outcomes = await Task.WhenAll(Task.Run(() => TakeAsync(db, first.Id, text)), Task.Run(() => TakeAsync(db, second.Id, text)));

            Assert.Single(outcomes, outcome => outcome is GiftcodeOutcome.Taken);
            Assert.Single(outcomes, outcome => outcome is GiftcodeOutcome.Refused { Why: GiftcodeRefusal.UsedUp });
        }

        Assert.Equal(10L, await db.ScalarAsync<long>("SELECT count(*) FROM ledger.transaction WHERE reference_kind = 36"));
        Assert.Empty((await LedgerInvariants.CheckAsync(db, Ct)).Violations);
    }

    /// <summary>One player sends the same code twice at once: one coin issue (the key is the code's and the player's), the other told.</summary>
    [Fact]
    public async Task One_player_twice_at_once_is_credited_once()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = new TaiXiuWorld(db);
        await CampaignAsync(db, "Đôi", Shared("TWICE27", uses: 1_000), await RulesAsync(db, 4_000));
        for (var round = 0; round < 10; round++)
        {
            var player = await world.PlayerAsync(0, Ct);

            var outcomes = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => Task.Run(() => TakeAsync(db, player.Id, "TWICE27"))));

            Assert.Single(outcomes, outcome => outcome is GiftcodeOutcome.Taken);
            Assert.All(outcomes, outcome => Assert.True(outcome is GiftcodeOutcome.Taken or GiftcodeOutcome.AlreadyTaken { Amount: 4_000 }, $"{outcome}"));
            Assert.Equal(4_000L, await MoneyAdjustmentTests.MainAsync(db, player.Id));
        }

        Assert.Equal(10L, await db.ScalarAsync<long>("SELECT count(*) FROM ledger.transaction WHERE reference_kind = 36"));
        Assert.Equal("10 40000", await db.ScalarAsync<string>("SELECT used || ' ' || paid FROM game.giftcode_campaign"));
    }

    /// <summary>
    /// A use and an admin's coins added at once — both coin issues out of coin_issuance (the account every coin issue locks): both done,
    /// none waits for ever, the books balance.
    /// </summary>
    [Fact]
    public async Task A_use_and_an_admin_adjustment_at_once_both_finish()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var backoffice = MoneyAdjustmentTests.Backoffice(db);
        var world = new TaiXiuWorld(db);
        await CampaignAsync(db, "Song song", Shared("BOTH2027", uses: 1_000), await RulesAsync(db, 2_000));
        var players = new List<TestPlayer>();
        for (var i = 0; i < 8; i++)
        {
            var player = await world.PlayerAsync(0, Ct);
            players.Add(player);
            await MoneyAdjustmentTests.OrderAsync(backoffice, db, player.Id, 5_000);
        }

        var orders = await MoneyAdjustmentTests.Store(db).ReadToCarryOutAsync(100, Ct);
        var work = players.Select(player => Task.Run(async () => (GiftcodeOutcome?)await TakeAsync(db, player.Id, "BOTH2027")))
            .Concat(orders.Select(order => Task.Run(() => CarryAsync(db, order))));
        var outcomes = await Task.WhenAll(work).WaitAsync(TimeSpan.FromSeconds(60), Ct);

        Assert.Equal(8, outcomes.Count(outcome => outcome is GiftcodeOutcome.Taken));
        foreach (var player in players)
        {
            Assert.Equal(7_000L, await MoneyAdjustmentTests.MainAsync(db, player.Id));
        }

        Assert.Empty((await LedgerInvariants.CheckAsync(db, Ct)).Violations);
    }

    /// <summary>
    /// A use cancelled while it waits under the ledger's locks (the campaign held by another transaction) writes nothing; the code typed
    /// again is taken once — never twice, never compensated.
    /// </summary>
    [Fact]
    public async Task A_use_cancelled_midway_writes_nothing_and_is_taken_once_when_typed_again()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var player = await new TaiXiuWorld(db).PlayerAsync(0, Ct);
        var campaign = await CampaignAsync(db, "Huỷ", Shared("HALT2027", uses: 100), await RulesAsync(db, 6_000));

        await using (var holder = await db.Admin.OpenConnectionAsync(Ct))
        await using (var hold = await holder.BeginTransactionAsync(Ct))
        {
            await using (var lockIt = new NpgsqlCommand($"SELECT 1 FROM game.giftcode_campaign WHERE id = {campaign} FOR UPDATE", holder, hold))
            {
                await lockIt.ExecuteNonQueryAsync(Ct);
            }

            using var cancel = CancellationTokenSource.CreateLinkedTokenSource(Ct);
            var waiting = Store(db).TakeAsync(player.Id, "HALT2027", "10.0.0.1", cancel.Token);
            await LockWaits.UntilOneAsync(db, Ct);
            await cancel.CancelAsync();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => waiting);
            await hold.RollbackAsync(Ct);
        }

        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM ledger.transaction WHERE reference_kind = 36"));
        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM game.giftcode_redemption"));

        Assert.IsType<GiftcodeOutcome.Taken>(await TakeAsync(db, player.Id, "HALT2027"));
        Assert.IsType<GiftcodeOutcome.AlreadyTaken>(await TakeAsync(db, player.Id, "HALT2027"));
        Assert.Equal(6_000L, await MoneyAdjustmentTests.MainAsync(db, player.Id));
        Assert.Equal(1L, await db.ScalarAsync<long>("SELECT count(*) FROM ledger.transaction WHERE reference_kind = 36"));
    }

    /// <summary>
    /// An admin's pause (the campaign) or revocation (the code) committed while a use waits for its row is what the use decides on: the use
    /// locks the campaign and the code FOR UPDATE, and reads them after the wait (mutation: read either without FOR UPDATE, and the use
    /// decides on the row as it was before the admin's change, and pays a paused campaign or a revoked code). The races between uses alone
    /// cannot show it: every use queues on coin_issuance's row first.
    /// </summary>
    [Theory]
    [InlineData("UPDATE game.giftcode_campaign SET status = 2", GiftcodeRefusal.Paused)]
    [InlineData("UPDATE game.giftcode_code SET revoked_at = now(), revoked_by = 'admin:owner'", GiftcodeRefusal.NotFound)]
    public async Task An_admins_change_committed_while_a_use_waits_is_what_the_use_decides_on(string change, GiftcodeRefusal expected)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var player = await new TaiXiuWorld(db).PlayerAsync(0, Ct);
        await CampaignAsync(db, "Chờ", Shared("WAIT2027", uses: 100), await RulesAsync(db, 2_000));

        await using var holder = await db.Admin.OpenConnectionAsync(Ct);
        await using var hold = await holder.BeginTransactionAsync(Ct);
        await using (var admin = new NpgsqlCommand(change, holder, hold))
        {
            await admin.ExecuteNonQueryAsync(Ct);
        }

        var waiting = Store(db).TakeAsync(player.Id, "WAIT2027", "10.0.0.1", Ct);
        await LockWaits.UntilOneAsync(db, Ct);
        await hold.CommitAsync(Ct);

        Assert.Equal(expected, Assert.IsType<GiftcodeOutcome.Refused>(await waiting).Why);
        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM ledger.transaction WHERE reference_kind = 36"));
        Assert.Equal(0L, await MoneyAdjustmentTests.MainAsync(db, player.Id));
    }

    /// <summary>
    /// A refusal is decided before the ledger is asked (review 1, finding 3): with coin_issuance's row held by another transaction — as
    /// every coin issue of the platform holds it in turn —, a code used up or a paused campaign is still answered at once, and the use the
    /// rules allow waits its turn (mutation: drop the advisory decision, and the refusals wait too).
    /// </summary>
    [Fact]
    public async Task A_refusal_never_waits_for_coin_issuance()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = new TaiXiuWorld(db);
        var first = await world.PlayerAsync(0, Ct);
        var second = await world.PlayerAsync(0, Ct);
        await CampaignAsync(db, "Hết", Shared("FULL2027", uses: 1), await RulesAsync(db, 1_000));
        var paused = await CampaignAsync(db, "Dừng", Shared("STOP2027", uses: 10), await RulesAsync(db, 1_000));
        await StatusAsync(db, paused, GiftcodeCampaignStatus.Paused);
        await CampaignAsync(db, "Mở", Shared("OPEN2027", uses: 10), await RulesAsync(db, 1_000));
        Assert.IsType<GiftcodeOutcome.Taken>(await TakeAsync(db, first.Id, "FULL2027"));
        // coin_issuance exists by now (the first use opened it): hold its row.
        await using var holder = await db.Admin.OpenConnectionAsync(Ct);
        await using var hold = await holder.BeginTransactionAsync(Ct);
        await using (var lockIt = new NpgsqlCommand("SELECT 1 FROM ledger.account WHERE kind = 90 FOR UPDATE", holder, hold))
        {
            await lockIt.ExecuteNonQueryAsync(Ct);
        }

        Assert.Equal(GiftcodeRefusal.UsedUp, Assert.IsType<GiftcodeOutcome.Refused>(await TakeAsync(db, second.Id, "FULL2027").WaitAsync(TimeSpan.FromSeconds(10), Ct)).Why);
        Assert.Equal(GiftcodeRefusal.Paused, Assert.IsType<GiftcodeOutcome.Refused>(await TakeAsync(db, second.Id, "STOP2027").WaitAsync(TimeSpan.FromSeconds(10), Ct)).Why);

        var allowed = TakeAsync(db, second.Id, "OPEN2027");
        await LockWaits.UntilOneAsync(db, Ct);
        await hold.RollbackAsync(Ct);
        Assert.IsType<GiftcodeOutcome.Taken>(await allowed);
    }

    /// <summary>
    /// A COMMIT whose answer is lost (the connection cut on its reply): the use was written — the attempt sent again under the same key finds
    /// it applied, and the player is told it is taken, once, with one transaction and one mail (review 2, finding 2: only this call's own
    /// unanswered commit makes a replay "taken").
    /// </summary>
    [Fact]
    public async Task A_commit_whose_answer_is_lost_is_told_as_taken_once()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var player = await new TaiXiuWorld(db).PlayerAsync(0, Ct);
        await CampaignAsync(db, "Mất", Shared("LOST2027", uses: 10), await RulesAsync(db, 3_000));
        await using var proxy = await SeverableTcpProxy.StartAsync(db.AppConnectionString, Ct);
        await using var proxied = RuntimeLedger.CreateDataSource(db, builder =>
        {
            proxy.Route(builder);
            builder.Pooling = false;
        });
        var ledger = RuntimeLedger.Create(proxied);
        var fault = new OneShotFault(LedgerFaultPoint.BeforeCommit, (_, _) =>
        {
            proxy.SeverOnNextReply();
            return Task.CompletedTask;
        });
        ledger.FaultInjector = fault.InjectAsync;

        var outcome = await new GiftcodeStore(db.App, ledger, Calendar, TimeProvider.System, NullLogger<GiftcodeStore>.Instance)
            .TakeAsync(player.Id, "LOST2027", "10.0.0.1", Ct);

        Assert.True(fault.Fired);
        Assert.Equal(new GiftcodeOutcome.Taken(3_000, 3_000), outcome);
        Assert.Equal("1 1 1", await db.ScalarAsync<string>(
            $"SELECT (SELECT count(*) FROM ledger.transaction WHERE reference_kind = 36) || ' ' || (SELECT count(*) FROM game.giftcode_redemption) || ' ' || (SELECT count(*) FROM lobby.mail WHERE player_id = {player.Id})"));
    }

    /// <summary>
    /// A double click: the first use is held before its COMMIT; the second waits on the key the first holds, past its lock_timeout. Held
    /// through every attempt: the second is told "being processed" — not "busy", the key is in flight (mutation: answer Unavailable when
    /// attempts run out). Let go after its first attempt: the second finds the key applied by ANOTHER attempt and is told "already taken",
    /// never a second "taken" popup (mutation: a replay after any unknown outcome answers Taken).
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_double_click_is_told_as_one_use(bool heldThroughout)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var player = await new TaiXiuWorld(db).PlayerAsync(0, Ct);
        await CampaignAsync(db, "Đúp", Shared("TAP2027", uses: 10), await RulesAsync(db, 5_000));
        var reachedCommit = new TaskCompletionSource<int>();
        var release = new TaskCompletionSource();
        db.Ledger.FaultInjector = async (point, connection, _) =>
        {
            if (point == LedgerFaultPoint.BeforeCommit && reachedCommit.TrySetResult(connection.ProcessID))
            {
                await release.Task;
            }
        };
        var first = Store(db).TakeAsync(player.Id, "TAP2027", "10.0.0.1", Ct);
        var firstProcess = await reachedCommit.Task.WaitAsync(TimeSpan.FromSeconds(10), Ct);

        var impatient = new Npgsql.NpgsqlConnectionStringBuilder(db.AppConnectionString) { Options = "-c lock_timeout=1000" };
        await using var impatientSource = NpgsqlDataSource.Create(impatient.ConnectionString);
        var second = new GiftcodeStore(db.App, TestDatabase.LedgerOver(impatientSource), Calendar, TimeProvider.System, NullLogger<GiftcodeStore>.Instance)
            .TakeAsync(player.Id, "TAP2027", "10.0.0.2", Ct);
        if (!heldThroughout)
        {
            // The second's first attempt waited on the key and gave up: then the first commits, before or during the second's next attempt.
            Assert.Equal(1L, await Backends.WaitForBlockedAsync(db.Admin, firstProcess, 1, Ct));
            await WaitUntilNotBlockedAsync(db, firstProcess);
            release.SetResult();
        }

        var told = await second;
        release.TrySetResult();
        db.Ledger.FaultInjector = null;

        Assert.Equal(new GiftcodeOutcome.Taken(5_000, 5_000), await first);
        if (heldThroughout)
        {
            Assert.IsType<GiftcodeOutcome.Unknown>(told);
        }
        else
        {
            Assert.Equal(5_000, Assert.IsType<GiftcodeOutcome.AlreadyTaken>(told).Amount);
        }

        Assert.Equal(1L, await db.ScalarAsync<long>("SELECT count(*) FROM ledger.transaction WHERE reference_kind = 36"));
        Assert.Equal(5_000L, await MoneyAdjustmentTests.MainAsync(db, player.Id));
    }

    private static async Task WaitUntilNotBlockedAsync(TestDatabase db, int process)
    {
        for (var i = 0; i < 200; i++)
        {
            if (await db.ScalarAsync<long>($"SELECT count(*) FROM pg_stat_activity WHERE {process} = ANY (pg_blocking_pids(pid))") == 0)
            {
                return;
            }

            await Task.Delay(25, Ct);
        }

        Assert.Fail("the second attempt never gave up waiting");
    }

    // ---------------------------------------------------------------------------------------------------

    internal static GiftcodeStore Store(TestDatabase db) =>
        new(db.App, db.Ledger, Calendar, TimeProvider.System, NullLogger<GiftcodeStore>.Instance);

    internal static Task<GiftcodeOutcome> TakeAsync(TestDatabase db, long playerId, string text, string address = "10.0.0.1") =>
        Store(db).TakeAsync(playerId, text, address, Ct);

    internal static GiftcodeCodesInput Shared(string code, int uses) => new(code, 1, 10, null, uses, null);

    /// <summary>A campaign of <paramref name="amount"/> running from an hour ago (the database's clock) for a day.</summary>
    internal static async Task<GiftcodeCampaignRules> RulesAsync(TestDatabase db, long amount)
    {
        var now = await NowAsync(db);
        return new GiftcodeCampaignRules(amount, amount, now.AddHours(-1), now.AddDays(1), null, null, null, null, 1, null, null, false, null, null);
    }

    internal static async Task<DateTimeOffset> NowAsync(TestDatabase db) =>
        new(await db.ScalarAsync<DateTime>("SELECT clock_timestamp()"), TimeSpan.Zero);

    /// <summary>A campaign made as the admin host makes it (backoffice_app, V521).</summary>
    internal static async Task<long> CampaignAsync(
        TestDatabase db, string name, GiftcodeCodesInput codes, GiftcodeCampaignRules rules, GiftcodeKind kind = GiftcodeKind.Shared, bool mail = true)
    {
        await using var backoffice = MoneyAdjustmentTests.Backoffice(db);
        var made = await Admin(backoffice).CreateAsync(
            Guid.NewGuid(), new GiftcodeCampaignInput(name, null, kind, rules, mail, codes), await MoneyAdjustmentTests.AdminUserAsync(db), "owner", null, Ct);
        Assert.Equal(GiftcodeAdminResult.Done, made.Result);
        return made.CampaignId!.Value;
    }

    internal static GiftcodeAdmin Admin(NpgsqlDataSource backoffice) => new(backoffice, Calendar, TimeProvider.System);

    internal static async Task StatusAsync(TestDatabase db, long campaign, GiftcodeCampaignStatus status)
    {
        await using var backoffice = MoneyAdjustmentTests.Backoffice(db);
        Assert.Equal(GiftcodeAdminResult.Done, (await Admin(backoffice).SetStatusAsync(campaign, status, await MoneyAdjustmentTests.AdminUserAsync(db), "owner", null, Ct)).Result);
    }

    internal static async Task RevokeAsync(TestDatabase db, long code)
    {
        await using var backoffice = MoneyAdjustmentTests.Backoffice(db);
        Assert.Equal(GiftcodeAdminResult.Done, (await Admin(backoffice).RevokeAsync(code, await MoneyAdjustmentTests.AdminUserAsync(db), "owner", null, Ct)).Result);
    }

    internal static async Task<IReadOnlyList<string>> CodesOfAsync(TestDatabase db, long campaign)
    {
        await using var command = db.Admin.CreateCommand($"SELECT code FROM game.giftcode_code WHERE campaign_id = {campaign} ORDER BY id");
        var codes = new List<string>();
        await using var reader = await command.ExecuteReaderAsync(Ct);
        while (await reader.ReadAsync(Ct))
        {
            codes.Add(reader.GetString(0));
        }

        return codes;
    }

    internal static async Task<IReadOnlyList<long>> CodeIdsAsync(TestDatabase db, long campaign)
    {
        await using var command = db.Admin.CreateCommand($"SELECT id FROM game.giftcode_code WHERE campaign_id = {campaign} ORDER BY id");
        var ids = new List<long>();
        await using var reader = await command.ExecuteReaderAsync(Ct);
        while (await reader.ReadAsync(Ct))
        {
            ids.Add(reader.GetInt64(0));
        }

        return ids;
    }

    internal static Task<long> CodeIdAsync(TestDatabase db, string code) =>
        db.ScalarAsync<long>($"SELECT id FROM game.giftcode_code WHERE code = '{code}'");

    internal static Task<long> IssuanceAsync(TestDatabase db) =>
        db.ScalarAsync<long>("SELECT balance FROM ledger.account WHERE kind = 90");

    private static Task<string> TransactionOfAsync(TestDatabase db, long code) =>
        db.ScalarAsync<string>(
            $"""
            SELECT 'kind ' || t.kind || ', key ' || t.idempotency_key || ', reference ' || t.reference_kind || ':' || t.reference_id || ', entries ['
                   || string_agg(a.kind || ':' || coalesce(a.owner_id::text, '') || ':' || e.amount, ', ' ORDER BY a.kind, e.amount) || ']'
              FROM ledger.transaction AS t
              JOIN ledger.entry AS e ON e.transaction_id = t.id
              JOIN ledger.account AS a ON a.id = e.account_id
             WHERE t.reference_kind = 36 AND t.reference_id = {code}
             GROUP BY t.id
            """);

    private static async Task NothingMovedAsync(TestDatabase db, long playerId, long main)
    {
        Assert.Equal(main, await MoneyAdjustmentTests.MainAsync(db, playerId));
        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM ledger.transaction WHERE reference_kind = 36"));
        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM game.giftcode_redemption"));
        Assert.Equal(0L, await db.ScalarAsync<long>($"SELECT count(*) FROM lobby.mail WHERE player_id = {playerId}"));
        Assert.Equal("0 0", await db.ScalarAsync<string>("SELECT string_agg(used || ' ' || paid, ',') FROM game.giftcode_campaign"));
    }

    private static async Task<GiftcodeOutcome?> CarryAsync(TestDatabase db, Platform.Infrastructure.MoneyAdjustments.MoneyAdjustmentOrder order)
    {
        Assert.IsType<Platform.Infrastructure.MoneyAdjustments.MoneyAdjustmentOutcome.Done>(await MoneyAdjustmentTests.Store(db).CarryOutAsync(order, Ct));
        return null;
    }
}
