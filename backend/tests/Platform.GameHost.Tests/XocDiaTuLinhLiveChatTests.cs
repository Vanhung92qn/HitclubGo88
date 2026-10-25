using Microsoft.Extensions.Time.Testing;
using Platform.GameHost.Games.XocDia.TuLinh;
using Platform.Infrastructure.Games.XocDia;

namespace Platform.GameHost.Tests;

/// <summary>
/// Which Xóc Đĩa chat lines are told to their rooms, read by read on a clock the test moves (<see cref="XocDiaTuLinhLiveChat"/>):
/// four a second in each room, the writer told longest ago first; a line too old or over a bound handed back to its writer;
/// and reading that finds the lines committed late and skips ahead when too far behind.
/// </summary>
public sealed class XocDiaTuLinhLiveChatTests
{
    private static readonly DateTimeOffset Start = new(2026, 10, 15, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void A_room_is_told_four_lines_a_second_the_others_wait_and_another_room_has_four_of_its_own()
    {
        var time = new FakeTimeProvider(Start);
        var chat = new XocDiaTuLinhLiveChat(time);
        chat.Begin(0);
        var lines = new Lines();
        for (var writer = 1; writer <= 7; writer++)
        {
            lines.Write(XocDiaTuLinhRoom.HoangKimLong, writer, Start);
        }

        for (var writer = 11; writer <= 14; writer++)
        {
            lines.Write(XocDiaTuLinhRoom.PhongBachHo, writer, Start);
        }

        var first = chat.Take(lines.Read(Start));
        Assert.Equal([1, 2, 3, 4, 8, 9, 10, 11], Ids(first.Live));
        Assert.Empty(first.Held);

        // Nothing 999 ms later; the three that waited a millisecond after that.
        time.Advance(TimeSpan.FromMilliseconds(999));
        Assert.Empty(chat.Take(lines.Read(Start.AddMilliseconds(999))).Live);
        time.Advance(TimeSpan.FromMilliseconds(1));
        var second = chat.Take(lines.Read(Start.AddSeconds(1)));
        Assert.Equal([5, 6, 7], Ids(second.Live));
        Assert.Empty(second.Held);
    }

    /// <summary>
    /// The places of a second go to the writer told longest ago, not to the oldest line: a writer who wrote four lines at
    /// once is told its first, then the one line of a writer never told, then its own again.
    /// </summary>
    [Fact]
    public void The_writer_told_longest_ago_goes_first_not_the_oldest_line()
    {
        var time = new FakeTimeProvider(Start);
        var chat = new XocDiaTuLinhLiveChat(time);
        chat.Begin(0);
        var lines = new Lines();
        for (var line = 0; line < 4; line++)
        {
            lines.Write(XocDiaTuLinhRoom.HoaChuTuoc, 1, Start);
        }

        lines.Write(XocDiaTuLinhRoom.HoaChuTuoc, 2, Start);

        var turn = chat.Take(lines.Read(Start));

        Assert.Equal([1, 2, 3, 5], Ids(turn.Live));
        Assert.Equal([1, 1, 1, 2], turn.Live.Select(line => line.PlayerId));
        time.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal([4], Ids(chat.Take(lines.Read(Start.AddSeconds(1))).Live));
    }

    /// <summary>
    /// A writer's lines over its bound leave at once, its oldest first; the lines that wait and grow too old leave when they
    /// are; each is handed back — for its writer's zones alone — never told to the room after that.
    /// </summary>
    [Fact]
    public void A_line_over_its_writers_bound_or_too_old_is_handed_back_and_never_told_after()
    {
        var time = new FakeTimeProvider(Start);
        var chat = new XocDiaTuLinhLiveChat(time);
        chat.Begin(0);
        var lines = new Lines();
        for (var line = 0; line < 9; line++)
        {
            lines.Write(XocDiaTuLinhRoom.HaiHuyenVu, 1, Start);
        }

        lines.Write(XocDiaTuLinhRoom.HaiHuyenVu, 2, Start);

        var first = chat.Take(lines.Read(Start));
        Assert.Equal([1, 2, 3, 10], Ids(first.Live));
        // Six of the first writer's wait: two over its bound of four.
        Assert.Equal([4, 5], Ids(first.Held));

        // Five seconds and a millisecond on — on the database's clock — what waited is too old.
        time.Advance(TimeSpan.FromSeconds(5));
        var later = chat.Take(lines.Read(Start + XocDiaTuLinhLiveChat.Wait + TimeSpan.FromMilliseconds(1)));
        Assert.Empty(later.Live);
        Assert.Equal([6, 7, 8, 9], Ids(later.Held));

        time.Advance(TimeSpan.FromSeconds(1));
        var after = chat.Take(lines.Read(Start.AddSeconds(7)));
        Assert.Empty(after.Live);
        Assert.Empty(after.Held);
    }

    /// <summary>
    /// Reading: every number read is remembered while it is among the newest <see cref="XocDiaTuLinhLiveChat.LateCommits"/> read —
    /// a line under it that commits late is still asked for — and a read too far behind skips ahead to the newest, counted.
    /// </summary>
    [Fact]
    public void Reading_goes_on_under_the_numbers_already_read_and_skips_ahead_when_too_far_behind()
    {
        var time = new FakeTimeProvider(Start);
        var chat = new XocDiaTuLinhLiveChat(time);
        chat.Begin(100);
        Assert.Equal(100, chat.After);
        Assert.Empty(chat.Seen);

        // 103 is not committed yet: 101, 102 and 104 are read, and the next read still asks above 100.
        var lines = new Lines(100);
        lines.Write(XocDiaTuLinhRoom.HoangKimLong, 1, Start);
        lines.Write(XocDiaTuLinhRoom.HoangKimLong, 2, Start);
        var late = lines.Write(XocDiaTuLinhRoom.HoangKimLong, 3, Start);
        lines.Write(XocDiaTuLinhRoom.HoangKimLong, 4, Start);
        Assert.Equal(0, chat.Take(lines.Read(Start, except: [late])).Skipped);
        Assert.Equal(100, chat.After);
        Assert.Equal([101, 102, 104], chat.Seen);
        Assert.Equal([late], Ids(chat.Take(lines.Read(Start, only: [late])).Live));
        Assert.Equal(100, chat.After);
        Assert.Equal([101, 102, 103, 104], chat.Seen);

        // 128 numbers are remembered: past them, reading goes on above the newest forgotten.
        for (var page = 0; page < 2; page++)
        {
            var next = new Lines(lines.Last);
            for (var line = 0; line < XocDiaTuLinhLiveChat.ReadBound; line++)
            {
                next.Write((XocDiaTuLinhRoom)(line % 4), 10 + line, Start);
            }

            chat.Take(next.Read(Start));
            lines = next;
        }

        Assert.Equal(232, lines.Last);
        Assert.Equal(104, chat.After);
        Assert.Equal(Enumerable.Range(105, 128).Select(id => (long)id), chat.Seen);

        // A full read with more than twenty reads' worth written after it: the next read takes the newest, the rest skipped.
        var behind = new Lines(lines.Last);
        for (var line = 0; line < XocDiaTuLinhLiveChat.ReadBound; line++)
        {
            behind.Write((XocDiaTuLinhRoom)(line % 4), 10 + line, Start);
        }

        var newest = behind.Last + XocDiaTuLinhLiveChat.SkipBeyond + 1;
        var skipped = chat.Take(behind.Read(Start, newest: newest));
        Assert.Equal(newest - XocDiaTuLinhLiveChat.ReadBound, chat.After);
        Assert.Empty(chat.Seen);
        Assert.Equal(chat.After - behind.Last, skipped.Skipped);
    }

    private static long[] Ids(IEnumerable<XocDiaChatLine> lines) => [.. lines.Select(line => line.Id)];

    /// <summary>Lines numbered from one past <paramref name="after"/>, each written at the given moment.</summary>
    private sealed class Lines(long after = 0)
    {
        private readonly List<XocDiaChatLine> _written = [];
        private int _read;

        public long Last { get; private set; } = after;

        public long Write(XocDiaTuLinhRoom room, long playerId, DateTimeOffset at)
        {
            _written.Add(new XocDiaChatLine(++Last, (short)room, playerId, $"line {Last}", at));
            return Last;
        }

        /// <summary>The lines written since the last read (all, or all but or only some of them), read at <paramref name="seenAt"/>.</summary>
        public XocDiaChatRead Read(DateTimeOffset seenAt, long[]? except = null, long[]? only = null, long? newest = null)
        {
            var fresh = only is null ? _written.Skip(_read).ToList() : _written.Where(line => only.Contains(line.Id)).ToList();
            if (only is null)
            {
                _read = _written.Count;
            }

            return new XocDiaChatRead([.. fresh.Where(line => except is null || !except.Contains(line.Id))], seenAt, newest ?? Last);
        }
    }
}
