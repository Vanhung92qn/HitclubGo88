using System.Globalization;

namespace Platform.GameHost.Games.TaiXiu;

/// <summary>
/// The Tài Xỉu bots' host settings (P7a), read once at startup: whether this host runs them at all, their wallets' top-up and
/// their chat. How many bet and how much is the room's — game.crowd_settings, read every round, one set of knobs for every
/// bot of the game (P7c, owner 2026-10-13; TaiXiuClassicBotPlan).
/// </summary>
internal sealed class TaiXiuBotOptions
{
    public const string EnabledKey = "TaiXiu:Bots:Enabled";
    public const string RefillFloorKey = "TaiXiu:Bots:RefillFloor";
    public const string RefillToKey = "TaiXiu:Bots:RefillTo";
    public const string ChatEnabledKey = "TaiXiu:Bots:ChatEnabled";
    public const string ChatPerMinuteKey = "TaiXiu:Bots:ChatPerMinute";

    /// <summary>Room-wide bot chat lines a minute (a budget independent of bot count, so 200 or 800 bots chat the same).</summary>
    public const int DefaultChatPerMinute = 20;

    /// <summary>A bot under this balance is topped up to <see cref="DefaultRefillTo"/> (owner's decision B: no loss cap).</summary>
    public const long DefaultRefillFloor = 10_000_000;

    public const long DefaultRefillTo = 100_000_000;

    private const long RefillMax = 1_000_000_000;

    private TaiXiuBotOptions(bool enabled, long refillFloor, long refillTo, bool chatEnabled, int chatPerMinute)
    {
        Enabled = enabled;
        RefillFloor = refillFloor;
        RefillTo = refillTo;
        ChatEnabled = chatEnabled;
        ChatPerMinute = chatPerMinute;
    }

    public bool Enabled { get; }

    /// <summary>Whether the bots chat (independent of <see cref="Enabled"/>, but a silent host runs no bots at all).</summary>
    public bool ChatEnabled { get; }

    /// <summary>Room-wide ceiling on bot chat lines a minute (<see cref="DefaultChatPerMinute"/>).</summary>
    public int ChatPerMinute { get; }

    /// <summary>A bot whose main balance drops below this is topped up (from coin_issuance) to <see cref="RefillTo"/>.</summary>
    public long RefillFloor { get; }

    public long RefillTo { get; }

    public static TaiXiuBotOptions FromConfiguration(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        var enabled = Flag(configuration, EnabledKey);
        var floor = WholeNumber(configuration, RefillFloorKey, DefaultRefillFloor, 0, RefillMax);
        var to = WholeNumber(configuration, RefillToKey, DefaultRefillTo, 1, RefillMax);
        if (to <= floor)
        {
            throw new InvalidOperationException($"{RefillToKey} ({to}) must be greater than {RefillFloorKey} ({floor}).");
        }

        var chatEnabled = Flag(configuration, ChatEnabledKey);
        var chatPerMinute = WholeNumber(configuration, ChatPerMinuteKey, DefaultChatPerMinute, 0, 600);

        return new TaiXiuBotOptions(enabled, floor, to, chatEnabled, (int)chatPerMinute);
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
