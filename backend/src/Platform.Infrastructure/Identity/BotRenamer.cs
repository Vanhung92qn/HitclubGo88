using Npgsql;
using NpgsqlTypes;
using Platform.Core.Identity;

namespace Platform.Infrastructure.Identity;

/// <summary>What became of a bot's new names.</summary>
public enum BotRename
{
    Renamed,
    UsernameTaken,
    DisplayNameTaken,

    /// <summary>The id is no bot (or no player): nothing was changed — a person's names are never changed.</summary>
    NotABot,

    /// <summary>A name outside the identity rules; refused before the database was asked.</summary>
    InvalidName,
}

/// <summary>How a run of <see cref="BotRenamer.RenameAllAsync"/> went: bots seen, renamed, not renamed; a few new names.</summary>
public sealed record BotRenameReport(int Bots, int Renamed, int Failed, IReadOnlyList<string> Sample);

/// <summary>
/// Gives bots new names (P7, owner's decision 2026-10-13: the bots that exist get, once, names from <see cref="BotNames"/>
/// before the opening; new bots get them at creation). Only a bot is ever renamed: the database function
/// <c>identity.rename_bot</c> (V017) changes the names of a player of kind 2 and of nothing else, and the runtime role cannot
/// change a name any other way.
/// </summary>
public sealed class BotRenamer(NpgsqlDataSource dataSource)
{
    /// <summary>Tries per bot: a taken name is changed the way a person would (<see cref="BotNames.AfterTaken"/>), then asked again.</summary>
    public const int AttemptsPerBot = 20;

    private const int SampleSize = 10;

    /// <summary>Gives the bot <paramref name="botId"/> these names, if it is a bot and the names are free and well-formed.</summary>
    public async Task<BotRename> RenameAsync(long botId, string username, string displayName, CancellationToken cancellationToken)
    {
        var name = IdentityRules.NormalizeName(username ?? "");
        var display = IdentityRules.NormalizeName(displayName ?? "");
        if (!IdentityRules.IsValidUsername(name) || !IdentityRules.IsValidDisplayName(display) || name == display)
        {
            return BotRename.InvalidName;
        }

        await using var command = dataSource.CreateCommand("SELECT identity.rename_bot($1, $2, $3)");
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = botId });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = name });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = display });
        try
        {
            var renamed = await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
            return renamed is true ? BotRename.Renamed : BotRename.NotABot;
        }
        catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.UniqueViolation && ex.ConstraintName == "uq_player_username")
        {
            return BotRename.UsernameTaken;
        }
        catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.UniqueViolation && ex.ConstraintName == "uq_player_display_name")
        {
            return BotRename.DisplayNameTaken;
        }
    }

    /// <summary>
    /// Gives every bot new names from <see cref="BotNames"/>, in id order. A taken name is changed the way a person would
    /// change theirs and asked again, up to <see cref="AttemptsPerBot"/> times; a bot that still has none keeps its names
    /// and is counted as failed. People are not read, let alone renamed.
    /// </summary>
    public async Task<BotRenameReport> RenameAllAsync(Random random, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(random);

        var bots = new List<long>();
        await using (var read = dataSource.CreateCommand("SELECT id FROM identity.player WHERE kind = 2 ORDER BY id"))
        await using (var reader = await read.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false))
        {
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                bots.Add(reader.GetInt64(0));
            }
        }

        var renamed = 0;
        var sample = new List<string>(SampleSize);
        foreach (var bot in bots)
        {
            if (await RenameOneAsync(bot, random, cancellationToken).ConfigureAwait(false) is { } display)
            {
                renamed++;
                if (sample.Count < SampleSize)
                {
                    sample.Add(display);
                }
            }
        }

        return new BotRenameReport(bots.Count, renamed, bots.Count - renamed, sample);
    }

    /// <summary>The bot's new display name, or null if it could not have one (or is no bot any more).</summary>
    private async Task<string?> RenameOneAsync(long bot, Random random, CancellationToken cancellationToken)
    {
        var (username, display) = BotNames.NewPair(random);
        for (var attempt = 0; attempt < AttemptsPerBot; attempt++)
        {
            switch (await RenameAsync(bot, username, display, cancellationToken).ConfigureAwait(false))
            {
                case BotRename.Renamed:
                    return display;
                case BotRename.NotABot:
                    // Read as a bot a moment ago; no longer one (or gone). Its names are not ours to change.
                    return null;
                case BotRename.UsernameTaken:
                    username = BotNames.AfterTaken(username, BotNames.UsernameMaxLength, random) ?? BotNames.NewUsername(display, random);
                    break;
                case BotRename.DisplayNameTaken:
                    display = BotNames.AfterTaken(display, BotNames.DisplayNameMaxLength, random) ?? BotNames.NewDisplayName(random);
                    break;
                default:
                    // A pair the rules refuse — the two names equal by chance: a new pair.
                    (username, display) = BotNames.NewPair(random);
                    break;
            }

            if (username == display)
            {
                username = BotNames.NewUsername(display, random);
            }
        }

        return null;
    }
}
