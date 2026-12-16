using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using Games.LoDe;

namespace Platform.GameHost.Games.LoDe;

/// <summary>
/// Writes a rate kept in ten-thousandths as the decimal number it is — 980000 is 98, 29000 is 2.9 — computed in whole numbers,
/// never through a double (CLAUDE.md rule 8: rates are whole ten-thousandths; the client prints "1 ăn " + rate, LDSTModePicker.ts:124).
/// </summary>
internal sealed class LoDeRateConverter : JsonConverter<long>
{
    public override long Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        throw new NotSupportedException("A rate is only ever written.");

    public override void Write(Utf8JsonWriter writer, long value, JsonSerializerOptions options)
    {
        ArgumentNullException.ThrowIfNull(writer);
        writer.WriteRawValue(TextOf(value), skipInputValidation: true);
    }

    internal static string TextOf(long rateBp)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(rateBp);
        var whole = (rateBp / Price.RateScale).ToString(CultureInfo.InvariantCulture);
        var part = rateBp % Price.RateScale;
        return part == 0 ? whole : whole + "." + part.ToString("D4", CultureInfo.InvariantCulture).TrimEnd('0');
    }
}
