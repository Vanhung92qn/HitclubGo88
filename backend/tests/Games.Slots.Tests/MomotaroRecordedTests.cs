using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Games.Slots.Cc30;
using Games.Slots.Momotaro;

namespace Games.Slots.Tests;

/// <summary>
/// The session the old server played for Momotaro's tutorial (TutorialData9812VND.json, the client's own file: one session of 9 frames, bet "90",
/// a paid spin that fills the Oni bar, then a free game against the Oni King — a dog's respin in it — that ends in the GRAND; docs/HOP-DONG-
/// SLOT-CC30-RESPIN.md §4.8), read again by the rules from the grids it recorded and the draws it shows (the monkeys' and the pheasants'): every
/// skill, every line and its multiplier, the Oni King's blows and hearts, and every amount, the same.
/// </summary>
public sealed class MomotaroRecordedTests
{
    private const string Sha256 = "675f57011ae38435fc23583350164b1378c06eb96edc953bc2a8bc2ddbb40852";

    private static readonly byte[] Bytes = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "TestData", "TutorialData9812VND.json"));

    private static readonly JsonObject[] Frames =
        [.. JsonNode.Parse(Bytes)!.AsArray()[0]!.AsArray().Select(frame => frame!["9812"]!["data"]!.AsObject())];

    // bId "90": a line bet of 20,000, 500,000 a spin.
    private const long LineBet = 20_000;

    [Fact]
    public void The_recording_is_the_clients_own_file_byte_for_byte()
    {
        Assert.Equal(Sha256, Convert.ToHexStringLower(SHA256.HashData(Bytes)));
        Assert.Equal(9, Frames.Length);
        Assert.Equal(Enumerable.Range(1, 9), Frames.Select(frame => frame["v"]!.GetValue<int>()));
        Assert.All(Frames, frame => Assert.Equal("90", frame["bId"]!.GetValue<string>()));
    }

    /// <summary>The skills of every frame from the grid as drawn and the recorded draws: the grid the lines read, the multipliers, the slain.</summary>
    [Fact]
    public void The_skills_make_every_recorded_grid_from_the_grid_as_drawn()
    {
        foreach (var (frame, at) in Frames.Select((frame, at) => (frame, at)))
        {
            var deeds = MomotaroSkills.Apply(Drawn(frame), new Recorded(frame));
            var label = $"v {at + 1}";
            Assert.True(Codes(deeds.Grid).SequenceEqual(Strings(frame, "mx")), $"{label}: mx {string.Join(',', Codes(deeds.Grid))}");
            Assert.Equal(Set(Strings(frame, "mul")), Set(deeds.Multipliers.Select(entry => $"{entry.Key}:{entry.Value}")));
            Assert.Equal(Text(frame, "aWMD"), deeds.Slashed.Count == 0 ? null : "K4:" + string.Join(';', deeds.Slashed));
            Assert.Equal(Set(Text(frame, "aOK")?.Split(';') ?? []), Set(deeds.Attacks.Select(strike => $"{strike.Code}:{strike.Damage}")));
            Assert.Equal(frame["dOKH"]?.GetValue<int>() ?? 0, deeds.Damage);
            if (frame["s"]!.GetValue<int>() == 1)
            {
                // The paid game counts its slain toward the bar (iOP); the free game's go uncounted.
                Assert.Equal(frame["iOP"]?.GetValue<int>() ?? 0, deeds.Slain);
            }

            Assert.Equal(Deed(Text(frame, "aMD")), deeds.Monkeys.Select(Deed).SingleOrDefault());
            Assert.Equal(Deed(Text(frame, "aPD")), deeds.Pheasants.Select(Deed).SingleOrDefault());
        }
    }

    [Fact]
    public void Every_frame_pays_the_lines_the_rules_read_from_its_grid_with_their_multipliers()
    {
        var read = 0;
        foreach (var (frame, at) in Frames.Select((frame, at) => (frame, at)))
        {
            var grid = Strings(frame, "mx").Select(MomotaroSymbols.Of).ToArray();
            var multipliers = Strings(frame, "mul").Select(entry => entry.Split(':')).ToDictionary(pair => int.Parse(pair[0], CultureInfo.InvariantCulture), pair => int.Parse(pair[1], CultureInfo.InvariantCulture));
            var king = frame["oKM"]?.GetValue<int>() ?? 0;
            var lines = MomotaroSymbols.LinesOf(grid, multipliers, king);
            var told = lines.Select(line => Pl(line, grid, multipliers, king)).Order(StringComparer.Ordinal).ToList();
            Assert.True(Strings(frame, "pl").Order(StringComparer.Ordinal).SequenceEqual(told), $"v {at + 1}: {string.Join(" | ", told)}");
            Assert.Equal(frame["wa"]?.GetValue<long>() ?? 0, lines.Sum(line => line.Value) * LineBet);
            read += lines.Count;
        }

        // 98 lines over the nine frames: a reading that looked at nothing would pass with none.
        Assert.Equal(98, read);
    }

    /// <summary>
    /// The session again, step by step, through the game's own steps from each recorded grid and draw: the level's bar from 9 (the client's
    /// tutorial, BET9:81-91) to 10 and the free game, the King's jumps, hearts, multiplier and the spins its marks add, the dog's respin, every
    /// amount — paid game, free spins, respins — and the GRAND.
    /// </summary>
    [Fact]
    public void The_rules_play_the_recorded_session_again_to_the_last_coin()
    {
        var bet = MomotaroGame.Ladder.Of("90")!.Value;
        Assert.Equal((LineBet, 500_000L), (bet.Coin, bet.TotalBet));
        var first = Frames[0];
        var step = MomotaroGame.PaidGame(bet, PlayCommand.NormalSpin, MomotaroGame.NewSession(bet, 9, false), MomotaroSkills.Apply(Drawn(first), new Recorded(first)), OutcomeSource.Drawn, false);
        var pool = MomotaroGame.Pools.Seed(JackpotTier.Grand, bet) + MomotaroGame.Pools.Contribution(JackpotTier.Grand, bet);
        Assert.Equal(400_005_000, pool);
        long sessionWon = 0;
        for (var at = 0; at < Frames.Length; at++)
        {
            var frame = Frames[at];
            if (at > 0)
            {
                var session = MomotaroGame.Read(step.State);
                var deeds = MomotaroSkills.Apply(Drawn(frame), new Recorded(frame));
                step = step.Next switch
                {
                    PlayCommand.FreeSpin => MomotaroGame.FreeStep(bet, PlayCommand.FreeSpin, session, deeds, session.Free!.King),
                    PlayCommand.Respin => MomotaroGame.FreeStep(bet, PlayCommand.Respin, session, deeds, null),
                    _ => throw new InvalidOperationException($"v {at + 1} follows a step that asked for nothing."),
                };
            }

            var shown = MomotaroGame.ReadShown(step.Shown);
            var after = shown.After;
            var label = $"v {at + 1}";
            Assert.True(Long(frame, "wa") == step.Won, label);
            Assert.True((frame["rRe"] is not null) == (step.Next == PlayCommand.Respin), label);
            Assert.True((frame["isF"]!.GetValue<string>() == "T") == (step.Next is null), label);
            Assert.True(Long(frame, "fg") == shown.FreeSpinsWon, label);
            Assert.True(Long(frame, "rta") == after.Respins, label);
            sessionWon += step.Won + (step.Pop is null ? 0 : pool);
            Assert.True(Long(frame, "wat") == sessionWon, label);
            Assert.True((frame["jp"] is not null) == (step.Pop is not null), label);
            if (frame["s"]!.GetValue<int>() == 1)
            {
                Assert.Equal(Text(frame, "oP"), after.Progress.ToString(CultureInfo.InvariantCulture));
                Assert.Equal(Long(frame, "cna"), bet.Pay(after.NormalCoins));
                continue;
            }

            var free = after.Free!;
            Assert.True(Long(frame, "fRe") == free.Left, label);
            Assert.True(Long(frame, "fta") == free.Total, label);
            Assert.Equal(Text(frame, "oKH"), free.Hearts.ToString(CultureInfo.InvariantCulture));
            Assert.True(Long(frame, "oKM") == shown.KingMultiplier, label);
            Assert.True(Long(frame, "dOKH") == shown.Deeds.Damage, label);
            Assert.True(Long(frame, "tfa") == bet.Pay(free.TotalCoins), label);
            Assert.True(Long(frame, "cfa") == bet.Pay(free.SpinCoins), label);
            Assert.True(Long(frame, "fa") == (step.Next is null || frame["s"]!.GetValue<int>() == 2 ? bet.Pay(free.WonCoins) : 0), label);
            if (shown.KingBefore is { } before)
            {
                Assert.Equal(Text(frame, "oKMD"), $"{free.King.Row - before.Row};{free.King.Reel - before.Reel}");
            }
        }

        Assert.Equal(1_010_805_000, sessionWon);
    }

    private static long Long(JsonObject frame, string key) => frame[key] switch
    {
        null => 0,
        JsonValue value when value.TryGetValue<long>(out var number) => number,
        var text => long.Parse(text.GetValue<string>(), CultureInfo.InvariantCulture),
    };

    private static string Pl(LinePay line, MomotaroSymbol[] grid, IReadOnlyDictionary<int, int> multipliers, int king)
    {
        var symbol = (MomotaroSymbol)line.Symbol == MomotaroSymbol.Hero ? grid[line.Cells[0]] : (MomotaroSymbol)line.Symbol;
        return string.Create(
            CultureInfo.InvariantCulture,
            $"{line.Line};{line.Count};{line.Value * LineBet}.0000;{MomotaroSymbols.Code(symbol)};{MomotaroSymbols.MultiplierOf(line, grid, multipliers, king)}");
    }

    private static MomotaroSymbol[] Drawn(JsonObject frame) => [.. Strings(frame, frame["mx0"] is null ? "mx" : "mx0").Select(MomotaroSymbols.Of)];

    private static IEnumerable<string> Codes(IEnumerable<MomotaroSymbol> grid) => grid.Select(MomotaroSymbols.Code);

    private static string[] Strings(JsonObject frame, string key) => frame[key] is JsonArray array ? [.. array.Select(item => item!.GetValue<string>())] : [];

    private static string? Text(JsonObject frame, string key) => frame[key]?.GetValue<string>();

    private static SortedSet<string> Set(IEnumerable<string> items) => new(items, StringComparer.Ordinal);

    // A deed as a set of what it names: its side and rows, the cells it did, the cells it reached — the recording orders them its own way.
    private static string? Deed(string? told)
    {
        if (told is null)
        {
            return null;
        }

        var (head, tail) = (told[..told.IndexOf('-', StringComparison.Ordinal)], told[(told.IndexOf('-', StringComparison.Ordinal) + 1)..]);
        var side = head[..head.IndexOf(':', StringComparison.Ordinal)];
        var first = head[(head.IndexOf(':', StringComparison.Ordinal) + 1)..];
        return side == "L" || side == "R"
            ? $"{side}|{first}|{string.Join(';', Set(tail.Split(';')))}"
            : $"{side}|{string.Join(';', Set(first.Split(';')))}|{string.Join(';', Set(tail.Split(';')))}";
    }

    private static string Deed(MonkeyDeed deed) => Deed(deed.ToString())!;

    private static string Deed(PheasantDeed deed) => Deed(deed.ToString())!;

    /// <summary>The draws a frame shows: the monkey's side, kind and cells, the pheasant's side and rows.</summary>
    private sealed class Recorded(JsonObject frame) : IMomotaroChoices
    {
        private readonly string? _monkey = frame["aMD"]?.GetValue<string>();
        private readonly string? _pheasant = frame["aPD"]?.GetValue<string>();
        private readonly string[] _grid = Strings(frame, "mx");

        public MomotaroSide MonkeySide(int cell) => SideOf(_monkey!);

        public MomotaroSymbol MonkeyKind(int cell) =>
            Turned().Select(target => MomotaroSymbols.Of(_grid[target])).FirstOrDefault(symbol => MomotaroSymbols.IsPlain(symbol), MomotaroSymbol.Peach);

        public bool MonkeyTurns(int cell, int target) => Turned().Contains(target);

        public MomotaroSide PheasantSide(int cell) => SideOf(_pheasant!);

        public int PheasantSecondRow(int cell, IReadOnlyList<int> rows)
        {
            var pheasant = _pheasant!;
            var told = pheasant[2..pheasant.IndexOf('-', StringComparison.Ordinal)].Split(';');
            var second = int.Parse(told[1], CultureInfo.InvariantCulture);
            Assert.Contains(second, rows);
            return second;
        }

        private int[] Turned() => _monkey is null
            ? []
            : [.. _monkey[2.._monkey.IndexOf('-', StringComparison.Ordinal)].Split(';', StringSplitOptions.RemoveEmptyEntries).Select(text => int.Parse(text, CultureInfo.InvariantCulture))];

        private static MomotaroSide SideOf(string told) => told[0] switch { 'L' => MomotaroSide.Left, 'R' => MomotaroSide.Right, _ => MomotaroSide.Full };
    }
}
