namespace Games.TaiXiu.Md5;

/// <summary>
/// Everything a Tài Xỉu MD5 round's result is, drawn when the round OPENS: the client is shown <see cref="Md5"/> with the
/// round's start (2005, TaiXiuMd5Controller.ts:766-779) before it takes a bet, and <see cref="ResultString"/> with the
/// result (2006, :780-804). Nothing is drawn after the open, so nothing can be chosen after the bets are seen by anybody
/// but an admin lever — and a lever that steers the dice at the close leaves <see cref="Md5"/> bound to these
/// (<see cref="Md5Commitment"/>).
/// </summary>
public sealed record Md5RoundDraw
{
    public Md5RoundDraw(long sid, Dice dice, string key)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(sid);
        Sid = sid;
        Dice = dice;
        Key = Md5Commitment.IsKey(key) ? key : throw new ArgumentException($"A key is {Md5Commitment.KeyLength} characters of the key alphabet.", nameof(key));
    }

    /// <summary>The round's session, the head of the string ("#" + sid).</summary>
    public long Sid { get; }

    /// <summary>The dice drawn at the open: the result unless an admin lever steers it at the close.</summary>
    public Dice Dice { get; }

    /// <summary>The secret tail of the string: never on the wire before the result.</summary>
    public string Key { get; }

    /// <summary>The <c>rs</c> of the dice drawn: what the MD5 was made from.</summary>
    public string ResultString => Md5Commitment.ResultString(Sid, Dice, Key);

    /// <summary>What the client shows before the bets: the MD5 of <see cref="ResultString"/>.</summary>
    public string Md5 => Md5Commitment.Md5Of(ResultString);

    /// <summary>
    /// The <c>rs</c> to send with the result the board shows. For the dice drawn it is <see cref="ResultString"/>; for dice
    /// steered at the close it is a string that no longer hashes to <see cref="Md5"/> — the steer shows, as the owner
    /// accepted. Never anything that would hide it.
    /// </summary>
    public string ResultStringFor(Dice shown) => Md5Commitment.ResultString(Sid, shown, Key);

    /// <summary>Draws a round from <paramref name="random"/>, in order: the three dice (1 to 6 each), then the key.</summary>
    public static Md5RoundDraw Draw(long sid, IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(random);
        var dice = new Dice(1 + random.NextBelow(6), 1 + random.NextBelow(6), 1 + random.NextBelow(6));
        return new Md5RoundDraw(sid, dice, Md5Commitment.DrawKey(random));
    }
}
