using Platform.Infrastructure.Hosting.Modules;

namespace Platform.GameHost.Games.TrenDuoi;

/// <summary>
/// Trên Dưới: its requests in the realtime socket's zone table, its narrator, its sweep and its bots.
/// </summary>
internal sealed class TrenDuoiModule : IGameHostModule
{
    public void AddServices(WebApplicationBuilder builder) => builder.Services.AddTrenDuoi(builder.Configuration);

    /// <summary>None of its own: its requests come through the realtime socket.</summary>
    public void MapEndpoints(WebApplication app)
    {
    }
}
