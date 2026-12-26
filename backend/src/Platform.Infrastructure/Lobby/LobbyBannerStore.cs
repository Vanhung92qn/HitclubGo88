using Npgsql;
using NpgsqlTypes;

namespace Platform.Infrastructure.Lobby;

/// <summary>
/// A banner the lobby shows now: on and inside its window (V530, V831). <see cref="Hash"/> is the sha256 of its picture;
/// <see cref="Action"/>, <see cref="Link"/> and <see cref="GameId"/> are what a tap does on Sunwin's wire, <see cref="Tap"/> and
/// <see cref="TapArgument"/> on the generation-B clients' (<see cref="BannerTap"/>).
/// </summary>
public sealed record ShownBanner(
    long Id, byte[] Hash, BannerImageType Type, BannerAction Action, string? Link, int? GameId, BannerTap Tap, string? TapArgument)
{
    /// <summary>The file name its picture is served under (<see cref="BannerCommands.FileNameOf"/>).</summary>
    public string FileName => BannerCommands.FileNameOf(Id, Hash, Type, Action);

    /// <summary>What fetchBanner sends as <c>url</c> (<see cref="BannerCommands.CommandOf"/>).</summary>
    public string Command => BannerCommands.CommandOf(Action, Link, GameId);

    /// <summary>What the generation-B clients read as <c>action.&lt;platform&gt;.gameid</c> (<see cref="BannerTapTargets.GameIdOf"/>).</summary>
    public string GameIdCommand => BannerTapTargets.GameIdOf(Tap, TapArgument);

    /// <summary>What they read as <c>namebanner</c> (<see cref="BannerTapTargets.NameOf"/>).</summary>
    public string Name => BannerTapTargets.NameOf(Id);
}

/// <summary>One banner picture as stored: its bytes, kind and sha256.</summary>
public sealed record BannerImage(byte[] Bytes, BannerImageType Type, byte[] Hash)
{
    /// <summary>The picture's media type, as it is served.</summary>
    public string MediaType => BannerPicture.MediaTypeOf(Type);
}

/// <summary>The customer-care links as the admin set them (V531); null = unset.</summary>
public sealed record SupportLinks(string? Chat, string? VipChat)
{
    /// <summary>No link set.</summary>
    public static readonly SupportLinks None = new(null, null);

    /// <summary>get-bid's <c>liveChatUrl</c>: the plain link, or "".</summary>
    public string ChatUrl => Chat ?? "";

    /// <summary>get-bid's <c>vipLiveChatUrl</c>: the VIP link, else the plain one, else "" — a VIP player never gets "" while a link is set.</summary>
    public string VipChatUrl => VipChat ?? Chat ?? "";
}

/// <summary>
/// The lobby's banners and customer-care links as the Api reads them (V530, V531; connected as platform_app, which only reads both tables).
/// The admin writes them through its own functions; nothing here writes.
/// </summary>
public sealed class LobbyBannerStore(NpgsqlDataSource dataSource)
{
    // "Now" is the database's clock, as the page's "showing" says (game.admin_lobby_banners).
    private const string ShownSql =
        """
        SELECT id, image_hash, image_type, action, link, game_id, tap, tap_arg
          FROM game.lobby_banner
         WHERE enabled AND (starts_at IS NULL OR starts_at <= now()) AND (ends_at IS NULL OR ends_at > now())
         ORDER BY position, id
        """;

    /// <summary>The banners shown now, in order, without their pictures.</summary>
    public async Task<IReadOnlyList<ShownBanner>> ReadShownAsync(CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(ShownSql);
        var shown = new List<ShownBanner>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            shown.Add(new ShownBanner(
                reader.GetInt64(0),
                (byte[])reader[1],
                (BannerImageType)reader.GetInt16(2),
                (BannerAction)reader.GetInt16(3),
                reader.IsDBNull(4) ? null : reader.GetString(4),
                reader.IsDBNull(5) ? null : reader.GetInt16(5),
                (BannerTap)reader.GetInt16(6),
                reader.IsDBNull(7) ? null : reader.GetString(7)));
        }

        return shown;
    }

    /// <summary>
    /// The picture of banner <paramref name="id"/> when its hash starts with <paramref name="hashPrefix"/> (hex, <see cref="BannerCommands.HashDigits"/>
    /// digits), else null — the hash is compared in the database first, so a wrong guess reads no picture.
    /// </summary>
    public async Task<BannerImage?> ReadImageAsync(long id, string hashPrefix, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(hashPrefix);
        if (hashPrefix.Length != BannerCommands.HashDigits)
        {
            return null;
        }

        await using var command = dataSource.CreateCommand(
            "SELECT image, image_type, image_hash FROM game.lobby_banner WHERE id = $1 AND substring(image_hash FROM 1 FOR 8) = $2");
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = id });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bytea, Value = Convert.FromHexString(hashPrefix) });
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false)
            ? new BannerImage((byte[])reader[0], (BannerImageType)reader.GetInt16(1), (byte[])reader[2])
            : null;
    }

    /// <summary>
    /// The kind of banner <paramref name="id"/>'s picture when its hash starts with <paramref name="hashPrefix"/>, else null: whether the name
    /// still names a picture, without reading it.
    /// </summary>
    public async Task<BannerImageType?> ReadImageTypeAsync(long id, string hashPrefix, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(hashPrefix);
        if (hashPrefix.Length != BannerCommands.HashDigits)
        {
            return null;
        }

        await using var command = dataSource.CreateCommand(
            "SELECT image_type FROM game.lobby_banner WHERE id = $1 AND substring(image_hash FROM 1 FOR 8) = $2");
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = id });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bytea, Value = Convert.FromHexString(hashPrefix) });
        return await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is short type ? (BannerImageType)type : null;
    }

    /// <summary>The customer-care links.</summary>
    public async Task<SupportLinks> ReadSupportAsync(CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand("SELECT chat_url, vip_chat_url FROM game.lobby_support WHERE id = 1");
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false)
            ? new SupportLinks(reader.IsDBNull(0) ? null : reader.GetString(0), reader.IsDBNull(1) ? null : reader.GetString(1))
            : SupportLinks.None;
    }

    /// <summary>Whether player <paramref name="playerId"/> carries the VIP label (code 7 of identity.player_label; COALESCE(label, kind), V034).</summary>
    public async Task<bool> IsVipAsync(long playerId, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand("SELECT coalesce(label, kind) = $2 FROM identity.player WHERE id = $1");
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = playerId });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = VipLabel });
        return await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is true;
    }

    /// <summary>The VIP label's code (identity.player_label, V034).</summary>
    public const short VipLabel = 7;
}
