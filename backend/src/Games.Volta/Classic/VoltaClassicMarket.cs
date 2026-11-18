using System.Globalization;

namespace Games.Volta.Classic;

/// <summary>
/// The 313 page's one market and its selections. The page reads its two prices from the match's <c>[7][16][0]</c>, the line
/// <c>"&lt;odds&gt;*&lt;selection&gt; &lt;odds&gt;*&lt;selection&gt;"</c> split on the space and the star (r006/VoltaSocket.ts:126-150), and sends a bet back with
/// the selection it took and nothing else that names the match (<c>{displayOdds, selectionId, stake, winnings}</c>,
/// r006/VoltaBetting.ts:112-117). So the selection names the match and the gate: the provider's own shape, the match number then the gate's
/// letter — <c>"406203h"</c> (the capture of 2026-11-18: <c>"1.98*&lt;id&gt;h 1.98*&lt;id&gt;a"</c> in 8 291 of 8 291 frames, no offer id).
/// </summary>
public static class VoltaClassicMarket
{
    /// <summary>The line of a match's two prices, at the rate 313 pays: <c>"1.98*406203h 1.98*406203a"</c>.</summary>
    public static string OddsLine(long eventId) =>
        string.Join(' ', VoltaGates.All.Select(gate => VoltaClassicRules.DisplayOdds + "*" + SelectionOf(eventId, gate)));

    /// <summary>The selection of <paramref name="gate"/> in match <paramref name="eventId"/>: <c>"406203h"</c>.</summary>
    public static string SelectionOf(long eventId, VoltaGate gate)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(eventId);
        return eventId.ToString(CultureInfo.InvariantCulture) + VoltaGates.LetterOf(gate);
    }

    /// <summary>
    /// The match and gate a selection names: one to eighteen digits (no sign, no leading zero), then <c>h</c> or <c>a</c>. Anything else — an
    /// empty string the page sends for a match it had no prices for (r006/VoltaBetting.ts:87-89), a selection of another shape — names
    /// nothing.
    /// </summary>
    public static bool TryReadSelection(string? selection, out long eventId, out VoltaGate gate)
    {
        eventId = 0;
        gate = default;
        if (selection is not { Length: >= 2 and <= 19 }
            || !VoltaGates.TryGateOfLetter(selection[^1..], out var named)
            || selection[0] == '0'
            || !long.TryParse(selection.AsSpan(0, selection.Length - 1), NumberStyles.None, CultureInfo.InvariantCulture, out var id))
        {
            return false;
        }

        eventId = id;
        gate = named;
        return true;
    }
}
