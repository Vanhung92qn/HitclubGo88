using System.Globalization;

namespace Platform.GameHost.Games.LoDe.Classic;

/// <summary>
/// Lô Đề's bots (gid 302), read once at startup — display-only (docs/THIET-KE-LO-DE.md §19; owner 2026-10-29: "Chưa có bảng
/// xếp hạng ảo, chưa có chat ảo"): the crowd's names talk in its chat room (<see cref="LoDeClassicBotChatter"/>). No bot buys
/// a ticket, on or off.
/// </summary>
internal sealed class LoDeClassicBotOptions
{
    public const string ChatEnabledKey = "LoDe:Classic:Bots:ChatEnabled";
    public const string ChatPerMinuteKey = "LoDe:Classic:Bots:ChatPerMinute";

    /// <summary>Bot chat lines a minute in the room, every name together: ~10 (owner, 2026-10-29).</summary>
    public const int DefaultChatPerMinute = 10;

    private LoDeClassicBotOptions(bool chatEnabled, int chatPerMinute)
    {
        ChatEnabled = chatEnabled;
        ChatPerMinute = chatPerMinute;
    }

    /// <summary>Off: no name talks.</summary>
    public static LoDeClassicBotOptions Off { get; } = new(false, DefaultChatPerMinute);

    /// <summary>Whether the crowd's names talk in the chat room: off by default.</summary>
    public bool ChatEnabled { get; }

    /// <summary>The ceiling on bot chat lines a minute in the room, however many names are in it (<see cref="DefaultChatPerMinute"/>).</summary>
    public int ChatPerMinute { get; }

    public static LoDeClassicBotOptions FromConfiguration(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        return new LoDeClassicBotOptions(
            Flag(configuration, ChatEnabledKey),
            (int)WholeNumber(configuration, ChatPerMinuteKey, DefaultChatPerMinute, 0, 600));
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
