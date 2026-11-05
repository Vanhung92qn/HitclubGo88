using Platform.Infrastructure.Games.Aviator;
using Platform.Infrastructure.Games.Jackpot;
using Platform.Infrastructure.Games.Slots;

namespace Platform.Api.ClientConfig;

/// <summary>
/// The games whose jackpot runs, as this api process read them at startup (<see cref="JackpotSwitch.On"/>: a game's switch on
/// AND public sign-up explicitly closed — docs/THIET-KE-HU.md model A, LAB ONLY), and their store: what the public jackpot
/// list of the lobby's icons and the classic Bầu Cua's history (<c>fetchCardGameJackpot</c>) show. None: the empty answers.
/// </summary>
public sealed class PublicJackpots(IReadOnlyList<short> games, JackpotStore store, SlotPoolReader slots, AviatorHistoryStore aviator)
{
    /// <summary>Aviator's gid: its pool is read as the game told it (<see cref="ReadPoolsAsync"/>).</summary>
    public const short AviatorGameId = 506;

    /// <summary>
    /// 🔴 The games whose pop is decided before their round's result shows: Aviator (506) decides it at its take-off, writing it with the
    /// crash it lays, and its pool is back at the seed from then (docs/THIET-KE-AVIATOR.md §17.4). The lobby's list shows their pool as
    /// the game has told it — what a round still in the air popped, never the seed it left — and the history route does not list them:
    /// it reads every pop, ended or not. The game's own socket tells the history of the rounds that ended.
    /// </summary>
    public static readonly IReadOnlySet<short> PoppedBeforeTheResult = new HashSet<short> { AviatorGameId };

    /// <summary>The games whose jackpot runs: the lobby's list shows each one's pool.</summary>
    public IReadOnlyList<short> Games { get; } = games;

    /// <summary>The games whose pops the history route lists: <see cref="Games"/> less <see cref="PoppedBeforeTheResult"/>.</summary>
    public IReadOnlyList<short> HistoryGames { get; } = [.. games.Where(game => !PoppedBeforeTheResult.Contains(game))];

    public JackpotStore Store { get; } = store;

    /// <summary>The mini slots' jackpots: real money, one for each stake, shown once their game is open (docs/THIET-KE-MINI-SLOT.md §6).</summary>
    public SlotPoolReader Slots { get; } = slots;

    /// <summary>
    /// The pools of <see cref="Games"/>, Aviator's as the game has told it (<see cref="AviatorHistoryStore.ReadShownPoolAsync"/>): read
    /// after the pools, so a round that took off between the two reads shows what it popped, and one that ended, the pool it left.
    /// </summary>
    public async Task<IReadOnlyList<JackpotPool>> ReadPoolsAsync(CancellationToken cancellationToken)
    {
        if (Games.Count == 0)
        {
            return [];
        }

        var pools = await Store.ReadPoolsAsync(Games, cancellationToken);
        if (!pools.Any(pool => pool.GameId == AviatorGameId))
        {
            return pools;
        }

        var shown = await aviator.ReadShownPoolAsync(cancellationToken);
        return [.. pools.Select(pool => pool.GameId == AviatorGameId && shown is long amount ? pool with { Amount = amount } : pool)];
    }
}
