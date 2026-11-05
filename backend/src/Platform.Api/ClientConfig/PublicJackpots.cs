using Platform.Infrastructure.Games.Jackpot;
using Platform.Infrastructure.Games.Slots;

namespace Platform.Api.ClientConfig;

/// <summary>
/// The games whose jackpot runs, as this api process read them at startup (<see cref="JackpotSwitch.On"/>: a game's switch on
/// AND public sign-up explicitly closed — docs/THIET-KE-HU.md model A, LAB ONLY), and their store: what the public jackpot
/// list of the lobby's icons and the classic Bầu Cua's history (<c>fetchCardGameJackpot</c>) show. None: the empty answers.
/// </summary>
public sealed class PublicJackpots(IReadOnlyList<short> games, JackpotStore store, SlotPoolReader slots)
{
    /// <summary>
    /// 🔴 The games whose jackpot only their own socket tells: Aviator (506) decides a pop at its take-off, writing it with the crash it
    /// lays, and its pool drops to the seed then — a lobby read while its bird flies would say the round pops, and where it dies
    /// (docs/THIET-KE-AVIATOR.md §17.4). Its socket tells the meter after a round's end and the history of rounds that ended; neither
    /// lobby route lists it. Sun Rồng (501) likewise decides a pop at its close, and the wheel turns half a minute before the slot shows
    /// the three gems (docs/THIET-KE-SUN-RONG.md §10).
    /// </summary>
    public static readonly IReadOnlySet<short> ToldInTheGameAlone = new HashSet<short> { 501, 506 };

    /// <summary>The games whose jackpot runs, less <see cref="ToldInTheGameAlone"/>.</summary>
    public IReadOnlyList<short> Games { get; } = [.. games.Where(game => !ToldInTheGameAlone.Contains(game))];

    public JackpotStore Store { get; } = store;

    /// <summary>The mini slots' jackpots: real money, one for each stake, shown once their game is open (docs/THIET-KE-MINI-SLOT.md §6).</summary>
    public SlotPoolReader Slots { get; } = slots;
}
