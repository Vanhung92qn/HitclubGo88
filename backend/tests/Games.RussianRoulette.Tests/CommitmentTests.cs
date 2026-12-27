using System.Text.RegularExpressions;

namespace Games.RussianRoulette.Tests;

/// <summary>
/// The commitment published at the open (docs/cong/go88/HOP-DONG-CO-QUAY-NGA.md §7). Two things are pinned here: the hash's formula,
/// which the round table repeats as a CHECK and the reconciliation recomputes, and the text's shape, which is the client's — it
/// parses the string and colours it (scripts/T666/RRUtil.ts:32-44), so a text that stops matching would quietly show as a cut-off
/// line instead of the result.
/// </summary>
public sealed partial class CommitmentTests
{
    [Fact]
    public void The_result_text_is_what_the_clients_parser_reads()
    {
        foreach (var outcome in Outcome.All)
        {
            var key = Commitment.DrawKey(new SeededSource(outcome.JackpotSymbol));
            var text = Commitment.ResultText(1_201, outcome, key);

            var match = ClientParser().Match(text);
            Assert.True(match.Success, text);
            Assert.Equal("1201", match.Groups[1].Value);
            Assert.Equal(key, match.Groups[3].Value);

            // Red when the first bracket holds "red" in lower case, green otherwise — the parser has no other branch.
            var shown = match.Groups[2].Value;
            Assert.Equal(outcome.Winner == Entries.Red, shown.ToLowerInvariant().Contains("red", StringComparison.Ordinal));
            Assert.Contains($"Viên đạn {outcome.Chamber}", shown, StringComparison.Ordinal);

            // What the parser drops is exactly the key's bracket: the player sees the result, the copy button still has it all.
            Assert.Equal(text.Length, match.Index + match.Length);
        }
    }

    [Fact]
    public void The_result_text_reads_as_one_line_a_player_can_hash_again()
    {
        var key = new string('A', Commitment.KeyLength);
        var outcome = Outcome.Of(Entries.Green, 3);

        Assert.Equal(Entries.Red, outcome.Winner);
        Assert.Equal($"#7:___[RED - Viên đạn 3]___[{key}]", Commitment.ResultText(7, outcome, key));
        Assert.Equal($"#7:___[GREEN - Viên đạn 4]___[{key}]", Commitment.ResultText(7, Outcome.Of(Entries.Green, 4), key));
    }

    [Fact]
    public void The_starter_is_not_in_the_text_because_the_invariant_gives_it_back()
    {
        var key = new string('z', Commitment.KeyLength);

        // Two outcomes that differ only in who started cannot exist: the winner and the chamber fix the starter.
        foreach (var outcome in Outcome.All)
        {
            var text = Commitment.ResultText(99, outcome, key);
            var same = Outcome.All.Where(other => Commitment.ResultText(99, other, key) == text).ToList();

            Assert.Equal(outcome, Assert.Single(same));
        }
    }

    [Fact]
    public void The_hash_is_sha256_of_the_text_in_lower_case_hex()
    {
        // A golden vector: the database's CHECK and the reconciliation must agree with this exact string.
        var key = new string('A', Commitment.KeyLength);
        var outcome = Outcome.Of(Entries.Green, 3);
        var text = Commitment.ResultText(7, outcome, key);

        var hash = Commitment.Of(7, outcome, key);

        Assert.Equal($"#7:___[RED - Vi\u00ean \u0111\u1ea1n 3]___[{key}]", text);
        Assert.Equal(Commitment.HashOf(text), hash);
        Assert.Matches("^[0-9a-f]{64}$", hash);
        Assert.Equal("731294dee322c42ce789044921b9f6e75e1a072855c10d646406ca51a7a32093", hash);
    }

    [Fact]
    public void A_different_round_result_or_key_hashes_differently()
    {
        var key = new string('A', Commitment.KeyLength);
        var other = new string('B', Commitment.KeyLength);
        var outcome = Outcome.Of(Entries.Green, 3);

        var hashes = new HashSet<string>
        {
            Commitment.Of(7, outcome, key),
            Commitment.Of(8, outcome, key),
            Commitment.Of(7, Outcome.Of(Entries.Green, 4), key),
            Commitment.Of(7, Outcome.Of(Entries.Red, 3), key),
            Commitment.Of(7, outcome, other),
        };

        Assert.Equal(5, hashes.Count);
    }

    [Fact]
    public void A_key_is_thirty_two_characters_each_drawn_on_its_own()
    {
        var source = new ScriptedSource([.. Enumerable.Repeat(0, Commitment.KeyLength)]);

        var key = Commitment.DrawKey(source);

        Assert.Equal(Commitment.KeyLength, source.Asked);
        Assert.All(source.Bounds, bound => Assert.Equal(Commitment.KeyAlphabet.Length, bound));
        Assert.Equal(new string('0', Commitment.KeyLength), key);
        Assert.True(Commitment.IsKey(key));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("tooshort")]
    [InlineData("AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA")]
    [InlineData("AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA-")]
    public void A_string_that_is_not_a_key_is_refused(string? key)
    {
        Assert.False(Commitment.IsKey(key));
        Assert.Throws<ArgumentException>(() => Commitment.ResultText(1, Outcome.Of(Entries.Green, 1), key!));
    }

    [Fact]
    public void A_round_number_below_one_is_refused()
    {
        var key = new string('A', Commitment.KeyLength);

        Assert.Throws<ArgumentOutOfRangeException>(() => Commitment.ResultText(0, Outcome.Of(Entries.Green, 1), key));
        Assert.Throws<ArgumentOutOfRangeException>(() => Commitment.ResultText(-1, Outcome.Of(Entries.Green, 1), key));
    }

    /// <summary>The client's own expression, copied character for character from scripts/T666/RRUtil.ts:33.</summary>
    [GeneratedRegex(@"^#(\d+):___\[([^\]]+)\](?:___\[([^\]]+)\])?")]
    private static partial Regex ClientParser();
}
