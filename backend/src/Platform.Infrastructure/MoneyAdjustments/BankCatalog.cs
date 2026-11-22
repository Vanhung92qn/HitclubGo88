using System.Collections.Frozen;

namespace Platform.Infrastructure.MoneyAdjustments;

/// <summary>
/// The banks the admin may pick for the client's deposit screen (docs/THIET-KE-NAP-RUT.md §4; the owner, 2026-11-23). One is configured
/// in game.money_request_settings (<c>bank_key</c>); Cashier shows its <see cref="DisplayOf"/> name, and the client loads the icon
/// <c>static/lb_icon_bank_&lt;key&gt;.png</c> from the key — a bank whose icon does not load is never listed (NTP:299-321), so each key here
/// has a shipped icon (deploy/caddy/rs/static/lb_icon_bank_&lt;key&gt;.png). The display name's lower case is the key, so the client's icon
/// URL (name.toLowerCase()) lands on the shipped file. A key off this catalog is refused by the admin endpoint and, were one ever stored,
/// only hides the bank — no coins are touched.
/// </summary>
public static class BankCatalog
{
    /// <summary>Key → the name shown (its lower case is the key, matching the icon file).</summary>
    private static readonly FrozenDictionary<string, string> Banks = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["vietcombank"] = "Vietcombank",
        ["techcombank"] = "Techcombank",
        ["mbbank"] = "MBBank",
        ["acb"] = "ACB",
    }.ToFrozenDictionary(StringComparer.Ordinal);

    /// <summary>The key the one settings row is born with (V477's default).</summary>
    public const string DefaultKey = "vietcombank";

    /// <summary>The keys, in the order the admin dropdown lists them.</summary>
    public static IReadOnlyList<string> Keys { get; } = ["vietcombank", "techcombank", "mbbank", "acb"];

    /// <summary>Whether <paramref name="key"/> is a bank of the catalog.</summary>
    public static bool Has(string? key) => key is not null && Banks.ContainsKey(key);

    /// <summary>The name shown for a key, or the key itself if it is off the catalog (so a stray key still shows something).</summary>
    public static string DisplayOf(string key) => Banks.TryGetValue(key, out var name) ? name : key;
}
