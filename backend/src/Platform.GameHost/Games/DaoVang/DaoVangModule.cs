using Platform.Infrastructure.Hosting.Modules;

namespace Platform.GameHost.Games.DaoVang;

/// <summary>Đào Vàng: its requests in the realtime socket's zone table, its zones and its sweep.</summary>
internal sealed class DaoVangModule : IGameHostModule
{
    public void AddServices(WebApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.Services.AddDaoVang();
    }

    /// <summary>None of its own: its requests come through the realtime socket.</summary>
    public void MapEndpoints(WebApplication app)
    {
    }
}
