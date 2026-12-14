using Platform.Infrastructure.Games.Crowd;

namespace Platform.GameHost.Games.Aviator.SunPhung;

/// <summary>
/// Aviator's virtual table and what goes with it, read once at startup (docs/THIET-KE-AVIATOR.md §14; the owner's Q5). Display-only: the table's guests
/// (<see cref="Enabled"/>), their chat (<see cref="ChatEnabled"/>, <see cref="ChatPerMinute"/>) and the virtual top (<see cref="VirtualTopEnabled"/>), each with a switch
/// of its own, every one OFF unless set; chat and top only ever while the table is on. Which names are at the table is the bot layer's (CrowdNames over
/// Crowd:Uses:506, docs/THIET-KE-BOT-CHUNG.md §2.1).
/// </summary>
internal sealed class AviatorSunPhungBotOptions
{
    public const string Section = "Aviator:Bots";
    public const string EnabledKey = Section + ":Enabled";
    public const string ChatEnabledKey = Section + ":ChatEnabled";
    public const string ChatPerMinuteKey = Section + ":ChatPerMinute";
    public const string VirtualTopEnabledKey = Section + ":VirtualTopEnabled";

    /// <summary>Bot chat lines a minute at the table, every guest together: Rồng Hổ's, the lively pace the owner asked for at a table of this size.</summary>
    public const int DefaultChatPerMinute = 20;

    public AviatorSunPhungBotOptions(bool enabled, bool chatEnabled, int chatPerMinute, bool virtualTopEnabled)
    {
        Enabled = enabled;
        ChatEnabled = enabled && chatEnabled;
        ChatPerMinute = chatPerMinute;
        VirtualTopEnabled = enabled && virtualTopEnabled;
    }

    /// <summary>Whether the virtual table is on: off unless set.</summary>
    public bool Enabled { get; }

    /// <summary>Whether the guests chat: off unless set, and only while <see cref="Enabled"/>.</summary>
    public bool ChatEnabled { get; }

    /// <summary>The ceiling on the guests' lines a minute, however many guests there are.</summary>
    public int ChatPerMinute { get; }

    /// <summary>Whether the day's top shows the racers beside the real winners: off unless set, and only while <see cref="Enabled"/>.</summary>
    public bool VirtualTopEnabled { get; }

    public static AviatorSunPhungBotOptions FromConfiguration(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        return new AviatorSunPhungBotOptions(
            Flag(configuration, EnabledKey),
            Flag(configuration, ChatEnabledKey),
            PerMinute(configuration),
            Flag(configuration, VirtualTopEnabledKey));
    }

    private static bool Flag(IConfiguration configuration, string key)
    {
        var text = configuration[key];
        return !string.IsNullOrEmpty(text)
            && (bool.TryParse(text, out var value) ? value : throw new InvalidOperationException($"{key} must be true or false; got '{text}'."));
    }

    private static int PerMinute(IConfiguration configuration)
    {
        var text = configuration[ChatPerMinuteKey];
        if (text is null)
        {
            return DefaultChatPerMinute;
        }

        return int.TryParse(text, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var value) && value <= 600
            ? value
            : throw new InvalidOperationException($"{ChatPerMinuteKey} must be a whole number between 0 and 600; got '{text}'.");
    }
}
