namespace Platform.Infrastructure.Games.Live.C5;

/// <summary>
/// Formats a C5 game's raw <c>result</c> string for the dashboard. Only the known game types get a friendly label; the
/// rest show the raw string (the data is still mirrored verbatim). Bầu Cua's result is three animal names joined by '-'
/// (verified: "chicken-crab-gourd"), mapped to Vietnamese here.
/// </summary>
public static class C5ResultParser
{
    private static readonly Dictionary<string, string> AnimalName = new(StringComparer.OrdinalIgnoreCase)
    {
        ["deer"] = "Nai",
        ["gourd"] = "Bầu",
        ["chicken"] = "Gà",
        ["fish"] = "Cá",
        ["crab"] = "Cua",
        ["shrimp"] = "Tôm",
    };

    /// <summary>Bầu Cua: "chicken-crab-gourd" → "Gà · Cua · Bầu"; empty if it is not three known animals.</summary>
    public static string BauCuaLabel(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return "";
        }

        var parts = raw.Split('-', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length != 3)
        {
            return "";
        }

        var names = new string[3];
        for (var i = 0; i < 3; i++)
        {
            if (!AnimalName.TryGetValue(parts[i], out var name))
            {
                return "";
            }

            names[i] = name;
        }

        return string.Join(" · ", names);
    }
}
