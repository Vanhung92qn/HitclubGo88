using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Games.LoDe;

namespace Platform.GameHost.Games.LoDe.Classic;

/// <summary>
/// What one live feed shows of a station still being drawn: for each prize of its layout, each number whole or null (not
/// drawn yet, or some of its digits only — a half-drawn number is no number). Display only: money is settled on the whole sheets
/// of <see cref="XsktSheetReader"/> and <see cref="MinhNgocSheetReader"/>, never on this.
/// </summary>
internal sealed record LiveSheet(SheetLayout Layout, IReadOnlyDictionary<Prize, IReadOnlyList<string?>> Numbers)
{
    /// <summary>A sheet of <paramref name="layout"/> with what <paramref name="cellOf"/> gives for each number: whole, or null for anything else.</summary>
    public static LiveSheet Of(SheetLayout layout, Func<PrizeTier, int, string?> cellOf)
    {
        var numbers = new Dictionary<Prize, IReadOnlyList<string?>>();
        foreach (var tier in layout.Tiers)
        {
            var cells = new string?[tier.Count];
            for (var k = 0; k < tier.Count; k++)
            {
                var cell = cellOf(tier, k);
                cells[k] = cell is not null && cell.Length == tier.Digits && cell.All(char.IsAsciiDigit) ? cell : null;
            }

            numbers[tier.Prize] = cells;
        }

        return new LiveSheet(layout, numbers);
    }
}

/// <summary>What the live box shows of a station: each prize's numbers from the left, with no gap.</summary>
internal sealed record LiveBoard(SheetLayout Layout, IReadOnlyDictionary<Prize, IReadOnlyList<string>> Numbers)
{
    public int Count => Numbers.Values.Sum(numbers => numbers.Count);

    public IReadOnlyList<string> NumbersOf(Prize prize) => Numbers.TryGetValue(prize, out var numbers) ? numbers : [];

    /// <summary>
    /// What both feeds show the same: of each prize, the numbers from the left up to the first one either feed has not whole, or
    /// the two differ on. The client fills a prize's cells from the left and drops the empty ones (LC:862-873), so a gap would
    /// put a number in the wrong cell. Null when nothing is shown yet.
    /// </summary>
    public static LiveBoard? Of(LiveSheet xskt, LiveSheet minhNgoc)
    {
        ArgumentNullException.ThrowIfNull(xskt);
        ArgumentNullException.ThrowIfNull(minhNgoc);
        if (xskt.Layout != minhNgoc.Layout)
        {
            return null;
        }

        var numbers = new Dictionary<Prize, IReadOnlyList<string>>();
        foreach (var tier in xskt.Layout.Tiers)
        {
            var shown = new List<string>();
            for (var k = 0; k < tier.Count; k++)
            {
                var one = xskt.Numbers[tier.Prize][k];
                if (one is null || one != minhNgoc.Numbers[tier.Prize][k])
                {
                    break;
                }

                shown.Add(one);
            }

            if (shown.Count > 0)
            {
                numbers[tier.Prize] = shown;
            }
        }

        return numbers.Count == 0 ? null : new LiveBoard(xskt.Layout, numbers);
    }
}

/// <summary>
/// The stations as the two live feeds call them (xskt's PRV_INFOS, Minh Ngọc's page's <c>tinh</c> lists): a code, a number, each
/// to game.lode_station's code. The North is one station to us, whatever day-number Minh Ngọc gives it.
/// </summary>
internal static class LiveStations
{
    public const string North = "mienbac";

    public static readonly IReadOnlyDictionary<string, string> Xskt = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["AG"] = "angiang", ["BD"] = "binhduong", ["BDI"] = "binhdinh", ["BL"] = "baclieu", ["BP"] = "binhphuoc", ["BT"] = "bentre",
        ["BTH"] = "binhthuan", ["CM"] = "camau", ["CT"] = "cantho", ["DLK"] = "daklak", ["DN"] = "dongnai", ["DNG"] = "danang",
        ["DNO"] = "daknong", ["DT"] = "dongthap", ["GL"] = "gialai", ["HCM"] = "tphcm", ["HG"] = "haugiang", ["KG"] = "kiengiang",
        ["KH"] = "khanhhoa", ["KT"] = "kontum", ["LA"] = "longan", ["LD"] = "dalat", ["NT"] = "ninhthuan", ["PY"] = "phuyen",
        ["QB"] = "quangbinh", ["QNG"] = "quangngai", ["QNM"] = "quangnam", ["QT"] = "quangtri", ["ST"] = "soctrang", ["TG"] = "tiengiang",
        ["TN"] = "tayninh", ["TTH"] = "hue", ["TV"] = "travinh", ["VL"] = "vinhlong", ["VT"] = "vungtau",
    };

    public static readonly IReadOnlyDictionary<int, string> MinhNgoc = new Dictionary<int, string>
    {
        [1] = "tphcm", [2] = "dongthap", [3] = "camau", [7] = "bentre", [8] = "vungtau", [9] = "baclieu", [10] = "dongnai", [11] = "cantho",
        [12] = "soctrang", [13] = "tayninh", [14] = "angiang", [15] = "binhthuan", [16] = "vinhlong", [17] = "binhduong", [18] = "travinh",
        [19] = "longan", [20] = "haugiang", [21] = "binhphuoc", [22] = "tiengiang", [23] = "kiengiang", [24] = "dalat", [26] = "hue",
        [27] = "phuyen", [28] = "quangnam", [29] = "daklak", [30] = "danang", [31] = "khanhhoa", [32] = "binhdinh", [33] = "quangtri",
        [34] = "quangbinh", [35] = "gialai", [36] = "ninhthuan", [37] = "quangngai", [38] = "daknong", [39] = "kontum",
    };
}

/// <summary>
/// xskt.com.vn's live feed (<c>https://njs.xskt.com.vn/sse?channel=XSKTMN</c>, its page's own, read as the page's
/// updateview, getStartPositionMN and getPrizeLength read it): each message <c>{"kqxs":"HCM,LA,BP,HG:digits;mark|digits;mark|…"}</c>,
/// a station's digits one after another in the order they are drawn, the eighth prize first, the last ones those of a number
/// still being drawn. Throws on anything else: a feed that lost its shape gives nothing. Pure.
/// </summary>
internal static class XsktLiveReader
{
    /// <summary>The digits of a whole Central or South sheet: the page's positions end at 76 + 6.</summary>
    private const int MostDigits = 82;

    /// <summary>The North's without its special: the page's positions end at 94 + 4 × 2.</summary>
    private const int MostDigitsNorth = 102;

    public static IReadOnlyDictionary<string, LiveSheet> Read(Region region, string message)
    {
        ArgumentNullException.ThrowIfNull(message);
        var kqxs = (JsonNode.Parse(message) as JsonObject)?["kqxs"]?.GetValue<string>() ?? throw new FormatException("An xskt message without kqxs.");
        return region == Region.North ? ReadNorth(kqxs) : ReadStations(kqxs);
    }

    private static Dictionary<string, LiveSheet> ReadStations(string kqxs)
    {
        var colon = kqxs.IndexOf(':', StringComparison.Ordinal);
        if (colon <= 0)
        {
            throw new FormatException("An xskt message without its stations.");
        }

        var codes = kqxs[..colon].Split(',');
        var parts = kqxs[(colon + 1)..].Split('|');
        if (codes.Length != parts.Length)
        {
            throw new FormatException($"An xskt message of {codes.Length} stations and {parts.Length} parts.");
        }

        var sheets = new Dictionary<string, LiveSheet>(StringComparer.Ordinal);
        for (var k = 0; k < codes.Length; k++)
        {
            var digits = DigitsOf(parts[k]);
            if (digits.Length > MostDigits)
            {
                throw new FormatException($"{digits.Length} digits for a station.");
            }

            // A code we do not know is a station we do not show; the others still are.
            if (LiveStations.Xskt.TryGetValue(codes[k], out var station))
            {
                sheets[station] = SheetOf(SheetLayout.CentralAndSouth, digits, SheetLayout.CentralAndSouth.Tiers.Reverse());
            }
        }

        return sheets;
    }

    /// <summary>
    /// The North, the page's getStartPositionMB: no stations, <c>digits;mark</c>, the first prize's digits first, the seventh's last,
    /// then the day's lot codes as text (<c>…463KP 6KP 8KP;113</c>) and, once the special is out, <c>-special</c> before the mark.
    /// <c>-1</c> is the page's "no draw for Tết".
    /// </summary>
    private static Dictionary<string, LiveSheet> ReadNorth(string kqxs)
    {
        var sheets = new Dictionary<string, LiveSheet>(StringComparer.Ordinal);
        if (kqxs == "-1")
        {
            return sheets;
        }

        var mark = kqxs.IndexOf(';', StringComparison.Ordinal);
        var text = mark < 0 ? kqxs : kqxs[..mark];
        var dash = text.IndexOf('-', StringComparison.Ordinal);
        var special = dash > 0 ? text[(dash + 1)..] : "";
        var prizes = dash > 0 ? text[..dash] : text;
        var digits = prizes.Length > MostDigitsNorth ? prizes[..MostDigitsNorth] : prizes;
        var specialTier = SheetLayout.North.Tiers[0];
        if (!digits.All(char.IsAsciiDigit) || !special.All(char.IsAsciiDigit) || special.Length > specialTier.Digits || (dash > 0 && digits.Length != MostDigitsNorth))
        {
            throw new FormatException($"'{text}' is not the North's digits.");
        }

        var drawn = SheetLayout.North.Tiers.Where(tier => tier != specialTier).Append(specialTier);
        sheets[LiveStations.North] = SheetOf(SheetLayout.North, digits + special, drawn);
        return sheets;
    }

    private static string DigitsOf(string part)
    {
        var mark = part.IndexOf(';', StringComparison.Ordinal);
        var digits = mark < 0 ? part : part[..mark];
        return digits.All(char.IsAsciiDigit) ? digits : throw new FormatException($"'{digits}' is not a station's digits.");
    }

    /// <summary>The sheet of <paramref name="digits"/>, cut into numbers in the order <paramref name="drawn"/>.</summary>
    private static LiveSheet SheetOf(SheetLayout layout, string digits, IEnumerable<PrizeTier> drawn)
    {
        var cells = new Dictionary<(Prize Prize, int Index), string>();
        var at = 0;
        foreach (var tier in drawn)
        {
            for (var k = 0; k < tier.Count; k++, at += tier.Digits)
            {
                if (at + tier.Digits <= digits.Length)
                {
                    cells[(tier.Prize, k)] = digits.Substring(at, tier.Digits);
                }
            }
        }

        return LiveSheet.Of(layout, (tier, k) => cells.GetValueOrDefault((tier.Prize, k)));
    }
}

/// <summary>
/// Minh Ngọc's live feed (<c>/xstt/js_m1.js</c> South, <c>js_m3.js</c> Central, <c>js_m2.js</c> North: its pages' own, a script they
/// run every few seconds): <c>kqxs.mn={run:1,tinh:"1,19",ntime:…,delay:…,kq:{1:{lv:"10E7",8:"39",7:"725",6:["0079","1559","++++"],…,0:"******"},…}};</c>
/// — a station's number its key, a prize's its key (0 the special), "*" a digit not drawn, "+" one being drawn; <c>run:0</c> and no
/// <c>kq</c> while no draw is running. Throws on anything else: a feed that lost its shape gives nothing. Pure.
/// </summary>
internal static partial class MinhNgocLiveReader
{
    public static IReadOnlyDictionary<string, LiveSheet> Read(Region region, string script)
    {
        ArgumentNullException.ThrowIfNull(script);
        var variable = region switch
        {
            Region.North => "kqxs.mb=",
            Region.Central => "kqxs.mt=",
            Region.South => "kqxs.mn=",
            _ => throw new ArgumentOutOfRangeException(nameof(region), region, "Not a region of the lottery."),
        };
        var text = script.Trim();
        if (!text.StartsWith(variable, StringComparison.Ordinal) || !text.EndsWith(';'))
        {
            throw new FormatException("A Minh Ngọc script that is not its region's.");
        }

        JsonObject root;
        try
        {
            // A script's object: its keys bare. Anything that does not read once they are quoted is a script that lost its shape.
            root = JsonNode.Parse(BareKey().Replace(text[variable.Length..^1], "$1\"$2\":")) as JsonObject ?? throw new FormatException("A Minh Ngọc script without its object.");
        }
        catch (JsonException ex)
        {
            throw new FormatException("A Minh Ngọc script that does not read.", ex);
        }

        var sheets = new Dictionary<string, LiveSheet>(StringComparer.Ordinal);
        if (root["run"]?.GetValue<int>() != 1 || root["kq"] is not JsonObject stations)
        {
            return sheets;
        }

        foreach (var (key, value) in stations)
        {
            if (value is not JsonObject prizes || !int.TryParse(key, out var number))
            {
                throw new FormatException($"A Minh Ngọc station '{key}' that does not read.");
            }

            var station = region == Region.North ? LiveStations.North : LiveStations.MinhNgoc.GetValueOrDefault(number);
            if (station is not null)
            {
                sheets[station] = LiveSheet.Of(SheetLayout.Of(region), (tier, k) => CellOf(prizes, tier, k));
            }
        }

        return sheets;
    }

    private static string? CellOf(JsonObject prizes, PrizeTier tier, int index) =>
        prizes[((int)tier.Prize).ToString(System.Globalization.CultureInfo.InvariantCulture)] switch
        {
            JsonArray numbers when index < numbers.Count => numbers[index]?.GetValue<string>(),
            JsonValue number when index == 0 => number.GetValue<string>(),
            _ => null,
        };

    [GeneratedRegex(@"([{,])([A-Za-z0-9_]+):")]
    private static partial Regex BareKey();
}
