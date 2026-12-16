using Games.LoDe.Md5;

namespace Games.LoDe.Tests;

/// <summary>The commitment of a Siêu Tốc MD5 draw (2303; docs/cong/go88/HOP-DONG-LO-DE.md §7): the string, its md5, the key.</summary>
public sealed class LoDeMd5CommitmentTests
{
    private const string Key = "0123456789ABCDEFGHIJKLMNOPQRSTUV";

    [Fact]
    public void The_origin_is_the_draw_key_the_27_numbers_in_braces_and_the_key()
    {
        Assert.Equal(
            "#20261216-0754{74175-18190-62731-30468-95839-63573-61608-11741-53427-95088-4748-4683-0750-5861-5728-8517-1385-6152-3575-1561-001-997-249-58-30-05-41}"
            + Key,
            LoDeMd5Commitment.Origin("20261216-0754", TestSheets.North28Oct2026, Key));
    }

    /// <summary>Computed outside .NET (Python's hashlib over the same string): the client's player recomputes it the same way.</summary>
    [Fact]
    public void The_md5_is_the_lowercase_hex_of_the_origin_s_utf8_bytes()
    {
        Assert.Equal(
            "eed6b6ba4322260289fa26fd37bcc370",
            LoDeMd5Commitment.Md5Of(LoDeMd5Commitment.Origin("20261216-0754", TestSheets.North28Oct2026, Key)));
    }

    [Fact]
    public void Only_a_northern_sheet_and_a_whole_key_make_an_origin()
    {
        Assert.Throws<ArgumentException>(() => LoDeMd5Commitment.Origin("20261216-0754", TestSheets.CanTho28Oct2026, Key));
        Assert.Throws<ArgumentException>(() => LoDeMd5Commitment.Origin("20261216-0754", TestSheets.North28Oct2026, Key[..31]));
        Assert.Throws<ArgumentException>(() => LoDeMd5Commitment.Origin("20261216-0754", TestSheets.North28Oct2026, Key[..31] + "-"));
    }

    [Fact]
    public void A_drawn_key_is_32_characters_of_the_alphabet_each_from_the_source()
    {
        var source = new Scripted(Enumerable.Range(0, 32).Select(i => (i * 7) % 62));
        var key = LoDeMd5Commitment.DrawKey(source);

        Assert.True(LoDeMd5Commitment.IsKey(key));
        Assert.Equal(string.Concat(Enumerable.Range(0, 32).Select(i => LoDeMd5Commitment.KeyAlphabet[(i * 7) % 62])), key);
        Assert.Equal([.. Enumerable.Repeat(62, 32)], source.Asked);
    }

    private sealed class Scripted(IEnumerable<int> values) : IRandomSource
    {
        private readonly Queue<int> _values = new(values);

        public List<int> Asked { get; } = [];

        public int NextBelow(int exclusiveMax)
        {
            Asked.Add(exclusiveMax);
            return _values.Dequeue();
        }
    }
}
