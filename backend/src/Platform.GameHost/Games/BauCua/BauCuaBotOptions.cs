using System.Globalization;
using Platform.Infrastructure.Games.Crowd;

namespace Platform.GameHost.Games.BauCua;

/// <summary>
/// Bầu Cua's virtual table and what goes with it, read once at startup (docs/THIET-KE-BAU-CUA.md §4.11; owner, 2026-10-15).
/// Display-only, as Sicbo's: the table's guests (<see cref="Enabled"/>) — the crowd's names (kind 3) at the table with money
/// of the table's own, never a bet, a row or a ledger entry —, their chat (<see cref="ChatEnabled"/>,
/// <see cref="ChatPerHour"/>) and the virtual top (<see cref="VirtualTopEnabled"/>), each with a switch of its own and every
/// one OFF unless set; chat and top only ever while the table is on. Which names are at the table is the bot layer's
/// (CrowdNames over Crowd:Uses:&lt;gid&gt;, docs/THIET-KE-BOT-CHUNG.md §2.1; owner, 2026-10-16: no wallet bot at a seated table).
/// Each version reads its own section: Loc Thu's is <see cref="Section"/>, as it was before Bau Cua had a second version (the
/// compose lines that turn its table on are literal and stay as they are); Classic's is "BauCua:Classic:Bots".
/// </summary>
internal sealed class BauCuaBotOptions
{
    /// <summary>Loc Thu's section.</summary>
    public const string Section = "BauCua:Bots";

    public const string EnabledKey = Section + ":Enabled";
    public const string ChatEnabledKey = Section + ":ChatEnabled";
    public const string ChatPerHourKey = Section + ":ChatPerHour";
    public const string VirtualTopEnabledKey = Section + ":VirtualTopEnabled";

    /// <summary>
    /// Bot chat lines an hour at the table, every bot together: sparse (owner, 2026-10-15) — about one every four minutes,
    /// where the live table had one every eight (docs/THIET-KE-BAU-CUA.md §11).
    /// </summary>
    public const int DefaultChatPerHour = 15;

    private BauCuaBotOptions(bool enabled, bool chatEnabled, int chatPerHour, bool virtualTopEnabled)
    {
        Enabled = enabled;
        ChatEnabled = Enabled && chatEnabled;
        ChatPerHour = chatPerHour;
        VirtualTopEnabled = Enabled && virtualTopEnabled;
    }

    /// <summary>Whether the virtual table is on: off unless set.</summary>
    public bool Enabled { get; }

    /// <summary>Whether the guests chat at the table: off unless set, and only while <see cref="Enabled"/>.</summary>
    public bool ChatEnabled { get; }

    /// <summary>The ceiling on the guests' chat lines an hour, however many guests there are (<see cref="DefaultChatPerHour"/>).</summary>
    public int ChatPerHour { get; }

    /// <summary>
    /// Whether the day's top winners show the virtual top's racers beside the real winners: off unless set, and only while
    /// <see cref="Enabled"/>. Its own switch, so that the invented amounts can be taken off the board alone (as Sicbo's).
    /// </summary>
    public bool VirtualTopEnabled { get; }

    /// <summary>Loc Thu's switches (<see cref="Section"/>).</summary>
    public static BauCuaBotOptions FromConfiguration(IConfiguration configuration) => FromConfiguration(configuration, Section);

    /// <summary>A version's switches, under <paramref name="section"/>.</summary>
    public static BauCuaBotOptions FromConfiguration(IConfiguration configuration, string section)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentException.ThrowIfNullOrEmpty(section);
        return new BauCuaBotOptions(
            Flag(configuration, section + ":Enabled"),
            Flag(configuration, section + ":ChatEnabled"),
            (int)WholeNumber(configuration, section + ":ChatPerHour", DefaultChatPerHour, 0, 3_600),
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
