using System.Collections.Immutable;
using static Games.TienLen.Tests.TestCards;
using static Games.TienLen.Tests.TestRounds;

namespace Games.TienLen.Tests;

/// <summary>
/// A round as it is kept once it is over (docs/THIET-KE-P6.md §5.4 point 6, §5.17): the deal, every move in order, and
/// which moves the machine made for a seat whose time ran out. The server writes its bytes with the settlement; the
/// reconciliation reads them back and plays the round again under the rules. So the bytes are a STORED format: they are
/// pinned here to the byte, every reading of them is canonical, and nothing but a well-formed record is ever read.
/// </summary>
public sealed class RoundTranscriptTests
{
    private const string Spades = "3s 4s 5s 6s 7s 8s 9s 10s Js Qs Ks As 2s";
    private const string Clubs = "3c 4c 5c 6c 7c 8c 9c 10c Jc Qc Kc Ac 2c";

    // Format 1, written out from its description — never produced by the encoder under test.
    private const string Golden =
        "02"                                           // two seats
        + "00" + "080C1014181C2024282C300004"          // seat 0: 3♠ 4♠ … K♠ A♠ 2♠, the weakest card first
        + "03" + "090D1115191D2125292D310105"          // seat 3: 3♣ 4♣ … K♣ A♣ 2♣
        + "03"                                         // seat 3 plays first
        + "0300"                                       // three moves (little-endian)
        + "03" + "03" + "090D11"                       // seat 3 plays three cards: 3♣ 4♣ 5♣
        + "80" + "00"                                  // the machine passes for seat 0
        + "83" + "01" + "15";                          // the machine leads seat 3's lowest card: 6♣

    private static RoundTranscript GoldenTranscript() =>
        new RoundTranscript(new Deal([new SeatHand(0, Cards(Spades)), new SeatHand(3, Cards(Clubs))], firstSeat: 3))
            .With(3, Play("5c 3c 4c"), byMachine: false)
            .With(0, Move.Pass, byMachine: true)
            .With(3, Play("6c"), byMachine: true);

    [Fact]
    public void A_transcript_is_written_as_format_1_says_byte_for_byte()
    {
        var transcript = GoldenTranscript();

        Assert.Equal(1, RoundTranscript.Format);
        Assert.Equal(Golden, Convert.ToHexString(transcript.Encode()));

        // Read back: the same deal, the same moves, the same marks.
        var read = RoundTranscript.Decode(RoundTranscript.Format, Convert.FromHexString(Golden));
        Assert.Equal(transcript.Deal.Hands, read.Deal.Hands);
        Assert.Equal(3, read.Deal.FirstSeat);
        Assert.Equal(
            [new RecordedMove(3, Play("3c 4c 5c"), ByMachine: false), new RecordedMove(0, Move.Pass, ByMachine: true), new RecordedMove(3, Play("6c"), ByMachine: true)],
            read.Moves);
    }

    [Fact]
    public void A_transcript_takes_only_what_can_be_written_and_adding_a_move_leaves_the_one_it_was_added_to_as_it_was()
    {
        var deal = new Deal([new SeatHand(0, Cards(Spades)), new SeatHand(3, Cards(Clubs))], firstSeat: 3);
        var empty = new RoundTranscript(deal);

        var one = empty.With(3, Play("3c"), byMachine: false);

        Assert.Empty(empty.Moves);
        Assert.Single(one.Moves);
        Assert.Same(deal, one.Deal);

        // A move of a seat that was not dealt in, and a "play" of more cards than a hand holds: neither can be a move.
        Assert.Throws<ArgumentException>(() => empty.With(1, Move.Pass, byMachine: false));
        Assert.Throws<ArgumentException>(() => empty.With(3, Move.Play(Cards(Clubs + " 3s")), byMachine: false));
        Assert.Throws<ArgumentException>(() => new RoundTranscript(deal, [new RecordedMove(2, Move.Pass, ByMachine: true)]));

        // A seat number the format has no room for is refused when the transcript is made, not when it is written.
        var far = new Deal([new SeatHand(0, Cards(Spades)), new SeatHand(RoundTranscript.MaximumSeat + 1, Cards(Clubs))], firstSeat: 0);
        Assert.Throws<ArgumentException>(() => new RoundTranscript(far));
        Assert.NotEmpty(new RoundTranscript(new Deal([new SeatHand(0, Cards(Spades)), new SeatHand(RoundTranscript.MaximumSeat, Cards(Clubs))], firstSeat: 0)).Encode());
    }

    [Fact]
    public void Played_again_a_transcript_gives_the_round_it_was_taken_from()
    {
        // (Thirteen spades against thirteen clubs: an instant win of every round but a table's opening one.)
        var replayed = GoldenTranscript().Replay(LightBombsRules.OpeningRound);

        Assert.False(replayed.IsFinished);
        Assert.Equal(Cards("7c 8c 9c 10c Jc Qc Kc Ac 2c"), replayed.HandOf(3));
        Assert.Equal(Cards(Spades), replayed.HandOf(0));
        Assert.Equal((Combo("6c"), 3), (replayed.OnTable, replayed.OnTableSeat));
        Assert.Equal(0, replayed.TurnSeat);
    }

    [Fact]
    public void A_transcript_that_is_not_a_round_under_the_rules_is_not_played_again()
    {
        var deal = new Deal([new SeatHand(0, Cards(Spades)), new SeatHand(3, Cards(Clubs))], firstSeat: 3);

        // A move by the seat that is not to act; a play that does not beat the table; a move after the round is over.
        var outOfTurn = Assert.Throws<InvalidOperationException>(() => new RoundTranscript(deal).With(0, Play("3s"), false).Replay(TestRounds.NoInstantWins));
        Assert.Contains("Move 0", outOfTurn.Message, StringComparison.Ordinal);
        Assert.Contains(nameof(MoveRefusal.NotYourTurn), outOfTurn.Message, StringComparison.Ordinal);

        var tooLow = Assert.Throws<InvalidOperationException>(() => new RoundTranscript(deal).With(3, Play("4c"), false).With(0, Play("3s"), false).Replay(TestRounds.NoInstantWins));
        Assert.Contains("Move 1", tooLow.Message, StringComparison.Ordinal);
        Assert.Contains(nameof(MoveRefusal.DoesNotBeat), tooLow.Message, StringComparison.Ordinal);

        // A move marked as the machine's that is not what the machine plays: the mark, or the move, was changed.
        var notTheMachines = Assert.Throws<InvalidOperationException>(() => new RoundTranscript(deal).With(3, Play("4c"), byMachine: true).Replay(TestRounds.NoInstantWins));
        Assert.Contains("Move 0", notTheMachines.Message, StringComparison.Ordinal);
        var passNotTheMachines = Assert.Throws<InvalidOperationException>(() => new RoundTranscript(deal).With(3, Play("3c"), false).With(0, Play("4s"), byMachine: true).Replay(TestRounds.NoInstantWins));
        Assert.Contains("Move 1", passNotTheMachines.Message, StringComparison.Ordinal);

        // And no message names a card: a record is read by tools whose lines go to logs.
        Assert.All([outOfTurn, tooLow, notTheMachines, passNotTheMachines], fault => Assert.DoesNotContain("♠", fault.Message, StringComparison.Ordinal));
    }

    [Fact]
    public void An_instant_win_is_a_transcript_of_no_move_and_the_list_in_force_is_not_in_it()
    {
        // Seat 0 holds the four twos: an instant win of every round but a table's opening one.
        var deal = DealWith(firstSeat: 1, "2s 2c 2d 2h", "3s");
        var transcript = RoundTranscript.Decode(RoundTranscript.Format, new RoundTranscript(deal).Encode());

        Assert.Empty(transcript.Moves);
        var won = transcript.Replay(LightBombsRules.OtherRounds);
        Assert.Equal((0, InstantWinKind.FourTwos), (won.Outcome!.WinnerSeat, won.Outcome.InstantWin));

        // Under the opening round's list the same deal is played: which list was in force is the round's own parameter,
        // stored beside the record, not in it.
        Assert.False(transcript.Replay(LightBombsRules.OpeningRound).IsFinished);

        // A move recorded after a round that was over at its deal is refused like any other.
        var moved = new RoundTranscript(deal).With(1, Play("3s"), false);
        Assert.Contains(nameof(MoveRefusal.RoundFinished), Assert.Throws<InvalidOperationException>(() => moved.Replay(LightBombsRules.OtherRounds)).Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// Whole random rounds — two to four players on seats of any number, one move in ten the machine's: written, read
    /// back and played again, each gives the very round it was taken from, and the same settlement.
    /// </summary>
    [Theory]
    [InlineData(2, 400)]
    [InlineData(3, 300)]
    [InlineData(4, 300)]
    public void Every_random_round_written_and_read_back_is_played_again_to_the_same_end(int players, int rounds)
    {
        var random = new Random(20261010 + (31 * players));
        var moves = 0;
        var machineMoves = 0;
        var bytes = 0L;
        var longest = 0;
        for (var round = 0; round < rounds; round++)
        {
            var seats = Enumerable.Range(0, 9).OrderBy(_ => random.Next()).Take(players).ToArray();
            var deal = Deal.Shuffle(seats, new SeededShuffleSource(random.Next()));
            var state = Round.Start(deal, TestRounds.NoInstantWins).State;
            var transcript = new RoundTranscript(deal);
            while (!state.IsFinished)
            {
                var seat = state.TurnSeat!.Value;
                var move = RandomRounds.Choose(state, random, out var timedOut);
                state = Round.Apply(state, seat, move).State;
                transcript = transcript.With(seat, move, timedOut);
                machineMoves += timedOut ? 1 : 0;
            }

            var written = transcript.Encode();
            var read = RoundTranscript.Decode(RoundTranscript.Format, written);
            Assert.Equal(deal.Hands, read.Deal.Hands);
            Assert.Equal(deal.FirstSeat, read.Deal.FirstSeat);
            Assert.Equal(transcript.Moves, read.Moves);
            Assert.Equal(written, read.Encode());

            var replayed = read.Replay(TestRounds.NoInstantWins);
            var outcome = replayed.Outcome ?? throw new Xunit.Sdk.XunitException($"round {round}: played again, the round is not over");
            Assert.Equal(state.Outcome!.WinnerSeat, outcome.WinnerSeat);
            Assert.Equal(state.Outcome.FinishingPlay, outcome.FinishingPlay);
            Assert.Equal(state.Outcome.Hands, outcome.Hands);
            Assert.Equal(state.Outcome.Chops, outcome.Chops);
            var paid = CardCountSettlement.Settle(state.Outcome, stake: 1_000, LightBombsRules.DefaultRakeBasisPoints);
            var again = CardCountSettlement.Settle(outcome, stake: 1_000, LightBombsRules.DefaultRakeBasisPoints);
            Assert.Equal(paid.Seats.Select(seat => (seat.Seat, seat.Net, seat.RakePaid)), again.Seats.Select(seat => (seat.Seat, seat.Net, seat.RakePaid)));
            Assert.Equal((paid.Collected, paid.Rake), (again.Collected, again.Rake));

            moves += transcript.Moves.Length;
            bytes += written.Length;
            longest = Math.Max(longest, written.Length);
        }

        Assert.True(moves > rounds * 10 && machineMoves > rounds, $"{moves} moves, {machineMoves} of them the machine's");

        // What a record costs to keep: a few hundred bytes at the most.
        Assert.True(longest < 512 && bytes / rounds < 256, $"{bytes / rounds} bytes a round, {longest} the longest");
    }

    /// <summary>
    /// Nothing but a well-formed record is read: cut short, a byte too long, a byte changed, or bytes of nowhere — the
    /// reading is refused with a <see cref="FormatException"/>, or it gives a transcript that writes back to exactly
    /// those bytes (the format has ONE spelling for a round). Never another exception, never a round read from a
    /// prefix of another.
    /// </summary>
    [Fact]
    public void Bytes_that_are_not_a_record_are_refused_and_a_record_has_one_spelling()
    {
        var random = new Random(20261010);
        var refused = 0;
        var readAnyway = 0;
        for (var round = 0; round < 60; round++)
        {
            var players = 2 + random.Next(3);
            var deal = Deal.Shuffle([.. Enumerable.Range(0, 4).OrderBy(_ => random.Next()).Take(players)], new SeededShuffleSource(random.Next()));
            var state = Round.Start(deal, TestRounds.NoInstantWins).State;
            var transcript = new RoundTranscript(deal);
            while (!state.IsFinished)
            {
                var seat = state.TurnSeat!.Value;
                var move = RandomRounds.Choose(state, random, out var timedOut);
                state = Round.Apply(state, seat, move).State;
                transcript = transcript.With(seat, move, timedOut);
            }

            var written = transcript.Encode();

            // Every prefix, and one byte more.
            for (var length = 0; length < written.Length; length++)
            {
                Assert.Throws<FormatException>(() => RoundTranscript.Decode(RoundTranscript.Format, written.AsSpan(0, length)));
            }

            Assert.Throws<FormatException>(() => RoundTranscript.Decode(RoundTranscript.Format, [.. written, 0]));

            // One byte changed, anywhere.
            for (var change = 0; change < 400; change++)
            {
                var changed = (byte[])written.Clone();
                var at = random.Next(changed.Length);
                changed[at] = (byte)(changed[at] ^ (1 << random.Next(8)));
                Judge(changed);
            }

            // Bytes of nowhere, some of them shaped like a record's head.
            for (var noise = 0; noise < 50; noise++)
            {
                var bytes = new byte[random.Next(0, 140)];
                random.NextBytes(bytes);
                if (bytes.Length > 0 && noise % 2 == 0)
                {
                    bytes[0] = (byte)(2 + random.Next(3));
                }

                Judge(bytes);
            }
        }

        // Another format number is not read at all.
        Assert.Throws<FormatException>(() => RoundTranscript.Decode(2, Convert.FromHexString(Golden)));
        Assert.Throws<FormatException>(() => RoundTranscript.Decode(0, Convert.FromHexString(Golden)));
        Assert.True(refused > 10_000 && readAnyway > 1_000, $"{refused} refused, {readAnyway} read as another well-formed record");

        void Judge(byte[] bytes)
        {
            RoundTranscript read;
            try
            {
                read = RoundTranscript.Decode(RoundTranscript.Format, bytes);
            }
            catch (FormatException)
            {
                refused++;
                return;
            }

            readAnyway++;
            Assert.Equal(Convert.ToHexString(bytes), Convert.ToHexString(read.Encode()));
        }
    }

    [Theory]
    // The head: no seat, one seat, five seats.
    [InlineData("00")]
    [InlineData("01" + "00" + "080C1014181C2024282C300004" + "00" + "0000")]
    [InlineData("05")]
    // A seat above the format's room; seats not ascending; a seat twice.
    [InlineData("02" + "80" + "080C1014181C2024282C300004" + "03" + "090D1115191D2125292D310105" + "03" + "0000")]
    [InlineData("02" + "03" + "080C1014181C2024282C300004" + "00" + "090D1115191D2125292D310105" + "03" + "0000")]
    [InlineData("02" + "03" + "080C1014181C2024282C300004" + "03" + "090D1115191D2125292D310105" + "03" + "0000")]
    // A card that is no card (52); a hand out of order; a card in two hands.
    [InlineData("02" + "00" + "340C1014181C2024282C300004" + "03" + "090D1115191D2125292D310105" + "03" + "0000")]
    [InlineData("02" + "00" + "0C081014181C2024282C300004" + "03" + "090D1115191D2125292D310105" + "03" + "0000")]
    [InlineData("02" + "00" + "080C1014181C2024282C300004" + "03" + "080D1115191D2125292D310105" + "03" + "0000")]
    // A first seat that was not dealt in.
    [InlineData("02" + "00" + "080C1014181C2024282C300004" + "03" + "090D1115191D2125292D310105" + "01" + "0000")]
    // Moves: a count above what follows (and the most a count can say, with nothing behind it); a move of a seat not
    // dealt in; fourteen cards; cards out of order; a card twice.
    [InlineData("02" + "00" + "080C1014181C2024282C300004" + "03" + "090D1115191D2125292D310105" + "03" + "0200" + "0300")]
    [InlineData("02" + "00" + "080C1014181C2024282C300004" + "03" + "090D1115191D2125292D310105" + "03" + "FFFF")]
    [InlineData("02" + "00" + "080C1014181C2024282C300004" + "03" + "090D1115191D2125292D310105" + "03" + "FFFF" + "0300")]
    [InlineData("02" + "00" + "080C1014181C2024282C300004" + "03" + "090D1115191D2125292D310105" + "03" + "0100" + "0200")]
    [InlineData("02" + "00" + "080C1014181C2024282C300004" + "03" + "090D1115191D2125292D310105" + "03" + "0100" + "030E" + "090D1115191D2125292D31010508")]
    [InlineData("02" + "00" + "080C1014181C2024282C300004" + "03" + "090D1115191D2125292D310105" + "03" + "0100" + "0302" + "0D09")]
    [InlineData("02" + "00" + "080C1014181C2024282C300004" + "03" + "090D1115191D2125292D310105" + "03" + "0100" + "0302" + "0909")]
    public void A_record_that_breaks_the_format_in_one_place_is_refused(string hex)
    {
        Assert.Throws<FormatException>(() => RoundTranscript.Decode(RoundTranscript.Format, Convert.FromHexString(hex)));
    }

    [Fact]
    public void The_moves_of_a_transcript_are_the_array_it_was_given_and_no_default_one()
    {
        var deal = new Deal([new SeatHand(0, Cards(Spades)), new SeatHand(3, Cards(Clubs))], firstSeat: 3);

        Assert.Throws<ArgumentException>(() => new RoundTranscript(deal, default(ImmutableArray<RecordedMove>)));
        Assert.Throws<ArgumentNullException>(() => new RoundTranscript(null!));
    }
}
