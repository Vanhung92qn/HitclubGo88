using System.Collections.Frozen;
using Games.TaiXiu.C5Jackpot;

namespace Platform.GameHost.Games.TaiXiu.C5Jackpot;

/// <summary>
/// What the Tài Xỉu Jackpot page reads and sends on its game socket, spelled exactly as the client does (docs/HOP-DONG-TAI-XIU-JACKPOT.md §2–§4;
/// paths from <c>Client/assets/c5_taixiujackpot/_restored_scripts/</c>).
/// </summary>
internal static class TaiXiuC5JackpotWire
{
    /// <summary>The <c>gameId</c> of the page's socket URL and of its commands (r003/C5TXJP_Define.ts:132, 293-295).</summary>
    public const string GameId = "sb_77782";

    /// <summary>The table the page names (r003/C5TXJP_Define.ts:128).</summary>
    public const string TableId = "77782";

    /// <summary>The chat room the page joins (r003/C5TXJP_Define.ts:126, 297-299; the CONFIG's <c>chat_ws_room_name</c> says the same).</summary>
    public const string ChatRoomId = "sicbo_77782";

    // The page's commands (r003/C5TXJP_Define.ts:23-24, 43, 50-51; 216 is not in its enum: r000/C5TXJP_RankViewController.ts:145-152).
    public const int Bet = 200;
    public const int Tip = 201;
    public const int BetHistory = 211;
    public const int TopTips = 216;
    public const int JackpotHistory = 219;
    public const int JackpotHistoryDetail = 220;

    // The frames it reads (r003/C5TXJP_Define.ts:25-53; r000/C5TXJP_ViewController.ts:606-744). 1 and 101 have no branch of their own: the
    // common fields of every frame are read whatever its code (HOP-DONG §3.1).
    public const int Error = 1;
    public const int Initial = 100;
    public const int RoundUpdate = 101;
    public const int BetAccepted = 103;
    public const int RoundResult = 104;
    public const int BetHistoryFrame = 106;
    public const int TipAccepted = 108;
    public const int TopTipsFrame = 114;
    public const int JackpotHistoryFrame = 117;
    public const int BetInsufficientBalance = 406;
    public const int TipInsufficientBalance = 413;
    public const int NoMessageReceived = 417;

    // The round's states as the upstream goes through them (capture of 2026-11-16, HOP-DONG §4): betting → locked → waiting → starting (with
    // the result) → betting. The page knows more (r003/C5TXJP_Define.ts:85-95); the upstream sends none of the others.
    public const string Betting = "betting";
    public const string Locked = "locked";
    public const string Waiting = "waiting";
    public const string Starting = "starting";

    // The bet history's statuses: the page copies the field and never shows it (r000/C5TXJP_HistoryBetViewController.ts:128).
    public const string Win = "WIN";
    public const string Lose = "LOSE";
    public const string Refund = "REFUND";

    /// <summary>
    /// The page's gifts, the only amounts a tip may be: its gift popup's twelve buttons (scene c5_taixiujackpot; sent as they are,
    /// r000/C5TXJP_GiftPopupViewController.ts:130-138).
    /// </summary>
    public static readonly FrozenSet<long> Gifts = FrozenSet.ToFrozenSet<long>(
        [1_000, 5_000, 10_000, 20_000, 50_000, 100_000, 200_000, 500_000, 1_000_000, 5_000_000, 10_000_000, 20_000_000]);

    private static readonly (TaiXiuC5JackpotGate Gate, string Name)[] Names =
    [
        (TaiXiuC5JackpotGate.Tai, "big"),
        (TaiXiuC5JackpotGate.Xiu, "small"),
        (TaiXiuC5JackpotGate.Even, "even"),
        (TaiXiuC5JackpotGate.Odd, "odd"),
    ];

    /// <summary>The four gates in the page's order of its enum (r003/C5TXJP_Define.ts:55-60): big, small, even, odd.</summary>
    public static IReadOnlyList<short> Gates { get; } = [.. Names.Select(entry => (short)entry.Gate)];

    /// <summary>A stored gate's wire name, exactly as the page spells it; null for a gate that is not one of the four.</summary>
    public static string? NameOf(short gate)
    {
        foreach (var (each, name) in Names)
        {
            if ((short)each == gate)
            {
                return name;
            }
        }

        return null;
    }

    /// <summary>The gate a wire name stands for: the four names only, exactly as the page spells them (lower case).</summary>
    public static bool TryGateOf(string? name, out short gate)
    {
        foreach (var (each, wire) in Names)
        {
            if (string.Equals(wire, name, StringComparison.Ordinal))
            {
                gate = (short)each;
                return true;
            }
        }

        gate = 0;
        return false;
    }
}
