using System.Collections.Frozen;
using System.Diagnostics;
using System.Text.Json.Nodes;
using Platform.Core.Identity;
using Platform.Core.Live;
using Platform.Infrastructure.Games.Live.Money;

namespace Platform.GameHost.Games.Live.C5;

/// <summary>
/// The C5 game socket as the generation-B clients' eight C5 bundles speak it (docs/cong/THIET-KE-C5-DOI-B.md §2.2, §5 D1–D4):
/// <list type="bullet">
/// <item>the URL names the table by the client's own id, <c>lctp_*</c> (MessageCardGameHandler.ts, Go88 T642:198-205, Hitclub
/// T643:196-203), read as the game whose lane id it stands for (<see cref="WireGameIds"/>); the lanes' own ids are no ids of this wire;</item>
/// <item>the token is the lobby's socket signature (<c>sg_…</c>: the host's <c>getLogin().token</c>, C5XocDiaLiveBigWinBuild.ts:7150-7161
/// and the same in every bundle), its login live as the card socket's is (<see cref="IIdentityService.AuthenticateSocketAsync"/>);</item>
/// <item>a token that stands for no login is told <c>{"code":198}</c> — the page reads its token again and reopens, three times at most,
/// then says "Phiên đăng nhập hết hạn" (C5XocDiaLiveBigWinBuild.ts:7280, 7321-7329) —, a login that ended <c>{"code":199}</c> — the page
/// stops reconnecting (:7330-7332; Bầu Cua, Rồng Hổ and Sicbo say "Bạn đã đăng xuất khỏi bàn.").</item>
/// <item>a refused bet or tip is told the code its bundle reads for the refusal's kind (<see cref="CodeOf"/>), the seat's words as its
/// <c>message</c> — never <c>code 1</c>, which no bundle reads (a refused bet would sit on the table with no word).</item>
/// </list>
/// </summary>
internal sealed class SimmsJsonC5Dialect(IIdentityService identity) : IC5Dialect
{
    /// <summary>
    /// The client's table ids and the lane ids they stand for (docs/cong/DOI-CHIEU-NHA-CUNG-CAP.md §4.3): Bầu Cua 323, Xóc Đĩa 321,
    /// Baccarat Long Bảo 328, Baccarat 324, Rồng Hổ 320, Sicbo 322, Tài Xỉu JP 327, Roulette 435 — whose lane id is already the client's.
    /// </summary>
    internal static FrozenDictionary<string, string> WireGameIds { get; } = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["lctp_baucua_77784"] = "bc_77784",
        ["lctp_xocdia_77786"] = "xd_77786",
        ["lctp_baccarat_77779"] = "bacca_77779",
        ["lctp_baccarat_77778"] = "bacca_77778",
        ["lctp_dragontiger_314"] = "dt_314",
        ["lctp_sicbo_77783"] = "sb_77783",
        ["lctp_sicbo_77782"] = "sb_77782",
        ["lctp_roulette_77886"] = "lctp_roulette_77886",
    }.ToFrozenDictionary(StringComparer.Ordinal);

    /// <summary>The bundle each client table id opens (C5GameAdapter.ts:20-47, 49-51; MessageCardGameHandler.ts G T642:198-205): whose codes its page reads.</summary>
    internal static FrozenDictionary<string, C5Bundle> Bundles { get; } = new Dictionary<string, C5Bundle>(StringComparer.Ordinal)
    {
        ["lctp_baucua_77784"] = C5Bundle.BauCua,
        ["lctp_xocdia_77786"] = C5Bundle.XocDia,
        ["lctp_baccarat_77779"] = C5Bundle.Baccarat,
        ["lctp_baccarat_77778"] = C5Bundle.Baccarat2,
        ["lctp_dragontiger_314"] = C5Bundle.RongHo,
        ["lctp_sicbo_77783"] = C5Bundle.SicboBigWin,
        ["lctp_sicbo_77782"] = C5Bundle.TaiXiuJackpot,
        ["lctp_roulette_77886"] = C5Bundle.Roulette,
    }.ToFrozenDictionary(StringComparer.Ordinal);

    /// <summary>A token that stands for no login: the page reads its token again and reopens.</summary>
    internal static readonly byte[] SessionLostFrame = """{"code":198}"""u8.ToArray();

    /// <summary>A login that ended: the page stops reconnecting.</summary>
    internal static readonly byte[] LoggedOutFrame = """{"code":199}"""u8.ToArray();

    public byte[] NobodyFrame => SessionLostFrame;

    public byte[] LoginEndedFrame => LoggedOutFrame;

    public string? WireGameIdOf(string urlGameId) => WireGameIds.GetValueOrDefault(urlGameId);

    /// <summary>
    /// <c>{code, message}</c>: the code of <paramref name="pageGameId"/>'s bundle for the refusal's kind (<see cref="CodeOf"/>), the words of
    /// the seat's Sunwin frame as its message — a frame with none (Rồng Hổ's failed tip, …) has none: the bundle says its own.
    /// A page id of no bundle cannot be: its socket was refused (404). It throws: the socket closes, nothing is said wrong.
    /// </summary>
    public JsonObject Refusal(string pageGameId, C5Refusal refusal, JsonObject sunwinFrame)
    {
        ArgumentNullException.ThrowIfNull(refusal);
        ArgumentNullException.ThrowIfNull(sunwinFrame);
        if (!Bundles.TryGetValue(pageGameId, out var bundle))
        {
            throw new InvalidOperationException($"The C5 page id {pageGameId} names no generation-B bundle: no refusal code for it.");
        }

        return WithWords(CodeOf(bundle, refusal), sunwinFrame);
    }

    /// <summary>
    /// The code Sicbo Big Win shows a voided round's words under (§2.6): none of its named codes (<c>CmdSicbwWs</c>, SBW:10395-10430)
    /// and none of its text table (<c>SICBW_ERR_TEXT</c>, 10431-10449), so its switch's <c>default</c> (10564-10565): the words and
    /// "(418)" in a toast, and its first bet not yet confirmed dropped (10570-10573, 11973-11976, 11986-11993) — no balance of its own, no
    /// close, no bet stopped; the empty 103 after it clears the table. The lowest code past its named ones. Its 406, Sunwin's code, reads
    /// "Bạn không đủ số dư" (10438, 10555-10556).
    /// </summary>
    internal const int RoundVoidedCode = 418;

    /// <summary>
    /// <c>{code: 418, message}</c> on Sicbo Big Win's page, the one page whose seat tells a voided round. Another page id throws, as a
    /// refusal's does: the socket closes, nothing is said wrong.
    /// </summary>
    public JsonObject RoundVoided(string pageGameId, JsonObject sunwinFrame)
    {
        ArgumentNullException.ThrowIfNull(sunwinFrame);
        if (!Bundles.TryGetValue(pageGameId, out var bundle) || bundle != C5Bundle.SicboBigWin)
        {
            throw new InvalidOperationException($"The C5 page id {pageGameId} names no generation-B bundle that is told a voided round.");
        }

        return WithWords(RoundVoidedCode, sunwinFrame);
    }

    /// <summary>
    /// The code a bundle reads for a refusal (docs/cong/THIET-KE-C5-DOI-B.md §2.3; the table the portal lead approved, §8.1 question 3).
    /// Tài Xỉu JP, Sicbo and Roulette read codes of their own (TXJ:7295-7322, 7366-7388; SBW:10431-10449, 10513-10569;
    /// RLT:10484-10577): 409 closed, 406 short of coins, 407 past a limit, 405 a bet they refuse, 402 a failed transaction, 412 a failed
    /// tip. The five others read 409 closed, 408 a refused bet with the frame's words, 413 short of coins, 400 a message with its words
    /// (XD:7286-7337; BC:8726-8742, 8786-8806; RH:9832-9875; BAC:7495-7552; BAC2:7519-7586) — Baccarat2's short of coins is 406, and
    /// its 407 is "Thao tác quá nhanh" (BAC2:7563), never said. None is ever 1 (no bundle reads it), nor 401, 403, 411, 414 or 415:
    /// Tài Xỉu JP stops on those (TXJ:7323-7329, 7379-7381), Roulette and Sicbo too. A reason this table does not name throws: its test
    /// runs over every reason of both enums, so a reason added and forgotten here is red.
    /// </summary>
    internal static int CodeOf(C5Bundle bundle, C5Refusal refusal)
    {
        ArgumentNullException.ThrowIfNull(refusal);
        var ownCodes = bundle is C5Bundle.TaiXiuJackpot or C5Bundle.SicboBigWin or C5Bundle.Roulette;
        return refusal.What switch
        {
            C5Refused.Bet => refusal.BetReason switch
            {
                LiveBetRefusal.RoundClosed => 409,
                LiveBetRefusal.InsufficientFunds =>
                    bundle is C5Bundle.XocDia or C5Bundle.BauCua or C5Bundle.RongHo or C5Bundle.Baccarat ? 413 : 406,
                LiveBetRefusal.OverGateLimit or LiveBetRefusal.OverRoundLimit => ownCodes ? 407 : 408,
                LiveBetRefusal.Malformed or LiveBetRefusal.UnknownGate or LiveBetRefusal.BelowLeast or LiveBetRefusal.NotAUnit
                    or LiveBetRefusal.ExclusiveGate => ownCodes ? 405 : 408,

                // A login that ended: as a failed transaction — 415 would stop Tài Xỉu JP for good; the socket itself is told
                // LoginEndedFrame by the bus and closed.
                LiveBetRefusal.SessionEnded => ownCodes ? 402 : 408,
                _ => throw Unnamed(refusal),
            },
            C5Refused.BetBanned or C5Refused.BetBusy => ownCodes ? 402 : 408,
            C5Refused.Tip => refusal.TipReason switch
            {
                LiveTipRefusal.InsufficientFunds => 413,
                LiveTipRefusal.Malformed or LiveTipRefusal.SessionEnded or LiveTipRefusal.GameClosed => ownCodes ? 412 : 400,
                _ => throw Unnamed(refusal),
            },
            C5Refused.TipBanned or C5Refused.TipBusy => ownCodes ? 412 : 400,
            _ => throw Unnamed(refusal),
        };
    }

    public async Task<C5Admission> AdmitAsync(string token, CancellationToken cancellationToken)
    {
        if (await identity.AuthenticateSocketAsync(token, cancellationToken) is { } player)
        {
            return C5Admission.Admitted(player);
        }

        // Refused: why, for the frame — one more query, on the rare path only (as the card socket's LogIn, SocketSession).
        return await identity.WhyLoginEndedAsync(token, cancellationToken) is LoginEnd.None or LoginEnd.Unknown
            ? C5Admission.Refused(SessionLostFrame)
            : C5Admission.Refused(LoggedOutFrame);
    }

    /// <summary>
    /// Every bundle's chat (the same class in all eight, XD:1652-1849) pings every 15 s once its room is told (XD:1653, 1692-1701, 1811-1816;
    /// only while <c>isConnected</c>, which waits for BACK_ROOM_DATA, 1722) and counts the PONG (1718-1719). The transport reconnects a socket
    /// silent for 30 s — any frame counts —, checked every 5 s (1352-1356, 1485-1489, 1504-1529): a PONG every 30 s alone is at that edge; one for each ping keeps it 15 s off.
    /// </summary>
    public bool AnswersChatPing => true;

    /// <summary>
    /// Every bundle's chat (XD:1652-1849, the same in all eight) reads, beyond Sunwin's frames:
    /// <list type="bullet">
    ///   <item><c>memberId</c> of BACK_ROOM_DATA as the page's own (XD:2699-2700) and of each line (XD:3148), its own lines marked by
    ///   them (XD:3004-3006);</item>
    ///   <item><c>minBalance</c> of BACK_ROOM_DATA (XD:1723, 1774-1789) as the balance it checks before it sends (XD:1823) and writes
    ///   in its words (XD:1794);</item>
    ///   <item>a BACK_ERROR's <c>type</c> for its words: USER_BLOCKED, RATE_LIMIT_EXCEEDED among them (XD:1631-1645, 1790-1806).</item>
    /// </list>
    /// </summary>
    public C5ChatExtras ChatExtras { get; } = new(Members: true, LeastBalance: true, RefusalKinds: true);

    public C5Extras ExtrasOf(string pageGameId) =>
        Bundles.TryGetValue(pageGameId, out var bundle)
            ? ExtrasOf(bundle)
            : throw new InvalidOperationException($"The C5 page id {pageGameId} names no generation-B bundle: nothing known of what it reads.");

    /// <summary>
    /// What each bundle reads (docs/cong/THIET-KE-C5-DOI-B.md §2.7). Every one shows the <c>balance</c> of its 100 and of a 102 (XD:11107-11113,
    /// 11271-11274; TXJ:10736-10746, 10899; BC and RLT as their seats tell it today; RH:10966-10967, 11146-11148, 9849-9850; SBW:11754-11755,
    /// 11925-11927, 10530-10531; BAC:11582-11588, 11753, 7514-7516; BAC2:12765-12771, 12953, 7538-7540). Xóc Đĩa, Tài Xỉu JP and Bầu Cua tell
    /// a new round by a change of <c>roundId</c> (XD:11114, 11154-11158, 11485-11490; TXJ:10747; BC:10248-10252), which their seats did not
    /// tell; the others' seats tell it on every wire already.
    /// </summary>
    internal static C5Extras ExtrasOf(C5Bundle bundle) =>
        new(Balance: true, RoundId: bundle is C5Bundle.XocDia or C5Bundle.TaiXiuJackpot or C5Bundle.BauCua);

    /// <summary><c>{code}</c>, and the words of the seat's Sunwin frame as its <c>message</c> when it has some.</summary>
    private static JsonObject WithWords(int code, JsonObject sunwinFrame)
    {
        var frame = new JsonObject { ["code"] = code };
        if (sunwinFrame["message"] is JsonValue words && words.TryGetValue<string>(out var message))
        {
            frame["message"] = message;
        }

        return frame;
    }

    private static UnreachableException Unnamed(C5Refusal refusal) =>
        new($"No generation-B code for the C5 refusal {refusal}: add it to SimmsJsonC5Dialect.CodeOf (docs/cong/THIET-KE-C5-DOI-B.md §8.1 question 3).");
}

/// <summary>
/// The generation-B clients' eight C5 bundles (docs/cong/THIET-KE-C5-DOI-B.md §0, §2.3): each reads its own codes. <see cref="Baccarat"/>
/// is <c>c5_baccarat</c> (Long Bảo's table, 328), <see cref="Baccarat2"/> <c>c5_baccarat2</c> (324).
/// </summary>
internal enum C5Bundle
{
    XocDia = 1,
    TaiXiuJackpot,
    BauCua,
    RongHo,
    Roulette,
    SicboBigWin,
    Baccarat,
    Baccarat2,
}
