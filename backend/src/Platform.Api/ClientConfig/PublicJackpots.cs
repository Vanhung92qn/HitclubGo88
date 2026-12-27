using Platform.Infrastructure.Games.Jackpot;
using Platform.Infrastructure.Games.Slots;
using Platform.Infrastructure.Games.TaiXiu;
using Platform.Infrastructure.Games.TaiXiu.Classic;

namespace Platform.Api.ClientConfig;

/// <summary>
/// The games whose jackpot runs, as this api process read them at startup (<see cref="JackpotSwitch.On"/>: a game's switch on
/// AND public sign-up explicitly closed — docs/THIET-KE-HU.md model A, LAB ONLY), and their store: what the public jackpot
/// list of the lobby's icons and the classic Bầu Cua's history (<c>fetchCardGameJackpot</c>) show. None: the empty answers.
/// </summary>
public sealed class PublicJackpots(
    IReadOnlyList<short> games, JackpotStore store, SlotPoolReader slots, TaiXiuClassicJackpotHistoryStore taiXiu)
{
    /// <summary>Tài Xỉu's gid (its virtual jackpot, docs/THIET-KE-HU.md §13.8): decided at its close, before the dice show; its pool is read as
    /// the game told it (<see cref="ReadPoolsAsync"/>).</summary>
    public const short TaiXiuGameId = 100;

    /// <summary>
    /// 🔴 The games whose pop is decided before their round's result shows: Tài Xỉu (100) at its close, and its dice show once the shake is
    /// over, its round settled after (docs/cong/go88/HOP-DONG-TAI-XIU.md §4). The lobby's list shows each one's pool as the game has told
    /// it — what a round not yet ended popped, never the seed it left — and the history route does not list any of them: it reads every
    /// pop, ended or not. The game's own socket tells the history of the rounds that ended (Tài Xỉu's: 1013 of the gen-B wire).
    /// </summary>
    public static readonly IReadOnlySet<short> PoppedBeforeTheResult = new HashSet<short> { TaiXiuGameId };

    /// <summary>
    /// 🔴 The games whose jackpot is told at their own table alone, never by these routes (the lead 2026-12-18, Q4): Xóc Đĩa 2009's "Hũ Phụng",
    /// whose pool goes back to its seed at the Phoenix round's close, about half a second before the 907 opens the bowl — a list or a history
    /// read in between would tell the pop ahead of it. Bầu Cua 2012's the same (docs/cong/go88/HOP-DONG-BAU-CUA.md §13): decided at the
    /// close, told with the 1407; Aviator Classic's (2506), whose pool goes back to its seed at the take-off of the round that pops, a flight
    /// ahead of its end; Bát Môn's (601): back at its seed at the round's close, three seconds before the 6006 and thirteen before the
    /// wheels stop, and Tam Hoa's (602), Hắc Hồng's (610) and Cò Quay Nga's (611) the same; and the Live tables' (2305, 2306), decided just
    /// before the round is settled, told with the dealer's result. The generation-B clients read neither route (their profile sends no jackpot_url); the lobby's
    /// socket tells those pools masked (IBatMonRoundStore.ReadLobbyPoolAsync and its like). Every jackpot a portal turns on but Tài Xỉu's is
    /// here (DeployConsistencyTests).
    /// </summary>
    public static readonly IReadOnlySet<short> ToldAtTheTableAlone = new HashSet<short> { 601, 602, 610, 611, 2009, 2012, 2305, 2306, 2506, 4012 };

    /// <summary>The games whose jackpot runs, less <see cref="ToldAtTheTableAlone"/>: the lobby's list shows each one's pool.</summary>
    public IReadOnlyList<short> Games { get; } = [.. games.Where(game => !ToldAtTheTableAlone.Contains(game))];

    /// <summary>The games whose pops the history route lists: <see cref="Games"/> less <see cref="PoppedBeforeTheResult"/>.</summary>
    public IReadOnlyList<short> HistoryGames { get; } = [.. games.Where(game => !PoppedBeforeTheResult.Contains(game) && !ToldAtTheTableAlone.Contains(game))];

    public JackpotStore Store { get; } = store;

    /// <summary>The mini slots' jackpots: real money, one for each stake, shown once their game is open (docs/THIET-KE-MINI-SLOT.md §6).</summary>
    public SlotPoolReader Slots { get; } = slots;

    /// <summary>
    /// The pools of <see cref="Games"/>, Tài Xỉu's as the game has told it (<see cref="TaiXiuClassicJackpotHistoryStore.ReadShownPoolAsync"/>):
    /// read after the pools, so a round that popped between the two reads shows what it popped, and one that ended, the pool it left.
    /// </summary>
    public async Task<IReadOnlyList<JackpotPool>> ReadPoolsAsync(CancellationToken cancellationToken)
    {
        if (Games.Count == 0)
        {
            return [];
        }

        var pools = await Store.ReadPoolsAsync(Games, cancellationToken);
        return pools.Any(pool => pool.GameId == TaiXiuGameId) && await taiXiu.ReadShownPoolAsync(cancellationToken) is long shaking
            ? [.. pools.Select(pool => pool.GameId == TaiXiuGameId ? pool with { Amount = shaking } : pool)]
            : pools;
    }
}
