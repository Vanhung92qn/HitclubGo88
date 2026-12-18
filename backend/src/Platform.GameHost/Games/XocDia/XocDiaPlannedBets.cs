using Games.XocDia;

namespace Platform.GameHost.Games.XocDia;

/// <summary>
/// Everything a round's plan bets in a room of the virtual table (<see cref="XocDiaVirtualTable.Planned"/>): its seated guests'
/// clicks, its crowd's money by gate, the guests who stand, and every guest's name.
/// </summary>
internal sealed record XocDiaPlannedBets(
    IReadOnlyList<PlacedBet> Guests,
    IReadOnlyDictionary<int, long> Crowd,
    IReadOnlyList<XocDiaGuest> Standing,
    IReadOnlyDictionary<long, string> Names)
{
    public static readonly XocDiaPlannedBets None = new([], new Dictionary<int, long>(), [], new Dictionary<long, string>());
}
