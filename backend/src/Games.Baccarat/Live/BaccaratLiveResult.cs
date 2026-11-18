using System.Globalization;
using System.Text;

namespace Games.Baccarat.Live;

/// <summary>
/// A Baccarat Live round as the Dealer's result says it (<c>game.live_round.result_raw</c> of gid 324; docs/HOP-DONG-BACCARAT-LIVE.md §9):
/// <c>W-P-&lt;Player's cards&gt;-&lt;Banker's cards&gt;-</c> — the winner (<c>1</c> Player, <c>2</c> Banker, <c>3</c> tie), the pair flag
/// (<c>0</c> none, <c>1</c> Player's, <c>2</c> Banker's, <c>3</c> both), each hand's two or three cards in deal order as <c>s&lt;suit&gt;v&lt;rank&gt;</c>
/// joined by <c>:</c>, and an empty tail (r000/C5_BaccaratLiveController.ts:676-696). Suits <c>1</c> spades · <c>2</c> hearts · <c>3</c>
/// diamonds · <c>4</c> clubs (r000/C5BCRL_CardManager.ts:47-61), ranks <c>1</c>–<c>13</c> ace to king.
/// <para>
/// The round is REBUILT from its cards by the family's rules — the third-card tableau and the points (<see cref="Coup"/>), a pair being the
/// same rank — and the upstream's winner and pair flag must say the same: a string that does not is no result of this game, so its
/// round is refunded and never paid on a guess (the owner, 2026-11-17, Q3). Measured on every 324 result on prod (5768 rows,
/// 2026-11-16): all read, all agree, a pair is the same rank (821 rows of a ten and a face card say "no pair"). Pure.
/// </para>
/// </summary>
public sealed record BaccaratLiveResult
{
    private BaccaratLiveResult(Coup coup) => Coup = coup;

    /// <summary>The round's cards, rebuilt and checked by the family's rules.</summary>
    public Coup Coup { get; }

    /// <summary>Who won and which hand opened on a pair.</summary>
    public OutcomeClass Outcome => OutcomeClass.Of(Coup);

    /// <summary>
    /// The gates the round won, ascending: the winner's (Tie on a tie) and each pair gate whose pair is there — the upstream's
    /// <c>win_options</c> (live capture of table 77778, 2026-11-16: <c>["banker","player_pair"]</c>). A tie does not list Player and
    /// Banker: their stakes come back, they did not win.
    /// </summary>
    public IReadOnlyList<Gate> WinningGates => [.. Gates.Winning(Outcome).Select(gate => (Gate)gate)];

    /// <summary>
    /// The page's jackpot shape: the WINNING hand opened on a king and a nine of one suit — a natural nine, so its only two cards (the rules
    /// image content_helpinfo_2.png: "một bên thắng tự nhiên bằng K + 9 đồng hoa"; a tie is not one). Every pop of the upstream's jackpot
    /// history of the capture is one. Shown only: the owner's Q11, no money of ours is paid on it.
    /// </summary>
    public bool WinsOnKingAndNine
    {
        get
        {
            var hand = Coup.Winner switch
            {
                Winner.Player => Coup.Player,
                Winner.Banker => Coup.Banker,
                _ => null,
            };
            return hand is { Count: 2 }
                && hand[0].Suit == hand[1].Suit
                && ((hand[0].Rank == 13 && hand[1].Rank == 9) || (hand[0].Rank == 9 && hand[1].Rank == 13));
        }
    }

    /// <summary>
    /// The round <paramref name="resultRaw"/> says, or null when it is not a Baccarat Live result: not exactly the form above, a card the
    /// shoe has not, a third card the tableau would not deal (or a missing one), or a winner or pair flag its cards do not give.
    /// </summary>
    public static BaccaratLiveResult? TryRead(string? resultRaw)
    {
        if (resultRaw is null)
        {
            return null;
        }

        var parts = resultRaw.Split('-');
        if (parts.Length != 5 || parts[4].Length != 0
            || parts[0] is not ("1" or "2" or "3") || parts[1] is not ("0" or "1" or "2" or "3"))
        {
            return null;
        }

        if (HandOf(parts[2]) is not { } player || HandOf(parts[3]) is not { } banker)
        {
            return null;
        }

        var playerTwo = ThirdCardRule.PointsOf(player.Take(2));
        var bankerTwo = ThirdCardRule.PointsOf(banker.Take(2));
        if ((player.Count == 3) != ThirdCardRule.PlayerDraws(playerTwo, bankerTwo))
        {
            return null;
        }

        Card? playerThird = player.Count == 3 ? player[2] : null;
        if ((banker.Count == 3) != ThirdCardRule.BankerDraws(playerTwo, bankerTwo, playerThird))
        {
            return null;
        }

        var coup = new Coup(player, banker);
        var winner = parts[0][0] - '0';
        var pairs = parts[1][0] - '0';
        if ((int)coup.Winner != winner || PairFlag(coup) != pairs)
        {
            return null;
        }

        return new BaccaratLiveResult(coup);
    }

    /// <summary>
    /// <paramref name="coup"/> written as the Dealer's result says it — the upstream's one form, every row of prod's: what
    /// <see cref="TryRead"/> reads back to the same round.
    /// </summary>
    public static string Write(Coup coup)
    {
        ArgumentNullException.ThrowIfNull(coup);
        var text = new StringBuilder(48);
        text.Append(((int)coup.Winner).ToString(CultureInfo.InvariantCulture)).Append('-')
            .Append(PairFlag(coup).ToString(CultureInfo.InvariantCulture)).Append('-');
        AppendHand(text, coup.Player);
        text.Append('-');
        AppendHand(text, coup.Banker);
        text.Append('-');
        return text.ToString();
    }

    /// <summary>The page's code of a card's suit (r000/C5BCRL_CardManager.ts:47-61).</summary>
    public static int SuitCode(Suit suit) => suit switch
    {
        Suit.Spade => 1,
        Suit.Heart => 2,
        Suit.Diamond => 3,
        Suit.Club => 4,
        _ => throw new ArgumentOutOfRangeException(nameof(suit), suit, "Unknown suit."),
    };

    /// <summary>A card as the page writes it: <c>s&lt;suit&gt;v&lt;rank&gt;</c>.</summary>
    public static string CardText(Card card) =>
        "s" + SuitCode(card.Suit).ToString(CultureInfo.InvariantCulture) + "v" + card.Rank.ToString(CultureInfo.InvariantCulture);

    /// <summary>
    /// The card a C5 page writes as <paramref name="token"/> (<see cref="CardText"/>'s form, and nothing else), or null. The family's C5
    /// pages share it: Baccarat Long Bảo (328) writes its hands with the same cards (r000/C5BCRLLB_CardManager.ts:47-60).
    /// </summary>
    public static Card? TryReadCard(string? token) => token is null ? null : CardOf(token);

    private static int PairFlag(Coup coup) => (coup.PlayerPair ? 1 : 0) + (coup.BankerPair ? 2 : 0);

    private static void AppendHand(StringBuilder text, IReadOnlyList<Card> hand)
    {
        for (var i = 0; i < hand.Count; i++)
        {
            if (i > 0)
            {
                text.Append(':');
            }

            text.Append(CardText(hand[i]));
        }
    }

    private static List<Card>? HandOf(string text)
    {
        var tokens = text.Split(':');
        if (tokens.Length is < 2 or > 3)
        {
            return null;
        }

        var hand = new List<Card>(tokens.Length);
        foreach (var token in tokens)
        {
            if (CardOf(token) is not { } card)
            {
                return null;
            }

            hand.Add(card);
        }

        return hand;
    }

    /// <summary>
    /// <c>s&lt;1-4&gt;v&lt;1-13&gt;</c>, nothing else: no sign, no space, no leading zero, ASCII digits only.
    /// </summary>
    private static Card? CardOf(string token)
    {
        if (token.Length is < 4 or > 5 || token[0] != 's' || token[2] != 'v')
        {
            return null;
        }

        var suit = token[1] switch
        {
            '1' => Suit.Spade,
            '2' => Suit.Heart,
            '3' => Suit.Diamond,
            '4' => Suit.Club,
            _ => (Suit?)null,
        };
        if (suit is null)
        {
            return null;
        }

        int rank;
        if (token.Length == 4)
        {
            rank = token[3] is >= '1' and <= '9' ? token[3] - '0' : 0;
        }
        else
        {
            rank = token[3] == '1' && token[4] is >= '0' and <= '3' ? 10 + (token[4] - '0') : 0;
        }

        return rank == 0 ? null : Card.Of(rank, suit.Value);
    }
}
