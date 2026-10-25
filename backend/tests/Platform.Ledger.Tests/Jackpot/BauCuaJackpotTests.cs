using Games.BauCua;
using Npgsql;
using NpgsqlTypes;
using Platform.Infrastructure.Games.BauCua;
using Platform.Infrastructure.Games.Jackpot;
using Platform.Ledger.Tests.BauCua;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.Jackpot;

/// <summary>
/// Bầu Cua's jackpot in the database (V031/V032, docs/THIET-KE-HU.md "Bầu Cua theo Mô hình A" — LAB ONLY): an operator's ask
/// of the round taking bets, decided at that round's close in the close's own transaction — cancelled by any wallet bet (the
/// strict gate, also one that slips in while the close waits) or by a gate nobody of the virtual table was shown on;
/// otherwise popped: the gate's pattern laid as the round's result, the pool shared to the names shown on the gate, back to
/// its seed. No result changes but that one way (V032's trigger), and no ledger is touched. On real PostgreSQL, through the
/// runtime role; expected amounts worked out by hand.
/// </summary>
public sealed class BauCuaJackpotTests(PostgresFixture fixture)
{
    private const int Deer = (int)Animal.Deer;
    private const int Gourd = (int)Animal.Gourd;
    private const int Fish = (int)Animal.Fish;
    private const int Crab = (int)Animal.Crab;

    private static readonly Dice DeerDeerFish = new(Animal.Deer, Animal.Deer, Animal.Fish);
    private static readonly BauCuaReels FishGourd = new(Animal.Fish, Animal.Gourd);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // ---- The ask ----

    [Fact]
    public async Task An_ask_of_the_round_taking_bets_stands_a_second_is_refused_and_one_after_a_wallet_bet_is_cancelled_at_once()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await BauCuaWorld.CreateAsync(db, Ct);
        var asker = Asker(db);
        var lease = await world.LeaseAsync(cancellationToken: Ct);

        Assert.Equal("Bầu Cua không có ván đang nhận cược (giữa hai ván, hoặc game đang đóng) — thử lại sau vài giây.", (await asker.AskAsync(16, Crab, "owner", null, Ct)).Refusal);

        var round = await world.BettingAsync(lease, DeerDeerFish, Ct);
        var asked = await asker.AskAsync(16, Crab, "owner", "thử", Ct);
        Assert.True(asked.Stands);
        Assert.Equal((round.Id, round.Gn, Crab, "owner", "thử"), (asked.Pop!.RoundId, asked.Pop.Gn, asked.Pop.Gate, asked.Pop.AskedBy, asked.Pop.Note));

        var again = await asker.AskAsync(16, Deer, "owner", null, Ct);
        Assert.Null(again.Pop);
        Assert.Equal($"Ván #{round.Gn} đã có lệnh nổ #{asked.Pop.Id} — mỗi ván một lệnh.", again.Refusal);

        // The next round, a player bets first: the ask is written cancelled, its reason told, and has no effect.
        var next = await CloseAndNextAsync(world, lease, round);
        var player = await world.Players.PlayerAsync(100_000, Ct);
        await world.BetAsync(next.Id, Ct, BauCuaWorld.Request(player, 1, (Fish, 1_000)));
        var cancelled = await asker.AskAsync(16, Crab, "owner", null, Ct);
        Assert.Equal(JackpotPopStatus.Cancelled, cancelled.Pop!.Status);
        Assert.Equal($"Ván #{next.Gn} đang có người thật cược — lệnh nổ bị huỷ, không tác dụng.", cancelled.Refusal);
        Assert.Equal(cancelled.Refusal, cancelled.Pop.Reason);
        Assert.Equal(6, asker.Gates(16));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => asker.AskAsync(16, 6, "owner", null, Ct));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => asker.AskAsync(14, Crab, "owner", null, Ct));
    }

    [Fact]
    public async Task Loc_Thus_asker_asks_only_of_a_round_drawn_with_its_reels()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await BauCuaWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var asker = new BauCuaJackpotAsker(db.App, [16, 12], [16]);

        // Opened before the reels were kept (no reels on its row): its pattern could not be laid whole.
        var round = await world.BettingAsync(lease, DeerDeerFish, Ct);
        var refused = await asker.AskAsync(16, Crab, "owner", null, Ct);
        Assert.Null(refused.Pop);
        Assert.Equal($"Ván #{round.Gn} mở trước khi có máy xèng lưu sẵn — thử ván sau.", refused.Refusal);

        var next = await CloseAndNextAsync(world, lease, round);
        Assert.True((await asker.AskAsync(16, Crab, "owner", null, Ct)).Stands);
        Assert.NotNull(next.Reels);
    }

    // ---- The close ----

    [Fact]
    public async Task A_popped_ask_lays_its_pattern_at_the_close_shares_the_pool_to_the_names_shown_on_the_gate_and_takes_it_to_its_seed()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await BauCuaWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await BettingWithReelsAsync(world, lease, DeerDeerFish, FishGourd);
        Assert.Equal(FishGourd, round.Reels);
        var asked = await Asker(db).AskAsync(16, Crab, "owner", null, Ct);
        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(22), Ct);

        // The table showed 1,000,000 staked: 650 ten-thousandths of it, 65,000, in — 40,065,000 to share; Crab's names staked
        // 10,000 and 30,000: a quarter each way, 10,016,250 and 30,048,750.
        var closed = await world.Store.CloseAsync(lease, round.Id, Shown(1_000_000, (Crab, 501, "anna", 10_000), (Crab, 502, "binh", 30_000), (Deer, 503, "chi", 5_000)), Ct);

        Assert.True(closed.Closed);
        Assert.Equal(JackpotPopStatus.Popped, closed.Jackpot!.Status);
        Assert.Equal(asked.Pop!.Id, closed.Jackpot.Id);
        Assert.Equal(40_065_000, closed.Jackpot.Amount);
        Assert.Equal([Crab, Crab, Crab, Crab, Crab], closed.Jackpot.Results);
        var read = await world.Store.ReadRoundAsync(round.Id, Ct);
        Assert.Equal((BauCuaRoundStatus.Closed, new Dice(Animal.Crab, Animal.Crab, Animal.Crab), new BauCuaReels(Animal.Crab, Animal.Crab)), (read!.Status, read.Dice, read.Reels));
        var store = new JackpotStore(db.App);
        Assert.Equal([new JackpotShare(502, "binh", 30_000, 30_048_750), new JackpotShare(501, "anna", 10_000, 10_016_250)], await store.ReadSharesAsync(closed.Jackpot.Id, 25, Ct));
        var pool = await store.ReadPoolAsync(16, Ct);
        Assert.Equal((40_000_000L, round.Id), (pool!.Amount, pool.LastRoundId));
        Assert.Equal(closed.Jackpot.Id, (await store.ReadPoppedAsync(16, round.Id, Ct))!.Id);
        // A number beside the game: not a coin moved.
        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM ledger.transaction"));
    }

    [Fact]
    public async Task The_classic_has_no_reels_its_pattern_is_the_three_dice_and_its_pool_its_own()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await BauCuaWorld.CreateAsync(db, Ct, BauCuaWorld.ClassicGameId);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, DeerDeerFish, Ct);
        Assert.Null(round.Reels);
        await Asker(db).AskAsync(12, Gourd, "owner", null, Ct);
        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(22), Ct);

        var closed = await world.Store.CloseAsync(lease, round.Id, Shown(200_000, (Gourd, 7, "dung", 1_000)), Ct);

        // 5,000,000 + 650 ten-thousandths of 200,000 (13,000), all to the one name.
        Assert.Equal((JackpotPopStatus.Popped, 5_013_000L), (closed.Jackpot!.Status, closed.Jackpot.Amount!.Value));
        Assert.Equal([Gourd, Gourd, Gourd], closed.Jackpot.Results);
        var read = await world.Store.ReadRoundAsync(round.Id, Ct);
        Assert.Equal((new Dice(Animal.Gourd, Animal.Gourd, Animal.Gourd), (BauCuaReels?)null), (read!.Dice, read.Reels));
        var store = new JackpotStore(db.App);
        Assert.Equal(5_000_000, (await store.ReadPoolAsync(12, Ct))!.Amount);
        Assert.Equal(40_000_000, (await store.ReadPoolAsync(16, Ct))!.Amount);
    }

    [Fact]
    public async Task An_ask_is_cancelled_at_the_close_by_a_wallet_bet_after_it_or_by_a_gate_nobody_was_shown_on_and_the_dice_stay_drawn()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await BauCuaWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var store = new JackpotStore(db.App);

        // A player bets after the ask: cancelled; the pool still takes the round's stakes, the player's and the table's.
        var round = await BettingWithReelsAsync(world, lease, DeerDeerFish, FishGourd);
        await Asker(db).AskAsync(16, Crab, "owner", null, Ct);
        var player = await world.Players.PlayerAsync(100_000, Ct);
        await world.BetAsync(round.Id, Ct, BauCuaWorld.Request(player, 1, (Crab, 20_000)));
        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(22), Ct);
        var closed = await world.Store.CloseAsync(lease, round.Id, Shown(980_000, (Crab, 501, "anna", 10_000)), Ct);
        Assert.Equal((true, JackpotPopStatus.Cancelled), (closed.Closed, closed.Jackpot!.Status));
        Assert.Equal($"Ván #{round.Gn} có người thật vào cược sau lệnh nổ — lệnh nổ bị huỷ, không tác dụng.", closed.Jackpot.Reason);
        var kept = (await world.Store.ReadRoundAsync(round.Id, Ct))!;
        Assert.Equal((DeerDeerFish, (BauCuaReels?)FishGourd), (kept.Dice, kept.Reels));
        Assert.Equal(40_065_000, (await store.ReadPoolAsync(16, Ct))!.Amount);

        // Nobody on the asked gate: cancelled.
        var next = await NextBettingAsync(world, lease, round);
        await Asker(db).AskAsync(16, Gourd, "owner", null, Ct);
        await world.ShiftAsync(next.Id, TimeSpan.FromSeconds(22), Ct);
        closed = await world.Store.CloseAsync(lease, next.Id, Shown(0, (Crab, 501, "anna", 10_000)), Ct);
        Assert.Equal(JackpotPopStatus.Cancelled, closed.Jackpot!.Status);
        Assert.Equal($"Ván #{next.Gn} không có ai cược cửa nổ — lệnh nổ bị huỷ.", closed.Jackpot.Reason);
        Assert.Equal(DeerDeerFish, (await world.Store.ReadRoundAsync(next.Id, Ct))!.Dice);
        var (items, count) = await store.ReadHistoryAsync(16, 5, 0, Ct);
        Assert.Equal(0, count);
        Assert.Empty(items);
    }

    [Fact]
    public async Task A_close_waits_for_a_bet_batch_in_flight_and_its_position_cancels_the_ask()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await BauCuaWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await BettingWithReelsAsync(world, lease, DeerDeerFish, FishGourd);
        await Asker(db).AskAsync(16, Crab, "owner", null, Ct);
        var player = await world.Players.PlayerAsync(100_000, Ct);
        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(22), Ct);

        // A batch in flight: its position written — the round held FOR SHARE by the write's own trigger — not committed yet.
        await using var batch = await db.App.OpenConnectionAsync(Ct);
        await using var inFlight = await batch.BeginTransactionAsync(Ct);
        await using (var position = new NpgsqlCommand("INSERT INTO game.baucua_round_player (round_id, player_id, stake) VALUES ($1, $2, 5000)", batch, inFlight))
        {
            position.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = round.Id });
            position.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = player.Id });
            await position.ExecuteNonQueryAsync(Ct);
        }

        var closing = world.Store.CloseAsync(lease, round.Id, Shown(1_000_000, (Crab, 501, "anna", 10_000)), Ct);
        await WaitUntilAsync(db, "SELECT count(*) FROM pg_stat_activity WHERE wait_event_type = 'Lock' AND query LIKE '%FOR UPDATE OF r%'");
        Assert.False(closing.IsCompleted);
        await inFlight.CommitAsync(Ct);

        var closed = await closing.WaitAsync(TimeSpan.FromSeconds(30), Ct);
        Assert.Equal((true, JackpotPopStatus.Cancelled), (closed.Closed, closed.Jackpot!.Status));
        Assert.Equal($"Ván #{round.Gn} có người thật vào cược sau lệnh nổ — lệnh nổ bị huỷ, không tác dụng.", closed.Jackpot.Reason);
        Assert.Equal(DeerDeerFish, (await world.Store.ReadRoundAsync(round.Id, Ct))!.Dice);
    }

    [Fact]
    public async Task An_ask_an_earlier_close_left_undecided_is_cancelled_by_the_next_close_and_without_a_jackpot_the_close_is_plain()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await BauCuaWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await BettingWithReelsAsync(world, lease, DeerDeerFish, FishGourd);
        var asked = await Asker(db).AskAsync(16, Crab, "owner", null, Ct);
        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(22), Ct);

        // The jackpot part failed (or was off): the plain close — the ask stays asked, the pool untouched.
        var plain = await world.Store.CloseAsync(lease, round.Id, null, Ct);
        Assert.Equal((true, (JackpotPop?)null), (plain.Closed, plain.Jackpot));
        var store = new JackpotStore(db.App);
        Assert.Equal(JackpotPopStatus.Asked, (await store.ReadPopAsync(asked.Pop!.Id, Ct))!.Status);

        var next = await NextBettingAsync(world, lease, round);
        await world.ShiftAsync(next.Id, TimeSpan.FromSeconds(22), Ct);
        var closed = await world.Store.CloseAsync(lease, next.Id, JackpotClose.Nothing, Ct);
        Assert.Null(closed.Jackpot);
        var swept = (await store.ReadPopAsync(asked.Pop.Id, Ct))!;
        Assert.Equal(JackpotPopStatus.Cancelled, swept.Status);
        Assert.Equal($"Ván #{round.Gn} không khoá cược theo lệ (hoàn tiền hoặc lỗi) — lệnh nổ bị huỷ.", swept.Reason);
        Assert.Equal(next.Id, (await store.ReadPoolAsync(16, Ct))!.LastRoundId);
    }

    [Fact]
    public async Task A_round_adds_once_never_past_the_cap_and_the_history_is_the_pops_newest_first()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await BauCuaWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        await using (var near = db.Admin.CreateCommand("UPDATE game.jackpot_pool SET amount = 199990000 WHERE game_id = 16"))
        {
            await near.ExecuteNonQueryAsync(Ct);
        }

        var first = await BettingWithReelsAsync(world, lease, DeerDeerFish, FishGourd);
        await Asker(db).AskAsync(16, Deer, "owner", null, Ct);
        await world.ShiftAsync(first.Id, TimeSpan.FromSeconds(22), Ct);
        var popped = await world.Store.CloseAsync(lease, first.Id, Shown(10_000_000, (Deer, 9, "em", 1_000)), Ct);
        Assert.Equal(200_000_000, popped.Jackpot!.Amount);

        var second = await NextBettingAsync(world, lease, first);
        await Asker(db).AskAsync(16, Fish, "owner", null, Ct);
        await world.ShiftAsync(second.Id, TimeSpan.FromSeconds(22), Ct);
        var again = await world.Store.CloseAsync(lease, second.Id, Shown(1_000_000, (Fish, 9, "em", 2_000), (Fish, 10, "gia", 2_000)), Ct);
        Assert.Equal(40_065_000, again.Jackpot!.Amount);

        var (items, count) = await new JackpotStore(db.App).ReadHistoryAsync(16, 5, 0, Ct);
        Assert.Equal(2, count);
        Assert.Equal([again.Jackpot.Id, popped.Jackpot.Id], items.Select(item => item.Pop.Id));
        Assert.Equal([new JackpotShare(9, "em", 2_000, 20_032_500), new JackpotShare(10, "gia", 2_000, 20_032_500)], items[0].Winners);
        var (page2, _) = await new JackpotStore(db.App).ReadHistoryAsync(16, 5, 1, Ct);
        Assert.Equal([popped.Jackpot.Id], page2.Select(item => item.Pop.Id));
    }

    // ---- No result changes but that one way ----

    [Fact]
    public async Task No_result_ever_changes_but_a_popped_asks_pattern_laid_by_the_close_of_a_round_without_any_position()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await BauCuaWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await BettingWithReelsAsync(world, lease, DeerDeerFish, FishGourd);
        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(22), Ct);

        // No popped ask: nothing may be laid, at the close or after.
        await AssertRefusedAsync(db, round.Id, "status = 2, closed_at = clock_timestamp(), die1 = 4, die2 = 4, die3 = 4, reel1 = 4, reel2 = 4");

        // A popped ask (as the core writes it) for Crab: only exactly Crab's pattern, only at the close.
        await PoppedAsync(db, round, Crab, [Crab, Crab, Crab, Crab, Crab]);
        await AssertRefusedAsync(db, round.Id, "status = 2, closed_at = clock_timestamp(), die1 = 3, die2 = 3, die3 = 3, reel1 = 3, reel2 = 3");
        await AssertRefusedAsync(db, round.Id, "status = 2, closed_at = clock_timestamp(), die1 = 4, die2 = 4, die3 = 4, reel1 = 4, reel2 = 1");
        await AssertRefusedAsync(db, round.Id, "status = 2, closed_at = clock_timestamp(), die1 = 4, die2 = 4, die3 = 4");
        await AssertRefusedAsync(db, round.Id, "die1 = 4, die2 = 4, die3 = 4, reel1 = 4, reel2 = 4");
        await ExecuteAsAppAsync(db, $"UPDATE game.baucua_round SET status = 2, closed_at = clock_timestamp(), die1 = 4, die2 = 4, die3 = 4, reel1 = 4, reel2 = 4 WHERE id = {round.Id}");
        Assert.Equal(new Dice(Animal.Crab, Animal.Crab, Animal.Crab), (await world.Store.ReadRoundAsync(round.Id, Ct))!.Dice);

        // Closed: never again, not even its own pattern.
        await AssertRefusedAsync(db, round.Id, "status = 3, settled_at = clock_timestamp(), die1 = 0, die2 = 0, die3 = 0, reel1 = 0, reel2 = 0");

        // A popped ask whose recorded results are not the result laid (three dice recorded, five laid): never.
        var other = await NextBettingAsync(world, lease, round);
        await world.ShiftAsync(other.Id, TimeSpan.FromSeconds(22), Ct);
        await PoppedAsync(db, other, Crab, [Crab, Crab, Crab]);
        await AssertRefusedAsync(db, other.Id, "status = 2, closed_at = clock_timestamp(), die1 = 4, die2 = 4, die3 = 4, reel1 = 4, reel2 = 4");
        await ExecuteAsAppAsync(db, $"UPDATE game.baucua_round SET status = 2, closed_at = clock_timestamp() WHERE id = {other.Id}");

        // Closed with its drawn result: never laid afterwards, even a popped ask's own pattern at its settlement.
        var late = await NextBettingAsync(world, lease, other);
        await world.ShiftAsync(late.Id, TimeSpan.FromSeconds(22), Ct);
        await ExecuteAsAppAsync(db, $"UPDATE game.baucua_round SET status = 2, closed_at = clock_timestamp() WHERE id = {late.Id}");
        await PoppedAsync(db, late, Crab, [Crab, Crab, Crab, Crab, Crab]);
        await AssertRefusedAsync(db, late.Id, "status = 3, settled_at = clock_timestamp(), die1 = 4, die2 = 4, die3 = 4, reel1 = 4, reel2 = 4");

        // A round with a position: never, a popped ask or not.
        var next = await NextBettingAsync(world, lease, late);
        var player = await world.Players.PlayerAsync(100_000, Ct);
        await world.BetAsync(next.Id, Ct, BauCuaWorld.Request(player, 1, (Crab, 1_000)));
        await world.ShiftAsync(next.Id, TimeSpan.FromSeconds(22), Ct);
        await PoppedAsync(db, next, Crab, [Crab, Crab, Crab, Crab, Crab]);
        await AssertRefusedAsync(db, next.Id, "status = 2, closed_at = clock_timestamp(), die1 = 4, die2 = 4, die3 = 4, reel1 = 4, reel2 = 4");
    }

    [Fact]
    public async Task The_runtime_role_neither_makes_a_pool_nor_changes_its_seed_rate_or_cap()
    {
        await using var db = await fixture.CreateDatabaseAsync();

        await AssertDeniedAsync(db, "INSERT INTO game.jackpot_pool (game_id, amount, seed, contribution_bps, updated_at) VALUES (99, 1, 1, 0, now())");
        await AssertDeniedAsync(db, "UPDATE game.jackpot_pool SET seed = 1 WHERE game_id = 16");
        await AssertDeniedAsync(db, "UPDATE game.jackpot_pool SET contribution_bps = 10000 WHERE game_id = 16");
        await AssertDeniedAsync(db, "UPDATE game.jackpot_pool SET cap = NULL WHERE game_id = 16");
        await AssertDeniedAsync(db, "DELETE FROM game.jackpot_pop");
        await AssertDeniedAsync(db, "DELETE FROM game.jackpot_share");
    }

    // ---- Helpers ----

    private static BauCuaJackpotAsker Asker(TestDatabase db) => new(db.App, [16, 12]);

    private static JackpotClose Shown(long virtualStake, params (int Gate, long Id, string Name, long Amount)[] stakes) =>
        new(virtualStake, stakes.GroupBy(stake => stake.Gate).ToDictionary(gate => gate.Key, gate => (IReadOnlyList<JackpotStake>)[.. gate.Select(stake => new JackpotStake(stake.Id, stake.Name, stake.Amount))]));

    private static async Task<BauCuaRoundRecord> BettingWithReelsAsync(BauCuaWorld world, BauCuaLease lease, Dice dice, BauCuaReels reels)
    {
        var round = await world.Store.OpenAsync(lease, BauCuaWorld.Schedule, BauCuaWorld.MinimumStake, dice, reels, Ct)
            ?? throw new InvalidOperationException("The round did not open.");
        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(2), Ct);
        return round;
    }

    // Closes the round plainly, settles it, and opens the next past the end of the last.
    private static async Task<BauCuaRoundRecord> CloseAndNextAsync(BauCuaWorld world, BauCuaLease lease, BauCuaRoundRecord round)
    {
        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(22), Ct);
        Assert.True(await world.Store.CloseAsync(lease, round.Id, Ct));
        return await NextBettingAsync(world, lease, round);
    }

    private static async Task<BauCuaRoundRecord> NextBettingAsync(BauCuaWorld world, BauCuaLease lease, BauCuaRoundRecord round)
    {
        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(60), Ct);
        Assert.True(await world.Store.SettleAsync(lease, round.Id, Ct));
        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(60), Ct);
        return await BettingWithReelsAsync(world, lease, DeerDeerFish, FishGourd);
    }

    // A popped ask as the core writes it, for a test that lays results by hand.
    private static async Task PoppedAsync(TestDatabase db, BauCuaRoundRecord round, int gate, short[] results)
    {
        await using var command = db.Admin.CreateCommand(
            """
            INSERT INTO game.jackpot_pop (game_id, round_id, gn, gate, asked_at, asked_by, status, decided_at, amount, results)
            VALUES (16, $1, $2, $3, now(), 'owner', 2, now(), 40000000, $4)
            """);
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = round.Id });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = round.Gn });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = (short)gate });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Smallint, Value = results });
        await command.ExecuteNonQueryAsync(Ct);
    }

    private static async Task AssertRefusedAsync(TestDatabase db, long roundId, string set)
    {
        var refused = await Assert.ThrowsAsync<PostgresException>(() => ExecuteAsAppAsync(db, $"UPDATE game.baucua_round SET {set} WHERE id = {roundId}"));
        Assert.True(refused.SqlState is "GAM01" or "GAM02", refused.SqlState);
    }

    private static async Task AssertDeniedAsync(TestDatabase db, string sql)
    {
        var denied = await Assert.ThrowsAsync<PostgresException>(() => ExecuteAsAppAsync(db, sql));
        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, denied.SqlState);
    }

    private static async Task ExecuteAsAppAsync(TestDatabase db, string sql)
    {
        await using var command = db.App.CreateCommand(sql);
        await command.ExecuteNonQueryAsync(Ct);
    }

    private static async Task WaitUntilAsync(TestDatabase db, string countSql)
    {
        var until = DateTime.UtcNow + TimeSpan.FromSeconds(20);
        while (await db.ScalarAsync<long>(countSql) == 0)
        {
            Assert.True(DateTime.UtcNow < until, "the close never waited for the batch");
            await Task.Delay(50, Ct);
        }
    }
}
