using Platform.Protocol.Cc30;

namespace Platform.Protocol.Baccarat.Classic;

/// <summary>
/// Baccarat Classic's names on the cc30 socket (docs/cong/go88/HOP-DONG-BACCARAT-3997.md §1, §3, §6): its service id, the
/// long-key dialect it shares with the other crowded Ktek tables (<see cref="KtekTableWire"/>), and the codes and limits its
/// own bundle declares. Cited from <c>Client/hitclub/assets/</c>: CFG = subgames/ktek_rng_3997/scripts/T345/Config3997.js,
/// CFGB = subgames/ktek_rng_3997/scripts/T128/ConfigBacarat.js, GS = scripts/T181/BTGameState.js,
/// GSB = scripts/T129/GameStateBacarat.js.
/// </summary>
public static class BaccaratClassicWire
{
    /// <summary>The service id every request names and every message carries as <c>sid</c> (CFG:52 <c>gameID</c>).</summary>
    public const string ServiceId = "3997";

    /// <summary>What the REST history calls the game (PopupHistoryBacarat.js:117: "ktrng_" + GAME_ID).</summary>
    public const string HistoryGameKey = "ktrng_" + ServiceId;

    /// <summary>The one table: this bundle has no table lobby, so there is exactly one and every socket sits at it.</summary>
    public static string TableId { get; } = KtekTableWire.TableId(ServiceId, 1);

    /// <summary>🔴 Six, not Kim Tài's seven (CFGB:42 <c>MAX_SEAT</c>): a guest past them stands.</summary>
    public const int SeatCount = 6;

    /// <summary>The five gates of this bundle, 1 to 5 (<see cref="BaccaratClassicGates"/>; CFG:145-168).</summary>
    public const int GateCount = 5;

    /// <summary>The unit a gate's return is counted in: 10,000 = the stake once (as Games.Baccarat.Paytable.Unit).</summary>
    public const int RateUnit = 10_000;

    // The dialect's names, under the names this game's code uses.
    public const string JoinGame = KtekTableWire.JoinGame;
    public const string LatestState = KtekTableWire.LatestState;
    public const string Bet = KtekTableWire.Bet;
    public const string LeaveTable = KtekTableWire.LeaveTable;
    public const string SendChat = KtekTableWire.SendChat;
    public const string ReadChat = KtekTableWire.ReadChat;
    public const string JoinGameResult = KtekTableWire.JoinGameResult;
    public const string JoinGameDenied = KtekTableWire.JoinGameDenied;
    public const string LeaveGameResult = KtekTableWire.LeaveGameResult;
    public const string StateUpdated = KtekTableWire.StateUpdated;
    public const string MultiState = KtekTableWire.MultiState;
    public const string Error = KtekTableWire.Error;
    public const string ChatMessage = KtekTableWire.ChatMessage;
    public const string ChatHistory = KtekTableWire.ChatHistory;
    public const string SystemChat = KtekTableWire.SystemChat;
    public const string Private = Cc30Wire.Private;
    public const string Presence = Cc30Wire.Presence;

    /// <summary>The room's channel, opened on the join (GS:635; <c>isLobbyMode()</c> false, so no "-lobby" tail).</summary>
    public static string RoomChannel { get; } = KtekTableWire.RoomChannel(ServiceId);

    /// <summary>Opened beside the table's, and left with it (GS:694).</summary>
    public static string NotifyChannel { get; } = KtekTableWire.NotifyChannel(ServiceId);

    /// <summary>The table's channel (GS:692): its state and its chat go there.</summary>
    public static string TableChannel { get; } = KtekTableWire.TableChannel(TableId);

    /// <summary>That channel as the client opens it: /p-&lt;table id&gt;.</summary>
    public static string TableNamespace { get; } = Cc30Wire.NamespaceOf(TableChannel);

    // The codes the client acts on.

    /// <summary>A bet was not taken: the client gives the chips back to the hand that threw them (contract §6.5).</summary>
    public const string BettingActionFailed = Cc30Wire.BettingActionFailed;

    /// <summary>
    /// The other codes that give a bet's chips back. They are the former operator's wallet refusals; this server uses
    /// <see cref="BettingActionFailed"/> for every refusal, and keeps these named so a reader knows they are not ours.
    /// </summary>
    public static readonly IReadOnlySet<string> BetRefusalCodes =
        new HashSet<string>(StringComparer.Ordinal) { BettingActionFailed, "W2001", "W2004", "W2005", "W2008", "W2408", "W2500", "W29999" };

    /// <summary>Maintenance: the client shows the notice and leaves.</summary>
    public const string ServerMaintain = Cc30Wire.ServerMaintain;

    /// <summary>The login went elsewhere, or ended.</summary>
    public const string LoginGone = Cc30Wire.LoginGone;

    /// <summary>Kicked: the client clears its state on this code (GS:647-650).</summary>
    public const string KickedPanic = "0100";

    // Chat (CFGB; contract §6.6).
    public const string ChatServiceId = Cc30Wire.ChatServiceId;
    public const string ChatIdSeparator = Cc30Wire.ChatIdSeparator;
    public const string EmotionPrefix = Cc30Wire.EmotionPrefix;

    /// <summary>🔴 Twelve, not the thirty of the Sunwin bundles (CFG:302 <c>TOTAL_SMILEY</c>).</summary>
    public const int TotalEmotions = 12;

    /// <summary>How many lines a page that comes back is given (GS:605-617 <c>numberRecord</c>).</summary>
    public const int ChatHistoryKept = 40;

    /// <summary>
    /// The wallet its own client asks for before it lets a line be typed (BTBaseConfig.js:108 <c>LIMIT_CHAT_MONEY</c>, which
    /// neither Config3997 nor ConfigBacarat overrides; ChatPopup3997.js:440-447): 20,000, not the 50,000 of the Sicbo Dragon
    /// bundle. A socket under it is not its client.
    /// </summary>
    public const long ChatLeastBalance = 20_000;

    /// <summary>The client waits this long between its own lines; the table holds writers to it too.</summary>
    public static readonly TimeSpan ChatEvery = TimeSpan.FromSeconds(2);
}

/// <summary>
/// 🔴 The gate numbers of this bundle are NOT the family's (contract §4). The family keeps <c>Games.Baccarat.Gate</c>
/// — 1 Player, 2 Banker, 3 Tie, 4 PlayerPair, 5 BankerPair — because the Live and LongBao versions store those numbers in
/// <c>game.live_bet.gate</c>; 3997 numbers its boxes by where they sit on its felt
/// (CFG:145-152 <c>MAP_BET_BOX</c>: 1 condoi, 2 con, 3 hoa, 4 cai, 5 caidoi; 6 is the dealer's box and takes no bet).
/// One table translates both ways, and nothing else in the version is allowed to know the other numbering.
/// </summary>
public static class BaccaratClassicGates
{
    /// <summary>The dealer's box: drawn, never bet on (CFG:168 <c>BOX_DEALER_ID</c>).</summary>
    public const int DealerBox = 6;

    // Indexed by the wire's gate id; index 0 is unused.
    private static readonly int[] FamilyOfWire = [0, 4, 1, 3, 2, 5];

    // Indexed by the family's gate id; index 0 is unused.
    private static readonly int[] WireOfFamily = [0, 2, 4, 3, 1, 5];

    /// <summary>The wire gate ids in order, 1 to 5: what <c>mxa</c>, <c>gr</c> and <c>tbds</c> are written by.</summary>
    public static ReadOnlySpan<int> WireGates => [1, 2, 3, 4, 5];

    /// <summary>The family's gate a wire gate means; 0 for one this bundle does not bet (the dealer's box) or no gate at all.</summary>
    public static int FamilyOf(int wireGate) =>
        wireGate >= 1 && wireGate <= BaccaratClassicWire.GateCount ? FamilyOfWire[wireGate] : 0;

    /// <summary>The wire gate a family gate is drawn in; 0 for a number that is no gate.</summary>
    public static int WireOf(int familyGate) =>
        familyGate >= 1 && familyGate <= BaccaratClassicWire.GateCount ? WireOfFamily[familyGate] : 0;

    /// <summary>A map keyed by the family's gates, read as the wire's; a key that is no gate throws.</summary>
    public static IReadOnlyDictionary<int, long> ToWire(IReadOnlyDictionary<int, long> familyGates)
    {
        ArgumentNullException.ThrowIfNull(familyGates);
        var wire = new Dictionary<int, long>(familyGates.Count);
        foreach (var (gate, amount) in familyGates)
        {
            var id = WireOf(gate);
            if (id == 0)
            {
                throw new ArgumentOutOfRangeException(nameof(familyGates), gate, "No gate of Baccarat has this number.");
            }

            wire[id] = amount;
        }

        return wire;
    }

    /// <summary>A list in the family's gate order read as a list in the wire's: item i is wire gate i + 1.</summary>
    public static IReadOnlyList<T> ToWireOrder<T>(IReadOnlyList<T> byFamilyGate)
    {
        ArgumentNullException.ThrowIfNull(byFamilyGate);
        if (byFamilyGate.Count != BaccaratClassicWire.GateCount)
        {
            throw new ArgumentOutOfRangeException(nameof(byFamilyGate), byFamilyGate.Count, "A gate list holds one item per gate.");
        }

        var wire = new T[BaccaratClassicWire.GateCount];
        for (var id = 1; id <= BaccaratClassicWire.GateCount; id++)
        {
            wire[id - 1] = byFamilyGate[FamilyOf(id) - 1];
        }

        return wire;
    }
}
