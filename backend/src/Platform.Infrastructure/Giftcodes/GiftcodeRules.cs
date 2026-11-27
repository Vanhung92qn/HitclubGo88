namespace Platform.Infrastructure.Giftcodes;

/// <summary>What a campaign's codes are (game.giftcode_campaign.kind, V520).</summary>
public enum GiftcodeKind : short
{
    /// <summary>One code many players type (TET2027): its uses are how many players may take it.</summary>
    Shared = 1,

    /// <summary>A batch of generated codes, each for as many players as its uses (one, by default) — handed out one by one.</summary>
    Batch = 2,

    /// <summary>One code per named account: only that account may take it.</summary>
    Personal = 3,
}

/// <summary>Where a campaign stands (game.giftcode_campaign.status, V520). Ended is final.</summary>
public enum GiftcodeCampaignStatus : short
{
    Active = 1,
    Paused = 2,
    Ended = 3,
}

/// <summary>Why a code was not taken: nothing was written, nothing moved.</summary>
public enum GiftcodeRefusal
{
    /// <summary>No such code, a revoked one, or another account's personal code: told alike (nobody learns a code exists).</summary>
    NotFound,

    /// <summary>The player took this code already (the ledger's key says the same).</summary>
    AlreadyTaken,

    /// <summary>Not a person: a bot, a crowd name.</summary>
    NotAPerson,

    /// <summary>The campaign ended, or its time is over.</summary>
    Expired,

    /// <summary>The admin paused the campaign.</summary>
    Paused,

    /// <summary>The campaign's time has not come.</summary>
    NotYet,

    /// <summary>Outside the campaign's hours of the day.</summary>
    OutsideHours,

    /// <summary>The account is older than the campaign's new-account days.</summary>
    NotNew,

    /// <summary>The campaign asks for a verified phone number.</summary>
    NeedsPhone,

    /// <summary>The campaign asks for so much deposited (approved deposit requests).</summary>
    NeedsDeposit,

    /// <summary>The account's label is not among the campaign's.</summary>
    WrongLabel,

    /// <summary>The player took as many codes of the campaign as it allows.</summary>
    PlayerLimit,

    /// <summary>The code's uses, the campaign's uses or its budget are spent.</summary>
    UsedUp,

    /// <summary>The campaign's uses of the business day are spent.</summary>
    DailyUsedUp,

    /// <summary>Too many codes not found from this player or this address of late.</summary>
    TooManyMisses,
}

/// <summary>
/// A campaign's rules (docs/THIET-KE-GIFTCODE.md §2). Minutes of the day are in the business time zone (Vietnam); a window whose start
/// is after its end runs across midnight.
/// </summary>
public sealed record GiftcodeCampaignRules(
    long AmountLeast,
    long AmountMost,
    DateTimeOffset StartsAt,
    DateTimeOffset EndsAt,
    short? DailyFrom,
    short? DailyTo,
    int? MostUses,
    long? Budget,
    short PerPlayer,
    int? DailyMost,
    short? NewWithinDays,
    bool NeedsPhone,
    long? LeastDeposit,
    IReadOnlyList<short>? Labels);

/// <summary>A campaign as one redemption reads it, under its lock.</summary>
public sealed record GiftcodeCampaignState(GiftcodeCampaignStatus Status, GiftcodeCampaignRules Rules, int Used, long Paid, int UsedToday);

/// <summary>A code as one redemption reads it, under its lock.</summary>
public sealed record GiftcodeCodeState(long? BoundPlayer, int MostUses, int Used, bool Revoked);

/// <summary>The player as one redemption reads it: what the campaign's conditions ask, and what they took of it.</summary>
public sealed record GiftcodePlayerState(
    long Id,
    bool IsPerson, DateTimeOffset CreatedAt, short Label, bool HasPhone, long Deposited, bool TookThisCode, int TookInCampaign);

/// <summary>The pure decision of one redemption (docs/THIET-KE-GIFTCODE.md §5): no I/O, no clock — the caller reads, this decides.</summary>
public static class GiftcodeRules
{
    /// <summary>The most one redemption pays.</summary>
    public const long MostAmount = 1_000_000_000;

    /// <summary>The most a campaign's budget is (V475's bound of one adjustment).</summary>
    public const long MostBudget = 1_000_000_000_000;

    /// <summary>The effective labels of a person that a campaign may name: user, marketing, admin, test, VIP (V034).</summary>
    public static readonly IReadOnlyList<short> PersonLabels = [1, 4, 5, 6, 7];

    public const int MinutesOfDay = 24 * 60;

    /// <summary>
    /// Whether <paramref name="player"/> may take the code at <paramref name="now"/> (<paramref name="minuteOfDay"/> its minute of the
    /// business day) for <paramref name="amount"/>: null when they may, else why not — the first reason in this order: their own past,
    /// who they are, the campaign's time, the code's owner, the campaign's conditions, their share, then what is left.
    /// </summary>
    public static GiftcodeRefusal? Admit(
        GiftcodeCampaignState campaign, GiftcodeCodeState code, GiftcodePlayerState player, DateTimeOffset now, int minuteOfDay, long amount)
    {
        ArgumentNullException.ThrowIfNull(campaign);
        ArgumentNullException.ThrowIfNull(code);
        ArgumentNullException.ThrowIfNull(player);
        var rules = campaign.Rules;

        // The player's own past first, before a revocation: typing a code again after an answer that never came must tell what was done.
        if (player.TookThisCode)
        {
            return GiftcodeRefusal.AlreadyTaken;
        }

        if (code.Revoked)
        {
            return GiftcodeRefusal.NotFound;
        }

        if (!player.IsPerson)
        {
            return GiftcodeRefusal.NotAPerson;
        }

        // Another account's personal code: as if there were none (nobody learns a code exists by typing it).
        if (code.BoundPlayer is { } owner && owner != player.Id)
        {
            return GiftcodeRefusal.NotFound;
        }

        if (campaign.Status == GiftcodeCampaignStatus.Ended || now >= rules.EndsAt)
        {
            return GiftcodeRefusal.Expired;
        }

        if (campaign.Status == GiftcodeCampaignStatus.Paused)
        {
            return GiftcodeRefusal.Paused;
        }

        if (now < rules.StartsAt)
        {
            return GiftcodeRefusal.NotYet;
        }

        if (rules.DailyFrom is { } from && rules.DailyTo is { } to && !Within(minuteOfDay, from, to))
        {
            return GiftcodeRefusal.OutsideHours;
        }

        if (rules.NewWithinDays is { } days && player.CreatedAt < now.AddDays(-days))
        {
            return GiftcodeRefusal.NotNew;
        }

        if (rules.NeedsPhone && !player.HasPhone)
        {
            return GiftcodeRefusal.NeedsPhone;
        }

        if (rules.LeastDeposit is { } least && player.Deposited < least)
        {
            return GiftcodeRefusal.NeedsDeposit;
        }

        if (rules.Labels is { Count: > 0 } labels && !labels.Contains(player.Label))
        {
            return GiftcodeRefusal.WrongLabel;
        }

        if (player.TookInCampaign >= rules.PerPlayer)
        {
            return GiftcodeRefusal.PlayerLimit;
        }

        if (code.Used >= code.MostUses
            || (rules.MostUses is { } most && campaign.Used >= most)
            || (rules.Budget is { } budget && campaign.Paid + amount > budget))
        {
            return GiftcodeRefusal.UsedUp;
        }

        if (rules.DailyMost is { } daily && campaign.UsedToday >= daily)
        {
            return GiftcodeRefusal.DailyUsedUp;
        }

        return null;
    }

    /// <summary>Whether a minute of the day is within [from, to) — across midnight when from is after to.</summary>
    public static bool Within(int minuteOfDay, int from, int to) =>
        from < to ? minuteOfDay >= from && minuteOfDay < to : minuteOfDay >= from || minuteOfDay < to;

    /// <summary>
    /// Why a campaign's rules cannot be: null when they can. Amounts 1 to <see cref="MostAmount"/> (a random range in steps of
    /// <see cref="GiftcodeAmount.Step"/>), a time that ends after it starts, an hour window of two different minutes, positive caps,
    /// a budget that pays at least one most, person labels only.
    /// </summary>
    public static string? ProblemOf(GiftcodeCampaignRules rules)
    {
        ArgumentNullException.ThrowIfNull(rules);
        if (rules.AmountLeast < 1 || rules.AmountMost < rules.AmountLeast || rules.AmountMost > MostAmount)
        {
            return "amount";
        }

        if (rules.AmountLeast != rules.AmountMost && (rules.AmountLeast % GiftcodeAmount.Step != 0 || rules.AmountMost % GiftcodeAmount.Step != 0))
        {
            return "amount_step";
        }

        if (rules.EndsAt <= rules.StartsAt)
        {
            return "time";
        }

        if ((rules.DailyFrom is null) != (rules.DailyTo is null)
            || rules.DailyFrom is < 0 or >= MinutesOfDay || rules.DailyTo is < 0 or >= MinutesOfDay
            || (rules.DailyFrom is { } from && from == rules.DailyTo))
        {
            return "hours";
        }

        if (rules.MostUses is < 1 || rules.DailyMost is < 1 || rules.PerPlayer is < 1 or > 100 || rules.NewWithinDays is < 1 or > 3650
            || rules.LeastDeposit is < 1 or > MostBudget)
        {
            return "limits";
        }

        if (rules.Budget is { } budget && (budget < rules.AmountMost || budget > MostBudget))
        {
            return "budget";
        }

        if (rules.Labels is { } labels && (labels.Count == 0 || labels.Any(label => !PersonLabels.Contains(label)) || labels.Distinct().Count() != labels.Count))
        {
            return "labels";
        }

        return null;
    }
}
