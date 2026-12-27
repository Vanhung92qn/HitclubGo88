using Games.Plinko;
using Microsoft.Extensions.Configuration;
using NpgsqlTypes;
using Npgsql;
using Platform.Core.Ledger;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.Plinko;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.TaiXiu;

namespace Platform.Ledger.Tests.Plinko;

/// <summary>
/// One database with Plinko's store over it, connected as the RUNTIME role like the hosts; players are real rows; the game's switch,
/// closed by V890, is opened. Where a spin's balls fall is set the way an operator sets it (<see cref="OrderAsync"/>), so a test goes
/// through the whole transaction with the outcome it wants, and the random source can be scripted so a "Thử Vận May" wins or loses to
/// order.
/// </summary>
internal sealed class PlinkoWorld
{
    /// <summary>Ten balls in the 0.2× pair: no ball in the middle bin, so no lucky wheel and no mini game — a spin that is only its bins.</summary>
    public static readonly int[] TenSmall = [.. Enumerable.Repeat(1, 10)];

    /// <summary>Ten balls, one of them 150×: the same spin, won.</summary>
    public static readonly int[] TenWithA150 = [6, 1, 1, 1, 1, 1, 1, 1, 1, 1];

    /// <summary>The lab's production: levers apply only with public sign-up closed.</summary>
    public static IConfiguration SignUpClosed { get; } = new ConfigurationBuilder()
        .AddInMemoryCollection(new Dictionary<string, string?> { ["Identity:RegistrationOpen"] = "false" })
        .Build();

    private PlinkoWorld(TestDatabase db, IRandomSource random)
    {
        Db = db;
        Store = new PlinkoSpinStore(db.App, db.Ledger, TimeProvider.System, random, SignUpClosed);
        Pools = new PlinkoPoolReader(db.App);
        Players = new TaiXiuWorld(db);
    }

    public TestDatabase Db { get; }

    public PlinkoSpinStore Store { get; }

    public PlinkoPoolReader Pools { get; }

    /// <summary>For its players and logins only.</summary>
    public TaiXiuWorld Players { get; }

    public static async Task<PlinkoWorld> CreateAsync(TestDatabase db, CancellationToken cancellationToken, IRandomSource? random = null)
    {
        Assert.NotNull(await new GameSwitchStore(db.App).SetAsync(PlinkoGame.GameId, open: true, "the tests", "open for the tests", cancellationToken));
        return new PlinkoWorld(db, random ?? new CryptoRandomSource());
    }

    public async Task CloseAsync(CancellationToken cancellationToken) =>
        Assert.NotNull(await new GameSwitchStore(Db.App).SetAsync(PlinkoGame.GameId, open: false, "the tests", "closed for the tests", cancellationToken));

    public async Task<PlinkoSpinOrder> SpinOrderAsync(TestPlayer player, long stake, int balls, CancellationToken cancellationToken) =>
        new(await Store.NextSpinIdAsync(cancellationToken), Guid.NewGuid(), PlinkoGame.GameId, player.Id, player.LoginId, stake, balls);

    public async Task<PlinkoSpinResult> SpinAsync(TestPlayer player, long stake, int balls, CancellationToken cancellationToken) =>
        await Store.SpinAsync(await SpinOrderAsync(player, stake, balls, cancellationToken), cancellationToken);

    public async Task<PlinkoTryOrder> TryOrderAsync(TestPlayer player, long stake, CancellationToken cancellationToken) =>
        new(await Store.NextSpinIdAsync(cancellationToken), Guid.NewGuid(), PlinkoGame.GameId, player.Id, player.LoginId, stake);

    /// <summary>
    /// An operator's order for where every ball of the player's next spin falls, as distances from the middle bin; with
    /// <paramref name="pop"/>, an order that the spin pop the jackpot of <paramref name="stake"/> (V891).
    /// </summary>
    public async Task OrderAsync(TestPlayer player, int[] steps, CancellationToken cancellationToken, bool pop = false, long? stake = null)
    {
        await using var insert = Db.Admin.CreateCommand(
            "INSERT INTO game.plinko_force (game_id, player_id, steps, pop, stake, created_by) VALUES ($1, $2, $3, $4, $5, 'the tests')");
        insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = PlinkoGame.GameId });
        insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = player.Id });
        insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Smallint, Value = steps.Select(step => (short)step).ToArray() });
        insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Boolean, Value = pop });
        insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = (object?)stake ?? DBNull.Value });
        await insert.ExecuteNonQueryAsync(cancellationToken);
    }

    /// <summary>The order waiting for this player, as its row stands: its status and the spin it was applied to.</summary>
    public Task<long> AppliedOrdersAsync(long spinId) =>
        Db.ScalarAsync<long>($"SELECT count(*) FROM game.plinko_force WHERE status = 2 AND applied_spin_id = {spinId}");

    /// <summary>The player's "Thử Vận May" meter at a bet level, as their spins would have filled it.</summary>
    public async Task SetMeterAsync(TestPlayer player, long stake, int points, CancellationToken cancellationToken)
    {
        await using var upsert = Db.Admin.CreateCommand(
            """
            INSERT INTO game.plinko_meter (player_id, game_id, stake, points) VALUES ($1, $2, $3, $4)
                ON CONFLICT (player_id, game_id, stake) DO UPDATE SET points = $4
            """);
        upsert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = player.Id });
        upsert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = PlinkoGame.GameId });
        upsert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = stake });
        upsert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Integer, Value = points });
        Assert.Equal(1, await upsert.ExecuteNonQueryAsync(cancellationToken));
    }

    public Task<int> MeterAsync(TestPlayer player, long stake) =>
        Db.ScalarAsync<int>($"SELECT coalesce(max(points), -1) FROM game.plinko_meter WHERE player_id = {player.Id} AND game_id = {PlinkoGame.GameId} AND stake = {stake}");

    /// <summary>What the jackpot of the bet level holds in the ledger; 0 before its first spin.</summary>
    public async Task<long> PoolAsync(long stake, CancellationToken cancellationToken) =>
        await Db.Ledger.FindBalanceAsync(AccountKind.PlinkoJackpot, await PoolIdAsync(stake), cancellationToken) ?? 0;

    public Task<long> PoolIdAsync(long stake) =>
        Db.ScalarAsync<long>($"SELECT id FROM game.plinko_pool WHERE game_id = {PlinkoGame.GameId} AND stake = {stake}");

    public async Task<long> MainAsync(TestPlayer player, CancellationToken cancellationToken) =>
        await Db.Ledger.GetBalanceAsync(player.Main, cancellationToken);

    public async Task<long> HouseAsync(CancellationToken cancellationToken) =>
        await Db.Ledger.GetBalanceAsync(await Db.Ledger.EnsureAccountAsync(AccountKind.HouseCapital, null, cancellationToken), cancellationToken);

    /// <summary>Every account of the ledger, summed: a double entry's books always come to the same.</summary>
    public Task<long> BooksAsync() => Db.ScalarAsync<long>("SELECT coalesce(sum(balance), 0)::bigint FROM ledger.account");

    public Task<long> SpinCountAsync() => Db.ScalarAsync<long>("SELECT count(*) FROM game.plinko_spin");

    public Task<long> TryCountAsync() => Db.ScalarAsync<long>("SELECT count(*) FROM game.plinko_try");

    public Task<long> LedgerTransactionsAsync(long spinId) =>
        Db.ScalarAsync<long>($"SELECT count(*) FROM ledger.transaction WHERE reference_kind = {LedgerReferenceKind.PlinkoSpin} AND reference_id = {spinId}");
}

/// <summary>A random source that answers from a script and then from a real one: what makes a "Thử Vận May" win or lose to order.</summary>
internal sealed class ScriptedRandom(params int[] scripted) : IRandomSource
{
    private readonly CryptoRandomSource _rest = new();
    private int _taken;

    public int NextBelow(int exclusiveUpperBound)
    {
        var at = Interlocked.Increment(ref _taken) - 1;
        return at < scripted.Length ? Math.Min(scripted[at], exclusiveUpperBound - 1) : _rest.NextBelow(exclusiveUpperBound);
    }
}

/// <summary>A source of nothing but zero: every roll takes the first branch there is — what makes a mini game pop to order.</summary>
internal sealed class AlwaysZero : IRandomSource
{
    public int NextBelow(int exclusiveUpperBound) =>
        exclusiveUpperBound > 0 ? 0 : throw new ArgumentOutOfRangeException(nameof(exclusiveUpperBound), exclusiveUpperBound, "A bound is positive.");
}
