using System.Security.Cryptography;
using System.Text;
using Npgsql;
using NpgsqlTypes;
using Platform.Core.Identity;

namespace Platform.Infrastructure.Identity;

/// <summary>
/// identity.captcha (V575). The token is a credential like the login's: 32 random bytes with a prefix, only its SHA-256 stored. The
/// answer is stored as it is, folded: 31^4 answers (about 0.92 million) would fall to a search of the hash at once, so hashing
/// would hide nothing, while a row lives four minutes and answers once. Spending is one conditional UPDATE that must find the row
/// unspent and unexpired (CLAUDE.md rule 18); the answer is compared after, in fixed time. No flag, fixed answer or test path skips
/// it: a test reads the answer from its own database.
/// </summary>
public sealed class CaptchaStore(NpgsqlDataSource dataSource, TimeProvider time) : ICaptchaStore
{
    public const string TokenPrefix = "cp_";

    public async Task<IssuedCaptcha> IssueAsync(CancellationToken cancellationToken)
    {
        var token = Credentials.NewSecret(TokenPrefix);
        var answer = CaptchaAlphabet.NewAnswer();
        var now = time.GetUtcNow();
        await using var insert = dataSource.CreateCommand(
            "INSERT INTO identity.captcha (token_hash, answer, created_at, expires_at) VALUES ($1, $2, $3, $4)");
        insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bytea, Value = Credentials.Hash(token) });
        insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = answer });
        insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.TimestampTz, Value = now });
        insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.TimestampTz, Value = now + CaptchaPolicy.Lifetime });
        await insert.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        return new IssuedCaptcha(token, answer);
    }

    public async Task<bool> ConsumeAsync(string? token, string? typed, CancellationToken cancellationToken)
    {
        if (!Credentials.IsSecret(token, TokenPrefix))
        {
            return false;
        }

        // Spent first, whatever was typed: one image answers one attempt, so a password is never guessed on the same image.
        var now = time.GetUtcNow();
        await using var spend = dataSource.CreateCommand(
            """
            UPDATE identity.captcha
               SET used_at = $2
             WHERE token_hash = $1
               AND used_at IS NULL
               AND expires_at > $2
            RETURNING answer
            """);
        spend.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bytea, Value = Credentials.Hash(token!) });
        spend.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.TimestampTz, Value = now });
        if (await spend.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is not string answer)
        {
            return false;
        }

        return CaptchaAlphabet.Fold(typed) is { } folded
            && CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(folded), Encoding.ASCII.GetBytes(answer));
    }
}
