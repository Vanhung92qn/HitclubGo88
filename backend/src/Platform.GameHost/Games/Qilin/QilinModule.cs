using Platform.Infrastructure.Hosting.Modules;

namespace Platform.GameHost.Games.Qilin;

/// <summary>
/// Kỳ Lân, on the Dual socket.
/// </summary>
internal sealed class QilinModule : IGameHostModule
{
    public void AddServices(WebApplicationBuilder builder) => builder.Services.AddQilin(builder.Configuration);

    /// <summary>None of its own: its requests come through the realtime frame's Dual gateway.</summary>
    public void MapEndpoints(WebApplication app)
    {
    }
}
