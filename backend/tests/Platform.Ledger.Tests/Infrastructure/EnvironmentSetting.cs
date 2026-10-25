using System.Globalization;

namespace Platform.Ledger.Tests.Infrastructure;

/// <summary>Integer knobs of the load tests, read from environment variables.</summary>
internal static class EnvironmentSetting
{
    public static int ReadInt(string name, int fallback, int minimum)
    {
        var text = Environment.GetEnvironmentVariable(name);
        if (string.IsNullOrWhiteSpace(text))
        {
            return fallback;
        }

        // A typo must not silently fall back to the default run.
        return int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var value) && value >= minimum
            ? value
            : throw new InvalidOperationException($"{name}='{text}' is not an integer >= {minimum}.");
    }
}
