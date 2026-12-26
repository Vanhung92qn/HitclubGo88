using Platform.Core.Time;
using Platform.GameHost.Games.Bots;
using Platform.GameHost.Games.Live;
using Platform.Infrastructure.Bots;
using Platform.Infrastructure.Games.Crowd;
using Platform.Infrastructure.Games.LoDe;

namespace Platform.GameHost.Games.LoDe.Md5;

/// <summary>
/// Siêu Tốc MD5's virtual table switch (<c>LoDe:Md5:Bots:Enabled</c>, the compose master of docs/THIET-KE-QUAN-LY-BOT.md §16.2): its guests
/// talking in the chat — words only, never a ticket, a row or a ledger entry (docs/cong/go88/HOP-DONG-LO-DE.md §9). Off unless set. How many
/// guests and how much they say is the game's row of the bot settings (2303, V845), read where it is used.
/// </summary>
internal sealed class LoDeMd5BotOptions
{
    public const string EnabledKey = "LoDe:Md5:Bots:Enabled";

    /// <summary>Whether the guests talk.</summary>
    public bool Enabled { get; init; }

    public static LoDeMd5BotOptions From(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        return new LoDeMd5BotOptions { Enabled = configuration.GetValue<bool>(EnabledKey) };
    }
}

/// <summary>
/// The crowd's names in Siêu Tốc MD5's chat, each in one place at a time (CrowdNames over the bot settings' uses): game 2303's guests, as many
/// as the hour fills it. Names only: no money, no row. The chatter's loop alone.
/// </summary>
internal sealed class LoDeMd5Crowd(LoDeMd5BotOptions options, CrowdTimeline uses, BusinessCalendar calendar, IBotKnobs knobs)
{
    /// <summary>The guests are worked out again this often: one stays ten minutes, and the page shows no list of them.</summary>
    public static readonly TimeSpan PresentEvery = TimeSpan.FromSeconds(5);

    private IReadOnlyList<CrowdIdentity> _identities = [];
    private Dictionary<long, LoDeCrowdName> _names = [];
    private (DateTimeOffset At, IReadOnlyList<LoDeCrowdName> Names)? _present;

    public bool Enabled => options.Enabled;

    /// <summary>The game's bot settings now; null without them (a test's configuration).</summary>
    public BotGameSettings? Knobs => knobs.Now(LoDeMd5Options.GameId);

    /// <summary>The crowd's names as read now (<see cref="LoDeHistoryStore.ReadCrowdNamesAsync"/>).</summary>
    public void Know(IReadOnlyList<LoDeCrowdName> names)
    {
        ArgumentNullException.ThrowIfNull(names);
        _identities = [.. names.Select(name => new CrowdIdentity(name.PlayerId, name.CreatedAt))];
        _names = names.ToDictionary(name => name.PlayerId);
        _present = null;
    }

    /// <summary>Who is in the room at <paramref name="at"/>: nobody while off, or while the game's bot settings hide its bots.</summary>
    public IReadOnlyList<LoDeCrowdName> GuestsAt(DateTimeOffset at)
    {
        if (!Enabled || !LiveBotKnobs.Shown(Knobs))
        {
            return [];
        }

        if (_present is not { } present || at - present.At >= PresentEvery || at < present.At)
        {
            present = (at, [.. CrowdNames.InUse(_identities, LoDeMd5Options.GameId, CrowdUseKind.Guests, at, uses, calendar).Select(identity => _names[identity.Id])]);
            _present = present;
        }

        return present.Names;
    }
}
