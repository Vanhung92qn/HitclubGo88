using Npgsql;
using Platform.Infrastructure.Games.Crowd;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.Crowd;

/// <summary>
/// The crowd's settings, read and changed as a person types them (P7c §14; the operator's command today, the admin pages
/// later): every kind of setting is taken, the database refuses a value out of its bounds, and nothing outside the closed list
/// of settings can be named.
/// </summary>
public sealed class CrowdSettingsStoreTests(PostgresFixture fixture)
{
    private static readonly DateTimeOffset Now = new(2026, 10, 13, 22, 0, 0, TimeSpan.Zero);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Tai_Xius_settings_are_read_as_the_owner_set_them()
    {
        await using var db = await fixture.CreateDatabaseAsync();

        var settings = await new CrowdSettingsStore(db.App).ReadAsync(100, Ct);

        Assert.NotNull(settings);
        Assert.False(settings.Enabled);
        Assert.Equal(2_500, settings.PeakBettors);
        Assert.Equal(5_000_000_000L, settings.CounterCap);
        Assert.Equal(24, settings.HourlyPercent.Count);
        Assert.Equal((short)28, settings.HourlyPercent[5]);
        Assert.Equal("V019", settings.ChangedBy);
    }

    [Fact]
    public async Task A_game_without_a_crowd_has_no_settings()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var store = new CrowdSettingsStore(db.App);

        Assert.Null(await store.ReadAsync(407, Ct));
        Assert.False(await store.SetAsync(407, "enabled", "true", "owner", Now, Ct));
    }

    [Fact]
    public async Task Every_kind_of_setting_is_taken_as_a_person_types_it_and_says_who_changed_it()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var store = new CrowdSettingsStore(db.App);
        var hours = string.Join(',', Enumerable.Range(0, 24).Select(hour => (hour * 4).ToString(System.Globalization.CultureInfo.InvariantCulture)));

        Assert.True(await store.SetAsync(100, "enabled", "true", "owner", Now, Ct));
        Assert.True(await store.SetAsync(100, "counter_cap", "3000000000", "owner", Now, Ct));
        Assert.True(await store.SetAsync(100, "peak_bettors", "1200", "owner", Now, Ct));
        Assert.True(await store.SetAsync(100, "counter_percent", "25", "owner", Now, Ct));
        Assert.True(await store.SetAsync(100, "hourly_percent", hours, "ops", Now.AddMinutes(1), Ct));

        var settings = await store.ReadAsync(100, Ct);
        Assert.NotNull(settings);
        Assert.True(settings.Enabled);
        Assert.Equal(3_000_000_000L, settings.CounterCap);
        Assert.Equal(1_200, settings.PeakBettors);
        Assert.Equal((short)25, settings.CounterPercent);
        Assert.Equal((short)92, settings.HourlyPercent[23]);
        Assert.Equal(("ops", Now.AddMinutes(1)), (settings.ChangedBy, settings.ChangedAt));
    }

    [Fact]
    public async Task Every_setting_shown_as_text_is_taken_back_as_it_is()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var store = new CrowdSettingsStore(db.App);
        var before = await store.ReadAsync(100, Ct);
        Assert.NotNull(before);

        foreach (var key in CrowdSettingsStore.Keys)
        {
            Assert.True(await store.SetAsync(100, key, CrowdSettingsStore.TextOf(before, key), "owner", Now, Ct), key);
        }

        var after = await store.ReadAsync(100, Ct);
        Assert.NotNull(after);
        Assert.Equal(CrowdSettingsStore.Keys.Select(key => CrowdSettingsStore.TextOf(before, key)), CrowdSettingsStore.Keys.Select(key => CrowdSettingsStore.TextOf(after, key)));
        Assert.Equal("62,52,42,33,29,28,30,37,45,53,60,65,68,68,70,73,77,82,88,94,98,100,100,82", CrowdSettingsStore.TextOf(after, "hourly_percent"));
        Assert.Throws<ArgumentException>(() => CrowdSettingsStore.TextOf(after, "changed_by"));
    }

    [Theory]
    [InlineData("counter_cap", "-1")]
    [InlineData("counter_percent", "101")]
    [InlineData("chunk_ms", "100")]
    [InlineData("hourly_percent", "50,50,50")]
    public async Task A_value_out_of_its_bounds_is_refused_by_the_database(string key, string value)
    {
        await using var db = await fixture.CreateDatabaseAsync();

        var error = await Assert.ThrowsAsync<PostgresException>(() => new CrowdSettingsStore(db.App).SetAsync(100, key, value, "owner", Now, Ct));

        Assert.Equal(PostgresErrorCodes.CheckViolation, error.SqlState);
    }

    [Theory]
    [InlineData("enabled", "yes")]
    [InlineData("counter_cap", "5 tỷ")]
    [InlineData("hourly_percent", "62,abc")]
    [InlineData("game_id", "407")]
    [InlineData("changed_by", "someone")]
    [InlineData("enabled = true, counter_cap", "0")]
    public async Task A_value_not_of_its_kind_or_a_name_off_the_list_is_refused_before_the_database(string key, string value)
    {
        await using var db = await fixture.CreateDatabaseAsync();

        await Assert.ThrowsAsync<ArgumentException>(() => new CrowdSettingsStore(db.App).SetAsync(100, key, value, "owner", Now, Ct));
    }
}
