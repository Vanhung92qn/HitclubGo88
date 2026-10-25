using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Platform.LoadGen;

/// <summary>
/// What a seeded player's sockets need: the WebSocket handle (<c>?token=</c>) and the signature of its LogIn frames.
/// The signature is a live credential of the staging database: the file stays in the staging stack's own volume, and
/// nothing here ever prints it.
/// </summary>
internal sealed record PlayerCredentials(
    [property: JsonPropertyName("u")] string Username,
    [property: JsonPropertyName("p")] long PlayerId,
    [property: JsonPropertyName("w")] string WsToken,
    [property: JsonPropertyName("s")] string Signature)
{
    /// <summary>The credentials only: <see cref="object.ToString"/> of a record would print every field.</summary>
    public override string ToString() => $"PlayerCredentials {{ Username = {Username}, PlayerId = {PlayerId} }}";

    /// <summary>One JSON object per line.</summary>
    public static async Task WriteAsync(string path, IEnumerable<PlayerCredentials> players, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(players);

        var text = new StringBuilder();
        foreach (var player in players)
        {
            text.Append(JsonSerializer.Serialize(player)).Append('\n');
        }

        // Written whole, then renamed: a run never reads a half-written file.
        var temporary = path + ".tmp";
        await File.WriteAllTextAsync(temporary, text.ToString(), cancellationToken);
        File.Move(temporary, path, overwrite: true);
    }

    public static async Task<IReadOnlyList<PlayerCredentials>> ReadAsync(string path, CancellationToken cancellationToken)
    {
        var players = new List<PlayerCredentials>();
        foreach (var line in await File.ReadAllLinesAsync(path, cancellationToken))
        {
            if (line.Length > 0)
            {
                players.Add(JsonSerializer.Deserialize<PlayerCredentials>(line)
                    ?? throw new InvalidDataException($"{path}: a line is not a player."));
            }
        }

        return players;
    }
}
