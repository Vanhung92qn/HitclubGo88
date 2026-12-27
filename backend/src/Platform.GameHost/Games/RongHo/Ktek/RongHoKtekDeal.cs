using Games.RongHo;
using Games.RongHo.Ktek;
using Platform.Core.Ledger;

namespace Platform.GameHost.Games.RongHo.Ktek;

/// <summary>
/// The Ktek bundle's deal (canonical id 2507): a coup off a fresh one-deck shoe, the 37-character key, and where the result
/// goes into it (<see cref="RongHoKtekDraw.Draw"/>) — the MD5 of all three is what the table shows before it takes a bet.
/// No slot gems: this bundle's client has no slot (the Dual one's does).
/// </summary>
internal sealed class RongHoKtekDeal : IRongHoDeal
{
    public static RongHoKtekDeal Instance { get; } = new();

    public RongHoDealt Deal(IRandomSource random)
    {
        var draw = RongHoKtekDraw.Draw(random);
        return new RongHoDealt(draw.Coup, null, new RoundCommitment(draw.Key, draw.KeyIndex, draw.Md5));
    }
}
