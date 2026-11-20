namespace Games.Slots.Cc30;

/// <summary>
/// The commands that move a play session (docs/HOP-DONG-SLOT-CC30.md §2.1), by what the client sends: a paid spin opens a
/// session, every later step of it is one of the others. The client numbers the session's frames 1, 2, 3… (<c>v</c>).
/// </summary>
public enum PlayCommand : short
{
    /// <summary><c>ng</c>: the paid spin that opens a session.</summary>
    NormalSpin = 1,

    /// <summary><c>fo</c>: the player's choice among the free options.</summary>
    FreeSpinOption = 2,

    /// <summary><c>fg</c>: a free spin, of whatever free game the session plays.</summary>
    FreeSpin = 3,

    /// <summary><c>mg</c>: one pick of a mini game.</summary>
    MiniGame = 4,

    /// <summary>
    /// <c>rg</c>: a respin (docs/THIET-KE-SLOT-CC30-RESPIN.md §4 L1). What it does is the version's: Bí Ngô's wilds held, Frankenstein's
    /// pins held in its free game, Momotaro's grid drawn again around what stays. Like <see cref="FreeSpin"/>, it may pay and may pop,
    /// and never feeds a pool nor charges the wallet.
    /// </summary>
    Respin = 5,
}

/// <summary>An operator's order for a player's next paid spin of a version (docs/TINH-NANG-CHO-PHEP.md); the version reads its kind.</summary>
/// <param name="Kind">One of the version's order kinds.</param>
/// <param name="Tier">The jackpot an order names, for a kind that names one.</param>
public sealed record Cc30SlotOrder(short Kind, JackpotTier? Tier);

/// <summary>What a paid spin meets, read in its transaction (docs/THIET-KE-SLOT-CC30.md §9): an order first, then the auto-lose.</summary>
/// <param name="Order">The order this spin consumes; null when none waits, or the one waiting does not fit this spin's bet.</param>
/// <param name="AutoLoseBp">The game's auto-lose, in parts of ten thousand of its paid spins.</param>
public sealed record Cc30SlotLevers(Cc30SlotOrder? Order, int AutoLoseBp)
{
    public static readonly Cc30SlotLevers None = new(null, 0);
}

/// <summary>One step of a play session: what the store books and keeps, and what the version's frame tells.</summary>
/// <param name="Won">What the house pays into the wallet in this step, without the pool of a pop.</param>
/// <param name="Pop">The jackpot this step pops, with what the house adds on top of its pool; null for none.</param>
/// <param name="Next">The command the session waits for now; null when this step finished it.</param>
/// <param name="State">The session as the version needs it for its next step: the version's own JSON, kept by the store as it is.</param>
/// <param name="Shown">What the step shows: the version's own JSON, from which its frame is built, the first time and on a resend alike.</param>
/// <param name="Source">Where a paid spin's outcome came from; <see cref="OutcomeSource.Drawn"/> for a later step.</param>
/// <param name="Carry">
/// What the player carries of the session's bet level after this step (<see cref="Cc30SlotCarries"/>), the version's own JSON the
/// store keeps in the step's own transaction; null when the step leaves it as it was, and always for a version that carries nothing.
/// </param>
/// <param name="OrderWaits">
/// A paid spin that was given an order and did not finish it: the order stays waiting, for the player's next paid spin it fits. Ông Đồ's
/// free game sends a gold in unseen when none is there to take (docs/THIET-KE-SLOT-CC30.md §16.5); the spin of the level after takes it.
/// </param>
public sealed record Cc30SlotStep(
    long Won, JackpotPop? Pop, PlayCommand? Next, string State, string Shown, OutcomeSource Source, string? Carry = null, bool OrderWaits = false);

/// <summary>
/// What a player carries of a version from one session to the next, by bet level (docs/THIET-KE-SLOT-CC30.md §16.3): Ông Đồ's
/// ribbon of each level, which slides one cell a spin of that level, whatever session the spin opens. The version's own JSON, as a
/// step's <see cref="Cc30SlotStep.Carry"/> left it (<c>game.cc30_slot_carry</c>); a level the player never played has none, and the
/// version knows what that level starts from. Na Tra carries nothing.
/// </summary>
public sealed class Cc30SlotCarries
{
    private readonly Dictionary<int, string> _byBetLevel;

    public Cc30SlotCarries(IReadOnlyDictionary<int, string> byBetLevel)
    {
        ArgumentNullException.ThrowIfNull(byBetLevel);
        _byBetLevel = new Dictionary<int, string>(byBetLevel);
    }

    /// <summary>A player who carries nothing of the version: every level as it starts.</summary>
    public static Cc30SlotCarries None { get; } = new(new Dictionary<int, string>());

    /// <summary>The bet levels the player carries something of.</summary>
    public IEnumerable<int> BetLevels => _byBetLevel.Keys.Order();

    /// <summary>What the player carries of this bet level; null for a level they carry nothing of.</summary>
    public string? Of(int betLevel) => _byBetLevel.TryGetValue(betLevel, out var carry) ? carry : null;
}

/// <summary>
/// One version of the cc30 slot family as the session store sees it: its service, bets and jackpots, and the steps of its
/// play sessions. Nothing here knows an account, a socket or a clock (CLAUDE.md §8); every version is data and a reading of it.
/// </summary>
public interface ICc30Slot
{
    /// <summary>The client's <c>GAME_ID</c>, which is the cc30 service the frames carry (<c>sId</c>).</summary>
    string ServiceId { get; }

    /// <summary>The client's gid of this version. The family's own code never names one.</summary>
    short GameId { get; }

    BetLadder Bets { get; }

    JackpotLadder Jackpots { get; }

    /// <summary>
    /// What a player carries as trial play begins: what the client shows as it enters trial play (Ông Đồ's DEFAULT_TRIAL_BONUSROLL,
    /// Config9932.ts:193), so that its first trial spin slides what it shows. Nothing for a version that carries nothing.
    /// </summary>
    Cc30SlotCarries TrialCarries { get; }

    /// <summary>Whether an order can be laid on a paid spin of this bet. One that cannot waits for a spin it fits.</summary>
    bool Fits(Cc30SlotOrder order, CoinBet bet);

    /// <summary>
    /// The paid spin that opens a session, by a player who carries this of the version: every level's, read in the spin's transaction
    /// (a frame may tell them all). An order in the levers must fit the bet (<see cref="Fits"/>); the step says whether it finished it
    /// (<see cref="Cc30SlotStep.OrderWaits"/>).
    /// </summary>
    Cc30SlotStep Spin(CoinBet bet, Cc30SlotCarries carries, Cc30SlotLevers levers, IRandomSource random);

    /// <summary>A later step of an open session; null when the session does not wait for this command, or the argument is not one it takes.</summary>
    /// <param name="state">The <see cref="Cc30SlotStep.State"/> of the session's last step.</param>
    /// <param name="argument">The command's argument: the option of <c>fo</c>, the cell of <c>mg</c>; 0 for a command without one.</param>
    Cc30SlotStep? Advance(string state, PlayCommand command, int argument, IRandomSource random);
}

/// <summary>Every version of the family this server runs. Another version joins here, and nowhere else in the family.</summary>
public static class Cc30Slots
{
    public static IReadOnlyList<ICc30Slot> All { get; } =
    [
        new NaTra.NaTraGame(),
        new OngDo.OngDoGame(),
        new BiNgo.BiNgoGame(),
        new TuThanThu.TuThanThuGame(),
        new LanSinh.LanSinhGame(),
        new Frankenstein.FrankensteinGame(),
        new TayDu.TayDuGame(),
        new Santa.SantaGame(),
        new Momotaro.MomotaroGame(),
        new LocMaNhuY.LocMaNhuYGame(),
    ];

    /// <summary>The version of a gid; null for one this family does not run.</summary>
    public static ICc30Slot? Of(long gameId) => All.FirstOrDefault(slot => slot.GameId == gameId);
}
