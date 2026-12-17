namespace Platform.GameHost.Games.CaoRua;

/// <summary>
/// The words a Cào Rùa player reads when a command is refused (<c>[5,{cmd:1,mgs}]</c>, to the sender alone; docs/cong/go88/HOP-DONG-CAO-RUA.md
/// §7.2). The page has no sentence of its own for a refusal, and its cards only send codes of its own hand (BCC:616-639, :494-500): these
/// reach a client that was changed. The contract asks for a refusal; the words are Catte's for a bad card.
/// </summary>
internal static class CaoRuaWords
{
    /// <summary>A 1504 whose <c>cs</c> is not an array of whole numbers, names a card the seat was not dealt or more than three codes; a command of no move.</summary>
    public const string BadCards = "Lá bài không hợp lệ!";

    /// <summary>Anything once the round is over.</summary>
    public const string RoundOver = "Ván đã kết thúc!";
}
