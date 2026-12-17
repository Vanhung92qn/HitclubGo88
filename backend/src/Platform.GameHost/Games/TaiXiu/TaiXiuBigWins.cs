using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Platform.Infrastructure.Games.TaiXiu;

namespace Platform.GameHost.Games.TaiXiu;

/// <summary>
/// The lobby's ticker of big wins on the generation-B clients (phiếu A F4; docs/cong/go88/HOP-DONG-TAI-XIU.md §3.10): once a round is
/// settled, its biggest winners in ONE broadcast frame, <c>[5,{cmd:10, mgs, params}]</c>. PURE: who is named, and the frame.
/// <list type="bullet">
/// <item>The client (Go88 and Hitclub alike): cmd 10 is Global_Message.BROADCAST_MESSAGE (T642/T643 MessageCardGameHandler.ts:218/216),
///   handed by the minigame socket (WSMiniGamesHandle.ts:144-149) to the header's BroadCastBigWin (T602/BroadCastBigWin.ts:29-32), which
///   shows it once the player is logged in and the header is up (:48, :52). BroadCast.onReceiveBroadCast (T602/BroadCast.ts:98-111)
///   turns each <c>\t</c> of <c>mgs</c> into six spaces, then puts <c>params</c> in it two by two: the even one for the first <c>%c</c>
///   left, in orange, the odd one for the first <c>%y</c> left, in red — as they are, so the amount is written here, grouped by dots.</item>
/// <item>The words: the line the real Hitclub shows, "Tài Xỉu 45huong thắng 29.595.000" (the owner's screenshot, 17/12: name orange,
///   amount red, an earlier name's amount ending to its left on the same line ⇒ several names in one <c>mgs</c>). Nothing else is written.</item>
/// <item>Who (the lead of the portals, 17/12): people, bots and the crowd's names (<see cref="ITaiXiuRoundWinners"/>) whose net is at
///   least <see cref="Threshold"/>; the <see cref="MostNames"/> biggest, biggest first. A name that is not letters, digits and spaces is
///   left out, never escaped: it goes inside the client's rich-text tags.</item>
/// </list>
/// </summary>
internal static partial class TaiXiuBigWins
{
    /// <summary>Global_Message.BROADCAST_MESSAGE of the generation-B clients (MessageCardGameHandler.ts, Go88 :218, Hitclub :216).</summary>
    public const int BroadcastCommand = 10;

    /// <summary>The least net a name is told with (the lead of the portals, 17/12).</summary>
    public const long Threshold = 5_000_000;

    /// <summary>The most names one frame tells (the lead of the portals, 17/12).</summary>
    public const int MostNames = 5;

    /// <summary>
    /// The names told of a round: net at least <see cref="Threshold"/>, a name of letters, digits and spaces alone, the
    /// <see cref="MostNames"/> biggest first — equal nets by name, so every host tells the same line.
    /// </summary>
    public static IReadOnlyList<TaiXiuRoundWinner> Pick(IEnumerable<TaiXiuRoundWinner> winners)
    {
        ArgumentNullException.ThrowIfNull(winners);
        return [.. winners
            .Where(winner => winner.Net >= Threshold && IsPlainName(winner.DisplayName))
            .OrderByDescending(winner => winner.Net)
            .ThenBy(winner => winner.DisplayName, StringComparer.Ordinal)
            .Take(MostNames)];
    }

    /// <summary>Whether a name may go inside the client's rich text: letters, digits and spaces, one letter or digit at least.</summary>
    public static bool IsPlainName(string name) => PlainName().IsMatch(name);

    /// <summary>
    /// The frame telling <paramref name="told"/> (at least one), each as <paramref name="line"/> says — one <c>%c</c> for the name, one
    /// <c>%y</c> for the amount —, joined by tabs.
    /// </summary>
    public static JsonArray Frame(string line, IReadOnlyList<TaiXiuRoundWinner> told)
    {
        ArgumentException.ThrowIfNullOrEmpty(line);
        ArgumentNullException.ThrowIfNull(told);
        ArgumentOutOfRangeException.ThrowIfZero(told.Count);
        var parameters = new JsonArray();
        foreach (var winner in told)
        {
            parameters.Add(JsonValue.Create(winner.DisplayName));
            parameters.Add(JsonValue.Create(Amount(winner.Net)));
        }

        return
        [
            JsonValue.Create(5),
            new JsonObject
            {
                ["cmd"] = JsonValue.Create(BroadcastCommand),
                ["mgs"] = JsonValue.Create(string.Join('\t', Enumerable.Repeat(line, told.Count))),
                ["params"] = parameters,
            },
        ];
    }

    /// <summary>"29.595.000": the client's grouping, as its own lines write an amount (StringUtil.formatMoneyNumberWithDot).</summary>
    public static string Amount(long coins) => coins.ToString("#,0", CultureInfo.InvariantCulture).Replace(',', '.');

    [GeneratedRegex(@"^[\p{L}\p{N} ]*[\p{L}\p{N}][\p{L}\p{N} ]*\z", RegexOptions.CultureInvariant)]
    private static partial Regex PlainName();
}
