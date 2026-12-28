using Games.Slots;
using Games.Slots.Cc30;
using Npgsql;
using NpgsqlTypes;
using Platform.Core.Time;
using Platform.Infrastructure.Games.Crowd;
using Platform.Infrastructure.Persistence;

namespace Platform.Infrastructure.Games.Slots;

/// <summary>
/// The slots' virtual boards as the lobby's popups show them (docs/THIET-KE-SLOT-LON.md §19, VH1, VT1, VH3; owner 2026-11-08): each
/// game's virtual pops and big wins up to now, while its switch is on (game.slot_virtual_board, V350). A board is a pure function
/// of the game's pools, the crowd's names and the business day (<see cref="SlotVirtualBoard"/>): built once a day a game, its
/// names read every <see cref="NamesFor"/>, its switch every <see cref="SwitchFor"/>. A version of the cc30 family has pops of its own
/// tiers and no big wins (<see cref="Cc30VirtualPops"/>; V1129): it has no top. Thread-safe.
/// </summary>
/// <remarks>
/// 🔴 Display only: the invented lines appear in the two popups that read this — the jackpot history and the top
/// (<see cref="SlotHistoryStore"/>; the cc30 family's history, Cc30SlotRest) — and nowhere else: no row, no money, no chat, no
/// announcement, no report. A real spin always keeps its own line.
/// </remarks>
public sealed class SlotVirtualBoards(NpgsqlDataSource dataSource, TimeProvider time, BusinessCalendar calendar)
{
    /// <summary>How long the crowd's names are kept between two reads.</summary>
    public static readonly TimeSpan NamesFor = TimeSpan.FromMinutes(10);

    /// <summary>How long a game's switch is kept between two reads: turned off, its virtual lines go within this.</summary>
    public static readonly TimeSpan SwitchFor = TimeSpan.FromSeconds(30);

    private static readonly TimeSpan Statement = TimeSpan.FromSeconds(5);

    private readonly Lock _gate = new();
    private readonly Dictionary<short, (DateTimeOffset At, bool On)> _switches = [];
    private readonly Dictionary<short, Board> _boards = [];
    private (DateTimeOffset At, VirtualName[] Names)? _names;

    /// <summary>A game's virtual pops up to now, newest first; none while its switch is off.</summary>
    public async Task<IReadOnlyList<VirtualWin>> PopsAsync(short gameId, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        return await BoardAsync(gameId, now, cancellationToken).ConfigureAwait(false) is { } board
            ? [.. board.Pops.Where(pop => pop.At <= now).OrderByDescending(pop => pop.At)]
            : [];
    }

    /// <summary>
    /// A game's virtual pops of business day <paramref name="day"/>, the ones still to come with them: its ranking races their names from the
    /// day's start (CrowdTop). None while its switch is off.
    /// </summary>
    public async Task<IReadOnlyList<VirtualWin>> DayPopsAsync(short gameId, DateOnly day, CancellationToken cancellationToken)
    {
        var (from, until) = (calendar.StartOf(day), calendar.StartOf(day.AddDays(1)));
        return await BoardAsync(gameId, time.GetUtcNow(), cancellationToken).ConfigureAwait(false) is { } board
            ? [.. board.Pops.Where(pop => pop.At >= from && pop.At < until).OrderBy(pop => pop.At)]
            : [];
    }

    /// <summary>A game's virtual wins up to now for its top — its pops and its big wins —, biggest first; none while its switch is off.</summary>
    public async Task<IReadOnlyList<VirtualWin>> WinsAsync(short gameId, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        return await BoardAsync(gameId, now, cancellationToken).ConfigureAwait(false) is { } board
            ? [.. board.Pops.Concat(board.BigWins).Where(win => win.At <= now).OrderByDescending(win => win.Paid).ThenByDescending(win => win.At)]
            : [];
    }

    private async Task<Board?> BoardAsync(short gameId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var machine = SlotMachines.Of(gameId);
        var cc30 = Cc30Slots.Of(gameId);
        if ((machine is null && cc30 is null) || !await IsOnAsync(gameId, now, cancellationToken).ConfigureAwait(false))
        {
            return null;
        }

        var names = await NamesAsync(now, cancellationToken).ConfigureAwait(false);
        var day = calendar.BusinessDayOf(now);
        lock (_gate)
        {
            if (_boards.TryGetValue(gameId, out var kept) && kept.Day == day && ReferenceEquals(kept.Names, names))
            {
                return kept;
            }
        }

        Board built;
        if (machine is not null)
        {
            var pools = await ReadPoolsAsync(gameId, cancellationToken).ConfigureAwait(false);
            built = new Board(
                day,
                names,
                [.. pools.SelectMany(pool => SlotVirtualBoard.Pops(machine, pool, names, day, calendar.StartOf))],
                SlotVirtualBoard.BigWins(machine, pools, names, day.AddDays(1 - SlotVirtualBoard.BigWinDays), day, calendar.StartOf));
        }
        else
        {
            built = new Board(day, names, Cc30VirtualPops.Of(cc30!, names, day, calendar.StartOf), []);
        }

        lock (_gate)
        {
            _boards[gameId] = built;
        }

        return built;
    }

    private async Task<bool> IsOnAsync(short gameId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            if (_switches.TryGetValue(gameId, out var kept) && now - kept.At < SwitchFor)
            {
                return kept.On;
            }
        }

        await using var command = dataSource.CreateCommand("SELECT coalesce((SELECT v.enabled FROM game.slot_virtual_board AS v WHERE v.game_id = $1), false)", Statement);
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = gameId });
        var on = (bool)(await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false))!;
        lock (_gate)
        {
            _switches[gameId] = (now, on);
        }

        return on;
    }

    /// <summary>The crowd's names (<see cref="CrowdNameStore"/>), in the order of their ids.</summary>
    private async Task<VirtualName[]> NamesAsync(DateTimeOffset now, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            if (_names is { } kept && now - kept.At < NamesFor)
            {
                return kept.Names;
            }
        }

        VirtualName[] read = [.. (await new CrowdNameStore(dataSource).ReadAsync(cancellationToken).ConfigureAwait(false))
            .Select(name => new VirtualName(name.PlayerId, name.DisplayName, name.CreatedAt))];
        lock (_gate)
        {
            // The same names as before stay the same array: a board built on them is still the day's.
            var names = _names is { } kept && kept.Names.SequenceEqual(read) ? kept.Names : read;
            _names = (now, names);
            return names;
        }
    }

    private async Task<IReadOnlyList<VirtualPool>> ReadPoolsAsync(short gameId, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand("SELECT p.stake, p.seed FROM game.slot_pool AS p WHERE p.game_id = $1 ORDER BY p.stake", Statement);
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = gameId });
        var pools = new List<VirtualPool>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            pools.Add(new VirtualPool(reader.GetInt64(0), reader.GetInt64(1), pools.Count));
        }

        return pools;
    }

    /// <summary>A game's board for a business day, built on these names: its pops from the epoch and its big wins of the last days.</summary>
    private sealed record Board(DateOnly Day, VirtualName[] Names, IReadOnlyList<VirtualWin> Pops, IReadOnlyList<VirtualWin> BigWins);
}
