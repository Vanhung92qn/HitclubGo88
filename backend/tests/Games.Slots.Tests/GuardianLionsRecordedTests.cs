using Games.Slots.Cc30;
using Games.Slots.GuardianLions;
using static Games.Slots.GuardianLions.GuardianLionsSymbols;

namespace Games.Slots.Tests;

/// <summary>
/// The session the vendor's server played for the client's tutorial (ktek_slotv3_9775/_frompack/TutorialData9775_VND.json: a
/// paid spin of five Scatters and the free round of twenty-five spins it opened, staked at <c>bId</c> "40"), played again
/// through <see cref="GuardianLionsGame"/> from the boards that server sent. CI has no client repository, so the recorded
/// cells and numbers are copied here; the same recording in USD pays the same in coins, which is how the coin of 125 was read.
///
/// It is what pins everything the rules could not be invented from: the pay table of Info_9.png against the client's own symbol
/// codes, the hundred lines in the order of <c>PAY_LINE_MATRIX</c>, 🔴 the panel's multiplier being read PER LINE and only where
/// a badge lies on the run that paid, the bar's steps 2 · 3 · 5 · 10 taken after the spin's own Scatters are counted, and the
/// GRAND pouring out at the twentieth Scatter with the round's remaining spins still to play.
/// </summary>
public sealed class GuardianLionsRecordedTests
{
    /// <summary>The recording's bet: a coin of 125, so a spin of 5,000 — the fourth of the thirteen levels.</summary>
    private static readonly CoinBet Bet = GuardianLionsGame.Ladder.Of("40")!.Value;

    /// <summary>One recorded free spin: its board, and every number the server told the client after it.</summary>
    /// <param name="Cells">The 48 cells as the wire carries them, one character each, by reel.</param>
    /// <param name="Badges">The cells wearing the panel's multiplier (<c>muliF</c>).</param>
    /// <param name="Multiplier">The panel's multiplier at this spin (<c>mul</c>).</param>
    /// <param name="Left">The free spins left after it (<c>fRe</c>).</param>
    /// <param name="Total">The free spins the round has been given in all (<c>fta</c>).</param>
    /// <param name="Collected">What the lion holds after it (<c>tScC</c>).</param>
    /// <param name="FreeWon">What the round has paid in coins, without the jackpot (<c>fa</c>).</param>
    /// <param name="Won">What this spin paid in coins (<c>wa</c>).</param>
    /// <param name="Pops">Whether the lion poured the GRAND out on this spin (<c>jp</c>).</param>
    /// <param name="Pays">Every line it paid, "line;run;symbol;coins" (<c>pl</c>, its amount divided by the coin).</param>
    private sealed record Frame(
        string Cells, int[] Badges, int Multiplier, int Left, int Total, int Collected, long FreeWon, long Won, bool Pops, string[] Pays);

    /// <summary>The paid spin that opened the recording: five Scatters in the four rows the player saw, and no line paid.</summary>
    private const string PaidCells = "67788AA867788AA8455577722233322222333222444555A6";

    /// <summary>The twenty-five free spins, in the order the server played them.</summary>
    private static readonly Frame[] Free =
    [
        new("8877766622334455223344559994K4552888K77622888K77", [8, 9, 16, 17, 36, 45], 2, 4, 5, 0, 0, 0, false, []),
        new("777999222299KK335577882255778822K8A222338A666555", [4, 9, 16, 17, 24, 25], 3, 5, 7, 2, 75, 75, false, ["18;3;2;25", "23;4;2;50"]),
        new("9555222799933377KK554477KK5544779555222KK9933344", [33, 39], 3, 4, 7, 2, 130, 55, false, ["4;5;7;15", "10;3;7;2", "12;4;7;3", "14;5;7;15", "20;4;7;3", "30;4;7;3", "38;3;7;2", "86;6;9;5", "87;4;9;2", "89;6;9;5"]),
        new("88877722999333449993334499933344777KK8663344KK55", [34, 39], 3, 3, 7, 2, 130, 0, false, []),
        new("444A5556222233332222333322223333222233339KKKA888", [0, 12, 13, 14, 15, 20, 21, 22, 23, 28, 29, 30, 31, 36, 37, 38, 39], 3, 4, 9, 4, 130, 0, false, []),
        new("77766KKK4445559944445555444455554444555544445555", [8, 10, 16, 17, 18, 19, 24, 25, 26, 27, 32, 33, 34, 35, 40, 41, 42, 43], 3, 3, 9, 4, 240, 110, false, ["2;6;5;15", "5;6;5;15", "16;6;5;15", "18;6;5;15", "23;6;5;15", "34;6;5;15", "35;6;5;15", "54;3;5;5"]),
        new("4AA22KK44AA22KK455222KK6555222669988877722288899", [21, 32], 5, 6, 13, 8, 3958, 3718, false, ["1;4;2;50", "2;4;2;250", "3;4;6;3", "5;4;2;250", "6;4;2;50", "7;4;2;50", "8;3;2;125", "9;3;4;50", "10;3;4;10", "12;3;4;10", "13;3;4;10", "15;4;6;3", "16;4;2;250", "17;4;6;15", "18;4;2;50", "19;3;4;50", "21;4;6;3", "22;3;4;50", "23;4;6;3", "24;4;6;3", "25;3;4;10", "26;3;4;50", "27;3;2;25", "28;4;2;50", "29;4;2;50", "31;4;6;3", "32;3;2;25", "33;3;4;50", "34;4;2;50", "35;3;2;125", "36;3;4;10", "37;3;2;125", "38;3;4;10", "39;4;2;50", "40;3;2;125", "41;4;2;50", "42;4;2;50", "43;4;2;50", "44;4;2;50", "45;4;2;50", "46;4;2;250", "47;4;2;50", "48;4;2;50", "49;4;2;250", "50;4;2;50", "51;4;2;50", "52;4;2;50", "53;3;2;125", "54;4;2;50", "55;4;2;50", "62;3;2;25", "65;3;2;25", "66;4;2;50", "67;4;2;250", "69;3;2;25", "70;4;2;50", "84;3;2;25"]),
        new("KK23334K4445556666655599666555996665559966655522", [2, 10], 5, 5, 13, 8, 3958, 0, false, []),
        new("9977553399775533224466KK224466KKK8877766K8887776", [41, 44], 5, 4, 13, 8, 4309, 351, false, ["3;4;3;30", "4;4;3;30", "7;3;5;5", "10;3;3;20", "11;4;3;30", "12;4;3;30", "13;4;3;30", "14;4;3;30", "20;4;3;30", "25;3;3;20", "27;4;5;8", "30;4;3;30", "32;4;5;8", "36;3;3;20", "38;3;3;20", "39;3;5;5", "52;3;5;5"]),
        new("KKK99944KKK55555KKK55555KKK55555KKK55555KKK55555", [2, 7, 8, 9, 10, 16, 17, 18, 24, 26, 32, 40, 41, 42], 5, 3, 13, 8, 22434, 18125, false, ["56;6;K;1000", "57;6;5;75", "58;5;9;15", "59;6;5;75", "61;6;5;75", "64;6;5;75", "68;6;5;75", "71;6;K;1000", "72;6;K;1000", "73;6;K;1000", "74;6;K;1000", "75;6;K;1000", "76;6;5;75", "77;5;9;15", "78;6;5;75", "79;6;5;75", "80;6;5;75", "81;4;9;10", "82;6;5;75", "83;6;5;75", "85;4;9;10", "86;6;K;1000", "87;6;K;1000", "88;6;K;1000", "89;6;K;1000", "90;6;K;1000", "91;6;K;1000", "92;6;K;1000", "93;6;K;1000", "94;6;K;1000", "95;6;K;1000", "96;6;K;1000", "97;6;5;75", "98;6;5;75", "99;6;9;25", "100;6;5;75"]),
        new("3334445533666555777888995577799KAA55KKKKAA55KKKK", [23, 36, 37, 44, 45], 10, 6, 17, 12, 22434, 0, false, []),
        new("4455522222233344222333442223334466AKKK885A666888", [33, 42], 10, 7, 19, 14, 22434, 0, false, []),
        new("66444222333555773335557733355577KKK7778844555999", [11, 12, 13, 19, 20, 21, 27, 28, 29, 35, 47], 10, 6, 19, 14, 22434, 0, false, []),
        new("3334445588777666KKK33399KKK33399KKK33399KKK88777", [16, 17, 18, 24, 25, 26, 32, 33, 34, 40, 47], 10, 5, 19, 14, 22434, 0, false, []),
        new("KKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKK", [0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16, 17, 18, 19, 20, 21, 22, 23, 24, 25, 26, 27, 28, 29, 30, 31, 32, 33, 34, 35, 36, 37, 38, 39, 40, 41, 42, 43, 44, 45, 46, 47], 10, 4, 19, 14, 222434, 200000, false, ["1;6;K;2000", "2;6;K;2000", "3;6;K;2000", "4;6;K;2000", "5;6;K;2000", "6;6;K;2000", "7;6;K;2000", "8;6;K;2000", "9;6;K;2000", "10;6;K;2000", "11;6;K;2000", "12;6;K;2000", "13;6;K;2000", "14;6;K;2000", "15;6;K;2000", "16;6;K;2000", "17;6;K;2000", "18;6;K;2000", "19;6;K;2000", "20;6;K;2000", "21;6;K;2000", "22;6;K;2000", "23;6;K;2000", "24;6;K;2000", "25;6;K;2000", "26;6;K;2000", "27;6;K;2000", "28;6;K;2000", "29;6;K;2000", "30;6;K;2000", "31;6;K;2000", "32;6;K;2000", "33;6;K;2000", "34;6;K;2000", "35;6;K;2000", "36;6;K;2000", "37;6;K;2000", "38;6;K;2000", "39;6;K;2000", "40;6;K;2000", "41;6;K;2000", "42;6;K;2000", "43;6;K;2000", "44;6;K;2000", "45;6;K;2000", "46;6;K;2000", "47;6;K;2000", "48;6;K;2000", "49;6;K;2000", "50;6;K;2000", "51;6;K;2000", "52;6;K;2000", "53;6;K;2000", "54;6;K;2000", "55;6;K;2000", "56;6;K;2000", "57;6;K;2000", "58;6;K;2000", "59;6;K;2000", "60;6;K;2000", "61;6;K;2000", "62;6;K;2000", "63;6;K;2000", "64;6;K;2000", "65;6;K;2000", "66;6;K;2000", "67;6;K;2000", "68;6;K;2000", "69;6;K;2000", "70;6;K;2000", "71;6;K;2000", "72;6;K;2000", "73;6;K;2000", "74;6;K;2000", "75;6;K;2000", "76;6;K;2000", "77;6;K;2000", "78;6;K;2000", "79;6;K;2000", "80;6;K;2000", "81;6;K;2000", "82;6;K;2000", "83;6;K;2000", "84;6;K;2000", "85;6;K;2000", "86;6;K;2000", "87;6;K;2000", "88;6;K;2000", "89;6;K;2000", "90;6;K;2000", "91;6;K;2000", "92;6;K;2000", "93;6;K;2000", "94;6;K;2000", "95;6;K;2000", "96;6;K;2000", "97;6;K;2000", "98;6;K;2000", "99;6;K;2000", "100;6;K;2000"]),
        new("66444222333555773335557733355577666KKK8844555999", [1, 3], 10, 3, 19, 14, 222434, 0, false, []),
        new("7779992222999333557799225577992288AKKK338A666555", [16, 17, 18, 19, 24, 25, 26, 27], 10, 4, 21, 16, 222462, 28, false, ["1;5;9;3", "5;5;9;3", "8;3;9;1", "29;4;9;2", "35;3;9;1", "37;3;9;1", "42;5;9;3", "45;3;9;1", "46;5;9;3", "48;5;9;3", "49;5;9;3", "53;3;9;1", "67;5;9;3"]),
        new("8877766622334455223344559994K4552888K77622888K77", [27, 31], 10, 3, 21, 16, 222462, 0, false, []),
        new("88877722999333449993334499933344K778K8663344K555", [1, 8, 9, 10, 16, 17, 18, 24, 25, 26, 47], 10, 2, 21, 16, 222462, 0, false, []),
        new("8877766622KKKK5522KKKK5599944455288K777622888777", [29, 36], 10, 1, 21, 16, 222555, 93, false, ["1;3;7;2", "2;3;6;2", "5;3;6;2", "6;3;7;2", "8;3;7;2", "16;3;6;2", "28;3;7;2", "29;3;7;2", "34;3;6;2", "35;3;6;2", "37;3;7;2", "40;3;7;2", "41;3;7;2", "42;3;7;2", "43;3;7;2", "44;3;7;2", "45;3;7;2", "46;3;7;2", "47;3;6;2", "48;3;7;2", "49;3;7;2", "50;3;7;2", "51;3;6;2", "53;3;7;2", "54;3;6;2", "55;3;6;2", "56;3;7;2", "57;3;7;2", "58;3;7;2", "59;3;7;2", "60;3;7;2", "61;3;7;2", "62;3;7;2", "63;3;7;2", "64;3;7;2", "65;3;7;2", "66;3;7;2", "67;3;7;2", "68;3;7;2", "69;3;6;2", "70;3;7;2", "72;3;8;1", "76;3;8;1", "79;3;8;1", "80;3;7;2", "82;3;7;2", "83;3;8;1", "84;3;7;2", "97;3;8;1"]),
        new("8887772299KK55AA99KK55AA997779997K788866K3444555", [10, 11, 18, 19, 43], 10, 4, 25, 20, 222925, 370, true, ["41;4;7;30", "43;4;7;30", "56;3;8;10", "57;3;8;10", "58;5;7;50", "59;3;8;10", "60;4;7;30", "62;4;7;30", "63;4;7;30", "66;4;7;30", "70;4;7;30", "72;3;8;10", "76;3;8;10", "79;3;8;10", "80;3;8;10", "83;3;8;10", "84;3;7;20", "97;3;8;10"]),
        new("2223334444455566666KKKKK666KKKKK666KKKKK6665553K", [1, 9, 15], 10, 3, 25, 20, 222925, 0, false, []),
        new("7775559928886664559997KK6667K7995577339955773399", [15, 23], 10, 2, 25, 20, 222925, 0, false, []),
        new("65553339666777449K33666572K299965599KK555599KK55", [6, 26], 10, 1, 25, 20, 222927, 2, false, ["87;3;6;2"]),
        new("777999556444222855K99K7799555KKK99555KKK99555KKK", [4, 9, 17], 10, 0, 25, 20, 222927, 0, false, []),
    ];

    /// <summary>
    /// The whole recording played again: the paid spin opens a round of five spins, and every spin of it pays, counts and
    /// collects exactly what the vendor's server said.
    /// </summary>
    [Fact]
    public void The_recorded_session_pays_and_counts_what_the_vendor_server_said()
    {
        var paid = Spin(PaidCells, [], 1, ShortBoard, free: false);
        Assert.Equal(5, paid.Scatters);
        Assert.Equal(0, paid.WonCoins);

        var step = GuardianLionsGame.Opened(Bet, paid, forced: false, OutcomeSource.Drawn);
        Assert.Equal(PlayCommand.FreeSpin, step.Next);
        var session = GuardianLionsGame.Read(step.State);
        Assert.Equal(GuardianLionsPhase.FreeGame, session.Phase);
        Assert.Equal(5, session.FreeLeft);
        Assert.Equal(5, session.FreeTotal);

        // The lion is emptied as the round opens: the five it collected bought the spins, and it fills again towards the GRAND.
        Assert.Equal(0, session.Collected);

        var pops = 0;
        for (var at = 0; at < Free.Length; at++)
        {
            var frame = Free[at];
            var cells = Read(frame.Cells);

            // The panel's multiplier is the game's own reading of the bar, after this spin's Scatters are counted.
            var multiplier = GuardianLionsSpin.MultiplierAt(session.Collected + SeenScatters(cells, TallBoard));
            Assert.Equal(frame.Multiplier, multiplier);

            var spin = Spin(frame.Cells, frame.Badges, multiplier, TallBoard, free: true);
            Assert.Equal(frame.Won, spin.WonCoins);
            Assert.Equal<IEnumerable<string>>(frame.Pays, [.. spin.Wins.Select(win => $"{win.Line};{win.Run};{NameOf(win.Symbol)};{win.Coins}")]);

            var free = GuardianLionsGame.FreeSpun(session, spin);
            Assert.Equal(Bet.Pay(frame.Won), free.Won);
            if (free.Pop is { } pop)
            {
                pops++;
                Assert.Equal(JackpotTier.Grand, pop.Tier);
                Assert.Equal(GuardianLionsSpin.ScattersForJackpot, frame.Collected);
            }

            Assert.Equal(frame.Pops, free.Pop is not null);

            session = GuardianLionsGame.Read(free.State);
            Assert.Equal(frame.Left, session.FreeLeft);
            Assert.Equal(frame.Total, session.FreeTotal);
            Assert.Equal(frame.Collected, session.Collected);
            Assert.Equal(frame.FreeWon, session.FreeWonCoins);
            Assert.Equal(at == Free.Length - 1 ? GuardianLionsPhase.Finished : GuardianLionsPhase.FreeGame, session.Phase);
        }

        // The GRAND poured out once, on the twentieth Scatter, and the round still played its last four spins.
        Assert.Equal(1, pops);
        Assert.True(session.Popped);
        Assert.Equal(25, session.FreeTotal);
    }

    /// <summary>
    /// 🔴 The multiplier is the line's, not the spin's: the recorded spin of four Scatters pays 57 lines of which some wear the
    /// panel's ×5 and the rest ×1, because a badge multiplies only the lines whose run crosses it.
    /// </summary>
    [Fact]
    public void A_badge_multiplies_only_the_lines_whose_run_crosses_it()
    {
        var frame = Free[6];
        var spin = Spin(frame.Cells, frame.Badges, frame.Multiplier, TallBoard, free: true);
        var table = LinesOf(TallBoard);
        var badged = new HashSet<int>(frame.Badges);
        var multiplied = 0;
        foreach (var win in spin.Wins)
        {
            var on = table.Lit(win).Any(badged.Contains);
            var plain = PayRates.Pay(1, Pays.RateOf(win.Symbol, win.Run));
            Assert.Equal(on ? plain * frame.Multiplier : plain, win.Coins);
            multiplied += on ? 1 : 0;
        }

        // Both readings are on this one board, so neither "always multiply" nor "never multiply" could pass it.
        Assert.Equal(57, spin.Wins.Count);
        Assert.InRange(multiplied, 1, spin.Wins.Count - 1);
    }

    private static GuardianLionsSpin Spin(string cells, int[] badges, int multiplier, int rowSize, bool free) =>
        GuardianLionsSpin.Read(Read(cells), [], badges, rowSize, multiplier, free);

    /// <summary>The 48 cells of a recorded board: the wire's own one-character names, by reel, row 0 at the top.</summary>
    private static short[] Read(string cells)
    {
        Assert.Equal(Cells, cells.Length);
        var read = new short[cells.Length];
        for (var at = 0; at < cells.Length; at++)
        {
            read[at] = Of(cells[at].ToString()) ?? throw new InvalidOperationException($"No symbol named {cells[at]}.");
        }

        return read;
    }
}
