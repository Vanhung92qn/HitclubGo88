using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Npgsql;
using Platform.Core.Identity;
using Platform.Core.Time;
using Platform.GameHost.Games.Bots;
using Platform.GameHost.Games.Live.Chat;
using Platform.GameHost.Games.Live.GenerationB;
using Platform.GameHost.Games.TaiXiu.LiveBigSmall;
using Platform.GameHost.Games.XocDia.LiveSevenGates;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games.Crowd;
using Platform.Infrastructure.Games.Jackpot;
using Platform.Infrastructure.Games.Live;
using Platform.Infrastructure.Games.Live.Chat;
using Platform.Infrastructure.Games.Live.Money;
using Platform.Infrastructure.Identity;

namespace Platform.GameHost.Tests;

/// <summary>
/// What a gen-B Live host tells the round's decision of its jackpot (docs/THIET-KE-HU.md §13.10): the guests' chips as the pages' totals
/// showed them, whole, no guest a wallet; nobody without a virtual table; nothing said while the names are not read. No database.
/// </summary>
public sealed class LiveGenerationBJackpotTests
{
    private static readonly DateTimeOffset Opened = new(2026, 12, 26, 13, 0, 0, TimeSpan.Zero);
    private static readonly LiveBetRoundRecord Round = new(
        41, 2305, 926_417, LiveBetRoundStatus.Closed, Opened, Opened.AddSeconds(41), Opened.AddSeconds(46), Opened.AddSeconds(41), null, null, null, null);

    [Fact]
    public void The_guests_of_a_round_stake_and_share_exactly_what_the_pages_showed()
    {
        var guests = LiveGenerationBGuestsTests.Guests(new FakeTimeProvider(Opened.AddSeconds(45)), enabled: true);
        var jackpot = Of(guests, on: true);

        // The names not read yet: this host cannot say, and the round takes no part.
        Assert.Null(jackpot.AtClose(Round));
        guests.Know([.. Enumerable.Range(1, 3_000).Select(id => new LiveCrowdName(new CrowdIdentity(id, Opened.AddDays(-30)), $"khach{id}"))]);

        var shown = jackpot.AtClose(Round)!;
        var plan = guests.RoundOf(Round)!;
        Assert.True(shown.VirtualStake > 0);
        Assert.Equal(plan.Bets.Sum(bet => bet.Amount), shown.VirtualStake);
        Assert.Equal([1, 2], shown.NamesByGate.Keys.Order());
        Assert.All(shown.NamesByGate, gate =>
        {
            Assert.Equal(plan.Bets.Where(bet => bet.Gate == gate.Key).Sum(bet => bet.Amount), gate.Value.Sum(name => name.Amount));
            Assert.Equal(gate.Value.Count, gate.Value.Select(name => name.PlayerId).Distinct().Count());
            Assert.All(gate.Value, name => Assert.Equal(($"khach{name.PlayerId}", false), (name.DisplayName, name.Wallet)));
        });
    }

    [Fact]
    public void Without_a_virtual_table_nobody_is_named()
    {
        var shown = Of(LiveGenerationBGuestsTests.Guests(TimeProvider.System, enabled: false), on: true).AtClose(Round);

        Assert.Same(JackpotClose.Nothing, shown);
    }

    [Fact]
    public async Task An_off_jackpot_reads_nothing_and_shows_nothing()
    {
        var stop = TestContext.Current.CancellationToken;
        var jackpot = Off();

        // The data source leads nowhere: a read would throw, or take its budget.
        Assert.False(jackpot.Runs);
        Assert.Null(await jackpot.PoolAsync(stop));
        Assert.Null(await jackpot.PoppedAsync(41, stop));
        Assert.Empty(await jackpot.HistoryAsync(0, stop));
        // On, sign-up open: refused, as every jackpot (docs/THIET-KE-HU.md §8).
        Assert.False(Of(LiveGenerationBGuestsTests.Guests(TimeProvider.System, enabled: false), on: true, signUpOpen: true).Runs);
    }

    /// <summary>The source's pages are the client our wire speaks to: what it calls gate n, our frames call gate n.</summary>
    [Fact]
    public void The_sources_gates_are_the_gates_of_our_wire()
    {
        foreach (var game in new ILiveGenerationBGame[] { new TaiXiuLiveBigSmallGame(), new XocDiaLiveSevenGatesGame() })
        {
            Assert.All(Enumerable.Range(-1, 12), eid => Assert.Equal(game.GateOf(eid), LiveSourceGates.GateOf(game.GameId, eid)));
            Assert.Equal(game.Gates.Order(), Enumerable.Range(0, 10).Select(eid => LiveSourceGates.GateOf(game.GameId, eid)).OfType<short>().Order());
        }

        Assert.Null(LiveSourceGates.GateOf(2305, (1L << 32) + 1));
        Assert.Null(LiveSourceGates.GateOf(323, 1));
    }

    /// <summary>A jackpot of Tài Xỉu Live switched off, over a database that is nowhere: for a narrator that must never read it.</summary>
    internal static LiveGenerationBJackpot<TaiXiuLiveBigSmallGame> Off() => Of(LiveGenerationBGuestsTests.Guests(TimeProvider.System, enabled: false), on: false);

    private static LiveGenerationBJackpot<TaiXiuLiveBigSmallGame> Of(LiveGenerationBGuests<TaiXiuLiveBigSmallGame> guests, bool on, bool signUpOpen = false) => new(
        new TaiXiuLiveBigSmallGame(),
        new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            [JackpotSwitch.EnabledKey(2305)] = on ? "true" : "false",
            [IdentityOptions.RegistrationOpenKey] = signUpOpen ? "true" : "false",
        }).Build(),
        guests,
        new JackpotStore(NpgsqlDataSource.Create("Host=nowhere.invalid")),
        new LiveSourceJackpotStore(NpgsqlDataSource.Create("Host=nowhere.invalid")),
        new NoRoom(),
        new LiveRulesCatalog(),
        new DatabaseWork(new NoLedger(), TimeProvider.System, new DatabaseGate(RealtimeMetrics.Unread, TimeProvider.System)),
        BusinessCalendar.FromTimeZoneId(BusinessCalendar.DefaultTimeZoneId),
        TimeProvider.System,
        NullLogger<LiveGenerationBJackpot<TaiXiuLiveBigSmallGame>>.Instance);

    private sealed class NoRoom : ILivestreamChat
    {
        public LivestreamChatRoom? RoomOf(short gameId) => null;

        public LivestreamChatRoom? RoomOfC5(string roomId) => null;

        public Task<LivestreamChatRefusal?> SayAsync(short gameId, Session session, string? written, CancellationToken cancellationToken) =>
            Task.FromResult<LivestreamChatRefusal?>(LivestreamChatRefusal.NoRoom);

        public void Tell(short gameId, string senderName, string text)
        {
        }

        public Task<IReadOnlyList<LivestreamChatLine>> RecentAsync(short gameId, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<LivestreamChatLine>>([]);

        public IDisposable Listen(short gameId, ILivestreamChatListener listener) => throw new InvalidOperationException("No room to listen to.");

        public void Wake()
        {
        }
    }
}
