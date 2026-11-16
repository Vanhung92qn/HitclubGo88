using Platform.GameHost.Games.Bots;
using Platform.Infrastructure.Games.Crowd;
using Platform.Infrastructure.Games.TaiXiu.Live;
using Platform.Core.Time;

namespace Platform.GameHost.Games.TaiXiu.Live;

/// <summary>
/// Tài Xỉu Live's virtual table, its chat and its virtual top, read once at startup (docs/THIET-KE-TAI-XIU-LIVE.md §12, §14, §15; the owner,
/// 2026-11-13: "dùng của riêng ta", the table's people and bets our own, with bots). Display-only: the guests (<see cref="Enabled"/>), their chat
/// (<see cref="ChatEnabled"/>, <see cref="ChatPerMinute"/>) and the racers of the day's winners board (<see cref="VirtualTopEnabled"/>), each OFF
/// unless set; chat and top only while the table is on. Which names sit or race is the bot layer's (CrowdNames over Crowd:Uses:305,
/// docs/THIET-KE-BOT-CHUNG.md §2.1).
/// </summary>
internal sealed class TaiXiuLiveBotOptions
{
    public const string Section = "TaiXiuLive:Bots";
    public const string EnabledKey = Section + ":Enabled";
    public const string ChatEnabledKey = Section + ":ChatEnabled";
    public const string ChatPerMinuteKey = Section + ":ChatPerMinute";
    public const string VirtualTopEnabledKey = Section + ":VirtualTopEnabled";
    public const string TipEverySecondsKey = Section + ":TipEverySeconds";

    /// <summary>Bot chat lines a minute at the table, every guest together: Sun Rồng's pace.</summary>
    public const int DefaultChatPerMinute = 20;

    /// <summary>About this long between two of the guests' tips (shown only; owner 2026-11-16: far more tips): half to one and a half times it.</summary>
    public static readonly TimeSpan DefaultTipEvery = TimeSpan.FromSeconds(30);

    public TaiXiuLiveBotOptions(bool enabled, bool chatEnabled, int chatPerMinute, bool virtualTopEnabled = false, TimeSpan? tipEvery = null)
    {
        Enabled = enabled;
        ChatEnabled = enabled && chatEnabled;
        ChatPerMinute = chatPerMinute;
        VirtualTopEnabled = enabled && virtualTopEnabled;
        TipEvery = tipEvery ?? DefaultTipEvery;
    }

    public bool Enabled { get; }

    public bool ChatEnabled { get; }

    public int ChatPerMinute { get; }

    /// <summary>Whether the racers of the day (crowd names, invented amounts) stand on the winners board (1960 "BET") beside the real winners.</summary>
    public bool VirtualTopEnabled { get; }

    /// <summary>About how long between two of the guests' tips or bursts (half to one and a half times it): the owner's knob, <see cref="TipEverySecondsKey"/>.</summary>
    public TimeSpan TipEvery { get; }

    public static TaiXiuLiveBotOptions FromConfiguration(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        var perMinute = configuration[ChatPerMinuteKey] is { } text
            ? int.TryParse(text, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var value) && value is >= 0 and <= 600
                ? value
                : throw new InvalidOperationException($"{ChatPerMinuteKey} must be 0 to 600; got '{text}'.")
            : DefaultChatPerMinute;
        var tipEvery = configuration[TipEverySecondsKey] is { } tipText
            ? int.TryParse(tipText, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var seconds) && seconds is >= 1 and <= 86_400
                ? TimeSpan.FromSeconds(seconds)
                : throw new InvalidOperationException($"{TipEverySecondsKey} must be 1 to 86400; got '{tipText}'.")
            : DefaultTipEvery;
        return new TaiXiuLiveBotOptions(Flag(configuration, EnabledKey), Flag(configuration, ChatEnabledKey), perMinute, Flag(configuration, VirtualTopEnabledKey), tipEvery);
    }

    private static bool Flag(IConfiguration configuration, string key)
    {
        var text = configuration[key];
        return !string.IsNullOrEmpty(text)
            && (bool.TryParse(text, out var value) ? value : throw new InvalidOperationException($"{key} must be true or false; got '{text}'."));
    }
}

/// <summary>A guest of the virtual table: a crowd name, no wallet.</summary>
internal readonly record struct TaiXiuLiveGuestName(long PlayerId, string DisplayName);

/// <summary>
/// Who Tài Xỉu Live's virtual table knows beyond this host's sockets, names and never money (docs/THIET-KE-BOT-CHUNG.md §2.1; Sun Rồng's crowd): the
/// crowd's names as last read, and which of them are at the table when a round opens. The table has no seats: <see cref="CrowdUseKind.Seats"/> gives
/// the regulars, as many at any hour, and <see cref="CrowdUseKind.Guests"/> as many more as the hour fills the room.
/// </summary>
internal sealed class TaiXiuLiveCrowd(TaiXiuLiveBotOptions bots, CrowdUses uses, BusinessCalendar calendar)
{
    /// <summary>How often the crowd's names are read again.</summary>
    public static readonly TimeSpan RosterEvery = TimeSpan.FromMinutes(5);

    private Known _known = Known.None;

    public bool Enabled => bots.Enabled;

    /// <summary>The table is on and the bot layer gives the game no name: it shows nobody, and the startup says so.</summary>
    public bool Nameless => Enabled && uses.Of(TaiXiuLiveNarrator.GameId) is null;

    /// <summary>Whether a name was ever known: until then every turn asks for them again.</summary>
    public bool KnowsAny => Volatile.Read(ref _known).Identities.Count > 0;

    /// <summary>The crowd's names as read now. Any thread.</summary>
    public void Know(IReadOnlyList<TaiXiuLiveCrowdName> names)
    {
        ArgumentNullException.ThrowIfNull(names);
        Volatile.Write(ref _known, new Known(
            [.. names.Select(name => new CrowdIdentity(name.PlayerId, name.CreatedAt))],
            names.ToDictionary(name => name.PlayerId, name => name.DisplayName)));
    }

    /// <summary>Who is at the table in a round that opens at <paramref name="opens"/>, each in one place at a time. None while off. Any thread.</summary>
    public IReadOnlyList<TaiXiuLiveGuestName> GuestsAt(DateTimeOffset opens)
    {
        if (!Enabled)
        {
            return [];
        }

        var known = Volatile.Read(ref _known);
        return
        [
            .. known.Named(CrowdNames.InUse(known.Identities, TaiXiuLiveNarrator.GameId, CrowdUseKind.Seats, opens, uses, calendar)),
            .. known.Named(CrowdNames.InUse(known.Identities, TaiXiuLiveNarrator.GameId, CrowdUseKind.Guests, opens, uses, calendar)),
        ];
    }

    private sealed record Known(IReadOnlyList<CrowdIdentity> Identities, IReadOnlyDictionary<long, string> Names)
    {
        public static Known None { get; } = new([], new Dictionary<long, string>());

        public IEnumerable<TaiXiuLiveGuestName> Named(IEnumerable<CrowdIdentity> identities) =>
            identities.Select(identity => new TaiXiuLiveGuestName(identity.Id, Names[identity.Id]));
    }
}
