namespace Games.LoDe;

/// <summary>
/// The admin's levers over a drawn game's sheet (Lô Đề Nhanh; docs/THIET-KE-LO-DE.md §11), pure: whether the auto-lose lever
/// strikes a draw, the sheet it lays when it does — the one the house keeps most on of <c>candidates</c> sheets drawn as any
/// draw is, so that it looks as a drawn one does —, and a set result's sheet when only its special prize is set. The draws come
/// from the source handed in: no randomness, clock or I/O of its own.
/// </summary>
public static class AutoLose
{
    /// <summary>
    /// Whether the lever at <paramref name="percent"/> (game.result_control.auto_lose_percent, 0–100) strikes, for a roll in
    /// [0, 100): never at 0 or below, always at 100, else for <paramref name="percent"/> rolls in a hundred — the platform's
    /// meaning, as Rồng Hổ's and Bầu Cua's.
    /// </summary>
    public static bool Strikes(int percent, int roll) => percent > 0 && (percent >= 100 || roll < percent);

    /// <summary>
    /// Of <paramref name="candidates"/> sheets of <paramref name="layout"/> drawn from <paramref name="source"/>, the first with the
    /// most house net on <paramref name="tickets"/> (Settlement: the tickets in ascending id): no candidate keeps the house more.
    /// </summary>
    public static PrizeSheet Worst(SheetLayout layout, IReadOnlyList<Ticket> tickets, int candidates, IRandomSource source)
    {
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentNullException.ThrowIfNull(tickets);
        ArgumentNullException.ThrowIfNull(source);
        ArgumentOutOfRangeException.ThrowIfLessThan(candidates, 1);
        PrizeSheet? worst = null;
        var most = long.MinValue;
        for (var i = 0; i < candidates; i++)
        {
            var sheet = PrizeSheet.Draw(layout, source);
            var net = Settlement.Settle(sheet, tickets).HouseNet;
            if (net > most)
            {
                worst = sheet;
                most = net;
            }
        }

        return worst!;
    }

    /// <summary>A sheet of <paramref name="layout"/> with <paramref name="special"/> as its special prize, every other number drawn from <paramref name="source"/>.</summary>
    public static PrizeSheet WithSpecial(SheetLayout layout, string special, IRandomSource source)
    {
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentNullException.ThrowIfNull(special);
        ArgumentNullException.ThrowIfNull(source);
        var drawn = PrizeSheet.Draw(layout, source);
        return new PrizeSheet(layout, [special, .. drawn.Numbers.Skip(1)]);
    }
}
