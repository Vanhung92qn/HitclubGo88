namespace Games.Baccarat;

/// <summary>Who wins a coup, numbered as the client numbers its results and its first three gates (Config3971.ts BET_IDS).</summary>
public enum Winner
{
    Player = 1,
    Banker = 2,
    Tie = 3,
}

/// <summary>
/// When a third card is dealt — the client's rules image ("Luật chia bài", content_helpinfo_1.png and
/// 3971_version_new/content_helpinfo_2.png, docs/HOP-DONG-BACCARAT.md §9.2), the standard punto banco tableau:
/// <list type="bullet">
/// <item>either hand counting 8 or 9 on its first two cards is a natural: nobody draws;</item>
/// <item>the Player draws on 0 to 5 and stands on 6 or 7;</item>
/// <item>a Player who stood: the Banker draws on 0 to 5 and stands on 6 or 7;</item>
/// <item>a Player who drew: the Banker draws on 0–2; on 3 unless the Player's third card counts 8; on 4 when it counts 2–7;
///   on 5 when 4–7; on 6 when 6–7; never on 7. The Player's third card is judged by its POINTS: a ten or a face card
///   counts 0.</item>
/// </list>
/// The client holds no rule of its own (it shows the points the server sends), so this is the only place the tableau lives.
/// </summary>
public static class ThirdCardRule
{
    /// <summary>A hand's points: the sum of its cards' points, tens dropped.</summary>
    public static int PointsOf(IEnumerable<Card> cards)
    {
        ArgumentNullException.ThrowIfNull(cards);
        return cards.Sum(card => card.Points) % 10;
    }

    /// <summary>Eight or nine on the first two cards.</summary>
    public static bool IsNatural(int twoCardPoints) => Points(twoCardPoints, nameof(twoCardPoints)) >= 8;

    public static bool PlayerDraws(int playerTwoCards, int bankerTwoCards) =>
        !IsNatural(playerTwoCards) && !IsNatural(bankerTwoCards) && playerTwoCards <= 5;

    /// <param name="playerThird">The Player's third card; none when the Player stood.</param>
    public static bool BankerDraws(int playerTwoCards, int bankerTwoCards, Card? playerThird)
    {
        if (IsNatural(playerTwoCards) || IsNatural(bankerTwoCards))
        {
            return false;
        }

        if (playerThird is not { } third)
        {
            return bankerTwoCards <= 5;
        }

        var drawn = third.Points;
        return bankerTwoCards switch
        {
            <= 2 => true,
            3 => drawn != 8,
            4 => drawn is >= 2 and <= 7,
            5 => drawn is >= 4 and <= 7,
            6 => drawn is 6 or 7,
            _ => false,
        };
    }

    private static int Points(int value, string name) =>
        value is >= 0 and <= 9 ? value : throw new ArgumentOutOfRangeException(name, value, "A hand counts 0 to 9.");
}

/// <summary>
/// One round's cards: the Player's and the Banker's hands, each two or three cards in the order they were dealt — Player,
/// Banker, Player, Banker, then the Player's third card, then the Banker's (the rules image: "(1) CON > (2) CÁI > (3) CON >
/// (4) CÁI"). A coup the tableau (<see cref="ThirdCardRule"/>) would not deal cannot exist: a third card is there exactly
/// when the rule draws it. Eight decks hold eight of each card, so any card may repeat — there is nothing more to check.
/// </summary>
public sealed record Coup
{
    public Coup(IReadOnlyList<Card> player, IReadOnlyList<Card> banker)
    {
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(banker);
        if (player.Count is < 2 or > 3 || banker.Count is < 2 or > 3)
        {
            throw new ArgumentException("Each hand has two or three cards.");
        }

        var playerTwo = ThirdCardRule.PointsOf(player.Take(2));
        var bankerTwo = ThirdCardRule.PointsOf(banker.Take(2));
        if ((player.Count == 3) != ThirdCardRule.PlayerDraws(playerTwo, bankerTwo))
        {
            throw new ArgumentException($"The Player on {playerTwo} against {bankerTwo} {(player.Count == 3 ? "stands" : "draws")}.", nameof(player));
        }

        Card? playerThird = player.Count == 3 ? player[2] : null;
        if ((banker.Count == 3) != ThirdCardRule.BankerDraws(playerTwo, bankerTwo, playerThird))
        {
            throw new ArgumentException($"The Banker on {bankerTwo} {(banker.Count == 3 ? "stands" : "draws")} here.", nameof(banker));
        }

        Player = [.. player];
        Banker = [.. banker];
        PlayerTwoCardPoints = playerTwo;
        BankerTwoCardPoints = bankerTwo;
        PlayerPoints = ThirdCardRule.PointsOf(Player);
        BankerPoints = ThirdCardRule.PointsOf(Banker);
    }

    public IReadOnlyList<Card> Player { get; }

    public IReadOnlyList<Card> Banker { get; }

    /// <summary>The Player's points on its first two cards: what the client shows before a third card (<c>cr</c>).</summary>
    public int PlayerTwoCardPoints { get; }

    public int BankerTwoCardPoints { get; }

    public int PlayerPoints { get; }

    public int BankerPoints { get; }

    public Winner Winner => PlayerPoints > BankerPoints ? Winner.Player : PlayerPoints < BankerPoints ? Winner.Banker : Winner.Tie;

    /// <summary>
    /// The Player's first two cards are a pair: the SAME RANK (owner 2026-10-28, docs/THIET-KE-BACCARAT.md §10.Q2) — a ten
    /// and a king count alike but are not a pair.
    /// </summary>
    public bool PlayerPair => Player[0].Rank == Player[1].Rank;

    public bool BankerPair => Banker[0].Rank == Banker[1].Rank;

    /// <summary>The coup ended on a natural: a hand counted 8 or 9 on two cards, so nobody drew.</summary>
    public bool IsNatural => ThirdCardRule.IsNatural(PlayerTwoCardPoints) || ThirdCardRule.IsNatural(BankerTwoCardPoints);

    /// <summary>4, 5 or 6: how long the client takes to show the coup depends on it.</summary>
    public int CardCount => Player.Count + Banker.Count;

    /// <summary>The cards in the order they come off the shoe.</summary>
    public IEnumerable<Card> InDealOrder()
    {
        yield return Player[0];
        yield return Banker[0];
        yield return Player[1];
        yield return Banker[1];
        if (Player.Count == 3)
        {
            yield return Player[2];
        }

        if (Banker.Count == 3)
        {
            yield return Banker[2];
        }
    }

    public bool Equals(Coup? other) =>
        other is not null && Player.SequenceEqual(other.Player) && Banker.SequenceEqual(other.Banker);

    public override int GetHashCode()
    {
        var hash = new HashCode();
        foreach (var card in Player)
        {
            hash.Add(card);
        }

        hash.Add(-1);
        foreach (var card in Banker)
        {
            hash.Add(card);
        }

        return hash.ToHashCode();
    }

    public override string ToString() => $"P[{string.Join(' ', Player)}]={PlayerPoints} B[{string.Join(' ', Banker)}]={BankerPoints}";
}
