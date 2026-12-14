namespace Games.MauBinh;

/// <summary>
/// The rules a round of Mậu Binh is settled under, where the versions differ: what a row scores (<see cref="Mark"/>), what it
/// wins, what a fouled hand is and what it pays, and what a scoop takes. Everything else is the family's — the deal, how two rows
/// of one score are told apart (<see cref="RowContest"/>), the Mậu Binh and their payouts (<see cref="Naturals"/>). A round is started with
/// them (<see cref="Round.Start"/>), carries them to its end, its record keeps them (<see cref="RoundTranscript"/>), and the
/// server's own layout and every bot's are made under them — so a round is never laid out by one version's idea of a foul and
/// paid by another's. The versions are in their folders (FlatScoops/FlatScoopsRules.cs); this level names none.
/// </summary>
public interface IMauBinhRules
{
    /// <summary>
    /// A row's score under this version: the client's score (<see cref="RowMark.Of(IReadOnlyList{Card})"/>, its bands), except
    /// where the version's help image orders rows otherwise. Who wins a row (<see cref="RowContest"/>), what it wins
    /// (<see cref="RowMultiplier"/>), what is sound (<see cref="IsFouled"/>) and every layout the server or a bot makes all read
    /// this one score, so no two of them ever order rows apart.
    /// </summary>
    /// <param name="row">Three or five cards.</param>
    int Mark(ReadOnlySpan<Card> row);

    /// <summary>
    /// How many chi a row wins when it wins its row: the winner takes the multiplier of its OWN row, by the row's score under
    /// this version (<see cref="Mark"/>) and its place.
    /// </summary>
    int RowMultiplier(int mark, RowPosition position);

    /// <summary>
    /// "Binh Lủng": the rows are out of order — judged exactly as the version's client judges it while the player arranges, so the
    /// screen never calls sound a hand the server pays as fouled, or the other way round.
    /// </summary>
    bool IsFouled(Arrangement arrangement);

    /// <summary>
    /// "Sập Hầm": what a compared seat that lost all three rows to one other pays it on top of the rows.
    /// </summary>
    /// <param name="rowsLost">The chi it lost to that seat by the three rows, each row's multiplier included: positive.</param>
    int ScoopChi(int rowsLost);

    /// <summary>
    /// "Sập Làng": what each seat pays, on top of its "Sập Hầm", to a seat that scooped every seat it was compared with
    /// (<see cref="Settlement.ScoopAllMinimumOpponents"/> at least).
    /// </summary>
    /// <param name="rowsLost">The chi the seat lost to the scooper by the three rows, each row's multiplier included: positive.</param>
    int ScoopAllChi(int rowsLost);

    /// <summary>"Binh Lủng": what a fouled hand pays a compared seat.</summary>
    /// <param name="rowsWorth">That seat's three multipliers summed (<see cref="RowMultiplier"/> of each of its rows): 3 without a bonus.</param>
    int FouledChi(int rowsWorth);

    /// <summary>
    /// The most one seat can lose to one other in a round, in chi, whatever is dealt and laid out: the hold of a seat is this
    /// many stakes for each other seat dealt in (<see cref="Settlement.MaximumLoss"/>), and a settlement past it is refused.
    /// </summary>
    int MaximumChiPerOpponent { get; }
}
