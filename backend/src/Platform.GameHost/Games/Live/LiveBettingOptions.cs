using System.Globalization;
using Platform.Infrastructure.Games.Live.Money;

namespace Platform.GameHost.Games.Live;

/// <summary>
/// Configuration section <c>Live:Betting</c> (docs/THIET-KE-LIVE.md §5.3, the owner's Q2: configuration, never written in): how a live
/// game's rounds of ours are laid — the margin before the Dealer's close, the least window a round is opened with, the void-after —,
/// each overridable for one game under <c>Live:Betting:Games:&lt;gid&gt;</c> (env <c>Live__Betting__Games__321__CloseMargin</c>).
/// Changed by the VPS .env and a recreated container, no deploy; every round copies its close when it opens, so two hosts that read
/// it differently for a moment never disagree on a round. A setting that cannot be played under stops the host at startup: a brake
/// that fails closes.
/// </summary>
internal sealed class LiveBettingOptions
{
    public const string SectionName = "Live:Betting";

    /// <summary>
    /// The live games (docs/THIET-KE-LIVE.md §1): the nine, and Đợt Live 2's four — Volta 313, Volta S 325, Baccarat Long Bảo C5 328,
    /// Roulette C5 435 (live-core-10, with V450), and the gen-B portals' Live Tài Xỉu 2305 and Live Xóc Đĩa 2306 (with V587). A game runs
    /// here only once its lane gives its rules (catalog.RulesOf); a lane never edits this list but with the database's lists, in one step.
    /// The database's lists (V587) and <see cref="Platform.Infrastructure.Games.Live.LiveFakeFeed.Games"/> hold the same gids
    /// (LiveGameListTests).
    /// </summary>
    public static readonly IReadOnlyList<short> LiveGames = [305, 306, 313, 320, 321, 322, 323, 324, 325, 327, 328, 329, 435, 2305, 2306];

    public TimeSpan CloseMargin { get; set; } = LiveRoundTiming.Default.CloseMargin;

    public TimeSpan LeastWindow { get; set; } = LiveRoundTiming.Default.LeastWindow;

    public TimeSpan VoidAfter { get; set; } = LiveRoundTiming.Default.VoidAfter;

    /// <summary>One game's overrides, by its gid; what is not set is the section's.</summary>
    public Dictionary<string, GameBetting> Games { get; set; } = [];

    /// <summary>The timing of <paramref name="gameId"/>'s rounds: its overrides over the section's values.</summary>
    public LiveRoundTiming TimingOf(short gameId)
    {
        var game = Games.GetValueOrDefault(gameId.ToString(CultureInfo.InvariantCulture));
        return new LiveRoundTiming(game?.CloseMargin ?? CloseMargin, game?.LeastWindow ?? LeastWindow, game?.VoidAfter ?? VoidAfter);
    }

    /// <summary>Reads the section and checks every game's timing; throws, naming the key, on one that cannot be played under.</summary>
    public static LiveBettingOptions Bind(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        var options = configuration.GetSection(SectionName).Get<LiveBettingOptions>() ?? new LiveBettingOptions();
        options.Validate();
        return options;
    }

    public void Validate()
    {
        foreach (var gid in Games.Keys)
        {
            if (!short.TryParse(gid, NumberStyles.None, CultureInfo.InvariantCulture, out var game) || !LiveGames.Contains(game))
            {
                throw new InvalidOperationException($"{SectionName}:Games:{gid}: not a live game.");
            }
        }

        foreach (var game in LiveGames)
        {
            if (!TimingOf(game).AreSound)
            {
                throw new InvalidOperationException(
                    $"{SectionName} for game {game} cannot be played under: CloseMargin {TimingOf(game).CloseMargin} (0 or more), " +
                    $"LeastWindow {TimingOf(game).LeastWindow} (more than 0), VoidAfter {TimingOf(game).VoidAfter} (a minute at least).");
            }
        }
    }

    /// <summary>One game's overrides of <c>Live:Betting</c>.</summary>
    public sealed class GameBetting
    {
        public TimeSpan? CloseMargin { get; set; }

        public TimeSpan? LeastWindow { get; set; }

        public TimeSpan? VoidAfter { get; set; }
    }
}
