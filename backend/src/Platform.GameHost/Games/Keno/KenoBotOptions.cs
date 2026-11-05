using System.Globalization;
using Platform.GameHost.Games.TaiXiu;

namespace Platform.GameHost.Games.Keno;

/// <summary>
/// Keno's bots, read once at startup — display-only, as Roulette's (docs/THIET-KE-KENO.md §4.14; owner, 2026-11-05: "duyệt theo đề xuất"):
/// <see cref="Enabled"/> turns the virtual table on — its guests in the seats, its crowd's chips and tickets, the audience in the count
/// (<see cref="KenoVirtualTable"/>, <see cref="KenoCrowd"/>) — and their chat (<see cref="KenoBotChatter"/>) and the virtual top winners
/// (<see cref="KenoVirtualTop"/>) are on only with it, each with a switch of its own. No Keno bot bets or buys, on or off.
/// </summary>
internal sealed class KenoBotOptions
{
    public const string EnabledKey = "Keno:Bots:Enabled";
    public const string ChatEnabledKey = "Keno:Bots:ChatEnabled";
    public const string ChatPerMinuteKey = "Keno:Bots:ChatPerMinute";
    public const string VirtualTopEnabledKey = "Keno:Bots:VirtualTopEnabled";

    /// <summary>Bot chat lines a minute at the table, every bot together: Tài Xỉu's tuned number, as Roulette's.</summary>
    public const int DefaultChatPerMinute = TaiXiuBotOptions.DefaultChatPerMinute;

    private KenoBotOptions(bool enabled, bool chatEnabled, int chatPerMinute, bool virtualTopEnabled)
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
    /// Whether the day's top winners show the virtual top's crowd names beside the real winners (<see cref="KenoVirtualTop"/>): off by default,
    /// and only ever while <see cref="Enabled"/> is on — a switch of its own, as Roulette's, so that the invented amounts can be taken off the board
    /// alone, the virtual table left on.
    /// </summary>
    public bool VirtualTopEnabled { get; }

    public static KenoBotOptions FromConfiguration(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        var enabled = Flag(configuration, EnabledKey);
        var chatEnabled = Flag(configuration, ChatEnabledKey);
        var chatPerMinute = WholeNumber(configuration, ChatPerMinuteKey, DefaultChatPerMinute, 0, 600);
        var virtualTopEnabled = Flag(configuration, VirtualTopEnabledKey);
        return new KenoBotOptions(enabled, chatEnabled, (int)chatPerMinute, virtualTopEnabled);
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
