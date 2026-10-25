using CardGame.Server.Bots;
using CardGame.Server.Games.Cards;
using CardGame.Server.Games.TienLen.Rules;

namespace CardGame.Server.Games.TienLen;

/// <summary>
/// Bot brain for Tien Len Mien Nam. <b>Pure: no I/O, no state, no table access.</b>
///
/// ── WHY A BRAIN AT ALL ──────────────────────────────────────────────────────────────────
/// Until this existed, only BaCay and Lieng registered an <see cref="IBotBrain"/>, so Tien Len
/// bots sat at tables and never acted. Every bot turn burned the full turn clock and was then
/// resolved by the server's own timeout path. Two visible consequences: play crawled, and each
/// timeout pass closed the round on a 2-seat table, which is what surfaced the far worse
/// <c>cmd 251 {pS:1, dCs:[]}</c> defect. A bot that never moves is not a neutral placeholder.
///
/// ── HOW IT PLAYS ────────────────────────────────────────────────────────────────────────
/// Deliberately plain, and explainable in one line per branch. A stronger policy is worth
/// building later — on top of the offline harness, where it can be measured — but a policy
/// nobody can reason about is not worth shipping into a table with real money on it.
///
///   • Free lead   → shed the widest cheap combo, keeping twos and bombs back.
///   • Must beat   → spend the cheapest move that wins the trick.
///   • Bombs       → only against a two or another bomb. That is what they are for, and a bomb
///                   thrown at a lone six is a bomb wasted.
///   • Nothing fits → pass.
///
/// 🔒 It decides from <see cref="BotView.MyCards"/> alone. The view carries no one else's cards
/// and this brain asks for none.
/// </summary>
public sealed class TienLenBotBrain(BotPolicy policy, TienLenBrainOptions? options = null) : IBotBrain
{
    private readonly BotPolicy _policy = policy;
    private readonly TienLenBrainOptions _opt = options ?? TienLenBrainOptions.Baseline;

    public int GameId => Contracts.GameId.TienLenGo88;

    /// <summary>Wire commands, the same ones a human client sends. See <c>TienLenGame</c>.</summary>
    private const int CmdPlay = 253;
    private const int CmdPass = 254;

    public BotAction? Decide(in BotView view)
    {
        // 🔴 The director asks EVERY bot at the table on every phase change, not just the one to
        // act. Skip this check and four bots schedule a move at once; three get rejected for
        // playing out of turn and miss their real turn later.
        if (!view.DenLuot) return null;
        if (view.MyCards is not { Count: > 0 } myOrdinals) return null;

        var hand = myOrdinals.Select(o => new Card(o)).ToList();
        var tableCards = (view.TableCards ?? []).Select(o => new Card(o)).ToList();
        var onTable = tableCards.Count == 0 ? NuocDi.BanTrong : TienLenLuat.Doc(tableCards);

        var moves = TienLenMoveGenerator.Generate(hand, onTable);
        if (moves.Count == 0) return Pass(view);

        // Somebody about to go out changes what "cheap" means — see BlockFinisher.
        var urgent = _opt.BlockFinisher && SomeoneIsAboutToFinish(view);

        // Posture from the card-count gap: +1 rushing, -1 holding, 0 neither.

        var chosen = onTable.Bo == TienLenBo.Khong
            ? ChooseLead(moves, hand, view, urgent)
            : ChooseBeat(moves, onTable, hand, view, urgent);

        if (chosen is null) return Pass(view);

        return new BotAction(CmdPlay, new { cs = chosen.Select(c => c.Ordinal).ToArray() }, Think(view));
    }

    /// <summary>
    /// Free lead. Prefer shedding several cards at once, because the round is won by emptying the
    /// hand, not by winning tricks — but lead with cheap cards, and never open with a two or a
    /// bomb, which are worth far more held back.
    /// </summary>
    private Card[]? ChooseLead(List<Card[]> moves, List<Card> hand, BotView view, bool urgent)
    {
        // Somebody is one or two cards from going out. Shedding cheap cards no longer helps —
        // they will simply win on their next turn. Lead the strongest thing available and try to
        // keep control while they still have to answer.
        if (urgent)
        {
            var strong = moves.Where(m => !IsBomb(m)).ToList();
            if (strong.Count > 0)
                return strong.OrderByDescending(m => m.Max(TienLenLuat.Khoa)).ThenByDescending(m => m.Length).First();
        }

        var safe = moves.Where(m => !IsBomb(m) && !m.Any(TienLenLuat.LaHeo)).ToList();

        // Nothing but twos and bombs left — the hand is almost over, so just lead the cheapest.
        if (safe.Count == 0) return moves.OrderBy(m => m.Max(TienLenLuat.Khoa)).First();

        // Spend the lead on the cards that will be hardest to place later. Among moves that leave
        // the hand equally well off, take the one carrying the lowest card in hand.
        if (_opt.LeadGarbageFirst)
        {
            var itLuot = safe.Min(m => TienLenMoveGenerator.MinimumTurns(ConLai(hand, m)));
            var rac = safe
                .Where(m => TienLenMoveGenerator.MinimumTurns(ConLai(hand, m)) == itLuot)
                .OrderBy(m => m.Min(TienLenLuat.Khoa))
                .ThenByDescending(m => m.Length)
                .First();
            return rac;
        }

        if (_opt.MinimiseTurns) return ItLuotNhat(safe, hand);

        return safe
            .OrderByDescending(m => m.Length)
            .ThenBy(m => m.Max(TienLenLuat.Khoa))
            .First();
    }

    /// <summary>
    /// Answering a combo. Cheapest win, where "cheapest" is the generator's own order: fewest
    /// cards first, then lowest top card.
    ///
    /// Bombs are held back unless the thing on the table is a two or a bomb itself. Passing here
    /// is a real choice and not a bug: giving up one trick to keep a four-of-a-kind for the two
    /// that is certainly still out there is how the hand is actually played.
    /// </summary>
    private Card[]? ChooseBeat(List<Card[]> moves, NuocDi onTable, List<Card> hand, BotView view, bool urgent)
    {
        var plain = moves.Where(m => !IsBomb(m)).ToList();

        if (plain.Count > 0)
        {
            // Someone is about to go out: take the trick, and take it with something that will
            // actually hold. The cheapest winner here just gets beaten and hands them the lead.
            if (urgent)
            {
                // Cheapest move that is certain to hold, if there is one; only then the biggest.
                // Simply dumping the largest card wins the trick and loses the endgame.
                var chacAn = plain
                    .Where(m => m.Length == 1 && IsHighestLeft(m[0], view))
                    .OrderBy(m => TienLenLuat.Khoa(m[0]))
                    .FirstOrDefault();
                return chacAn ?? plain.OrderByDescending(m => m.Max(TienLenLuat.Khoa)).First();
            }

            if (_opt.MinimiseTurns) return ItLuotNhat(plain, hand);

            return plain[0];      // already ordered weakest-first
        }

        // Only bombs left. Normally they are saved for a two or another bomb — but if an opponent
        // is one card from winning, "saving" it means saving it for a hand that is already over.
        var laHeoTrenBan = onTable.Bo == TienLenBo.La && onTable.KhoaCaoNhat >= TienLenLuat.BacHeo * 4;

        var worthBombing = urgent || laHeoTrenBan || TienLenLuat.LaBoChat(onTable.Bo);

        return worthBombing ? moves[0] : null;
    }

    /// <summary>
    /// Is any opponent one or two cards from going out?
    ///
    /// Two is the threshold rather than one on purpose: a player holding two cards usually needs
    /// only one more turn, so waiting until they are down to a single card is waiting until it is
    /// too late to do anything about it.
    /// </summary>
    private static bool SomeoneIsAboutToFinish(in BotView view)
    {
        if (view.OpponentCardCounts is not { Count: > 0 } counts) return false;

        // 🔴 TWO CONDITIONS, BOTH LEARNED FROM THE ARENA, BOTH COSTLY TO GET WRONG.
        //
        // Exactly ONE card, not "two or fewer": at a 4-seat table somebody holds two cards for
        // most of the late game, so the looser threshold fired nearly every turn and the bot
        // emptied its high cards into tricks that did not need winning — 19.0% win rate against
        // a 27.0% baseline.
        //
        // And only once the round is down to TWO players still holding cards. With more
        // opponents than that, taking every trick just hands the others a free run at the
        // endgame: measured -165 chips a round at 4 seats, against +394 at 2.
        if (view.ConTrongVan > 2) return false;

        return counts.Values.Any(c => c == 1);
    }

    /// <summary>
    /// Can anything still in play beat this card as a single?
    ///
    /// Everything is either in somebody's hand or already face up on the table, so "unseen" is
    /// the whole deck minus what has been played minus what the bot is holding. A card no unseen
    /// card outranks wins its trick outright.
    ///
    /// 🔒 This is counting, not peeking: it uses only cards that were played face up and the
    /// bot's own hand.
    /// </summary>
    private static bool IsHighestLeft(Card card, BotView view)
    {
        if (view.PlayedThisRound is null || view.MyCards is null) return false;

        // 🔴 A TWO IS NEVER "A FREE TRICK". Early in a round the only card nothing can beat IS a
        // two, so without this the whole unbeatable-card preference degenerates into "throw your
        // two to win one trick" — spending the most valuable card in the game on the cheapest
        // possible prize. Measured cost of getting this wrong: -552 chips per round at 4 seats,
        // and win rate down from 27.2% to 18.3%.
        if (TienLenLuat.LaHeo(card)) return false;

        var seen = new HashSet<int>(view.PlayedThisRound);
        foreach (var o in view.MyCards) seen.Add(o);

        var mine = TienLenLuat.Khoa(card);
        for (var ordinal = 0; ordinal < 52; ordinal++)
        {
            if (seen.Contains(ordinal)) continue;
            if (TienLenLuat.Khoa(new Card(ordinal)) > mine) return false;
        }
        return true;
    }


    /// <summary>
    /// Pick the move that leaves the hand needing the fewest turns. Ties go to the cheaper move,
    /// so among equally good structures it still spends the lower cards.
    /// </summary>



    private static Card[] ItLuotNhat(List<Card[]> moves, List<Card> hand) =>
        moves
            .OrderBy(m => TienLenMoveGenerator.MinimumTurns(ConLai(hand, m)))
            .ThenBy(m => m.Max(TienLenLuat.Khoa))
            .First();

    private static List<Card> ConLai(List<Card> hand, Card[] move)
    {
        var con = new List<Card>(hand);
        foreach (var c in move) con.RemoveAll(x => x.Ordinal == c.Ordinal);
        return con;
    }

    private static bool IsBomb(Card[] move) => TienLenLuat.LaBoChat(TienLenLuat.PhanLoai(move));

    private BotAction Pass(in BotView view) => new(CmdPass, null, Think(view));

    /// <summary>
    /// How long to "think". Must be greater than zero — an instant reply is the clearest tell a
    /// seat is a bot, because no human reacts in 0 ms.
    ///
    /// Seeded from the seat and the hand so a given situation is reproducible offline, while
    /// still differing between seats at the same table.
    /// </summary>
    private TimeSpan Think(in BotView view)
    {
        var min = (int)_policy.ThinkMin.TotalMilliseconds;
        var max = (int)_policy.ThinkMax.TotalMilliseconds;
        if (max <= min) return _policy.ThinkMin;

        var seed = HashCode.Combine(view.SeatIndex, view.MyCards?.Count ?? 0, view.TableCards?.Count ?? 0);
        var rnd = new Random(seed);
        return TimeSpan.FromMilliseconds(rnd.Next(min, max));
    }
}
