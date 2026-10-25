using Platform.Core.Identity;
using Platform.Infrastructure.Identity;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Identity.Tests;

/// <summary>
/// Renaming bots (P7, owner's decision 2026-10-13): a bot gets new names; a person never does — not through
/// <see cref="BotRenamer"/>, and not through the database function itself (V017, identity.rename_bot), whatever the code
/// asks. A taken name is told apart and changed the way a person would change it.
/// </summary>
public sealed class BotRenamerTests(PostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_bot_is_given_new_names()
    {
        await using var h = await IdentityHarness.CreateAsync(fixture);
        var bot = await BotAsync(h, "renbot0001", "renbotshow1");

        var outcome = await new BotRenamer(h.Db.App).RenameAsync(bot, "tuananh1995", "tuanbeo", Ct);

        Assert.Equal(BotRename.Renamed, outcome);
        Assert.Equal(1L, await h.CountAsync($"SELECT count(*) FROM identity.player WHERE id = {bot} AND username = 'tuananh1995' AND display_name = 'tuanbeo' AND kind = 2"));
    }

    [Fact]
    public async Task A_person_is_never_renamed()
    {
        await using var h = await IdentityHarness.CreateAsync(fixture);
        var person = await h.SignUpAsync("renhuman01", "renhumanshow1");

        var outcome = await new BotRenamer(h.Db.App).RenameAsync(person.PlayerId, "someone001", "someoneshow", Ct);

        Assert.Equal(BotRename.NotABot, outcome);
        Assert.Equal(1L, await h.CountAsync($"SELECT count(*) FROM identity.player WHERE id = {person.PlayerId} AND username = 'renhuman01' AND display_name = 'renhumanshow1'"));
    }

    [Fact]
    public async Task The_database_function_itself_never_renames_a_person()
    {
        await using var h = await IdentityHarness.CreateAsync(fixture);
        var person = await h.SignUpAsync("fnhuman001", "fnhumanshow1");

        // The runtime role asks the function directly, with no code in front of it: the database still says no.
        await using var command = h.Db.App.CreateCommand($"SELECT identity.rename_bot({person.PlayerId}, 'zzzzzz0001', 'zzzzzzshow')");
        var renamed = await command.ExecuteScalarAsync(Ct);

        Assert.False(Assert.IsType<bool>(renamed));
        Assert.Equal(1L, await h.CountAsync($"SELECT count(*) FROM identity.player WHERE id = {person.PlayerId} AND username = 'fnhuman001' AND display_name = 'fnhumanshow1'"));
    }

    [Fact]
    public async Task A_taken_username_and_a_taken_display_name_are_told_apart()
    {
        await using var h = await IdentityHarness.CreateAsync(fixture);
        var first = await BotAsync(h, "takenbot01", "takenshow01");
        await BotAsync(h, "takenbot02", "takenshow02");
        var renamer = new BotRenamer(h.Db.App);

        Assert.Equal(BotRename.UsernameTaken, await renamer.RenameAsync(first, "takenbot02", "freshshow01", Ct));
        Assert.Equal(BotRename.DisplayNameTaken, await renamer.RenameAsync(first, "freshbot001", "takenshow02", Ct));
        Assert.Equal(1L, await h.CountAsync($"SELECT count(*) FROM identity.player WHERE id = {first} AND username = 'takenbot01' AND display_name = 'takenshow01'"));
    }

    [Theory]
    [InlineData("short", "goodshow01")]
    [InlineData("dealer_x1", "goodshow01")]
    [InlineData("goodname01", "goodname01")]
    [InlineData("goodname01", "waytoolongdisplay")]
    public async Task Names_outside_the_rules_are_refused_before_the_database(string username, string displayName)
    {
        await using var h = await IdentityHarness.CreateAsync(fixture);
        var bot = await BotAsync(h, "rulebot001", "ruleshow001");

        Assert.Equal(BotRename.InvalidName, await new BotRenamer(h.Db.App).RenameAsync(bot, username, displayName, Ct));
        Assert.Equal(1L, await h.CountAsync($"SELECT count(*) FROM identity.player WHERE id = {bot} AND username = 'rulebot001'"));
    }

    [Fact]
    public async Task Renaming_all_renames_every_bot_and_no_person()
    {
        await using var h = await IdentityHarness.CreateAsync(fixture);
        var bots = new List<long>();
        for (var i = 0; i < 12; i++)
        {
            bots.Add(await BotAsync(h, $"allbot{i:D4}", $"allbotshow{i:D2}"));
        }

        var person = await h.SignUpAsync("allhuman01", "allhumanshow1");

        var report = await new BotRenamer(h.Db.App).RenameAllAsync(new Random(42), Ct);

        Assert.Equal(new BotRenameReport(12, 12, 0, report.Sample), report);
        Assert.Equal(10, report.Sample.Count);
        // Every bot left its old names behind, for names that obey the rules; the person kept theirs.
        Assert.Equal(0L, await h.CountAsync("SELECT count(*) FROM identity.player WHERE kind = 2 AND (username LIKE 'allbot%' OR display_name LIKE 'allbotshow%')"));
        Assert.Equal(0L, await h.CountAsync("SELECT count(*) FROM identity.player WHERE kind = 2 AND (display_name !~ '^[a-z0-9]{6,15}$' OR username !~ '^[a-z0-9]{6,20}$')"));
        Assert.Equal(1L, await h.CountAsync($"SELECT count(*) FROM identity.player WHERE id = {person.PlayerId} AND username = 'allhuman01' AND display_name = 'allhumanshow1'"));
        Assert.Equal(12L, await h.CountAsync("SELECT count(DISTINCT display_name) FROM identity.player WHERE kind = 2"));
    }

    [Fact]
    public async Task A_name_taken_during_the_run_is_changed_the_way_a_person_would()
    {
        await using var h = await IdentityHarness.CreateAsync(fixture);
        var bot = await BotAsync(h, "crowdbot01", "crowdshow01");
        // The generator is pure: with this seed the bot's first display name is known — a person already holds it.
        var (_, wanted) = BotNames.NewPair(new Random(5));
        await h.SignUpAsync("holder0001", wanted);

        var report = await new BotRenamer(h.Db.App).RenameAllAsync(new Random(5), Ct);

        Assert.Equal(1, report.Renamed);
        var given = await h.Db.ScalarAsync<string>($"SELECT display_name FROM identity.player WHERE id = {bot}");
        Assert.NotEqual(wanted, given);
        Assert.True(IdentityRules.IsValidDisplayName(given), given);
    }

    private static async Task<long> BotAsync(IdentityHarness h, string username, string displayName)
    {
        var bot = await h.Service.ProvisionBotAsync(username, displayName, Ct);
        Assert.True(bot.Succeeded, bot.Error?.Message);
        return bot.Value;
    }
}
