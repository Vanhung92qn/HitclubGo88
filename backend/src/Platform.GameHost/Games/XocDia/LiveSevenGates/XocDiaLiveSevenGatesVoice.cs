using Platform.GameHost.Games.Live.Chat;
using Platform.GameHost.Games.Live.GenerationB;
using Platform.GameHost.Games.XocDia.C5;
using Gate = global::Games.XocDia.LiveSevenGates.XocDiaLiveSevenGate;
using Named = global::Games.XocDia.Gate;

namespace Platform.GameHost.Games.XocDia.LiveSevenGates;

/// <summary>
/// What a guest of Xóc Đĩa Live's gen-B table says: the words of the family's other dealer tables (<see cref="XocDiaC5ChatComposer"/>), whose
/// seven gates and red-face results are this table's own.
/// </summary>
internal sealed class XocDiaLiveSevenGatesVoice : ILiveGenerationBVoice
{
    public static XocDiaLiveSevenGatesVoice Instance { get; } = new();

    private XocDiaLiveSevenGatesVoice()
    {
    }

    public string? Call(short gate, bool slang, Random random) => XocDiaC5ChatComposer.Call(NamedOf(gate), slang, random);

    public string? Won(short gate, bool slang, Random random) => XocDiaC5ChatComposer.Won(NamedOf(gate), slang, random);

    public string? Lost(bool slang, Random random) => XocDiaC5ChatComposer.Lost(slang, random);

    public string? Idle(DayPart part, bool slang, Random random) => XocDiaC5ChatComposer.Idle(part, slang, random);

    public string? Road(IReadOnlyList<string> newestFirst, Random random) => XocDiaC5ChatComposer.Road(XocDiaC5Road.From(newestFirst), random);

    public string? Dealer(string? dealerName, Random random) => XocDiaC5ChatComposer.Dealer(dealerName, random);

    /// <summary>The family's name of a gate of ours: the two number them differently.</summary>
    internal static Named NamedOf(short gate) => (Gate)gate switch
    {
        Gate.Even => Named.Even,
        Gate.Odd => Named.Odd,
        Gate.FourRed => Named.FourRed,
        Gate.FourWhite => Named.FourWhite,
        Gate.ThreeRed => Named.ThreeRed,
        Gate.ThreeWhite => Named.ThreeWhite,
        Gate.DoublePair => Named.DoublePair,
        _ => throw new ArgumentOutOfRangeException(nameof(gate), gate, "Not a gate of Xóc Đĩa Live."),
    };
}
