using Platform.Infrastructure.Hosting.Modules;

namespace Platform.GameHost.Games.Cc30;

/// <summary>
/// The cc30 frame (Cc30Hosting): the socket.io endpoint every cc30 game is played through, and the REST they share. After every
/// cc30 game's block: it refuses a host with none, and the games' rounds are handed over before its sockets are told to go.
/// </summary>
internal sealed class Cc30Module : IGameHostModule
{
    public void AddServices(WebApplicationBuilder builder) => builder.Services
        .AddCc30(builder.Configuration)
        .AddCc30Rest();

    public void MapEndpoints(WebApplication app)
    {
        app.MapCc30();
        app.MapCc30Rest();
    }
}
