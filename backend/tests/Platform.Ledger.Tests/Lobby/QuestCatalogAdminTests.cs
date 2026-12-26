using System.Text.Json;
using Npgsql;
using Platform.Infrastructure.Backoffice;
using Platform.Infrastructure.Lobby;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.MoneyAdjustments;
using Platform.Ledger.Tests.TaiXiu;
using static Platform.Ledger.Tests.Lobby.QuestTesting;

namespace Platform.Ledger.Tests.Lobby;

/// <summary>
/// The quests' admin page (<see cref="QuestCatalogAdmin"/>; V841 over V775; ticket 06 item 2) against real PostgreSQL, as the admin host
/// writes it: backoffice_app through quest_writer's functions, one audit row a write. A quest made here is on the player's board at its
/// next read, a field the table refuses is named before the database and writes nothing, a quest somebody has been paid for is never
/// removed, and the order within a group is the page's to change.
/// </summary>
public sealed class QuestCatalogAdminTests(PostgresFixture fixture)
{
    private const long Funds = 1_000_000;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static QuestFields Daily(string code, bool enabled = true) =>
        new(code, true, "Chơi Tài Xỉu", "Chơi 1 phiên Tài Xỉu", 1, [100], false, 1, 25_000, "vgmn_100", enabled);

    [Fact]
    public async Task A_quest_made_here_is_on_the_players_board_and_so_is_every_change_to_it()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var backoffice = MoneyAdjustmentTests.Backoffice(db);
        var admin = AdminOver(backoffice);
        var actor = await MoneyAdjustmentTests.AdminUserAsync(db);
        var me = await new TaiXiuWorld(db).PlayerAsync(Funds, Ct);
        var board = StoreOver(db);

        var made = await admin.AddAsync(Daily("D6"), actor, null, Ct);
        Assert.Equal(QuestCatalogOutcome.Done, made.Outcome);
        var id = made.Id!.Value;

        // The Api reads the catalog at every board: the new quest is there at once, last of its group, with what the page gave it.
        var quest = Quest(await board.BoardAsync(me.Id, Ct), "D6");
        Assert.Equal(("Chơi Tài Xỉu", "Chơi 1 phiên Tài Xỉu", 1L, 25_000L, 0L), (quest.Title, quest.Content, quest.Target, quest.Reward, quest.Progress));
        Assert.Equal(["D1", "D2", "D3", "D4", "D5", "D6", "N1", "N2", "N3"], (await board.BoardAsync(me.Id, Ct)).Select(q => q.Code));

        // Changed: the title, what it asks and what it pays.
        Assert.Equal(
            QuestCatalogOutcome.Done,
            (await admin.UpdateAsync(id, Daily("D6") with { Title = "Chơi nhiều Tài Xỉu", Target = 3, Reward = 30_000 }, actor, null, Ct)).Outcome);
        quest = Quest(await board.BoardAsync(me.Id, Ct), "D6");
        Assert.Equal(("Chơi nhiều Tài Xỉu", 3L, 30_000L), (quest.Title, quest.Target, quest.Reward));

        // Turned off: off every board, its row still there.
        Assert.Equal(QuestCatalogOutcome.Done, (await admin.SetEnabledAsync(id, false, actor, null, Ct)).Outcome);
        Assert.DoesNotContain("D6", (await board.BoardAsync(me.Id, Ct)).Select(q => q.Code));
        Assert.Equal(9L, await db.ScalarAsync<long>("SELECT count(*) FROM lobby.quest"));

        // Each write audited, once, by its own name.
        Assert.Equal(
            "lobby.quest.add lobby.quest.update lobby.quest.enabled",
            await db.ScalarAsync<string>(
                $"SELECT string_agg(action, ' ' ORDER BY id) FROM audit.event WHERE target = 'quest:{id}'"));
    }

    [Fact]
    public async Task A_field_the_table_refuses_is_named_before_the_database_and_nothing_is_written()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var backoffice = MoneyAdjustmentTests.Backoffice(db);
        var admin = AdminOver(backoffice);
        var actor = await MoneyAdjustmentTests.AdminUserAsync(db);

        var wrong = new (QuestFields Fields, string Reason)[]
        {
            (Daily("d6"), "bad_code"),
            (Daily("KDG01"), "bad_code"),
            (Daily("D6") with { Title = "  " }, "bad_title"),
            (Daily("D6") with { Content = new string('x', 201) }, "bad_content"),
            // A quest with no tile may not say a word the client reads as a top-up: its button would open the deposit popup.
            (Daily("D6") with { Content = "Nạp qua thẻ cào", LobbyGameId = null }, "top_up_word"),
            (Daily("D6") with { Measure = 4 }, "bad_measure"),
            (Daily("D6") with { Games = [] }, "bad_games"),
            (Daily("D6") with { Target = 0 }, "bad_target"),
            (Daily("D6") with { Reward = 1_000_000_001 }, "bad_reward"),
            (Daily("D6") with { LobbyGameId = "VGMN_100" }, "bad_lobby_game"),
        };

        foreach (var (fields, reason) in wrong)
        {
            Assert.Equal(new QuestCatalogResult(QuestCatalogOutcome.Refused, null, reason), await admin.AddAsync(fields, actor, null, Ct));
        }

        // The same words with a tile are a quest: the CHECK bars them for a quest with no button alone.
        Assert.Equal(
            QuestCatalogOutcome.Done,
            (await admin.AddAsync(Daily("D6") with { Content = "Nạp qua thẻ cào" }, actor, null, Ct)).Outcome);
        // A code another quest holds is told apart from a field of this one.
        Assert.Equal(new QuestCatalogResult(QuestCatalogOutcome.Refused, null, "code_taken"), await admin.AddAsync(Daily("D1"), actor, null, Ct));

        Assert.Equal(9L, await db.ScalarAsync<long>("SELECT count(*) FROM lobby.quest"));
        Assert.Equal(1L, await db.ScalarAsync<long>("SELECT count(*) FROM audit.event WHERE action LIKE 'lobby.quest.%'"));
    }

    [Fact]
    public async Task A_quest_somebody_has_been_paid_for_is_never_removed_and_one_nobody_has_claimed_is()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var backoffice = MoneyAdjustmentTests.Backoffice(db);
        var admin = AdminOver(backoffice);
        var actor = await MoneyAdjustmentTests.AdminUserAsync(db);
        var me = await new TaiXiuWorld(db).PlayerAsync(Funds, Ct);
        var store = StoreOver(db);
        await FundAsync(db, 100_000);

        var paid = (await admin.AddAsync(Daily("D6"), actor, null, Ct)).Id!.Value;
        var untouched = (await admin.AddAsync(Daily("D7"), actor, null, Ct)).Id!.Value;
        await CountedAsync(db, me.Id, Platform.Core.Ledger.LedgerReferenceKind.GameRound, 100, 1);
        Assert.Equal(new QuestClaimOutcome.Paid(25_000, Funds + 25_000), await store.ClaimAsync(me.Id, "D6", "daily", Ct));

        // Claimed: never removed — its claim row is never rewritten either. Turning it off is the way.
        Assert.Equal(QuestCatalogOutcome.Claimed, (await admin.DeleteAsync(paid, actor, null, Ct)).Outcome);
        Assert.Equal(QuestCatalogOutcome.Done, (await admin.SetEnabledAsync(paid, false, actor, null, Ct)).Outcome);
        Assert.Equal(1L, await db.ScalarAsync<long>($"SELECT count(*) FROM lobby.quest_claim WHERE quest_id = {paid}"));

        // Nobody has claimed the other: removed, and what it was is in its audit row.
        Assert.Equal(QuestCatalogOutcome.Done, (await admin.DeleteAsync(untouched, actor, null, Ct)).Outcome);
        Assert.Equal(QuestCatalogOutcome.NotFound, (await admin.DeleteAsync(untouched, actor, null, Ct)).Outcome);
        Assert.Equal(
            "D7",
            await db.ScalarAsync<string>($"SELECT detail::jsonb ->> 'code' FROM audit.event WHERE action = 'lobby.quest.delete' AND target = 'quest:{untouched}'"));
        Assert.Equal(9L, await db.ScalarAsync<long>("SELECT count(*) FROM lobby.quest"));
    }

    [Fact]
    public async Task The_order_within_a_group_is_the_pages_to_change_and_the_other_group_stands_still()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var backoffice = MoneyAdjustmentTests.Backoffice(db);
        var admin = AdminOver(backoffice);
        var actor = await MoneyAdjustmentTests.AdminUserAsync(db);
        var me = await new TaiXiuWorld(db).PlayerAsync(Funds, Ct);
        var board = StoreOver(db);
        var d5 = await db.ScalarAsync<short>("SELECT id FROM lobby.quest WHERE code = 'D5'");

        Assert.Equal(QuestCatalogOutcome.Done, (await admin.MoveAsync(d5, up: true, actor, null, Ct)).Outcome);
        Assert.Equal(
            ["D1", "D2", "D3", "D5", "D4", "N1", "N2", "N3"],
            (await board.BoardAsync(me.Id, Ct)).Select(quest => quest.Code));

        // Back down, and no further: the edge is no move, and nothing is written.
        Assert.Equal(QuestCatalogOutcome.Done, (await admin.MoveAsync(d5, up: false, actor, null, Ct)).Outcome);
        Assert.Equal(QuestCatalogOutcome.NotFound, (await admin.MoveAsync(d5, up: false, actor, null, Ct)).Outcome);
        Assert.Equal(
            ["D1", "D2", "D3", "D4", "D5", "N1", "N2", "N3"],
            (await board.BoardAsync(me.Id, Ct)).Select(quest => quest.Code));
        Assert.Equal(2L, await db.ScalarAsync<long>("SELECT count(*) FROM audit.event WHERE action = 'lobby.quest.move'"));
    }

    [Fact]
    public async Task The_page_reads_the_catalog_with_what_it_has_paid_and_who_has_been_paid_newest_first()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var backoffice = MoneyAdjustmentTests.Backoffice(db);
        var admin = AdminOver(backoffice);
        var world = new TaiXiuWorld(db);
        var me = await world.PlayerAsync(Funds, Ct);
        var you = await world.PlayerAsync(Funds, Ct);
        var store = StoreOver(db);
        await FundAsync(db, 1_000_000);

        await CountedAsync(db, me.Id, Platform.Core.Ledger.LedgerReferenceKind.GameRound, 100, 20);
        await CountedAsync(db, you.Id, Platform.Core.Ledger.LedgerReferenceKind.GameRound, 100, 20);
        Assert.IsType<QuestClaimOutcome.Paid>(await store.ClaimAsync(me.Id, "D1", "daily", Ct));
        Assert.IsType<QuestClaimOutcome.Paid>(await store.ClaimAsync(you.Id, "D1", "daily", Ct));

        var quests = JsonDocument.Parse(await admin.ListAsync(Ct)).RootElement;
        Assert.Equal(8, quests.GetArrayLength());
        Assert.Equal(
            ["D1", "D2", "D3", "D4", "D5", "N1", "N2", "N3"],
            quests.EnumerateArray().Select(quest => quest.GetProperty("code").GetString()));
        var d1 = quests.EnumerateArray().Single(quest => quest.GetProperty("code").GetString() == "D1");
        Assert.Equal((2, 40_000L, 2, 40_000L), (
            d1.GetProperty("claims").GetInt32(),
            d1.GetProperty("paid").GetInt64(),
            d1.GetProperty("claimsToday").GetInt32(),
            d1.GetProperty("paidToday").GetInt64()));
        Assert.Equal(0, quests.EnumerateArray().Single(quest => quest.GetProperty("code").GetString() == "D5").GetProperty("claims").GetInt32());

        // Who has been paid: newest first, with the player's name; another quest's filter leaves them out.
        var claims = JsonDocument.Parse(await admin.ClaimsAsync(null, null, 50, Ct)).RootElement;
        Assert.Equal([$"user{you.Id}", $"user{me.Id}"], claims.EnumerateArray().Select(claim => claim.GetProperty("username").GetString()));
        Assert.Equal(20_000L, claims[0].GetProperty("amount").GetInt64());
        Assert.Equal("D1", claims[0].GetProperty("code").GetString());
        Assert.Empty(JsonDocument.Parse(await admin.ClaimsAsync(2, null, 50, Ct)).RootElement.EnumerateArray());

        // A page at a time, by the time of the last claim read: the next page holds the older one alone.
        var first = JsonDocument.Parse(await admin.ClaimsAsync(null, null, 1, Ct)).RootElement;
        Assert.Equal($"user{you.Id}", Assert.Single(first.EnumerateArray()).GetProperty("username").GetString());
        var next = JsonDocument.Parse(await admin.ClaimsAsync(null, first[0].GetProperty("claimedAt").GetDateTimeOffset(), 50, Ct)).RootElement;
        Assert.Equal($"user{me.Id}", Assert.Single(next.EnumerateArray()).GetProperty("username").GetString());
    }

    private static QuestCatalogAdmin AdminOver(NpgsqlDataSource backoffice) => new(backoffice, Calendar, TimeProvider.System);
}
