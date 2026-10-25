namespace Platform.GameHost.Games.House;

internal static class HouseServiceCollectionExtensions
{
    /// <summary>
    /// The house-banked games' rooms on zone "Simms" (docs/HOP-DONG-PHONG-NHA.md): every <see cref="IHouseRoomGame"/> and
    /// <see cref="HousePath"/> the host registers, each game from its own folder. Built with the zone requests (ZoneCommands, at
    /// MapRealtimeEndpoints): a game the gateway refuses stops the host at startup.
    /// </summary>
    public static IServiceCollection AddHouseRooms(this IServiceCollection services) =>
        services.AddSingleton<HouseRooms>();
}
