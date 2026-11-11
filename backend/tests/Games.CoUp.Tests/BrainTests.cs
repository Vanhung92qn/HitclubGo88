using System.Reflection;
using Games.CoUp.Bots;
using static Games.CoUp.Tests.Positions;

namespace Games.CoUp.Tests;

/// <summary>The bots' minds (docs/THIET-KE-CO-UP.md §10), pure: what a seat knows, what each skill plays, and how the skills fare against each other.</summary>
public sealed class BrainTests
{
    /// <summary>🔴 Rule 17: no type a brain reads or is built from carries an arrangement — what nobody may know cannot be handed to a bot.</summary>
    [Fact]
    public void Nothing_a_brain_is_given_can_carry_an_arrangement()
    {
        var types = typeof(SeatSight).Assembly.GetTypes().Where(t => t.Namespace == "Games.CoUp.Bots").ToList();
        Assert.Contains(typeof(SeatSight), types);
        Assert.Contains(typeof(ExpertBrain), types);
        const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
        var touching = types
            .SelectMany(t => t.GetFields(All).Select(f => (Owner: t, Member: f.Name, Type: f.FieldType))
                .Concat(t.GetProperties(All).Select(p => (Owner: t, Member: p.Name, Type: p.PropertyType)))
                .Concat(t.GetMethods(All).SelectMany(m => m.GetParameters().Select(p => (Owner: t, Member: $"{m.Name}({p.Name})", Type: p.ParameterType))
                    .Append((Owner: t, Member: m.Name, Type: m.ReturnType))))
                .Concat(t.GetConstructors(All).SelectMany(c => c.GetParameters().Select(p => (Owner: t, Member: $"ctor({p.Name})", Type: p.ParameterType)))))
            .Where(x => x.Type == typeof(Arrangement))
            .Select(x => $"{x.Owner.Name}.{x.Member}")
            .ToList();
        Assert.Empty(touching);
    }

    /// <summary>
    /// 🔴 The one exception, on purpose (Q21): Siêu cao thủ — and nothing else in the bots' namespace — may be handed the truth of a round
    /// (<see cref="SeatTruth"/>). A Mốc or a Cao thủ that took it would no longer play by what its seat sees.
    /// </summary>
    [Fact]
    public void Only_the_super_expert_is_handed_the_truth()
    {
        var types = typeof(SeatSight).Assembly.GetTypes().Where(t => t.Namespace == "Games.CoUp.Bots").ToList();
        const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
        var takers = types
            .SelectMany(t => t.GetFields(All).Select(f => (Owner: t, Type: f.FieldType))
                .Concat(t.GetProperties(All).Select(p => (Owner: t, Type: p.PropertyType)))
                .Concat(t.GetMethods(All).SelectMany(m => m.GetParameters().Select(p => (Owner: t, Type: p.ParameterType)).Append((Owner: t, Type: m.ReturnType))))
                .Concat(t.GetConstructors(All).SelectMany(c => c.GetParameters().Select(p => (Owner: t, Type: p.ParameterType)))))
            .Where(x => x.Type == typeof(SeatTruth))
            .Select(x => x.Owner)
            .Distinct()
            .ToList();
        Assert.Equal([typeof(SuperExpertBrain)], takers);
        Assert.Equal("SeatTruth(hidden)", SeatTruth.Of(Arrangement.Standard()).ToString());
    }

    [Fact]
    public void The_super_expert_takes_the_face_down_piece_that_really_is_a_chariot()
    {
        // Red's horse on b4 can take either of two face-down black pieces that start as pawns, on a6 and c6: to every seat they look the
        // same; the truth says which one is really a chariot.
        var round = Round.At(Of("rGd0", "rMb4", "bGe9", "b*a6", "b*c6"), Side.Red);
        var sight = Built(round.Board, Side.Red);
        foreach (var chariot in new[] { "a6", "c6" })
        {
            var truth = SeatTruth.Of(Positions.Swapped(chariot, "a9"));
            Assert.Equal(M("b4", chariot), new SuperExpertBrain(truth).Rank(sight, new SeededRandom(1))[0]);
        }
    }

    [Fact]
    public void Giving_never_wins_by_force_while_a_natural_move_is_left_and_never_throws_a_chariot_away()
    {
        // Red can mate at once; giving, it plays something else.
        var mate = Round.At(Of("rGd0", "rXa8", "rXi1", "bGe9"), Side.Red);
        var played = new GiveBrain().Rank(Built(mate.Board, Side.Red), new SeededRandom(1))[0];
        Assert.True(mate.Play(Side.Red, played, Arrangement.Standard()).Accepted);
        Assert.Null(mate.End);

        // A red chariot attacked by a black horse: giving, it does not leave it there for nothing.
        var hanging = Round.At(Of("rGd0", "rXb4", "rPh0", "bGe9", "bMc6"), Side.Red);
        foreach (var seed in Enumerable.Range(1, 10))
        {
            var move = new GiveBrain().Rank(Built(hanging.Board, Side.Red), new SeededRandom(seed))[0];
            var after = hanging.Board.Moved(move.From, move.To, hanging.Board[move.From]!.Value.Kind);
            Assert.False(Moves.Legal(after, Side.Black).Any(m => after[m.To] is { Kind: PieceKind.Chariot, Side: Side.Red }
                                                               && !Moves.IsAttacked(after.Moved(m.From, m.To, after[m.From]!.Value.Kind).Cells, m.To, Side.Red)),
                $"{move} leaves the chariot to be taken for nothing");
        }
    }

    [Fact]
    public void A_seat_does_not_know_its_own_piece_taken_face_down_and_knows_every_piece_it_took()
    {
        var captures = new[]
        {
            new Capture(3, Side.Black, PieceKind.Chariot, true, Sq("a0")), // Red's face-down chariot, taken by Black: Red never saw it
            new Capture(4, Side.Red, PieceKind.Cannon, true, Sq("b7")),   // Black's face-down cannon, taken by Red: Red saw it
            new Capture(6, Side.Black, PieceKind.Horse, false, Sq("c2")),  // Red's face-up horse
        };
        var board = Board.Opening().With(Sq("a0"), null).With(Sq("b7"), null);
        board = board.With(Sq("h0"), null);

        var red = SeatSight.Of(board, Side.Red, captures);
        var black = SeatSight.Of(board, Side.Black, captures);

        Assert.Null(red.Captures[0].Kind);
        Assert.Equal(PieceKind.Cannon, red.Captures[1].Kind);
        Assert.Equal(PieceKind.Chariot, black.Captures[0].Kind);
        Assert.Equal(1, red.UnknownTaken(Side.Red));
        Assert.Equal(0, black.UnknownTaken(Side.Red));
        // Red's unknown kinds: the full set less the face-up horse taken; the chariot taken face down is still one of them for Red.
        Assert.Equal(2, red.Bag(Side.Red)[(int)PieceKind.Chariot]);
        Assert.Equal(1, black.Bag(Side.Red)[(int)PieceKind.Chariot]);
        Assert.Equal(1, red.Bag(Side.Red)[(int)PieceKind.Horse]);
    }

    [Theory]
    [InlineData(BrainSkill.Novice)]
    [InlineData(BrainSkill.Baseline)]
    [InlineData(BrainSkill.Expert)]
    [InlineData(BrainSkill.SuperExpert)]
    [InlineData(null)]
    public void Every_skill_ranks_every_legal_move_and_nothing_else(BrainSkill? skill)
    {
        var random = new SeededRandom(7);
        var round = Round.Start();
        var truth = Arrangement.Shuffle(new SeededRandom(11));
        ICoUpBrain brain = skill switch
        {
            BrainSkill.SuperExpert => new SuperExpertBrain(SeatTruth.Of(truth)),
            null => new GiveBrain(),
            { } plain => Skill(plain),
        };
        for (var ply = 0; ply < 12 && round.End is null; ply++)
        {
            var sight = SeatSight.Of(round.Board, round.ToMove, round.Captures);
            var ranked = brain.Rank(sight, random);
            Assert.Equal(Moves.Legal(round.Board, round.ToMove).OrderBy(m => m.From).ThenBy(m => m.To), ranked.OrderBy(m => m.From).ThenBy(m => m.To));
            Assert.True(ranked.Select(m => round.Play(round.ToMove, m, truth)).First(p => p.Accepted || p.Refused is null).Accepted);
        }
    }

    [Theory]
    [InlineData(BrainSkill.Baseline)]
    [InlineData(BrainSkill.Expert)]
    public void A_searching_skill_ends_the_round_in_one_and_takes_a_chariot_left_hanging(BrainSkill skill)
    {
        // Red's chariots: one holds the eighth rank, the other goes to the tenth — mate.
        var mate = Round.At(Of("rGd0", "rXa8", "rXi1", "bGe9"), Side.Red);
        var played = Skill(skill).Rank(Built(mate.Board, Side.Red), new SeededRandom(1))[0];
        Assert.True(mate.Play(Side.Red, played, Arrangement.Standard()).Accepted);
        // Mate, or no move left to Black at all — which loses too (the rules images LC3).
        Assert.Equal(Side.Red, mate.End?.Winner);

        // A black chariot a red horse can take for nothing.
        var hanging = Round.At(Of("rGd0", "rMc2", "bGe9", "bXb4"), Side.Red);
        Assert.Equal(M("c2", "b4"), Skill(skill).Rank(Built(hanging.Board, Side.Red), new SeededRandom(1))[0]);
    }

    [Fact]
    public void The_same_sight_and_seed_give_the_same_move()
    {
        var round = Round.Start();
        var sight = SeatSight.Of(round.Board, Side.Red, round.Captures);
        Assert.Equal(new BaselineBrain().Rank(sight, new SeededRandom(3))[0], new BaselineBrain().Rank(sight, new SeededRandom(3))[0]);
        Assert.Equal(new ExpertBrain().Rank(sight, new SeededRandom(3))[0], new ExpertBrain().Rank(sight, new SeededRandom(3))[0]);
    }

    /// <summary>
    /// The skills against each other, colours alternating, every game a fresh arrangement (§10: Mốc beats Mới tập in 90 % or more, Cao thủ
    /// beats Mốc in more than 55 %). A few games always; 200 a pairing with COUP_BOT_ARENA=1 (minutes).
    /// </summary>
    [Fact]
    public void The_skills_rank_as_they_are_named()
    {
        var full = Environment.GetEnvironmentVariable("COUP_BOT_ARENA") == "1";
        var games = int.TryParse(Environment.GetEnvironmentVariable("COUP_BOT_ARENA_GAMES"), out var asked) ? asked : 200;
        var low = Arena.Play(new BaselineBrain(), new NoviceBrain(), games: full ? games : 6, seed: 1);
        Assert.True(low.WinRate >= 0.9, $"Mốc against Mới tập: {low}");
        Console.WriteLine($"Mốc against Mới tập: {low}");
        if (full)
        {
            var high = Arena.Play(new ExpertBrain(), new BaselineBrain(), games: games, seed: 2);
            Console.WriteLine($"Cao thủ against Mốc: {high}");
            Assert.True(high.WinRate > 0.55, $"Cao thủ against Mốc: {high}");
        }
    }

    /// <summary>
    /// The levers' brains (D2): Siêu cao thủ, handed the truth of its game, beats Cao thủ clearly; a bot giving its round never wins it —
    /// Mốc beats it every time (measured 2026-11-11: 10 of 10), and a player who barely plays draws with it rather than lose. Minutes:
    /// COUP_BOT_ARENA=1 only (COUP_BOT_ARENA_GAMES, 20 by default).
    /// </summary>
    [Fact]
    public void The_super_expert_wins_and_the_giving_bot_does_not()
    {
        if (Environment.GetEnvironmentVariable("COUP_BOT_ARENA") != "1")
        {
            return;
        }

        var games = int.TryParse(Environment.GetEnvironmentVariable("COUP_BOT_ARENA_GAMES"), out var asked) ? asked : 20;
        var super = Arena.Play(truth => new SuperExpertBrain(SeatTruth.Of(truth)), _ => new ExpertBrain(), games, seed: 6);
        Console.WriteLine($"Siêu cao thủ against Cao thủ: {super}");
        Assert.True(super.WinRate >= 0.7, $"Siêu cao thủ against Cao thủ: {super}");

        var giving = Arena.Play(new GiveBrain(), new BaselineBrain(), games, seed: 7);
        Console.WriteLine($"Nhả against Mốc: {giving}");
        Assert.Equal(0, giving.Wins);
        Assert.True(giving.Losses >= games * 8 / 10, $"Nhả against Mốc: {giving}");

        var weak = Arena.Play(new GiveBrain(), new NoviceBrain(), games, seed: 8);
        Console.WriteLine($"Nhả against Mới tập: {weak}");
        Assert.Equal(0, weak.Wins);
    }

    private static ICoUpBrain Skill(BrainSkill skill) => Brains.Of(skill);

    /// <summary>The sight of a position built by hand: every piece of a side not on the board counted as taken face up by the other.</summary>
    private static SeatSight Built(Board board, Side me)
    {
        var captures = new List<SeenCapture>();
        foreach (var side in new[] { Side.Red, Side.Black })
        {
            foreach (var kind in new[] { PieceKind.Pawn, PieceKind.Advisor, PieceKind.Elephant, PieceKind.Horse, PieceKind.Cannon, PieceKind.Chariot })
            {
                var missing = Pieces.PerSide(kind) - board.Pieces().Count(p => p.Piece.Side == side && p.Piece.Kind == kind);
                captures.AddRange(Enumerable.Repeat(new SeenCapture(side.Other(), kind), missing));
            }
        }

        return SeatSight.Of(board, me, captures);
    }
}

/// <summary>Games between two brains, by the rules: a refused move gives way to the brain's next; 300 plies without an end is a draw.</summary>
internal static class Arena
{
    public sealed record Result(int Wins, int Losses, int Draws)
    {
        public double WinRate => (double)Wins / (Wins + Losses + Draws);

        public override string ToString() => $"{Wins} won, {Losses} lost, {Draws} drawn";
    }

    public static Result Play(ICoUpBrain first, ICoUpBrain second, int games, int seed) => Play(_ => first, _ => second, games, seed);

    /// <summary>Games between brains made for each game from its arrangement — Siêu cao thủ is handed the truth of its own game.</summary>
    public static Result Play(Func<Arrangement, ICoUpBrain> makeFirst, Func<Arrangement, ICoUpBrain> makeSecond, int games, int seed)
    {
        var (wins, losses, draws) = (0, 0, 0);
        var random = new SeededRandom(seed);
        for (var game = 0; game < games; game++)
        {
            var firstSide = game % 2 == 0 ? Side.Red : Side.Black;
            var truth = Arrangement.Shuffle(random);
            var (first, second) = (makeFirst(truth), makeSecond(truth));
            var round = Round.Start();
            for (var ply = 0; ply < 300 && round.End is null; ply++)
            {
                var side = round.ToMove;
                var brain = side == firstSide ? first : second;
                var ranked = brain.Rank(SeatSight.Of(round.Board, side, round.Captures), random);
                if (!ranked.Any(move => round.Play(side, move, truth).Accepted))
                {
                    throw new InvalidOperationException("No move of the brain was taken.");
                }
            }

            if (round.End?.Winner is not { } winner)
            {
                draws++;
            }
            else if (winner == firstSide)
            {
                wins++;
            }
            else
            {
                losses++;
            }
        }

        return new Result(wins, losses, draws);
    }
}
