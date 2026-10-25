using Platform.Infrastructure.Games.Jackpot;

namespace Platform.Api.ClientConfig;

/// <summary>
/// The games whose jackpot runs, as this api process read them at startup (<see cref="JackpotSwitch.On"/>: a game's switch on
/// AND public sign-up explicitly closed — docs/THIET-KE-HU.md model A, LAB ONLY), and their store: what the public jackpot
/// list of the lobby's icons and the classic Bầu Cua's history (<c>fetchCardGameJackpot</c>) show. None: the empty answers.
/// </summary>
public sealed class PublicJackpots(IReadOnlyList<short> games, JackpotStore store)
{
    public IReadOnlyList<short> Games { get; } = games;

    public JackpotStore Store { get; } = store;
}
