using System.Net.WebSockets;
using Platform.GameHost.Realtime;
using Platform.GameHost.Tests.Tables;
using Platform.Protocol.Tables;

namespace Platform.GameHost.Tests.Rooms;

/// <summary>
/// What a LogIn's read of its player's standing with the card tables may cost the LOBBY (review rw1, M2; docs/
/// THIET-KE-P6.md §5.8): the read is one statement a login — the seat registry answers for one player at a time — so a
/// handful of them at the most are at the database door at once, however many logins ask; and on the lobby's path a
/// standing that cannot be read is asked ONCE, within one database budget, and the LogIn is then answered without it:
/// the lobby of a host must not wait on its card tables. On a table server's path the LogIn waits and asks again, as it
/// always did — there a cmd 100 without <c>lr</c> makes the page give up its table (RoomLogInTests,
/// A_standing_that_could_not_be_read_makes_the_login_wait_and_ask_again_it_is_never_answered_busy).
/// </summary>
public sealed class RoomStandingTests
{
    private const string VoidedWords = "Ván vừa rồi đã bị huỷ do sự cố máy chủ. Tiền của bạn đã được hoàn lại đầy đủ.";

    public static TheoryData<bool> Codecs => [false, true];

    [Theory]
    [MemberData(nameof(Codecs))]
    public async Task On_the_lobbys_path_a_standing_that_cannot_be_read_is_asked_once_and_the_login_is_answered_without_it_its_balances_read_as_on_any_host(bool json)
    {
        await using var host = await RoomHost.StartAsync();
        var (seated, tableId) = await host.SitAsync(1001, LowCardPays.Id, json);
        host.Bench.Book.Notify(1001, VoidedWords);
        using var lobby = await host.ConnectAsync(1001, json, lobby: true);
        var (asked, balances) = (host.Bench.Book.Standings.Count, host.Ledger.Reads);

        // The card tables' store gives no answer, for as long as anybody asks.
        host.Bench.Book.FailStandings(1_000);
        var info = await RoomHost.LogInAsync(lobby);

        // Logged in at once, with its balances — read as a host without tables reads them — and with nothing of the
        // tables: no room to go back to, no notice. Asked once; never again for this login.
        Assert.False(info.ContainsKey("lr"));
        Assert.Equal(host.Bench.Store.MainOf(1001), (long)info["As"]!["gold"]!);
        Assert.Empty(await lobby.FlushAsync());
        Assert.Equal(asked + 1, host.Bench.Book.Standings.Count);
        Assert.Equal(balances + 1, host.Ledger.Reads);
        Assert.Empty(host.Bench.Book.Marked);

        // Told where an operator reads, and counted.
        Assert.Equal(1, host.Logs.Count(line => line == "A lobby LogIn could not read where its player stands with the card tables (TimeoutException: The seat registry gave no answer.): it is answered without the room to go back to and without its notices"));
        Assert.Equal(1, host.Realtime.Sum("realtime.standing.reads", "unread"));

        // Nothing is remembered: the next login asks again, and with the store back it reads what it missed.
        host.Bench.Book.FailStandings(0);
        Assert.Equal(tableId, (long)(await RoomHost.LogInAsync(lobby))["lr"]!["rid"]!);
        Assert.Equal(VoidedWords, (string)Assert.Single(await lobby.FlushAsync())[1]!["mgs"]!);
        Assert.Equal(WebSocketState.Open, seated.Socket.State);
    }

    [Theory]
    [MemberData(nameof(Codecs))]
    public async Task On_the_lobbys_path_a_standing_read_that_hangs_holds_its_login_for_one_database_budget_and_no_longer(bool json)
    {
        await using var host = await RoomHost.StartAsync();
        var hang = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        host.Bench.Book.Hold = hang.Task;
        using var lobby = await host.ConnectAsync(1001, json, lobby: true);

        await lobby.SendAsync(ClientFrames.LogIn(TableWire.Zone, RoomIdentity.Signature(1001)));
        await StagedClock.InRealTimeAsync(() => host.Bench.Book.Reading == 1, () => "The standing was never asked for.");

        // A moment short of the budget: still waiting — its pings answered, nothing else read for it.
        host.Clock.Advance(DatabaseWork.DatabaseBudget - TimeSpan.FromMilliseconds(1));
        await lobby.SendAsync(ClientFrames.Ping(1));
        Assert.Equal("[6,1]", (await lobby.NextAsync()).ToJsonString());
        Assert.Equal(0, host.Ledger.Reads);

        // The budget is over: the read is given up, and the login answered without it.
        host.Clock.Advance(TimeSpan.FromMilliseconds(1));
        Assert.Equal("[1,true]", (await lobby.NextAsync()).ToJsonString());
        Assert.False((await lobby.NextAsync(TableWire.UserInfo)).ContainsKey("lr"));
        await lobby.NextAsync(104);
        Assert.Equal(1, host.Ledger.Reads);
        Assert.Equal(0, host.Bench.Book.Reading);
        Assert.Equal(1, host.Logs.Count(line => line.StartsWith("A lobby LogIn could not read where its player stands with the card tables (no answer within the database budget)", StringComparison.Ordinal)));

        // And it is not asked again behind the answer.
        host.Clock.Advance(TimeSpan.FromSeconds(30));
        Assert.Empty(await lobby.FlushAsync());
        Assert.Equal([1001L], host.Bench.Book.Standings);
        hang.SetResult();
    }

    [Fact]
    public async Task On_the_lobbys_path_a_store_with_a_fault_of_its_own_does_not_close_the_lobby_the_login_is_answered_without_the_standing()
    {
        await using var host = await RoomHost.StartAsync();
        host.Bench.Book.Throw = new InvalidOperationException("The card tables' store is broken.");
        using var lobby = await host.ConnectAsync(1001, lobby: true);

        var info = await RoomHost.LogInAsync(lobby);

        Assert.False(info.ContainsKey("lr"));
        Assert.Equal(1, host.Ledger.Reads);
        Assert.Equal(1, host.Logs.Count(line => line.StartsWith("A lobby LogIn could not read where its player stands with the card tables (InvalidOperationException: The card tables' store is broken.)", StringComparison.Ordinal)));
        Assert.Empty(await lobby.FlushAsync());
        Assert.Equal(WebSocketState.Open, lobby.Socket.State);
    }

    [Fact]
    public async Task Four_standing_reads_at_the_most_are_at_the_database_door_at_once_however_many_logins_ask_and_the_others_wait_for_a_lane_not_at_the_door()
    {
        await using var host = await RoomHost.StartAsync();
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        host.Bench.Book.Hold = release.Task;
        var lobbies = new List<RoomClient>();
        try
        {
            for (var player = 1001; player <= 1010; player++)
            {
                var lobby = await host.ConnectAsync(player, lobby: true);
                lobbies.Add(lobby);
                await lobby.SendAsync(ClientFrames.LogIn(TableWire.Zone, RoomIdentity.Signature(player)));
            }

            // Every login has its signature read and now wants its player's standing: four read, six wait their turn — and
            // wait for a LANE, holding nothing of the door: the door comes back to the four reads' four permits. (Waited
            // for, not looked at once: a signature's read is counted as it starts, and gives its permit back a moment
            // after. Were the six waiting at the door, it would stay at ten, and this would never come.)
            await StagedClock.InRealTimeAsync(
                () => host.Identity.Authentications == 10 && host.Bench.Book.Reading == DatabaseGate.StandingPermits && host.Gate.InUse == DatabaseGate.StandingPermits,
                () => $"{host.Identity.Authentications} logins authenticated, {host.Bench.Book.Reading} standings being read, {host.Gate.InUse} permits of the door in use.");
            Assert.Equal(4, DatabaseGate.StandingPermits);
            Assert.Equal(4, host.Gate.InUse);
            Assert.Equal(4, host.Bench.Book.Standings.Count);

            // The door is as free as that for everybody else: an opening's admission passes it now.
            using var opening = await host.ConnectAsync(1011, lobby: true);
            Assert.Equal(4, host.Gate.InUse);

            // The store answers: every login is answered, each with its own read, still four at a time.
            release.SetResult();
            foreach (var lobby in lobbies)
            {
                Assert.Equal("[1,true]", (await lobby.NextAsync()).ToJsonString());
            }

            Assert.Equal(10, host.Bench.Book.Standings.Count);
            Assert.Equal(10, host.Realtime.Sum("realtime.standing.reads", "read"));
            Assert.Equal(0, host.Ledger.Reads);
        }
        finally
        {
            foreach (var lobby in lobbies)
            {
                lobby.Dispose();
            }
        }
    }

    [Fact]
    public async Task The_wait_for_a_lane_counts_against_the_same_budget_a_lobby_login_is_held_one_budget_from_its_own_start_however_late_its_lane_came()
    {
        await using var host = await RoomHost.StartAsync();
        var hang = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        host.Bench.Book.Hold = hang.Task;
        var lobbies = new List<RoomClient>();
        try
        {
            // Four logins at once: their reads hang, and hold the four lanes.
            for (var player = 1001; player <= 1004; player++)
            {
                var lobby = await host.ConnectAsync(player, lobby: true);
                lobbies.Add(lobby);
                await lobby.SendAsync(ClientFrames.LogIn(TableWire.Zone, RoomIdentity.Signature(player)));
                await StagedClock.InRealTimeAsync(() => host.Bench.Book.Reading == player - 1000, () => "A login never came to its standing.");
            }

            // Two seconds later a fifth: it waits for a lane. Its session is up (it answers a ping), and from here its
            // LogIn sets two budgets on the clock: its signature's read, then its standing's — the one it waits within.
            // The host's own loops (the games' drivers and narrators) sleep on this clock too, and a step wakes them: the
            // clock is let fall quiet before and after it, so the budgets counted below are the fifth's alone.
            await QuietAsync(host.Clock);
            host.Clock.Advance(TimeSpan.FromSeconds(2));
            await QuietAsync(host.Clock);
            var fifth = await host.ConnectAsync(1005, lobby: true);
            await fifth.SendAsync(ClientFrames.Ping(1));
            Assert.Equal("[6,1]", (await fifth.NextAsync()).ToJsonString());
            var set = host.Clock.Set;
            await fifth.SendAsync(ClientFrames.LogIn(TableWire.Zone, RoomIdentity.Signature(1005)));
            await StagedClock.InRealTimeAsync(
                () => host.Identity.Authentications == 5 && host.Clock.Set >= set + 2,
                () => $"The fifth login never came to wait for its standing ({host.Identity.Authentications} authenticated, {host.Clock.Set - set} budgets set).");
            Assert.Equal(set + 2, host.Clock.Set);
            Assert.Equal((4, 4), (host.Bench.Book.Reading, host.Bench.Book.Standings.Count));

            // The budget of the four ends: they are answered without their standing, and their lanes are free.
            host.Clock.Advance(DatabaseWork.DatabaseBudget - TimeSpan.FromSeconds(2));
            foreach (var lobby in lobbies)
            {
                Assert.Equal("[1,true]", (await lobby.NextAsync()).ToJsonString());
                Assert.False((await lobby.NextAsync(TableWire.UserInfo)).ContainsKey("lr"));
            }

            // The fifth has a lane now, three seconds into ITS budget: it asks — and that read hangs as the others did.
            await StagedClock.InRealTimeAsync(() => host.Bench.Book.Reading == 1, () => "The fifth login never got a lane.");
            host.Clock.Advance(TimeSpan.FromSeconds(2) - TimeSpan.FromMilliseconds(1));
            await fifth.SendAsync(ClientFrames.Ping(2));
            Assert.Equal("[6,2]", (await fifth.NextAsync()).ToJsonString());

            // One budget after its OWN LogIn began — not one budget after its lane came — it is answered too.
            host.Clock.Advance(TimeSpan.FromMilliseconds(1));
            Assert.Equal("[1,true]", (await fifth.NextAsync()).ToJsonString());
            Assert.False((await fifth.NextAsync(TableWire.UserInfo)).ContainsKey("lr"));
            Assert.Equal(5, host.Realtime.Sum("realtime.standing.reads", "unread"));
            Assert.Equal(0, host.Realtime.Sum("realtime.standing.reads", "read"));
            lobbies.Add(fifth);
        }
        finally
        {
            hang.SetResult();
            foreach (var lobby in lobbies)
            {
                lobby.Dispose();
            }
        }
    }

    [Fact]
    public async Task A_lobby_login_does_not_wait_past_its_budget_for_a_lane_that_reads_which_never_come_back_hold()
    {
        // Four statements on connections that died without a reset: they do not come back when given up, and hold their
        // lanes (bounding THEM is their store's: its statements carry a time-out of their own).
        await using var host = await RoomHost.StartAsync();
        var back = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        host.Bench.Book.Hold = back.Task;
        host.Bench.Book.Deaf = true;
        var stuck = new List<RoomClient>();
        try
        {
            for (var player = 1001; player <= 1004; player++)
            {
                var lobby = await host.ConnectAsync(player, lobby: true);
                stuck.Add(lobby);
                await lobby.SendAsync(ClientFrames.LogIn(TableWire.Zone, RoomIdentity.Signature(player)));
                await StagedClock.InRealTimeAsync(() => host.Bench.Book.Reading == player - 1000, () => "A login never came to its standing.");
            }

            // A fifth login finds no lane. Its session is up, and its LogIn sets two budgets on the clock (its
            // signature's read, its standing's): one database budget later it is answered, never having had a lane.
            using var fifth = await host.ConnectAsync(1005, lobby: true);
            await fifth.SendAsync(ClientFrames.Ping(1));
            Assert.Equal("[6,1]", (await fifth.NextAsync()).ToJsonString());
            var set = host.Clock.Set;
            await fifth.SendAsync(ClientFrames.LogIn(TableWire.Zone, RoomIdentity.Signature(1005)));
            await StagedClock.InRealTimeAsync(
                () => host.Identity.Authentications == 5 && host.Clock.Set >= set + 2,
                () => $"The fifth login never came to wait for its standing ({host.Identity.Authentications} authenticated, {host.Clock.Set - set} budgets set).");

            host.Clock.Advance(DatabaseWork.DatabaseBudget);
            Assert.Equal("[1,true]", (await fifth.NextAsync()).ToJsonString());
            Assert.False((await fifth.NextAsync(TableWire.UserInfo)).ContainsKey("lr"));
            Assert.Equal(4, host.Bench.Book.Standings.Count);
            Assert.Equal(4, host.Bench.Book.Reading);
            Assert.Equal(1, host.Logs.Count(line => line.StartsWith("A lobby LogIn could not read where its player stands with the card tables (no answer within the database budget)", StringComparison.Ordinal)));
        }
        finally
        {
            back.SetResult();
            foreach (var lobby in stuck)
            {
                lobby.Dispose();
            }
        }
    }

    [Theory]
    [MemberData(nameof(Codecs))]
    public async Task Notices_that_could_not_be_marked_shown_never_close_the_lobby_they_are_only_read_once_more(bool json)
    {
        await using var host = await RoomHost.StartAsync();
        host.Fund(1001);
        host.Bench.Book.Notify(1001, VoidedWords);
        host.Bench.Book.ThrowAtMarks = new InvalidOperationException("The card tables' store is broken.");
        using var lobby = await host.ConnectAsync(1001, json, lobby: true);

        // The answer is in the send queue when the marking fails: the login stands, and its socket lives.
        await RoomHost.LogInAsync(lobby);
        Assert.Equal(VoidedWords, (string)Assert.Single(await lobby.FlushAsync())[1]!["mgs"]!);
        Assert.Equal(1, host.Logs.Count(line => line.StartsWith("The notices a LogIn showed could not be marked shown (InvalidOperationException: The card tables' store is broken.)", StringComparison.Ordinal)));

        // At the worst the player reads the words once more — and then they are marked.
        host.Bench.Book.ThrowAtMarks = null;
        await RoomHost.LogInAsync(lobby);
        Assert.Equal(VoidedWords, (string)Assert.Single(await lobby.FlushAsync())[1]!["mgs"]!);
        Assert.Single(host.Bench.Book.Marked);
        await RoomHost.LogInAsync(lobby);
        Assert.Empty(await lobby.FlushAsync());
    }

    /// <summary>
    /// Returns once nothing sleeps down or arms on <paramref name="clock"/> for a while: every loop a step woke has gone
    /// back to sleep. The clock only moves when a test moves it, so from then on what is set on it is the test's own doing.
    /// </summary>
    private static async Task QuietAsync(StagedClock clock)
    {
        var (asleep, set) = (clock.Asleep, clock.Set);
        for (var still = 0; still < 10;)
        {
            await Task.Delay(20, TestContext.Current.CancellationToken);
            if (clock.Asleep == asleep && clock.Set == set)
            {
                still++;
            }
            else
            {
                (asleep, set, still) = (clock.Asleep, clock.Set, 0);
            }
        }
    }
}
