using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using Npgsql;
using NpgsqlTypes;
using Platform.Core.Time;
using Platform.Infrastructure.Giftcodes;

namespace Platform.Infrastructure.Backoffice;

/// <summary>What one write of the admin's giftcode page came to.</summary>
public enum GiftcodeAdminResult
{
    /// <summary>Written (or was, by the same request with the same content).</summary>
    Done,

    /// <summary>What was asked cannot be (<see cref="GiftcodeAdminAnswer.Problem"/> names it): nothing written.</summary>
    Invalid,

    /// <summary>The request id is already another campaign or addition (CLAUDE.md rule 3): nothing written.</summary>
    Conflict,

    /// <summary>A typed code exists already (<see cref="GiftcodeAdminAnswer.Names"/>): nothing written.</summary>
    CodeTaken,

    /// <summary>Usernames that are not persons, or no account (<see cref="GiftcodeAdminAnswer.Names"/>): nothing written.</summary>
    NotPersons,

    /// <summary>Accounts that have a code of the campaign already (<see cref="GiftcodeAdminAnswer.Names"/>): nothing written.</summary>
    AlreadyNamed,

    /// <summary>The campaign is ended: nothing of it changes any more.</summary>
    Ended,

    /// <summary>No such campaign or code.</summary>
    NotFound,

    /// <summary>
    /// A cap below what is used or paid already (<see cref="GiftcodeAdminAnswer.Problem"/>: "uses", "budget", or "per_player" — codes a player
    /// below what a player took): nothing written.
    /// </summary>
    BelowUsed,
}

/// <summary>A write's result, the campaign it is of, how many codes it wrote, and what it names when refused.</summary>
public sealed record GiftcodeAdminAnswer(
    GiftcodeAdminResult Result, long? CampaignId = null, int Codes = 0, string? Problem = null, IReadOnlyList<string>? Names = null);

/// <summary>
/// The codes of one click: a typed code (kind 1, else one is generated), a batch's count, length and prefix (kind 2), the accounts of a
/// kind 3 campaign (usernames; each gets a generated code), and the uses of each code (kinds 1 and 2; a kind 3 code has one).
/// </summary>
public sealed record GiftcodeCodesInput(string? Typed, int Count, int RandomLength, string? Prefix, int Uses, IReadOnlyList<string>? Players);

/// <summary>A new campaign as the admin asks it: its words, kind, rules, mail, and its first codes.</summary>
public sealed record GiftcodeCampaignInput(string Name, string? Note, GiftcodeKind Kind, GiftcodeCampaignRules Rules, bool Mail, GiftcodeCodesInput Codes);

/// <summary>
/// A campaign's settings as the admin changes them: everything but its kind, amounts and secret, which never change (V520). The
/// amounts of <see cref="Rules"/> are not read: the campaign's own are.
/// </summary>
public sealed record GiftcodeCampaignChange(string Name, string? Note, GiftcodeCampaignRules Rules, bool Mail);

/// <summary>
/// The admin's giftcode page (docs/THIET-KE-GIFTCODE.md §8), connected as backoffice_app: every write through V521's SECURITY DEFINER
/// functions (giftcode_admin) with its audit row, in one transaction; every read through V521's read functions (admin_board_reader),
/// which never return a secret. Codes are generated here with the cryptographic RNG (<see cref="GiftcodeCodes.Generate"/>); a generated
/// code that exists already (GFT03) is drawn again, up to <see cref="MostDraws"/> times in all.
/// </summary>
public sealed class GiftcodeAdmin(NpgsqlDataSource dataSource, BusinessCalendar calendar, TimeProvider time)
{
    /// <summary>The draws of a click's generated codes before it gives up (a collision of 50 random bits is all but never).</summary>
    public const int MostDraws = 3;

    /// <summary>The longest name and note (V520's CHECKs); the most accounts of one kind 3 click.</summary>
    public const int MostName = 80;

    public const int MostNote = 500;

    public const int MostUses = 100_000_000;

    private static readonly JsonSerializerOptions Canonical = new() { WriteIndented = false };

    /// <summary>A campaign and its first codes; the same request with the same content is the same campaign.</summary>
    public async Task<GiftcodeAdminAnswer> CreateAsync(
        Guid requestId, GiftcodeCampaignInput input, long actorUserId, string actorUsername, IPAddress? ip, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(actorUsername);
        var name = input.Name.Trim();
        var note = string.IsNullOrWhiteSpace(input.Note) ? null : input.Note.Trim();
        var rules = Tidy(input.Rules);
        if ((ProblemOf(name, note, rules) ?? CodesProblemOf(input.Kind, input.Codes)) is { } problem)
        {
            return new GiftcodeAdminAnswer(GiftcodeAdminResult.Invalid, Problem: problem);
        }

        var players = PlayersOf(input.Kind, input.Codes);
        var typed = input.Kind == GiftcodeKind.Shared ? GiftcodeCodes.Normalize(input.Codes.Typed) : null;
        var hash = HashOf(new { name, note, input.Kind, rules, input.Mail, typed, input.Codes.Count, input.Codes.RandomLength, Prefix = GiftcodeCodes.PrefixOf(input.Codes.Prefix), input.Codes.Uses, players });
        var secret = GiftcodeAmount.NewSecret();
        for (var draw = 1; ; draw++)
        {
            var codes = typed is not null ? [typed] : Generate(input.Kind, input.Codes, players);
            await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
            await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
            await using var create = new NpgsqlCommand(
                """
                SELECT game.admin_create_giftcode_campaign(
                    $1, $2, $3, $4, $5, $6, $7, $8, $9, $10, $11, $12, $13, $14, $15, $16, $17, $18, $19, $20, $21, $22, $23, $24, $25)
                """,
                connection,
                transaction);
            create.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Uuid, Value = requestId });
            create.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bytea, Value = hash });
            create.Parameters.Add(Text(name));
            create.Parameters.Add(Text(note));
            create.Parameters.Add(Smallint((short)input.Kind));
            create.Parameters.Add(Bigint(rules.AmountLeast));
            create.Parameters.Add(Bigint(rules.AmountMost));
            create.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bytea, Value = secret });
            AddSettings(create, rules);
            create.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Boolean, Value = input.Mail });
            create.Parameters.Add(Texts(codes));
            create.Parameters.Add(Texts(players));
            create.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Integer, Value = input.Kind == GiftcodeKind.Personal ? 1 : input.Codes.Uses });
            create.Parameters.Add(Text("admin:" + actorUsername));
            try
            {
                var made = JsonNode.Parse((string)(await create.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false))!)!;
                var campaignId = made["campaignId"]!.GetValue<long>();
                var written = made["codes"]!.GetValue<int>();
                if (!made["replayed"]!.GetValue<bool>())
                {
                    await BackofficeAudit.WriteAsync(
                            connection, transaction, actorUserId, "giftcode.campaign.create", $"giftcode:{campaignId}",
                            JsonSerializer.Serialize(new { name, kind = (short)input.Kind, rules.AmountLeast, rules.AmountMost, codes = written }), ip, cancellationToken)
                        .ConfigureAwait(false);
                }

                await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
                return new GiftcodeAdminAnswer(GiftcodeAdminResult.Done, campaignId, written);
            }
            catch (PostgresException ex) when (ex.SqlState == "GFT03" && typed is null && draw < MostDraws)
            {
                // A generated code drawn twice: the click rolled back whole; drawn again under the same request.
            }
            catch (PostgresException ex) when (AnswerOf(ex) is { } answer)
            {
                return answer;
            }
        }
    }

    /// <summary>More codes into a campaign that is not ended; the same request is the same addition.</summary>
    public async Task<GiftcodeAdminAnswer> AddCodesAsync(
        Guid requestId, long campaignId, GiftcodeCodesInput input, long actorUserId, string actorUsername, IPAddress? ip, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(actorUsername);
        if (await CampaignNodeAsync(campaignId, cancellationToken).ConfigureAwait(false) is not { } campaign)
        {
            return new GiftcodeAdminAnswer(GiftcodeAdminResult.NotFound);
        }

        var kind = (GiftcodeKind)campaign["kind"]!.GetValue<short>();
        if (CodesProblemOf(kind, input) is { } problem)
        {
            return new GiftcodeAdminAnswer(GiftcodeAdminResult.Invalid, campaignId, Problem: problem);
        }

        var players = PlayersOf(kind, input);
        var typed = kind == GiftcodeKind.Shared ? GiftcodeCodes.Normalize(input.Typed) : null;
        for (var draw = 1; ; draw++)
        {
            var codes = typed is not null ? [typed] : Generate(kind, input, players);
            await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
            await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
            await using var add = new NpgsqlCommand("SELECT game.admin_add_giftcodes($1, $2, $3, $4, $5, $6)", connection, transaction);
            add.Parameters.Add(Bigint(campaignId));
            add.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Uuid, Value = requestId });
            add.Parameters.Add(Texts(codes));
            add.Parameters.Add(Texts(players));
            add.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Integer, Value = kind == GiftcodeKind.Personal ? 1 : input.Uses });
            add.Parameters.Add(Text("admin:" + actorUsername));
            try
            {
                if (await add.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is not string text)
                {
                    return new GiftcodeAdminAnswer(GiftcodeAdminResult.NotFound);
                }

                var made = JsonNode.Parse(text)!;
                var written = made["codes"]!.GetValue<int>();
                if (!made["replayed"]!.GetValue<bool>())
                {
                    await BackofficeAudit.WriteAsync(
                            connection, transaction, actorUserId, "giftcode.codes.add", $"giftcode:{campaignId}",
                            JsonSerializer.Serialize(new { codes = written }), ip, cancellationToken)
                        .ConfigureAwait(false);
                }

                await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
                return new GiftcodeAdminAnswer(GiftcodeAdminResult.Done, campaignId, written);
            }
            catch (PostgresException ex) when (ex.SqlState == "GFT03" && typed is null && draw < MostDraws)
            {
            }
            catch (PostgresException ex) when (AnswerOf(ex) is { } answer)
            {
                return answer with { CampaignId = campaignId };
            }
        }
    }

    /// <summary>Pause, run again, or end (final) a campaign.</summary>
    public async Task<GiftcodeAdminAnswer> SetStatusAsync(
        long campaignId, GiftcodeCampaignStatus status, long actorUserId, string actorUsername, IPAddress? ip, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actorUsername);
        if (!Enum.IsDefined(status))
        {
            return new GiftcodeAdminAnswer(GiftcodeAdminResult.Invalid, campaignId, Problem: "status");
        }

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        await using var set = new NpgsqlCommand("SELECT game.admin_set_giftcode_campaign_status($1, $2, $3)", connection, transaction);
        set.Parameters.Add(Bigint(campaignId));
        set.Parameters.Add(Smallint((short)status));
        set.Parameters.Add(Text("admin:" + actorUsername));
        try
        {
            if (await set.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is not short)
            {
                return new GiftcodeAdminAnswer(GiftcodeAdminResult.NotFound);
            }
        }
        catch (PostgresException ex) when (AnswerOf(ex) is { } answer)
        {
            return answer with { CampaignId = campaignId };
        }

        await BackofficeAudit.WriteAsync(
                connection, transaction, actorUserId, "giftcode.campaign.status", $"giftcode:{campaignId}",
                JsonSerializer.Serialize(new { status = (short)status }), ip, cancellationToken)
            .ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return new GiftcodeAdminAnswer(GiftcodeAdminResult.Done, campaignId);
    }

    /// <summary>Changes what may change of a campaign that is not ended (never its kind, amounts or secret).</summary>
    public async Task<GiftcodeAdminAnswer> ChangeAsync(
        long campaignId, GiftcodeCampaignChange change, long actorUserId, string actorUsername, IPAddress? ip, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(change);
        ArgumentNullException.ThrowIfNull(actorUsername);
        if (await CampaignNodeAsync(campaignId, cancellationToken).ConfigureAwait(false) is not { } campaign)
        {
            return new GiftcodeAdminAnswer(GiftcodeAdminResult.NotFound);
        }

        var name = change.Name.Trim();
        var note = string.IsNullOrWhiteSpace(change.Note) ? null : change.Note.Trim();
        var rules = Tidy(change.Rules) with { AmountLeast = campaign["amountLeast"]!.GetValue<long>(), AmountMost = campaign["amountMost"]!.GetValue<long>() };
        if (ProblemOf(name, note, rules) is { } problem)
        {
            return new GiftcodeAdminAnswer(GiftcodeAdminResult.Invalid, campaignId, Problem: problem);
        }

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        await using var update = new NpgsqlCommand(
            "SELECT game.admin_update_giftcode_campaign($1, $2, $3, $4, $5, $6, $7, $8, $9, $10, $11, $12, $13, $14, $15, $16, $17)",
            connection,
            transaction);
        update.Parameters.Add(Bigint(campaignId));
        update.Parameters.Add(Text(name));
        update.Parameters.Add(Text(note));
        AddSettings(update, rules);
        update.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Boolean, Value = change.Mail });
        update.Parameters.Add(Text("admin:" + actorUsername));
        try
        {
            if (await update.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is not true)
            {
                return new GiftcodeAdminAnswer(GiftcodeAdminResult.NotFound);
            }
        }
        catch (PostgresException ex) when (AnswerOf(ex) is { } answer)
        {
            return answer with { CampaignId = campaignId };
        }

        await BackofficeAudit.WriteAsync(
                connection, transaction, actorUserId, "giftcode.campaign.change", $"giftcode:{campaignId}",
                JsonSerializer.Serialize(new { name, note, rules, mail = change.Mail }), ip, cancellationToken)
            .ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return new GiftcodeAdminAnswer(GiftcodeAdminResult.Done, campaignId);
    }

    /// <summary>Revokes a code (a revoked code stays as it was revoked: revoking again is done).</summary>
    public async Task<GiftcodeAdminAnswer> RevokeAsync(long codeId, long actorUserId, string actorUsername, IPAddress? ip, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actorUsername);
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        await using var revoke = new NpgsqlCommand("SELECT game.admin_revoke_giftcode($1, $2)", connection, transaction);
        revoke.Parameters.Add(Bigint(codeId));
        revoke.Parameters.Add(Text("admin:" + actorUsername));
        if (await revoke.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is not string text)
        {
            return new GiftcodeAdminAnswer(GiftcodeAdminResult.NotFound);
        }

        if (!JsonNode.Parse(text)!["already"]!.GetValue<bool>())
        {
            await BackofficeAudit.WriteAsync(connection, transaction, actorUserId, "giftcode.code.revoke", $"giftcode-code:{codeId}", null, ip, cancellationToken)
                .ConfigureAwait(false);
        }

        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return new GiftcodeAdminAnswer(GiftcodeAdminResult.Done);
    }

    /// <summary>The newest campaigns, as JSON (V521's admin_giftcode_campaigns).</summary>
    public Task<string> CampaignsAsync(long? before, int limit, CancellationToken cancellationToken) =>
        ReadAsync("SELECT game.admin_giftcode_campaigns($1, $2, $3)::text", [Bigint(before), Integer(limit), DayStart()], cancellationToken);

    /// <summary>One campaign as JSON, or null.</summary>
    public async Task<string?> CampaignAsync(long id, CancellationToken cancellationToken)
    {
        var text = await ReadAsync("SELECT game.admin_giftcode_campaign($1, $2)::text", [Bigint(id), DayStart()], cancellationToken).ConfigureAwait(false);
        return text == "null" ? null : text;
    }

    /// <summary>A campaign's codes, newest first, as JSON — up to 5.000 a page.</summary>
    public Task<string> CodesAsync(long campaignId, string? search, long? before, int limit, CancellationToken cancellationToken) =>
        ReadAsync("SELECT game.admin_giftcode_codes($1, $2, $3, $4)::text", [Bigint(campaignId), Text(search), Bigint(before), Integer(limit)], cancellationToken);

    /// <summary>A campaign's uses (or one player's), newest first, as JSON.</summary>
    public Task<string> RedemptionsAsync(long campaignId, long? playerId, long? before, int limit, CancellationToken cancellationToken) =>
        ReadAsync("SELECT game.admin_giftcode_redemptions($1, $2, $3, $4)::text", [Bigint(campaignId), Bigint(playerId), Bigint(before), Integer(limit)], cancellationToken);

    /// <summary>What a campaign's words and rules cannot be: null when they can (<see cref="GiftcodeRules.ProblemOf"/> and the words' bounds).</summary>
    public static string? ProblemOf(string name, string? note, GiftcodeCampaignRules rules)
    {
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(rules);
        if (name.Length is 0 or > MostName)
        {
            return "name";
        }

        if (note is { Length: > MostNote })
        {
            return "note";
        }

        return GiftcodeRules.ProblemOf(rules);
    }

    /// <summary>What a click's codes cannot be for a campaign of <paramref name="kind"/>: null when they can.</summary>
    public static string? CodesProblemOf(GiftcodeKind kind, GiftcodeCodesInput codes)
    {
        ArgumentNullException.ThrowIfNull(codes);
        switch (kind)
        {
            case GiftcodeKind.Shared:
                if (codes.Uses is < 1 or > MostUses)
                {
                    return "uses";
                }

                return codes.Typed is { Length: > 0 } typed && GiftcodeCodes.Normalize(typed) is null ? "code"
                    : codes.Typed is not { Length: > 0 } && GiftcodeCodes.PrefixOf(codes.Prefix) is null ? "prefix"
                    : codes.Typed is not { Length: > 0 } && codes.RandomLength is < GiftcodeCodes.LeastRandom or > GiftcodeCodes.MostRandom ? "length"
                    : null;
            case GiftcodeKind.Batch:
                return codes.Uses is < 1 or > MostUses ? "uses"
                    : codes.Count is < 1 or > GiftcodeCodes.MostPerBatch ? "count"
                    : GiftcodeCodes.PrefixOf(codes.Prefix) is null ? "prefix"
                    : codes.RandomLength is < GiftcodeCodes.LeastRandom or > GiftcodeCodes.MostRandom ? "length"
                    : null;
            case GiftcodeKind.Personal:
                var players = codes.Players?.Select(username => username.Trim().ToLowerInvariant()).Where(username => username.Length > 0).Distinct().Count() ?? 0;
                return players is < 1 or > GiftcodeCodes.MostPerBatch ? "players"
                    : GiftcodeCodes.PrefixOf(codes.Prefix) is null ? "prefix"
                    : codes.RandomLength is < GiftcodeCodes.LeastRandom or > GiftcodeCodes.MostRandom ? "length"
                    : null;
            default:
                return "kind";
        }
    }

    // The usernames of a kind 3 click, as the database keeps them (lower case, V003), each once, in the order typed; none for the others.
    private static string[] PlayersOf(GiftcodeKind kind, GiftcodeCodesInput codes) =>
        kind == GiftcodeKind.Personal
            ? [.. (codes.Players ?? []).Select(username => username.Trim().ToLowerInvariant()).Where(username => username.Length > 0).Distinct(StringComparer.Ordinal)]
            : [];

    private static IReadOnlyList<string> Generate(GiftcodeKind kind, GiftcodeCodesInput codes, string[] players) =>
        GiftcodeCodes.Generate(kind switch
        {
            GiftcodeKind.Shared => 1,
            GiftcodeKind.Batch => codes.Count,
            _ => players.Length,
        }, codes.RandomLength, codes.Prefix);

    // Labels each once, in order; nothing else is changed.
    private static GiftcodeCampaignRules Tidy(GiftcodeCampaignRules rules)
    {
        ArgumentNullException.ThrowIfNull(rules);
        return rules with { Labels = rules.Labels is { Count: > 0 } labels ? [.. labels.Distinct().Order()] : null };
    }

    private static byte[] HashOf(object request) => SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(request, Canonical));

    // The settings after the amounts and the secret, in the functions' order: starts, ends, daily window, caps, audience.
    private static void AddSettings(NpgsqlCommand command, GiftcodeCampaignRules rules)
    {
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.TimestampTz, Value = rules.StartsAt.ToUniversalTime() });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.TimestampTz, Value = rules.EndsAt.ToUniversalTime() });
        command.Parameters.Add(Smallint(rules.DailyFrom));
        command.Parameters.Add(Smallint(rules.DailyTo));
        command.Parameters.Add(Integer(rules.MostUses));
        command.Parameters.Add(Bigint(rules.Budget));
        command.Parameters.Add(Smallint(rules.PerPlayer));
        command.Parameters.Add(Integer(rules.DailyMost));
        command.Parameters.Add(Smallint(rules.NewWithinDays));
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Boolean, Value = rules.NeedsPhone });
        command.Parameters.Add(Bigint(rules.LeastDeposit));
        command.Parameters.Add(new NpgsqlParameter
        {
            NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Smallint,
            Value = rules.Labels is { } labels ? labels.ToArray() : DBNull.Value,
        });
    }

    // A refusal of the functions or of V520's CHECKs, in words of the page; null for anything else (thrown on).
    private static GiftcodeAdminAnswer? AnswerOf(PostgresException ex) => ex.SqlState switch
    {
        "GFT02" => new GiftcodeAdminAnswer(GiftcodeAdminResult.Conflict),
        "GFT03" => new GiftcodeAdminAnswer(GiftcodeAdminResult.CodeTaken, Names: NamesOf(ex)),
        "GFT04" => new GiftcodeAdminAnswer(GiftcodeAdminResult.NotPersons, Names: NamesOf(ex)),
        "GFT05" => new GiftcodeAdminAnswer(GiftcodeAdminResult.AlreadyNamed, Names: NamesOf(ex)),
        "GFT07" => new GiftcodeAdminAnswer(GiftcodeAdminResult.Ended),
        "GFT08" => new GiftcodeAdminAnswer(GiftcodeAdminResult.BelowUsed, Problem: "per_player"),
        PostgresErrorCodes.CheckViolation when ex.ConstraintName == "ck_giftcode_campaign_uses" => new GiftcodeAdminAnswer(GiftcodeAdminResult.BelowUsed, Problem: "uses"),
        PostgresErrorCodes.CheckViolation when ex.ConstraintName == "ck_giftcode_campaign_budget" => new GiftcodeAdminAnswer(GiftcodeAdminResult.BelowUsed, Problem: "budget"),
        _ => null,
    };

    // The names a refusal lists after its words ("…: A, B" — V521; DETAIL is redacted by Npgsql, the message is not). Codes and usernames
    // hold no comma.
    private static string[] NamesOf(PostgresException ex) =>
        ex.MessageText.IndexOf(": ", StringComparison.Ordinal) is var at and >= 0
            ? ex.MessageText[(at + 2)..].Split(", ", StringSplitOptions.RemoveEmptyEntries)
            : [];

    private async Task<JsonNode?> CampaignNodeAsync(long id, CancellationToken cancellationToken) =>
        await CampaignAsync(id, cancellationToken).ConfigureAwait(false) is { } text ? JsonNode.Parse(text) : null;

    private NpgsqlParameter DayStart() =>
        new() { NpgsqlDbType = NpgsqlDbType.TimestampTz, Value = calendar.StartOf(calendar.BusinessDayOf(time.GetUtcNow())) };

    private async Task<string> ReadAsync(string sql, NpgsqlParameter[] parameters, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(sql);
        command.Parameters.AddRange(parameters);
        return await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is string text ? text : "null";
    }

    private static NpgsqlParameter Bigint(long? value) => new() { NpgsqlDbType = NpgsqlDbType.Bigint, Value = value is { } v ? v : DBNull.Value };

    private static NpgsqlParameter Integer(int? value) => new() { NpgsqlDbType = NpgsqlDbType.Integer, Value = value is { } v ? v : DBNull.Value };

    private static NpgsqlParameter Smallint(short? value) => new() { NpgsqlDbType = NpgsqlDbType.Smallint, Value = value is { } v ? v : DBNull.Value };

    private static NpgsqlParameter Text(string? value) => new() { NpgsqlDbType = NpgsqlDbType.Text, Value = value is null ? DBNull.Value : value };

    private static NpgsqlParameter Texts(IReadOnlyList<string> values) => new() { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Text, Value = values.ToArray() };
}
