using Platform.Core.Identity;

namespace Platform.Api.Dialects.SimmsJson;

/// <summary>
/// The generation-B VIP profile (docs/cong/go88/HOP-DONG-DANG-NHAP.md §4.3). The portal runs no VIP programme: every player is without a
/// level and without a reward waiting, and the VIP tab stays hidden (the profile has no <c>loyalty</c> key,
/// T627/LoyaltyConfigManager.ts:13). The client asks all the same — the lobby and the player's popup for their badge, which ignore a
/// failure (T627/PopupUserInfo.ts:161-189), and the popup's VIP layer, which is active in the prefab: <c>LayerLoyalty.onEnable</c> runs at
/// every opening and toasts "Có lỗi xảy ra" for anything but <c>code 200</c> with <c>data</c> (T627/LayerLoyalty.ts:100-106,
/// T627/LoyaltyService.ts:66-81; Go88 has the same code in T626).
/// </summary>
internal static partial class SimmsJsonRest
{
    /// <summary>Asked on the session check's origin (LoyaltyService.ApiHost), so the path is the client's own, not the profile's.</summary>
    public const string LoyaltyProfilePath = "/loyalty/ext/v1/profile";

    private static readonly LoyaltyProfileReply NoLoyalty = new(Ok, OkCode, "", new LoyaltyProfile("", "", new LoyaltyRewards(0, 0)));

    private static async Task<object> LoyaltyProfileAsync(HttpContext http, IIdentityService identity, CancellationToken ct) =>
        await identity.AuthenticateSessionAsync(SessionOf(http) ?? "", ct) is null
            ? Error(SessionEndedCode, IdentityMessages.SessionEnded)
            : NoLoyalty;
}
