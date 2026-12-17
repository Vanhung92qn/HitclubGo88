using System.Collections.Immutable;
using System.Text.Json;
using CaoRua = global::Games.CaoRua;
using Catte = global::Games.Catte;
using Lieng = global::Games.Lieng;
using MauBinh = global::Games.MauBinh;
using Phom = global::Games.Phom;
using Poker = global::Games.Poker;
using SamLoc = global::Games.SamLoc;
using TienLen = global::Games.TienLen;
using XiTo = global::Games.XiTo;

namespace Platform.Admin;

/// <summary>A seat of the deal: every card it was dealt, as the card's code (face = code / 4 + 1, suit = code % 4: ♠ ♣ ♦ ♥), and its chips at the deal in a table-stack game.</summary>
public sealed record ReplaySeat(int Seat, IReadOnlyList<int> Cards, long? Chips);

/// <summary>
/// One step of a round, in the order it was taken.
/// <para>Kinds — Tiến Lên, Sâm: <c>play</c> · <c>pass</c> · (Sâm) <c>declare</c> · <c>decline</c>. Phỏm: <c>draw</c> ·
/// <c>eat</c> · <c>lay</c> · <c>send</c> · <c>discard</c> · <c>declare</c> (ù). Liêng, Poker, Xì Tố: <c>check</c> · <c>call</c>
/// · <c>raise</c> · <c>fold</c> · (Liêng) <c>show</c> · <c>open</c> · (Poker) <c>runout</c> · (Xì Tố) <c>reveal</c> ·
/// <c>revealTimeout</c>. Catte: <c>play</c> (a card face up) · <c>down</c> (a card face down, "thiệp"). Cào Rùa: <c>flip</c> (a card
/// turned over, "lật") · <c>extraDraw</c> (a card a seat tied at the top drew from the stock, "rút thêm").</para>
/// </summary>
/// <param name="Seat">The seat that took it; null for a step no seat takes (Liêng's opening, Poker's run-out, Xì Tố's timeout).</param>
/// <param name="Cards">The cards it moved: played, laid, sent, discarded, shown, revealed — and the card a Phỏm draw or eat took.</param>
/// <param name="Amount">A raise: what it put in above a call. 0 otherwise.</param>
/// <param name="Machine">The server made it for a seat whose time ran out.</param>
/// <param name="Street">Poker: the street after the step (0 preflop · 1 flop · 2 turn · 3 river). Xì Tố: the cards each seat has face up after it (1–4). Cào Rùa: 0 while the seats turn their cards, then the round of draws after a tie (1, 2, …). Null otherwise.</param>
public sealed record ReplayStep(int? Seat, string Kind, IReadOnlyList<int> Cards, long Amount, bool Machine, int? Street);

/// <summary>Mậu Binh: how a seat laid its thirteen cards out — the back row (5 cards), the middle (5), the front (3) — and the Mậu Binh it declared.</summary>
/// <param name="Natural">The code of the Mậu Binh accepted (NaturalKind); null for none.</param>
/// <param name="LaidOutByServer">The seat's time ran out and the server laid it out.</param>
public sealed record ReplayLayout(int Seat, IReadOnlyList<int> Back, IReadOnlyList<int> Middle, IReadOnlyList<int> Front, int? Natural, bool LaidOutByServer);

/// <summary>A settled round as its record tells it: the deal, every step, and whether the rules played every step again without a refusal.</summary>
/// <param name="Board">Poker: the five board cards, flop first. Phỏm: the stock, in the order it is drawn. Empty otherwise.</param>
/// <param name="FirstSeat">The seat that plays (Tiến Lên, Sâm, Phỏm) or bets (Liêng) first.</param>
/// <param name="Replayed">The game's rules took every step of the record again, in order. False with <paramref name="Problem"/> saying why.</param>
public sealed record CardReplay(
    IReadOnlyList<ReplaySeat> Deal,
    IReadOnlyList<int> Board,
    int? FirstSeat,
    int? Button,
    int? SmallBlind,
    int? BigBlind,
    IReadOnlyList<ReplayStep> Steps,
    IReadOnlyList<ReplayLayout> Layouts,
    bool Replayed,
    string? Problem);

/// <summary>
/// Reads a settled round's record (game.card_round.record) for the history page (docs/THIET-KE-ADMIN-GAME-BAI.md, step 3), with
/// each game's own transcript type: the bytes are read by the code that wrote them, never by a second reading of the format.
/// Read only: nothing here is written anywhere, and a record that does not read is shown as such, never guessed at.
/// </summary>
public static class CardReplays
{
    /// <summary>The round's record told for the page; null when the game is not a card game of the table frame.</summary>
    /// <param name="parameters">The round's parameters as JSON text (Tiến Lên: whether it was the table's opening round).</param>
    public static CardReplay? Of(short gameId, short format, byte[] record, string parameters)
    {
        ArgumentNullException.ThrowIfNull(record);
        try
        {
            return gameId switch
            {
                6 => OfPoker(format, record),

                // Each version of Tiến Lên (Sunwin's 1, Hitclub's and Go88's 2001 and 3001) played again under its own rules.
                _ when TienLen.TienLenVariants.Find(gameId) is { } tienLen => OfTienLen(tienLen, format, record, parameters),

                // Each version of Sâm Lốc (Sunwin's 2, Hitclub's and Go88's 2002) played again under its own rules.
                _ when SamLoc.SamLocVariants.Find(gameId) is { } samLoc => OfSamLoc(samLoc.Rules, format, record),

                // Each version of Mậu Binh (Sunwin's 4, Hitclub's and Go88's 2004) played again under its own rules.
                _ when MauBinh.MauBinhVariants.Find(gameId) is { } mauBinh => OfMauBinh(mauBinh.Rules, format, record),

                // Each version of Phỏm (Sunwin's 8, Hitclub's and Go88's 2008) played again under its own rules.
                _ when Phom.PhomVariants.Find(gameId) is { } phom => OfPhom(phom.Rules, format, record),

                // Each version of Liêng (Sunwin's 5, Hitclub's and Go88's 2005) played again under its own rules.
                _ when Lieng.LiengVariants.Find(gameId) is { } lieng => OfLieng(lieng.Rules, format, record),

                // Each version of Xì Tố (Sunwin's 7, Hitclub's and Go88's 2007) played again under its own rules.
                _ when XiTo.XiToVariants.Find(gameId) is { } xiTo => OfXiTo(xiTo.Rules, format, record),

                // Catte (603): one version, the family's rules.
                CatteGameId => OfCatte(format, record),

                // Cào Rùa (604): one version, the family's rules.
                CaoRuaGameId => OfCaoRua(format, record),
                _ => null,
            };
        }
        catch (Exception e) when (e is FormatException or ArgumentException or InvalidOperationException)
        {
            // The record does not read at all: the page says so, with the reader's own words.
            return Unread($"Bản chép ván không đọc được: {e.Message}");
        }
    }

    // Catte's one game id (Platform.Protocol.Catte.CatteWire.CanonicalGameId; docs/cong/README.md §5).
    private const short CatteGameId = 603;

    // Cào Rùa's one game id (Platform.Protocol.CaoRua.CaoRuaWire.CanonicalGameId; docs/cong/README.md §5).
    private const short CaoRuaGameId = 604;

    private static CardReplay Unread(string problem) => new([], [], null, null, null, null, [], [], Replayed: false, problem);

    private static CardReplay OfTienLen(TienLen.TienLenVariant variant, short format, byte[] record, string parameters)
    {
        var transcript = TienLen.RoundTranscript.Decode(format, record);
        var deal = transcript.Deal.Hands.Select(h => new ReplaySeat(h.Seat, Codes(h.Hand.Select(c => c.Code)), null)).ToList();
        var steps = transcript.Moves
            .Select(m => new ReplayStep(m.Seat, m.Move.IsPass ? "pass" : "play", Codes(m.Move.Cards.Select(c => c.Code)), 0, m.ByMachine, null))
            .ToList();
        var problem = Try(() => transcript.Replay(variant.RulesOf(IsOpening(parameters))));
        return new CardReplay(deal, [], transcript.Deal.FirstSeat, null, null, null, steps, [], problem is null, problem);
    }

    // A Catte round: six cards a seat, then one card a step, face up or face down; an instant win has no step.
    private static CardReplay OfCatte(short format, byte[] record)
    {
        var transcript = Catte.RoundTranscript.Decode(format, record);
        var deal = transcript.Deal.Hands.Select(h => new ReplaySeat(h.Seat, Codes(h.Hand.Select(c => c.Code)), null)).ToList();
        var steps = transcript.Moves
            .Select(m => new ReplayStep(m.Seat, m.Move.FaceUp ? "play" : "down", [m.Move.Card.Code], 0, m.ByMachine, null))
            .ToList();
        var problem = Try(() => transcript.Replay());
        return new CardReplay(deal, [], transcript.Deal.FirstSeat, null, null, null, steps, [], problem is null, problem);
    }

    // A Cào Rùa round: three cards a seat; every card a seat turned over, one a step, in the order the round saw them (a card left face
    // down until the clock ran out has no step: the result showed it); then, after a tie at the top, the cards the tied seats drew
    // from the stock, a round of draws at a time — the deal's alone (RoundOutcome.Of), as the settlement paid it.
    private static CardReplay OfCaoRua(short format, byte[] record)
    {
        var transcript = CaoRua.RoundTranscript.Decode(format, record);
        var deal = transcript.Deal.Hands.Select(h => new ReplaySeat(h.Seat, Codes(h.Cards.Select(c => c.Code)), null)).ToList();
        var turned = transcript.Reveals.Select(r => new ReplayStep(r.Seat, "flip", [r.Card.Code], 0, false, 0));
        var drawn = CaoRua.RoundOutcome.Of(transcript.Deal).ExtraRounds
            .SelectMany((round, at) => round.Select(d => new ReplayStep(d.Seat, "extraDraw", [d.Card.Code], 0, false, at + 1)));
        var problem = Try(() => transcript.Replay());
        return new CardReplay(deal, [], null, null, null, null, [.. turned, .. drawn], [], problem is null, problem);
    }

    private static CardReplay OfSamLoc(SamLoc.SamLocRules rules, short format, byte[] record)
    {
        var transcript = SamLoc.SamLocRoundTranscript.Decode(format, record);
        var deal = transcript.Deal.Hands.Select(h => new ReplaySeat(h.Seat, Codes(h.Hand.Select(c => c.Code)), null)).ToList();
        var steps = transcript.Moves
            .Select(m => new ReplayStep(
                m.Seat,
                m.Move.Kind switch
                {
                    SamLoc.MoveKind.Pass => "pass",
                    SamLoc.MoveKind.Play => "play",
                    SamLoc.MoveKind.Decline => "decline",
                    SamLoc.MoveKind.Declare => "declare",
                    var other => other.ToString(),
                },
                Codes(m.Move.Cards.Select(c => c.Code)),
                0,
                m.ByMachine,
                null))
            .ToList();
        var problem = Try(() => transcript.Replay(rules));
        return new CardReplay(deal, [], transcript.Deal.FirstSeat, null, null, null, steps, [], problem is null, problem);
    }

    private static CardReplay OfPhom(Phom.PhomRuleSet rules, short format, byte[] record)
    {
        var transcript = Phom.RoundTranscript.Decode(format, record);
        var deal = transcript.Deal.Hands.Select(h => new ReplaySeat(h.Seat, Codes(h.Hand.Select(c => c.Code)), null)).ToList();

        // A draw takes the stock's next card (Round.TakeDraw: Stock[0]) and an eat the last card discarded: the record keeps
        // neither, as the rules do not need them; the page does, to show which card went into the hand.
        var stock = transcript.Deal.Stock;
        var drawn = 0;
        int? lastDiscard = null;
        var steps = new List<ReplayStep>(transcript.Moves.Length);
        foreach (var (seat, move, byMachine) in transcript.Moves)
        {
            IReadOnlyList<int> cards = Codes(move.Cards.Select(c => c.Code));
            switch (move.Kind)
            {
                case Phom.MoveKind.Draw:
                    cards = drawn < stock.Length ? [stock[drawn].Code] : [];
                    drawn++;
                    break;
                case Phom.MoveKind.Eat:
                    cards = lastDiscard is { } eaten ? [eaten] : [];
                    lastDiscard = null;
                    break;
                case Phom.MoveKind.Discard:
                    lastDiscard = cards.Count == 1 ? cards[0] : null;
                    break;
            }

            steps.Add(new ReplayStep(seat, KindOf(move.Kind), cards, 0, byMachine, null));
        }

        var problem = Try(() => transcript.Replay(rules));
        return new CardReplay(deal, Codes(stock.Select(c => c.Code)), transcript.Deal.FirstSeat, null, null, null, steps, [], problem is null, problem);

        static string KindOf(Phom.MoveKind kind) => kind switch
        {
            Phom.MoveKind.Draw => "draw",
            Phom.MoveKind.Eat => "eat",
            Phom.MoveKind.Lay => "lay",
            Phom.MoveKind.Send => "send",
            Phom.MoveKind.Discard => "discard",
            Phom.MoveKind.Declare => "declare",
            var other => other.ToString(),
        };
    }

    private static CardReplay OfMauBinh(MauBinh.IMauBinhRules rules, short format, byte[] record)
    {
        if (format != MauBinh.RoundTranscript.Format)
        {
            return Unread($"Bản chép ván Mậu Binh dạng {format} không đọc ở đây (chỉ dạng {MauBinh.RoundTranscript.Format}).");
        }

        if (MauBinh.RoundTranscript.Decode(record, rules) is not { } transcript)
        {
            return Unread("Bản chép ván Mậu Binh không đọc được.");
        }

        var deal = transcript.Deal.Hands.Select(h => new ReplaySeat(h.Seat, Codes(h.Cards.Select(c => c.Code)), null)).ToList();
        var layouts = transcript.Plays
            .Select(p => new ReplayLayout(
                p.Seat,
                Codes(p.Arrangement.Back.Select(c => c.Code)),
                Codes(p.Arrangement.Middle.Select(c => c.Code)),
                Codes(p.Arrangement.Front.Select(c => c.Code)),
                p.Natural is { } natural ? (int)natural : null,
                transcript.Arranged.Contains(p.Seat)))
            .ToList();

        // Mậu Binh keeps no moves but the last layout of each seat: there is nothing to play again step by step.
        return new CardReplay(deal, [], null, null, null, null, [], layouts, Replayed: true, null);
    }

    private static CardReplay OfLieng(Lieng.LiengRuleSet rules, short format, byte[] record)
    {
        if (format != Lieng.LiengRoundTranscript.Format)
        {
            return Unread($"Bản chép ván Liêng dạng {format} không đọc ở đây (chỉ dạng {Lieng.LiengRoundTranscript.Format}).");
        }

        var transcript = Lieng.LiengRoundTranscript.Decode(record, rules);
        var setup = transcript.Setup;
        var deal = setup.Deal.Hands.Select(h => new ReplaySeat(h.Seat, Codes(h.Hand.Cards.Select(c => c.Code)), setup.Chips[h.Seat])).ToList();
        var steps = transcript.Steps
            .Select(s => new ReplayStep(
                s.Kind == Lieng.StepKind.OpenBetting ? null : s.Seat,
                s.Kind switch
                {
                    Lieng.StepKind.Check => "check",
                    Lieng.StepKind.Call => "call",
                    Lieng.StepKind.Raise => "raise",
                    Lieng.StepKind.Fold => "fold",
                    Lieng.StepKind.Show => "show",
                    Lieng.StepKind.OpenBetting => "open",
                    var other => other.ToString(),
                },
                Codes(s.Cards.Select(c => c.Code)),
                s.Extra,
                s.ByMachine,
                null))
            .ToList();
        var problem = Try(() => transcript.Replay());
        return new CardReplay(deal, [], setup.FirstSeat, null, null, null, steps, [], problem is null, problem);
    }

    private static CardReplay OfPoker(short format, byte[] record)
    {
        if (format != Poker.PokerRoundTranscript.Format)
        {
            return Unread($"Bản chép ván Poker dạng {format} không đọc ở đây (chỉ dạng {Poker.PokerRoundTranscript.Format}).");
        }

        var transcript = Poker.PokerRoundTranscript.Decode(record);
        var setup = transcript.Setup;
        var deal = setup.Deal.Holes.Select(h => new ReplaySeat(h.Seat, [h.Hole.First.Code, h.Hole.Second.Code], setup.Chips[h.Seat])).ToList();

        // Which street each step leaves the round on: the rules play the record's first steps again, one more each time.
        var streets = Streets(transcript.Steps.Length, k => (int)new Poker.PokerRoundTranscript(setup, transcript.Steps[..k]).Replay().Street);
        var steps = transcript.Steps
            .Select((s, i) => new ReplayStep(
                s.Kind == Poker.StepKind.RunOut ? null : s.Seat,
                s.Kind switch
                {
                    Poker.StepKind.Check => "check",
                    Poker.StepKind.Call => "call",
                    Poker.StepKind.Raise => "raise",
                    Poker.StepKind.Fold => "fold",
                    Poker.StepKind.RunOut => "runout",
                    var other => other.ToString(),
                },
                [],
                s.Extra,
                s.ByMachine,
                streets.Problem is null ? streets.After[i] : null))
            .ToList();
        var problem = streets.Problem ?? Try(() => transcript.Replay());
        return new CardReplay(
            deal,
            Codes(setup.Deal.Board.Select(c => c.Code)),
            null,
            setup.Button,
            setup.SmallBlindSeat,
            setup.BigBlindSeat,
            steps,
            [],
            problem is null,
            problem);
    }

    private static CardReplay OfXiTo(XiTo.XiToRuleSet rules, short format, byte[] record)
    {
        if (format != XiTo.XiToRoundTranscript.Format)
        {
            return Unread($"Bản chép ván Xì Tố dạng {format} không đọc ở đây (chỉ dạng {XiTo.XiToRoundTranscript.Format}).");
        }

        var transcript = XiTo.XiToRoundTranscript.Decode(record, rules);
        var setup = transcript.Setup;
        var deal = setup.Deal.Seats.Select(s => new ReplaySeat(s.Seat, Codes(s.Cards.Select(c => c.Code)), setup.Chips[s.Seat])).ToList();
        var streets = Streets(transcript.Steps.Length, k => new XiTo.XiToRoundTranscript(setup, transcript.Steps[..k]).Replay().Street);
        var steps = transcript.Steps
            .Select((s, i) => new ReplayStep(
                s.Kind == XiTo.StepKind.RevealTimeout ? null : s.Seat,
                s.Kind switch
                {
                    XiTo.StepKind.Check => "check",
                    XiTo.StepKind.Call => "call",
                    XiTo.StepKind.Raise => "raise",
                    XiTo.StepKind.Fold => "fold",
                    XiTo.StepKind.Reveal => "reveal",
                    XiTo.StepKind.RevealTimeout => "revealTimeout",
                    var other => other.ToString(),
                },
                s.Card is { } card ? [card.Code] : [],
                s.Extra,
                s.ByMachine,
                streets.Problem is null ? streets.After[i] : null))
            .ToList();
        var problem = streets.Problem ?? Try(() => transcript.Replay());
        return new CardReplay(deal, [], null, null, null, null, steps, [], problem is null, problem);
    }

    // What `streetAfter(k)` says after each of the first k steps, k = 1..count; the first refusal ends it with a problem.
    private static (int[] After, string? Problem) Streets(int count, Func<int, int> streetAfter)
    {
        var after = new int[count];
        for (var k = 1; k <= count; k++)
        {
            var at = k;
            if (Try(() => after[at - 1] = streetAfter(at)) is { } problem)
            {
                return (after, $"Bước {k}: {problem}");
            }
        }

        return (after, null);
    }

    // The rules playing the record again: null when they took every step, else why not.
    private static string? Try(Action replay)
    {
        try
        {
            replay();
            return null;
        }
        catch (Exception e) when (e is FormatException or ArgumentException or InvalidOperationException)
        {
            return $"Luật không chơi lại được bản chép: {e.Message}";
        }
    }

    private static string? Try<T>(Func<T> replay) => Try(() => { _ = replay(); });

    private static bool IsOpening(string parameters)
    {
        using var json = JsonDocument.Parse(parameters);
        return json.RootElement.ValueKind == JsonValueKind.Object
            && json.RootElement.TryGetProperty("opening", out var opening)
            && opening.ValueKind == JsonValueKind.True;
    }

    private static ImmutableArray<int> Codes(IEnumerable<int> codes) => [.. codes];
}
