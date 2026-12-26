using Microsoft.Extensions.Logging.Abstractions;
using Platform.Core.Identity;
using Platform.Core.Live;
using Platform.GameHost.Games.Live.Chat;
using Platform.GameHost.Games.Live.GenerationB;
using Platform.GameHost.Games.Live.Shell;
using Platform.GameHost.Games.TaiXiu.LiveBigSmall;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games.Live.Chat;
using Platform.Infrastructure.Games.Live.Money;

namespace Platform.GameHost.Tests;

/// <summary>
/// A generation-B live narrator waits on its table ONCE at a time, however long the table stays the same. It used to leave a wait behind at every
/// tick: on a game with no feed they grew the gamehost by some 10 MB an hour, and a host older than half a day never ended its stop by itself
/// (production, 2026-12-26: both killed by Docker at 90 s).
/// </summary>
public sealed class LiveGenerationBNarratorWaitTests
{
    [Fact]
    public async Task A_table_that_never_changes_holds_one_wait_of_its_narrator()
    {
        var stop = TestContext.Current.CancellationToken;
        var desk = new QuietDesk();
        using var gate = new DatabaseGate(RealtimeMetrics.Unread, TimeProvider.System);
        using var narrator = new LiveGenerationBNarrator<TaiXiuLiveBigSmallGame>(
            new TaiXiuLiveBigSmallGame(), desk, new DatabaseWork(new NoLedger(), TimeProvider.System, gate), RetryJitter.None, TimeProvider.System, new QuietChat(),
            new OpenGameSwitches(), LiveGenerationBGuestsTests.Guests(TimeProvider.System, enabled: false),
            LiveGenerationBJackpotTests.Off(), NullLogger<LiveGenerationBNarrator<TaiXiuLiveBigSmallGame>>.Instance);

        await narrator.StartAsync(stop);
        while (desk.Asked < 6)
        {
            await Task.Delay(20, stop);
        }

        Assert.InRange(desk.Waiting, 0, 1);
        Assert.InRange(desk.WaitingAtMost, 1, 1);

        await narrator.StopAsync(stop);
        Assert.Equal(0, desk.Waiting);
    }

    /// <summary>A desk whose one table is read and never changes, as a live game's with no feed; it counts who waits on it.</summary>
    private sealed class QuietDesk : ILiveBetDesk
    {
        private int _asked;
        private int _waiting;
        private int _waitingAtMost;

        public int Asked => Volatile.Read(ref _asked);

        public int Waiting => Volatile.Read(ref _waiting);

        public int WaitingAtMost => Volatile.Read(ref _waitingAtMost);

        public LiveTableView? TableOf(short gameId) =>
            new(1, new LiveTableRead(gameId, null, null, new Dictionary<short, long>(), 0, new Dictionary<short, int>()), []);

        public async Task<LiveTableView> WaitForChangeAsync(short gameId, long sinceVersion, CancellationToken cancellationToken)
        {
            // One narrator asks, one ask after the other: the most is its own to write.
            var waiting = Interlocked.Increment(ref _waiting);
            Volatile.Write(ref _waitingAtMost, Math.Max(WaitingAtMost, waiting));
            Interlocked.Increment(ref _asked);
            try
            {
                await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
                throw new InvalidOperationException("The table never changes.");
            }
            finally
            {
                Interlocked.Decrement(ref _waiting);
            }
        }

        public Task<LiveDeskAnswer> BetAsync(short gameId, long playerId, long loginId, IReadOnlyList<LiveBetLine> lines, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<LiveRequestFate> ReadRequestAsync(short gameId, long playerId, long roundId, Guid requestId, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<LivePlayerStanding> StandingAsync(long roundId, long playerId, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<LivePlayerRounds> ReadPlayerRoundsAsync(short gameId, long playerId, int skip, int limit, bool inPlayToo, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<LiveTipAnswer> TipAsync(short gameId, Session session, long amount, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<IReadOnlyList<LiveTipper>> ReadTopTippersAsync(short gameId, int count, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<LiveRoundBets?> ReadRoundBetsAsync(short gameId, long sessionId, int limit, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<IReadOnlyList<LiveWinner>> ReadTopWinnersAsync(short gameId, int count, CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    private sealed class QuietChat : ILivestreamChat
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

        public IDisposable Listen(short gameId, ILivestreamChatListener listener) => new CancellationTokenSource();

        public void Wake()
        {
        }
    }
}
