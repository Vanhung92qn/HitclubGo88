using System.Globalization;
using System.Text.Json;

namespace Platform.Infrastructure.Games.Live.C5;

/// <summary>
/// Turns a C5 Bầu Cua result — the <c>results</c> array of three animal names (verified from the client's data manager:
/// <c>deer gourd chicken fish crab shrimp</c>) — into the round mirror's raw string and JSON, mapping each animal to its
/// <c>Games.BauCua.Animal</c> eid (Deer 0, Gourd 1, Rooster/chicken 2, Fish 3, Crab 4, Shrimp 5).
/// </summary>
public static class C5ResultParser
{
    private static readonly Dictionary<string, int> AnimalEid = new(StringComparer.OrdinalIgnoreCase)
    {
        ["deer"] = 0,
        ["gourd"] = 1,
        ["chicken"] = 2,
        ["fish"] = 3,
        ["crab"] = 4,
        ["shrimp"] = 5,
    };

    /// <summary>
    /// The three eids, from the upstream's <c>result</c> string — three animal names joined by '-', e.g.
    /// "chicken-crab-gourd" (verified live). Null if it is not three known animals.
    /// </summary>
    public static int[]? ToEids(string? result)
    {
        if (string.IsNullOrWhiteSpace(result))
        {
            return null;
        }

        var parts = result.Split('-', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length != 3)
        {
            return null;
        }

        var eids = new int[3];
        for (var i = 0; i < 3; i++)
        {
            if (!AnimalEid.TryGetValue(parts[i], out var eid))
            {
                return null;
            }

            eids[i] = eid;
        }

        return eids;
    }

    /// <summary>The raw string stored on the round (the three eids, comma-separated, e.g. "0,4,5").</summary>
    public static string RawOf(int[] eids) => string.Join(",", eids);

    /// <summary>The jsonb stored on the round: the three animal eids.</summary>
    public static string JsonOf(int[] eids) =>
        JsonSerializer.Serialize(new { animals = eids });

    /// <summary>A short label for the dashboard, in Vietnamese (e.g. "Nai · Cua · Tôm").</summary>
    public static string Label(int[] eids) => string.Join(" · ", eids.Select(NameOf));

    private static string NameOf(int eid) => eid switch
    {
        0 => "Nai",
        1 => "Bầu",
        2 => "Gà",
        3 => "Cá",
        4 => "Cua",
        5 => "Tôm",
        _ => eid.ToString(CultureInfo.InvariantCulture),
    };
}
