using System.Collections.Concurrent;
using Npgsql;
using Platform.Core.Cluster;
using Platform.Infrastructure.Lobby;

namespace Platform.GameHost.Tests;

/// <summary>
/// The lobby's bell and news mark (cmd 104 <c>ur</c>, <c>na</c>; docs/HOP-DONG-TAI-KHOAN-SANH.md §3.4) through the realtime
/// stack: the LogIn's reply as it was, its badges read after it; each lobby's own in every cmd 104 — a push with the same zeros
/// for all would put out every bell; a mail event to its player's lobbies alone, the news to all; a read older than an event
/// dropped. The client takes <c>ur</c> from every cmd 104 and never turns its news mark off on <c>na</c> 0 (LVC).
/// </summary>
public sealed partial class SocketProtocolTests
{
    [Fact]
    public async Task A_lobby_login_is_answered_with_no_badges_and_its_bell_and_news_mark_follow_as_read()
    {
        await using var host = new FakeHost();
        host.Badges.Hold(42, new InboxBadge(3, NewNews: true));
        using var lobby = await host.ConnectAsync();
        // Once the host runs: before, the bus has no subscriber yet.
        await host.Bus.DeliverAsync(new LobbyTickerChanged(["Chào mừng"]));

        await SendAsync(lobby, LogIn("Simms", "sg_fake"));

        Assert.Equal("""[1,true]""", (await ReceiveAsync(lobby)).ToJsonString());
        Assert.Equal(100, (await ReceiveAsync(lobby))[1]!["cmd"]!.GetValue<long>());
        // The reply as it was measured: nothing read for it on the LogIn's way.
        Assert.Equal("""[5,{"cmd":104,"ur":0,"bcm":["Chào mừng"],"na":0}]""", (await ReceiveAsync(lobby)).ToJsonString(Unescaped));
        // Then read after it, in one statement for the lobby's player.
        Assert.Equal("""[5,{"cmd":104,"ur":3,"bcm":["Chào mừng"],"na":1}]""", (await ReceiveAsync(lobby)).ToJsonString(Unescaped));
        Assert.Equal([42L], Assert.Single(host.Badges.Reads));
    }

    [Fact]
    public async Task A_lobby_with_no_mail_unread_and_no_news_new_is_sent_no_second_cmd_104()
    {
        await using var host = new FakeHost();
        using var quiet = await host.ConnectAsync();
        using var other = await host.ConnectAsync();
        await LogInAndDrainAsync(quiet);
        await WaitUntilAsync(() => host.Badges.Reads.Count == 1);
        host.Badges.Hold(44, new InboxBadge(1, NewNews: false));

        await LogInAndDrainAsync(other, json: false, "sg_other");

        // Read after the quiet lobby's, so offered after it: by now the quiet lobby has been offered what it shows.
        Assert.Equal("""[5,{"cmd":104,"ur":1,"bcm":[],"na":0}]""", (await ReceiveAsync(other)).ToJsonString());
        await AssertNextReplyOfTheWorkLoopIsTheSentinelAsync(quiet);
    }

    [Fact]
    public async Task A_ticker_change_sends_each_lobby_its_own_bell_and_news_mark_in_its_own_frame_type()
    {
        await using var host = new FakeHost();
        host.Badges.Hold(42, new InboxBadge(3, NewNews: true));
        using var binaryTab = await host.ConnectAsync();
        using var jsonTab = await host.ConnectAsync("/ws/cardgame-json");
        using var other = await host.ConnectAsync();
        await LogInAndDrainAsync(binaryTab);
        Assert.Equal("""[5,{"cmd":104,"ur":3,"bcm":[],"na":1}]""", (await ReceiveAsync(binaryTab)).ToJsonString());
        await LogInAndDrainAsync(jsonTab, json: true);
        Assert.Equal("""[5,{"cmd":104,"ur":3,"bcm":[],"na":1}]""", (await ReceiveTextAsync(jsonTab)).ToJsonString());
        await LogInAndDrainAsync(other, json: false, "sg_other");

        await host.Bus.DeliverAsync(new LobbyTickerChanged(["Chào mừng"]));

        // The lines for all, the badges each lobby's own: zeros for all would put out player 42's bell in both its tabs.
        Assert.Equal("""[5,{"cmd":104,"ur":3,"bcm":["Chào mừng"],"na":1}]""", (await ReceiveAsync(binaryTab)).ToJsonString(Unescaped));
        Assert.Equal("""[5,{"cmd":104,"ur":3,"bcm":["Chào mừng"],"na":1}]""", (await ReceiveTextAsync(jsonTab)).ToJsonString(Unescaped));
        Assert.Equal("""[5,{"cmd":104,"ur":0,"bcm":["Chào mừng"],"na":0}]""", (await ReceiveAsync(other)).ToJsonString(Unescaped));
    }

    [Fact]
    public async Task A_mail_event_reaches_every_lobby_of_its_player_on_every_host_and_no_other_lobby()
    {
        await using var host = new FakeHost();
        await using var otherHost = new FakeHost();
        using var binaryTab = await host.ConnectAsync();
        using var jsonTab = await host.ConnectAsync("/ws/cardgame-json");
        using var elsewhere = await otherHost.ConnectAsync();
        using var other = await host.ConnectAsync();
        await LogInAndDrainAsync(binaryTab);
        await LogInAndDrainAsync(jsonTab, json: true);
        await LogInAndDrainAsync(elsewhere);
        await LogInAndDrainAsync(other, json: false, "sg_other");

        // The bus brings each event to every host; each tells its own lobbies.
        var mail = new PlayerInboxChanged(42, UnreadMail: 2, NewNews: false);
        await host.Bus.DeliverAsync(mail);
        await otherHost.Bus.DeliverAsync(mail);

        Assert.Equal("""[5,{"cmd":104,"ur":2,"bcm":[],"na":0}]""", (await ReceiveAsync(binaryTab)).ToJsonString());
        Assert.Equal("""[5,{"cmd":104,"ur":2,"bcm":[],"na":0}]""", (await ReceiveTextAsync(jsonTab)).ToJsonString());
        Assert.Equal("""[5,{"cmd":104,"ur":2,"bcm":[],"na":0}]""", (await ReceiveAsync(elsewhere)).ToJsonString());
        await AssertNextReplyOfTheWorkLoopIsTheSentinelAsync(other);
        // cmd 104 is this wire's bell: nothing follows it (generation B's SERVER_MESSAGE t=3 is its own wire's, ticket C).
        await AssertNextReplyOfTheWorkLoopIsTheSentinelAsync(binaryTab);
    }

    [Fact]
    public async Task A_news_event_lights_every_lobbys_news_mark_once_and_leaves_each_bell_as_it_was()
    {
        await using var host = new FakeHost();
        host.Badges.Hold(42, new InboxBadge(2, NewNews: false));
        using var lobby = await host.ConnectAsync();
        using var other = await host.ConnectAsync("/ws/cardgame-json");
        using var minigame = await host.ConnectAsync("/ws/minigame");
        await LogInAndDrainAsync(lobby);
        Assert.Equal("""[5,{"cmd":104,"ur":2,"bcm":[],"na":0}]""", (await ReceiveAsync(lobby)).ToJsonString());
        await LogInAndDrainAsync(other, json: true, "sg_other");
        await SendAsync(minigame, LogIn("MiniGame", "sg_fake"));
        Assert.Equal("""[1,true]""", (await ReceiveAsync(minigame)).ToJsonString());

        await host.Bus.DeliverAsync(new LobbyNewsPublished());

        Assert.Equal("""[5,{"cmd":104,"ur":2,"bcm":[],"na":1}]""", (await ReceiveAsync(lobby)).ToJsonString());
        Assert.Equal("""[5,{"cmd":104,"ur":0,"bcm":[],"na":1}]""", (await ReceiveTextAsync(other)).ToJsonString());
        await AssertNextReplyOfTheWorkLoopIsTheSentinelAsync(minigame);

        // Lit already: a second item changes nothing a lobby shows.
        await host.Bus.DeliverAsync(new LobbyNewsPublished());
        await AssertNextReplyOfTheWorkLoopIsTheSentinelAsync(lobby);
    }

    [Fact]
    public async Task Reading_the_news_puts_the_mark_out_on_that_players_lobbies_alone_and_the_pushes_after_keep_it_out()
    {
        await using var host = new FakeHost();
        using var reader = await host.ConnectAsync();
        using var other = await host.ConnectAsync();
        await LogInAndDrainAsync(reader);
        await LogInAndDrainAsync(other, json: false, "sg_other");
        await host.Bus.DeliverAsync(new LobbyNewsPublished());
        Assert.Equal("""[5,{"cmd":104,"ur":0,"bcm":[],"na":1}]""", (await ReceiveAsync(reader)).ToJsonString());
        Assert.Equal("""[5,{"cmd":104,"ur":0,"bcm":[],"na":1}]""", (await ReceiveAsync(other)).ToJsonString());

        // Player 42 opened its news tab: the read's transaction tells its lobbies.
        await host.Bus.DeliverAsync(new PlayerInboxChanged(42, UnreadMail: 0, NewNews: false));

        Assert.Equal("""[5,{"cmd":104,"ur":0,"bcm":[],"na":0}]""", (await ReceiveAsync(reader)).ToJsonString());
        await AssertNextReplyOfTheWorkLoopIsTheSentinelAsync(other);
        // A 1 in the pushes after it would light the reader's mark again; the other player has not read the news.
        await host.Bus.DeliverAsync(new LobbyTickerChanged(["Tin mới"]));
        Assert.Equal("""[5,{"cmd":104,"ur":0,"bcm":["Tin mới"],"na":0}]""", (await ReceiveAsync(reader)).ToJsonString(Unescaped));
        Assert.Equal("""[5,{"cmd":104,"ur":0,"bcm":["Tin mới"],"na":1}]""", (await ReceiveAsync(other)).ToJsonString(Unescaped));
    }

    [Fact]
    public async Task After_the_bus_reconnects_every_lobbys_badges_are_read_again_and_only_changed_ones_pushed()
    {
        await using var host = new FakeHost();
        using var changed = await host.ConnectAsync();
        using var unchanged = await host.ConnectAsync();
        await LogInAndDrainAsync(changed);
        await LogInAndDrainAsync(unchanged, json: false, "sg_other");
        await WaitUntilAsync(() => host.Badges.Reads.SelectMany(players => players).Distinct().Count() == 2);
        // A mail whose event was sent while the listener was away: lost.
        host.Badges.Hold(42, new InboxBadge(1, NewNews: false));

        await host.Bus.ResyncAsync();

        Assert.Equal("""[5,{"cmd":104,"ur":1,"bcm":[],"na":0}]""", (await ReceiveAsync(changed)).ToJsonString());
        // Both players in one statement, after their balances.
        Assert.Equal([42L, 44L], host.Badges.Reads[^1].Order());
        await AssertNextReplyOfTheWorkLoopIsTheSentinelAsync(unchanged);
    }

    [Fact]
    public async Task A_bell_past_twenty_is_encoded_for_its_lobby_and_says_its_own_number()
    {
        await using var host = new FakeHost();
        host.Badges.Hold(42, new InboxBadge(25, NewNews: false));
        host.Badges.Hold(44, new InboxBadge(21, NewNews: true));
        using var many = await host.ConnectAsync();
        using var more = await host.ConnectAsync();
        await LogInAndDrainAsync(many);
        Assert.Equal("""[5,{"cmd":104,"ur":25,"bcm":[],"na":0}]""", (await ReceiveAsync(many)).ToJsonString());
        await LogInAndDrainAsync(more, json: false, "sg_other");
        Assert.Equal("""[5,{"cmd":104,"ur":21,"bcm":[],"na":1}]""", (await ReceiveAsync(more)).ToJsonString());

        await host.Bus.DeliverAsync(new LobbyTickerChanged(["Chào mừng"]));

        Assert.Equal("""[5,{"cmd":104,"ur":25,"bcm":["Chào mừng"],"na":0}]""", (await ReceiveAsync(many)).ToJsonString(Unescaped));
        Assert.Equal("""[5,{"cmd":104,"ur":21,"bcm":["Chào mừng"],"na":1}]""", (await ReceiveAsync(more)).ToJsonString(Unescaped));
    }

    [Fact]
    public async Task A_badge_read_older_than_an_event_that_reached_the_lobby_is_dropped()
    {
        await using var host = new FakeHost();
        using var lobby = await host.ConnectAsync();
        using var fence = await host.ConnectAsync();
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        host.Badges.ReadGate = gate;
        await LogInAndDrainAsync(lobby);
        // The read after the LogIn has taken what it found — nothing — and waits.
        await host.Badges.ReadStarted.Task.WaitAsync(TimeSpan.FromSeconds(10), Ct);
        host.Badges.ReadGate = null;

        // A mail committed after that read began: its event is newer than the read.
        await host.Bus.DeliverAsync(new PlayerInboxChanged(42, UnreadMail: 4, NewNews: true));
        Assert.Equal("""[5,{"cmd":104,"ur":4,"bcm":[],"na":1}]""", (await ReceiveAsync(lobby)).ToJsonString());
        gate.SetResult();

        // The next read is made once the old one was offered: past it, the lobby still shows the event's badges.
        host.Badges.Hold(44, new InboxBadge(1, NewNews: false));
        await LogInAndDrainAsync(fence, json: false, "sg_other");
        Assert.Equal("""[5,{"cmd":104,"ur":1,"bcm":[],"na":0}]""", (await ReceiveAsync(fence)).ToJsonString());
        await AssertNextReplyOfTheWorkLoopIsTheSentinelAsync(lobby);
        await host.Bus.DeliverAsync(new LobbyTickerChanged(["Chào mừng"]));
        Assert.Equal("""[5,{"cmd":104,"ur":4,"bcm":["Chào mừng"],"na":1}]""", (await ReceiveAsync(lobby)).ToJsonString(Unescaped));
    }

    [Fact]
    public async Task A_lobby_whose_badges_cannot_be_read_is_logged_in_all_the_same_and_the_next_mail_event_lights_its_bell()
    {
        await using var host = new FakeHost();
        host.Badges.Broken = true;
        using var lobby = await host.ConnectAsync();

        await LogInAndDrainAsync(lobby);

        await host.Logs.WaitForAsync(
            "The badges of 1 lobby(ies) after their LogIn were not read, for a reason other than the database being unavailable (0 more such lines held back)");
        await AssertNextReplyOfTheWorkLoopIsTheSentinelAsync(lobby);
        await host.Bus.DeliverAsync(new PlayerInboxChanged(42, UnreadMail: 1, NewNews: false));
        Assert.Equal("""[5,{"cmd":104,"ur":1,"bcm":[],"na":0}]""", (await ReceiveAsync(lobby)).ToJsonString());
    }

    /// <summary>
    /// The lobbies' badges as the host reads them (<see cref="ILobbyBadges"/>): <c>(0, false)</c> for a player until the test
    /// holds one; each read's players kept, in the order the reads began; a read takes what it finds as it begins — a
    /// statement's snapshot — and may then wait while the test acts.
    /// </summary>
    private sealed class FakeBadges : ILobbyBadges
    {
        private readonly ConcurrentDictionary<long, InboxBadge> _held = new();
        private readonly ConcurrentQueue<long[]> _reads = new();

        /// <summary>The players of each read so far, in the order the reads began.</summary>
        public IReadOnlyList<long[]> Reads => [.. _reads];

        /// <summary>From now on every read fails for good: a migration missing.</summary>
        public bool Broken { get; set; }

        /// <summary>While set, every read waits for it once it took what it found, after <see cref="ReadStarted"/>.</summary>
        public TaskCompletionSource? ReadGate { get; set; }

        public TaskCompletionSource ReadStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        /// <summary>What a read finds for the player from now on.</summary>
        public void Hold(long playerId, InboxBadge badge) => _held[playerId] = badge;

        public async Task<IReadOnlyDictionary<long, InboxBadge>> ReadAsync(IReadOnlyCollection<long> playerIds, CancellationToken cancellationToken)
        {
            if (Broken)
            {
                _reads.Enqueue([.. playerIds]);
                throw new PostgresException("relation \"lobby.mail\" does not exist", "ERROR", "ERROR", PostgresErrorCodes.UndefinedTable);
            }

            // Taken before the read is told begun: a test that waits for it holds what comes after out of it.
            var found = playerIds.Distinct().ToDictionary(player => player, player => _held.GetValueOrDefault(player));
            _reads.Enqueue([.. playerIds]);
            if (ReadGate is { } gate)
            {
                ReadStarted.TrySetResult();
                await gate.Task.WaitAsync(cancellationToken);
            }

            return found;
        }
    }
}
