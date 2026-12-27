using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using Npgsql;
using NpgsqlTypes;
using Platform.Infrastructure.Lobby;

namespace Platform.Infrastructure.Backoffice;

/// <summary>What an admin's change to the banners or the customer-care links came to.</summary>
public enum LobbyBannerOutcome
{
    /// <summary>Written, with its audit row.</summary>
    Done,

    /// <summary>No such banner (or, for a move, it is already first / last): nothing written.</summary>
    NotFound,

    /// <summary>The picture, link, game or window cannot be shown (<see cref="LobbyBannerResult.Reason"/>): nothing written.</summary>
    Refused,

    /// <summary>There are 10 banners already: nothing written.</summary>
    Full,
}

/// <summary>A change's outcome; <see cref="Id"/> is the banner's, <see cref="Reason"/> a refusal's code.</summary>
public sealed record LobbyBannerResult(LobbyBannerOutcome Outcome, long? Id = null, string? Reason = null);

/// <summary>What a click on a banner does on Sunwin's wire, its window and whether it is on — as that line's page sends it.</summary>
public sealed record LobbyBannerSettings(BannerAction Action, string? Link, int? GameId, bool Enabled, DateTimeOffset? StartsAt, DateTimeOffset? EndsAt);

/// <summary>
/// What a tap on a banner does on the generation-B wire (V831), its window and whether it is on — as this line's page ("Banner sảnh") sends
/// it. <paramref name="Argument"/> is the tap's one argument, or null for a tap that takes none (<see cref="BannerTapTargets.Refusal"/>).
/// </summary>
public sealed record LobbyBannerTapSettings(BannerTap Tap, string? Argument, bool Enabled, DateTimeOffset? StartsAt, DateTimeOffset? EndsAt);

/// <summary>
/// An event of the lobby's event popup (V834): its line in the popup's list, what its button opens
/// (<see cref="BannerTapTargets.EventTaps"/>), its window and whether it is on.
/// </summary>
public sealed record LobbyEventSettings(string Title, BannerTap Tap, string? Argument, bool Enabled, DateTimeOffset? StartsAt, DateTimeOffset? EndsAt);

/// <summary>
/// The lobby's banners and customer-care links at the admin panel (V530, V531; the owner 2026-11-27), connected as backoffice_app: each
/// change through a SECURITY DEFINER function (news_mail_writer) with its audit row, in one transaction; the lists and the preview's picture
/// through admin_board_reader's reads. A picture is checked with the one rule (<see cref="BannerImages.Read"/>), a tap with
/// <see cref="BannerTapTargets.Refusal"/>, then the tables' CHECKs have the last word. The admin host writes nothing the Api reads but these
/// two tables.
/// <para>
/// This line's page ("Banner sảnh", V831) writes the generation-B tap (<see cref="SetTapAsync"/>); <see cref="UpdateAsync"/>,
/// <see cref="BannerCommands.LobbyGames"/> and the customer-care links are Sunwin's, left in place and unread here (its links moved to the
/// lead's "Mùa &amp; link sảnh" page for these portals).
/// </para>
/// </summary>
public sealed class LobbyBannerAdmin(NpgsqlDataSource dataSource)
{
    /// <summary>Banners at the most (game.admin_add_lobby_banner's cap).</summary>
    public const int MostBanners = 10;

    /// <summary>
    /// Banners the generation-B lobby DRAWS: its prefab holds five <c>page_N</c> nodes and the controller walks that array, dropping every
    /// banner past it without a word (BannerController.ts:81-93 initData, both clients). The page warns past the fifth shown.
    /// </summary>
    public const int MostShown = 5;

    /// <summary>Events at the most (game.admin_add_lobby_event's cap).</summary>
    public const int MostEvents = 10;

    /// <summary>An event's line in the popup's list, in characters, as ck_lobby_banner_spot.</summary>
    public const int MostTitleLength = 30;

    /// <summary>Every banner (on or off), in order, as JSON, without its picture.</summary>
    public async Task<string> ListAsync(CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = new NpgsqlCommand("SELECT game.admin_lobby_banners()::text", connection);
        return (string?)await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) ?? "[]";
    }

    /// <summary>The customer-care links as JSON (chatUrl, vipChatUrl, updatedBy, updatedAt).</summary>
    public async Task<string> SupportAsync(CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = new NpgsqlCommand("SELECT game.admin_lobby_support()::text", connection);
        return (string?)await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) ?? "{}";
    }

    /// <summary>A banner's picture for the page's preview; null when there is no such banner.</summary>
    public async Task<BannerImage?> ImageAsync(long id, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = new NpgsqlCommand("SELECT image, image_type, image_hash FROM game.admin_lobby_banner_image($1)", connection);
        command.Parameters.Add(Bigint(id));
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false)
            ? new BannerImage((byte[])reader[0], (BannerImageType)reader.GetInt16(1), (byte[])reader[2])
            : null;
    }

    /// <summary>Adds a banner with <paramref name="image"/> at the end, off, doing nothing on a click.</summary>
    public Task<LobbyBannerResult> AddAsync(byte[] image, long actorUserId, string actorUsername, IPAddress? ip, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(image);
        var (picture, refusal) = BannerImages.Read(image);
        if (picture is null)
        {
            return Task.FromResult(new LobbyBannerResult(LobbyBannerOutcome.Refused, Reason: refusal));
        }

        return WriteAsync(
            "SELECT game.admin_add_lobby_banner($1, $2, $3, $4, $5)",
            command =>
            {
                command.Parameters.Add(Bytes(image));
                command.Parameters.Add(Smallint((short)picture.Type));
                command.Parameters.Add(Int(picture.Width));
                command.Parameters.Add(Int(picture.Height));
                command.Parameters.Add(By(actorUsername));
            },
            "lobby.banner.add",
            answer => (answer as long?, PictureDetail(image, picture)),
            actorUserId,
            ip,
            cancellationToken);
    }

    /// <summary>
    /// Adds an event with <paramref name="image"/> at the end of the popup's list, off, with a dead button (V834). Its picture is drawn at
    /// its own pixels, so one past the popup's frame is refused (<c>past_event_frame</c>).
    /// </summary>
    public Task<LobbyBannerResult> AddEventAsync(
        byte[] image, string? title, long actorUserId, string actorUsername, IPAddress? ip, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(image);
        var line = (title ?? "").Trim();
        if (TitleRefusalOf(line) is { } why)
        {
            return Task.FromResult(new LobbyBannerResult(LobbyBannerOutcome.Refused, Reason: why));
        }

        var (picture, refusal) = EventPictureOf(image);
        if (picture is null)
        {
            return Task.FromResult(new LobbyBannerResult(LobbyBannerOutcome.Refused, Reason: refusal));
        }

        return WriteAsync(
            "SELECT game.admin_add_lobby_event($1, $2, $3, $4, $5, $6)",
            command =>
            {
                command.Parameters.Add(Bytes(image));
                command.Parameters.Add(Smallint((short)picture.Type));
                command.Parameters.Add(Int(picture.Width));
                command.Parameters.Add(Int(picture.Height));
                command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = line });
                command.Parameters.Add(By(actorUsername));
            },
            "lobby.event.add",
            answer => (answer as long?, PictureDetail(image, picture)),
            actorUserId,
            ip,
            cancellationToken);
    }

    /// <summary>Gives event <paramref name="id"/> a new picture (its URL changes with it); <see cref="LobbyBannerOutcome.NotFound"/> for a banner's id.</summary>
    public Task<LobbyBannerResult> SetEventImageAsync(
        long id, byte[] image, long actorUserId, string actorUsername, IPAddress? ip, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(image);
        var (picture, refusal) = EventPictureOf(image);
        if (picture is null)
        {
            return Task.FromResult(new LobbyBannerResult(LobbyBannerOutcome.Refused, Reason: refusal));
        }

        return WriteAsync(
            "SELECT game.admin_set_lobby_event_image($1, $2, $3, $4, $5, $6)",
            command =>
            {
                command.Parameters.Add(Bigint(id));
                command.Parameters.Add(Bytes(image));
                command.Parameters.Add(Smallint((short)picture.Type));
                command.Parameters.Add(Int(picture.Width));
                command.Parameters.Add(Int(picture.Height));
                command.Parameters.Add(By(actorUsername));
            },
            "lobby.event.image",
            answer => answer is true ? (id, PictureDetail(image, picture)) : (null, null),
            actorUserId,
            ip,
            cancellationToken);
    }

    /// <summary>
    /// Sets event <paramref name="id"/>'s line, what its button opens, whether it is on and its window (V834);
    /// <see cref="LobbyBannerOutcome.NotFound"/> for a banner's id.
    /// </summary>
    public Task<LobbyBannerResult> SetEventAsync(
        long id, LobbyEventSettings settings, long actorUserId, string actorUsername, IPAddress? ip, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(settings);
        if (EventRefusalOf(settings) is { } reason)
        {
            return Task.FromResult(new LobbyBannerResult(LobbyBannerOutcome.Refused, Reason: reason));
        }

        var line = settings.Title.Trim();
        // Npgsql writes a timestamptz only from offset 0: the page sends Vietnam time (+07:00).
        var startsAt = settings.StartsAt?.ToUniversalTime();
        var endsAt = settings.EndsAt?.ToUniversalTime();
        return WriteAsync(
            "SELECT game.admin_set_lobby_event($1, $2, $3, $4, $5, $6, $7, $8)",
            command =>
            {
                command.Parameters.Add(Bigint(id));
                command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = line });
                command.Parameters.Add(Smallint((short)settings.Tap));
                command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = (object?)settings.Argument ?? DBNull.Value });
                command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Boolean, Value = settings.Enabled });
                command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.TimestampTz, Value = (object?)startsAt ?? DBNull.Value });
                command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.TimestampTz, Value = (object?)endsAt ?? DBNull.Value });
                command.Parameters.Add(By(actorUsername));
            },
            "lobby.event.update",
            answer => answer is true
                ? (id, JsonSerializer.Serialize(new
                {
                    title = line,
                    tap = (short)settings.Tap,
                    tapArg = settings.Argument,
                    enabled = settings.Enabled,
                    startsAt,
                    endsAt,
                }))
                : (null, null),
            actorUserId,
            ip,
            cancellationToken);
    }

    /// <summary>Gives banner <paramref name="id"/> a new picture (its URL changes with it).</summary>
    public Task<LobbyBannerResult> SetImageAsync(long id, byte[] image, long actorUserId, string actorUsername, IPAddress? ip, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(image);
        var (picture, refusal) = BannerImages.Read(image);
        if (picture is null)
        {
            return Task.FromResult(new LobbyBannerResult(LobbyBannerOutcome.Refused, Reason: refusal));
        }

        return WriteAsync(
            "SELECT game.admin_set_lobby_banner_image($1, $2, $3, $4, $5, $6)",
            command =>
            {
                command.Parameters.Add(Bigint(id));
                command.Parameters.Add(Bytes(image));
                command.Parameters.Add(Smallint((short)picture.Type));
                command.Parameters.Add(Int(picture.Width));
                command.Parameters.Add(Int(picture.Height));
                command.Parameters.Add(By(actorUsername));
            },
            "lobby.banner.image",
            answer => answer is true ? (id, PictureDetail(image, picture)) : (null, null),
            actorUserId,
            ip,
            cancellationToken);
    }

    /// <summary>Sets what banner <paramref name="id"/> does on a click, whether it is on and its window.</summary>
    public Task<LobbyBannerResult> UpdateAsync(long id, LobbyBannerSettings settings, long actorUserId, string actorUsername, IPAddress? ip, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(settings);
        if (RefusalOf(settings) is { } reason)
        {
            return Task.FromResult(new LobbyBannerResult(LobbyBannerOutcome.Refused, Reason: reason));
        }

        var link = settings.Action == BannerAction.Link ? settings.Link : null;
        var game = settings.Action == BannerAction.Game ? settings.GameId : null;
        // Npgsql writes a timestamptz only from offset 0: the page sends Vietnam time (+07:00).
        var startsAt = settings.StartsAt?.ToUniversalTime();
        var endsAt = settings.EndsAt?.ToUniversalTime();
        return WriteAsync(
            "SELECT game.admin_update_lobby_banner($1, $2, $3, $4, $5, $6, $7, $8)",
            command =>
            {
                command.Parameters.Add(Bigint(id));
                command.Parameters.Add(Smallint((short)settings.Action));
                command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = (object?)link ?? DBNull.Value });
                command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = game is { } g ? (object)(short)g : DBNull.Value });
                command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Boolean, Value = settings.Enabled });
                command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.TimestampTz, Value = (object?)startsAt ?? DBNull.Value });
                command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.TimestampTz, Value = (object?)endsAt ?? DBNull.Value });
                command.Parameters.Add(By(actorUsername));
            },
            "lobby.banner.update",
            answer => answer is true
                ? (id, JsonSerializer.Serialize(new { action = (short)settings.Action, link, gameId = game, enabled = settings.Enabled, startsAt, endsAt }))
                : (null, null),
            actorUserId,
            ip,
            cancellationToken);
    }

    /// <summary>Sets what a tap on banner <paramref name="id"/> does on the generation-B wire, whether it is on and its window (V831).</summary>
    public Task<LobbyBannerResult> SetTapAsync(
        long id, LobbyBannerTapSettings settings, long actorUserId, string actorUsername, IPAddress? ip, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(settings);
        if (TapRefusalOf(settings) is { } reason)
        {
            return Task.FromResult(new LobbyBannerResult(LobbyBannerOutcome.Refused, Reason: reason));
        }

        // Npgsql writes a timestamptz only from offset 0: the page sends Vietnam time (+07:00).
        var startsAt = settings.StartsAt?.ToUniversalTime();
        var endsAt = settings.EndsAt?.ToUniversalTime();
        return WriteAsync(
            "SELECT game.admin_set_lobby_banner_tap($1, $2, $3, $4, $5, $6, $7)",
            command =>
            {
                command.Parameters.Add(Bigint(id));
                command.Parameters.Add(Smallint((short)settings.Tap));
                command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = (object?)settings.Argument ?? DBNull.Value });
                command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Boolean, Value = settings.Enabled });
                command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.TimestampTz, Value = (object?)startsAt ?? DBNull.Value });
                command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.TimestampTz, Value = (object?)endsAt ?? DBNull.Value });
                command.Parameters.Add(By(actorUsername));
            },
            "lobby.banner.tap",
            answer => answer is true
                ? (id, JsonSerializer.Serialize(new
                {
                    tap = (short)settings.Tap,
                    tapArg = settings.Argument,
                    enabled = settings.Enabled,
                    startsAt,
                    endsAt,
                }))
                : (null, null),
            actorUserId,
            ip,
            cancellationToken);
    }

    /// <summary>Removes banner <paramref name="id"/>; its audit row keeps what it was.</summary>
    public Task<LobbyBannerResult> DeleteAsync(long id, long actorUserId, IPAddress? ip, CancellationToken cancellationToken) =>
        WriteAsync(
            "SELECT game.admin_delete_lobby_banner($1)::text",
            command => command.Parameters.Add(Bigint(id)),
            "lobby.banner.delete",
            answer => answer is string was ? (id, was) : (null, null),
            actorUserId,
            ip,
            cancellationToken);

    /// <summary>Moves banner <paramref name="id"/> one place up (<paramref name="up"/>) or down; <see cref="LobbyBannerOutcome.NotFound"/> at the list's edge.</summary>
    public Task<LobbyBannerResult> MoveAsync(long id, bool up, long actorUserId, string actorUsername, IPAddress? ip, CancellationToken cancellationToken) =>
        WriteAsync(
            "SELECT game.admin_move_lobby_banner($1, $2, $3)",
            command =>
            {
                command.Parameters.Add(Bigint(id));
                command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Boolean, Value = up });
                command.Parameters.Add(By(actorUsername));
            },
            "lobby.banner.move",
            answer => answer is true ? (id, JsonSerializer.Serialize(new { up })) : (null, null),
            actorUserId,
            ip,
            cancellationToken);

    /// <summary>Sets both customer-care links; "" or null unsets one. The audit row keeps what they were.</summary>
    public Task<LobbyBannerResult> SetSupportAsync(string? chatUrl, string? vipChatUrl, long actorUserId, string actorUsername, IPAddress? ip, CancellationToken cancellationToken)
    {
        var chat = string.IsNullOrWhiteSpace(chatUrl) ? null : chatUrl.Trim();
        var vip = string.IsNullOrWhiteSpace(vipChatUrl) ? null : vipChatUrl.Trim();
        if ((chat is not null ? BannerCommands.LinkRefusal(chat) : null) is { } chatRefusal)
        {
            return Task.FromResult(new LobbyBannerResult(LobbyBannerOutcome.Refused, Reason: "chat_" + chatRefusal));
        }

        if ((vip is not null ? BannerCommands.LinkRefusal(vip) : null) is { } vipRefusal)
        {
            return Task.FromResult(new LobbyBannerResult(LobbyBannerOutcome.Refused, Reason: "vip_" + vipRefusal));
        }

        return WriteAsync(
            "SELECT game.admin_set_lobby_support($1, $2, $3)::text",
            command =>
            {
                command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = (object?)chat ?? DBNull.Value });
                command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = (object?)vip ?? DBNull.Value });
                command.Parameters.Add(By(actorUsername));
            },
            "lobby.support.links",
            answer => answer is string was ? (1, JsonSerializer.Serialize(new { was = JsonNode.Parse(was), chatUrl = chat, vipChatUrl = vip })) : (null, null),
            actorUserId,
            ip,
            cancellationToken,
            target: "lobby_support");
    }

    /// <summary>
    /// Why <paramref name="settings"/> cannot be a banner's, or null: <c>bad_action</c>, <c>link_too_long</c> / <c>link_not_https</c>, <c>not_a_lobby_game</c>
    /// (a game the lobby does not open full-screen, <see cref="BannerCommands.LobbyGames"/>), <c>bad_window</c> (an end at or before the start).
    /// </summary>
    public static string? RefusalOf(LobbyBannerSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        if (!Enum.IsDefined(settings.Action))
        {
            return "bad_action";
        }

        if (settings.Action == BannerAction.Link && (settings.Link is null ? "not_https" : BannerCommands.LinkRefusal(settings.Link)) is { } link)
        {
            return "link_" + link;
        }

        if (settings.Action == BannerAction.Game && (settings.GameId is not { } game || !BannerCommands.LobbyGames.Contains(game)))
        {
            return "not_a_lobby_game";
        }

        return settings.StartsAt is { } starts && settings.EndsAt is { } ends && ends <= starts ? "bad_window" : null;
    }

    /// <summary>
    /// Why <paramref name="settings"/> cannot be a banner's on the generation-B wire, or null: a refusal of
    /// <see cref="BannerTapTargets.Refusal"/> (<c>bad_tap</c>, <c>link_too_long</c> / <c>link_not_https</c>, <c>not_a_lobby_tile</c>,
    /// <c>not_a_setting</c>, <c>takes_no_argument</c>), or <c>bad_window</c> (an end at or before the start).
    /// </summary>
    public static string? TapRefusalOf(LobbyBannerTapSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        if (BannerTapTargets.Refusal(settings.Tap, settings.Argument) is { } refusal)
        {
            return refusal;
        }

        return settings.StartsAt is { } starts && settings.EndsAt is { } ends && ends <= starts ? "bad_window" : null;
    }

    /// <summary>
    /// Why <paramref name="settings"/> cannot be an event's, or null: <c>no_title</c> / <c>title_too_long</c>, a refusal of
    /// <see cref="BannerTapTargets.EventRefusal"/> (<c>not_an_event_tap</c>, <c>not_a_lobby_tile</c>, <c>takes_no_argument</c>), or
    /// <c>bad_window</c> (an end at or before the start).
    /// </summary>
    public static string? EventRefusalOf(LobbyEventSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        if (TitleRefusalOf(settings.Title.Trim()) is { } title)
        {
            return title;
        }

        if (BannerTapTargets.EventRefusal(settings.Tap, settings.Argument) is { } refusal)
        {
            return refusal;
        }

        return settings.StartsAt is { } starts && settings.EndsAt is { } ends && ends <= starts ? "bad_window" : null;
    }

    private static string? TitleRefusalOf(string title) =>
        title.Length == 0 ? "no_title" : title.Length > MostTitleLength ? "title_too_long" : null;

    // A picture for the event popup: the one rule every picture passes, and then the popup's frame — its sprite draws RAW, so a larger
    // picture spills out of the popup instead of being stretched to it (BannerImages.EventWidth).
    private static (BannerPicture? Picture, string? Refusal) EventPictureOf(byte[] image)
    {
        var read = BannerImages.Read(image);
        return read.Picture is { } picture && BannerImages.IsPastEventFrame(picture.Width, picture.Height)
            ? (null, "past_event_frame")
            : read;
    }

    // Runs one write function, turning its answer into the banner it touched and the audit's detail ((null, _) = nothing done), and writes
    // the audit row in the same transaction.
    private async Task<LobbyBannerResult> WriteAsync(
        string sql, Action<NpgsqlCommand> bind, string action, Func<object?, (long? Id, string? Detail)> read, long actorUserId, IPAddress? ip,
        CancellationToken cancellationToken, string? target = null)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        object? answer;
        await using (var command = new NpgsqlCommand(sql, connection, transaction))
        {
            bind(command);
            try
            {
                answer = await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (PostgresException ex) when (ex.SqlState == "BNR01")
            {
                await transaction.RollbackAsync(cancellationToken).ConfigureAwait(false);
                return new LobbyBannerResult(LobbyBannerOutcome.Full);
            }
            catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.CheckViolation)
            {
                // The tables' CHECKs are the last word (a rule here that let something through they refuse).
                await transaction.RollbackAsync(cancellationToken).ConfigureAwait(false);
                return new LobbyBannerResult(LobbyBannerOutcome.Refused, Reason: "refused");
            }
        }

        var (id, detail) = read(answer is DBNull ? null : answer);
        if (id is null)
        {
            await transaction.RollbackAsync(cancellationToken).ConfigureAwait(false);
            return new LobbyBannerResult(LobbyBannerOutcome.NotFound);
        }

        await BackofficeAudit.WriteAsync(connection, transaction, actorUserId, action, target ?? "lobby_banner:" + id, detail, ip, cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
        return new LobbyBannerResult(LobbyBannerOutcome.Done, id);
    }

    private static string PictureDetail(byte[] image, BannerPicture picture) =>
        JsonSerializer.Serialize(new
        {
            imageHash = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(image)),
            bytes = image.Length,
            type = picture.Type == BannerImageType.Png ? "png" : "jpeg",
            width = picture.Width,
            height = picture.Height,
        });

    private static NpgsqlParameter Bigint(long value) => new() { NpgsqlDbType = NpgsqlDbType.Bigint, Value = value };

    private static NpgsqlParameter Int(int value) => new() { NpgsqlDbType = NpgsqlDbType.Integer, Value = value };

    private static NpgsqlParameter Smallint(short value) => new() { NpgsqlDbType = NpgsqlDbType.Smallint, Value = value };

    private static NpgsqlParameter Bytes(byte[] value) => new() { NpgsqlDbType = NpgsqlDbType.Bytea, Value = value };

    private static NpgsqlParameter By(string actorUsername) => new() { NpgsqlDbType = NpgsqlDbType.Text, Value = "admin:" + actorUsername };
}
