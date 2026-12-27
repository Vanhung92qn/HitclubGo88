using Games.Sicbo;
using Npgsql;
using Platform.Infrastructure.Games.Sicbo;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.Sicbo;

/// <summary>
/// Tụ Phú Quý, what Sicbo Super brings of its own (docs/cong/go88/THIET-KE-SICBO-SUPER.md §4), on real PostgreSQL through
/// the runtime role. The gates it raises are drawn when BETTING CLOSES — never seeing a die, so no lever can choose them —
/// and written in the close's own transaction; from then on they are only read. The settlement pays the rate the round
/// STORED, so a host that dies after the close and comes back pays what the table was already told; the database refuses a
/// row that arrives outside a close, a row that changes, and a row that lies about its own rate. Expected amounts are
/// worked out by hand from the paytable, never by the code under test.
/// </summary>
public sealed class SicboRichGateTests(PostgresFixture fixture)
{
    private const int Tai = 3;
    private const int Xiu = 4;
    private const int DoubleTwo = 6;       // Đôi 2, 1:11
    private const int SingleFaceTwo = 34;  // Cược một mặt 2 — a ladder of three, which one raised rate cannot say
    private const int TotalNine = 44;      // Tổng 9, 1:7

    /// <summary>The dice every round here is drawn with: total 9, so it wins gates 2, 4, 6, 25, 34, 37 and 44.</summary>
    private static readonly Dice TwoTwoFive = new(2, 5, 2);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_close_writes_the_gates_it_drew_and_a_version_without_the_bonus_draws_none()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await SicboWorld.CreateAsync(
            db,
            Ct,
            gameId: SicboVariants.SuperGameId,
            richGateDraws: new Raising((DoubleTwo, GateBonusBadge.Doubled), (TotalNine, GateBonusBadge.Tripled)));
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, world.DrawOf(TwoTwoFive), Ct);

        // Nothing while the betting runs: the draw happens at the close and nowhere else.
        Assert.Empty(await world.Store.ReadRichGatesAsync(round.Id, Ct));
        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(32), Ct);
        var close = await world.Store.CloseAsync(lease, round.Id, RoundSchedule.Measured, Ct);

        Assert.True(close.Closed);
        // Đôi 2 pays 1:11, so its "×2" is 22; Tổng 9 pays 1:7, so its "×3" is 21. Ascending by gate.
        RaisedGate[] expected =
        [
            new(DoubleTwo, 11, 22, GateBonusBadge.Doubled),
            new(TotalNine, 7, 21, GateBonusBadge.Tripled),
        ];
        Assert.Equal(expected, close.Raised);
        Assert.Equal(expected, await world.Store.ReadRichGatesAsync(round.Id, Ct));
        Assert.Equal(2L, await db.ScalarAsync<long>($"SELECT count(*) FROM game.sicbo_round_rich_gate WHERE round_id = {round.Id}"));

        // Dragon has no Tụ Phú Quý at all, so its close never asks a source: this one throws if it is.
        var dragon = await SicboWorld.CreateAsync(db, Ct, gameId: SicboVariants.DragonGameId, richGateDraws: new NeverAsked());
        var dragonLease = await dragon.LeaseAsync(cancellationToken: Ct);
        var dragonRound = await dragon.BettingAsync(dragonLease, dragon.DrawOf(TwoTwoFive), Ct);
        await dragon.ShiftAsync(dragonRound.Id, TimeSpan.FromSeconds(32), Ct);
        var dragonClose = await dragon.Store.CloseAsync(dragonLease, dragonRound.Id, RoundSchedule.Measured, Ct);

        Assert.Equal(new SicboClose(true, null), dragonClose);
        Assert.Empty(dragonClose.Raised);
        Assert.Empty(await dragon.Store.ReadRichGatesAsync(dragonRound.Id, Ct));
    }

    [Fact]
    public async Task The_settlement_pays_a_raised_gate_the_rate_the_close_stored_and_the_round_balances_to_the_coin()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await SicboWorld.CreateAsync(
            db,
            Ct,
            gameId: SicboVariants.SuperGameId,
            richGateDraws: new Raising((DoubleTwo, GateBonusBadge.Doubled), (TotalNine, GateBonusBadge.Tripled)));
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, world.DrawOf(TwoTwoFive), Ct);
        var a = await world.Players.PlayerAsync(100_000, Ct);
        var b = await world.Players.PlayerAsync(100_000, Ct);
        await world.BetAsync(
            round.Id,
            Ct,
            SicboWorld.Request(a, 1, (TotalNine, 10_000), (Tai, 5_000)),
            SicboWorld.Request(b, 1, (DoubleTwo, 1_000), (Xiu, 2_000)));
        var houseBefore = await world.HouseCapitalAsync();

        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(32), Ct);
        Assert.True((await world.Store.CloseAsync(lease, round.Id, RoundSchedule.Measured, Ct)).Closed);
        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(14), Ct);
        Assert.True(await world.Store.SettleAsync(lease, round.Id, Ct));

        // A: Tổng 9 raised to 1:21 — 10,000 × 21 = 210,000 back; Tài lost: 100,000 − 15,000 + 210,000.
        Assert.Equal(295_000, await world.BalanceAsync(a.Main, Ct));
        // B: Đôi 2 raised to 1:22 — 1,000 × 22 = 22,000; Xỉu is never eligible and pays its own 1:2 — 2,000 × 2 = 4,000.
        Assert.Equal(123_000, await world.BalanceAsync(b.Main, Ct));
        Assert.Equal(0, await world.EscrowAsync(round.Id, Ct));
        // Staked 18,000, paid 236,000: the house is 218,000 down, and the round's own row says the same.
        Assert.Equal(houseBefore - 218_000, await world.HouseCapitalAsync());
        Assert.Equal(
            236_000L,
            await db.ScalarAsync<long>($"SELECT sum(returned)::bigint FROM game.sicbo_round_player WHERE round_id = {round.Id}"));
    }

    [Fact]
    public async Task A_host_that_comes_back_after_the_close_settles_the_gates_the_round_already_has()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await SicboWorld.CreateAsync(
            db,
            Ct,
            gameId: SicboVariants.SuperGameId,
            richGateDraws: new Raising((TotalNine, GateBonusBadge.Tripled)));
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, world.DrawOf(TwoTwoFive), Ct);
        var player = await world.Players.PlayerAsync(100_000, Ct);
        await world.BetAsync(round.Id, Ct, SicboWorld.Request(player, 1, (TotalNine, 10_000)));

        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(32), Ct);
        var close = await world.Store.CloseAsync(lease, round.Id, RoundSchedule.Measured, Ct);
        Assert.True(close.Closed);

        // The host dies here and another takes the round over. It is handed a source that refuses to be asked, so a redraw
        // of any kind fails the test rather than quietly paying another rate.
        var again = new SicboRoundStore(db.App, db.Ledger, TimeProvider.System, SicboVariants.SuperGameId, null, new NeverAsked());
        Assert.Equal(close.Raised, await again.ReadRichGatesAsync(round.Id, Ct));
        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(14), Ct);
        Assert.True(await again.SettleAsync(lease, round.Id, Ct));

        // 100,000 − 10,000 + 10,000 × 21.
        Assert.Equal(300_000, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(
            new RaisedGate(TotalNine, 7, 21, GateBonusBadge.Tripled),
            Assert.Single(await again.ReadRichGatesAsync(round.Id, Ct)));
    }

    [Fact]
    public async Task A_set_result_and_auto_lose_leave_the_round_the_gates_its_close_drew()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await SicboWorld.CreateAsync(
            db,
            Ct,
            SicboWorld.SignUpClosed,
            SicboVariants.SuperGameId,
            new Raising((TotalNine, GateBonusBadge.Tripled)));
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var player = await world.Players.PlayerAsync(1_000_000, Ct);
        var raised = new RaisedGate(TotalNine, 7, 21, GateBonusBadge.Tripled);

        // Drawn 2-5-2, which Tổng 9 wins; the admin sets 6-6-6, which it does not. The gates were drawn before any of that.
        var steered = await world.BettingAsync(lease, world.DrawOf(TwoTwoFive), Ct);
        await world.BetAsync(steered.Id, Ct, SicboWorld.Request(player, 1, (TotalNine, 10_000)));
        await world.SetResultAsync(steered.Id, new Dice(6, 6, 6));
        await world.ShiftAsync(steered.Id, TimeSpan.FromSeconds(32), Ct);
        var close = await world.Store.CloseAsync(lease, steered.Id, RoundSchedule.Measured, Ct);

        Assert.Null(close.LeverFault);
        Assert.Equal(new CloseDecision(Lever.SetResult, new Dice(6, 6, 6), null, Steered: true), close.Lever);
        Assert.Equal(raised, Assert.Single(close.Raised));
        Assert.Equal(close.Raised, await world.Store.ReadRichGatesAsync(steered.Id, Ct));
        await world.ShiftAsync(steered.Id, TimeSpan.FromSeconds(14), Ct);
        Assert.True(await world.Store.SettleAsync(lease, steered.Id, Ct));
        // The raised gate is the round's all the same; the set result simply does not win it.
        Assert.Equal(990_000, await world.BalanceAsync(player.Main, Ct));

        // Auto-lose: the close lays whatever keeps the house the most, and the gates it drew stand beside it unchanged.
        await world.ArmAutoLoseAsync(100, Ct);
        await world.ShiftAsync(steered.Id, TimeSpan.FromSeconds(10), Ct);
        var losing = await world.BettingAsync(lease, world.DrawOf(TwoTwoFive), Ct);
        await world.BetAsync(losing.Id, Ct, SicboWorld.Request(player, 1, (TotalNine, 10_000)));
        await world.ShiftAsync(losing.Id, TimeSpan.FromSeconds(32), Ct);
        var autoLose = await world.Store.CloseAsync(lease, losing.Id, RoundSchedule.Measured, Ct);

        Assert.Null(autoLose.LeverFault);
        Assert.Equal(Lever.AutoLose, autoLose.Lever!.Lever);
        Assert.Equal(raised, Assert.Single(autoLose.Raised));
        Assert.Equal(autoLose.Raised, await world.Store.ReadRichGatesAsync(losing.Id, Ct));
        await world.ShiftAsync(losing.Id, TimeSpan.FromSeconds(26), Ct);
        Assert.True(await world.Store.SettleAsync(lease, losing.Id, Ct));
        Assert.Equal(980_000, await world.BalanceAsync(player.Main, Ct));
    }

    [Fact]
    public async Task The_database_takes_a_raised_gate_only_from_a_close_and_never_lets_one_change()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await SicboWorld.CreateAsync(
            db,
            Ct,
            gameId: SicboVariants.SuperGameId,
            richGateDraws: new Raising((TotalNine, GateBonusBadge.Tripled)));
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, world.DrawOf(TwoTwoFive), Ct);

        // While the round is open nobody may write one — not even the owner: the gates belong to the close.
        var early = await Assert.ThrowsAsync<PostgresException>(() => ExecuteAsync(
            db,
            $"INSERT INTO game.sicbo_round_rich_gate (round_id, gate, normal_payout, payout, badge) VALUES ({round.Id}, {TotalNine}, 7, 21, 3)"));
        Assert.Equal("GAM03", early.SqlState);

        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(32), Ct);
        Assert.True((await world.Store.CloseAsync(lease, round.Id, RoundSchedule.Measured, Ct)).Closed);

        // Cược một mặt pays a ladder of three, which one raised rate cannot say: the table refuses the gate outright.
        var ladder = await Assert.ThrowsAsync<PostgresException>(() => ExecuteAsync(
            db,
            $"INSERT INTO game.sicbo_round_rich_gate (round_id, gate, normal_payout, payout, badge) VALUES ({round.Id}, {SingleFaceTwo}, 2, 4, 2)"));
        Assert.Equal("ck_sicbo_round_rich_gate_not_single_face", ladder.ConstraintName);

        // A badge that does not match its own arithmetic, and a "raise" that is not one.
        var lyingBadge = await Assert.ThrowsAsync<PostgresException>(() => ExecuteAsync(
            db,
            $"INSERT INTO game.sicbo_round_rich_gate (round_id, gate, normal_payout, payout, badge) VALUES ({round.Id}, {DoubleTwo}, 11, 17, 2)"));
        Assert.Equal("ck_sicbo_round_rich_gate_payout", lyingBadge.ConstraintName);
        var notARaise = await Assert.ThrowsAsync<PostgresException>(() => ExecuteAsync(
            db,
            $"INSERT INTO game.sicbo_round_rich_gate (round_id, gate, normal_payout, payout, badge) VALUES ({round.Id}, {DoubleTwo}, 11, 11, 1)"));
        Assert.Equal("ck_sicbo_round_rich_gate_payout", notARaise.ConstraintName);

        // And what the close wrote never moves: the owner is refused by the trigger, the runtime role has no grant at all.
        var rewritten = await Assert.ThrowsAsync<PostgresException>(() => ExecuteAsync(
            db,
            $"UPDATE game.sicbo_round_rich_gate SET payout = 181 WHERE round_id = {round.Id}"));
        Assert.Equal("GAM03", rewritten.SqlState);
        var deleted = await Assert.ThrowsAsync<PostgresException>(() => ExecuteAsync(
            db,
            $"DELETE FROM game.sicbo_round_rich_gate WHERE round_id = {round.Id}"));
        Assert.Equal("GAM03", deleted.SqlState);

        var runtime = await Assert.ThrowsAsync<PostgresException>(async () =>
        {
            await using var command = db.App.CreateCommand($"UPDATE game.sicbo_round_rich_gate SET payout = 181 WHERE round_id = {round.Id}");
            await command.ExecuteNonQueryAsync(Ct);
        });
        Assert.Equal("42501", runtime.SqlState);

        Assert.Equal(
            new RaisedGate(TotalNine, 7, 21, GateBonusBadge.Tripled),
            Assert.Single(await world.Store.ReadRichGatesAsync(round.Id, Ct)));
    }

    /// <summary>A statement as the database's OWNER (constraints and triggers on).</summary>
    private static async Task ExecuteAsync(TestDatabase db, string sql)
    {
        await using var command = db.Admin.CreateCommand(sql);
        await command.ExecuteNonQueryAsync(Ct);
    }

    /// <summary>
    /// A source that makes Tụ Phú Quý raise exactly the gates named, each to the step named, and no other gate — so a test
    /// can settle an exact rate. <see cref="GateBonusDraw.Draw"/> asks it once per ELIGIBLE gate, ascending, and once more
    /// for the step whenever that chance hit; the counter wraps after the last eligible gate, so one instance scripts round
    /// after round the same way.
    /// </summary>
    private sealed class Raising(params (int Gate, GateBonusBadge Badge)[] wanted) : IRandomSource
    {
        private static readonly int[] Eligible =
            [.. Gates.All.Where(gate => GateBonusOdds.Super.ChanceOf(gate.Id) > 0).Select(gate => gate.Id)];

        private int asked;
        private GateBonusBadge step = GateBonusBadge.None;

        public int NextBelow(int exclusiveMax)
        {
            if (exclusiveMax != 10_000)
            {
                // The step, against this version's weights: the first value inside the band of the step this gate was given.
                var weights = GateBonusOdds.Super.Weights;
                var pick = 0;
                for (var i = 0; i < GateBonusSteps.All.Count && GateBonusSteps.All[i] != step; i++)
                {
                    pick += weights[i];
                }

                return pick;
            }

            var gate = Eligible[asked];
            asked = (asked + 1) % Eligible.Length;
            foreach (var (wantedGate, badge) in wanted)
            {
                if (wantedGate == gate)
                {
                    step = badge;
                    return 0;
                }
            }

            return 9_999;
        }
    }

    /// <summary>A source nothing may ask: handed where no draw of Tụ Phú Quý may happen at all.</summary>
    private sealed class NeverAsked : IRandomSource
    {
        public int NextBelow(int exclusiveMax) =>
            throw new InvalidOperationException("Nothing may draw Tụ Phú Quý here: this round's gates were drawn at its close.");
    }
}
