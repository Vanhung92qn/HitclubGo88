using System.Globalization;

namespace Platform.LoadGen;

/// <summary><c>--name value</c> pairs; every mistake is an <see cref="ArgumentException"/> naming the argument.</summary>
internal sealed class Arguments
{
    private readonly Dictionary<string, string> _values = new(StringComparer.Ordinal);

    private Arguments()
    {
    }

    public static Arguments Parse(IReadOnlyList<string> args)
    {
        ArgumentNullException.ThrowIfNull(args);

        var parsed = new Arguments();
        for (var i = 0; i < args.Count; i += 2)
        {
            if (!args[i].StartsWith("--", StringComparison.Ordinal) || i + 1 >= args.Count)
            {
                throw new ArgumentException($"Expected --name value pairs, got '{args[i]}'.");
            }

            if (!parsed._values.TryAdd(args[i][2..], args[i + 1]))
            {
                throw new ArgumentException($"{args[i]} is given twice.");
            }
        }

        return parsed;
    }

    public bool Has(string name) => _values.ContainsKey(name);

    public string Text(string name, string? fallback = null) =>
        _values.TryGetValue(name, out var value) ? value : fallback ?? throw new ArgumentException($"--{name} is required.");

    public int Int(string name, int? fallback = null) =>
        _values.TryGetValue(name, out var value)
            ? int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var number) ? number : throw Invalid(name, value)
            : fallback ?? throw new ArgumentException($"--{name} is required.");

    public double Double(string name) =>
        double.TryParse(Text(name), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var number)
            ? number
            : throw Invalid(name, Text(name));

    public bool Bool(string name, bool fallback) =>
        !_values.TryGetValue(name, out var value) ? fallback
        : value == "true" ? true
        : value == "false" ? false
        : throw Invalid(name, value);

    public IReadOnlyList<int> IntList(string name) =>
        [.. Text(name).Split(',').Select(item =>
            int.TryParse(item, NumberStyles.None, CultureInfo.InvariantCulture, out var number) ? number : throw Invalid(name, item))];

    /// <summary>A whole number with a unit: <c>250ms</c>, <c>5s</c>, <c>2m</c>, <c>1h</c>.</summary>
    public TimeSpan Duration(string name, TimeSpan? fallback = null)
    {
        if (!_values.TryGetValue(name, out var value))
        {
            return fallback ?? throw new ArgumentException($"--{name} is required.");
        }

        var unit = value.EndsWith("ms", StringComparison.Ordinal) ? "ms" : value.Length > 0 ? value[^1..] : "";
        var digits = value[..^unit.Length];
        if (!long.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out var amount))
        {
            throw Invalid(name, value);
        }

        return unit switch
        {
            "ms" => TimeSpan.FromMilliseconds(amount),
            "s" => TimeSpan.FromSeconds(amount),
            "m" => TimeSpan.FromMinutes(amount),
            "h" => TimeSpan.FromHours(amount),
            _ => throw Invalid(name, value),
        };
    }

    private static ArgumentException Invalid(string name, string value) => new($"--{name}: '{value}' is not valid.");
}
