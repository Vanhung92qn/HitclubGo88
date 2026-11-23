using System.Globalization;
using Platform.Infrastructure.Hosting;

namespace Platform.Api.ClientConfig;

/// <summary>
/// The table servers get-bid lists (<c>servers[]</c>; docs/THIET-KE-P6.md §4.4, docs/HOP-DONG-TIEN-LEN.md §1) — behind
/// the ONE switch the game host holds its card tables by: <see cref="SlotKey"/>. Absent or empty: no card tables, and
/// the list is empty, as before them. A slot from 1 to 9: the list names that one table server, whose sockets the page
/// opens on <c>/ws/cardgame-s&lt;slot&gt;</c> (MessagePack) and <c>/ws/cardgame-s&lt;slot&gt;-json</c>.
/// </summary>
/// <remarks>
/// The API and the game host are two processes: the SAME value must be set for both (<c>Tables__Slot</c> in the
/// environment). A page is sent to a table server by its number — <c>ri.sid</c> of cmd 313, <c>lr.sid</c> of cmd 100 —
/// and joins only when this list has an element of that <c>id</c>: without it nothing happens at all
/// (GamePlayManager.ts:106-134). One colour holding one slot sets <see cref="SlotKey"/> for both processes (the thin
/// slice); two colours, a slot each, set <see cref="ServersKey"/> = <c>1,2</c> for the API and each colour its own
/// <see cref="SlotKey"/>.
/// </remarks>
public static class TableServers
{
    /// <summary>The game host's own key (<c>TableHostOptions.SlotKey</c>): one switch for the two processes.</summary>
    public const string SlotKey = "Tables:Slot";

    /// <summary>
    /// The table servers of a deployment with two colours, a slot each (<c>1,2</c>; docs/THIET-KE-P6.md §4.4): the API
    /// is no colour, and lists them ALL — the page loads the list once, at boot, and must find whichever slot it is sent
    /// to after a switch of colours. Set, it wins over <see cref="SlotKey"/>.
    /// </summary>
    public const string ServersKey = "Tables:Servers";

    public const int LowestSlot = 1;

    /// <summary>One digit, as the game host reads it.</summary>
    public const int HighestSlot = 9;

    /// <summary>The slot configured, or null: no table server.</summary>
    /// <exception cref="InvalidOperationException">The value is neither absent nor a slot: the host must not start.</exception>
    public static int? ParseSlot(string? configured)
    {
        if (string.IsNullOrWhiteSpace(configured))
        {
            return null;
        }

        if (!int.TryParse(configured, NumberStyles.None, CultureInfo.InvariantCulture, out var slot) || slot is < LowestSlot or > HighestSlot)
        {
            throw new InvalidOperationException(
                $"{SlotKey} must be a table-server slot from {LowestSlot} to {HighestSlot}, or absent when no host holds card tables; it is '{configured}'. Refusing to start.");
        }

        return slot;
    }

    /// <summary>
    /// The slots of <see cref="ServersKey"/> — each from 1 to 9, each once, ascending — or, without it, the one of
    /// <see cref="SlotKey"/>; empty: no table server.
    /// </summary>
    /// <exception cref="InvalidOperationException">A value is not slots: the host must not start.</exception>
    public static IReadOnlyList<int> ParseSlots(string? servers, string? slot)
    {
        if (string.IsNullOrWhiteSpace(servers))
        {
            return ParseSlot(slot) is { } one ? [one] : [];
        }

        var parsed = new SortedSet<int>();
        foreach (var part in servers.Split(','))
        {
            var text = part.Trim();
            if (!int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var each) || each is < LowestSlot or > HighestSlot || !parsed.Add(each))
            {
                throw new InvalidOperationException(
                    $"{ServersKey} must list table-server slots from {LowestSlot} to {HighestSlot}, each once, separated by commas; it is '{servers}'. Refusing to start.");
            }
        }

        return [.. parsed];
    }

    /// <summary>The list for <paramref name="slots"/>: a table server each, or nothing.</summary>
    public static IReadOnlyList<TableServer> For(PublicOrigin origin, IReadOnlyList<int> slots)
    {
        ArgumentNullException.ThrowIfNull(origin);
        ArgumentNullException.ThrowIfNull(slots);
        return [.. slots.Select(slot => new TableServer(slot, origin.Wss(Path(slot) + "-json"), origin.Wss(Path(slot))))];
    }

    /// <summary>The path the game host serves that slot on (<c>RealtimeEndpoints.TableServerPaths</c>).</summary>
    private static string Path(int slot) => "/ws/cardgame-s" + slot.ToString(CultureInfo.InvariantCulture);
}
