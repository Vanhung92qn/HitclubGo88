using System.Globalization;
using Platform.GameHost.Games.TaiXiu;

namespace Platform.GameHost.Games.Sicbo;

/// <summary>
/// Sicbo's bots, read once at startup. Display-only since 2026-10-13 (owner, "Ảo toàn bộ"): <see cref="Enabled"/> turns the
/// virtual table on — its guests in the seats, its crowd's chips, the audience in the count (<see cref="SicboVirtualTable"/>,
/// <see cref="SicboCrowd"/>) — and their chat (<see cref="SicboBotChatter"/>) and the virtual top winners
/// (<see cref="SicboVirtualTop"/>) are on only with it, each with a switch of its own. No Sicbo bot bets, on or off;
/// house_capital's top-up runs either way (<see cref="SicboBotDirector"/>).
/// </summary>
internal sealed class SicboBotOptions
{
    public const string EnabledKey = "Sicbo:Bots:Enabled";
    public const string ChatEnabledKey = "Sicbo:Bots:ChatEnabled";
    public const string ChatPerMinuteKey = "Sicbo:Bots:ChatPerMinute";
    public const string VirtualTopEnabledKey = "Sicbo:Bots:VirtualTopEnabled";

    /// <summary>Bot chat lines a minute at the table, every bot together: Tài Xỉu's tuned number.</summary>
    public const int DefaultChatPerMinute = TaiXiuBotOptions.DefaultChatPerMinute;

    private SicboBotOptions(bool enabled, bool chatEnabled, int chatPerMinute, bool virtualTopEnabled)
    {
        Enabled = enabled;
        ChatEnabled = chatEnabled;
        ChatPerMinute = chatPerMinute;
        VirtualTopEnabled = virtualTopEnabled;
    }

    /// <summary>Whether the virtual table is on: off by default.</summary>
    public bool Enabled { get; }

    /// <summary>Whether the bots chat at the table: off by default, and only ever while <see cref="Enabled"/> is on.</summary>
    public bool ChatEnabled { get; }

    /// <summary>The ceiling on bot chat lines a minute at the table, however many bots there are (<see cref="DefaultChatPerMinute"/>).</summary>
    public int ChatPerMinute { get; }

    /// <summary>
    /// Whether the day's top winners show the virtual top's crowd bots beside the real winners (<see cref="SicboVirtualTop"/>;
    /// owner, 2026-10-14): off by default, and only ever while <see cref="Enabled"/> is on. A switch of its own (server-b6), so
    /// that the invented amounts can be taken off the board alone — before real money, at a grand opening — the virtual table
    /// left on.
    /// </summary>
    public bool VirtualTopEnabled { get; }

    public static SicboBotOptions FromConfiguration(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        var enabled = Flag(configuration, EnabledKey);
        var chatEnabled = Flag(configuration, ChatEnabledKey);
        var chatPerMinute = WholeNumber(configuration, ChatPerMinuteKey, DefaultChatPerMinute, 0, 600);
        var virtualTopEnabled = Flag(configuration, VirtualTopEnabledKey);
        return new SicboBotOptions(enabled, chatEnabled, (int)chatPerMinute, virtualTopEnabled);
    }

    private static bool Flag(IConfiguration configuration, string key)
    {
        var text = configuration[key];
        return !string.IsNullOrEmpty(text)
            && (bool.TryParse(text, out var value)
                ? value
                : throw new InvalidOperationException($"{key} must be true or false; got '{text}'."));
    }

    private static long WholeNumber(IConfiguration configuration, string key, long fallback, long min, long max)
    {
        var text = configuration[key];
        if (text is null)
        {
            return fallback;
        }

        return long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var value) && value >= min && value <= max
            ? value
            : throw new InvalidOperationException($"{key} must be a whole number between {min} and {max}; got '{text}'.");
    }
}
