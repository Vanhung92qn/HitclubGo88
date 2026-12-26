using System.Globalization;

namespace Games.LoDe;

/// <summary>What one two-digit number stands to cost the house on a draw's tickets.</summary>
/// <param name="Number">Two digits, "00" to "99".</param>
/// <param name="Staked">What the Đề Đặc Biệt tickets staked on it.</param>
/// <param name="PaysIfSpecial">
/// What the tickets that look at the special prize's last two digits and nothing else — đầu, đuôi, đề đặc biệt — get back if
/// the special ends in it: exactly what the draw's settlement would pay them.
/// </param>
/// <param name="LoStaked">What the Lô 2 số tickets staked on it.</param>
/// <param name="LoPaysPerMatch">What those tickets get back for each match of it ("nháy"); a special ending in it is one.</param>
public readonly record struct NumberExposure(string Number, long Staked, long PaysIfSpecial, long LoStaked, long LoPaysPerMatch);

/// <summary>A number of the 3 càng tickets: what they staked on it, and what they get back if the special ends in it.</summary>
public readonly record struct TripleExposure(string Number, long Staked, long PaysIfSpecial);

/// <summary>How many tickets of a kind a draw has, and what they cost.</summary>
public readonly record struct KindExposure(BetKind Kind, int Tickets, long Cost);

/// <param name="Numbers">The two-digit numbers some ticket stakes on or pays on, ascending: a number not listed is all zero.</param>
/// <param name="Triples">The 3 càng numbers, the most paid first.</param>
/// <param name="Kinds">Every kind the draw has tickets of, in kind order.</param>
/// <param name="SpecialCost">What the đầu, đuôi and đề đặc biệt tickets cost: if the special ends in a number, the house keeps this less its <see cref="NumberExposure.PaysIfSpecial"/>.</param>
/// <param name="TripleCost">What the 3 càng tickets cost.</param>
public sealed record DrawExposure(
    IReadOnlyList<NumberExposure> Numbers,
    IReadOnlyList<TripleExposure> Triples,
    IReadOnlyList<KindExposure> Kinds,
    int Tickets,
    long Cost,
    long SpecialCost,
    long TripleCost);

/// <summary>
/// A draw's tickets number by number, whatever its sheet (docs/cong/go88/HOP-DONG-LO-DE.md §7.1): the admin's map of a Siêu Tốc
/// MD5 draw (2303), to set the next draw's special prize by. The kinds that look at the special prize and at nothing else — đầu, đuôi and
/// đề đặc biệt at its last two digits, 3 càng at its last three — are settled (<see cref="Settlement.SettleOne"/>) on a sheet
/// whose special ends in each number, so what they pay is what the draw would pay them. The Lô 2 số tickets are told by what
/// they stake on a number and get back per match of it; every other kind looks at prizes the special does not decide, and is
/// only counted. Pure: no I/O, no clock, no randomness.
/// </summary>
public static class Exposure
{
    public static DrawExposure Of(SheetLayout layout, IReadOnlyList<Ticket> tickets)
    {
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentNullException.ThrowIfNull(tickets);
        var special = tickets.Where(ticket => OnlyTheSpecial(ticket.Kind, layout)).ToList();
        var two = special.Where(ticket => BetKinds.DigitsOf(ticket.Kind) <= 2).ToList();
        var three = special.Where(ticket => BetKinds.DigitsOf(ticket.Kind) == 3).ToList();

        var numbers = new List<NumberExposure>();
        for (var value = 0; value < 100; value++)
        {
            var number = value.ToString("D2", CultureInfo.InvariantCulture);
            var sheet = EndingIn(layout, number);
            long pays = 0;
            foreach (var ticket in two)
            {
                pays = checked(pays + Settlement.SettleOne(sheet, ticket).Returned);
            }

            long staked = 0;
            long loStaked = 0;
            long loPaysPerMatch = 0;
            foreach (var ticket in tickets.Where(ticket => ticket.Numbers.Contains(number, StringComparer.Ordinal)))
            {
                if (ticket.Kind == BetKind.Special2)
                {
                    staked = checked(staked + (ticket.UnitStake * ticket.Price.PayCount));
                }
                else if (ticket.Kind == BetKind.AnyPrize2)
                {
                    loStaked = checked(loStaked + (ticket.UnitStake * ticket.Price.PayCount));
                    loPaysPerMatch = checked(loPaysPerMatch + Settlement.Returned(ticket, 1));
                }
            }

            if (staked != 0 || pays != 0 || loStaked != 0)
            {
                numbers.Add(new NumberExposure(number, staked, pays, loStaked, loPaysPerMatch));
            }
        }

        var triples = new List<TripleExposure>();
        foreach (var number in three.SelectMany(ticket => ticket.Numbers).Distinct(StringComparer.Ordinal))
        {
            var sheet = EndingIn(layout, number);
            long pays = 0;
            long staked = 0;
            foreach (var ticket in three)
            {
                pays = checked(pays + Settlement.SettleOne(sheet, ticket).Returned);
                if (ticket.Numbers.Contains(number, StringComparer.Ordinal))
                {
                    staked = checked(staked + (ticket.UnitStake * ticket.Price.PayCount));
                }
            }

            triples.Add(new TripleExposure(number, staked, pays));
        }

        return new DrawExposure(
            numbers,
            [.. triples.OrderByDescending(triple => triple.PaysIfSpecial).ThenBy(triple => triple.Number, StringComparer.Ordinal)],
            [.. tickets.GroupBy(ticket => ticket.Kind).OrderBy(kind => kind.Key)
                .Select(kind => new KindExposure(kind.Key, kind.Count(), kind.Aggregate(0L, (sum, ticket) => checked(sum + ticket.Cost))))],
            tickets.Count,
            tickets.Aggregate(0L, (sum, ticket) => checked(sum + ticket.Cost)),
            two.Aggregate(0L, (sum, ticket) => checked(sum + ticket.Cost)),
            three.Aggregate(0L, (sum, ticket) => checked(sum + ticket.Cost)));
    }

    /// <summary>Whether <paramref name="kind"/> looks at the special prize of a <paramref name="layout"/> sheet and at no other prize.</summary>
    public static bool OnlyTheSpecial(BetKind kind, SheetLayout layout)
    {
        ArgumentNullException.ThrowIfNull(layout);
        var looked = layout.Tiers.Where(tier => BetKinds.Covers(kind, layout, tier)).ToList();
        return looked.Count > 0 && looked.All(tier => tier.Prize == Prize.Special);
    }

    /// <summary>A sheet of zeros whose special prize ends in <paramref name="ending"/>: the special-only kinds read nothing else.</summary>
    private static PrizeSheet EndingIn(SheetLayout layout, string ending)
    {
        var zeros = layout.Tiers.SelectMany(tier => Enumerable.Repeat(new string('0', tier.Digits), tier.Count)).ToList();
        zeros[0] = zeros[0][..^ending.Length] + ending;
        return new PrizeSheet(layout, zeros);
    }
}
