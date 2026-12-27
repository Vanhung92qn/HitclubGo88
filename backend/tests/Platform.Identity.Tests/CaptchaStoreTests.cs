using System.Security.Cryptography;
using System.Text;
using Npgsql;
using Platform.Core.Identity;
using Platform.Infrastructure.Identity;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Identity.Tests;

/// <summary>
/// identity.captcha (V575; docs/cong/go88/HOP-DONG-DANG-NHAP.md §2.7): a token answers once, right or wrong, in either case, until it
/// expires; two attempts at once spend it once; housekeeping deletes it an hour after it expired; and the schema says what the code
/// says — the answer's table, the key, what the runtime role may change. The answer is read from the test's own database: production
/// has no other way past it.
/// </summary>
public sealed class CaptchaStoreTests(PostgresFixture fixture)
{
    /// <summary>The plain kind alone, as a portal whose client cannot show the colour label is set (Identity:CaptchaColourShare 0).</summary>
    private static readonly CaptchaKinds Plain = new(0);

    /// <summary>The colour kind alone.</summary>
    private static readonly CaptchaKinds Colour = new(100);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_captcha_is_stored_by_its_token_hash_with_its_folded_answer_for_its_lifetime()
    {
        await using var h = await IdentityHarness.CreateAsync(fixture);
        var store = new CaptchaStore(h.Db.App, h.Clock, Plain);

        var issued = await store.IssueAsync(Ct);

        Assert.Matches("^cp_[A-Za-z0-9_-]{43}$", issued.Token);
        Assert.Equal(issued.Answer, CaptchaAlphabet.Fold(issued.Answer));
        Assert.Equal(issued.Answer, await AnswerAsync(h, issued.Token));
        Assert.Equal(1, await h.CountAsync(
            "SELECT count(*) FROM identity.captcha WHERE expires_at - created_at = interval '240 seconds' AND used_at IS NULL"));
    }

    [Fact]
    public async Task The_answer_passes_once_in_either_case()
    {
        await using var h = await IdentityHarness.CreateAsync(fixture);
        var store = new CaptchaStore(h.Db.App, h.Clock, Plain);
        var issued = await store.IssueAsync(Ct);

        Assert.True(await store.ConsumeAsync(issued.Token, $" {issued.Answer.ToUpperInvariant()} ", Ct));
        Assert.False(await store.ConsumeAsync(issued.Token, issued.Answer, Ct));
        Assert.Equal(1, await h.CountAsync("SELECT count(*) FROM identity.captcha WHERE used_at IS NOT NULL"));
    }

    [Fact]
    public async Task A_wrong_answer_spends_the_captcha()
    {
        await using var h = await IdentityHarness.CreateAsync(fixture);
        var store = new CaptchaStore(h.Db.App, h.Clock, Plain);
        var issued = await store.IssueAsync(Ct);
        var wrong = issued.Answer[0] == '2' ? "3" + issued.Answer[1..] : "2" + issued.Answer[1..];

        Assert.False(await store.ConsumeAsync(issued.Token, wrong, Ct));
        Assert.False(await store.ConsumeAsync(issued.Token, issued.Answer, Ct));

        // Typed out of the table, or nothing typed: wrong all the same, and spent all the same.
        var other = await store.IssueAsync(Ct);
        Assert.False(await store.ConsumeAsync(other.Token, null, Ct));
        Assert.False(await store.ConsumeAsync(other.Token, other.Answer, Ct));
        Assert.Equal(2, await h.CountAsync("SELECT count(*) FROM identity.captcha WHERE used_at IS NOT NULL"));
    }

    [Fact]
    public async Task An_expired_captcha_answers_nothing_and_is_not_written()
    {
        await using var h = await IdentityHarness.CreateAsync(fixture);
        var store = new CaptchaStore(h.Db.App, h.Clock, Plain);
        var lastSecond = await store.IssueAsync(Ct);
        var expired = await store.IssueAsync(Ct);

        h.Clock.Advance(CaptchaPolicy.Lifetime - TimeSpan.FromSeconds(1));
        Assert.True(await store.ConsumeAsync(lastSecond.Token, lastSecond.Answer, Ct));
        h.Clock.Advance(TimeSpan.FromSeconds(1));
        Assert.False(await store.ConsumeAsync(expired.Token, expired.Answer, Ct));

        Assert.Equal(1, await h.CountAsync("SELECT count(*) FROM identity.captcha WHERE used_at IS NULL"));
    }

    [Fact]
    public async Task A_token_out_of_shape_or_unknown_answers_nothing()
    {
        await using var h = await IdentityHarness.CreateAsync(fixture);
        var store = new CaptchaStore(h.Db.App, h.Clock, Plain);
        var issued = await store.IssueAsync(Ct);
        var tampered = issued.Token[..^1] + (issued.Token[^1] == 'A' ? 'B' : 'A');

        Assert.False(await store.ConsumeAsync(tampered, issued.Answer, Ct));
        Assert.False(await store.ConsumeAsync(issued.Token[3..], issued.Answer, Ct));
        Assert.False(await store.ConsumeAsync("", issued.Answer, Ct));
        Assert.False(await store.ConsumeAsync(null, issued.Answer, Ct));
        Assert.Equal(0, await h.CountAsync("SELECT count(*) FROM identity.captcha WHERE used_at IS NOT NULL"));
        Assert.True(await store.ConsumeAsync(issued.Token, issued.Answer, Ct));
    }

    [Fact]
    public async Task Attempts_at_once_on_one_captcha_spend_it_once()
    {
        await using var h = await IdentityHarness.CreateAsync(fixture);
        var store = new CaptchaStore(h.Db.App, h.Clock, Plain);

        for (var round = 0; round < 5; round++)
        {
            var issued = await store.IssueAsync(Ct);
            var passed = await Task.WhenAll(Enumerable.Range(0, 12).Select(_ => Task.Run(() => store.ConsumeAsync(issued.Token, issued.Answer, Ct))));
            Assert.Single(passed, p => p);
        }
    }

    [Fact]
    public async Task Housekeeping_deletes_a_captcha_an_hour_after_it_expired_and_keeps_a_live_one()
    {
        await using var h = await IdentityHarness.CreateAsync(fixture);
        var store = new CaptchaStore(h.Db.App, h.Clock, Plain);
        var spent = await store.IssueAsync(Ct);
        Assert.True(await store.ConsumeAsync(spent.Token, spent.Answer, Ct));
        await store.IssueAsync(Ct);

        h.Clock.Advance(CaptchaPolicy.Lifetime + CaptchaPolicy.Retention - TimeSpan.FromSeconds(1));
        Assert.Equal(0, (await h.Housekeeping.SweepAsync(Ct)).Captchas);

        h.Clock.Advance(TimeSpan.FromSeconds(2));
        var live = await store.IssueAsync(Ct);
        Assert.Equal(2, (await h.Housekeeping.SweepAsync(Ct)).Captchas);
        Assert.Equal(1, await h.CountAsync("SELECT count(*) FROM identity.captcha"));
        Assert.True(await store.ConsumeAsync(live.Token, live.Answer, Ct));
    }

    [Fact]
    public async Task The_schema_admits_exactly_the_answers_of_the_table()
    {
        await using var h = await IdentityHarness.CreateAsync(fixture);
        var admitted = new List<char>();
        for (var c = '!'; c <= '~'; c++)
        {
            await using var insert = h.Db.App.CreateCommand(
                "INSERT INTO identity.captcha (token_hash, answer, created_at, expires_at) VALUES ($1, $2, $3, $3 + interval '1 minute')");
            insert.Parameters.Add(new NpgsqlParameter { Value = SHA256.HashData(Encoding.ASCII.GetBytes($"symbol-{(int)c}")) });
            insert.Parameters.Add(new NpgsqlParameter { Value = new string(c, CaptchaAlphabet.Length) });
            insert.Parameters.Add(new NpgsqlParameter { Value = h.Clock.GetUtcNow() });
            try
            {
                await insert.ExecuteNonQueryAsync(Ct);
                admitted.Add(c);
            }
            catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.CheckViolation && ex.ConstraintName == "ck_captcha_answer")
            {
            }
        }

        // 94 printable characters tried: the CHECK takes exactly the generator's table (and only its length, below).
        Assert.Equal(CaptchaAlphabet.Symbols, string.Concat(admitted));
        // Two to four symbols, since the colour kind asks for the two or three of its colour (V822): one is too few, five too many.
        Assert.Equal(1, await h.Db.ScalarAsync<long>(
            "INSERT INTO identity.captcha (token_hash, answer, created_at, expires_at) VALUES (sha256('short'), 'ab', now(), now() + interval '1 minute') RETURNING 1::bigint"));
        foreach (var answer in new[] { "a", "abcde" })
        {
            var refused = await Assert.ThrowsAsync<PostgresException>(() => h.Db.ScalarAsync<long>(
                $"INSERT INTO identity.captcha (token_hash, answer, created_at, expires_at) VALUES (sha256('{answer}'), '{answer}', now(), now() + interval '1 minute') RETURNING 1"));
            Assert.Equal(PostgresErrorCodes.CheckViolation, refused.SqlState);
            Assert.Equal("ck_captcha_answer", refused.ConstraintName);
        }
    }

    [Fact]
    public async Task A_colour_captcha_stores_the_symbols_of_its_colour_and_those_alone_answer_it()
    {
        await using var h = await IdentityHarness.CreateAsync(fixture);
        var store = new CaptchaStore(h.Db.App, h.Clock, Colour);

        var issued = await store.IssueAsync(Ct);

        Assert.NotNull(issued.Puzzle.Ask);
        Assert.Equal(CaptchaPuzzle.ColouredLength, issued.Puzzle.Drawn.Length);
        Assert.InRange(issued.Answer.Length, CaptchaPuzzle.LeastAsked, CaptchaPuzzle.MostAsked);
        Assert.Equal(issued.Answer, await AnswerAsync(h, issued.Token));
        // All six symbols are not the answer: only those of the colour the label names.
        Assert.False(await store.ConsumeAsync(issued.Token, issued.Puzzle.Drawn, Ct));

        var again = await store.IssueAsync(Ct);
        Assert.True(await store.ConsumeAsync(again.Token, again.Answer.ToUpperInvariant(), Ct));
    }

    [Fact]
    public async Task The_token_hash_is_the_key_and_the_runtime_role_changes_only_when_a_captcha_was_spent()
    {
        await using var h = await IdentityHarness.CreateAsync(fixture);
        var store = new CaptchaStore(h.Db.App, h.Clock, Plain);
        await store.IssueAsync(Ct);

        Assert.Equal(1, await h.CountAsync(
            """
            SELECT count(*) FROM pg_index AS i JOIN pg_attribute AS a ON a.attrelid = i.indrelid AND a.attnum = ANY (i.indkey)
             WHERE i.indrelid = 'identity.captcha'::regclass AND i.indisprimary AND a.attname = 'token_hash' AND i.indnatts = 1
            """));
        foreach (var sql in new[]
                 {
                     "UPDATE identity.captcha SET answer = '2222'",
                     "UPDATE identity.captcha SET expires_at = expires_at + interval '1 day'",
                     "UPDATE identity.captcha SET token_hash = sha256('y')",
                 })
        {
            await using var command = h.Db.App.CreateCommand(sql);
            var refused = await Assert.ThrowsAsync<PostgresException>(() => command.ExecuteNonQueryAsync(Ct));
            Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, refused.SqlState);
        }
    }

    private static Task<string> AnswerAsync(IdentityHarness h, string token) => h.Db.ScalarAsync<string>(
        $"SELECT answer FROM identity.captcha WHERE token_hash = decode('{Convert.ToHexString(SHA256.HashData(Encoding.ASCII.GetBytes(token)))}', 'hex')");
}
