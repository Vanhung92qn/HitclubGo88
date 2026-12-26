using Platform.Core.Identity;
using Platform.GameHost.Realtime;

namespace Platform.GameHost.Games.Live.Chat;

/// <summary>
/// A chat room that shares its PLUGIN with another game's on the same socket, and so cannot declare that plugin's "say" command for
/// itself: a zone command is declared once a (zone, plugin, cmd). Today one plugin is shared — the generation-B clients'
/// <c>"numberGameChatPlugin"</c>, named by Lô Đề Siêu Tốc MD5's page (2303, docs/cong/go88/HOP-DONG-LO-DE.md §9) and by Number Game's
/// (609, docs/cong/go88/HOP-DONG-NUMBER-GAME.md §6), each with a room of its own.
/// <para>
/// The game that declares the command (Lô Đề: it was there first) asks every other room of the plugin whether the line is ITS page's,
/// by what the zone listens with (<see cref="Owns"/>), and the first that owns it takes the line. A page opened replaces what the zone
/// watched of the plugin (<see cref="IZoneWatches.Watch"/>), so the newest page open is the one asked — what the player is looking at.
/// </para>
/// </summary>
internal interface ISharedChatPluginRoom
{
    /// <summary>The plugin both pages name.</summary>
    string Plugin { get; }

    /// <summary>
    /// Work loop: whether this zone's open page is THIS room's — it listens through a watch of this room. A page whose listening was
    /// dropped (its socket's queue was full) owns nothing here: it asks to listen again when it opens again, and until then its lines
    /// are dropped, as its own history is.
    /// </summary>
    bool Owns(IZoneWatches zone);

    /// <summary>
    /// Says the line in this room, by the room's own rules: the words to show the player in a popup when it is refused, null when it was
    /// kept (the room tells it) or when it is a line the page's own box cannot send (empty, too long) — dropped without a word.
    /// </summary>
    Task<string?> SayAsync(Session session, string written, CancellationToken cancellationToken);

    /// <summary>The frame a refusal is told in: this room's error frame, with <paramref name="words"/> in its popup.</summary>
    System.Text.Json.Nodes.JsonArray Refused(string words);
}
