namespace Games.Volta;

/// <summary>
/// The two gates of every Volta version, as the live money layer stores them (<c>game.live_bet.gate</c>): the home team and the away team.
/// There is no draw, no handicap, no total — the pages show two buttons (313 <c>homeBet</c>/<c>awayBet</c>, r006/VoltaPopup.ts:1084-1090;
/// 325 the two team views, r008/JVoltaTeamView.ts:140-145), and the provider's game is decided by one golden goal.
/// </summary>
public enum VoltaGate : short
{
    Home = 1,
    Away = 2,
}

/// <summary>The gates by the names the pages and the provider give them.</summary>
public static class VoltaGates
{
    /// <summary>Both gates, home first.</summary>
    public static IReadOnlyList<VoltaGate> All { get; } = [VoltaGate.Home, VoltaGate.Away];

    /// <summary>The gate as the money layer stores it.</summary>
    public static short IdOf(VoltaGate gate) => (short)gate;

    /// <summary>The gate a stored id names, if any.</summary>
    public static bool TryGateOfId(short id, out VoltaGate gate)
    {
        gate = (VoltaGate)id;
        return id is (short)VoltaGate.Home or (short)VoltaGate.Away;
    }

    /// <summary>
    /// The gate's letter: the 325 bet command's <c>o</c> and its answer's <c>outcome</c> (<c>"h"</c> / <c>"a"</c>,
    /// r003/JVoltaEventSocket.ts:88-96, r004/JVoltaBettingView.ts:196-198), and the last letter of the provider's selection id
    /// (<c>"406203h"</c>, <see cref="VoltaSelections"/>).
    /// </summary>
    public static char LetterOf(VoltaGate gate) => gate switch
    {
        VoltaGate.Home => 'h',
        VoltaGate.Away => 'a',
        _ => throw new ArgumentOutOfRangeException(nameof(gate), gate, "A Volta gate is Home or Away."),
    };

    /// <summary>The gate a letter names — exactly <c>"h"</c> or <c>"a"</c>, nothing else.</summary>
    public static bool TryGateOfLetter(string? letter, out VoltaGate gate)
    {
        switch (letter)
        {
            case "h":
                gate = VoltaGate.Home;
                return true;
            case "a":
                gate = VoltaGate.Away;
                return true;
            default:
                gate = default;
                return false;
        }
    }

    /// <summary>
    /// The gate's name in English: the 325 HTTP bet's <c>selection</c> (r008/JVoltaTeamView.ts:125-129, prefab <c>'Home'</c>/<c>'Away'</c>),
    /// its bet history's <c>selectionName</c> and jackpot history's <c>selection</c>, and the 313 bet history's <c>oddsName</c>
    /// (r007/VoltaHistoryItemView.ts:65-85).
    /// </summary>
    public static string NameOf(VoltaGate gate) => gate switch
    {
        VoltaGate.Home => "Home",
        VoltaGate.Away => "Away",
        _ => throw new ArgumentOutOfRangeException(nameof(gate), gate, "A Volta gate is Home or Away."),
    };

    /// <summary>The gate an English name names — exactly <c>"Home"</c> or <c>"Away"</c>.</summary>
    public static bool TryGateOfName(string? name, out VoltaGate gate)
    {
        switch (name)
        {
            case "Home":
                gate = VoltaGate.Home;
                return true;
            case "Away":
                gate = VoltaGate.Away;
                return true;
            default:
                gate = default;
                return false;
        }
    }

    /// <summary>The gate in the player's words, as the 313 bet slip titles it (prefab <c>homeTitle</c> / <c>awayTitle</c>, scene #348).</summary>
    public static string WordsOf(VoltaGate gate) => gate switch
    {
        VoltaGate.Home => "Đội nhà",
        VoltaGate.Away => "Đội khách",
        _ => throw new ArgumentOutOfRangeException(nameof(gate), gate, "A Volta gate is Home or Away."),
    };
}
