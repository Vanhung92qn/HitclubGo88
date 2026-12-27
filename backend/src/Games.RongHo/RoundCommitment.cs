namespace Games.RongHo;

/// <summary>
/// What a version publishes before it takes a bet, when it has one: the hash shown on the table, and the two halves that
/// open it. The Dual bundle (507) has none — its client shows no MD5 — so a round carries it or does not
/// (<see cref="Ktek.RongHoKtekCommitment"/>, which is the only thing that builds one).
/// </summary>
/// <param name="Key">The secret half: 37 characters, on the wire only with the result.</param>
/// <param name="KeyIndex">Where the result goes into the key (the client's <c>keyI</c>).</param>
/// <param name="Md5">The hash the table shows, as it was published — never recomputed from the cards a forced close laid.</param>
public readonly record struct RoundCommitment(string Key, int KeyIndex, string Md5);
