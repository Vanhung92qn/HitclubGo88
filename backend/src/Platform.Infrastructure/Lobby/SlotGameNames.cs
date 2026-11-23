namespace Platform.Infrastructure.Lobby;

/// <summary>
/// A slot game's Vietnamese name by its gid, for the virtual jackpot news (News &amp; Mail lane, Phase 2c-A). The seven versions of
/// <c>Games.Slots.SlotMachines.All</c>, named as the admin SPA already names them (Platform.Admin/web/src/Games.tsx, MiniSlot.tsx).
/// A gid with no name here is not a slot this server runs — its virtual board does not exist — so the virtual jackpot news skips it.
/// </summary>
public static class SlotGameNames
{
    private static readonly Dictionary<short, string> Names = new()
    {
        [199] = "Mini Poker",
        [202] = "Kim Cương",
        [204] = "Thần Tài",
        [205] = "Thủy Cung",
        [217] = "Hải Tặc",
        [218] = "Avenger",
        [219] = "Dragon Ball",
    };

    /// <summary>The game's name, or null for a gid this server does not run as a slot.</summary>
    public static string? NameOf(short gameId) => Names.TryGetValue(gameId, out var name) ? name : null;
}
