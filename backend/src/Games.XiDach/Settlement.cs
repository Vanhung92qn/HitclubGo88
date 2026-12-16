namespace Games.XiDach;

/// <summary>A hand of a round: its player, and which of the player's hands — always 0 at a public table, 0 to 2 at a solo one (middle, left, right).</summary>
public readonly record struct HandKey(long PlayerId, int HandNo)
{
    /// <summary>Hands at a solo table: middle, left, right (Config3966.ts:408-412, handId 0..2).</summary>
    public const int SoloHands = 3;
}

/// <summary>
/// The rules image's paytable (docs/lich-su/HOP-DONG-XI-HOANG-GIA.md §11.4) as money: "one eats N" brings back N times the stake and the stake
/// (Q7, 2026-11-06). Every amount is whole coins; nothing is divided, so nothing is rounded.
/// </summary>
public static class Paytable
{
    /// <summary>What a pair bet brings back when it wins: one eats fifteen, the stake back — 16 times the stake.</summary>
    public const int PairReturnMultiple = 16;

    /// <summary>A main stake's return for its result: three times on a double win, twice on a win, the stake on a tie, nothing lost.</summary>
    public static long MainReturned(long stake, HandResult result)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(stake);
        return result >= HandResult.Tie ? checked(stake * (1 + (int)result)) : 0;
    }

    /// <summary>What a main stake asks on top of itself: the stake again when it loses twice (Q5, Q10) — collected at the settlement.</summary>
    public static long MainExtra(long stake, HandResult result)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(stake);
        return result == HandResult.LoseDouble ? stake : 0;
    }

    /// <summary>A pair bet's return: 16 times the stake when the pair is there, nothing otherwise.</summary>
    public static long PairReturned(long stake, bool pair)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(stake);
        return pair ? checked(stake * PairReturnMultiple) : 0;
    }
}

/// <summary>
/// One hand and what rides on it: its cards, the number of the dealer's cards its result was fixed against (2 for a natural on either
/// side, the dealer's count at its check otherwise), its main stake and its own pair ("Con Đôi") stake.
/// </summary>
public sealed record HandBets(HandKey Key, IReadOnlyList<Card> Cards, int DealerCount, long MainStake, long PlayerPairStake);

/// <summary>
/// A virtual guest's hand at a public table (docs/THIET-KE-XI-HOANG-GIA.md §19, the owner's Q23): real cards of the round's one deck — dealt,
/// drawn and checked by the dealer as any hand — and no money. It stakes nothing, so the round owes it nothing and it owes nothing; its
/// result is only shown. A cross bet on it reads its first two cards, as a cross bet on a player does.
/// </summary>
public sealed record GuestHand(long PlayerId, IReadOnlyList<Card> Cards, int DealerCount)
{
    /// <summary>A guest plays one hand, at a public table: hand 0.</summary>
    public HandKey Key => new(PlayerId, 0);
}

/// <summary>A player's bet on the dealer's pair ("Cái Đôi").</summary>
public sealed record DealerPairBet(long PlayerId, long Stake);

/// <summary>A player's bet on another player's pair ("đánh biên"): on the target's hand 0 — a player's, or a guest's.</summary>
public sealed record CrossBet(long PlayerId, long TargetPlayerId, long Stake);

/// <summary>What a round owes one player: everything it staked, everything that comes back, and what a double loss asks on top.</summary>
public sealed record PlayerSettlement(long PlayerId, long Stake, long Returned, long ExtraDue);

/// <summary>
/// A round's settlement: each player's money, each hand's result — the guests' hands' too, which carry no money — and whether the dealer's
/// first two cards were a pair.
/// </summary>
public sealed record RoundSettlement(
    IReadOnlyList<PlayerSettlement> Players,
    IReadOnlyDictionary<HandKey, HandResult> Results,
    bool DealerPair)
{
    /// <summary>What the house keeps when every extra is collected (negative when it pays more than it took).</summary>
    public long HouseNet => Players.Sum(p => p.Stake + p.ExtraDue - p.Returned);
}

/// <summary>
/// The round's money by the rules, from the cards alone: each hand against the dealer's cards it was fixed against, each pair bet by the
/// first two cards it names. Pure; the store runs it on the cards it stored, inside the settlement's transaction, and the reconciliation
/// runs it again (docs/THIET-KE-XI-HOANG-GIA.md §6, §9). A guest's hand (§19) is a hand without money: it takes a result, is a cross bet's
/// target, and is never anyone's money — a guest that stakes anything, or a player that is a guest too, is refused.
/// </summary>
public static class Settlement
{
    /// <summary>A round without guests: every hand dealt is a player's, with its main stake.</summary>
    public static RoundSettlement Settle(
        IReadOnlyList<Card> dealerCards,
        IReadOnlyList<HandBets> hands,
        IReadOnlyList<DealerPairBet> dealerPairs,
        IReadOnlyList<CrossBet> crosses) =>
        Settle(dealerCards, hands, [], dealerPairs, crosses);

    public static RoundSettlement Settle(
        IReadOnlyList<Card> dealerCards,
        IReadOnlyList<HandBets> hands,
        IReadOnlyList<GuestHand> guests,
        IReadOnlyList<DealerPairBet> dealerPairs,
        IReadOnlyList<CrossBet> crosses)
    {
        ArgumentNullException.ThrowIfNull(dealerCards);
        ArgumentNullException.ThrowIfNull(hands);
        ArgumentNullException.ThrowIfNull(guests);
        ArgumentNullException.ThrowIfNull(dealerPairs);
        ArgumentNullException.ThrowIfNull(crosses);

        var dealer = Hand.Of(dealerCards);
        var opening = Hand.Of([dealerCards[0], dealerCards[1]]);
        if (opening.IsNatural && dealerCards.Count != 2)
        {
            throw new ArgumentException("A dealer's natural ends the round at the deal: it never draws.", nameof(dealerCards));
        }

        var seen = new HashSet<Card>(dealerCards);
        void Deal(IReadOnlyList<Card> cards, HandKey key, int dealerCount, string parameter)
        {
            ArgumentNullException.ThrowIfNull(cards, parameter);
            foreach (var card in cards)
            {
                if (!seen.Add(card))
                {
                    throw new ArgumentException($"Card {card.Code} is dealt twice in the round.", parameter);
                }
            }

            var hand = Hand.Of(cards);
            if (dealerCount < 2 || dealerCount > dealer.Cards.Count || ((hand.IsNatural || opening.IsNatural) && dealerCount != 2))
            {
                throw new ArgumentException($"Hand {key} was fixed against {dealerCount} of the dealer's {dealer.Cards.Count} cards.", parameter);
            }
        }

        var byKey = new Dictionary<HandKey, HandBets>();
        foreach (var bets in hands)
        {
            ArgumentNullException.ThrowIfNull(bets);
            if (!byKey.TryAdd(bets.Key, bets))
            {
                throw new ArgumentException($"Hand {bets.Key} is listed twice.", nameof(hands));
            }

            if (bets.Key.HandNo is < 0 or >= HandKey.SoloHands)
            {
                throw new ArgumentException($"Hand {bets.Key} is not 0 to 2.", nameof(hands));
            }

            if (bets.MainStake <= 0 || bets.PlayerPairStake < 0)
            {
                throw new ArgumentException($"Hand {bets.Key} has a main stake of {bets.MainStake} and a pair stake of {bets.PlayerPairStake}.", nameof(hands));
            }

            Deal(bets.Cards, bets.Key, bets.DealerCount, nameof(hands));
        }

        // A guest is no player: none of its ids holds a hand with money, and none stakes anything below.
        var holders = hands.Select(bets => bets.Key.PlayerId).ToHashSet();
        var byGuest = new Dictionary<long, GuestHand>();
        foreach (var guest in guests)
        {
            ArgumentNullException.ThrowIfNull(guest);
            if (holders.Contains(guest.PlayerId) || !byGuest.TryAdd(guest.PlayerId, guest))
            {
                throw new ArgumentException($"Guest {guest.PlayerId} is listed twice, or holds a hand with money too.", nameof(guests));
            }

            Deal(guest.Cards, guest.Key, guest.DealerCount, nameof(guests));
        }

        var results = new Dictionary<HandKey, HandResult>();
        var players = new Dictionary<long, (long Stake, long Returned, long Extra)>();
        void Add(long player, long stake, long returned, long extra)
        {
            var (s, r, e) = players.GetValueOrDefault(player);
            players[player] = (checked(s + stake), checked(r + returned), checked(e + extra));
        }

        foreach (var bets in hands)
        {
            var hand = Hand.Of(bets.Cards);
            var result = Showdown.Of(hand, Hand.Of(dealerCards.Take(bets.DealerCount).ToArray()));
            results[bets.Key] = result;
            var pair = Showdown.IsPair(bets.Cards);
            Add(
                bets.Key.PlayerId,
                checked(bets.MainStake + bets.PlayerPairStake),
                checked(Paytable.MainReturned(bets.MainStake, result) + Paytable.PairReturned(bets.PlayerPairStake, pair)),
                Paytable.MainExtra(bets.MainStake, result));
        }

        // A guest's result is only shown: no money comes of it.
        foreach (var guest in guests)
        {
            results[guest.Key] = Showdown.Of(Hand.Of(guest.Cards), Hand.Of(dealerCards.Take(guest.DealerCount).ToArray()));
        }

        var dealerPair = Showdown.IsPair(dealerCards);
        foreach (var bet in dealerPairs)
        {
            ArgumentNullException.ThrowIfNull(bet);
            if (bet.Stake <= 0 || !byKey.ContainsKey(new HandKey(bet.PlayerId, 0)))
            {
                throw new ArgumentException($"Player {bet.PlayerId}'s dealer pair bet of {bet.Stake} rides on no main bet of hand 0.", nameof(dealerPairs));
            }

            Add(bet.PlayerId, bet.Stake, Paytable.PairReturned(bet.Stake, dealerPair), 0);
        }

        foreach (var bet in crosses)
        {
            ArgumentNullException.ThrowIfNull(bet);
            if (byGuest.ContainsKey(bet.PlayerId))
            {
                throw new ArgumentException($"Guest {bet.PlayerId} stakes nothing: its cross bet of {bet.Stake} is no bet.", nameof(crosses));
            }

            // The target's first two cards: a player's hand 0, or a guest's.
            IReadOnlyList<Card> targetCards = byKey.TryGetValue(new HandKey(bet.TargetPlayerId, 0), out var target) ? target.Cards
                : byGuest.TryGetValue(bet.TargetPlayerId, out var guest) ? guest.Cards
                : [];
            if (bet.Stake <= 0 || bet.PlayerId == bet.TargetPlayerId || targetCards.Count == 0)
            {
                throw new ArgumentException($"Player {bet.PlayerId}'s cross bet of {bet.Stake} on {bet.TargetPlayerId} names no other player's or guest's hand 0.", nameof(crosses));
            }

            Add(bet.PlayerId, bet.Stake, Paytable.PairReturned(bet.Stake, Showdown.IsPair(targetCards)), 0);
        }

        var settled = players
            .OrderBy(p => p.Key)
            .Select(p => new PlayerSettlement(p.Key, p.Value.Stake, p.Value.Returned, p.Value.Extra))
            .ToList();
        return new RoundSettlement(settled, results, dealerPair);
    }
}
