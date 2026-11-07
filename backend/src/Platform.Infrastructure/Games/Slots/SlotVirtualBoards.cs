using Games.Slots;
using Npgsql;
using NpgsqlTypes;
using Platform.Core.Time;
using Platform.Infrastructure.Persistence;

namespace Platform.Infrastructure.Games.Slots;

/// <summary>
/// The slots' virtual boards as the lobby's popups show them (docs/THIET-KE-SLOT-LON.md §19, VH1, VT1, VH3; owner 2026-11-08): each
/// game's virtual pops and big wins up to now, while its switch is on (game.slot_virtual_board, V350). A board is a pure function
/// of the game's pools, the crowd's names and the business day (<see cref="SlotVirtualBoard"/>): built once a day a game, its
/// names read every <see cref="NamesFor"/>, its switch every <see cref="SwitchFor"/>. Thread-safe.
/// </summary>
/// <remarks>
/// 🔴 Display only: the invented lines appear in the two popups that read this — the jackpot history and the top
/// (<see cref="SlotHistoryStore"/>) — and nowhere else: no row, no money, no chat, no announcement, no report. A real spin always
/// keeps its own line.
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
    private (DateTimeOffset At, string[] Names)? _names;

    /// <summary>A game's virtual pops up to now, newest first; none while its switch is off.</summary>
    public async Task<IReadOnlyList<VirtualWin>> PopsAsync(short gameId, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        return await BoardAsync(gameId, now, cancellationToken).ConfigureAwait(false) is { } board
            ? [.. board.Pops.Where(pop => pop.At <= now).OrderByDescending(pop => pop.At)]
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
        if (SlotMachines.Of(gameId) is not { } machine || !await IsOnAsync(gameId, now, cancellationToken).ConfigureAwait(false))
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

        var pools = await ReadPoolsAsync(gameId, cancellationToken).ConfigureAwait(false);
        var built = new Board(
            day,
            names,
            [.. pools.SelectMany(pool => SlotVirtualBoard.Pops(machine, pool, names, day, calendar.StartOf))],
            SlotVirtualBoard.BigWins(machine, pools, names, day.AddDays(1 - SlotVirtualBoard.BigWinDays), day, calendar.StartOf));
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

    /// <summary>The crowd's names (kind 3, none a crowd pool's, none a test account), in the order of their ids: the board's picks.</summary>
    private async Task<string[]> NamesAsync(DateTimeOffset now, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            if (_names is { } kept && now - kept.At < NamesFor)
            {
                return kept.Names;
            }
        }

        await using var command = dataSource.CreateCommand(
            """
            SELECT p.display_name
              FROM identity.player AS p
             WHERE p.kind = 3
               AND NOT p.is_test_account
               AND NOT EXISTS (SELECT 1 FROM game.crowd_pool AS c WHERE c.player_id = p.id)
             ORDER BY p.id
            """,
            Statement);
        var read = new List<string>();
        await using (var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false))
        {
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                read.Add(reader.GetString(0));
            }
        }

        lock (_gate)
        {
            // The same names as before stay the same array: a board built on them is still the day's.
            if (_names is { } kept && kept.Names.SequenceEqual(read, StringComparer.Ordinal))
            {
                _names = (now, kept.Names);
                return kept.Names;
            }

            var names = read.ToArray();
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
    private sealed record Board(DateOnly Day, string[] Names, IReadOnlyList<VirtualWin> Pops, IReadOnlyList<VirtualWin> BigWins);
}
