using Microsoft.Extensions.Logging.Abstractions;
using Platform.Core.Identity;
using Platform.Core.Ledger;
using Platform.GameHost.Games.HacHong;
using Platform.GameHost.Games.LongTu;
using Platform.GameHost.Games.RussianRoulette;
using Platform.GameHost.Realtime;

namespace Platform.GameHost.Tests;

/// <summary>
/// The face beside a name at Hắc Hồng's, Cò Quay Nga's and Long Tu's tables is the one its player picked in the profile popup
/// (<see cref="AvatarNames.IdFor"/>), else the one its id gives over the clients' whole atlas. The three once read the id alone: whoever
/// had picked a face sat there with another.
/// </summary>
public sealed class GenerationBSeatFacesTests
{
    /// <summary>Picked frame Avatar36; its id alone would give Avatar42.</summary>
    private const long Picked = 9_042;

    /// <summary>Picked none: its id gives Avatar59, past the twenty faces the default once had.</summary>
    private const long NeverPicked = 9_059;

    private static readonly Dictionary<long, (string Name, short? Avatar)> Watching = new()
    {
        [Picked] = ("daichon", 37),
        [NeverPicked] = ("chuachon", null),
    };

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Hac_Hongs_felt_and_its_list_show_the_face_each_player_picked()
    {
        await using var balances = await Balances.StartedAsync();
        var figures = new HacHongRealTableFigures(store: null!, balances.Reader);

        var list = await figures.ReadPlayersAsync(Watching, Ct);
        var felt = await figures.ReadSeatsAsync(roundId: null, Watching, Ct);

        Assert.Equal([("chuachon", 9_059, 60), ("daichon", 9_042, 37)], list.Select(player => (player.DisplayName, player.Gold, player.AvatarId)));
        Assert.Equal([(NeverPicked, "chuachon", 60), (Picked, "daichon", 37)], felt.Select(seat => (seat.PlayerId, seat.DisplayName, seat.AvatarId)));
    }

    [Fact]
    public async Task Long_Tus_table_shows_the_face_each_player_picked()
    {
        await using var balances = await Balances.StartedAsync();
        var figures = new LongTuRealTableFigures(store: null!, balances.Reader);

        var seats = await figures.ReadSeatsAsync(Watching, round: null, DateTimeOffset.UnixEpoch, Ct);

        Assert.Equal([(NeverPicked, "chuachon", 60), (Picked, "daichon", 37)], seats.Select(seat => (seat.PlayerId, seat.DisplayName, seat.AvatarId)));
    }

    [Fact]
    public async Task Co_Quay_Ngas_own_seat_and_its_list_show_the_face_each_player_picked()
    {
        await using var balances = await Balances.StartedAsync();
        var figures = new RussianRouletteRealTableFigures(store: null!, balances.Reader);

        var list = await figures.ReadPlayersAsync(Watching, Ct);

        Assert.Equal([(NeverPicked, "chuachon", 60), (Picked, "daichon", 37)], list.Select(player => (player.PlayerId, player.DisplayName, player.AvatarId)));
        Assert.Equal(37, (await figures.ReadPlayerAsync(Picked, "daichon", 37, Ct)).AvatarId);
        Assert.Equal(60, (await figures.ReadPlayerAsync(NeverPicked, "chuachon", null, Ct)).AvatarId);
    }

    /// <summary>The host's reader of balances over a ledger where every player holds its own id in gold.</summary>
    private sealed class Balances : IAsyncDisposable
    {
        private readonly DatabaseGate _gate = new(RealtimeMetrics.Unread, TimeProvider.System);

        private Balances()
        {
            var ledger = new GoldIsTheId();
            Reader = new BalanceReader(
                ledger, new DatabaseWork(ledger, TimeProvider.System, _gate), RealtimeMetrics.Unread, TimeProvider.System, NullLogger<BalanceReader>.Instance);
        }

        public BalanceReader Reader { get; }

        public static async Task<Balances> StartedAsync()
        {
            var balances = new Balances();
            await balances.Reader.StartAsync(Ct);
            return balances;
        }

        public async ValueTask DisposeAsync()
        {
            await Reader.DisposeAsync();
            _gate.Dispose();
        }
    }

    private sealed class GoldIsTheId : ILedgerAccounts
    {
        public Task<IReadOnlyList<PlayerBalances>> ReadPlayerBalancesAsync(IReadOnlyCollection<long> playerIds, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<PlayerBalances>>([.. playerIds.Select(playerId => new PlayerBalances(playerId, playerId, 1, 0, 1))]);

        public Task<long?> FindBalanceAsync(AccountKind kind, long? ownerId, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<AccountId> EnsureAccountAsync(AccountKind kind, long? ownerId, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<long> GetBalanceAsync(AccountId account, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<IReadOnlyList<PlayerBalances>> ReadPlayerBalancesTouchedByAsync(long transactionId, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }
}
