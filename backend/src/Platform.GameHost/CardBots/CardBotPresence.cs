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
/// <para>What the number comes to at a table is <see cref="AtOneTable"/>: a pool's bots wait at ONE table (§4.9), so that what its tile
/// shows is who a person sits down with.</para>
/// </remarks>
internal sealed class CardBotPresence(IEnumerable<ICardBotGame> botGames, TimeZoneInfo zone)
{
    // Where the stakes are busiest, and how wide: a fraction of the way along the game's stakes (Tiến Lên: 1K–2K of 15).
    private const double BusiestAlong = 0.18;
    private const double WidthAlong = 0.18;

    // A table smaller than the game's largest holds this share of the bots: most play the full table.
    private const double SmallerTable = 0.45;

    // Below this a pool holds nobody; the most bots at a table, however many it seats (the owner 2026-10-31: "game không cần quá
    // nhiều bot"); and how long the number at a table takes to go from its least to its most and back.
    private const double HalfABot = 0.5;
    private const int MostAtATable = 4;
    private const double DriftSeconds = 3_600;

    private readonly FrozenSet<int> _playing = botGames.Select(game => game.GameId).ToFrozenSet();

    /// <summary>The bots the pool holds at <paramref name="now"/>, before the director scales them to its reserve; 0 for none.</summary>
    public double Wanted(ITableGame game, CardBotSettingsRow? on, long stake, int seats, DateTimeOffset now)
    {
        var peak = AtPeak(game, on, stake, seats);
        return peak <= 0 ? 0 : peak * BotAudience.OfDay(now, zone) * Shimmer(game.GameId, game.Rules.Stakes.IndexOf(stake), seats, now);
    }

    /// <summary>
    /// How many bots wait at the pool's one table, of the <paramref name="wanted"/> the hour asks of it: none when it asks for less
    /// than half a bot; otherwise from one to as many as it asks, at most <see cref="MostAt"/>. The number drifts on a slow beat,
    /// each pool's its own — a table that fills and thins as the evening goes, not a picture that stands still for whoever comes
    /// back to look. A pure function of the time and the pool.
    /// </summary>
    public static int AtOneTable(double wanted, int gameId, int stakeIndex, int seats, DateTimeOffset now)
    {
        if (wanted < HalfABot)
        {
            return 0;
        }

        var most = Math.Min(MostAt(seats), (int)Math.Ceiling(wanted));
        if (most <= 1)
        {
            return 1;
        }

        var t = now.ToUnixTimeMilliseconds() / 1000.0;
        var phase = (gameId * 1.1) + (stakeIndex * 2.3) + (seats * 0.61);
        var along = 0.5 + (0.5 * Math.Sin((2 * Math.PI * t / DriftSeconds) + phase));
        return Math.Min(most, 1 + (int)(along * most));
    }

    /// <summary>The most bots that wait at a table of <paramref name="seats"/>: always a place left for a person.</summary>
    public static int MostAt(int seats) => Math.Min(seats - 1, MostAtATable);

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
