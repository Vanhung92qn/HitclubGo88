using System.Globalization;
using Games.Slots;
using Games.Slots.Cc30;
using Games.Slots.LocMaNhuY;
using Platform.Infrastructure.Games.Slots.Cc30;
using Platform.Infrastructure.Ledger;
using Platform.Ledger.Tests.Correctness;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.Cc30Slot;

/// <summary>
/// Lộc Mã Như Ý through the family's session store (docs/THIET-KE-LOC-MA-NHU-Y.md §3, step D), on real PostgreSQL as the runtime role: each
/// bet level's board — its Horses, which walk from one paid spin to the next — is read in the paid spin's transaction and written with it,
/// in its transaction; the free game leaves it as the paid spin left it; paid spins sent at once walk one board in turn; killed anywhere,
/// the board and the money go or stay together; the eighth leaving Horse pops the level's GRAND.
/// </summary>
public sealed class LocMaNhuYSessionStoreTests(PostgresFixture fixture)
{
    private const long Funds = 1_000_000_000;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public static TheoryData<LedgerFaultPoint> EveryFaultPoint => new(Enum.GetValues<LedgerFaultPoint>());

    // Reels 2 to 5 Horses — a Jade on reel 3 — and the Drum: the next spin walks them two reels, the Bronze of reel 2 leaves.
    private static readonly LocMaNhuYBoard Herd = new(
        [
            LocMaNhuYSymbol.Ace, LocMaNhuYSymbol.King, LocMaNhuYSymbol.Queen,
            LocMaNhuYSymbol.BronzeHorse, LocMaNhuYSymbol.BronzeHorse, LocMaNhuYSymbol.BronzeHorse,
            LocMaNhuYSymbol.JadeHorse, LocMaNhuYSymbol.JadeHorse, LocMaNhuYSymbol.JadeHorse,
            LocMaNhuYSymbol.BronzeHorse, LocMaNhuYSymbol.BronzeHorse, LocMaNhuYSymbol.BronzeHorse,
            LocMaNhuYSymbol.BronzeHorse, LocMaNhuYSymbol.BronzeHorse, LocMaNhuYSymbol.BronzeHorse,
        ],
        LocMaNhuYBonus.Drum,
        LocMaNhuYBonus.Empty);

    [Fact]
    public async Task Each_paid_spin_carries_its_levels_board_in_its_transaction_and_the_free_game_leaves_it_as_it_was()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await Cc30SlotWorld.CreateAsync(db, Ct, gameId: LocMaNhuYGame.Gid);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        long paid = 0;
        long bets = 0;
        var freeGames = 0;
        for (var spin = 0; spin < 30; spin++)
        {
            var level = spin % 3 == 2 ? 10 : 1;
            var bet = LocMaNhuYGame.Ladder.At(level, 0)!.Value;
            if (spin % 10 == 4)
            {
                await world.OrderAsync(player, LocMaNhuYOrders.FreeGame, null);
            }

            var before = await CarriesAsync(db, player.Id);
            var played = await world.SpinAsync(player, bet.Id, Ct);
            var shown = LocMaNhuYGame.ReadShown(played.Shown);
            var after = await CarriesAsync(db, player.Id);
            bets += bet.TotalBet;
            paid += played.Paid;

            // The level's row is the board the spin left; the other level's row is as it was.
            Assert.Equal(LocMaNhuYGame.Write(shown.Play.Board), Canonical(after.Of(level)));
            Assert.Equal(Canonical(before.Of(11 - level)), Canonical(after.Of(11 - level)));
            if (!played.Finished)
            {
                freeGames++;
                var steps = await world.PlayOutAsync(player, 0, Ct);
                paid += steps.Sum(step => step.Paid);
                Assert.True(steps[^1].Finished);
                Assert.Equal(LocMaNhuYGame.Write(shown.Play.Board), Canonical((await CarriesAsync(db, player.Id)).Of(level)));
            }
        }

        Assert.True(freeGames >= 3, $"{freeGames} free games: the test saw too few.");
        Assert.Equal(2L, await db.ScalarAsync<long>($"SELECT count(*) FROM game.cc30_slot_carry WHERE player_id = {player.Id} AND game_id = {LocMaNhuYGame.Gid}"));
        Assert.Equal(Funds - bets + paid + await PopsAsync(db), await world.BalanceAsync(player.Main, Ct));
        Assert.True(await world.AssertBooksBalanceAsync() >= 30);
    }

    [Fact]
    public async Task Paid_spins_sent_at_once_walk_the_levels_board_one_after_another()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await Cc30SlotWorld.CreateAsync(db, Ct, gameId: LocMaNhuYGame.Gid);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        await world.AutoLoseAsync(PayRates.Scale);
        await SeedAsync(db, player.Id, 7, Herd);

        var results = await Task.WhenAll(Enumerable.Range(0, 12).Select(_ => Task.Run(() => world.SpinAsync(player, "70", Ct))));
        Assert.Equal(12, results.Select(result => result.SessionId).Distinct().Count());

        // In the order they committed (a session's id is taken before its transaction; its paid step's row is written under the account's
        // lock), each walked the board the one before left: no spin read a board another had moved on.
        var committed = (await db.ScalarAsync<string>(
                $"SELECT string_agg(session_id::text, ',' ORDER BY created_at) FROM game.cc30_slot_step WHERE player_id = {player.Id} AND version = 1"))
            .Split(',').Select(id => long.Parse(id, CultureInfo.InvariantCulture)).ToList();
        var board = Herd;
        foreach (var played in results.OrderBy(result => committed.IndexOf(result.SessionId)))
        {
            var play = LocMaNhuYGame.ReadShown(played.Shown).Play;
            var stays = new LocMaNhuYSymbol?[LocMaNhuYSymbols.Columns];
            var step = board.Left == LocMaNhuYBonus.Firework ? 0 : board.Left == LocMaNhuYBonus.Drum ? 2 : 1;
            foreach (var (horse, column) in LocMaNhuYSymbols.HorsesOf(board.Matrix).Select((horse, column) => (horse, column)))
            {
                if (horse is { } kind && column >= step)
                {
                    stays[column - step] = kind;
                }
            }

            Assert.Equal(stays, LocMaNhuYSymbols.HorsesOf(play.Before ?? play.Matrix));
            board = play.Board;
        }

        Assert.Equal(LocMaNhuYGame.Write(board), Canonical((await CarriesAsync(db, player.Id)).Of(7)));
        Assert.True(await world.AssertBooksBalanceAsync() >= 12);
    }

    [Theory]
    [MemberData(nameof(EveryFaultPoint))]
    public async Task A_paid_spin_killed_anywhere_moves_its_board_with_its_money_and_once(LedgerFaultPoint point)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await Cc30SlotWorld.CreateAsync(db, Ct, gameId: LocMaNhuYGame.Gid);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        await SeedAsync(db, player.Id, 10, Herd);
        var funds = await world.BalanceAsync(player.Main, Ct);

        var order = await world.SpinOrderAsync(player, "a0", Ct);
        var fault = new OneShotFault(point, async (connection, ct) => await Backends.TerminateAsync(db.Admin, connection.ProcessID, ct));
        db.Ledger.FaultInjector = fault.InjectAsync;
        Cc30SlotResult? first = null;
        try
        {
            first = await world.Store.SpinAsync(order, Ct);
        }
        catch (Exception ex) when (ex is not Xunit.Sdk.XunitException)
        {
            // Killed: neither its money nor its board moved.
            Assert.Equal(funds, await world.BalanceAsync(player.Main, Ct));
            Assert.Equal(LocMaNhuYGame.Write(Herd), Canonical((await CarriesAsync(db, player.Id)).Of(10)));
        }

        Assert.True(fault.Fired, $"The ledger never reached {point}.");
        db.Ledger.FaultInjector = null;
        var played = (first ?? await world.Store.SpinAsync(order, Ct)).Played!;
        var play = LocMaNhuYGame.ReadShown(played.Shown).Play;

        // Applied once: the Drum walked the Herd two reels from where it stood — whatever attempt applied it: the Bronze Horse of reel 2
        // left, the Jade one stands on reel 1 — and the row is its board.
        Assert.Equal([LocMaNhuYSymbol.BronzeHorse], play.Gone);
        Assert.Equal([LocMaNhuYSymbol.JadeHorse, LocMaNhuYSymbol.BronzeHorse, LocMaNhuYSymbol.BronzeHorse], LocMaNhuYSymbols.HorsesOf(play.Before ?? play.Matrix).Take(3));
        Assert.Equal(LocMaNhuYGame.Write(play.Board), Canonical((await CarriesAsync(db, player.Id)).Of(10)));
        Assert.Equal(funds - 1_000_000 + played.Paid, await world.BalanceAsync(player.Main, Ct));
    }

    [Fact]
    public async Task The_eighth_leaving_horse_pops_the_levels_grand_which_pays_the_pool_and_goes_back_to_its_seed()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await Cc30SlotWorld.CreateAsync(db, Ct, gameId: LocMaNhuYGame.Gid);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        var seed = LocMaNhuYGame.Pools.Seed(JackpotTier.Grand, LocMaNhuYGame.Ladder.Of("70")!.Value);

        await world.OrderAsync(player, LocMaNhuYOrders.FreeGame, JackpotTier.Grand);
        var spin = await world.SpinAsync(player, "70", Ct);
        var pool = await world.PoolAsync(7, JackpotTier.Grand, Ct);
        Assert.Equal(seed + 1_000, pool);
        var funds = await world.BalanceAsync(player.Main, Ct);
        var steps = await world.PlayOutAsync(player, 0, Ct);

        var pop = Assert.Single(steps, step => step.JackpotTier is not null);
        Assert.Same(steps[^1], pop);
        Assert.Equal((pool, 0L), (pop.JackpotWon, pop.Paid - pop.JackpotWon));
        Assert.Equal(seed, await world.PoolAsync(7, JackpotTier.Grand, Ct));
        Assert.Equal(funds + steps.Sum(step => step.Paid), await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(0L, await db.ScalarAsync<long>($"SELECT count(*) FROM game.cc30_slot_step WHERE session_id = {spin.SessionId} AND command = 3 AND contribution <> 0"));
        Assert.True(await world.AssertBooksBalanceAsync() >= 2);
    }

    /// <summary>What the player carries of Lộc Mã Như Ý, as the database holds it.</summary>
    private static async Task<Cc30SlotCarries> CarriesAsync(TestDatabase db, long playerId)
    {
        var rows = await db.ScalarAsync<string>(
            $"SELECT coalesce(string_agg(bet_level || '=' || state::text, '\n' ORDER BY bet_level), '') FROM game.cc30_slot_carry WHERE player_id = {playerId} AND game_id = {LocMaNhuYGame.Gid}");
        var carries = new Dictionary<int, string>();
        foreach (var row in rows.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var at = row.IndexOf('=', StringComparison.Ordinal);
            carries.Add(int.Parse(row[..at], CultureInfo.InvariantCulture), row[(at + 1)..]);
        }

        return new Cc30SlotCarries(carries);
    }

    // A carry as the rules write it again (jsonb reorders and spaces what it keeps): null for none.
    private static string? Canonical(string? carry) =>
        carry is null ? null : LocMaNhuYGame.Write(LocMaNhuYGame.CarryOf(new Cc30SlotCarries(new Dictionary<int, string> { [1] = carry }), 1));

    private static async Task SeedAsync(TestDatabase db, long playerId, int level, LocMaNhuYBoard board)
    {
        await using var command = db.Admin.CreateCommand(string.Create(
            CultureInfo.InvariantCulture,
            $"INSERT INTO game.cc30_slot_carry (player_id, game_id, bet_level, state) VALUES ({playerId}, {LocMaNhuYGame.Gid}, {level}, '{LocMaNhuYGame.Write(board)}'::jsonb)"));
        Assert.Equal(1, await command.ExecuteNonQueryAsync(Ct));
    }

    private static Task<long> PopsAsync(TestDatabase db) =>
        db.ScalarAsync<long>($"SELECT coalesce(sum(jackpot_won), 0)::bigint FROM game.cc30_slot_step s JOIN game.cc30_slot_session x ON x.id = s.session_id WHERE x.game_id = {LocMaNhuYGame.Gid}");
}
