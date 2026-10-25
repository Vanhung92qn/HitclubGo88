using System.Threading.Channels;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using Platform.Core.Cluster;
using Platform.Infrastructure.Cluster;
using Platform.Infrastructure.Lobby;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.TaiXiu;

namespace Platform.Ledger.Tests.Lobby;

/// <summary>
/// The lobby's bell and news mark (cmd 104 <c>ur</c>, <c>na</c>; docs/HOP-DONG-TAI-KHOAN-SANH.md §3.4) against real PostgreSQL,
/// as the runtime role: the unread mail not deleted, and news published since the player last read it; every change told
/// on the bus by a NOTIFY sent inside the transaction that made it — at its commit, never after a rollback, and nothing for
/// what changes nothing.
/// </summary>
public sealed class LobbyBadgesTests(PostgresFixture fixture)
{
    private const long Nobody = 999_999;

    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(15);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_badges_count_the_unread_mail_not_deleted_and_light_the_news_published_since_the_player_last_read_it()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var players = new TaiXiuWorld(db);
        var (a, b) = (await players.PlayerAsync(0, Ct), await players.PlayerAsync(0, Ct));
        var mailbox = new LobbyMailbox(db.App);
        var news = new LobbyNews(db.App);
        var badges = new LobbyBadges(db.App);
        var mails = new List<long>();
        for (var i = 1; i <= 4; i++)
        {
            mails.Add(Assert.IsType<MailSending.Sent>(await mailbox.SendAsync(Username(a), $"thư {i}", "nội dung", "hung", Ct)).MailId);
        }

        Assert.True(await mailbox.MarkReadAsync(a.Id, mails[0], Ct));
        Assert.True(await mailbox.DeleteAsync(a.Id, mails[1], Ct));

        // No news at all: none is new. Every player asked is answered, one with nothing as (0, false).
        Assert.Equal([(a.Id, 2, false), (b.Id, 0, false), (Nobody, 0, false)], await BadgesAsync(badges, a.Id, b.Id, Nobody));

        await news.PublishAsync("tin", "nội dung", null, "hung", Ct);
        Assert.Equal([(a.Id, 2, true), (b.Id, 0, true), (Nobody, 0, true)], await BadgesAsync(badges, a.Id, b.Id, Nobody));

        await news.ReadForPlayerAsync(a.Id, Ct);
        Assert.Equal([(a.Id, 2, false), (b.Id, 0, true)], await BadgesAsync(badges, a.Id, b.Id));

        var later = await news.PublishAsync("tin mới", "nội dung", null, "hung", Ct);
        Assert.Equal([(a.Id, 2, true), (b.Id, 0, true)], await BadgesAsync(badges, a.Id, b.Id));

        // The one item published since player a read the news, retracted: nothing new to it; the first is still new to b.
        Assert.True(await news.RetractAsync(later, "hung", Ct));
        Assert.Equal([(a.Id, 2, false), (b.Id, 0, true)], await BadgesAsync(badges, a.Id, b.Id));
    }

    [Fact]
    public async Task A_mail_sent_read_or_deleted_and_the_news_read_tell_the_players_badges_and_a_news_item_tells_everyone()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var players = new TaiXiuWorld(db);
        var (a, b) = (await players.PlayerAsync(0, Ct), await players.PlayerAsync(0, Ct));
        await using var bus = await StartBusAsync(db.App);
        var heard = new Heard();
        using var subscription = bus.Bus.Subscribe(heard);
        await heard.ListeningAsync();
        var mailbox = new LobbyMailbox(db.App);
        var news = new LobbyNews(db.App);

        var first = Assert.IsType<MailSending.Sent>(await mailbox.SendAsync(Username(a), "thư 1", "nội dung", "hung", Ct)).MailId;
        var second = Assert.IsType<MailSending.Sent>(await mailbox.SendAsync(Username(a), "thư 2", "nội dung", "hung", Ct)).MailId;
        Assert.True(await mailbox.MarkReadAsync(a.Id, first, Ct));
        Assert.True(await mailbox.DeleteAsync(a.Id, second, Ct));
        await news.PublishAsync("tin", "nội dung", null, "hung", Ct);
        await news.ReadForPlayerAsync(b.Id, Ct);

        Assert.Equal(
            [
                new PlayerInboxChanged(a.Id, UnreadMail: 1, NewNews: false),
                new PlayerInboxChanged(a.Id, UnreadMail: 2, NewNews: false),
                new PlayerInboxChanged(a.Id, UnreadMail: 1, NewNews: false),
                new PlayerInboxChanged(a.Id, UnreadMail: 0, NewNews: false),
                new LobbyNewsPublished(),
                new PlayerInboxChanged(b.Id, UnreadMail: 0, NewNews: false),
            ],
            await heard.EventsAsync(6));

        // What changes nothing tells nothing: a name no player has, another player's mail, a mail deleted, a retraction.
        Assert.IsType<MailSending.NoSuchPlayer>(await mailbox.SendAsync("nobody123", "thư", "nội dung", "hung", Ct));
        Assert.False(await mailbox.MarkReadAsync(b.Id, first, Ct));
        Assert.False(await mailbox.DeleteAsync(b.Id, first, Ct));
        Assert.False(await mailbox.MarkReadAsync(a.Id, second, Ct));
        Assert.True(await news.RetractAsync(await news.PublishAsync("tin 2", "nội dung", null, "hung", Ct), "hung", Ct));
        Assert.IsType<MailSending.Sent>(await mailbox.SendAsync(Username(b), "thư", "nội dung", "hung", Ct));
        Assert.Equal([new LobbyNewsPublished(), new PlayerInboxChanged(b.Id, UnreadMail: 1, NewNews: false)], await heard.EventsAsync(2));
    }

    [Fact]
    public async Task An_event_sent_inside_a_transaction_is_told_at_its_commit_and_never_after_a_rollback()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var bus = await StartBusAsync(db.App);
        var heard = new Heard();
        using var subscription = bus.Bus.Subscribe(heard);
        await heard.ListeningAsync();
        await using var connection = await db.App.OpenConnectionAsync(Ct);

        await using (var rolledBack = await connection.BeginTransactionAsync(Ct))
        {
            await TransactionalNotify.SendAsync(connection, rolledBack, [new PlayerInboxChanged(1, UnreadMail: 9, NewNews: true)], Ct);
            await rolledBack.RollbackAsync(Ct);
        }

        await using (var committed = await connection.BeginTransactionAsync(Ct))
        {
            await TransactionalNotify.SendAsync(connection, committed, [new PlayerInboxChanged(2, UnreadMail: 1, NewNews: false), new LobbyNewsPublished()], Ct);
            // Held by PostgreSQL until the commit.
            Assert.False(await heard.AnyWithinAsync(TimeSpan.FromMilliseconds(500)));
            await committed.CommitAsync(Ct);
        }

        Assert.Equal([new PlayerInboxChanged(2, UnreadMail: 1, NewNews: false), new LobbyNewsPublished()], await heard.EventsAsync(2));
    }

    private static string Username(TestPlayer player) => "user" + player.Id;

    /// <summary>The badges read for <paramref name="players"/>, in their order: every one answered, and no other.</summary>
    private static async Task<(long Player, int Unread, bool NewNews)[]> BadgesAsync(LobbyBadges badges, params long[] players)
    {
        var read = await badges.ReadAsync(players, Ct);
        Assert.Equal(players.Order(), read.Keys.Order());
        return [.. players.Select(player => (player, read[player].UnreadMail, read[player].NewNews))];
    }

    private static async Task<RunningBus> StartBusAsync(NpgsqlDataSource dataSource)
    {
        var bus = new PostgresClusterBus(dataSource, TimeProvider.System, NullLogger<PostgresClusterBus>.Instance, TestMeterFactory.Shared);
        await bus.StartAsync(Ct);
        return new RunningBus(bus);
    }

    private sealed class RunningBus(PostgresClusterBus bus) : IAsyncDisposable
    {
        public PostgresClusterBus Bus { get; } = bus;

        public async ValueTask DisposeAsync()
        {
            await Bus.StopAsync(CancellationToken.None);
            Bus.Dispose();
        }
    }

    /// <summary>What another process's subscriber hears, in order.</summary>
    private sealed class Heard : IClusterSubscriber
    {
        private readonly Channel<ClusterEvent> _events = Channel.CreateUnbounded<ClusterEvent>();
        private readonly TaskCompletionSource _listening = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task OnEventAsync(ClusterEvent clusterEvent, CancellationToken cancellationToken) =>
            _events.Writer.WriteAsync(clusterEvent, cancellationToken).AsTask();

        public Task OnResyncedAsync(CancellationToken cancellationToken)
        {
            _listening.TrySetResult();
            return Task.CompletedTask;
        }

        /// <summary>The listener is connected: a NOTIFY from now on is heard.</summary>
        public Task ListeningAsync() => _listening.Task.WaitAsync(Patience, Ct);

        public async Task<List<ClusterEvent>> EventsAsync(int count)
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
            timeout.CancelAfter(Patience);
            var events = new List<ClusterEvent>();
            while (events.Count < count)
            {
                events.Add(await _events.Reader.ReadAsync(timeout.Token));
            }

            return events;
        }

        /// <summary>Whether an event comes within <paramref name="wait"/>.</summary>
        public async Task<bool> AnyWithinAsync(TimeSpan wait)
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
            timeout.CancelAfter(wait);
            try
            {
                return await _events.Reader.WaitToReadAsync(timeout.Token);
            }
            catch (OperationCanceledException) when (!Ct.IsCancellationRequested)
            {
                return false;
            }
        }
    }
}
