namespace Platform.GameHost.Games.Dual;

internal static class DualServiceCollectionExtensions
{
    /// <summary>
    /// The Dual socket's gateway (docs/HOP-DONG-DUAL.md): the requests of every <see cref="IDualGame"/> the host registers,
    /// each game from its own folder. Built with the zone requests (ZoneCommands, at MapRealtimeEndpoints): a declaration it
    /// refuses stops the host at startup.
    /// </summary>
    public static IServiceCollection AddDualGateway(this IServiceCollection services) =>
        services.AddSingleton<DualGateway>();
}
