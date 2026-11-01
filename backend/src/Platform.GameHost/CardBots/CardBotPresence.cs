using System.Collections.Frozen;
using Platform.GameHost.Games.Bots;
using Platform.GameHost.Tables;
using Platform.Infrastructure.Tables;

namespace Platform.GameHost.CardBots;

/// <summary>
/// How many bots SIT in a pool of a card game — a stake and a table size — and so how many players its table list shows
/// there besides the people (docs/THIET-KE-BOT-GAME-BAI.md §4.6, §4.7; the owner 2026-10-29: "hiển thị bao nhiêu thì bot ngồi
/// chờ sẵn bấy nhiêu"). The director seats that many, scaled to its reserve; the list counts the seats. Nothing here is shown
/// that nobody sits in.
/// </summary>
/// <remarks>
/// <para>None for a game whose bots are off (the admin's settings, as the director last read them) or do not play
/// (<see cref="ICardBotGame"/>), nor at a stake or size its bots do not sit at.</para>
/// <para>The shape: the admin's <c>list_peak</c> at the evening peak at the busiest stake; fewer toward the dearest stakes and
/// the cheapest (a bell over the stakes' order), fewer at the smaller table size, fewer in the small hours (the day's curve,
/// <see cref="BotAudience.OfDay"/>), and a slow shimmer of its own for each pool. A pure function of the time and the pool —
/// no draw, no state — so that every host wants the same, and a number drifts, never jumps.</para>
/// <para>What the number comes to in a pool is <see cref="InPool"/> (§4.10; the owner 2026-11-01): the cheap stakes lively, two or three
/// bots and now and then five or six, coming and going by the minute; the dear ones quiet. <see cref="TablesFor"/> says at how many tables.</para>
/// </remarks>
/// <param name="holds">For a test about tables with their bots at them: what every pool holds, at any hour.</param>
internal sealed class CardBotPresence(IEnumerable<ICardBotGame> botGames, TimeZoneInfo zone, Func<int, int>? holds = null)
{
    // Where the stakes are busiest, and how wide: a fraction of the way along the game's stakes (Tiến Lên: 1K–2K of 15).
    private const double BusiestAlong = 0.18;
    private const double WidthAlong = 0.18;

    // A table smaller than the game's largest holds this share of the bots: most play the full table.
    private const double SmallerTable = 0.45;

    // Below this a pool holds nobody; the most bots at a table, however many it seats (the owner 2026-10-31: "game không cần quá
    // nhiều bot").
    private const double HalfABot = 0.5;
    private const int MostAtATable = 4;

    // The cheap stakes of a game (100 to 5K), and the middle ones (10K to 50K): the owner's "bàn nhỏ", and the rest quieter.
    private const int CheapStakes = 5;
    private const int MiddleStakes = 8;

    // A cheap pool's rush: three bots more, a fifth of the time, on a slow beat of its own. Two or three at other times.
    private const int RushBots = 3;
    private const double RushFrom = 0.8;
    private const double RushSeconds = 4_020;
    private const int MostAtRush = 6;

    // A pool's own come and go: how long it takes to go from its fewest to its most and back, with a shorter beat over it.
    private const double ComeAndGoSeconds = 780;
    private const double ShorterSeconds = 317;

    // What the small hours take off a pool's number: this share of it stays in any case, the rest goes with the day's curve.
    private const double StaysAllDay = 0.55;

    private readonly FrozenSet<int> _playing = botGames.Select(game => game.GameId).ToFrozenSet();

    /// <summary>The bots the pool holds at <paramref name="now"/>, before the director scales them to its reserve; 0 for none.</summary>
    public double Wanted(ITableGame game, CardBotSettingsRow? on, long stake, int seats, DateTimeOffset now)
    {
        var peak = AtPeak(game, on, stake, seats);
        return peak <= 0 ? 0 : peak * BotAudience.OfDay(now, zone) * Shimmer(game.GameId, game.Rules.Stakes.IndexOf(stake), seats, now);
    }

    /// <summary>
    /// How many bots the pool holds at <paramref name="now"/>, of the <paramref name="wanted"/> the hour asks of it: none when it asks
    /// for less than half a bot. A cheap pool holds two or three and in its rush five or six, a middle one one or two, a dear one
    /// one and now and then two — fewer in the small hours. Each pool on beats of its own: a room people come to and leave, not a
    /// picture that stands still for whoever comes back to look. A pure function of the time and the pool.
    /// </summary>
    public int InPool(double wanted, int gameId, int stakeIndex, int seats, DateTimeOffset now)
    {
        if (wanted < HalfABot)
        {
            return 0;
        }

        if (holds is not null)
        {
            return holds(seats);
        }

        var t = now.ToUnixTimeMilliseconds() / 1000.0;
        var phase = (gameId * 1.1) + (stakeIndex * 2.3) + (seats * 0.61);
        var along = Math.Clamp(0.5 + (0.35 * Math.Sin((2 * Math.PI * t / ComeAndGoSeconds) + phase)) + (0.15 * Math.Sin((2 * Math.PI * t / ShorterSeconds) + (phase * 1.7))), 0, 1);
        var usual = stakeIndex < CheapStakes ? 2 + (along * 1.99)
            : stakeIndex < MiddleStakes ? 1 + (along * 1.99)
            : 1 + (along > 0.7 ? 1 : 0);
        var rush = stakeIndex < CheapStakes && Math.Sin((2 * Math.PI * t / RushSeconds) + (phase * 1.3)) >= RushFrom ? RushBots : 0;
        var byDay = StaysAllDay + ((1 - StaysAllDay) * BotAudience.OfDay(now, zone));
        var held = (int)Math.Round((usual + rush) * byDay, MidpointRounding.AwayFromZero);
        return Math.Clamp(held, 1, Math.Min((int)Math.Ceiling(wanted), MostInPool(stakeIndex)));
    }

    /// <summary>The most bots a pool ever holds: what the director measures its reserve against.</summary>
    public static int MostInPool(int stakeIndex) => stakeIndex < CheapStakes ? MostAtRush : 2;

    /// <summary>The most bots that wait at a table of <paramref name="seats"/>: always a place left for a person.</summary>
    public static int MostAt(int seats) => Math.Min(seats - 1, MostAtATable);

    /// <summary>The tables <paramref name="bots"/> of a pool sit at, each as full as a table is let be: a table of two holds one bot and a free place.</summary>
    public static int TablesFor(int bots, int seats) => (bots + MostAt(seats) - 1) / MostAt(seats);

    /// <summary>The same as <see cref="Wanted"/> at the evening's peak, with no shimmer: what the director measures its reserve against.</summary>
    public double AtPeak(ITableGame game, CardBotSettingsRow? on, long stake, int seats)
    {
        ArgumentNullException.ThrowIfNull(game);
        if (!_playing.Contains(game.GameId)
            || on is not { Enabled: true, ListPeak: > 0 }
            || on.GameId != game.GameId
            || (on.StakeMin is { } least && stake < least)
            || (on.StakeMax is { } most && stake > most))
        {
            return 0;
        }

        var stakes = game.Rules.Stakes;
        var index = stakes.IndexOf(stake);
        if (index < 0 || !game.Rules.TableSizes.Contains(seats))
        {
            return 0;
        }

        var span = Math.Max(1, stakes.Length - 1);
        var busiest = BusiestAlong * span;
        var width = Math.Max(1, WidthAlong * span);
        var byStake = Math.Exp(-((index - busiest) * (index - busiest)) / (2 * width * width));
        var bySize = seats == game.Rules.TableSizes.Max() ? 1 : SmallerTable;
        return on.ListPeak * byStake * bySize;
    }

    // Two slow sines, their phases from the pool: within about ±15%, and minutes to move a step. No HashCode: it is seeded per
    // process, and every host must want the same.
    private static double Shimmer(int gameId, int stakeIndex, int seats, DateTimeOffset now)
    {
        var t = now.ToUnixTimeMilliseconds() / 1000.0;
        var phase = (gameId * 0.7) + (stakeIndex * 1.3) + (seats * 0.37);
        return 1.0 + (0.09 * Math.Sin((2 * Math.PI * t / 540.0) + phase)) + (0.06 * Math.Sin((2 * Math.PI * t / 1_620.0) + (phase * 1.9)));
    }
}
