using Platform.Protocol.BauCua;
using Platform.Protocol.BauCua.LocThu;

namespace Platform.GameHost.Games.BauCua.LocThu;

/// <summary>
/// The Lộc Thú slot machine's two reels of a round (<see cref="BauCuaLocThuReels"/>): two animals drawn from the round's number
/// alone — the same on every host that tells the round —, apart from its dice as the live table's are
/// (docs/THIET-KE-BAU-CUA.md §11: over 23 rounds the two reels matched each other about one round in six, the dice only by
/// chance). Decoration: no money and no result rides on them, so a draw anyone can repeat leaks nothing.
/// </summary>
internal static class BauCuaLocThuSlotReels
{
    private const ulong Salt = 0xB4C0_A11E_5107_0016UL;

    public static BauCuaLocThuReels Of(long gn)
    {
        var mixed = Mix((ulong)gn ^ Salt);
        return new BauCuaLocThuReels((int)(mixed % 6), (int)((mixed >> 32) % 6));
    }

    // SplitMix64's finalizer: a well-spread, process-stable hash.
    private static ulong Mix(ulong value)
    {
        value += 0x9E3779B97F4A7C15UL;
        value = (value ^ (value >> 30)) * 0xBF58476D1CE4E5B9UL;
        value = (value ^ (value >> 27)) * 0x94D049BB133111EBUL;
        return value ^ (value >> 31);
    }
}
