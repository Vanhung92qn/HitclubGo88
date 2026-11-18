using System.Globalization;
using Platform.Infrastructure.Games.Crowd;

namespace Platform.GameHost.Games.RongHo;

/// <summary>
/// Rồng Hổ's virtual table and what goes with it, read once at startup (docs/THIET-KE-RONG-HO.md §7; owner Q3, 2026-10-28).
/// Display-only, as Sicbo's: the table's guests (<see cref="Enabled"/>) — the crowd's names (kind 3) at the table with money
/// of the table's own, never a bet, a row or a ledger entry —, their chat (<see cref="ChatEnabled"/>,
/// <see cref="ChatPerMinute"/>) and the virtual top (<see cref="VirtualTopEnabled"/>), each with a switch of its own and every
/// one OFF unless set; chat and top only ever while the table is on. Which names are at the table is the bot layer's
/// (CrowdNames over Crowd:Uses:&lt;gid&gt;, docs/THIET-KE-BOT-CHUNG.md §2.1; owner, 2026-10-16: no wallet bot at a seated table).
/// The game reads <see cref="Section"/>.
/// </summary>
internal sealed class RongHoBotOptions
{
    /// <summary>Rong Ho's section.</summary>
    public const string Section = "RongHo:Bots";

    public const string EnabledKey = Section + ":Enabled";
    public const string ChatEnabledKey = Section + ":ChatEnabled";
    public const string ChatPerMinuteKey = Section + ":ChatPerMinute";
    public const string VirtualTopEnabledKey = Section + ":VirtualTopEnabled";

    /// <summary>
    /// Bot chat lines a minute at the table, every bot together: lively, as Xóc Đĩa's and Sicbo's (Tài Xỉu's bucket; the owner,
    /// 2026-10-29: "sôi như Xóc Đĩa/Baccarat" — the sparse 15 an hour of 2026-10-28 left the table silent).
    /// </summary>
    public const int DefaultChatPerMinute = 20;

    private RongHoBotOptions(bool enabled, bool chatEnabled, int chatPerMinute, bool virtualTopEnabled)
    {
        Enabled = enabled;
        ChatEnabled = Enabled && chatEnabled;
        ChatPerMinute = chatPerMinute;
        VirtualTopEnabled = Enabled && virtualTopEnabled;
    }

    /// <summary>Whether the virtual table is on: off unless set.</summary>
    public bool Enabled { get; }

    /// <summary>Whether the guests chat at the table: off unless set, and only while <see cref="Enabled"/>.</summary>
    public bool ChatEnabled { get; }

    /// <summary>The ceiling on the guests' chat lines a minute, however many guests there are (<see cref="DefaultChatPerMinute"/>).</summary>
    public int ChatPerMinute { get; }

    /// <summary>
    /// Whether the day's top winners show the virtual top's racers beside the real winners: off unless set, and only while
    /// <see cref="Enabled"/>. Its own switch, so that the invented amounts can be taken off the board alone (as Sicbo's).
    /// </summary>
    public bool VirtualTopEnabled { get; }

    /// <summary>Rong Ho's switches (<see cref="Section"/>).</summary>
    public static RongHoBotOptions FromConfiguration(IConfiguration configuration) => FromConfiguration(configuration, Section);

    /// <summary>A version's switches, under <paramref name="section"/>.</summary>
    public static RongHoBotOptions FromConfiguration(IConfiguration configuration, string section)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentException.ThrowIfNullOrEmpty(section);
        return new RongHoBotOptions(
            Flag(configuration, section + ":Enabled"),
            Flag(configuration, section + ":ChatEnabled"),
            (int)WholeNumber(configuration, section + ":ChatPerMinute", DefaultChatPerMinute, 0, 600),
            Flag(configuration, section + ":VirtualTopEnabled"));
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
