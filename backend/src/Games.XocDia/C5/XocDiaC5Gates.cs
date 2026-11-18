using Platform.Core.Live;

namespace Games.XocDia.C5;

/// <summary>
/// The seven gates of Xóc Đĩa's C5 page, shared by its two C5 versions — Xóc Đĩa Techplay (gid 321, <c>c5-xocdialivestream</c>) and Xóc
/// Đĩa Jackpot (gid 329, <c>c5-xocdiajackpot</c>); docs/HOP-DONG-XOC-DIA-C5.md §4. The page names a gate by the number of RED faces it
/// wins on (<c>"0_red"</c>…<c>"4_red"</c>) or by its parity (<c>"even"</c>, <c>"odd"</c>) — r000/C5XDLDataManager.ts:48-57, the bet table's
/// <c>_tableName</c>s (scenes/C5XocDiaLiveScene.scene) —, and the Dealer's result is the count of red faces, "0" to "4" (docs/THIET-KE-LIVE.md
/// §4.3; measured on production 2026-11-16). Who wins is the family's own condition (<see cref="Gates.Wins"/>, read off the white
/// faces: 4 − red). What a winning gate returns is each version's own table, not this file's. A gate is stored by the money layer as the
/// family's <see cref="Gate"/> + 1 (1..7). Pure.
/// </summary>
public static class XocDiaC5Gates
{
    /// <summary>The most red faces a result can show: all four coins.</summary>
    public const int MostReds = Gates.MaxWhiteCount;

    /// <summary>The seven gates, by the family's order (<see cref="Gates.All"/>).</summary>
    public static IReadOnlyList<Gate> All => Gates.All;

    /// <summary>The seven gates as the money layer stores them (1..7), by the family's order.</summary>
    public static IReadOnlyList<short> Stored { get; } = [.. Gates.All.Select(GateOf)];

    /// <summary>A gate as the money layer stores it: the family's eid + 1 (1..7).</summary>
    public static short GateOf(Gate gate) => (short)((int)gate + 1);

    /// <summary>The gate stored as <paramref name="stored"/>; false for any number that is not one of the seven.</summary>
    public static bool TryGateOf(short stored, out Gate gate)
    {
        if (Gates.IsValid(stored - 1))
        {
            gate = (Gate)(stored - 1);
            return true;
        }

        gate = default;
        return false;
    }

    /// <summary>The gate's name on the wire, exactly as the page writes and reads it (r000/C5XDLDataManager.ts:48-57).</summary>
    public static string WireName(Gate gate) => gate switch
    {
        Gate.Even => "even",
        Gate.Odd => "odd",
        Gate.FourWhite => "0_red",
        Gate.ThreeWhite => "1_red",
        Gate.DoublePair => "2_red",
        Gate.ThreeRed => "3_red",
        Gate.FourRed => "4_red",
        _ => throw new ArgumentOutOfRangeException(nameof(gate), gate, "Not a gate of Xóc Đĩa."),
    };

    /// <summary>The gate a wire name names, matched exactly — the page sends its names in lower case, as it reads them (r007/C5XDLHelper.ts:23-25).</summary>
    public static bool TryParseWireName(string? name, out Gate gate)
    {
        foreach (var candidate in Gates.All)
        {
            if (string.Equals(WireName(candidate), name, StringComparison.Ordinal))
            {
                gate = candidate;
                return true;
            }
        }

        gate = default;
        return false;
    }

    /// <summary>The gate's words, as the page writes them (r007/C5XDLHelper.ts:27-44).</summary>
    public static string Words(Gate gate) => gate switch
    {
        Gate.Even => "Chẵn",
        Gate.Odd => "Lẻ",
        Gate.FourWhite => "4 Trắng",
        Gate.ThreeWhite => "3 Trắng",
        Gate.DoublePair => "Sấp Đôi",
        Gate.ThreeRed => "3 Đỏ",
        Gate.FourRed => "4 Đỏ",
        _ => throw new ArgumentOutOfRangeException(nameof(gate), gate, "Not a gate of Xóc Đĩa."),
    };

    /// <summary>
    /// The red faces of a Dealer's result: exactly one character <c>'0'</c>..<c>'4'</c> — no space, no sign, no leading zero, no other
    /// digit. Anything else is not a result of this page, and is never guessed at.
    /// </summary>
    public static bool TryReadReds(string? resultRaw, out int reds)
    {
        if (resultRaw is { Length: 1 } && resultRaw[0] is >= '0' and <= '4')
        {
            reds = resultRaw[0] - '0';
            return true;
        }

        reds = 0;
        return false;
    }

    /// <summary>
    /// The red faces of a result in either of its stored forms: the plain one (<see cref="TryReadReds"/>, <c>"4"</c>) or a lightning
    /// result (<see cref="LiveLightning"/>: <c>"1|1_red=3"</c>, <c>"4|"</c> — Xóc Đĩa Jackpot's rounds from live-core-15 on) whose result is
    /// a plain one. For what the page shows and what the jackpot reads: what a gate RETURNS is the version's own rules, which read the
    /// lightning strictly (an unreadable one pays nothing).
    /// </summary>
    public static bool TryReadRedsInEitherForm(string? resultRaw, out int reds)
    {
        if (TryReadReds(resultRaw, out reds))
        {
            return true;
        }

        if (LiveLightning.TryRead(resultRaw, out var result, out _) && TryReadReds(result, out reds))
        {
            return true;
        }

        reds = 0;
        return false;
    }

    /// <summary>
    /// The result as the page is told it — the red faces alone, <c>"0"</c>..<c>"4"</c> (r007/C5XDLHelper.ts:65-85 reads it so) — from either
    /// stored form (<see cref="TryReadRedsInEitherForm"/>); null when it is neither.
    /// </summary>
    public static string? ShownResult(string? resultRaw) =>
        TryReadRedsInEitherForm(resultRaw, out var reds) ? reds.ToString(System.Globalization.CultureInfo.InvariantCulture) : null;

    /// <summary>Whether <paramref name="gate"/> wins on <paramref name="reds"/> red faces (0 to 4): the family's condition on the white ones.</summary>
    public static bool Wins(Gate gate, int reds)
    {
        if (reds is < 0 or > MostReds)
        {
            throw new ArgumentOutOfRangeException(nameof(reds), reds, "A red-face count is 0 to 4.");
        }

        return Gates.Wins(gate, MostReds - reds);
    }

    /// <summary>
    /// The result as the page writes it in its bet history: the parity, then the face gate, joined by a comma with no space — "Chẵn,Sấp Đôi"
    /// (r002/C5XDLHistoryBetItemView_2.ts:131 over r007/C5XDLHelper.ts:65-85).
    /// </summary>
    public static string ResultWords(int reds)
    {
        if (reds is < 0 or > MostReds)
        {
            throw new ArgumentOutOfRangeException(nameof(reds), reds, "A red-face count is 0 to 4.");
        }

        var parity = reds % 2 == 0 ? Gate.Even : Gate.Odd;
        var face = reds switch
        {
            0 => Gate.FourWhite,
            1 => Gate.ThreeWhite,
            2 => Gate.DoublePair,
            3 => Gate.ThreeRed,
            _ => Gate.FourRed,
        };
        return Words(parity) + "," + Words(face);
    }
}
