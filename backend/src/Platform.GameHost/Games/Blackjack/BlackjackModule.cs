using Platform.Infrastructure.Hosting.Modules;

namespace Platform.GameHost.Games.Blackjack;

/// <summary>
/// Blackjack (gid 13), in the house rooms.
/// </summary>
internal sealed class BlackjackModule : IGameHostModule
{
    public void AddServices(WebApplicationBuilder builder) => builder.Services.AddBlackjack();

    /// <summary>None of its own: its rooms are reached through the realtime frame's house rooms.</summary>
    public void MapEndpoints(WebApplication app)
    {
    }
}
