using System.Collections.Concurrent;
using Platform.GameHost.Games.Bots;
using Platform.Infrastructure.Games.Jackpot;
using Platform.Infrastructure.Games.XocDia;

namespace Platform.GameHost.Games.XocDia.TuLinh;

/// <summary>
/// Tứ Linh's jackpot (docs/THIET-KE-HU.md model A — LAB ONLY): Hoàng Kim Long's slot
/// machine of four dice, which the client spins from the betting's start and stops when the plate opens (GV:992-1005,
/// 1640-1645). Each face stands for a gate — the dice drawn on the room's gates (prefab_xdtl.prefab, sprFrames_nonglow[0]):
/// 1 Lẻ, 2 4 Đỏ, 3 3 Trắng, 4 4 Trắng, 5 3 Đỏ, 6 Chẵn — and four of one face pop the jackpot on that face's gate (the owner,
/// 2026-10-18). Only an operator's ask pops it (<see cref="XocDiaJackpotAsker"/>): a round not popped shows four
/// faces drawn from its id, never four of one. The plate's coins are drawn and paid as always — the slot machine is the
/// jackpot's and nothing else's.
/// <para>
/// The narrator — the virtual table's one reader — hands the driver what each round of the room staked and who it names on
/// each gate (<see cref="Offer"/>); the driver's close takes it into the close's transaction (<see cref="CloseOf"/>).
/// </para>
/// </summary>
internal sealed class XocDiaTuLinhJackpot(bool enabled)
{
    /// <summary>The slot machine's dice.</summary>
    public const int DiceCount = 4;

    /// <summary>The salt of the dice a round not popped shows, and of the names the crowd's money goes under: Tứ Linh's own.</summary>
    public const ulong Salt = 0x5D5D_1ACE_0000_000A;

    /// <summary>The face standing for each gate, by eid: 4 Đỏ 2, 3 Đỏ 5, Chẵn 6, 3 Trắng 3, 4 Trắng 4, Lẻ 1.</summary>
    private static readonly int[] FaceOfGate = [2, 5, 6, 3, 4, 1];

    /// <summary>The rounds an offer is kept for: a close takes its own round's within seconds of it.</summary>
    private const int Kept = 16;

    // Faces 1 to 6 on four dice, as numbers 0 to 1295 (d1 the most significant), are 1,296: six of them four of one face,
    // at 259 × k for face k + 1.
    private const int Combinations = 6 * 6 * 6 * 6;
    private const int OfOneFace = 259;

    private readonly ConcurrentDictionary<long, JackpotClose> _offers = new();

    /// <summary>Whether the jackpot runs: its switch on and public sign-up closed (<see cref="JackpotSwitch"/>).</summary>
    public bool Enabled { get; } = enabled;

    /// <summary>The face standing for <paramref name="gate"/> (an eid of the room, 0 to 5).</summary>
    public static int FaceOf(int gate) =>
        XocDiaJackpotRoom.IsGate(gate) ? FaceOfGate[gate] : throw new ArgumentOutOfRangeException(nameof(gate), gate, "Not a gate of Hoàng Kim Long.");

    /// <summary>What a pop on <paramref name="gate"/> shows, and its history keeps (the core's <c>results</c>): four of its face.</summary>
    public static IReadOnlyList<int> ResultsOf(int gate)
    {
        var face = FaceOf(gate);
        return [face, face, face, face];
    }

    /// <summary>The gate four of one face pop; null when the faces are not all one.</summary>
    public static int? GateOf(IReadOnlyList<int> dice)
    {
        ArgumentNullException.ThrowIfNull(dice);
        return dice.Count == DiceCount && dice.All(face => face == dice[0]) && Array.IndexOf(FaceOfGate, dice[0]) is var gate and >= 0 ? gate : null;
    }

    /// <summary>
    /// The slot machine's faces in round <paramref name="roundId"/>: four of <paramref name="popped"/>'s face when the round
    /// popped the jackpot on that gate; otherwise four drawn from the round's id — every one of the 1,290 that are not four of
    /// one face as likely — the same on every host.
    /// </summary>
    public static IReadOnlyList<int> DiceOf(long roundId, int? popped)
    {
        if (popped is { } gate)
        {
            return ResultsOf(gate);
        }

        var drawn = (int)(BotPresence.Mix(BotPresence.Mix((ulong)roundId ^ Salt)) % (Combinations - 6));
        for (var face = 0; face < 6 && drawn >= OfOneFace * face; face++)
        {
            drawn++;
        }

        return [1 + (drawn / 216), 1 + (drawn / 36 % 6), 1 + (drawn / 6 % 6), 1 + (drawn % 6)];
    }

    /// <summary>The narrator's: what round <paramref name="roundId"/> of the room staked on the virtual table and its names by gate.</summary>
    public void Offer(long roundId, JackpotClose close)
    {
        ArgumentNullException.ThrowIfNull(close);
        _offers[roundId] = close;
        if (_offers.Count > Kept)
        {
            foreach (var old in _offers.Keys.Where(id => id < roundId).OrderBy(id => id).Take(_offers.Count - Kept))
            {
                _offers.TryRemove(old, out _);
            }
        }
    }

    /// <summary>The driver's: what the narrator offered of the round — nothing when it offered none (the host began no plan of it).</summary>
    public JackpotClose CloseOf(long roundId) => _offers.TryGetValue(roundId, out var close) ? close : JackpotClose.Nothing;
}
