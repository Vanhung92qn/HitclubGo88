using Platform.Protocol.Live;

namespace Platform.Protocol.TaiXiu.Live;

/// <summary>
/// Where Tài Xỉu Live travels and its names, as the client spells them (docs/HOP-DONG-TAI-XIU-LIVE.md): the client sends
/// <c>[6, "Livestream", "TaiXiuLivestreamPlugin", {cmd, …}]</c> on /ws/tx-live and reads <c>[5, {cmd, …}]</c>. Its numbers are those of
/// TaiXiuLiveStreamNetwordHandler.ts:29-49. They collide with the Dual games' (Bầu Cua Lộc Thú's 1950, 1951, 1953…): routed by zone and
/// plugin first (CLAUDE.md §8).
/// </summary>
public static class TaiXiuLiveWire
{
    public const string Zone = LiveWire.Zone;

    public const string Plugin = LiveWire.TaiXiuPlugin;

    public const long GameId = LiveWire.TaiXiuGameId;

    // Both ways (TaiXiuLiveStreamNetwordHandler.ts:29-49).
    public const long SubscribeInfo = 1950;
    public const long UnsubscribeInfo = 1951;
    public const long Bet = 1952;
    public const long BetMulti = 1953;
    public const long GetBetHistory = 1954;
    public const long StartGame = 1955;
    public const long Finish = 1956;
    public const long UpdateBetInfo = 1957;
    public const long Chat = 1958;
    public const long FetchChatHistory = 1959;
    public const long FetchTop = 1960;
    public const long SendTip = 1961;
    public const long FetchJackpotHistory = 1963;
    public const long UpdateSessionInfo = 1964;
    public const long SessionAnalytic = 1965;
    public const long UpdateAmountUserInGame = 1967;

    /// <summary>ERROR_MESSAGE (Define.ts:1156): the client toasts its <c>mgs</c> (TaiXiuLiveStreamController.ts:702-706).</summary>
    public const long ErrorMessage = 1;

    // The gates' wire names: the four buttons' entry_name (TaiXiuBetButton.ts:132-134), the history's words (TaiXiuLiveStreamController.ts:644).
    public const string Big = "BIG";
    public const string Small = "SMALL";
    public const string Even = "EVEN";
    public const string Odd = "ODD";

    /// <summary>"Cược không hợp lệ": the one error the client never toasts (TaiXiuLiveStreamController.ts:705). A client that is right never earns it.</summary>
    public const string QuietRefusal = "Cược không hợp lệ";

    /// <summary>
    /// The client's thirteen chips (TaiXiuLiveStreamController.ts:253). A 1950 sends all of them: a list shorter than the client's own is
    /// dropped for its own (:1183), as the upstream's nine always are.
    /// </summary>
    public static readonly IReadOnlyList<long> Coins =
        [1_000, 5_000, 10_000, 50_000, 100_000, 500_000, 1_000_000, 5_000_000, 10_000_000, 20_000_000, 50_000_000, 100_000_000, 500_000_000];

    /// <summary>The tips the client offers, its prefab's eight <c>tipAmount</c> (TXLiveStream_TipItemView.ts:22-33).</summary>
    public static readonly IReadOnlyList<long> TipAmounts = [1_000, 5_000, 10_000, 50_000, 100_000, 500_000, 1_000_000, 10_000_000];

    /// <summary>The four gates in their order on the wire, gate 1 to 4 (Tài, Xỉu, Chẵn, Lẻ: game.live_bet.gate).</summary>
    public static readonly IReadOnlyList<string> Eids = [Big, Small, Even, Odd];

    /// <summary>The gate an <c>eid</c> names, or null for any other string (the client sends nothing else).</summary>
    public static short? GateOf(string? eid) => eid switch
    {
        Big => 1,
        Small => 2,
        Even => 3,
        Odd => 4,
        _ => null,
    };

    /// <summary>The <c>eid</c> of a gate, 1 to 4.</summary>
    public static string EidOf(short gate) => gate is >= 1 and <= 4
        ? Eids[gate - 1]
        : throw new ArgumentOutOfRangeException(nameof(gate), gate, "Tài Xỉu Live has gates 1 to 4.");
}
