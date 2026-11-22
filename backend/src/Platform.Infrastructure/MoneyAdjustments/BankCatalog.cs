using System.Collections.Frozen;

namespace Platform.Infrastructure.MoneyAdjustments;

/// <summary>One bank of the catalog: its fixed id on the wire, its key, the name the client shows, and its NAPAS BIN (for the VietQR).</summary>
/// <param name="Id">
/// The bank's id in fetchBankAccounts — also its one account's id. The client keeps it (LASTEST_SELECTED_CASHOUT_BANK_ID) and sends it
/// back in a slip (bankId, bankAccountId): never renumbered, never reused for another bank; a new bank takes a new id.
/// </param>
/// <param name="Key">The bank's key: the name's lower case, and the icon's file (lb_icon_bank_&lt;key&gt;.png).</param>
/// <param name="Name">The name the client shows; its lower case is <paramref name="Key"/> (TopupPopup.ts:365 builds the icon URL from it).</param>
/// <param name="Bin">The NAPAS bank identification number, six digits (api.vietqr.io/v2/banks, checked 2026-11-23).</param>
public sealed record Bank(int Id, string Key, string Name, string Bin);

/// <summary>
/// The banks the cashier may show (docs/THIET-KE-NAP-RUT.md §8; the owner, 2026-11-23): every bank whose logo the sandbox serves itself —
/// fetched ONCE from the upstream's static CDN and kept in deploy/caddy/rs/static (the owner: never hot-linked, so its outage is not
/// ours). The client lists a bank only once EVERY listed icon loaded (NganHangTaoPhieuTopupView.ts:299-321: one missing icon and the
/// list never shows), so a bank is here only with its icon shipped. Which banks take deposits or withdrawals, and with what account, is
/// the admin's (game.money_request_bank, V478). Adding a bank: its icon, a new row here (a new id), its BIN.
/// </summary>
public static class BankCatalog
{
    /// <summary>Every bank, in the order the admin page and the client list them by default.</summary>
    public static IReadOnlyList<Bank> All { get; } =
    [
        new(1, "vietcombank", "Vietcombank", "970436"),
        new(2, "techcombank", "Techcombank", "970407"),
        new(3, "mbbank", "MBBank", "970422"),
        new(4, "acb", "ACB", "970416"),
        new(5, "vietinbank", "VietinBank", "970415"),
        new(6, "bidv", "BIDV", "970418"),
        new(7, "vpbank", "VPBank", "970432"),
        new(8, "sacombank", "Sacombank", "970403"),
        new(9, "tpbank", "TPBank", "970423"),
        new(10, "shb", "SHB", "970443"),
        new(11, "hdbank", "HDBank", "970437"),
        new(12, "ocb", "OCB", "970448"),
        new(13, "eximbank", "Eximbank", "970431"),
        new(14, "seabank", "SeABank", "970440"),
        new(15, "lpbank", "LPBank", "970449"),
        new(16, "bacabank", "BacABank", "970409"),
        new(17, "vietbank", "VietBank", "970433"),
        new(18, "pgbank", "PGBank", "970430"),
        new(19, "scb", "SCB", "970429"),
        new(20, "namabank", "NamABank", "970428"),
        new(21, "pvcombank", "PVcomBank", "970412"),
        new(22, "abbank", "ABBANK", "970425"),
        new(23, "ncb", "NCB", "970419"),
        new(24, "kienlongbank", "KienlongBank", "970452"),
    ];

    private static readonly FrozenDictionary<string, Bank> ByKeys = All.ToFrozenDictionary(bank => bank.Key, StringComparer.Ordinal);

    private static readonly FrozenDictionary<int, Bank> ByIds = All.ToFrozenDictionary(bank => bank.Id);

    /// <summary>The bank the settings were born with (V477's default), and V478's first deposit bank.</summary>
    public const string DefaultKey = "vietcombank";

    /// <summary>The keys, in catalog order.</summary>
    public static IReadOnlyList<string> Keys { get; } = [.. All.Select(bank => bank.Key)];

    /// <summary>Whether <paramref name="key"/> is a bank of the catalog.</summary>
    public static bool Has(string? key) => key is not null && ByKeys.ContainsKey(key);

    /// <summary>The bank of <paramref name="key"/>, or null.</summary>
    public static Bank? Of(string? key) => key is not null && ByKeys.TryGetValue(key, out var bank) ? bank : null;

    /// <summary>The bank of a wire id (a slip's bankId or bankAccountId), or null.</summary>
    public static Bank? OfId(int id) => ByIds.TryGetValue(id, out var bank) ? bank : null;

    /// <summary>The name shown for a key, or the key itself if it is off the catalog (so a stray key still shows something).</summary>
    public static string DisplayOf(string key) => Of(key)?.Name ?? key;
}
