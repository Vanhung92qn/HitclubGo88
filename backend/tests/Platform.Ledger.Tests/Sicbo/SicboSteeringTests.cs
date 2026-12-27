using Games.Sicbo;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Npgsql;
using Platform.Infrastructure.Games.Sicbo;
using Platform.Infrastructure.Outbox;
using Platform.Infrastructure.Reconciliation;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.Sicbo;

/// <summary>
/// The admin's levers at a Sicbo close (docs/THIET-KE-SICBO-ADMIN.md §3.3, V300), on real PostgreSQL through the runtime role:
/// a set result lays its dice and bonus once, for its own round, with the MD5 of the open kept and the times its bonus needs;
/// auto-lose lays what keeps the house the most; nothing changes without a lever — or while sign-up is open, or when a lever
/// cannot be read; and the database itself refuses a result changed anywhere but in a steering close. Money read back from the
/// ledger, expected amounts worked out by hand from the rules image.
/// </summary>
public sealed class SicboSteeringTests(PostgresFixture fixture)
{
    private const int Tai = 3;
    private const int Xiu = 4;
    private const int DoubleFive = 9;
    private const int DoubleSix = 10;
    private const int AnyTriple = 11;
    private const int TotalNine = 44;
    private const int TotalTen = 45;

    private static readonly Dice TwoThreeFive = new(2, 3, 5);
    private static readonly Dice SixSixFive = new(6, 6, 5);

    private static readonly IConfiguration SignUpOpen = new ConfigurationBuilder()
        .AddInMemoryCollection(new Dictionary<string, string?> { ["Identity:RegistrationOpen"] = "true" })
        .Build();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // ---- Set result ----

    [Fact]
    public async Task A_set_result_lays_its_dice_and_bonus_at_the_close_keeps_the_published_md5_and_pays_by_it()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await SicboWorld.CreateAsync(db, Ct, SicboWorld.SignUpClosed);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var draw = SicboWorld.Draw(TwoThreeFive);
        var round = await world.BettingAsync(lease, draw, Ct);
        var player = await world.Players.PlayerAsync(1_000_000, Ct);
        await world.BetAsync(round.Id, Ct, SicboWorld.Request(player, 1, (DoubleSix, 1_000), (Tai, 10_000)));
        var order = await world.SetResultAsync(round.Id, SixSixFive, new RoundBonus(DoubleSix, 88));
        Assert.Equal($"2-3-5|-|{draw.Md5}|false|-|-|10000|8000", await world.ResultRowAsync(round.Id));

        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(32), Ct);
        var close = await world.Store.CloseAsync(lease, round.Id, RoundSchedule.Measured, Ct);

        Assert.True(close.Closed);
        Assert.Null(close.LeverFault);
        Assert.Equal(new CloseDecision(Lever.SetResult, SixSixFive, new RoundBonus(DoubleSix, 88), Steered: true), close.Lever);
        // 6-6-5 with Đôi 6 ×88, what was drawn kept, the MD5 of the open — and the result shows 22 s: the toad's animation.
        Assert.Equal($"6-6-5|10x88|{draw.Md5}|true|2-3-5|-|22000|8000", await world.ResultRowAsync(round.Id));
        Assert.Equal($"2|{round.Id}", await db.ScalarAsync<string>($"SELECT status || '|' || applied_round_id FROM game.sicbo_result_override WHERE id = {order}"));
        var read = await world.Store.ReadRoundAsync(round.Id, Ct);
        Assert.NotNull(read);
        Assert.Equal((SixSixFive, (RoundBonus?)new RoundBonus(DoubleSix, 88), draw.Md5, true), (read.Draw.Dice, read.Draw.Bonus, read.Md5, read.Steered));

        // Past the 10 s a round without a bonus would show its result: not yet due. Past 22 s: settled, by the laid result.
        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(16), Ct);
        Assert.False(await world.Store.SettleAsync(lease, round.Id, Ct));
        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(10), Ct);
        Assert.True(await world.Store.SettleAsync(lease, round.Id, Ct));
        // Đôi 6: 1,000 × 11 × 88 = 968,000; Tài (17): 10,000 × 2 = 20,000.
        Assert.Equal(1_000_000 - 11_000 + 988_000, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(0, await world.EscrowAsync(round.Id, Ct));
        await AssertReconciledAsync(db);

        // The history the client opens: the laid dice and bonus, the MD5 shown before the bets.
        var listed = Assert.Single(await new SicboHistoryStore(db.App, SicboVariants.TaiPhuGameId).ReadLastResultsAsync(1, Ct));
        Assert.Equal((SixSixFive, (RoundBonus?)new RoundBonus(DoubleSix, 88), draw.Md5), (listed.Draw.Dice, listed.Draw.Bonus, listed.Md5));
        var mine = Assert.Single((await new SicboHistoryStore(db.App, SicboVariants.TaiPhuGameId).ReadPlayerHistoryAsync(player.Id, 0, 5, Ct)).Rounds);
        Assert.Equal((SixSixFive, draw.Md5, 988_000L), (mine.Draw.Dice, mine.Md5, mine.Returned));
    }

    [Fact]
    public async Task A_set_result_equal_to_the_draw_steers_nothing_and_is_applied()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await SicboWorld.CreateAsync(db, Ct, SicboWorld.SignUpClosed);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var draw = SicboWorld.Draw(SixSixFive, new RoundBonus(DoubleSix, 5));
        var round = await world.BettingAsync(lease, draw, Ct);
        var order = await world.SetResultAsync(round.Id, SixSixFive, new RoundBonus(DoubleSix, 5));
        var before = await world.ResultRowAsync(round.Id);

        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(32), Ct);
        var close = await world.Store.CloseAsync(lease, round.Id, RoundSchedule.Measured, Ct);

        Assert.Equal(new CloseDecision(Lever.SetResult, SixSixFive, new RoundBonus(DoubleSix, 5), Steered: false), close.Lever);
        Assert.Equal(before, await world.ResultRowAsync(round.Id));
        Assert.Equal(2, await db.ScalarAsync<short>($"SELECT status FROM game.sicbo_result_override WHERE id = {order}"));
    }

    [Fact]
    public async Task A_set_result_waits_while_sign_up_is_open_and_the_close_of_a_later_round_cancels_it_with_its_reason()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await SicboWorld.CreateAsync(db, Ct, SignUpOpen);
        var lab = new SicboRoundStore(db.App, db.Ledger, TimeProvider.System, SicboVariants.TaiPhuGameId, SicboWorld.SignUpClosed);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var first = await world.BettingAsync(lease, SicboWorld.Draw(TwoThreeFive), Ct);
        var before = await world.ResultRowAsync(first.Id);
        var order = await world.SetResultAsync(first.Id, new Dice(6, 6, 6));

        // Sign-up open: the plain close, the draw stands and the order waits.
        await world.ShiftAsync(first.Id, TimeSpan.FromSeconds(32), Ct);
        Assert.Equal(new SicboClose(true, null), await world.Store.CloseAsync(lease, first.Id, RoundSchedule.Measured, Ct));
        Assert.Equal(before, await world.ResultRowAsync(first.Id));
        Assert.Equal(1, await db.ScalarAsync<short>($"SELECT status FROM game.sicbo_result_override WHERE id = {order}"));
        await world.ShiftAsync(first.Id, TimeSpan.FromSeconds(14), Ct);
        Assert.True(await world.Store.SettleAsync(lease, first.Id, Ct));
        await world.ShiftAsync(first.Id, TimeSpan.FromSeconds(10), Ct);

        // The next round closes in the lab: the order was for round #1, which closed without it.
        var second = await world.BettingAsync(lease, SicboWorld.Draw(SixSixFive), Ct);
        var secondBefore = await world.ResultRowAsync(second.Id);
        await world.ShiftAsync(second.Id, TimeSpan.FromSeconds(32), Ct);
        Assert.Equal(new SicboClose(true, null), await lab.CloseAsync(lease, second.Id, RoundSchedule.Measured, Ct));
        Assert.Equal(secondBefore, await world.ResultRowAsync(second.Id));
        Assert.Equal(
            "3|Ván #1 đã khoá cược khi lệnh chưa áp — lệnh bị huỷ, không tác dụng.",
            await db.ScalarAsync<string>($"SELECT status || '|' || reason FROM game.sicbo_result_override WHERE id = {order}"));
    }

    [Fact]
    public async Task Levers_that_cannot_be_read_close_the_round_on_its_draw_and_the_order_waits()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await SicboWorld.CreateAsync(db, Ct, SicboWorld.SignUpClosed);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, SicboWorld.Draw(TwoThreeFive), Ct);
        var before = await world.ResultRowAsync(round.Id);
        var order = await world.SetResultAsync(round.Id, new Dice(6, 6, 6));
        await using (var revoke = db.Admin.CreateCommand("REVOKE SELECT ON game.sicbo_result_override FROM platform_app"))
        {
            await revoke.ExecuteNonQueryAsync(Ct);
        }

        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(32), Ct);
        var close = await world.Store.CloseAsync(lease, round.Id, RoundSchedule.Measured, Ct);

        Assert.True(close.Closed);
        Assert.Null(close.Lever);
        Assert.StartsWith(nameof(PostgresException), close.LeverFault);
        Assert.Equal(before, await world.ResultRowAsync(round.Id));
        Assert.Equal(1, await db.ScalarAsync<short>($"SELECT status FROM game.sicbo_result_override WHERE id = {order}"));
    }

    [Fact]
    public async Task A_steered_result_the_database_refuses_closes_the_round_on_its_draw_and_the_order_waits()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await SicboWorld.CreateAsync(db, Ct, SicboWorld.SignUpClosed);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, SicboWorld.Draw(TwoThreeFive), Ct);
        var before = await world.ResultRowAsync(round.Id);
        var order = await world.SetResultAsync(round.Id, new Dice(6, 6, 6));
        // The levers read fine; laying their result is what the database refuses.
        await using (var revoke = db.Admin.CreateCommand("REVOKE UPDATE (die1) ON game.sicbo_round FROM platform_app"))
        {
            await revoke.ExecuteNonQueryAsync(Ct);
        }

        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(32), Ct);
        var close = await world.Store.CloseAsync(lease, round.Id, RoundSchedule.Measured, Ct);

        Assert.True(close.Closed);
        Assert.Null(close.Lever);
        Assert.StartsWith(nameof(PostgresException), close.LeverFault);
        Assert.Equal(before, await world.ResultRowAsync(round.Id));
        Assert.Equal(2, await db.ScalarAsync<short>($"SELECT status FROM game.sicbo_round WHERE id = {round.Id}"));
        Assert.Equal(1, await db.ScalarAsync<short>($"SELECT status FROM game.sicbo_result_override WHERE id = {order}"));
    }

    [Fact]
    public async Task A_set_result_the_rules_refuse_closes_the_round_on_its_draw_and_is_cancelled_by_the_next_close()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await SicboWorld.CreateAsync(db, Ct, SicboWorld.SignUpClosed);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, SicboWorld.Draw(TwoThreeFive), Ct);
        var before = await world.ResultRowAsync(round.Id);
        // Đôi 5 is a gate a bonus may fall on (the CHECK lets it in) — but 6-6-5 does not win it.
        var order = await world.SetResultAsync(round.Id, SixSixFive, new RoundBonus(DoubleFive, 2));

        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(32), Ct);
        var close = await world.Store.CloseAsync(lease, round.Id, RoundSchedule.Measured, Ct);

        Assert.True(close.Closed);
        Assert.Null(close.Lever);
        Assert.StartsWith(nameof(ArgumentException), close.LeverFault);
        Assert.Equal(before, await world.ResultRowAsync(round.Id));
        Assert.Equal(1, await db.ScalarAsync<short>($"SELECT status FROM game.sicbo_result_override WHERE id = {order}"));

        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(14), Ct);
        Assert.True(await world.Store.SettleAsync(lease, round.Id, Ct));
        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(10), Ct);
        var next = await world.BettingAsync(lease, SicboWorld.Draw(TwoThreeFive), Ct);
        await world.ShiftAsync(next.Id, TimeSpan.FromSeconds(32), Ct);
        Assert.True(await world.Store.CloseAsync(lease, next.Id, Ct));
        Assert.Equal(3, await db.ScalarAsync<short>($"SELECT status FROM game.sicbo_result_override WHERE id = {order}"));
    }

    // ---- Without a lever ----

    [Fact]
    public async Task Without_a_lever_a_lab_close_keeps_the_dice_bonus_md5_and_times_drawn_at_the_open()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await SicboWorld.CreateAsync(db, Ct, SicboWorld.SignUpClosed);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var player = await world.Players.PlayerAsync(1_000_000, Ct);

        // No order and no dial at all, with bets on the table.
        var draw = SicboWorld.Draw(new Dice(2, 5, 2), new RoundBonus(TotalNine, 10));
        var round = await world.BettingAsync(lease, draw, Ct);
        await world.BetAsync(round.Id, Ct, SicboWorld.Request(player, 1, (TotalNine, 1_000), (Tai, 5_000)));
        var before = await world.ResultRowAsync(round.Id);
        Assert.Equal($"2-5-2|44x10|{draw.Md5}|false|-|-|22000|8000", before);
        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(32), Ct);
        Assert.Equal(new SicboClose(true, null), await world.Store.CloseAsync(lease, round.Id, RoundSchedule.Measured, Ct));
        Assert.Equal(before, await world.ResultRowAsync(round.Id));
        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(26), Ct);
        Assert.True(await world.Store.SettleAsync(lease, round.Id, Ct));
        // Tổng 9: 1,000 × 7 × 10 = 70,000; Tài lost.
        Assert.Equal(1_000_000 - 6_000 + 70_000, await world.BalanceAsync(player.Main, Ct));
        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(10), Ct);

        // The dial armed at 0 %: the same.
        await world.ArmAutoLoseAsync(0, Ct);
        var next = await world.BettingAsync(lease, SicboWorld.Draw(TwoThreeFive), Ct);
        await world.BetAsync(next.Id, Ct, SicboWorld.Request(player, 2, (Xiu, 5_000)));
        var nextBefore = await world.ResultRowAsync(next.Id);
        await world.ShiftAsync(next.Id, TimeSpan.FromSeconds(32), Ct);
        Assert.Equal(new SicboClose(true, null), await world.Store.CloseAsync(lease, next.Id, RoundSchedule.Measured, Ct));
        Assert.Equal(nextBefore, await world.ResultRowAsync(next.Id));
    }

    // ---- Auto-lose ----

    [Fact]
    public async Task Auto_lose_at_full_strength_lays_a_roll_the_bets_lose_on_and_the_round_pays_by_it()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await SicboWorld.CreateAsync(db, Ct, SicboWorld.SignUpClosed);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        await world.ArmAutoLoseAsync(100, Ct);
        var draw = SicboWorld.Draw(TwoThreeFive);
        var round = await world.BettingAsync(lease, draw, Ct);
        var player = await world.Players.PlayerAsync(1_000_000, Ct);
        // 2-3-5 is Xỉu: it pays the Xỉu bet. The house keeps everything on any Tài roll or triple.
        await world.BetAsync(round.Id, Ct, SicboWorld.Request(player, 1, (Xiu, 10_000)));
        var houseBefore = await world.HouseCapitalAsync();

        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(32), Ct);
        var close = await world.Store.CloseAsync(lease, round.Id, RoundSchedule.Measured, Ct);

        Assert.NotNull(close.Lever);
        Assert.Equal((Lever.AutoLose, true, (RoundBonus?)null), (close.Lever.Lever, close.Lever.Steered, close.Lever.Bonus));
        var laid = close.Lever.Dice;
        Assert.True(laid.IsTriple || laid.Total >= 11, $"{laid} pays Xỉu");
        Assert.Equal($"{laid.First}-{laid.Second}-{laid.Third}|-|{draw.Md5}|true|2-3-5|-|10000|8000", await world.ResultRowAsync(round.Id));

        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(14), Ct);
        Assert.True(await world.Store.SettleAsync(lease, round.Id, Ct));
        Assert.Equal(990_000, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(houseBefore + 10_000, await world.HouseCapitalAsync());
        await AssertReconciledAsync(db);
    }

    [Fact]
    public async Task Auto_lose_keeps_a_draw_that_already_keeps_the_most_and_runs_on_no_round_without_bets()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await SicboWorld.CreateAsync(db, Ct, SicboWorld.SignUpClosed);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        await world.ArmAutoLoseAsync(100, Ct);
        var player = await world.Players.PlayerAsync(1_000_000, Ct);

        // 6-6-5 is Tài: the Xỉu bet loses on it already — kept, bonus and all (nobody on Đôi 6), the MD5 still opens.
        var draw = SicboWorld.Draw(SixSixFive, new RoundBonus(DoubleSix, 88));
        var round = await world.BettingAsync(lease, draw, Ct);
        await world.BetAsync(round.Id, Ct, SicboWorld.Request(player, 1, (Xiu, 10_000)));
        var before = await world.ResultRowAsync(round.Id);
        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(32), Ct);
        var close = await world.Store.CloseAsync(lease, round.Id, RoundSchedule.Measured, Ct);
        Assert.Equal(new CloseDecision(Lever.AutoLose, SixSixFive, new RoundBonus(DoubleSix, 88), Steered: false), close.Lever);
        Assert.Equal(before, await world.ResultRowAsync(round.Id));
        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(26), Ct);
        Assert.True(await world.Store.SettleAsync(lease, round.Id, Ct));
        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(10), Ct);

        // Nobody bet: nothing to keep, the dial does not run.
        var empty = await world.BettingAsync(lease, SicboWorld.Draw(TwoThreeFive), Ct);
        var emptyBefore = await world.ResultRowAsync(empty.Id);
        await world.ShiftAsync(empty.Id, TimeSpan.FromSeconds(32), Ct);
        Assert.Equal(new SicboClose(true, null), await world.Store.CloseAsync(lease, empty.Id, RoundSchedule.Measured, Ct));
        Assert.Equal(emptyBefore, await world.ResultRowAsync(empty.Id));
    }

    [Fact]
    public async Task Auto_lose_drops_only_a_bonus_that_pays_when_the_drawn_dice_keep_the_most_and_the_result_shows_ten_seconds()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await SicboWorld.CreateAsync(db, Ct, SicboWorld.SignUpClosed);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        await world.ArmAutoLoseAsync(100, Ct);
        var player = await world.Players.PlayerAsync(1_000_000, Ct);
        // 1,000 on every total (gates 39..52) and on any triple: every roll pays one of them, a roll of 9 to 12 that is no
        // triple the least (7,000). The house keeps at most 15,000 − 7,000 = 8,000 — on 3-3-4 too, but not with its bonus
        // ×2 on the total 10 (15,000 − 14,000).
        var stakes = Enumerable.Range(39, 14).Select(gate => (gate, 1_000L)).Append((AnyTriple, 1_000L)).ToArray();
        var draw = SicboWorld.Draw(new Dice(3, 3, 4), new RoundBonus(TotalTen, 2));
        var round = await world.BettingAsync(lease, draw, Ct);
        await world.BetAsync(round.Id, Ct, SicboWorld.Request(player, 1, stakes));

        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(32), Ct);
        var close = await world.Store.CloseAsync(lease, round.Id, RoundSchedule.Measured, Ct);

        Assert.Equal(new CloseDecision(Lever.AutoLose, new Dice(3, 3, 4), null, Steered: true), close.Lever);
        Assert.Equal($"3-3-4|-|{draw.Md5}|true|3-3-4|45x2|10000|8000", await world.ResultRowAsync(round.Id));
        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(14), Ct);
        Assert.True(await world.Store.SettleAsync(lease, round.Id, Ct));
        Assert.Equal(1_000_000 - 8_000, await world.BalanceAsync(player.Main, Ct));
        await AssertReconciledAsync(db);
    }

    [Fact]
    public async Task A_set_result_wins_over_auto_lose()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await SicboWorld.CreateAsync(db, Ct, SicboWorld.SignUpClosed);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        await world.ArmAutoLoseAsync(100, Ct);
        var round = await world.BettingAsync(lease, SicboWorld.Draw(SixSixFive), Ct);
        var player = await world.Players.PlayerAsync(1_000_000, Ct);
        await world.BetAsync(round.Id, Ct, SicboWorld.Request(player, 1, (Xiu, 10_000)));
        // The admin sets a result the Xỉu bet WINS on: it is laid, whatever the dial says.
        await world.SetResultAsync(round.Id, TwoThreeFive);

        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(32), Ct);
        var close = await world.Store.CloseAsync(lease, round.Id, RoundSchedule.Measured, Ct);

        Assert.Equal(new CloseDecision(Lever.SetResult, TwoThreeFive, null, Steered: true), close.Lever);
        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(14), Ct);
        Assert.True(await world.Store.SettleAsync(lease, round.Id, Ct));
        Assert.Equal(1_010_000, await world.BalanceAsync(player.Main, Ct));
    }

    // ---- What the database refuses ----

    [Fact]
    public async Task The_database_lets_a_result_change_only_in_a_steering_close_with_what_was_drawn_kept()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await SicboWorld.CreateAsync(db, Ct, SicboWorld.SignUpClosed);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, SicboWorld.Draw(TwoThreeFive), Ct);
        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(32), Ct);
        var id = round.Id;
        const string Close = "status = 2, closed_at = clock_timestamp()";

        // As the runtime role (it may write these columns): the trigger.
        Assert.Equal("GAM02", await AppRefusesAsync(db, $"UPDATE game.sicbo_round SET {Close}, die1 = 6 WHERE id = {id}"));
        Assert.Equal("GAM02", await AppRefusesAsync(db, $"UPDATE game.sicbo_round SET {Close}, settles_at = settles_at + interval '12 seconds' WHERE id = {id}"));
        Assert.Equal("GAM02", await AppRefusesAsync(db, $"UPDATE game.sicbo_round SET {Close}, die1 = 6, steered = true, drawn_die1 = 6, drawn_die2 = 3, drawn_die3 = 5 WHERE id = {id}"));
        Assert.Equal("GAM02", await AppRefusesAsync(db, $"UPDATE game.sicbo_round SET {Close}, die1 = 6, steered = true, drawn_die1 = 2, drawn_die2 = 3, drawn_die3 = 5, drawn_bonus_gate = 10, drawn_bonus_multiplier = 2 WHERE id = {id}"));
        Assert.Equal("GAM02", await AppRefusesAsync(db, $"UPDATE game.sicbo_round SET status = 5, closed_at = clock_timestamp(), die1 = 6, steered = true, drawn_die1 = 2, drawn_die2 = 3, drawn_die3 = 5 WHERE id = {id}"));
        // The MD5 is not even a column it may write.
        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, await AppRefusesAsync(db, $"UPDATE game.sicbo_round SET {Close}, md5 = md5('x') WHERE id = {id}"));

        // The steering close itself goes through (as the store writes it); after it, nothing of the result moves.
        await world.SetResultAsync(id, SixSixFive, new RoundBonus(DoubleSix, 88));
        Assert.True((await world.Store.CloseAsync(lease, id, RoundSchedule.Measured, Ct)).Lever!.Steered);
        await world.ShiftAsync(id, TimeSpan.FromSeconds(26), Ct);
        const string Settle = "status = 3, settled_at = clock_timestamp()";
        Assert.Equal("GAM02", await AppRefusesAsync(db, $"UPDATE game.sicbo_round SET {Settle}, steered = false, drawn_die1 = NULL, drawn_die2 = NULL, drawn_die3 = NULL WHERE id = {id}"));
        Assert.Equal("GAM02", await AppRefusesAsync(db, $"UPDATE game.sicbo_round SET {Settle}, die3 = 6 WHERE id = {id}"));
        Assert.Equal("GAM02", await AppRefusesAsync(db, $"UPDATE game.sicbo_round SET {Settle}, drawn_die1 = 1 WHERE id = {id}"));
        Assert.Equal("6-6-5", (await world.ResultRowAsync(id))[..5]);
    }

    [Fact]
    public async Task The_checks_keep_the_published_md5_opening_with_its_keyr_and_key_and_a_steered_round_closed()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await SicboWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, SicboWorld.Draw(TwoThreeFive), Ct);
        var id = round.Id;

        // As the owner, triggers off: only the CHECKs stand. The commitment is NON-BINDING (V554): md5 binds to key_r and
        // result_key, never to the dice — so changing a die passes the CHECK (the transition trigger, off here, is what keeps
        // a round's result from moving). md5 ≠ md5(key_r || '|' || result_key) is refused, and a key_r of the wrong length is.
        Assert.Null(await OwnerRefusesAsync(db, $"UPDATE game.sicbo_round SET die1 = 6 WHERE id = {id}"));
        Assert.Equal("ck_sicbo_round_commitment", await OwnerRefusesAsync(db, $"UPDATE game.sicbo_round SET md5 = md5('x') WHERE id = {id}"));
        Assert.Equal("ck_sicbo_round_commitment", await OwnerRefusesAsync(db, $"UPDATE game.sicbo_round SET key_r = 'cccccccccccc' WHERE id = {id}"));
        Assert.Equal("ck_sicbo_round_key_r", await OwnerRefusesAsync(db, $"UPDATE game.sicbo_round SET key_r = 'ab', md5 = md5('ab|' || result_key) WHERE id = {id}"));

        // drawn_* and steered stand as V300 wrote them.
        Assert.Equal("ck_sicbo_round_drawn", await OwnerRefusesAsync(db, $"UPDATE game.sicbo_round SET status = 2, closed_at = now(), steered = true WHERE id = {id}"));
        Assert.Equal("ck_sicbo_round_drawn", await OwnerRefusesAsync(db, $"UPDATE game.sicbo_round SET status = 2, closed_at = now(), drawn_die1 = 2, drawn_die2 = 3, drawn_die3 = 5 WHERE id = {id}"));
        Assert.Equal("ck_sicbo_round_drawn", await OwnerRefusesAsync(db, $"UPDATE game.sicbo_round SET status = 2, closed_at = now(), die1 = 6, steered = true, drawn_die1 = 2, drawn_die2 = 3, drawn_die3 = 5, drawn_bonus_gate = 3, drawn_bonus_multiplier = 2 WHERE id = {id}"));
        Assert.Equal("ck_sicbo_round_steered", await OwnerRefusesAsync(db, $"UPDATE game.sicbo_round SET die1 = 6, steered = true, drawn_die1 = 2, drawn_die2 = 3, drawn_die3 = 5 WHERE id = {id}"));

        // The shape a steering close writes passes them.
        Assert.Null(await OwnerRefusesAsync(db, $"UPDATE game.sicbo_round SET status = 2, closed_at = now(), die1 = 6, die2 = 6, steered = true, drawn_die1 = 2, drawn_die2 = 3, drawn_die3 = 5 WHERE id = {id}"));
    }

    [Fact]
    public async Task A_set_result_leaves_pending_once_and_never_comes_back()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await SicboWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, SicboWorld.Draw(TwoThreeFive), Ct);
        var order = await world.SetResultAsync(round.Id, SixSixFive);

        // One pending a game.
        var second = await Assert.ThrowsAsync<PostgresException>(() => world.SetResultAsync(round.Id, TwoThreeFive));
        Assert.Equal(PostgresErrorCodes.UniqueViolation, second.SqlState);

        Assert.Null(await AppRefusesAsync(db, $"UPDATE game.sicbo_result_override SET status = 3, reason = 'x' WHERE id = {order}"));
        Assert.Equal("GAM01", await AppRefusesAsync(db, $"UPDATE game.sicbo_result_override SET status = 1, reason = NULL WHERE id = {order}"));
        Assert.Equal("GAM01", await AppRefusesAsync(db, $"UPDATE game.sicbo_result_override SET status = 2, reason = NULL, applied_round_id = round_id, applied_at = now() WHERE id = {order}"));

        // Once it left pending, its audit stands: not even its reason is rewritten.
        Assert.Equal("GAM02", await AppRefusesAsync(db, $"UPDATE game.sicbo_result_override SET reason = 'y' WHERE id = {order}"));

        // What was set and by whom never changes, not even by the owner (the trigger stands for every role).
        var next = await world.SetResultAsync(round.Id, TwoThreeFive);
        Assert.Equal("GAM02", await OwnerUpdateRefusesAsync(db, $"UPDATE game.sicbo_result_override SET die1 = 6 WHERE id = {next}"));
        Assert.Equal("GAM02", await OwnerUpdateRefusesAsync(db, $"UPDATE game.sicbo_result_override SET round_id = round_id + 1 WHERE id = {next}"));
        Assert.Equal("GAM02", await OwnerUpdateRefusesAsync(db, $"UPDATE game.sicbo_result_override SET created_by = 'admin:someone' WHERE id = {next}"));
    }

    // ---- The non-binding migration on rounds that already exist (V554) ----

    [Fact]
    public async Task V554_backfills_key_r_on_existing_rounds_keeps_every_md5_opening_and_leaves_the_trigger_on()
    {
        // Production (2026-12-08): V554's first cut backfilled key_r with a plain UPDATE, which trg_sicbo_round_assert_transition
        // (V014, BEFORE UPDATE FOR EACH ROW, no WHEN) fired on every existing row — a closed round sees a no-op status change it
        // forbids — and the migrator stopped (GAM01 on a round at status 3). The empty template a test clones from never caught
        // it: there were 0 rows to backfill. This migrates a database to the migration before V554, seeds a round of every status
        // the way a legacy round was committed (md5 bound to the dice drawn at the open), then applies V554 and proves the backfill
        // ran, every published MD5 still opens under the non-binding commitment, and the trigger V554 turned off is back on.
        const string BeforeV554 = "20261128103000_LiveRelayReceiver";
        const string Key = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa"; // 37 of Commitment.KeyAlphabet, as a legacy key is.
        await fixture.MigrateThroughAsync(
            BeforeV554,
            async owner => await ExecOwnerAsync(owner,
                // Each row's md5 is md5(<the dice it committed to> || '|' || result_key), as V300's ck_sicbo_round_commitment
                // reads it: the plain dice, or — steered (gn 4) — the DRAWN dice (2-3-5), not the laid result (6-6-5). The open
                // round (gn 1) is the only live one. Every CHECK of V014+V300 holds.
                $"""
                INSERT INTO game.sicbo_round
                    (game_id, gn, status, min_stake, opens_at, betting_at, closes_at, reveals_at, settles_at, ends_at,
                     closed_at, settled_at, voided_at, die1, die2, die3, result_key, md5, steered, drawn_die1, drawn_die2, drawn_die3)
                VALUES
                    (407, 1, 1, 1000, '2026-01-01 00:00:00+00','2026-01-01 00:00:05+00','2026-01-01 00:00:30+00',
                     '2026-01-01 00:00:40+00','2026-01-01 00:00:52+00','2026-01-01 00:01:00+00',
                     NULL, NULL, NULL, 2, 3, 5, '{Key}', md5('2-3-5|{Key}'), false, NULL, NULL, NULL),
                    (407, 2, 3, 1000, '2026-01-01 00:00:00+00','2026-01-01 00:00:05+00','2026-01-01 00:00:30+00',
                     '2026-01-01 00:00:40+00','2026-01-01 00:00:52+00','2026-01-01 00:01:00+00',
                     '2026-01-01 00:00:30+00','2026-01-01 00:00:52+00', NULL, 1, 1, 1, '{Key}', md5('1-1-1|{Key}'), false, NULL, NULL, NULL),
                    (407, 3, 4, 1000, '2026-01-01 00:00:00+00','2026-01-01 00:00:05+00','2026-01-01 00:00:30+00',
                     '2026-01-01 00:00:40+00','2026-01-01 00:00:52+00','2026-01-01 00:01:00+00',
                     '2026-01-01 00:00:30+00', NULL, '2026-01-01 00:00:52+00', 6, 6, 6, '{Key}', md5('6-6-6|{Key}'), false, NULL, NULL, NULL),
                    (407, 4, 3, 1000, '2026-01-01 00:00:00+00','2026-01-01 00:00:05+00','2026-01-01 00:00:30+00',
                     '2026-01-01 00:00:40+00','2026-01-01 00:00:52+00','2026-01-01 00:01:00+00',
                     '2026-01-01 00:00:30+00','2026-01-01 00:00:52+00', NULL, 6, 6, 5, '{Key}', md5('2-3-5|{Key}'), true, 2, 3, 5)
                """),
            async owner =>
            {
                // The backfill ran on every status: key_r is the dice each round committed to — the DRAWN dice for the steered one.
                Assert.Equal("2-3-5", await ScalarOwnerAsync<string>(owner, "SELECT key_r FROM game.sicbo_round WHERE game_id = 407 AND gn = 1"));
                Assert.Equal("1-1-1", await ScalarOwnerAsync<string>(owner, "SELECT key_r FROM game.sicbo_round WHERE game_id = 407 AND gn = 2"));
                Assert.Equal("6-6-6", await ScalarOwnerAsync<string>(owner, "SELECT key_r FROM game.sicbo_round WHERE game_id = 407 AND gn = 3"));
                Assert.Equal("2-3-5", await ScalarOwnerAsync<string>(owner, "SELECT key_r FROM game.sicbo_round WHERE game_id = 407 AND gn = 4"));

                // Every published MD5 still opens under the new, non-binding commitment; key_r is NOT NULL with its own CHECK.
                Assert.Equal(0L, await ScalarOwnerAsync<long>(owner, "SELECT count(*) FROM game.sicbo_round WHERE md5 <> md5(key_r || '|' || result_key)"));
                Assert.Equal(0L, await ScalarOwnerAsync<long>(owner, "SELECT count(*) FROM game.sicbo_round WHERE key_r IS NULL"));
                Assert.Equal(1L, await ScalarOwnerAsync<long>(owner, "SELECT count(*) FROM pg_constraint WHERE conname = 'ck_sicbo_round_key_r'"));

                // The trigger V554 turned off for the backfill is back on: a no-op status change on the settled round is refused.
                Assert.Equal("GAM01", await OwnerTransitionRefusesAsync(owner, "UPDATE game.sicbo_round SET status = 3 WHERE game_id = 407 AND gn = 2"));
            });
    }

    private static async Task ExecOwnerAsync(NpgsqlDataSource owner, string sql)
    {
        await using var command = owner.CreateCommand(sql);
        await command.ExecuteNonQueryAsync(Ct);
    }

    private static async Task<T> ScalarOwnerAsync<T>(NpgsqlDataSource owner, string sql)
    {
        await using var command = owner.CreateCommand(sql);
        return (T)(await command.ExecuteScalarAsync(Ct))!;
    }

    private static async Task<string?> OwnerTransitionRefusesAsync(NpgsqlDataSource owner, string sql)
    {
        try
        {
            await using var command = owner.CreateCommand(sql);
            await command.ExecuteNonQueryAsync(Ct);
            return null;
        }
        catch (PostgresException refused)
        {
            return refused.SqlState;
        }
    }

    private static async Task<string?> OwnerUpdateRefusesAsync(TestDatabase db, string sql)
    {
        try
        {
            await using var command = db.Admin.CreateCommand(sql);
            await command.ExecuteNonQueryAsync(Ct);
            return null;
        }
        catch (PostgresException refused)
        {
            return refused.SqlState;
        }
    }

    private static async Task<string?> AppRefusesAsync(TestDatabase db, string sql)
    {
        try
        {
            await using var command = db.App.CreateCommand(sql);
            await command.ExecuteNonQueryAsync(Ct);
            return null;
        }
        catch (PostgresException refused)
        {
            return refused.SqlState;
        }
    }

    /// <summary>Runs <paramref name="sql"/> as the owner with the triggers off and rolls it back: the CHECK that refused it, or null.</summary>
    private static async Task<string?> OwnerRefusesAsync(TestDatabase db, string sql)
    {
        await using var connection = await db.Admin.OpenConnectionAsync(Ct);
        await using var transaction = await connection.BeginTransactionAsync(Ct);
        await using (var replica = new NpgsqlCommand("SET LOCAL session_replication_role = replica", connection, transaction))
        {
            await replica.ExecuteNonQueryAsync(Ct);
        }

        try
        {
            await using var command = new NpgsqlCommand(sql, connection, transaction);
            await command.ExecuteNonQueryAsync(Ct);
            return null;
        }
        catch (PostgresException refused) when (refused.SqlState == PostgresErrorCodes.CheckViolation)
        {
            return refused.ConstraintName;
        }
        finally
        {
            await transaction.RollbackAsync(CancellationToken.None);
        }
    }

    private static async Task AssertReconciledAsync(TestDatabase db)
    {
        var options = new ReconciliationOptions { OutboxLagThreshold = TimeSpan.FromHours(1) };
        var reconciler = new LedgerReconciler(db.App, new OutboxMonitor(db.App), Options.Create(options), NullLogger<LedgerReconciler>.Instance);
        var report = await reconciler.RunAsync(Ct);
        Assert.True(report.IsClean, string.Join("; ", report.Violations.Select(v => $"{v.Check} {v.Subject}: {v.Detail}")));
    }
}
