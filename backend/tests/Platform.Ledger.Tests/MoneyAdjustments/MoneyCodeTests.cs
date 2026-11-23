using Platform.Infrastructure.MoneyAdjustments;

namespace Platform.Ledger.Tests.MoneyAdjustments;

/// <summary>
/// The transaction code (MoneyCode.cs): one id one code, one code one id, six symbols of its alphabet, nothing that counts — and the codes
/// already shown never change. No database.
/// </summary>
public sealed class MoneyCodeTests
{
    private static readonly long[] Edges = [1, 2, 9, 1_000, 65_535, 65_536, 1L << 29, MoneyCode.MostId - 1, MoneyCode.MostId];

    [Fact]
    public void A_code_reads_back_to_its_id()
    {
        foreach (var id in Enumerable.Range(1, 200_000).Select(i => (long)i).Concat(Edges).Concat(Spread()))
        {
            Assert.True(MoneyCode.TryRead(MoneyCode.Of(id), out var read), $"the code of {id} does not read");
            Assert.Equal(id, read);
        }
    }

    [Fact]
    public void Every_id_has_a_code_of_its_own_written_in_six_symbols_of_the_alphabet()
    {
        Assert.Equal(32, MoneyCode.Alphabet.Distinct().Count());
        Assert.DoesNotContain(MoneyCode.Alphabet, symbol => symbol is '0' or '1' or 'I' or 'O');

        var codes = new HashSet<string>(StringComparer.Ordinal);
        foreach (var id in Enumerable.Range(1, 200_000).Select(i => (long)i).Concat(Edges).Distinct())
        {
            var code = MoneyCode.Of(id);
            Assert.Matches("^[23456789ABCDEFGHJKLMNPQRSTUVWXYZ]{6}$", code);
            Assert.True(codes.Add(code), $"the code {code} of {id} is another id's");
        }
    }

    /// <summary>
    /// The owner's point (2026-11-23): codes do not count. Consecutive ids give codes in no order — about half step up, half down — and no
    /// two neighbours share their first three symbols (by chance: 1 in 32,768).
    /// </summary>
    [Fact]
    public void The_codes_of_consecutive_ids_count_nothing()
    {
        var codes = Enumerable.Range(1, 2_000).Select(id => MoneyCode.Of(id)).ToList();
        var up = codes.Zip(codes.Skip(1), (a, b) => string.CompareOrdinal(a, b) < 0).Count(rising => rising);
        Assert.InRange(up, 850, 1_150);
        Assert.Equal(0, codes.Zip(codes.Skip(1), (a, b) => a.AsSpan(0, 3).SequenceEqual(b.AsSpan(0, 3))).Count(same => same));
    }

    /// <summary>🔴 The codes in the client's histories and in mails name their orders for ever: these must never change.</summary>
    [Theory]
    [InlineData(1L, "DZRQUS")]
    [InlineData(2L, "P2HH47")]
    [InlineData(5L, "N2KMTB")]
    [InlineData(9L, "XFYDE5")]
    [InlineData(1_000L, "8TQQ8K")]
    [InlineData(MoneyCode.MostId, "AYMLC4")]
    public void The_codes_already_shown_never_change(long id, string code) => Assert.Equal(code, MoneyCode.Of(id));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("      ")]
    [InlineData("5JH4X")]
    [InlineData("5JH4XRR")]
    [InlineData("5JH4X0")]
    [InlineData("5JH4X1")]
    [InlineData("5JH4XI")]
    [InlineData("5JH4XO")]
    [InlineData("5JH-XR")]
    [InlineData("#12345")]
    public void What_is_not_a_code_names_no_order(string? text)
    {
        Assert.False(MoneyCode.TryRead(text, out var id));
        Assert.Equal(0, id);
    }

    [Fact]
    public void A_code_reads_in_any_case_with_spaces_around()
    {
        var code = MoneyCode.Of(4_242);
        Assert.True(MoneyCode.TryRead("  " + code.ToLowerInvariant() + " ", out var id));
        Assert.Equal(4_242, id);
    }

    [Theory]
    [InlineData(0L)]
    [InlineData(-1L)]
    [InlineData(MoneyCode.MostId + 1)]
    [InlineData(long.MaxValue)]
    public void No_order_can_have_an_id_with_no_code(long id) => Assert.Throws<ArgumentOutOfRangeException>(() => MoneyCode.Of(id));

    // Ids spread over the whole range, every 2^30 / 4099-th.
    private static IEnumerable<long> Spread()
    {
        for (var id = 7L; id <= MoneyCode.MostId; id += MoneyCode.MostId / 4_099)
        {
            yield return id;
        }
    }
}
