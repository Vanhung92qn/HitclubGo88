namespace Platform.GameHost.Games.Bots;

/// <summary>
/// A bot's wealth/behaviour tier (owner's decision 2026-10-12): cá mập (whale) / khá (mid) / dân thường (regular). It
/// decides how big a bot stakes and how brash it chats, so the bettor crowd and the leaderboard look like a real room —
/// a few whales with large turnover on top, most players small. It is a pure function of the bot's player id (a stable,
/// well-spread hash), so it needs no column and no read: the same bot is the same tier for ever.
/// <para>
/// Lives in the shared bot layer (<c>Games/Bots</c>, cross-game) with <see cref="BotPresence"/>, so every game's bot
/// director — Tài Xỉu, Sicbo, later the card games — sizes its bots the same way. It is the seed of the VIP foundation
/// (docs: [[bot-architecture-multigame-vip]]): because a whale bot stakes big through the real ledger, its turnover is
/// large in the books, so a VIP/rakeback/top-reward feature built later on ledger turnover finds it a whale with no
/// special casing.
/// </para>
/// </summary>
internal enum BotPersona
{
    /// <summary>Dân thường: most bots; small stakes.</summary>
    Regular,

    /// <summary>Khá: a sizeable middle; moderate stakes.</summary>
    Mid,

    /// <summary>Cá mập: a few; large stakes, top of the board.</summary>
    Whale,
}

internal static class BotPersonas
{
    // Per-bet ceilings by tier (coins): the cap is what separates the tiers — the plan's own stake-and-multiplier spread is
    // simply clamped to it, so a regular never bets big and a whale can. Balance is enforced by the ledger (a bet beyond a
    // bot's wallet is refused), and the fund tops a depleted bot back up, so these need no balance arithmetic here.
    private const long RegularCap = 1_500_000;
    private const long MidCap = 6_000_000;
    private const long WhaleCap = 20_000_000;

    /// <summary>The tier of a bot, from its player id: ~5% whale, ~25% mid, ~70% regular, stable for ever.</summary>
    public static BotPersona Of(long playerId)
    {
        // A murmur-style finalizer: sequential ids (1, 2, 3…) spread evenly over the 100 buckets, with no process-random
        // seed (HashCode is randomised per run and would move a bot between tiers across restarts).
        var h = (ulong)playerId;
        h ^= h >> 33;
        h *= 0xFF51AFD7ED558CCDUL;
        h ^= h >> 33;
        var bucket = (int)(h % 100);
        return bucket < 5 ? BotPersona.Whale : bucket < 30 ? BotPersona.Mid : BotPersona.Regular;
    }

    /// <summary>The bot's stake for one placement: the plan's amount, clamped to the tier's floor and ceiling.</summary>
    public static long Stake(BotPersona persona, long baseAmount, long minimumStake)
    {
        var cap = persona switch { BotPersona.Whale => WhaleCap, BotPersona.Mid => MidCap, _ => RegularCap };
        return Math.Clamp(baseAmount, minimumStake, Math.Max(minimumStake, cap));
    }

    /// <summary>
    /// A Tài Xỉu bot's stake drawn as a person's (P7c, owner 2026-10-13): around the round's regular mean times its tier's
    /// (<see cref="TaiXiuTimes"/>), shaped like a real stake — round ones, typed ones, all-ins to the last coin
    /// (<see cref="CrowdSplit.ShareAmount"/>) — never over its tier's cap (<see cref="TaiXiuCap"/>).
    /// </summary>
    public static long HumanStake(BotPersona persona, long regularMean, long minimumStake, Random random) =>
        CrowdSplit.ShareAmount(regularMean * TaiXiuTimes(persona), minimumStake, Math.Max(minimumStake, TaiXiuCap(persona, regularMean)), random);

    /// <summary>
    /// How many times a regular's stake a tier stakes in Tài Xỉu (owner, 2026-10-13: the daily top is the big players' race,
    /// its first ~1–3 billion a day): a regular as a crowd name, a mid ten times that, a whale a hundred — ~50 million a bet at
    /// the owner's peak of 750 million.
    /// </summary>
    public static long TaiXiuTimes(BotPersona persona) => persona switch { BotPersona.Whale => 100, BotPersona.Mid => 10, _ => 1 };

    /// <summary>The most a bot of the tier stakes in one Tài Xỉu bet: four times its tier's mean.</summary>
    public static long TaiXiuCap(BotPersona persona, long regularMean) => 4 * regularMean * TaiXiuTimes(persona);

    /// <summary>
    /// The wallet a bot of the tier is kept in for Tài Xỉu: topped up under twice its cap, to ten times it — never below the
    /// host's own floor and target (<paramref name="floor"/>, <paramref name="to"/>), so a regular's wallet is as before and a
    /// whale can stake as a whale.
    /// </summary>
    public static (long Floor, long To) TaiXiuWallet(BotPersona persona, long regularMean, long floor, long to)
    {
        var cap = TaiXiuCap(persona, regularMean);
        return (Math.Max(floor, 2 * cap), Math.Max(to, 10 * cap));
    }

    /// <summary>How often this tier reaches for slang when it chats (per cent): whales brag most, regulars least.</summary>
    public static int SlangChance(BotPersona persona) =>
        persona switch { BotPersona.Whale => 65, BotPersona.Mid => 40, _ => 20 };
}
