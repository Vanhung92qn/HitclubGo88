using System.Globalization;
using Platform.GameHost.Games.TaiXiu;

namespace Platform.GameHost.Games.XiDach;

/// <summary>
/// Xì Hoàng Gia's guests, read once at startup (docs/THIET-KE-XI-HOANG-GIA.md §19, the owner's Q23–Q29): <see cref="Enabled"/> seats the crowd's
/// names at the public tables while a player sits — betting for show, holding real cards, never a coin of their own (<see cref="XiDachGuests"/>)
/// —; their chat and the virtual top winners are on only with it, each with a switch of its own. Off by default: the tables are their players
/// alone.
/// </summary>
internal sealed class XiDachBotOptions
{
    /// <summary>Xì Hoàng Gia's section (deploy/compose.yml's <c>XiDach__Bots__*</c>); another version reads its own.</summary>
    public const string Section = "XiDach:Bots";

    public const string EnabledKey = Section + ":Enabled";
    public const string ChatEnabledKey = Section + ":ChatEnabled";
    public const string ChatPerMinuteKey = Section + ":ChatPerMinute";
    public const string VirtualTopEnabledKey = Section + ":VirtualTopEnabled";

    /// <summary>Guest chat lines a minute on one host, every table together: Tài Xỉu's tuned number, as Baccarat's (Q29).</summary>
    public const int DefaultChatPerMinute = TaiXiuBotOptions.DefaultChatPerMinute;

    private XiDachBotOptions(bool enabled, bool chatEnabled, int chatPerMinute, bool virtualTopEnabled)
    {
        Enabled = enabled;
        ChatEnabled = chatEnabled;
        ChatPerMinute = chatPerMinute;
        VirtualTopEnabled = virtualTopEnabled;
    }

    /// <summary>Off: the guests' options, as when nothing is configured.</summary>
    public static XiDachBotOptions Off { get; } = new(false, false, DefaultChatPerMinute, false);

    /// <summary>Whether guests sit at the public tables: off by default.</summary>
    public bool Enabled { get; }

    /// <summary>Whether the guests chat at their tables: off by default, and only ever while <see cref="Enabled"/> is on.</summary>
    public bool ChatEnabled { get; }

    /// <summary>The ceiling on guest chat lines a minute on a host, however many guests there are (<see cref="DefaultChatPerMinute"/>).</summary>
    public int ChatPerMinute { get; }

    /// <summary>
    /// Whether the day's top winners show the virtual top's crowd names beside the real winners: off by default, and only ever while
    /// <see cref="Enabled"/> is on — a switch of its own, so the invented amounts can come off the board alone.
    /// </summary>
    public bool VirtualTopEnabled { get; }

    /// <summary>Xì Hoàng Gia's switches, under <see cref="Section"/>.</summary>
    public static XiDachBotOptions FromConfiguration(IConfiguration configuration) => FromConfiguration(configuration, Section);

    /// <summary>A version's switches, under <paramref name="section"/>.</summary>
    public static XiDachBotOptions FromConfiguration(IConfiguration configuration, string section)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentException.ThrowIfNullOrEmpty(section);

        var enabled = Flag(configuration, section + ":Enabled");
        var chatEnabled = Flag(configuration, section + ":ChatEnabled");
        var chatPerMinute = WholeNumber(configuration, section + ":ChatPerMinute", DefaultChatPerMinute, 0, 600);
        var virtualTopEnabled = Flag(configuration, section + ":VirtualTopEnabled");
        return new XiDachBotOptions(enabled, chatEnabled, (int)chatPerMinute, virtualTopEnabled);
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
