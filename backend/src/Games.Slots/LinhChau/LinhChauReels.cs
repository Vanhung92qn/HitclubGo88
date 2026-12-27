using static Games.Slots.LinhChau.LinhChauSymbols;

namespace Games.Slots.LinhChau;

/// <summary>
/// What Linh Châu Ất Tỵ's reels hold and how often, and the Linh Châu pearl's own draws — the multipliers and the free round it
/// lights (docs/cong/go88/THIET-KE-SLOT-LINH-CHAU.md). The client holds no reel strip of its own: it draws whatever grid the
/// server sends (T565/NormalGameWriter9848.js reads <c>matrix</c> cell by cell), so every weight here is the server's to choose.
/// They are chosen for a return of 95 % with the jackpot, at every bet level (<c>LinhChauRtpTests</c>).
/// <para>
/// All five reels draw the same bag, cell by cell. A FREE spin's reels 2, 3 and 4 add the money tree to theirs and no other reel
/// ever holds it: the client's <c>SYMBOL_NAME_LIST_FREE</c> (T565/Config9848.js:103-109) is <c>SYMBOL_NAME_LIST</c> with "JP"
/// added on those three alone, and the rule page says so too (9848_Info_4.png).
/// </para>
/// </summary>
public static class LinhChauReels
{
    /// <summary>Reels 2, 3 and 4, by index: the three the money tree falls on, and only in a free spin.</summary>
    public static bool IsJackpotReel(int reel) => reel is 1 or 2 or 3;

    /// <summary>
    /// One cell of any reel of a paid spin, and of reel 1 or reel 5 of a free spin. The weights descend with the pays, the
    /// Wild rarest of all but the top symbol.
    /// </summary>
    public static readonly WeightedSymbols Reel = new(
        (Ingot, 600),
        (Sceptre, 800),
        (Charm, 1_000),
        (Firecracker, 1_200),
        (Envelope, 1_600),
        (Knot, 1_600),
        (Melon, 2_200),
        (Tangerine, 2_200),
        (Wild, 500));

    /// <summary>
    /// One cell of reel 2, 3 or 4 of a FREE spin: the same bag with the money tree added. Its weight is what makes three trees
    /// land once in 11,081 free spins, which with the free round's own rate is one pop in about 101,900 paid spins a bet level
    /// (<c>LinhChauRtpTests.JackpotPopsAboutOnceInAHundredThousandSpins</c>).
    /// </summary>
    public static readonly WeightedSymbols FreeMiddle = new(
        (Ingot, 600),
        (Sceptre, 800),
        (Charm, 1_000),
        (Firecracker, 1_200),
        (Envelope, 1_600),
        (Knot, 1_600),
        (Melon, 2_200),
        (Tangerine, 2_200),
        (Wild, 500),
        (Jackpot, 123));

    /// <summary>The bag a reel draws from: <paramref name="free"/> says whether this is a free spin.</summary>
    public static WeightedSymbols BagOf(int reel, bool free) => free && IsJackpotReel(reel) ? FreeMiddle : Reel;

    /// <summary>
    /// The cells of a spin, by reel, row 0 at the top: <c>cells[(reel * Rows) + row]</c>. Every cell is its own draw; no reel
    /// strip, no window sliding over one.
    /// </summary>
    public static short[] Draw(IRandomSource random, bool free)
    {
        ArgumentNullException.ThrowIfNull(random);
        var cells = new short[Cells];
        for (var reel = 0; reel < Reels; reel++)
        {
            var bag = BagOf(reel, free);
            for (var row = 0; row < Rows; row++)
            {
                cells[(reel * Rows) + row] = bag.Draw(random);
            }
        }

        return cells;
    }

    /// <summary>
    /// An operator's free spin that pops the jackpot: a free draw with a money tree laid on one row of each of reels 2, 3 and 4,
    /// which is three of them and so the pop (9848_Info_4.png "Trúng 3 biểu tượng JACKPOT sẽ thắng JACKPOT").
    /// </summary>
    public static short[] DrawJackpot(IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(random);
        var cells = Draw(random, free: true);
        for (var reel = 0; reel < Reels; reel++)
        {
            if (IsJackpotReel(reel))
            {
                cells[(reel * Rows) + random.NextBelow(Rows)] = Jackpot;
            }
        }

        return cells;
    }
}
