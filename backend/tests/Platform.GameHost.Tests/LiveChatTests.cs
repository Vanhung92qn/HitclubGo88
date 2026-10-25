using Microsoft.Extensions.Time.Testing;
using Platform.GameHost.Games.TaiXiu;
using Platform.Infrastructure.Games.TaiXiu;

namespace Platform.GameHost.Tests;

/// <summary>
/// Which chat lines are told live under the cap of four a second, read by read on a clock the test moves (review P5.6
/// round 2, NR-1 and NR-2; the narrator's second batch, N2R-1). The narrator reads the chat with the round, every 250 ms,
/// and a read takes a moment: 252 ms from one read to the next here, as the review counted — four reads span a little
/// more than a second, so the places of a second free at every fourth read once the cap is reached.
/// </summary>
public sealed class LiveChatTests
{
    /// <summary>
    /// The review's capture (N2R-1). Fifteen accounts, each inside its budget of a line every 3 s, write together: a
    /// volley before every 12th read. Another player writes before every <paramref name="playerEvery"/>th read. Told "the
    /// oldest line first, while among the newest fifteen", NONE of that player's lines was ever told: each volley dropped
    /// what waited and took the places of the next three seconds. Sixteen writers now share the four places of a second:
    /// each is told a line a lap, a lap is four seconds — the player who speaks no more often than that is told every
    /// line, and one who speaks more often (every 2 s, the review's player: more often than its own budget would let
    /// it) is told a line a lap all the same: 151 in ten minutes, like each of the fifteen.
    /// </summary>
    [Theory]
    [InlineData(8, 300, 151, 150)]
    [InlineData(12, 200, 151, 150)]
    [InlineData(16, 150, 150, 150)]
    [InlineData(20, 120, 120, 152)]
    public async Task Fifteen_accounts_writing_in_volleys_take_fifteen_turns_of_a_lap_and_no_more(int playerEvery, int written, int told, int eachAccount)
    {
        const int Player = 1;
        var room = new ChatRoom();
        var lines = new List<long>();
        // Ten minutes of it.
        for (var read = 0; read < 2_400; read++)
        {
            if (read % playerEvery == 4)
            {
                lines.Add(room.Write(Player));
            }

            if (read % 12 == 0)
            {
                for (var account = 0; account < 15; account++)
                {
                    room.Write(100 + account);
                }
            }

            await room.ReadAsync();
        }

        await room.DrainAsync();

        Assert.Equal(written, lines.Count);
        Assert.Equal(told, lines.Count(room.ToldLive.ContainsKey));
        // Each of the fifteen is told a line a lap as well (one more for those the last lap reached) — and the places the
        // player leaves free.
        Assert.All(Enumerable.Range(100, 15), account => Assert.InRange(room.ToldTo(account), eachAccount, eachAccount + 1));
        // A delay, not a wait for ever: no line was told later than a line may wait.
        Assert.InRange(room.WorstDelay, TimeSpan.Zero, LiveChat.Wait);
        // And nothing vanished: every line of the player's was told or handed back to it.
        Assert.All(lines, line => Assert.True(room.ToldLive.ContainsKey(line) || room.HandedBack.Contains(line)));
    }

    /// <summary>
    /// Round 2's scenario (NR-1): twelve accounts at their budgets write in turn, one line before every read — four a
    /// second, the whole cap — and another player writes before every <paramref name="playerEvery"/>th read. Thirteen
    /// writers: a lap is 3.3 s. (Under "the oldest line first" this player was told 298 of 300 at one line every 2 s —
    /// by taking the places of twelve accounts that each wrote less often than it did.)
    /// </summary>
    [Theory]
    [InlineData(8, 300, 186)]
    [InlineData(12, 200, 186)]
    [InlineData(14, 172, 172)]
    public async Task Twelve_accounts_at_their_budgets_share_the_places_with_another_player_a_line_a_lap_each(int playerEvery, int written, int told)
    {
        const int Player = 1;
        var room = new ChatRoom();
        var lines = new List<long>();
        for (var read = 0; read < 2_400; read++)
        {
            if (read % playerEvery == 4)
            {
                lines.Add(room.Write(Player));
            }

            room.Write(100 + (read % 12));
            await room.ReadAsync();
        }

        await room.DrainAsync();

        Assert.Equal(written, lines.Count);
        Assert.Equal(told, lines.Count(room.ToldLive.ContainsKey));
        Assert.InRange(room.WorstDelay, TimeSpan.Zero, LiveChat.Wait);
    }

    [Fact]
    public async Task A_line_over_the_cap_waits_and_is_told_as_its_second_frees_a_place()
    {
        var room = new ChatRoom();
        for (var writer = 1; writer <= 7; writer++)
        {
            room.Write(writer);
        }

        var first = await room.ReadAsync(TimeSpan.Zero);
        Assert.Equal([1, 2, 3, 4], Ids(first.Live));
        Assert.Equal([5, 6, 7], Ids(first.Waiting));
        Assert.Empty(first.Held);
        // What a snapshot carries is what was told: a line that waits is not in it — it would be shown twice.
        Assert.Equal([1, 2, 3, 4], Ids(first.History));

        // Nothing 999 ms later; the next places a millisecond after that.
        Assert.Empty((await room.ReadAsync(TimeSpan.FromMilliseconds(999))).Live);
        room.Write(8);
        var second = await room.ReadAsync(TimeSpan.FromMilliseconds(1));
        Assert.Equal([5, 6, 7, 8], Ids(second.Live));
        Assert.Empty(second.Waiting);
        Assert.Equal([1, 2, 3, 4, 5, 6, 7, 8], Ids(second.History));
    }

    /// <summary>
    /// The places of a second go to WRITERS: one who has four lines waiting is told one of them before a writer who has
    /// one, written after all four — and then the writer told longest ago, whatever it has waiting.
    /// </summary>
    [Fact]
    public async Task A_free_place_goes_to_the_writer_told_longest_ago_for_its_oldest_line_not_to_the_oldest_line()
    {
        const int A = 1, B = 2, C = 3, D = 4;
        var room = new ChatRoom();
        long[] a = [room.Write(A), room.Write(A), room.Write(A), room.Write(A)];
        var b = room.Write(B);
        var c = room.Write(C);

        // Four places, three writers: each its oldest line, then the first of them again.
        var first = await room.ReadAsync(TimeSpan.Zero);
        Assert.Equal([a[0], a[1], b, c], Ids(first.Live));
        Assert.Equal([a[2], a[3]], Ids(first.Waiting));

        // A second later A, told twice then, is the writer told last; D was never told. Five lines, four places.
        var b2 = room.Write(B);
        var c2 = room.Write(C);
        var d = room.Write(D);
        var second = await room.ReadAsync(TimeSpan.FromSeconds(1));
        Assert.Equal([a[2], b2, c2, d], Ids(second.Live));
        Assert.Equal([a[3]], Ids(second.Waiting));
    }

    /// <summary>
    /// A line waits by its AGE, on the clock of the database that stamped it — not for as long as few lines were written
    /// after it. Thirty writers at once: twenty are told in the five seconds a line may wait; the other ten are handed
    /// back, each for its writer's zones alone, and never told live.
    /// </summary>
    [Fact]
    public async Task A_line_that_waited_longer_than_a_line_may_is_handed_back_for_its_writer_and_never_told_live()
    {
        var room = new ChatRoom();
        for (var writer = 1; writer <= 30; writer++)
        {
            room.Write(writer);
        }

        // Reads 252 ms apart: four lines at the first, four more at every fourth read after it.
        var held = new List<ChatLineRecord>();
        for (var read = 1; read <= 19; read++)
        {
            Assert.Empty((await room.ReadAsync()).Held);
        }

        Assert.Equal([.. Enumerable.Range(1, 20).Select(id => (long)id)], room.Order);
        // The twentieth read is 5.04 s after they were written.
        var late = await room.ReadAsync();
        held.AddRange(late.Held);
        Assert.Equal([.. Enumerable.Range(21, 10).Select(id => (long)id)], Ids(held));
        Assert.All(held, line => Assert.Equal(line.Id, line.PlayerId));
        Assert.Empty(late.Live);
        Assert.Empty(late.Waiting);

        // The next place is free, and nothing is told: what was handed back does not come back.
        Assert.Empty((await room.ReadAsync(TimeSpan.FromSeconds(1))).Live);
        Assert.Equal(20, room.ToldLive.Count);
    }

    /// <summary>
    /// The narrator reads every line written, the oldest first — not the newest fifteen: a volley hides nothing from it. A
    /// player writes; fifty accounts fire both their tokens a moment later, a hundred lines inside one read interval.
    /// Reading the newest fifteen, that player's line was read by nobody: not told, and not even handed back to its writer.
    /// </summary>
    [Fact]
    public async Task A_volley_inside_one_read_interval_hides_no_line_written_before_it()
    {
        var room = new ChatRoom();
        var written = room.Write(1);
        for (var account = 0; account < 50; account++)
        {
            room.Write(100 + account);
            room.Write(100 + account);
        }

        var turn = await room.ReadAsync(TimeSpan.Zero);

        Assert.Contains(written, Ids(turn.Live));
        Assert.Equal(LiveChat.ReadBound - TaiXiuNarrator.ChatLinesPerSecond, turn.Waiting.Length);
        // The rest is read at the next read, oldest first: nothing is skipped.
        await room.ReadAsync();
        Assert.Equal(101, room.Read);
        Assert.Equal(0, room.Skipped);
    }

    /// <summary>
    /// Beyond what the reads of a line's five seconds can take — more than 256 lines a second, for seconds — the narrator
    /// could only ever read lines too old to tell. It skips ahead to the newest, and says how many lines it never read.
    /// </summary>
    [Fact]
    public async Task Under_more_lines_than_it_can_read_while_they_are_young_the_narrator_skips_ahead_and_counts_what_it_skipped()
    {
        var room = new ChatRoom();
        for (var line = 0; line < 2_000; line++)
        {
            room.Write(1_000 + line);
        }

        // The oldest sixty-four, and 1,936 behind them: more than the next twenty reads can take.
        var first = await room.ReadAsync(TimeSpan.Zero);
        Assert.Equal([1, 2, 3, 4], Ids(first.Live));
        Assert.Equal(0, first.Skipped);
        Assert.True(first.Reading.Newest);

        var second = await room.ReadAsync();
        Assert.Equal(2_000 - (2 * LiveChat.ReadBound), second.Skipped);
        Assert.False(second.Reading.Newest);
        Assert.Equal(2 * LiveChat.ReadBound, room.Read);

        // From there it reads on: a line written now is read, and nothing below what it took is looked for.
        var after = room.Write(1);
        var third = await room.ReadAsync();
        Assert.Contains(after, Ids(third.Waiting.Concat(third.Live)));
        Assert.Equal(0, third.Skipped);
        Assert.Equal((2 * LiveChat.ReadBound) + 1, room.Read);
    }

    /// <summary>
    /// A line becomes visible when its INSERT commits, not in the order of the ids: one another connection committed late
    /// is under an id below lines already read. It is read all the same — as long as no more than
    /// <see cref="LiveChat.LateCommits"/> newer lines were read meanwhile.
    /// </summary>
    [Theory]
    [InlineData(LiveChat.LateCommits, true)]
    [InlineData(LiveChat.LateCommits + 1, false)]
    public async Task A_line_committed_after_lines_with_higher_ids_were_read_is_read_while_it_is_among_the_newest_ids_looked_under(int newerRead, bool read)
    {
        var room = new ChatRoom();
        var late = room.Reserve();
        for (var line = 0; line < newerRead; line++)
        {
            room.Write(100 + line);
            await room.ReadAsync(TimeSpan.FromSeconds(2));
        }

        room.WriteLate(late, playerId: 1);
        var turn = await room.ReadAsync(TimeSpan.FromSeconds(2));

        Assert.Equal(read ? [late] : [], Ids(turn.Live));
        Assert.InRange(room.MostSeen, 0, LiveChat.LateCommits);
    }

    /// <summary>One writer's lines over the bound of a writer: the oldest of those that still wait are handed back.</summary>
    [Fact]
    public async Task A_writer_with_more_lines_waiting_than_a_writer_may_have_gets_its_oldest_back()
    {
        var room = new ChatRoom();
        for (var line = 1; line <= 9; line++)
        {
            room.Write(1);
        }

        // Nobody else waits: the writer's four oldest are told; of the five left, four may wait.
        var turn = await room.ReadAsync(TimeSpan.Zero);

        Assert.Equal([1, 2, 3, 4], Ids(turn.Live));
        Assert.Equal([5], Ids(turn.Held));
        Assert.Equal([6, 7, 8, 9], Ids(turn.Waiting));
        Assert.Equal(LiveChat.WaitingPerWriter, turn.Waiting.Length);
    }

    /// <summary>
    /// More lines waiting than the bound in all: the lines LAST in the order of telling are handed back at once — they
    /// could not have been told before they were too old — and who is told does not change.
    /// </summary>
    [Fact]
    public async Task With_more_lines_waiting_than_may_wait_in_all_the_lines_last_in_the_order_of_telling_are_handed_back()
    {
        var room = new ChatRoom();
        for (var writer = 1; writer <= 300; writer++)
        {
            room.Write(writer);
        }

        // Sixty-four lines a read: 252 wait after the fourth read; the fifth reads the last 44 and tells four more.
        for (var read = 1; read <= 4; read++)
        {
            Assert.Empty((await room.ReadAsync()).Held);
        }

        var fifth = await room.ReadAsync();

        Assert.Equal([5, 6, 7, 8], Ids(fifth.Live));
        Assert.Equal(LiveChat.WaitingInAll, fifth.Waiting.Length);
        Assert.Equal([.. Enumerable.Range(265, 36).Select(id => (long)id)], Ids(fifth.Held));
    }

    /// <summary>
    /// The last telling of no more than <see cref="LiveChat.WritersRemembered"/> writers is remembered. One forgotten
    /// counts as never told: among those, the older line goes first.
    /// </summary>
    [Fact]
    public async Task A_writer_told_longer_ago_than_this_host_remembers_counts_as_never_told()
    {
        var room = new ChatRoom();
        // The first writer, then as many others as are remembered: each told as it writes.
        for (var writer = 1; writer <= LiveChat.WritersRemembered + 1; writer++)
        {
            room.Write(writer);
            Assert.Single((await room.ReadAsync(TimeSpan.FromSeconds(1))).Live);
        }

        // Five lines, four places: the first writer's line is the oldest of the five — and the first writer, forgotten, is
        // as much "never told" as the four it has never seen.
        var first = room.Write(1);
        for (var writer = 0; writer < 4; writer++)
        {
            room.Write(1_000_000 + writer);
        }

        var turn = await room.ReadAsync(TimeSpan.FromSeconds(1));

        Assert.Contains(first, Ids(turn.Live));
        Assert.Single(turn.Waiting);
    }

    /// <summary>A turn the narrator could not tell — a fault before the change is shown — is taken again: nothing was spent.</summary>
    [Fact]
    public void A_turn_counts_only_once_it_was_told()
    {
        var time = new FakeTimeProvider(DateTimeOffset.UnixEpoch);
        var chat = new LiveChat(time);
        var read = new ChatRead(
            [.. Enumerable.Range(1, 6).Select(id => new ChatLineRecord(id, id, $"p{id}", $"line {id}", DateTimeOffset.UnixEpoch))], DateTimeOffset.UnixEpoch, 0);

        var untold = chat.Next([], read);
        var again = chat.Next([], read);

        Assert.Equal([1, 2, 3, 4], Ids(untold.Live));
        Assert.Equal(Ids(untold.Live), Ids(again.Live));
        Assert.Equal(0, chat.Waiting);
        Assert.Empty(chat.Reading.Seen);
        chat.Told(again);
        Assert.Equal(2, chat.Waiting);
        Assert.Equal([1, 2, 3, 4, 5, 6], chat.Reading.Seen);
        // The same second: the two that wait are not told, and the writers told are remembered as told.
        Assert.Empty(chat.Next(again.History, new ChatRead([], DateTimeOffset.UnixEpoch, 0)).Live);
    }

    private static long[] Ids(IEnumerable<ChatLineRecord> lines) => [.. lines.Select(line => line.Id)];
}
