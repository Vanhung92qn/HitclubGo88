using Games.TaiXiu;
using Platform.GameHost.Games.Bots;
using Platform.Infrastructure.Games.Crowd;

namespace Platform.GameHost.Games.TaiXiu.Classic;

/// <summary>One bet a bot will place in a round: which bettor (0-based, mapped to a real bot by the director), the side it
/// holds for the whole round, and how far into the betting window it lands. Its amount is the director's to draw, by the
/// bot's tier (<see cref="BotPersonas.HumanStake"/>).</summary>
internal readonly record struct BotPlacement(int Bettor, Side Side, TimeSpan Delay);

/// <summary>A round's bets of the bots, and the average stake of a regular bot in it (a crowd name's average share).</summary>
internal sealed record TaiXiuBotRound(IReadOnlyList<BotPlacement> Placements, long RegularMean);

/// <summary>
/// The bets a round draws from the bots — a pure function of (round, roster size, local hour, the game's crowd settings, RNG),
/// so it is tested on its own. The room's ONE set of knobs drives them as it drives the crowd (owner, 2026-10-13: "chỉnh gì thì
/// áp dụng hết"): the bots are <see cref="CrowdPlan.FaceSharePercent"/>% of the room's names at the hour, as many as are in Tài
/// Xỉu at most, and a regular bot stakes what a crowd name does on average (<see cref="CrowdPlan.MeanShare"/>). What the old
/// system's bots did is kept: 80/15/5 for one/two/three stakes, a 50/50 side kept for the round, spread across the window. It
/// never looks at the dice or anyone's money: a bot has no edge (CLAUDE.md R17).
/// </summary>
internal static class TaiXiuClassicBotPlan
{
    public static TaiXiuBotRound ForRound(RoundParameters round, int rosterSize, int localHour, CrowdSettings settings, Random rng)
    {
        ArgumentNullException.ThrowIfNull(round);
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(rng);

        var bettors = Math.Min(rosterSize, CrowdPlan.FaceBettors(settings, localHour, rng));
        if (bettors <= 0)
        {
            return new TaiXiuBotRound([], 0);
        }

        // Land the bets across the window but a margin before the close, so they arrive while betting is still open (the
        // old system stopped a few seconds early). The margin is a tenth of the window, 1–3 s.
        var marginSeconds = Math.Clamp(round.Betting.TotalSeconds / 10, 1, 3);
        var window = round.Betting - TimeSpan.FromSeconds(marginSeconds);
        if (window <= TimeSpan.Zero)
        {
            window = round.Betting;
        }

        var placements = new List<BotPlacement>(bettors * 2);
        for (var bettor = 0; bettor < bettors; bettor++)
        {
            var side = rng.Next(2) == 0 ? Side.Tai : Side.Xiu;
            var roll = rng.Next(100);
            var stakes = roll < 80 ? 1 : roll < 95 ? 2 : 3;
            for (var i = 0; i < stakes; i++)
            {
                placements.Add(new BotPlacement(bettor, side, window * rng.NextDouble()));
            }
        }

        return new TaiXiuBotRound(placements, CrowdPlan.MeanShare(settings));
    }
}
