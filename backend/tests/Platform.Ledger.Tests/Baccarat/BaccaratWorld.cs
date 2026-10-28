using Games.Baccarat;
using Microsoft.Extensions.Configuration;
using Npgsql;
using NpgsqlTypes;
using Platform.Core.Ledger;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.Baccarat;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.TaiXiu;

namespace Platform.Ledger.Tests.Baccarat;

/// <summary>
/// One database with Baccarat Kim Tài's store over it, connected as the RUNTIME role like the hosts. Players are real rows
/// (made the way Tài Xỉu's tests make them); the game's switch, closed by its migration, is opened. Round times move as the
/// OWNER with the triggers off (<see cref="ShiftAsync"/>) so a test need not wait for a phase.
/// </summary>
internal sealed class BaccaratWorld
{
    public const long MinimumStake = 1_000;

    /// <summary>Kim Tài, the version V150 adds (its lease and switch rows).</summary>
    public const short GameId = 420;

    /// <summary>A key of the key alphabet, 37 characters, and where the result goes into it.</summary>
    public const string Key = "abcdefghijklmnopqrstuvwxyz0123456789!";

    public const int KeyIndex = 11;

    private BaccaratWorld(TestDatabase db, IConfiguration? configuration)
    {
        Db = db;
        Store = new BaccaratRoundStore(db.App, db.Ledger, TimeProvider.System, GameId, configuration);
        Players = new TaiXiuWorld(db);
    }

    public TestDatabase Db { get; }

    public BaccaratRoundStore Store { get; }

    /// <summary>For its players and logins only.</summary>
    public TaiXiuWorld Players { get; }

    /// <summary>A store whose close may steer the coup: public sign-up closed, as on the lab's production.</summary>
    public static IConfiguration SignUpClosed { get; } = new ConfigurationBuilder()
        .AddInMemoryCollection(new Dictionary<string, string?> { ["Identity:RegistrationOpen"] = "false" })
        .Build();

    public static async Task<BaccaratWorld> CreateAsync(TestDatabase db, CancellationToken cancellationToken, IConfiguration? configuration = null)
    {
        Assert.NotNull(await new GameSwitchStore(db.App).SetAsync(GameId, open: true, "the tests", "open for the tests", cancellationToken));
        return new BaccaratWorld(db, configuration);
    }

    public async Task<BaccaratLease> LeaseAsync(string host = "host-a", CancellationToken cancellationToken = default) =>
        await Store.TryAcquireLeaseAsync(host, Guid.NewGuid(), TimeSpan.FromMinutes(5), cancellationToken)
        ?? throw new InvalidOperationException("The lease is held elsewhere.");

    /// <summary>
    /// The tests' own schedule, not the game's: 1 s start, 20 s betting, 2 s lock, 6 s result (+3 s a third card), 2 s finish
    /// — 31 to 37 s a round. The shifts the tests make (2 s into betting, 40 s past the open) are counted on it.
    /// </summary>
    public static readonly RoundSchedule Schedule = new(
        start: TimeSpan.FromSeconds(1),
        betting: TimeSpan.FromSeconds(20),
        locked: TimeSpan.FromSeconds(2),
        reveal: TimeSpan.FromSeconds(6),
        revealPerThirdCard: TimeSpan.FromSeconds(3),
        finish: TimeSpan.FromSeconds(2));

    /// <summary>A card by its rank (1 ace … 13 king) and suit letter: "4h", "Ks".</summary>
    public static Card C(string card)
    {
        var rank = card[..^1] switch { "A" => 1, "J" => 11, "Q" => 12, "K" => 13, var digits => int.Parse(digits, System.Globalization.CultureInfo.InvariantCulture) };
        var suit = card[^1] switch { 'h' => Suit.Heart, 'd' => Suit.Diamond, 'c' => Suit.Club, 's' => Suit.Spade, _ => throw new ArgumentException(card) };
        return Card.Of(rank, suit);
    }

    public static Coup Deal(string player, string banker) =>
        new([.. player.Split(' ').Select(C)], [.. banker.Split(' ').Select(C)]);

    public static RoundDraw Draw(Coup coup) => new(coup, Key, KeyIndex);

    public async Task<BaccaratRoundRecord> OpenAsync(BaccaratLease lease, Coup coup, CancellationToken cancellationToken = default) =>
        await Store.OpenAsync(lease, Schedule, MinimumStake, Draw(coup), cancellationToken)
        ?? throw new InvalidOperationException("The round did not open.");

    /// <summary>An open round, its betting started (<see cref="Schedule"/>'s phase 0 is one second).</summary>
    public async Task<BaccaratRoundRecord> BettingAsync(BaccaratLease lease, Coup coup, CancellationToken cancellationToken = default)
    {
        var round = await OpenAsync(lease, coup, cancellationToken);
        await ShiftAsync(round.Id, TimeSpan.FromSeconds(2), cancellationToken);
        return round;
    }

    /// <summary>Closes a round taking bets: its close time moved into the past first.</summary>
    public async Task<BaccaratClose> CloseAsync(BaccaratLease lease, long roundId, CancellationToken cancellationToken = default)
    {
        await ShiftAsync(roundId, TimeSpan.FromSeconds(20), cancellationToken);
        var close = await Store.CloseAsync(lease, roundId, Schedule, cancellationToken);
        Assert.True(close.Closed);
        return close;
    }

    /// <summary>Closes a round taking bets and settles it: its whole schedule moved into the past first.</summary>
    public async Task<BaccaratClose> CloseAndSettleAsync(BaccaratLease lease, long roundId, CancellationToken cancellationToken = default)
    {
        var close = await CloseAsync(lease, roundId, cancellationToken);
        await ShiftAsync(roundId, TimeSpan.FromSeconds(20), cancellationToken);
        Assert.True(await Store.SettleAsync(lease, roundId, cancellationToken));
        return close;
    }

    /// <summary>
    /// Moves every instant of a round <paramref name="back"/> in time, and the lease's stamp with it: whoever holds the lease
    /// was there all along.
    /// </summary>
    public async Task ShiftAsync(long roundId, TimeSpan back, CancellationToken cancellationToken = default)
    {
        await using var connection = await Db.Admin.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await using (var replica = new NpgsqlCommand("SET LOCAL session_replication_role = replica", connection, transaction))
        {
            await replica.ExecuteNonQueryAsync(cancellationToken);
        }

        await using (var update = new NpgsqlCommand(
            """
            UPDATE game.baccarat_round
               SET opens_at = opens_at - $2 * interval '1 millisecond', betting_at = betting_at - $2 * interval '1 millisecond',
                   closes_at = closes_at - $2 * interval '1 millisecond', reveals_at = reveals_at - $2 * interval '1 millisecond',
                   settles_at = settles_at - $2 * interval '1 millisecond', ends_at = ends_at - $2 * interval '1 millisecond',
                   closed_at = closed_at - $2 * interval '1 millisecond'
             WHERE id = $1
            """,
            connection,
            transaction))
        {
            update.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = roundId });
            update.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = (long)back.TotalMilliseconds });
            Assert.Equal(1, await update.ExecuteNonQueryAsync(cancellationToken));
        }

        await using (var lease = new NpgsqlCommand(
            "UPDATE game.lease SET acquired_at = acquired_at - $1 * interval '1 millisecond' WHERE game_id = $2",
            connection,
            transaction))
        {
            lease.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = (long)back.TotalMilliseconds });
            lease.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = GameId });
            await lease.ExecuteNonQueryAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
    }

    /// <summary>A request naming the player's TOTAL on each gate.</summary>
    public static BetRequest Request(TestPlayer player, long index, params (Gate Gate, long Amount)[] totals) =>
        new(Guid.NewGuid(), player.LoginId, player.Id, index, [.. totals.Select(s => new BetStake((int)s.Gate, s.Amount))]);

    public static BaccaratBetBatch Batch(long roundId, params BetRequest[] requests) => new(roundId, $"test-{Guid.NewGuid():N}", requests);

    public Task<BaccaratBetBatchOutcome> BetAsync(long roundId, CancellationToken cancellationToken, params BetRequest[] requests) =>
        Store.PostBetBatchAsync(Batch(roundId, requests), GateLimits.Approved, cancellationToken);

    public Task<long> BalanceAsync(AccountId account, CancellationToken cancellationToken = default) =>
        Db.Ledger.GetBalanceAsync(account, cancellationToken);

    /// <summary>The round's escrow: null when it never had one (no batch was taken).</summary>
    public Task<long?> EscrowAsync(long roundId, CancellationToken cancellationToken = default) =>
        Db.Ledger.FindBalanceAsync(AccountKind.BaccaratRoundEscrow, roundId, cancellationToken);

    /// <summary>The house capital: 0 when the account was never opened.</summary>
    public Task<long> HouseCapitalAsync() => Db.ScalarAsync<long>("SELECT coalesce((SELECT balance FROM ledger.account WHERE kind = 31), 0)");

    /// <summary>Arms auto-lose for the game at <paramref name="percent"/>%, written as the OWNER.</summary>
    public async Task ArmAutoLoseAsync(int percent, CancellationToken cancellationToken = default)
    {
        await using var insert = Db.Admin.CreateCommand(
            $"INSERT INTO game.result_control (game_id, auto_lose, auto_lose_percent, updated_by, updated_at) VALUES ({GameId}, {(percent > 0 ? "true" : "false")}, {percent}, 'admin:tester', now())");
        await insert.ExecuteNonQueryAsync(cancellationToken);
    }

    /// <summary>Sets the admin's pending result for the next close, written as the OWNER; its id.</summary>
    public Task<long> SetResultAsync(Winner winner, bool playerPair, bool bankerPair) =>
        Db.ScalarAsync<long>(
            $"INSERT INTO game.baccarat_result_override (game_id, winner, player_pair, banker_pair, created_by) VALUES ({GameId}, {(int)winner}, {playerPair}, {bankerPair}, 'admin:tester') RETURNING id");
}
