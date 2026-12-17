namespace Platform.GameHost.Games.Catte;

/// <summary>
/// The words a Catte player reads when a move is refused (<c>[5,{cmd:1,mgs}]</c>, to the sender alone; docs/cong/go88/HOP-DONG-CATTE.md
/// §10). The client has no sentence of its own for a refusal (no <c>mgs</c> in CatteController.ts) and greys its buttons before most of
/// them (CC:721-748): these reach a page that sent too late or a client that was changed. The contract defines them.
/// </summary>
internal static class CatteWords
{
    /// <summary>Any card while another seat is to play, or from a seat shut out.</summary>
    public const string NotYourTurn = "Chưa tới lượt bạn!";

    /// <summary>A card face up after the lead of rounds 1 to 4 that does not beat the highest: of the suit led and above it.</summary>
    public const string MustBeat = "Phải đánh cùng chất và lớn hơn!";

    /// <summary>A card face down ("thiệp") to lead a round.</summary>
    public const string NoFoldToLead = "Không được thiệp khi đi đầu!";

    /// <summary>A card face down in round 5 ("trưng"): every card of it goes face up.</summary>
    public const string NoFoldInShowRound = "Vòng trưng không được thiệp!";

    /// <summary>A card the seat does not hold, a body that names no one card, a command of no move.</summary>
    public const string BadCard = "Lá bài không hợp lệ!";

    /// <summary>Anything once the round is over.</summary>
    public const string RoundOver = "Ván đã kết thúc!";
}
