using Platform.Infrastructure.Bots;

namespace Platform.GameHost.Games.Live;

/// <summary>
/// How the live and C5 pages' bots read their knobs in the bot settings (docs/THIET-KE-QUAN-LY-BOT.md §3.3, §5): each where it is used,
/// never kept from a construction, so a saved version applies at its moment on every host. A knob is the settings' value when the host
/// has them (<see cref="Bots.IBotKnobs.Now"/>), else the game's own option or constant — a host on its configuration (every test) behaves
/// as before, to the byte. The compose switch <c>&lt;Game&gt;:Bots:Enabled</c> stays the master: it mounts the virtual table on the host,
/// and nothing here turns on what it keeps off.
/// </summary>
internal static class LiveBotKnobs
{
    /// <summary>Whether the game shows its bots now: hidden, no chat line, no virtual tip, no audience, no top row and no chip.</summary>
    public static bool Shown(BotGameSettings? knobs) => knobs?.Visible ?? true;

    /// <summary>
    /// Whether the guests chat now: the master switch AND the settings' chat while the game shows its bots; without settings, the
    /// game's own chat switch (<paramref name="chatOption"/>, already under the master).
    /// </summary>
    public static bool Chats(BotGameSettings? knobs, bool master, bool chatOption) =>
        knobs is null ? chatOption : master && knobs.Visible && (knobs.ChatOn ?? chatOption);

    /// <summary>
    /// Whether the guests talk now: always, unless the settings say not to talk to nobody (<c>talk_unwatched</c> false; the owner's seed:
    /// true — the room's history is what a page that comes is told) and <paramref name="watched"/> says no page hears them here.
    /// </summary>
    public static bool Talks(BotGameSettings? knobs, Func<bool> watched)
    {
        ArgumentNullException.ThrowIfNull(watched);
        return knobs?.TalkUnwatched is not false || watched();
    }

    /// <summary>The lines a minute: the settings' lines an hour ÷ 60, else the option's; within 1 to 60 either way.</summary>
    public static double LinesPerMinute(BotGameSettings? knobs, int option) =>
        knobs?.ChatPerHour is { } hour ? Math.Clamp(hour / 60.0, 1, 60) : Math.Clamp(option, 1, 60);

    /// <summary>Between two tip turns (at least): the settings' seconds, else the option's; within 1 s to an hour.</summary>
    public static TimeSpan TipEvery(BotGameSettings? knobs, int optionSeconds) =>
        TimeSpan.FromSeconds(Math.Clamp(knobs?.TipEverySeconds ?? optionSeconds, 1, 3600));

    /// <summary>The tips' own ceiling a minute: the settings', else the option's; within 1 to 120.</summary>
    public static int TipsPerMinute(BotGameSettings? knobs, int option) => Math.Clamp(knobs?.TipsPerMinute ?? option, 1, 120);

    /// <summary>
    /// Whether a line is an emotion rather than words: with the settings, <c>icon_permille</c> in 1000 — <paramref name="times"/> that
    /// for a reaction (2) — else the game's own <paramref name="percent"/> in 100, drawn as it always was.
    /// </summary>
    public static bool Emotes(Random random, BotGameSettings? knobs, int percent, int times = 1)
    {
        ArgumentNullException.ThrowIfNull(random);
        return knobs?.IconPermille is { } permille ? random.Next(1000) < permille * times : random.Next(100) < percent;
    }

    /// <summary>How often a guest bets a round, 0 to 1: the settings' share, else <paramref name="chance"/>.</summary>
    public static double BetChance(BotGameSettings? knobs, double chance) => knobs?.BetPercent is { } percent ? percent / 100.0 : chance;

    /// <summary>How often a guest bets a round, in per cent (a plan that draws <c>Next(100)</c>): the settings', else <paramref name="percent"/>.</summary>
    public static int BetPercent(BotGameSettings? knobs, int percent) => knobs?.BetPercent ?? percent;

    /// <summary>
    /// Whether a virtual top shows its racers: the master switch AND the settings' top switch in force <paramref name="now"/> while the game
    /// shows its bots — a behaviour knob, applied at once as every game's (docs/THIET-KE-QUAN-LY-BOT.md §3.3); the leader's range and the
    /// day's weighting go by the business day's settings (<see cref="Leader"/>), so the amounts never jump. Without settings, the game's own
    /// top switch.
    /// </summary>
    public static bool TopOn(BotGameSettings? now, bool master, bool topOption) =>
        (now is null ? topOption : master && (now.TopOn ?? topOption)) && Shown(now);

    /// <summary>
    /// The day a top weighs its business day by: the shape the settings gave the game as the day began, taken as shown — whether the bots
    /// show goes by now (<see cref="TopOn"/>); a game hidden at the day's start and shown again later would otherwise weigh a day of zeros.
    /// </summary>
    public static BotGameSettings? DayShape(BotGameSettings? onDay) => onDay is null ? null : onDay with { Visible = true };

    /// <summary>The range the day's leader ends it in: the business day's settings', else the game's own.</summary>
    public static (long Least, long Most) Leader(BotGameSettings? onDay, long least, long most) =>
        (onDay?.LeaderLeast ?? least, onDay?.LeaderMost ?? most);
}
