namespace Platform.Protocol.Slots;

/// <summary>
/// The cc30 slot family's names on the wire (docs/HOP-DONG-SLOT-CC30.md §2–§11): what the slot GameStateManager of cc-common
/// sends and reads (GSS = cc-common/_restored_scripts/r011/gameStateSlot.ts, MKM = …/r011/MsgKeyMapping.ts). Its requests name
/// their commands and keys short; its MsgReceiveMapping turns the server's short keys into its long names — both ways for some
/// (<c>cId</c> ↔ <c>commandId</c>, MKM:20-22, 265-267) — so the server writes the short ones, as the recorded frames do: a long
/// one would be read as the other and every check of it fail. Every name here is the client's, written as it writes it.
/// </summary>
public static class Cc30SlotWire
{
    // Requests: GSS:316-334, after its own renaming (GSS:746).
    public const string Join = "jg";
    public const string NormalSpin = "ng";
    public const string FreeSpin = "fg";
    public const string FreeSpinOption = "fo";
    public const string MiniGame = "mg";

    /// <summary>A respin, its body empty (GSS:319, 998-1006; slotlib SL:7726-7734): docs/HOP-DONG-SLOT-CC30-RESPIN.md §1.2.</summary>
    public const string Respin = "rg";

    /// <summary>The panic's catch-up (GSS:608-619, 696-708): answered with the newest step as <see cref="StatePushed"/>.</summary>
    public const string LatestState = "glt";

    // Trial play (docs/HOP-DONG-SLOT-CC30.md §12): the client's sixth trial session on, its first five being the recorded ones it
    // plays back itself (GSS:484-521). Requests: GSS:325-333, sent as the paid ones are (GSS:461-559), answered as StateUpdated.
    public const string TrialSpin = "ngt";
    public const string TrialFreeSpinOption = "fot";
    public const string TrialFreeSpin = "fgt";
    public const string TrialMiniGame = "mgt";
    public const string TrialRespin = "rgt";

    /// <summary>Leaving trial play (GSS:571-576): answered <see cref="TrialLeft"/> (GSS:825, 963-967). The client waits for nothing (GSS:252-258, 752).</summary>
    public const string TrialLeave = "lgt";

    public const string TrialLeft = "lgtr";

    /// <summary><see cref="TrialLeft"/>'s <c>status</c>: "0" is "left" (GSS:964-966).</summary>
    public const string TrialLeftKey = "status";

    public const string TrialLeftDone = "0";

    // A trial step's frame is the step's frame as a paid one's, and these keys, as the recorded frames carry them (TDATA). The
    // client reads isTrialMode (GSS:901), trialJpl and trialJplWin (TutorialMgr.ts:421-457) by these names, and nothing of wallet,
    // bt or rt: it keeps the trial wallet itself (DataStore.ts:75-77; SlotGameWriter.ts:557-561).
    public const string TrialModeKey = "isTrialMode";
    public const string TrialWalletKey = "wallet";
    public const string TrialPoolsKey = "trialJpl";
    public const string TrialPoolWonKey = "trialJplWin";
    public const string ReceivedAtKey = "bt";
    public const string RepliedAtKey = "rt";

    // The keys of a request (MsgSendMapping, MKM:472-502).
    public const string BetIdKey = "bId";
    public const string OptionKey = "opt";
    public const string CellKey = "cOp";

    // Messages (GN:388-394; GSS:387-394): the long names, which both stacks of the family read (slotlib reads jud only).
    public const string JoinResult = "client-join-game-result";
    public const string StateUpdated = "state-updated";
    public const string StatePushed = "state-pushed";
    public const string Error = "error-pushed";

    /// <summary>A jackpot's new amounts, on its channel: r011 reads it as <c>jackpot-updated</c> (GSS:387-394), slotlib reads it as itself.</summary>
    public const string JackpotUpdated = "jud";

    // Error codes (GSS:850-865; DIR:584-640).
    /// <summary>Not enough money: a dialog, and the client plays on.</summary>
    public const string NotEnoughMoney = "0001";

    /// <summary>No play session: the client leaves the game.</summary>
    public const string NoSession = "0007";

    /// <summary>No free spin option to choose: the client leaves the game.</summary>
    public const string NoFreeSpinOption = "0014";

    /// <summary>The group is under maintenance: the client leaves the game. What a closed switch says.</summary>
    public const string Maintenance = "0029";

    /// <summary>
    /// No respin to play (slotlib's ERROR_NO_RESPIN, SL:603): Frankenstein's client tells "data out of step" and leaves (SL:9005-9008);
    /// r011's reads it as any other code, a system error, and leaves alike (GSS:856-861).
    /// </summary>
    public const string NoRespin = "0036";

    /// <summary>Any other code is "a system error" to the client, which leaves the game (GSS:856-861).</summary>
    public const string SystemError = "9999";

    /// <summary>The client's yes and no (<c>isF</c>, <c>isT</c>: MKM:170-177).</summary>
    public const string Yes = "T";

    public const string No = "F";

    /// <summary>The thresholds of the big wins, in total bets (<c>bwc</c>, the recorded frames' "10,20,30"): BIG, MEGA, SUPER (CustomEnum.ts:162-164).</summary>
    public const string BigWinConfig = "10,20,30";

    /// <summary>The channel of a version's jackpots (<c>gCN</c>): the client opens it as <c>/p-…</c> (GSS:872).</summary>
    public static string JackpotChannel(string serviceId) => "presence-" + serviceId + "-jackpot";
}
