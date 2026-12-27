using Games.RussianRoulette;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.RussianRoulette;

/// <summary>
/// 🔴 V930's own shapes against the game's rules, on a real PostgreSQL: the string the open commits to
/// (<c>game.russianroulette_result_text</c>) and its SHA-256 are, for ALL TWELVE outcomes, what <see cref="Commitment"/> makes in C#
/// (docs/cong/go88/HOP-DONG-CO-QUAY-NGA.md §7). Two writers of one string: the CHECK that ties a round's <c>md5</c> to its draw is the
/// database's, the hash 8005 publishes is the host's, and the Vietnamese in the middle is part of what the hash covers — a database spelling
/// it differently would refuse every open, or worse, accept a hash no player can reproduce. The cylinder's other functions — who is left
/// standing, the jackpot's picture, the reels — are checked the same way.
/// </summary>
public sealed class RussianRouletteCommitmentTests(PostgresFixture fixture)
{
    /// <summary>A key of the shape V930's CHECK takes (32 of the alphabet).</summary>
    private const string Key = "aZ09aZ09aZ09aZ09aZ09aZ09aZ09aZ09";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_database_spells_and_hashes_every_outcomes_result_string_as_the_rules_do()
    {
        await using var db = await fixture.CreateDatabaseAsync();

        var counter = 1L;
        foreach (var outcome in Outcome.All)
        {
            var text = await db.ScalarAsync<string>(
                $"SELECT game.russianroulette_result_text({counter}::bigint, {outcome.Starter}::smallint, {outcome.Chamber}::smallint, '{Key}')");
            var hash = await db.ScalarAsync<string>(
                $"SELECT encode(sha256(convert_to(game.russianroulette_result_text({counter}::bigint, {outcome.Starter}::smallint, {outcome.Chamber}::smallint, '{Key}'), 'UTF8')), 'hex')");

            Assert.Equal(Commitment.ResultText(counter, outcome, Key), text);
            Assert.Equal(Commitment.Of(counter, outcome, Key), hash);
            counter++;
        }

        // It saw all twelve, and told them apart: one string a test knows by heart, and no two alike.
        Assert.Equal(13, counter);
        Assert.Equal(
            "#1:___[RED - Viên đạn 1]___[" + Key + "]",
            await db.ScalarAsync<string>($"SELECT game.russianroulette_result_text(1::bigint, 10::smallint, 1::smallint, '{Key}')"));
        Assert.Equal(
            Outcome.All.Count,
            Outcome.All.Select(outcome => Commitment.ResultText(1, outcome, Key)).Distinct(StringComparer.Ordinal).Count());
    }

    [Fact]
    public async Task The_database_leaves_standing_pictures_and_spins_what_the_cylinder_does()
    {
        await using var db = await fixture.CreateDatabaseAsync();

        foreach (var outcome in Outcome.All)
        {
            Assert.Equal(
                (short)outcome.Winner,
                await db.ScalarAsync<short>($"SELECT game.russianroulette_winner({outcome.Starter}::smallint, {outcome.Chamber}::smallint)"));
            Assert.Equal(
                (short)outcome.Loser,
                await db.ScalarAsync<short>($"SELECT game.russianroulette_other_gunman({outcome.Winner}::smallint)"));
            Assert.Equal(
                (short)outcome.JackpotSymbol,
                await db.ScalarAsync<short>($"SELECT game.russianroulette_symbol({outcome.Winner}::smallint, {outcome.Chamber}::smallint)"));
            Assert.True(await db.ScalarAsync<bool>(
                $"SELECT game.russianroulette_reels_are(ARRAY[{outcome.JackpotSymbol},{outcome.JackpotSymbol},{outcome.JackpotSymbol}]::smallint[])"));
            Assert.True(await db.ScalarAsync<bool>(
                $"SELECT game.russianroulette_reels_agree(ARRAY[{outcome.JackpotSymbol},{outcome.JackpotSymbol},{outcome.JackpotSymbol}]::smallint[])"));
        }

        // Reels that are no reels: too few, too many, a picture off the twelve. And three that do not agree.
        Assert.False(await db.ScalarAsync<bool>("SELECT game.russianroulette_reels_are(ARRAY[1,2]::smallint[])"));
        Assert.False(await db.ScalarAsync<bool>("SELECT game.russianroulette_reels_are(ARRAY[1,2,3,4]::smallint[])"));
        Assert.False(await db.ScalarAsync<bool>("SELECT game.russianroulette_reels_are(ARRAY[1,2,13]::smallint[])"));
        Assert.False(await db.ScalarAsync<bool>("SELECT game.russianroulette_reels_are(ARRAY[0,1,2]::smallint[])"));
        Assert.False(await db.ScalarAsync<bool>("SELECT game.russianroulette_reels_agree(ARRAY[1,1,2]::smallint[])"));
    }
}
