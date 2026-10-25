using System.Net.WebSockets;
using Platform.GameHost.Games.TaiXiu;

namespace Platform.GameHost.Tests;

/// <summary>
/// The chat lines told live (review P5.6, N-1): each is a frame for every zone watching, so at most four in any one second
/// are told; the others wait their turn while they are young — a place goes to the writer told longest ago — and join the
/// history a snapshot carries when they are told, not before (round 2, NR-1 and NR-2; the narrator's second batch, N2R-1
/// and N2R-3). The policy itself is <see cref="LiveChatTests"/>' and <see cref="LiveChatPolicyTests"/>'.
/// </summary>
public sealed partial class TaiXiuNarratorTests
{
    /// <summary>
    /// Fifteen lines between two reads are sixty a second — one account's sockets at their budget, or a lively room. A zone
    /// was told all fifteen; with 10,000 zones watching that was 600,000 frames a second.
    /// </summary>
    [Fact]
    public async Task At_most_four_chat_lines_a_second_are_told_live_and_the_others_wait_their_turn_while_they_are_young()
    {
        var rounds = new ScriptedRounds();
        rounds.Show(OpenRound(80));
        var chat = new ScriptedChat();
        var clock = new SteppedClock(Opened + TimeSpan.FromSeconds(10));
        using var metrics = new TaiXiuMetrics(TestMeterFactory.Shared);
        using var recorder = new MeterRecorder(metrics.Meter);
        await using var harness = await NarratorHarness.StartedAsync(rounds, clock, chat, metrics);
        var zone = await harness.SubscribeAsync(9);

        chat.WriteAll(Lines(1, 15));
        Assert.Equal(Told(1, 4), await zone.TurnAsync());

        // Nothing more is told live in that second — nor 999 ms later. A snapshot carries the four that were told.
        Assert.EndsWith(""","cH":[""" + Kept(1, 4) + "]}]", (await harness.SubscribeAsync(1_000)).Snapshot, StringComparison.Ordinal);
        clock.Advance(TimeSpan.FromMilliseconds(999));
        Assert.True(await zone.NothingToldAsync(), "More than four lines were told live within a second.");

        // A millisecond later the second has room again: the lines that waited, the oldest first. None was dropped.
        clock.Advance(TimeSpan.FromMilliseconds(1));
        Assert.Equal(Told(5, 4), await zone.TurnAsync());
        Assert.Equal(0, recorder.Sum("taixiu.chat.held"));

        // Five seconds on, lines 9 to 15 have waited longer than a line may: these seven, and only these, are counted as
        // held — and none of them is told, though the second has room. The lines written now are.
        clock.Advance(LiveChat.Wait);
        await EventuallyAsync(() => recorder.Sum("taixiu.chat.held") > 0);
        Assert.Equal(7, recorder.Sum("taixiu.chat.held"));
        chat.WriteAll(Lines(16, 15));
        Assert.Equal(Told(16, 4), await zone.TurnAsync());
    }

    /// <summary>
    /// The narrator's second batch, N2R-1 — the review's sequence. Fifteen accounts, each inside its budget, write
    /// together; another player writes a second later; three seconds after the first volley the fifteen write again. A read
    /// saw the newest fifteen lines and nothing older, and a line waited only while it was among them: the second volley
    /// WAS the newest fifteen. The player's line was dropped — told to its writer alone — and the room got the volley's.
    /// For ever, every three seconds. Read like every line written, it waits while it is young, and its writer, never
    /// told, comes before every account told since the first volley.
    /// </summary>
    [Fact]
    public async Task A_volley_of_fifteen_accounts_every_three_seconds_does_not_keep_another_players_line_out_of_the_live_chat()
    {
        var rounds = new ScriptedRounds();
        rounds.Show(OpenRound(83));
        var chat = new ScriptedChat();
        var clock = new SteppedClock(Opened + TimeSpan.FromSeconds(10));
        using var metrics = new TaiXiuMetrics(TestMeterFactory.Shared);
        using var recorder = new MeterRecorder(metrics.Meter);
        await using var harness = await NarratorHarness.StartedAsync(rounds, clock, chat, metrics);
        var zone = await harness.SubscribeAsync(9);
        var player = await harness.SubscribeAsync(7);

        // t = 0: the volley. Four are told; eleven wait.
        chat.WriteAll(Volley(1));
        Assert.Equal(VolleyTold(1, 1, 4), await zone.TurnAsync());

        // t = 1 s: the player's line — the narrator reads it with the clock's new second. Eleven of the volley's are
        // older: four of them have this second's places, four the next's.
        await TogetherAsync(chat, () =>
        {
            clock.Advance(TimeSpan.FromSeconds(1));
            chat.Write("honest", "tài đi", by: 7);
        });
        Assert.Equal(VolleyTold(1, 5, 4), await zone.TurnAsync());
        clock.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal(VolleyTold(1, 9, 4), await zone.TurnAsync());

        // t = 3 s: the fifteen again, their budgets refilled. The places go to the writers never told — the first
        // volley's last three and the player — before any account told in the last three seconds.
        await TogetherAsync(chat, () =>
        {
            clock.Advance(TimeSpan.FromSeconds(1));
            chat.WriteAll(Volley(2));
        });
        string[] lastAndThePlayers = [.. VolleyTold(1, 13, 3), """[5,{"cmd":1011,"fu":"honest","mgs":"tài đi"}]"""];
        Assert.Equal(lastAndThePlayers, await zone.TurnAsync());

        // The player's own zone was told with the room — sixteen lines, its own once: nothing was handed back to it alone.
        var own = await player.TurnAsync();
        Assert.Equal(16, own.Length);
        Assert.Single(own, frame => frame.Contains("""fu":"honest",""", StringComparison.Ordinal));
        Assert.Equal(0, recorder.Sum("taixiu.chat.held"));

        // The second volley in its turn: the accounts told longest ago first.
        clock.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal(VolleyTold(2, 1, 4), await zone.TurnAsync());
    }

    /// <summary>
    /// The narrator's second batch, N2R-3. The history a snapshot carries held every line READ, told or not: a zone that
    /// took a snapshot while lines waited was shown them (<c>cH</c> fills the box), and then each of them again as its
    /// second came — the client appends every 1011 it is sent. The history holds what was told.
    /// </summary>
    [Fact]
    public async Task A_zone_that_takes_a_snapshot_while_lines_wait_is_shown_each_line_once()
    {
        var rounds = new ScriptedRounds();
        rounds.Show(OpenRound(85));
        var chat = new ScriptedChat();
        var clock = new SteppedClock(Opened + TimeSpan.FromSeconds(10));
        await using var harness = await NarratorHarness.StartedAsync(rounds, clock, chat);
        var zone = await harness.SubscribeAsync(9);
        chat.WriteAll(Lines(1, 9));
        Assert.Equal(Told(1, 4), await zone.TurnAsync());

        // Five lines wait. The zone that subscribes now is shown the four told — and the five as they are told.
        var late = await harness.SubscribeAsync(8);
        Assert.EndsWith(""","cH":[""" + Kept(1, 4) + "]}]", late.Snapshot, StringComparison.Ordinal);
        clock.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal(Told(5, 4), await late.TurnAsync());
        clock.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal(Told(9, 1), await late.TurnAsync());

        Assert.EndsWith(""","cH":[""" + Kept(1, 9) + "]}]", (await harness.SubscribeAsync(6)).Snapshot, StringComparison.Ordinal);
    }

    /// <summary>
    /// Review P5.6 round 2, NR-2. The client shows a player nothing of its own line until the server sends it back
    /// (TaiXiuChatView.ts:155-165 clears the box and appends nothing; TaiXiuMessageHandler.ts:142-145 is the only way in).
    /// A line that waited until it could no longer be told was told to nobody: its writer saw an emptied box, no line, and
    /// no word why. It is told to its writer's own zones — every tab, each in its codec — and to nobody else; and it
    /// stays in the box of its writer's zones, a snapshot's too, which nobody else's shows.
    /// </summary>
    [Fact]
    public async Task A_line_that_waited_longer_than_a_line_may_is_told_to_its_writers_own_zones_and_to_nobody_else()
    {
        var rounds = new ScriptedRounds();
        rounds.Show(OpenRound(84));
        var chat = new ScriptedChat();
        var clock = new SteppedClock(Opened + TimeSpan.FromSeconds(10));
        using var metrics = new TaiXiuMetrics(TestMeterFactory.Shared);
        using var recorder = new MeterRecorder(metrics.Meter);
        await using var harness = await NarratorHarness.StartedAsync(rounds, clock, chat, metrics);
        var writer = await harness.SubscribeAsync(7);
        var tab = await harness.SubscribeAsync(7, WebSocketMessageType.Text);
        var other = await harness.SubscribeAsync(9);

        // Fifteen lines at once; the fifth and the tenth are player 7's. Four are told; eleven wait.
        chat.WriteAll(Lines(1, 15).Select((line, index) => (index is 4 or 9 ? 7L : 0L, line.From, line.Body)));
        Assert.Equal(Told(1, 4), await writer.TurnAsync());
        Assert.Equal(Told(1, 4), await tab.TurnAsync());
        Assert.Equal(Told(1, 4), await other.TurnAsync());

        // Longer than a line may wait, and five more lines — both seen by one read of the narrator: the eleven are too
        // old to tell, and four places are free. Player 7's zones take its two lines first, then the four lines everyone
        // is told; the other zone's turn is those four, and it never has lines 5 and 10.
        await TogetherAsync(chat, () =>
        {
            clock.Advance(LiveChat.Wait + TimeSpan.FromMilliseconds(1));
            chat.WriteAll(Lines(16, 5));
        });
        string[] ownThenEveryones = [.. Told(5, 1), .. Told(10, 1), .. Told(16, 4)];
        Assert.Equal(ownThenEveryones, await writer.TurnAsync());
        Assert.Equal(ownThenEveryones, await tab.TurnAsync());
        Assert.Equal(Told(16, 4), await other.TurnAsync());
        await EventuallyAsync(() => recorder.Sum("taixiu.chat.held") > 0);
        Assert.Equal(11, recorder.Sum("taixiu.chat.held"));

        // A snapshot replaces the box: player 7's carries its own two lines where its zones were sent them; another
        // player's carries what the room was told.
        Assert.EndsWith(
            ""","cH":[""" + Kept(1, 4) + "," + Kept(5, 1) + "," + Kept(10, 1) + "," + Kept(16, 4) + "]}]",
            (await harness.SubscribeAsync(7)).Snapshot,
            StringComparison.Ordinal);
        Assert.EndsWith(""","cH":[""" + Kept(1, 4) + "," + Kept(16, 4) + "]}]", (await harness.SubscribeAsync(8)).Snapshot, StringComparison.Ordinal);

        // The last line waits a second, and is told to them all; player 7's box still holds its own two.
        clock.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal(Told(20, 1), await writer.TurnAsync());
        Assert.Equal(Told(20, 1), await other.TurnAsync());
        Assert.EndsWith(
            ""","cH":[""" + Kept(1, 4) + "," + Kept(5, 1) + "," + Kept(10, 1) + "," + Kept(16, 5) + "]}]",
            (await harness.SubscribeAsync(7)).Snapshot,
            StringComparison.Ordinal);
    }

    /// <summary>
    /// A player's own chat is kept apart only while it differs from the room's: fifteen lines told after the line handed
    /// back to it, its box shows what every box shows, and its snapshot is the room's again.
    /// </summary>
    [Fact]
    public async Task A_players_own_chat_is_the_rooms_again_once_fifteen_lines_were_told_after_its_own()
    {
        var rounds = new ScriptedRounds();
        rounds.Show(OpenRound(86));
        var chat = new ScriptedChat();
        var clock = new SteppedClock(Opened + TimeSpan.FromSeconds(10));
        await using var harness = await NarratorHarness.StartedAsync(rounds, clock, chat);
        var writer = await harness.SubscribeAsync(7);

        // Five lines at once, the fifth player 7's: over the cap, it waits — longer than a line may.
        chat.WriteAll(Lines(1, 5).Select((line, index) => (index == 4 ? 7L : 0L, line.From, line.Body)));
        Assert.Equal(Told(1, 4), await writer.TurnAsync());
        clock.Advance(LiveChat.Wait + TimeSpan.FromMilliseconds(1));
        Assert.Equal(Told(5, 1), await writer.TurnAsync());
        Assert.EndsWith(""","cH":[""" + Kept(1, 5) + "]}]", (await harness.SubscribeAsync(7)).Snapshot, StringComparison.Ordinal);
        Assert.Equal(1, harness.Narrator.OwnChats);

        // Fifteen more, three a second.
        for (var first = 6; first < 21; first += 3)
        {
            clock.Advance(TimeSpan.FromSeconds(1));
            chat.WriteAll(Lines(first, 3));
            Assert.Equal(Told(first, 3), await writer.TurnAsync());
        }

        Assert.EndsWith(""","cH":[""" + Kept(6, 15) + "]}]", (await harness.SubscribeAsync(7)).Snapshot, StringComparison.Ordinal);
        Assert.Equal(0, harness.Narrator.OwnChats);
    }

    /// <summary>
    /// The own chats kept are bounded, whoever writes: with more players owed one than <see cref="TaiXiuNarrator.OwnChatsKept"/>,
    /// those kept longest leave — their next snapshot shows the room's lines, without the line nobody else was told.
    /// </summary>
    [Fact]
    public async Task No_more_own_chats_are_kept_than_the_bound_and_the_oldest_leave_first()
    {
        const int Over = 20;
        const int Lines = TaiXiuNarrator.ChatLinesPerSecond + TaiXiuNarrator.OwnChatsKept + Over;
        const long FirstPlayer = 1_000;
        var rounds = new ScriptedRounds();
        rounds.Show(OpenRound(89));
        var chat = new ScriptedChat();
        var clock = new SteppedClock(Opened + TimeSpan.FromSeconds(10));
        using var metrics = new TaiXiuMetrics(TestMeterFactory.Shared);
        using var recorder = new MeterRecorder(metrics.Meter);
        await using var harness = await NarratorHarness.StartedAsync(rounds, clock, chat, metrics);
        var zone = await harness.SubscribeAsync(9);

        // Each line by a player of its own: four are told, and every other waits longer than a line may.
        chat.WriteAll(Enumerable.Range(1, Lines).Select(i => (FirstPlayer + i, $"p{i}", $"line {i}")));
        Assert.Equal(Told(1, 4), await zone.TurnAsync());
        clock.Advance(LiveChat.Wait + TimeSpan.FromMilliseconds(1));
        await EventuallyAsync(() => recorder.Sum("taixiu.chat.held") == Lines - TaiXiuNarrator.ChatLinesPerSecond);

        Assert.Equal(TaiXiuNarrator.OwnChatsKept, harness.Narrator.OwnChats);
        // The writer of the last line still has its own; the first whose line was handed back no longer does.
        Assert.EndsWith(
            ""","cH":[""" + Kept(1, 4) + "," + Kept(Lines, 1) + "]}]", (await harness.SubscribeAsync(FirstPlayer + Lines)).Snapshot, StringComparison.Ordinal);
        Assert.EndsWith(""","cH":[""" + Kept(1, 4) + "]}]", (await harness.SubscribeAsync(FirstPlayer + 5)).Snapshot, StringComparison.Ordinal);
    }

    /// <summary>
    /// A chat line counts as told BEFORE it is offered to the zones (the narrator's second batch, N2R-7): a fault among
    /// the offers — none is expected — leaves it told. Counted after, the next read found the same line untold: the zones
    /// offered it before the fault were told it again, four times a second, for as long as the fault lasted.
    /// </summary>
    [Fact]
    public async Task A_chat_line_whose_offers_faulted_half_way_is_not_told_a_second_time()
    {
        var rounds = new ScriptedRounds();
        rounds.Show(OpenRound(87));
        var chat = new ScriptedChat();
        await using var harness = await NarratorHarness.StartedAsync(rounds, new SteppedClock(Opened + TimeSpan.FromSeconds(10)), chat);
        var first = await harness.SubscribeAsync(9);
        var faulty = await harness.SubscribeAsync(8);
        faulty.WakeFault = new InvalidDataException("a fault no path expects");

        chat.Write("writer", "tài");
        Assert.Equal(["""[5,{"cmd":1011,"fu":"writer","mgs":"tài"}]"""], await first.TurnAsync());

        // Three more reads of the chat, the fault still there: the line is not read again, nor told.
        var reads = chat.Reads;
        await EventuallyAsync(() => chat.Reads >= reads + 3);
        faulty.WakeFault = null;
        chat.Write("writer", "xỉu");

        Assert.Equal(["""[5,{"cmd":1011,"fu":"writer","mgs":"xỉu"}]"""], await first.TurnAsync());
        Assert.EndsWith(
            ""","cH":[{"fu":"writer","mgs":"tài"},{"fu":"writer","mgs":"xỉu"}]}]""", (await harness.SubscribeAsync(6)).Snapshot, StringComparison.Ordinal);
    }

    /// <summary>
    /// More lines than the narrator can read while they are young — two thousand inside one read interval: it reads the
    /// oldest sixty-four, then skips ahead to the newest. What it skipped was read by nobody, and is COUNTED.
    /// </summary>
    [Fact]
    public async Task Lines_the_narrator_skipped_under_a_flood_it_could_not_read_are_counted()
    {
        const int Written = 2_000;
        var rounds = new ScriptedRounds();
        rounds.Show(OpenRound(88));
        var chat = new ScriptedChat();
        using var metrics = new TaiXiuMetrics(TestMeterFactory.Shared);
        using var recorder = new MeterRecorder(metrics.Meter);
        await using var harness = await NarratorHarness.StartedAsync(rounds, new SteppedClock(Opened + TimeSpan.FromSeconds(10)), chat, metrics);
        var zone = await harness.SubscribeAsync(9);

        chat.WriteAll(Lines(1, Written));
        Assert.Equal(Told(1, 4), await zone.TurnAsync());

        await EventuallyAsync(() => recorder.Sum("taixiu.chat.unread") > 0);
        Assert.Equal(Written - (2 * LiveChat.ReadBound), recorder.Sum("taixiu.chat.unread"));
    }

    [Fact]
    public async Task The_second_a_chat_line_counts_against_moves_with_the_clock()
    {
        var rounds = new ScriptedRounds();
        rounds.Show(OpenRound(81));
        var chat = new ScriptedChat();
        var clock = new SteppedClock(Opened + TimeSpan.FromSeconds(10));
        await using var harness = await NarratorHarness.StartedAsync(rounds, clock, chat);
        var zone = await harness.SubscribeAsync(9);

        chat.WriteAll(Lines(1, 2));
        Assert.Equal(Told(1, 2), await zone.TurnAsync());
        clock.Advance(TimeSpan.FromMilliseconds(600));
        chat.WriteAll(Lines(3, 2));
        Assert.Equal(Told(3, 2), await zone.TurnAsync());

        // A second after the first two, they no longer count; the two told 400 ms ago still do: two more — the oldest of
        // the three written. The third has its place 600 ms later.
        clock.Advance(TimeSpan.FromMilliseconds(400));
        chat.WriteAll(Lines(5, 3));
        Assert.Equal(Told(5, 2), await zone.TurnAsync());
        clock.Advance(TimeSpan.FromMilliseconds(600));
        Assert.Equal(Told(7, 1), await zone.TurnAsync());
    }

    [Fact]
    public async Task A_clock_set_back_does_not_silence_the_chat()
    {
        var rounds = new ScriptedRounds();
        rounds.Show(OpenRound(82));
        var chat = new ScriptedChat();
        var clock = new SteppedClock(Opened + TimeSpan.FromSeconds(10));
        await using var harness = await NarratorHarness.StartedAsync(rounds, clock, chat);
        var zone = await harness.SubscribeAsync(9);
        chat.WriteAll(Lines(1, 4));
        Assert.Equal(Told(1, 4), await zone.TurnAsync());

        // The host's clock corrected an hour back: the four lines told "in the future" are not held against the next ones.
        clock.Advance(TimeSpan.FromHours(-1));
        chat.WriteAll(Lines(5, 1));

        Assert.Equal(Told(5, 1), await zone.TurnAsync());
    }

    /// <summary>The <paramref name="volley"/>th volley of fifteen accounts: a line each, written together.</summary>
    private static IEnumerable<(long By, string From, string Body)> Volley(int volley) =>
        Enumerable.Range(1, 15).Select(account => (100L + account, $"acc{account}", $"volley {volley}"));

    /// <summary>The 1011 frames of the <paramref name="volley"/>th volley's lines, from account <paramref name="first"/> onwards.</summary>
    private static string[] VolleyTold(int volley, int first, int count) =>
        [.. Enumerable.Range(first, count).Select(account => $$"""[5,{"cmd":1011,"fu":"acc{{account}}","mgs":"volley {{volley}}"}]""")];

    /// <summary>
    /// What <paramref name="happens"/> is seen by ONE read of the narrator, whole: its next read of the chat is held before
    /// it looks, while it does.
    /// </summary>
    private static async Task TogetherAsync(ScriptedChat chat, Action happens)
    {
        var hold = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        chat.Hold = hold;
        await EventuallyAsync(() => chat.Held == 1);
        happens();
        chat.Hold = null;
        hold.SetResult();
    }

    /// <summary>Lines <paramref name="first"/> onwards, as their writers wrote them.</summary>
    private static IEnumerable<(string From, string Body)> Lines(int first, int count) =>
        Enumerable.Range(first, count).Select(i => ($"p{i}", $"line {i}"));

    /// <summary>The 1011 frames of lines <paramref name="first"/> onwards.</summary>
    private static string[] Told(int first, int count) =>
        [.. Enumerable.Range(first, count).Select(i => $$"""[5,{"cmd":1011,"fu":"p{{i}}","mgs":"line {{i}}"}]""")];

    /// <summary>Lines <paramref name="first"/> onwards as a snapshot's history holds them.</summary>
    private static string Kept(int first, int count) =>
        string.Join(",", Enumerable.Range(first, count).Select(i => $$"""{"fu":"p{{i}}","mgs":"line {{i}}"}"""));

    /// <summary>
    /// The snapshot of a zone that subscribes once the narrator has read up to the line that ends with <paramref name="last"/>:
    /// the way to wait for lines that are kept without being told.
    /// </summary>
    private static async Task<string> SnapshotOnceKeptAsync(NarratorHarness harness, string last)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(5));
        while (true)
        {
            var snapshot = (await harness.SubscribeAsync(1_000)).Snapshot;
            if (snapshot.EndsWith($$""","mgs":"{{last}}"}]}]""", StringComparison.Ordinal))
            {
                return snapshot;
            }

            await Task.Delay(20, timeout.Token);
        }
    }
}
