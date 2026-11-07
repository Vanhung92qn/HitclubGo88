using System.Runtime.CompilerServices;
using Games.Slots;
using Platform.GameHost.Realtime;

namespace Platform.GameHost.Games.Slots;

/// <summary>
/// What a socket's trial play keeps between its spins, game by game (docs/THIET-KE-SLOT-LON.md §19, CT1, CT1b): the order its kinds
/// come in, and the free spins a trial spin awarded. In memory only and with the socket — it goes when the socket goes — and none of
/// it is money: nothing reaches the database. A subscription to the game (1300) starts its trial afresh.
/// </summary>
internal sealed class SlotTrialSessions
{
    private readonly ConditionalWeakTable<SocketConnection, Dictionary<short, SlotTrialSeat>> _sockets = new();

    /// <summary>The socket's trial at one game, made the first time it plays it.</summary>
    public SlotTrialSeat SeatOf(SocketConnection connection, ISlotMachine machine)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(machine);
        var games = _sockets.GetValue(connection, _ => []);
        lock (games)
        {
            if (!games.TryGetValue(machine.GameId, out var seat))
            {
                games[machine.GameId] = seat = new SlotTrialSeat(machine);
            }

            return seat;
        }
    }

    /// <summary>Forgets the socket's trial at a game: its free spins, its place among the kinds.</summary>
    public void Forget(SocketConnection connection, short gameId)
    {
        ArgumentNullException.ThrowIfNull(connection);
        if (_sockets.TryGetValue(connection, out var games))
        {
            lock (games)
            {
                games.Remove(gameId);
            }
        }
    }
}

/// <summary>A socket's trial at one game. Its spins take <see cref="Gate"/>: a socket's requests are served in order, this only makes sure.</summary>
internal sealed class SlotTrialSeat(ISlotMachine machine)
{
    public Lock Gate { get; } = new();

    public TrialDeck Deck { get; } = new(machine);

    /// <summary>The free spins a trial spin awarded, still to spin; null when none.</summary>
    public SlotTrialFree? Free { get; set; }
}

/// <summary>A trial's free spins: at the stake and on the lines of the spin that awarded them, with the chain's state (Hải Tặc).</summary>
internal sealed record SlotTrialFree(long Stake, IReadOnlyList<int> Lines, int Left, ChainState Chain);
