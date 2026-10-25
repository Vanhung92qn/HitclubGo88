using System.Globalization;

namespace Platform.GameHost.Tables;

/// <summary>
/// Whether this host holds card tables, and for which table-server slot (docs/THIET-KE-P6.md §4.4, §5.16) — read once at
/// startup: a host with an invalid value dies there, never at its first table.
/// </summary>
/// <remarks>
/// ONE switch, OFF unless set: a host without <see cref="SlotKey"/> registers nothing of the tables and serves no room
/// frame, exactly as every host did before them. With it the host claims that slot at start-up, sweeps what the slot's
/// earlier epochs left, and only then serves its tables.
/// </remarks>
internal sealed class TableHostOptions
{
    /// <summary>The table-server slot this host holds: <c>1</c> to <c>9</c> (the client's <c>servers[].id</c>). Absent or empty: the host holds no tables.</summary>
    public const string SlotKey = "Tables:Slot";

    public const int LowestSlot = 1;

    /// <summary>One digit: the first character of a table number is its server (<c>ck_card_host_slot</c>).</summary>
    public const int HighestSlot = 9;

    private TableHostOptions(int? slot) => Slot = slot;

    /// <summary>The slot this host holds, or null: no tables.</summary>
    public int? Slot { get; }

    public static TableHostOptions FromConfiguration(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        var text = configuration[SlotKey];
        if (string.IsNullOrWhiteSpace(text))
        {
            return new TableHostOptions(null);
        }

        if (!int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var slot) || slot is < LowestSlot or > HighestSlot)
        {
            throw new InvalidOperationException(
                $"{SlotKey} must be a table-server slot from {LowestSlot} to {HighestSlot}, or absent for a host that holds no card tables; it is '{text}'.");
        }

        return new TableHostOptions(slot);
    }
}
