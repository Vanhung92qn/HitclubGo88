using Games.Slots;
using Games.Slots.KimCuong.AnyTwo;
using Games.Slots.MiniPoker;
using Microsoft.Extensions.Configuration;
using Npgsql;
using NpgsqlTypes;
using Platform.Core.Ledger;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.Slots;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.TaiXiu;

namespace Platform.Ledger.Tests.Slots;

/// <summary>
/// One database with the mini slots' store over it, connected as the RUNTIME role like the hosts; players are real rows; the
/// mini slots' switches, closed by their migrations, are opened. A spin's symbols are set the way an operator sets them
/// (<see cref="OrderAsync"/>), so a test goes through the whole transaction with the outcome it wants.
/// </summary>
internal sealed class SlotWorld
{
    public static readonly int[] OneLine = [0];
    public static readonly int[] TwentyLines = [.. Enumerable.Range(0, 20)];

    /// <summary>A hand of nothing: 2, 4, 6, 8 of mixed suits and a 10.</summary>
    public static readonly short[] NothingHand = [4, 13, 22, 31, 36];

    /// <summary>9-10-J-Q-K of diamonds: the pop.</summary>
    public static readonly short[] PopHand = [34, 38, 42, 46, 50];

    /// <summary>A pair of queens: 2.5 stakes.</summary>
    public static readonly short[] QueensHand = [44, 45, 28, 22, 9];

    /// <summary>
    /// Kim Cương's two lines of a red pair, 40 each at stake 100: lines 2 (R R B) and 14 (R R G); no other line pays. Rows as a spin's
    /// <c>sbs</c>: R R B · B G B · B G B.
    /// </summary>
    public static readonly short[] TwoPairsGrid =
    [
        KimCuongAnyTwoMachine.Red, KimCuongAnyTwoMachine.Red, KimCuongAnyTwoMachine.Blue,
        KimCuongAnyTwoMachine.Blue, KimCuongAnyTwoMachine.Green, KimCuongAnyTwoMachine.Blue,
        KimCuongAnyTwoMachine.Blue, KimCuongAnyTwoMachine.Green, KimCuongAnyTwoMachine.Blue,
    ];

    /// <summary>The lab's production: levers apply only with public sign-up closed.</summary>
    public static IConfiguration SignUpClosed { get; } = new ConfigurationBuilder()
        .AddInMemoryCollection(new Dictionary<string, string?> { ["Identity:RegistrationOpen"] = "false" })
        .Build();

    private SlotWorld(TestDatabase db)
    {
        Db = db;
        Store = new SlotSpinStore(db.App, db.Ledger, TimeProvider.System, new CryptoRandomSource(), SignUpClosed);
        Players = new TaiXiuWorld(db);
    }

    public TestDatabase Db { get; }

    public SlotSpinStore Store { get; }

    /// <summary>For its players and logins only.</summary>
    public TaiXiuWorld Players { get; }

    public static async Task<SlotWorld> CreateAsync(TestDatabase db, CancellationToken cancellationToken)
    {
        var switches = new GameSwitchStore(db.App);
        foreach (var game in new[] { MiniPokerMachine.Gid, SlotMachines.KimCuongAnyTwoGid })
        {
            Assert.NotNull(await switches.SetAsync(game, open: true, "the tests", "open for the tests", cancellationToken));
        }

        return new SlotWorld(db);
    }

    /// <summary>Opens a game the migrations leave closed (a big slot's switch closes with the migration that brings it).</summary>
    public async Task OpenAsync(short game, CancellationToken cancellationToken) =>
        Assert.NotNull(await new GameSwitchStore(Db.App).SetAsync(game, open: true, "the tests", "open for the tests", cancellationToken));

    /// <summary>
    /// Turns a game's virtual board on, as a portal does when it opens a big slot: V350 turned on the boards of the slots it found, and
    /// the big slots that came later (2202, 2204) bring none.
    /// </summary>
    public async Task VirtualBoardOnAsync(short game, CancellationToken cancellationToken)
    {
        await using var on = Db.Admin.CreateCommand(
            $"INSERT INTO game.slot_virtual_board (game_id, enabled, changed_by) VALUES ({game}, true, 'the tests') ON CONFLICT (game_id) DO UPDATE SET enabled = true");
        Assert.Equal(1, await on.ExecuteNonQueryAsync(cancellationToken));
    }

    public async Task<SlotSpinOrder> SpinOrderAsync(TestPlayer player, short game, long stake, int[] lines, CancellationToken cancellationToken) =>
        new(await Store.NextSpinIdAsync(cancellationToken), Guid.NewGuid(), game, player.Id, player.LoginId, stake, lines);

    public async Task<SlotSpinResult> SpinAsync(TestPlayer player, short game, long stake, int[] lines, CancellationToken cancellationToken) =>
        await Store.SpinAsync(await SpinOrderAsync(player, game, stake, lines, cancellationToken), cancellationToken);

    /// <summary>An operator's order for the player's next spin of the game: these symbols, or null for a pop.</summary>
    public async Task OrderAsync(TestPlayer player, short game, short[]? symbols, CancellationToken cancellationToken)
    {
        await using var insert = Db.Admin.CreateCommand("INSERT INTO game.slot_force (game_id, player_id, symbols, created_by) VALUES ($1, $2, $3, 'the tests')");
        insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = game });
        insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = player.Id });
        insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Smallint, Value = (object?)symbols ?? DBNull.Value });
        await insert.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task SetAutoLoseAsync(short game, int bp, CancellationToken cancellationToken)
    {
        await using var insert = Db.Admin.CreateCommand(
            "INSERT INTO game.slot_lever (game_id, auto_lose_bp, changed_by) VALUES ($1, $2, 'the tests') ON CONFLICT (game_id) DO UPDATE SET auto_lose_bp = $2");
        insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = game });
        insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Integer, Value = bp });
        await insert.ExecuteNonQueryAsync(cancellationToken);
    }

    /// <summary>A bot of the card reserve: a player of kind 2 with its live login and these funds.</summary>
    public async Task<TestPlayer> BotAsync(long funds, CancellationToken cancellationToken)
    {
        var bot = await Players.PlayerAsync(funds, cancellationToken);
        await using var kind = Db.Admin.CreateCommand($"UPDATE identity.player SET kind = 2 WHERE id = {bot.Id}");
        Assert.Equal(1, await kind.ExecuteNonQueryAsync(cancellationToken));
        return bot;
    }

    /// <summary>A game's bots, on or off, as the admin page sets them.</summary>
    public async Task SetBotsAsync(short game, bool enabled, CancellationToken cancellationToken)
    {
        await using var upsert = Db.Admin.CreateCommand(
            "INSERT INTO game.slot_bots (game_id, enabled, changed_by) VALUES ($1, $2, 'the tests') ON CONFLICT (game_id) DO UPDATE SET enabled = $2");
        upsert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = game });
        upsert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Boolean, Value = enabled });
        await upsert.ExecuteNonQueryAsync(cancellationToken);
    }

    /// <summary>What the jackpot of the game and stake holds in the ledger; 0 before its first spin.</summary>
    public async Task<long> PoolAsync(short game, long stake, CancellationToken cancellationToken) =>
        await Db.Ledger.FindBalanceAsync(AccountKind.SlotJackpot, await PoolIdAsync(game, stake), cancellationToken) ?? 0;

    public Task<long> PoolIdAsync(short game, long stake) =>
        Db.ScalarAsync<long>($"SELECT id FROM game.slot_pool WHERE game_id = {game} AND stake = {stake}");

    public async Task<long> HouseAsync(CancellationToken cancellationToken) =>
        await Db.Ledger.GetBalanceAsync(await Db.Ledger.EnsureAccountAsync(AccountKind.HouseCapital, null, cancellationToken), cancellationToken);

    /// <summary>Every account of the ledger, summed: a double entry's books always come to the same.</summary>
    public Task<long> BooksAsync() => Db.ScalarAsync<long>("SELECT coalesce(sum(balance), 0)::bigint FROM ledger.account");

    public Task<long> SpinCountAsync() => Db.ScalarAsync<long>("SELECT count(*) FROM game.slot_spin");

    public Task<long> LedgerTransactionsAsync(long spinId) =>
        Db.ScalarAsync<long>($"SELECT count(*) FROM ledger.transaction WHERE reference_kind = {LedgerReferenceKind.SlotSpin} AND reference_id = {spinId}");
}
