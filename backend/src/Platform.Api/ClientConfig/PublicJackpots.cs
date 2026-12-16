using Games.Aviator;
using Games.Aviator.SunPhung;
using Platform.Infrastructure.Games.Aviator;
using Games.Keno;
using Platform.Infrastructure.Games.Jackpot;
using Platform.Infrastructure.Games.Keno;
using Platform.Infrastructure.Games.Qilin;
using Platform.Infrastructure.Games.Slots;
using Platform.Infrastructure.Games.SunRong;
using Platform.Infrastructure.Games.TaiXiu;
using Platform.Infrastructure.Games.TaiXiu.Classic;

namespace Platform.Api.ClientConfig;

/// <summary>
/// The games whose jackpot runs, as this api process read them at startup (<see cref="JackpotSwitch.On"/>: a game's switch on
/// AND public sign-up explicitly closed — docs/THIET-KE-HU.md model A, LAB ONLY), and their store: what the public jackpot
/// list of the lobby's icons and the classic Bầu Cua's history (<c>fetchCardGameJackpot</c>) show. None: the empty answers.
/// </summary>
public sealed class PublicJackpots(
    IReadOnlyList<short> games, JackpotStore store, SlotPoolReader slots, AviatorHistoryStore aviator, SunRongHistoryStore sunRong, QilinHistoryStore qilin,
    KenoHistoryStore keno, TaiXiuClassicJackpotHistoryStore taiXiu)
{
    /// <summary>Aviator's gid, Sun Phung's (the one version with a jackpot): its pool is read as the game told it (<see cref="ReadPoolsAsync"/>).</summary>
    public const short AviatorGameId = SunPhungRules.GameId;

    /// <summary>Sun Rồng's gid: its pool is read as the game told it (<see cref="ReadPoolsAsync"/>).</summary>
    public const short SunRongGameId = 501;

    /// <summary>Kỳ Lân's gid: its pool is read as the game told it (<see cref="ReadPoolsAsync"/>).</summary>
    public const short QilinGameId = 508;

    /// <summary>
    /// Keno's gid. Its two pools are kept under pool ids, not under the gid (<see cref="KenoJackpots.PoolOf"/>: 4156 JP6, 4158 JP8), and its icon has
    /// one label: the list gives the gid the JP8 pool (owner 2026-11-08: "Hũ Phát JP8"), as the game has told it (<see cref="ReadPoolsAsync"/>).
    /// </summary>
    public const short KenoGameId = 415;

    /// <summary>Tài Xỉu's gid (its virtual jackpot, docs/THIET-KE-HU.md §13.8): decided at its close, before the dice show; its pool is read as
    /// the game told it (<see cref="ReadPoolsAsync"/>).</summary>
    public const short TaiXiuGameId = 100;

    /// <summary>
    /// 🔴 The games whose pop is decided before their round's result shows: Aviator (506) decides it at its take-off, writing it with the
    /// crash it lays, and its pool is back at the seed from then (docs/THIET-KE-AVIATOR.md §17.4); Sun Rồng (501) at its close, and the
    /// wheel turns half a minute before the slot shows the three gems (docs/THIET-KE-SUN-RONG.md §10); Kỳ Lân (508) at its close too, and
    /// the qilin walks for 13.5 s before its payout (docs/THIET-KE-QILIN.md §11); Keno (415) at its close too, and its ten balls fall for 22 s after it
    /// (docs/THIET-KE-KENO.md §4.15); Tài Xỉu (100) at its close too, and its dice show once the shake is over, its round settled after
    /// (docs/cong/go88/HOP-DONG-TAI-XIU.md §4). The lobby's list shows each one's pool as the game has told it — what a round not yet
    /// ended popped, never the seed it left — and the history route does not list any of them: it reads every pop, ended or not. The
    /// game's own socket tells the history of the rounds that ended (Tài Xỉu's: 1013 of the gen-B wire).
    /// </summary>
    public static readonly IReadOnlySet<short> PoppedBeforeTheResult = new HashSet<short> { AviatorGameId, SunRongGameId, QilinGameId, KenoGameId, TaiXiuGameId };

    /// <summary>The games whose jackpot runs: the lobby's list shows each one's pool.</summary>
    public IReadOnlyList<short> Games { get; } = games;

    /// <summary>The games whose pops the history route lists: <see cref="Games"/> less <see cref="PoppedBeforeTheResult"/>.</summary>
    public IReadOnlyList<short> HistoryGames { get; } = [.. games.Where(game => !PoppedBeforeTheResult.Contains(game))];

    public JackpotStore Store { get; } = store;

    /// <summary>The mini slots' jackpots: real money, one for each stake, shown once their game is open (docs/THIET-KE-MINI-SLOT.md §6).</summary>
    public SlotPoolReader Slots { get; } = slots;

    /// <summary>
    /// The pools of <see cref="Games"/> — Keno's JP8 under its gid (<see cref="KenoGameId"/>, <see cref="KenoHistoryStore.ReadShownPoolAsync"/>) —, Aviator's, Sun Rồng's, Kỳ Lân's and Tài Xỉu's as the game has told it (<see cref="AviatorHistoryStore.ReadShownPoolAsync"/>,
    /// <see cref="SunRongHistoryStore.ReadShownPoolAsync"/>, <see cref="QilinHistoryStore.ReadShownPoolAsync"/>, <see cref="TaiXiuClassicJackpotHistoryStore.ReadShownPoolAsync"/>): read after the pools, so a round that popped between the two reads shows what it
    /// popped, and one that ended, the pool it left.
    /// </summary>
    public async Task<IReadOnlyList<JackpotPool>> ReadPoolsAsync(CancellationToken cancellationToken)
    {
        if (Games.Count == 0)
        {
            return [];
        }

        var pools = await Store.ReadPoolsAsync(Games, cancellationToken);
        var shown = new Dictionary<short, long>();
        if (pools.Any(pool => pool.GameId == AviatorGameId) && await aviator.ReadShownPoolAsync(cancellationToken) is long flying)
        {
            shown[AviatorGameId] = flying;
        }

        if (pools.Any(pool => pool.GameId == SunRongGameId) && await sunRong.ReadShownPoolAsync(cancellationToken) is long turning)
        {
            shown[SunRongGameId] = turning;
        }

        if (pools.Any(pool => pool.GameId == QilinGameId) && await qilin.ReadShownPoolAsync(cancellationToken) is long walking)
        {
            shown[QilinGameId] = walking;
        }

        if (pools.Any(pool => pool.GameId == TaiXiuGameId) && await taiXiu.ReadShownPoolAsync(cancellationToken) is long shaking)
        {
            shown[TaiXiuGameId] = shaking;
        }

        if (Games.Contains(KenoGameId) && await keno.ReadShownPoolAsync(JackpotTier.Eight, cancellationToken) is long eight)
        {
            pools = [.. pools, new JackpotPool(KenoGameId, eight, 0, 0, null, 0, DateTimeOffset.MinValue)];
        }

        return shown.Count == 0 ? pools : [.. pools.Select(pool => shown.TryGetValue(pool.GameId, out var amount) ? pool with { Amount = amount } : pool)];
    }
}
