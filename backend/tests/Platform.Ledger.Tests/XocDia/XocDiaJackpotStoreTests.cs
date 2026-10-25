using Npgsql;
using NpgsqlTypes;
using Platform.Infrastructure.Games.Jackpot;
using Platform.Infrastructure.Games.XocDia;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.XocDia;

/// <summary>
/// Tứ Linh's jackpot in the database (V031, docs/THIET-KE-HU.md model A — LAB ONLY), through the runtime role: the pool at
/// its seed, a round counted in once — its wallets' positions and the virtual table's stake, half the 1% rake — an ask of the
/// jackpot room's open round, cancelled when an account with a wallet bet in it (at the ask, or by the close), popped
/// otherwise — the pool shared to the names on the gate to the coin and back to its seed — and never past 2^53 − 1. Expected
/// amounts are worked out by hand.
/// </summary>
public sealed class XocDiaJackpotStoreTests(PostgresFixture fixture)
{
    private const int Even = 2;
    private const int Odd = 5;
    private const long Seed = 50_000_000;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_pool_starts_at_its_seed_and_a_round_of_the_room_adds_half_its_rake()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await XocDiaWorld.CreateAsync(db, Ct);
        var jackpots = new JackpotStore(db.App);
        var asker = new XocDiaJackpotAsker(db.App);
        var pool = await jackpots.ReadPoolAsync(XocDiaJackpotRoom.GameId, Ct);
        Assert.Equal((Seed, Seed, 50, (long?)null, 0L), (pool!.Amount, pool.Seed, pool.ContributionBasisPoints, pool.Cap, pool.LastRoundId));

        var player = await world.Players.PlayerAsync(1_000_000, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, XocDiaWorld.HoangKimLong, XocDiaWorld.Draw(XocDiaWorld.CoinsWithWhiteCount(0)), Ct);
        await world.BetAsync(round.Id, Ct, XocDiaWorld.Request(player, (Even, 10_000)));
        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(25), Ct);

        // 10,000 of a wallet and 1,990,000 of the virtual table: 2,000,000 × 50 / 10,000 = 10,000.
        Assert.True(await world.Store.CloseAsync(lease, round.Id, Close(1_990_000), Faces, Ct));
        pool = await jackpots.ReadPoolAsync(XocDiaJackpotRoom.GameId, Ct);
        Assert.Equal((Seed + 10_000, round.Id), (pool!.Amount, pool.LastRoundId));

        // Another room's round adds nothing: its close is the plain one.
        var other = await world.BettingAsync(lease, XocDiaWorld.HoaChuTuoc, XocDiaWorld.Draw(XocDiaWorld.CoinsWithWhiteCount(1)), Ct);
        await world.ShiftAsync(other.Id, TimeSpan.FromSeconds(25), Ct);
        Assert.True(await world.Store.CloseAsync(lease, other.Id, Ct));
        Assert.Equal(Seed + 10_000, (await jackpots.ReadPoolAsync(XocDiaJackpotRoom.GameId, Ct))!.Amount);
    }

    [Fact]
    public async Task An_ask_of_a_round_no_wallet_bet_in_pops_it_to_the_names_on_its_gate_and_the_pool_goes_back_to_its_seed()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await XocDiaWorld.CreateAsync(db, Ct);
        var jackpots = new JackpotStore(db.App);
        var asker = new XocDiaJackpotAsker(db.App);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, XocDiaWorld.HoangKimLong, XocDiaWorld.Draw(XocDiaWorld.CoinsWithWhiteCount(0)), Ct);

        var asked = await asker.AskAsync(XocDiaJackpotRoom.GameId, Even, "owner", "a test", Ct);
        Assert.True(asked.Stands);
        Assert.Null(asked.Refusal);
        Assert.Equal((round.Id, round.Gn, Even), (asked.Pop!.RoundId, asked.Pop.Gn, asked.Pop.Gate));

        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(25), Ct);
        // 2,000,000 staked: the pool is 50,010,000 at the close, and pops whole — A 3/4 of it, B 1/4.
        Assert.True(await world.Store.CloseAsync(lease, round.Id, Close(2_000_000, (Even, [(7_001, "A", 300_000), (7_002, "B", 100_000)]), (Odd, [(7_003, "C", 50_000)])), Faces, Ct));

        var popped = await jackpots.ReadPoppedAsync(XocDiaJackpotRoom.GameId, round.Id, Ct);
        Assert.Equal((JackpotPopStatus.Popped, 50_010_000L, Even), (popped!.Status, popped.Amount!.Value, popped.Gate));
        Assert.NotNull(popped.DecidedAt);
        Assert.Equal([6, 6, 6, 6], popped.Results!);
        var shares = await jackpots.ReadSharesAsync(popped.Id, 100, Ct);
        Assert.Equal([(7_001L, "A", 300_000L, 37_507_500L), (7_002L, "B", 100_000L, 12_502_500L)], shares.Select(share => (share.PlayerId, share.DisplayName, share.Stake, share.Won)));
        Assert.Equal(Seed, (await jackpots.ReadPoolAsync(XocDiaJackpotRoom.GameId, Ct))!.Amount);

        var (items, count) = await jackpots.ReadHistoryAsync(XocDiaJackpotRoom.GameId, 5, 0, Ct);
        Assert.Equal(1, count);
        Assert.Equal(popped.Id, Assert.Single(items).Pop.Id);
        Assert.Equal(2, items[0].Winners.Count);

        // No ledger account, no transaction: the jackpot is a number.
        Assert.Equal(0L, await db.ScalarAsync<long>($"SELECT count(*) FROM game.xocdia_round_player WHERE round_id = {round.Id}"));
    }

    [Fact]
    public async Task An_ask_of_a_round_a_wallet_already_bet_in_is_cancelled_at_once_with_its_reason()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await XocDiaWorld.CreateAsync(db, Ct);
        var jackpots = new JackpotStore(db.App);
        var asker = new XocDiaJackpotAsker(db.App);
        var player = await world.Players.PlayerAsync(1_000_000, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, XocDiaWorld.HoangKimLong, XocDiaWorld.Draw(XocDiaWorld.CoinsWithWhiteCount(0)), Ct);
        await world.BetAsync(round.Id, Ct, XocDiaWorld.Request(player, (Odd, 1_000)));

        var asked = await asker.AskAsync(XocDiaJackpotRoom.GameId, Even, "owner", null, Ct);

        Assert.False(asked.Stands);
        Assert.Contains("người thật", asked.Refusal, StringComparison.Ordinal);
        Assert.Equal((JackpotPopStatus.Cancelled, asked.Refusal), (asked.Pop!.Status, asked.Pop.Reason));

        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(25), Ct);
        Assert.True(await world.Store.CloseAsync(lease, round.Id, Close(999_000, (Even, [(7_001, "A", 300_000)])), Faces, Ct));
        Assert.Null(await jackpots.ReadPoppedAsync(XocDiaJackpotRoom.GameId, round.Id, Ct));
        // 1,000,000 × 50 / 10,000 = 5,000 in, nothing out.
        Assert.Equal(Seed + 5_000, (await jackpots.ReadPoolAsync(XocDiaJackpotRoom.GameId, Ct))!.Amount);
    }

    [Fact]
    public async Task A_wallet_that_bets_after_the_ask_cancels_it_at_the_close_and_the_pool_keeps_growing()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await XocDiaWorld.CreateAsync(db, Ct);
        var jackpots = new JackpotStore(db.App);
        var asker = new XocDiaJackpotAsker(db.App);
        var player = await world.Players.PlayerAsync(1_000_000, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, XocDiaWorld.HoangKimLong, XocDiaWorld.Draw(XocDiaWorld.CoinsWithWhiteCount(0)), Ct);
        var asked = await asker.AskAsync(XocDiaJackpotRoom.GameId, Even, "owner", null, Ct);
        Assert.True(asked.Stands);

        await world.BetAsync(round.Id, Ct, XocDiaWorld.Request(player, (Odd, 2_000)));
        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(25), Ct);
        Assert.True(await world.Store.CloseAsync(lease, round.Id, Close(998_000, (Even, [(7_001, "A", 300_000)])), Faces, Ct));

        var decided = await jackpots.ReadPopAsync(asked.Pop!.Id, Ct);
        Assert.Equal(JackpotPopStatus.Cancelled, decided!.Status);
        Assert.Contains("người thật", decided.Reason, StringComparison.Ordinal);
        Assert.Equal(Seed + 5_000, (await jackpots.ReadPoolAsync(XocDiaJackpotRoom.GameId, Ct))!.Amount);
        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM game.jackpot_share"));
    }

    [Fact]
    public async Task No_ask_stands_without_a_round_open_and_a_round_takes_one_ask()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await XocDiaWorld.CreateAsync(db, Ct);
        var jackpots = new JackpotStore(db.App);
        var asker = new XocDiaJackpotAsker(db.App);

        var none = await asker.AskAsync(XocDiaJackpotRoom.GameId, Even, "owner", null, Ct);
        Assert.Null(none.Pop);
        Assert.Contains("không có ván", none.Refusal, StringComparison.Ordinal);

        var lease = await world.LeaseAsync(cancellationToken: Ct);
        await world.BettingAsync(lease, XocDiaWorld.HoangKimLong, XocDiaWorld.Draw(XocDiaWorld.CoinsWithWhiteCount(0)), Ct);
        Assert.True((await asker.AskAsync(XocDiaJackpotRoom.GameId, Even, "owner", null, Ct)).Stands);
        var second = await asker.AskAsync(XocDiaJackpotRoom.GameId, Odd, "owner", null, Ct);
        Assert.Null(second.Pop);
        Assert.Contains("đã có lệnh nổ", second.Refusal, StringComparison.Ordinal);
        Assert.Equal(1L, await db.ScalarAsync<long>("SELECT count(*) FROM game.jackpot_pop"));

        // A gate the room has not: never asked.
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => asker.AskAsync(XocDiaJackpotRoom.GameId, 6, "owner", null, Ct));
    }

    [Fact]
    public async Task An_ask_nobody_of_the_table_bet_the_gate_of_is_cancelled()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await XocDiaWorld.CreateAsync(db, Ct);
        var jackpots = new JackpotStore(db.App);
        var asker = new XocDiaJackpotAsker(db.App);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, XocDiaWorld.HoangKimLong, XocDiaWorld.Draw(XocDiaWorld.CoinsWithWhiteCount(0)), Ct);
        var asked = await asker.AskAsync(XocDiaJackpotRoom.GameId, Even, "owner", null, Ct);

        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(25), Ct);
        Assert.True(await world.Store.CloseAsync(lease, round.Id, Close(500_000, (Odd, [(7_003, "C", 500_000)])), Faces, Ct));

        var decided = await jackpots.ReadPopAsync(asked.Pop!.Id, Ct);
        Assert.Equal(JackpotPopStatus.Cancelled, decided!.Status);
        Assert.Contains("không có ai cược cửa nổ", decided.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_ask_a_close_could_not_decide_is_cancelled_at_the_rooms_next_close()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await XocDiaWorld.CreateAsync(db, Ct);
        var jackpots = new JackpotStore(db.App);
        var asker = new XocDiaJackpotAsker(db.App);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var first = await world.BettingAsync(lease, XocDiaWorld.HoangKimLong, XocDiaWorld.Draw(XocDiaWorld.CoinsWithWhiteCount(0)), Ct);
        var asked = await asker.AskAsync(XocDiaJackpotRoom.GameId, Even, "owner", null, Ct);

        // Closed without the jackpot's part (the driver's fallback): the ask stays asked.
        await world.ShiftAsync(first.Id, TimeSpan.FromSeconds(40), Ct);
        Assert.True(await world.Store.CloseAsync(lease, first.Id, Ct));
        Assert.True(await world.Store.SettleAsync(lease, first.Id, Ct));
        Assert.Equal(JackpotPopStatus.Asked, (await jackpots.ReadPopAsync(asked.Pop!.Id, Ct))!.Status);

        var second = await world.BettingAsync(lease, XocDiaWorld.HoangKimLong, XocDiaWorld.Draw(XocDiaWorld.CoinsWithWhiteCount(1)), Ct);
        await world.ShiftAsync(second.Id, TimeSpan.FromSeconds(25), Ct);
        Assert.True(await world.Store.CloseAsync(lease, second.Id, Close(0), Faces, Ct));

        var decided = await jackpots.ReadPopAsync(asked.Pop.Id, Ct);
        Assert.Equal(JackpotPopStatus.Cancelled, decided!.Status);
        Assert.Contains("không khoá cược theo lệ", decided.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_pool_never_grows_past_two_to_the_53_less_one()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await XocDiaWorld.CreateAsync(db, Ct);
        var jackpots = new JackpotStore(db.App);
        var asker = new XocDiaJackpotAsker(db.App);
        await using (var near = db.Admin.CreateCommand($"UPDATE game.jackpot_pool SET amount = {JackpotStore.MostAmount - 3} WHERE game_id = 14"))
        {
            await near.ExecuteNonQueryAsync(Ct);
        }

        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, XocDiaWorld.HoangKimLong, XocDiaWorld.Draw(XocDiaWorld.CoinsWithWhiteCount(0)), Ct);
        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(25), Ct);
        Assert.True(await world.Store.CloseAsync(lease, round.Id, Close(JackpotStore.MostAmount), Faces, Ct));

        Assert.Equal(JackpotStore.MostAmount, (await jackpots.ReadPoolAsync(XocDiaJackpotRoom.GameId, Ct))!.Amount);
    }

    /// <summary>
    /// The database's own guard of a pop (V033, the lead's guard 2): written straight in SQL, past every store, a pop of game 14
    /// is refused (GAM02) on another room's round, on a round still open, as anything but four of its gate's face, and on a round
    /// a wallet bet in — inserted popped or turned popped alike; Hoàng Kim Long's closed round no wallet bet in, as its pattern,
    /// passes.
    /// </summary>
    [Fact]
    public async Task The_database_refuses_a_pop_on_another_room_an_open_round_a_round_with_a_wallet_or_another_pattern()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await XocDiaWorld.CreateAsync(db, Ct);
        var player = await world.Players.PlayerAsync(1_000_000, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        short[] chan = [6, 6, 6, 6];

        // Another room's closed round, nobody in it: not the jackpot room.
        var other = await world.BettingAsync(lease, XocDiaWorld.HoaChuTuoc, XocDiaWorld.Draw(XocDiaWorld.CoinsWithWhiteCount(1)), Ct);
        await world.ShiftAsync(other.Id, TimeSpan.FromSeconds(25), Ct);
        Assert.True(await world.Store.CloseAsync(lease, other.Id, Ct));
        await RefusedAsync(PopRowAsync(db, await AskedRowAsync(db, other), chan));

        // Hoàng Kim Long's round still open: not closed.
        var open = await world.BettingAsync(lease, XocDiaWorld.HoangKimLong, XocDiaWorld.Draw(XocDiaWorld.CoinsWithWhiteCount(1)), Ct);
        var asked = await AskedRowAsync(db, open);
        await RefusedAsync(PopRowAsync(db, asked, chan));

        // Closed, nobody in it: only four of Chẵn's face pops it.
        await world.ShiftAsync(open.Id, TimeSpan.FromSeconds(25), Ct);
        Assert.True(await world.Store.CloseAsync(lease, open.Id, Ct));
        await RefusedAsync(PopRowAsync(db, asked, [6, 6, 6, 1]));
        await RefusedAsync(PopRowAsync(db, asked, [1, 1, 1, 1]));
        await PopRowAsync(db, asked, chan);

        // The next round, a wallet in it: neither turned popped nor inserted popped.
        await world.ShiftAsync(open.Id, TimeSpan.FromSeconds(20), Ct);
        Assert.True(await world.Store.SettleAsync(lease, open.Id, Ct));
        var bet = await world.BettingAsync(lease, XocDiaWorld.HoangKimLong, XocDiaWorld.Draw(XocDiaWorld.CoinsWithWhiteCount(1)), Ct);
        await world.BetAsync(bet.Id, Ct, XocDiaWorld.Request(player, (Odd, 1_000)));
        await world.ShiftAsync(bet.Id, TimeSpan.FromSeconds(25), Ct);
        Assert.True(await world.Store.CloseAsync(lease, bet.Id, Ct));
        await RefusedAsync(PopRowAsync(db, await AskedRowAsync(db, bet), chan));
        await RefusedAsync(InsertPoppedAsync(db, bet, chan));
        Assert.Equal(1L, await db.ScalarAsync<long>("SELECT count(*) FROM game.jackpot_pop WHERE status = 2"));
    }

    // An asked row of the round's game, written as the owner: what a pop is turned from.
    private static async Task<long> AskedRowAsync(TestDatabase db, XocDiaRoundRecord round)
    {
        await using var command = db.Admin.CreateCommand(
            $"INSERT INTO game.jackpot_pop (game_id, round_id, gn, gate, asked_at, asked_by, status) VALUES (14, {round.Id}, {round.Gn}, {Even}, now(), 'sql', 1) RETURNING id");
        return (long)(await command.ExecuteScalarAsync(Ct))!;
    }

    private static async Task PopRowAsync(TestDatabase db, long popId, short[] results)
    {
        await using var command = db.Admin.CreateCommand("UPDATE game.jackpot_pop SET status = 2, decided_at = now(), amount = 1000, results = $2 WHERE id = $1");
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = popId });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Smallint, Value = results });
        await command.ExecuteNonQueryAsync(Ct);
    }

    private static async Task InsertPoppedAsync(TestDatabase db, XocDiaRoundRecord round, short[] results)
    {
        await using var command = db.Admin.CreateCommand(
            $"INSERT INTO game.jackpot_pop (game_id, round_id, gn, gate, asked_at, asked_by, status, decided_at, amount, results) VALUES (14, {round.Id}, {round.Gn}, {Even}, now(), 'sql', 2, now(), 1000, $1)");
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Smallint, Value = results });
        await command.ExecuteNonQueryAsync(Ct);
    }

    private static async Task RefusedAsync(Task statement) =>
        Assert.Equal("GAM02", (await Assert.ThrowsAsync<PostgresException>(() => statement)).SqlState);

    // The face of each gate, and what a pop on a gate shows: four of its face (Tứ Linh's rule, XocDiaTuLinhJackpot.ResultsOf).
    private static readonly int[] FaceOfGate = [2, 5, 6, 3, 4, 1];

    private static IReadOnlyList<int> Faces(int gate) => [.. Enumerable.Repeat(FaceOfGate[gate], 4)];

    // What the virtual table staked, and its names on each gate.
    private static JackpotClose Close(long staked, params (int Gate, (long Id, string Name, long Amount)[] Names)[] gates) =>
        new(staked, gates.ToDictionary(gate => gate.Gate, gate => (IReadOnlyList<JackpotStake>)[.. gate.Names.Select(name => new JackpotStake(name.Id, name.Name, name.Amount))]));
}
