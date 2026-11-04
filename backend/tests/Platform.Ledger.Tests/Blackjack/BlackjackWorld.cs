using Games.Blackjack;
using Npgsql;
using Platform.Core.Ledger;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.Blackjack;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.TaiXiu;

namespace Platform.Ledger.Tests.Blackjack;

/// <summary>A source that makes the shoe deal the given cards, in order, as long as every draw goes through it. Anything more fails the test.</summary>
internal sealed class Stacked(params Card[] cards) : IRandomSource
{
    private readonly List<Card> _dealt = [];
    private int _next;

    /// <summary>A draw in the middle of a round: <paramref name="alreadyOut"/> is what the shoe knows is out, <paramref name="wanted"/> what comes next.</summary>
    public static Stacked After(Card[] alreadyOut, params Card[] wanted)
    {
        var source = new Stacked(wanted);
        source._dealt.AddRange(alreadyOut);
        return source;
    }

    public int NextBelow(int exclusiveMax)
    {
        if (_next >= cards.Length)
        {
            throw new InvalidOperationException("The round drew a card the test did not stack.");
        }

        var wanted = cards[_next++];
        var left = new int[Card.Count];
        Array.Fill(left, Shoe.Decks);
        foreach (var card in _dealt)
        {
            left[card.Code]--;
        }

        _dealt.Add(wanted);
        var pick = 0;
        for (var code = 0; code < wanted.Code; code++)
        {
            pick += left[code];
        }

        return pick;
    }
}

/// <summary>
/// One database with Blackjack's store over it, connected as the RUNTIME role like the hosts. Players are real rows; the game's switch,
/// closed by its migration, is opened. A round's clock is moved as the OWNER (<see cref="ClockRunsOutAsync"/>) so a test need not wait.
/// </summary>
internal sealed class BlackjackWorld
{
    /// <summary>Stake 1,000 (V160).</summary>
    public const short Room = 2;

    public const short GameId = 13;

    private BlackjackWorld(TestDatabase db)
    {
        Db = db;
        Store = new BlackjackRoundStore(db.App, db.Ledger, GameId);
        Players = new TaiXiuWorld(db);
    }

    public TestDatabase Db { get; }

    public BlackjackRoundStore Store { get; }

    /// <summary>For its players and logins only.</summary>
    public TaiXiuWorld Players { get; }

    public static async Task<BlackjackWorld> CreateAsync(TestDatabase db, CancellationToken cancellationToken)
    {
        Assert.NotNull(await new GameSwitchStore(db.App).SetAsync(GameId, open: true, "the tests", "open for the tests", cancellationToken));
        return new BlackjackWorld(db);
    }

    public static Card C(int rank, int suit = 0) => Card.Of(rank, suit);

    public async Task<BlackjackLease> LeaseAsync(string host = "host-a", CancellationToken cancellationToken = default) =>
        await Store.TryAcquireLeaseAsync(host, Guid.NewGuid(), TimeSpan.FromMinutes(5), cancellationToken)
        ?? throw new InvalidOperationException("The lease is held elsewhere.");

    /// <summary>A funded player seated at the room.</summary>
    public async Task<TestPlayer> SeatedAsync(long funds, short room = Room, CancellationToken cancellationToken = default)
    {
        var player = await Players.PlayerAsync(funds, cancellationToken);
        Assert.NotNull(await Store.SitAsync(room, player.Id, "name" + player.Id, funds, cancellationToken));
        return player;
    }

    /// <summary>A round opened at the room: its id.</summary>
    public async Task<long> OpenAsync(BlackjackLease lease, short room = Room, CancellationToken cancellationToken = default)
    {
        Assert.True(await Store.OpenAsync(lease, room, cancellationToken));
        var look = await Store.LookAtRoomsAsync(cancellationToken);
        return look.Rooms.Single(found => found.Room == room).RoundId!.Value;
    }

    public async Task BetAsync(long roundId, TestPlayer player, long amount, short room = Room, CancellationToken cancellationToken = default)
    {
        var answer = await Store.PlaceBetAsync(new BlackjackBetOrder(Guid.NewGuid(), roundId, room, player.Id, amount), cancellationToken);
        Assert.Null(answer.Refusal);
    }

    public async Task PairAsync(long roundId, TestPlayer player, TestPlayer target, long amount, CancellationToken cancellationToken = default)
    {
        var answer = await Store.PlaceBetAsync(new BlackjackBetOrder(Guid.NewGuid(), roundId, Room, player.Id, amount, target.Id), cancellationToken);
        Assert.Null(answer.Refusal);
    }

    /// <summary>Betting closed, the deal stacked as given.</summary>
    public async Task DealAsync(BlackjackLease lease, long roundId, IRandomSource cards, short room = Room, CancellationToken cancellationToken = default)
    {
        await ClockRunsOutAsync(roundId, cancellationToken);
        Assert.True(await Store.CloseBettingAsync(lease, roundId, room, cancellationToken));
        Assert.True(await Store.DealAsync(lease, roundId, room, cards, cancellationToken));
    }

    /// <summary>The checking bar over.</summary>
    public async Task EndCheckingAsync(BlackjackLease lease, long roundId, short room = Room, CancellationToken cancellationToken = default)
    {
        await ClockRunsOutAsync(roundId, cancellationToken);
        Assert.True(await Store.EndCheckingAsync(lease, roundId, room, cancellationToken));
    }

    /// <summary>A move that must apply.</summary>
    public async Task MoveAsync(long roundId, TestPlayer player, MoveKind move, IRandomSource? cards = null, CancellationToken cancellationToken = default)
    {
        var answer = move == MoveKind.DoubleDown
            ? await Store.DoubleDownAsync(roundId, Room, player.Id, await Store.ReadTurnHandAsync(roundId, cancellationToken), cards ?? new Stacked(), cancellationToken)
            : await Store.MoveAsync(roundId, Room, player.Id, move, cards ?? new Stacked(), cancellationToken);
        Assert.Null(answer.Refusal);
    }

    /// <summary>The phase's end moved into the past, as the owner.</summary>
    public async Task ClockRunsOutAsync(long roundId, CancellationToken cancellationToken = default)
    {
        await using var command = Db.Admin.CreateCommand("UPDATE game.blackjack_round SET phase_ends_at = clock_timestamp() - interval '1 second' WHERE id = $1");
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlTypes.NpgsqlDbType.Bigint, Value = roundId });
        Assert.Equal(1, await command.ExecuteNonQueryAsync(cancellationToken));
    }

    public Task<long> GoldAsync(TestPlayer player, CancellationToken cancellationToken = default) =>
        Players.BalanceAsync(player.Main, cancellationToken);

    public async Task<long> EscrowAsync(long roundId, CancellationToken cancellationToken = default) =>
        await Db.Ledger.FindBalanceAsync(AccountKind.BlackjackRoundEscrow, roundId, cancellationToken) ?? 0;

    public async Task<long> HouseAsync(CancellationToken cancellationToken = default) =>
        await Db.Ledger.FindBalanceAsync(AccountKind.HouseCapital, null, cancellationToken) ?? 0;

    public Task<long> LedgerTransactionsAsync(long roundId) =>
        Db.ScalarAsync<long>($"SELECT count(*) FROM ledger.transaction WHERE reference_kind = {LedgerReferenceKind.BlackjackRound} AND reference_id = {roundId}");

    public async Task<IReadOnlyList<BlackjackTold>> ToldAsync(short room = Room, CancellationToken cancellationToken = default) =>
        [.. (await Store.ReadToldAsync(room, 0, 1_000, cancellationToken)).Select(row => row.Told)];
}
