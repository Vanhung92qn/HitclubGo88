namespace Platform.Infrastructure.Lobby;

/// <summary>
/// A slot game's Vietnamese name by its gid, for the virtual jackpot news (News &amp; Mail lane, Phase 2c-A): the versions of
/// <c>Games.Slots.SlotMachines.All</c> the news may name, as the admin SPA names them (Platform.Admin/web/src/Games.tsx, MiniSlot.tsx).
/// A gid with no name here is not a slot this server announces, so the virtual jackpot news skips it.
/// </summary>
public static class SlotGameNames
{
    private static readonly Dictionary<short, string> Names = new()
    {
        [199] = "Mini Poker",
    };

    /// <summary>The game's name, or null for a gid this server does not run as a slot.</summary>
    public static string? NameOf(short gameId) => Names.TryGetValue(gameId, out var name) ? name : null;
}
