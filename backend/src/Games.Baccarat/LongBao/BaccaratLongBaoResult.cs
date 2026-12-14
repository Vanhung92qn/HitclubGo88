using System.Globalization;
using System.Text;
using Games.Baccarat.Live;

namespace Games.Baccarat.LongBao;

/// <summary>
/// One entry of the Dealer's result: a gate and its kind (<c>natural_win</c>, <c>natural_tie</c>, <c>dragon_6</c>, <c>1_pair</c>; empty for most gates) — the
/// upstream writes it <c>&lt;gate&gt;:&lt;kind&gt;:&lt;pay&gt;</c> (docs/HOP-DONG-BACCARAT-LONG-BAO.md §9) and its 104's <c>win_options</c> names it
/// <c>&lt;gate&gt;</c> or <c>&lt;gate&gt;:&lt;kind&gt;</c> (<see cref="Option"/>).
/// </summary>
public readonly record struct BaccaratLongBaoEntry(BaccaratLongBaoGate Gate, string Kind)
{
    /// <summary>The entry as a 104's <c>win_options</c> names it (the live capture: <c>"banker"</c>, <c>"banker_dragon:natural_win"</c>).</summary>
    public string Option => Kind.Length == 0 ? BaccaratLongBaoGates.WireName(Gate) : BaccaratLongBaoGates.WireName(Gate) + ":" + Kind;

    public override string ToString() => Option;
}

/// <summary>
/// What a coup gives each of the nine gates (docs/THIET-KE-BACCARAT-LONG-BAO.md §3.3): the winner, whether it won on a natural (its two
/// cards 8 or 9 — nobody drew) or the coup tied on one, by how many points, and the pairs of the first two cards — a pair of one RANK (the
/// family's <see cref="Coup.PlayerPair"/>), a perfect pair of one rank AND one suit, on how many hands. Pure.
/// </summary>
public sealed record BaccaratLongBaoOutcome(Winner Winner, int Margin, bool Natural, bool PlayerPair, bool BankerPair, int PerfectPairs)
{
    /// <summary>The winner won on a natural (an 8 or 9 on its two cards: the coup stopped there).</summary>
    public bool NaturalWin => Natural && Winner != Winner.Tie;

    /// <summary>The coup tied on naturals (both hands 8, or both 9, on two cards).</summary>
    public bool NaturalTie => Natural && Winner == Winner.Tie;

    /// <summary>A pair on either hand.</summary>
    public bool EitherPair => PlayerPair || BankerPair;

    public static BaccaratLongBaoOutcome Of(Coup coup)
    {
        ArgumentNullException.ThrowIfNull(coup);
        return new BaccaratLongBaoOutcome(
            coup.Winner,
            Math.Abs(coup.PlayerPoints - coup.BankerPoints),
            coup.IsNatural,
            coup.PlayerPair,
            coup.BankerPair,
            (coup.Player[0] == coup.Player[1] ? 1 : 0) + (coup.Banker[0] == coup.Banker[1] ? 1 : 0));
    }

    /// <summary>
    /// The kind of the winner's Dragon Bonus entry: <c>natural_win</c> on a natural, <c>dragon_N</c> for a win by N ≥ 4 points without one;
    /// null when the Dragon Bonus of the winner pays nothing (a tie, or a win by 1–3).
    /// </summary>
    public string? DragonKind => Winner == Winner.Tie ? null
        : NaturalWin ? BaccaratLongBaoResult.NaturalWinKind
        : Margin >= BaccaratLongBaoResult.LeastDragonMargin ? BaccaratLongBaoResult.DragonKindOf(Margin)
        : null;
}

/// <summary>The stable codes of what can be wrong with a Dealer's result string (docs/THIET-KE-BACCARAT-LONG-BAO.md §3.5).</summary>
public enum BaccaratLongBaoProblemKind
{
    /// <summary>Not the form at all: parts missing, a card or an entry not written as the upstream writes them.</summary>
    Malformed = 1,

    /// <summary>The cards cannot be dealt: a third card the tableau would not deal, or one it would and is missing.</summary>
    ImpossibleDeal = 2,

    /// <summary>A gate or a kind the rules do not know yet — a new form of the upstream's (a coup the owner chose to refund until it is seen).</summary>
    UnknownForm = 3,

    /// <summary>The upstream names a winner the cards do not give.</summary>
    WinnerDisagrees = 4,

    /// <summary>The upstream's side entries (pairs, Dragon Bonus, perfect pair) are not the ones the cards give.</summary>
    EntriesDisagree = 5,

    /// <summary>The winner's entry is not the first: the page would read the road from another entry.</summary>
    MainNotFirst = 6,
}

/// <summary>
/// Why a Dealer's result is not one Baccarat Long Bảo pays on — its round is refunded in full by the core — said for the admin who reviews
/// it (the owner, 2026-11-18): a stable <see cref="Code"/>, the kind in Vietnamese (<see cref="Words"/>) and what exactly was found
/// (<see cref="Detail"/>). Deterministic on the stored string: read again any day, it says the same.
/// </summary>
public sealed record BaccaratLongBaoProblem(BaccaratLongBaoProblemKind Kind, string Detail)
{
    /// <summary>The kind's code, stable for logs and an admin page: <c>malformed</c>, <c>impossible_deal</c>, …</summary>
    public string Code => Kind switch
    {
        BaccaratLongBaoProblemKind.Malformed => "malformed",
        BaccaratLongBaoProblemKind.ImpossibleDeal => "impossible_deal",
        BaccaratLongBaoProblemKind.UnknownForm => "unknown_form",
        BaccaratLongBaoProblemKind.WinnerDisagrees => "winner_disagrees",
        BaccaratLongBaoProblemKind.EntriesDisagree => "entries_disagree",
        BaccaratLongBaoProblemKind.MainNotFirst => "main_not_first",
        _ => throw new ArgumentOutOfRangeException(nameof(Kind), Kind, "Unknown kind."),
    };

    /// <summary>The kind as the admin reads it.</summary>
    public string Words => Kind switch
    {
        BaccaratLongBaoProblemKind.Malformed => "Dạng hỏng",
        BaccaratLongBaoProblemKind.ImpossibleDeal => "Bài không thể chia",
        BaccaratLongBaoProblemKind.UnknownForm => "Dạng chưa biết",
        BaccaratLongBaoProblemKind.WinnerDisagrees => "Bên thắng sai",
        BaccaratLongBaoProblemKind.EntriesDisagree => "Cửa phụ sai",
        BaccaratLongBaoProblemKind.MainNotFirst => "Thứ tự lạ",
        _ => throw new ArgumentOutOfRangeException(nameof(Kind), Kind, "Unknown kind."),
    };
}

/// <summary>
/// A Baccarat Long Bảo round as the Dealer's result says it (<c>game.live_round.result_raw</c> of gid 328, the upstream's string verbatim;
/// docs/HOP-DONG-BACCARAT-LONG-BAO.md §9): <c>&lt;Player's cards&gt;|&lt;Banker's cards&gt;|&lt;entry&gt;-&lt;entry&gt;-…</c> — each hand's two or
/// three cards in deal order as <c>s&lt;suit&gt;v&lt;rank&gt;</c> joined by <c>-</c>, each entry <c>&lt;gate&gt;:&lt;kind&gt;:&lt;pay&gt;</c>, the winner's
/// first (the page reads the road from it: r000/C5_BaccaratLiveLongBaoController.ts:661-687).
/// <para>
/// The round is REBUILT from its cards by the family's rules (<see cref="Coup"/>: the tableau and the points) and the upstream's entries
/// must be exactly the ones the cards give (§3.3 of the design; 57 of 57 captured rounds agreed, and the 335 of the capture of 2026-11-18).
/// The pay numbers are read only to check their form: the upstream multiplies them by its lightning ("Siêu thắng lớn": <c>tie::20</c>,
/// <c>either_pair::15</c> — the multiplied number in place of the rules' own, only when the gate wins), which is never paid (the owner's Q2)
/// — the rules pay their own table. A string that is not a round of this game, or a form not seen yet (the owner's Q3: refunded until the
/// upstream's form is captured — as a perfect pair on both hands was, <see cref="TwoPerfectPairsKind"/>), is no result: its round is
/// refunded, never paid on a guess, and <see cref="Diagnose"/> says why. Pure.
/// </para>
/// </summary>
public sealed record BaccaratLongBaoResult
{
    /// <summary>The Dragon Bonus kind of a win on a natural.</summary>
    public const string NaturalWinKind = "natural_win";

    /// <summary>
    /// The Dragon Bonus kind of a tie on naturals: both sides' entry, each its stake back (the capture of 2026-11-18: six natural ties, each
    /// <c>tie::9-player_dragon:natural_tie:1-banker_dragon:natural_tie:1</c>; no plain tie had a Dragon Bonus entry).
    /// </summary>
    public const string NaturalTieKind = "natural_tie";

    /// <summary>The perfect pair's kind on one hand.</summary>
    public const string OnePerfectPairKind = "1_pair";

    /// <summary>
    /// The perfect pair's kind on both hands, at 200 (the rules image's "25 / 200"): first seen in the upstream's results in Live 328's
    /// session 276920 — <c>s3v13-s3v13-s1v4|s3v8-s3v8|banker::1.95-banker_pair::12-either_pair::6-player_pair::12-perfect_pair:2_pairs:200</c>,
    /// twelve such rounds since 2026-11-19, each refunded until this form was known (the owner's Q3).
    /// </summary>
    public const string TwoPerfectPairsKind = "2_pairs";

    /// <summary>The least margin a Dragon Bonus pays on, without a natural.</summary>
    public const int LeastDragonMargin = 4;

    /// <summary>The kinds of a winner's Dragon Bonus by its margin: <c>dragon_4</c> … <c>dragon_9</c>.</summary>
    public static string DragonKindOf(int margin) => margin is >= LeastDragonMargin and <= 9
        ? "dragon_" + margin.ToString(CultureInfo.InvariantCulture)
        : throw new ArgumentOutOfRangeException(nameof(margin), margin, "A Dragon Bonus pays a margin of 4 to 9.");

    /// <summary>
    /// The longest pay number read. The upstream's captured are 1 to 4 characters ("2", "1.95", "31"), but a pay its lightning multiplies in
    /// floating point prints up to 17 significant digits ("5.8500000000000005" for 1.95 × 3) — read too: the number never pays, the cards do
    /// (the review of 2026-11-18). Still no sign, no exponent.
    /// </summary>
    private const int MostPayLength = 24;

    private BaccaratLongBaoResult(Coup coup, BaccaratLongBaoOutcome outcome, IReadOnlyList<BaccaratLongBaoEntry> entries)
    {
        Coup = coup;
        Outcome = outcome;
        Entries = entries;
    }

    /// <summary>The round's cards, rebuilt and checked by the family's rules.</summary>
    public Coup Coup { get; }

    /// <summary>What the cards give each gate.</summary>
    public BaccaratLongBaoOutcome Outcome { get; }

    /// <summary>The round's entries in the upstream's order — what its 104 lists as <c>win_options</c> (<see cref="BaccaratLongBaoEntry.Option"/>).</summary>
    public IReadOnlyList<BaccaratLongBaoEntry> Entries { get; }

    /// <summary>The Player's cards as the string wrote them (101's <c>playerCards</c>).</summary>
    public string PlayerCards => HandText(Coup.Player);

    /// <summary>The Banker's cards as the string wrote them (101's <c>bankerCards</c>).</summary>
    public string BankerCards => HandText(Coup.Banker);

    /// <summary>The round <paramref name="resultRaw"/> says, or null when it is no result this game pays on (<see cref="Diagnose"/> says why).</summary>
    public static BaccaratLongBaoResult? TryRead(string? resultRaw) => Read(resultRaw, out _);

    /// <summary>
    /// Why <paramref name="resultRaw"/> is no result this game pays on, or null when it is one (<see cref="TryRead"/> reads it) — the one
    /// reading behind both, so a string is either read or diagnosed, never both, never neither.
    /// </summary>
    public static BaccaratLongBaoProblem? Diagnose(string? resultRaw)
    {
        _ = Read(resultRaw, out var problem);
        return problem;
    }

    /// <summary>
    /// The entries <paramref name="coup"/>'s cards give, in the upstream's order (the live capture of table 77779: the winner, its Dragon
    /// Bonus — both sides' on a natural tie, the Player's first —, the Player's pair, the Banker's pair, either pair, the perfect pair). The
    /// upstream's own order is not held to (a round with two perfect pairs wrote the Banker's pair, either pair, then the Player's pair):
    /// what is read is the set.
    /// </summary>
    public static IReadOnlyList<BaccaratLongBaoEntry> EntriesOf(BaccaratLongBaoOutcome outcome)
    {
        ArgumentNullException.ThrowIfNull(outcome);
        var entries = new List<BaccaratLongBaoEntry>(6)
        {
            new(outcome.Winner switch
            {
                Winner.Player => BaccaratLongBaoGate.Player,
                Winner.Banker => BaccaratLongBaoGate.Banker,
                _ => BaccaratLongBaoGate.Tie,
            }, ""),
        };
        if (outcome.NaturalTie)
        {
            entries.Add(new(BaccaratLongBaoGate.PlayerDragon, NaturalTieKind));
            entries.Add(new(BaccaratLongBaoGate.BankerDragon, NaturalTieKind));
        }
        else if (outcome.DragonKind is { } dragon)
        {
            entries.Add(new(outcome.Winner == Winner.Player ? BaccaratLongBaoGate.PlayerDragon : BaccaratLongBaoGate.BankerDragon, dragon));
        }

        if (outcome.PlayerPair)
        {
            entries.Add(new(BaccaratLongBaoGate.PlayerPair, ""));
        }

        if (outcome.BankerPair)
        {
            entries.Add(new(BaccaratLongBaoGate.BankerPair, ""));
        }

        if (outcome.EitherPair)
        {
            entries.Add(new(BaccaratLongBaoGate.EitherPair, ""));
        }

        if (outcome.PerfectPairs > 0)
        {
            entries.Add(new(BaccaratLongBaoGate.PerfectPair, outcome.PerfectPairs == 1 ? OnePerfectPairKind : TwoPerfectPairsKind));
        }

        return entries;
    }

    /// <summary>
    /// <paramref name="coup"/> written as the upstream writes it, with the rules' own pays (no lightning) — for tests and the fake Dealer: what
    /// <see cref="TryRead"/> reads back to the same round.
    /// </summary>
    public static string Write(Coup coup)
    {
        ArgumentNullException.ThrowIfNull(coup);
        var entries = EntriesOf(BaccaratLongBaoOutcome.Of(coup));
        var text = new StringBuilder(80);
        text.Append(HandText(coup.Player)).Append('|').Append(HandText(coup.Banker)).Append('|');
        for (var i = 0; i < entries.Count; i++)
        {
            if (i > 0)
            {
                text.Append('-');
            }

            var entry = entries[i];
            text.Append(BaccaratLongBaoGates.WireName(entry.Gate)).Append(':').Append(entry.Kind).Append(':').Append(PayText(entry));
        }

        return text.ToString();
    }

    /// <summary>The pay the upstream writes for <paramref name="entry"/> without lightning: the rules' own (rules image; §3.4).</summary>
    public static string PayText(BaccaratLongBaoEntry entry) => (entry.Gate, entry.Kind) switch
    {
        (BaccaratLongBaoGate.Player, _) => "2",
        (BaccaratLongBaoGate.Banker, _) => "1.95",
        (BaccaratLongBaoGate.Tie, _) => "9",
        (BaccaratLongBaoGate.PlayerPair or BaccaratLongBaoGate.BankerPair, _) => "12",
        (BaccaratLongBaoGate.EitherPair, _) => "6",
        (BaccaratLongBaoGate.PerfectPair, TwoPerfectPairsKind) => "200",
        (BaccaratLongBaoGate.PerfectPair, _) => "25",
        (_, NaturalWinKind) => "2",
        (_, NaturalTieKind) => "1",
        (_, "dragon_4") => "2",
        (_, "dragon_5") => "3",
        (_, "dragon_6") => "5",
        (_, "dragon_7") => "7",
        (_, "dragon_8") => "11",
        (_, "dragon_9") => "31",
        _ => throw new ArgumentOutOfRangeException(nameof(entry), entry, "No such entry."),
    };

    private static BaccaratLongBaoResult? Read(string? resultRaw, out BaccaratLongBaoProblem? problem)
    {
        problem = null;
        if (resultRaw is null)
        {
            problem = new(BaccaratLongBaoProblemKind.Malformed, "không có chuỗi kết quả");
            return null;
        }

        // 1. The form: three parts, two hands of cards, entries of three fields each.
        var parts = resultRaw.Split('|');
        if (parts.Length != 3)
        {
            problem = new(BaccaratLongBaoProblemKind.Malformed, $"có {parts.Length} phần tách '|', phải là 3 (lá Con|lá Cái|các mục)");
            return null;
        }

        if (HandOf(parts[0], "lá Con", out problem) is not { } player || HandOf(parts[1], "lá Cái", out problem) is not { } banker)
        {
            return null;
        }

        var written = new List<(string Gate, string Kind)>();
        foreach (var text in parts[2].Split('-'))
        {
            var fields = text.Split(':');
            if (fields.Length != 3 || fields[0].Length == 0)
            {
                problem = new(BaccaratLongBaoProblemKind.Malformed, $"mục '{text}' không đúng dạng cửa:loại:số");
                return null;
            }

            if (!IsPay(fields[2]))
            {
                problem = new(BaccaratLongBaoProblemKind.Malformed, $"mục '{text}': số trả '{fields[2]}' không đọc được");
                return null;
            }

            if (written.Exists(entry => entry.Gate == fields[0]))
            {
                problem = new(BaccaratLongBaoProblemKind.Malformed, $"cửa '{fields[0]}' có hai mục");
                return null;
            }

            written.Add((fields[0], fields[1]));
        }

        // 2. The deal: the tableau decides each third card.
        var playerTwo = ThirdCardRule.PointsOf(player.Take(2));
        var bankerTwo = ThirdCardRule.PointsOf(banker.Take(2));
        if ((player.Count == 3) != ThirdCardRule.PlayerDraws(playerTwo, bankerTwo))
        {
            problem = new(BaccaratLongBaoProblemKind.ImpossibleDeal,
                $"Con {playerTwo} điểm (Cái {bankerTwo}) trên hai lá {(player.Count == 3 ? "không được rút" : "phải rút")} lá thứ 3");
            return null;
        }

        Card? playerThird = player.Count == 3 ? player[2] : null;
        if ((banker.Count == 3) != ThirdCardRule.BankerDraws(playerTwo, bankerTwo, playerThird))
        {
            problem = new(BaccaratLongBaoProblemKind.ImpossibleDeal,
                $"Cái {bankerTwo} điểm trên hai lá{(playerThird is { } third ? $", lá thứ 3 của Con {third.Points} điểm" : ", Con không rút")}: "
                + $"{(banker.Count == 3 ? "không được rút" : "phải rút")} lá thứ 3");
            return null;
        }

        var coup = new Coup(player, banker);
        var outcome = BaccaratLongBaoOutcome.Of(coup);

        // 3. The forms the rules know: every gate and kind written.
        var upstream = new List<BaccaratLongBaoEntry>(written.Count);
        foreach (var (gateName, kind) in written)
        {
            if (!BaccaratLongBaoGates.TryGateOf(gateName, out var gate))
            {
                problem = new(BaccaratLongBaoProblemKind.UnknownForm, $"cửa lạ '{gateName}'");
                return null;
            }

            if (!IsKnownKind(gate, kind))
            {
                problem = new(BaccaratLongBaoProblemKind.UnknownForm, $"loại lạ '{gateName}:{kind}'");
                return null;
            }

            upstream.Add(new(gate, kind));
        }

        var expected = EntriesOf(outcome);

        // 4. The winner, then the side entries, must be the ones the cards give.
        var mains = upstream.Where(entry => IsMain(entry.Gate)).ToList();
        if (mains.Count != 1 || mains[0] != expected[0])
        {
            problem = new(BaccaratLongBaoProblemKind.WinnerDisagrees,
                $"lá: Con {coup.PlayerPoints} – Cái {coup.BankerPoints} ({BaccaratLongBaoGates.WireName(expected[0].Gate)}); "
                + $"upstream: {(mains.Count == 0 ? "không mục bên thắng" : string.Join(", ", mains.Select(entry => entry.Option)))}");
            return null;
        }

        var missing = expected.Where(entry => !upstream.Contains(entry)).ToList();
        var extra = upstream.Where(entry => !expected.Contains(entry)).ToList();
        if (missing.Count > 0 || extra.Count > 0)
        {
            var detail = new List<string>(2);
            if (missing.Count > 0)
            {
                detail.Add("thiếu " + string.Join(", ", missing.Select(entry => entry.Option)));
            }

            if (extra.Count > 0)
            {
                detail.Add("thừa " + string.Join(", ", extra.Select(entry => entry.Option)));
            }

            problem = new(BaccaratLongBaoProblemKind.EntriesDisagree, string.Join("; ", detail));
            return null;
        }

        // 5. The order the page reads the road by.
        if (!IsMain(upstream[0].Gate))
        {
            problem = new(BaccaratLongBaoProblemKind.MainNotFirst, $"mục đầu: '{upstream[0].Option}'");
            return null;
        }

        return new BaccaratLongBaoResult(coup, outcome, upstream);
    }

    private static bool IsMain(BaccaratLongBaoGate gate) =>
        gate is BaccaratLongBaoGate.Player or BaccaratLongBaoGate.Banker or BaccaratLongBaoGate.Tie;

    /// <summary>The kinds the upstream has been seen to write for each gate (the live captures of 2026-11-17 and 2026-11-18: each of them; two perfect pairs: <see cref="TwoPerfectPairsKind"/>).</summary>
    private static bool IsKnownKind(BaccaratLongBaoGate gate, string kind) => gate switch
    {
        BaccaratLongBaoGate.PerfectPair => kind is OnePerfectPairKind or TwoPerfectPairsKind,
        BaccaratLongBaoGate.PlayerDragon or BaccaratLongBaoGate.BankerDragon =>
            kind is NaturalWinKind or NaturalTieKind
            || (kind.Length == 8 && kind.StartsWith("dragon_", StringComparison.Ordinal) && kind[7] is >= '4' and <= '9'),
        _ => kind.Length == 0,
    };

    /// <summary>A positive decimal as the upstream writes its pays: ASCII digits, at most one point with digits on both sides, not all zeros.</summary>
    private static bool IsPay(string text)
    {
        if (text.Length is 0 or > MostPayLength || text[0] == '.' || text[^1] == '.')
        {
            return false;
        }

        var points = 0;
        var positive = false;
        foreach (var character in text)
        {
            if (character == '.')
            {
                points++;
            }
            else if (character is >= '0' and <= '9')
            {
                positive |= character != '0';
            }
            else
            {
                return false;
            }
        }

        return points <= 1 && positive;
    }

    private static List<Card>? HandOf(string text, string which, out BaccaratLongBaoProblem? problem)
    {
        problem = null;
        var tokens = text.Split('-');
        if (tokens.Length is < 2 or > 3)
        {
            problem = new(BaccaratLongBaoProblemKind.Malformed, $"{which}: {tokens.Length} lá, phải là 2 hoặc 3");
            return null;
        }

        var hand = new List<Card>(tokens.Length);
        foreach (var token in tokens)
        {
            if (BaccaratLiveResult.TryReadCard(token) is not { } card)
            {
                problem = new(BaccaratLongBaoProblemKind.Malformed, $"{which}: '{token}' không phải lá");
                return null;
            }

            hand.Add(card);
        }

        return hand;
    }

    private static string HandText(IReadOnlyList<Card> hand) => string.Join('-', hand.Select(BaccaratLiveResult.CardText));
}
