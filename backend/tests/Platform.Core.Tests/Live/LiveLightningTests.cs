using Platform.Core.Live;

namespace Platform.Core.Tests.Live;

/// <summary>
/// A C5 round's lightning in its one form (live-core-11), purely: keys verbatim in ordinal order, whole values 1 … 10 000, the empty
/// string for none; a lightning table's result '&lt;result&gt;|&lt;lightning&gt;', split at its LAST separator (a result may hold one of
/// its own), read back only when exactly in that form — what is not read is never guessed at, so a game's rules pay nothing on it.
/// </summary>
public sealed class LiveLightningTests
{
    [Fact]
    public void The_one_form_orders_the_keys_ordinally_and_keeps_them_verbatim()
    {
        Assert.Equal(
            "straight:15=40,straight:26=50,straight:36=50,straight:5=200",
            LiveLightning.Canonical(Entries(("straight:5", 200), ("straight:15", 40), ("straight:26", 50), ("straight:36", 50))));
        Assert.Equal("", LiveLightning.Canonical([]));
        Assert.Equal("tie=15", LiveLightning.Canonical(Entries(("tie", 15))));
    }

    [Theory]
    [InlineData("Straight:5", 200)] // upper case
    [InlineData("straight 5", 200)] // a space
    [InlineData("straight=5", 200)] // the entry's separator
    [InlineData("straight,5", 200)] // the list's separator
    [InlineData("straight|5", 200)] // the result's separator
    [InlineData("", 200)]
    [InlineData("straight:5", 0)]
    [InlineData("straight:5", -40)]
    [InlineData("straight:5", 10_001)]
    [InlineData("straight:5", 1_000_001)]
    public void A_lightning_with_one_entry_it_cannot_keep_is_none(string key, long value)
    {
        Assert.Null(LiveLightning.Canonical(Entries(("straight:7", 50), (key, value))));
    }

    [Fact]
    public void A_key_twice_too_many_entries_or_too_long_a_lightning_is_none()
    {
        Assert.Null(LiveLightning.Canonical(Entries(("straight:7", 50), ("straight:7", 40))));
        Assert.Null(LiveLightning.Canonical(Enumerable.Range(0, LiveLightning.MostEntries + 1).Select(n => new KeyValuePair<string, long>($"straight:{n}", 40))));
        Assert.NotNull(LiveLightning.Canonical(Enumerable.Range(0, LiveLightning.MostEntries).Select(n => new KeyValuePair<string, long>($"straight:{n}", 40))));
        Assert.Null(LiveLightning.Canonical(Entries((new string('k', LiveLightning.MostKeyLength + 1), 40))));
        Assert.Null(LiveLightning.Canonical(Enumerable.Range(0, LiveLightning.MostEntries).Select(n => new KeyValuePair<string, long>($"{new string('k', 28)}{n:D2}", LiveLightning.MostValue))));
        Assert.Equal("straight:5=10000", LiveLightning.Canonical(Entries(("straight:5", LiveLightning.MostValue))));
    }

    [Fact]
    public void A_lightning_tables_result_reads_back_into_its_result_and_its_entries()
    {
        Assert.True(LiveLightning.TryRead("19|straight:15=40,straight:5=200", out var result, out var lightning));
        Assert.Equal("19", result);
        Assert.Equal([new("straight:15", 40), new("straight:5", 200)], lightning);

        Assert.True(LiveLightning.TryRead("0|", out result, out lightning));
        Assert.Equal("0", result);
        Assert.Empty(lightning);

        Assert.Equal("19|straight:15=40", LiveLightning.Compose("19", "straight:15=40"));

        // A result that holds the separator of its own (Baccarat Long Bảo): split at the last one, read back whole.
        const string LongBao = "s4v5-s1v9|s2v12-s2v8|banker::1.95";
        Assert.Equal($"{LongBao}|either_pair=20", LiveLightning.Compose(LongBao, "either_pair=20"));
        Assert.True(LiveLightning.TryRead($"{LongBao}|either_pair=20", out result, out lightning));
        Assert.Equal(LongBao, result);
        Assert.Equal([new("either_pair", 20)], lightning);
        Assert.True(LiveLightning.TryRead($"{LongBao}|", out result, out lightning));
        Assert.Equal(LongBao, result);
        Assert.Empty(lightning);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("19")] // no lightning: a result from a path that had none
    [InlineData("|straight:5=200")] // no result
    [InlineData("19|straight:5=200|x=")] // the last part no lightning
    [InlineData("19|straight:5=200,straight:15=40")] // out of order
    [InlineData("19|straight:15=040")] // a leading zero
    [InlineData("19|straight:15=40,")] // a trailing comma
    [InlineData("19| straight:15=40")] // a space
    [InlineData("19|straight:15=40,straight:15=40")] // a key twice
    [InlineData("19|straight:15")] // no value
    [InlineData("19|straight:15=0")] // a nothing multiplier
    public void Anything_not_exactly_in_the_one_form_is_not_read(string? resultRaw)
    {
        Assert.False(LiveLightning.TryRead(resultRaw, out var result, out var lightning));
        Assert.Equal("", result);
        Assert.Empty(lightning);
    }

    [Fact]
    public void A_result_is_composed_only_with_a_lightning_in_its_one_form()
    {
        Assert.Throws<ArgumentException>(() => LiveLightning.Compose("19", "straight:5=200,straight:15=40"));
        Assert.Throws<ArgumentException>(() => LiveLightning.Compose("19", "straight:5=10001"));
        Assert.Throws<ArgumentException>(() => LiveLightning.Compose("", "straight:5=200"));
    }

    private static KeyValuePair<string, long>[] Entries(params (string Key, long Value)[] entries) =>
        [.. entries.Select(entry => new KeyValuePair<string, long>(entry.Key, entry.Value))];
}
