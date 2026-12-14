using System.Collections.Frozen;
using Platform.Core.Identity;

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

    /// <summary>A token that stands for no login: the page reads its token again and reopens.</summary>
    internal static readonly byte[] SessionLostFrame = """{"code":198}"""u8.ToArray();

    /// <summary>A login that ended: the page stops reconnecting.</summary>
    internal static readonly byte[] LoggedOutFrame = """{"code":199}"""u8.ToArray();

    public byte[] NobodyFrame => SessionLostFrame;

    public byte[] LoginEndedFrame => LoggedOutFrame;

    public string? WireGameIdOf(string urlGameId) => WireGameIds.GetValueOrDefault(urlGameId);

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
}
