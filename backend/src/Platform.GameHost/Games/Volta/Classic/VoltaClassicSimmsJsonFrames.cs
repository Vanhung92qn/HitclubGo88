using System.Text.Json.Nodes;

namespace Platform.GameHost.Games.Volta.Classic;

/// <summary>
/// The 313 match as the generation-B clients' Volta bundle reads it (docs/cong/THIET-KE-VOLTA-DOI-B.md §2, W4, §8.1 câu 3; the bundle's code is
/// the same line for line on Go88 and Hitclub, lines below are Go88's): Sunwin's match (<see cref="VoltaClassicFrames.Match"/>) and three more.
/// <list type="bullet">
/// <item>Field <c>29</c>, the match's MD5, on every frame — <c>""</c> while the feed has none: the page reads it into its MD5 label each time
/// (T762/VoVoltaController.ts:298-302) and a missing one throws there (T762/VoMD5.ts:37, 48).</item>
/// <item>Field <c>30</c>, the result code that MD5 hashes, only once the round mirror holds the match's winner — what the money settles on —
/// and the feed has the code: the page shows a result only when <c>30</c> is not empty and <c>25</c> is there (T761/VoDataObject.ts:25-27), and
/// a code told any earlier would tell the result before the money closed on it.</item>
/// <item>Field <c>1</c>, the match playing. The page asks for the match's clip ONCE, when <c>1</c> turns on (T762/VoVoltaController.ts:151-170,
/// 224-238; subgames/vo/scripts/T764/VoMatchLiveCurrentInfo.ts:23-32), and the provider's clip comes a few seconds after the start (the
/// lead's measure, §8.1 câu 3: 0 of 6 matches had it at their start, all six by +4 s). So <c>1</c> turns on once the match has started AND
/// the feed has its clip, or <see cref="ClipWait"/> after the start without one — then as Sunwin's: no clip.</item>
/// </list>
/// Pure.
/// </summary>
internal static class VoltaClassicSimmsJsonFrames
{
    /// <summary>How long after its start a match waits for its clip before it is told playing without one (§8.1 câu 3).</summary>
    public static readonly TimeSpan ClipWait = TimeSpan.FromSeconds(10);

    /// <summary>One match as the generation-B page reads it.</summary>
    public static JsonObject Match(VoltaMatchShown match, DateTimeOffset now)
    {
        var frame = VoltaClassicFrames.Match(match, now);
        frame["1"] = Playing(match, now);
        frame["29"] = match.Hash ?? "";
        if (match.Winner is not null && match.ResultCode is { Length: > 0 } code)
        {
            frame["30"] = code;
        }

        return frame;
    }

    /// <summary>
    /// Whether the page is told at <paramref name="now"/> that the match is playing: it has started, and the feed has its clip or the start
    /// is <see cref="ClipWait"/> behind.
    /// </summary>
    public static bool Playing(VoltaMatchShown match, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(match);
        return now >= match.StartsAt && (!string.IsNullOrEmpty(match.VideoLink) || now >= match.StartsAt + ClipWait);
    }
}
