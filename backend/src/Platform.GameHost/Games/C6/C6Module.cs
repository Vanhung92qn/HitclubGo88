using Platform.Infrastructure.Hosting;
using Platform.Infrastructure.Hosting.Modules;

namespace Platform.GameHost.Games.C6;

/// <summary>
/// The C6 frame (<see cref="C6Hosting"/>): the Centrifuge socket every C6 bundle opens, and the REST its game is played
/// over. After every C6 game's block, as the cc30 frame is after its games'. A host whose portal has no C6 client
/// registers no <see cref="IC6Dialect"/> and no <see cref="IC6Game"/>: then nothing here is added or mapped at all.
/// </summary>
internal sealed class C6Module : IGameHostModule
{
    public void AddServices(WebApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        if (builder.Services.Any(descriptor => descriptor.ServiceType == typeof(IC6Game)))
        {
            builder.Services.AddC6(builder.Configuration);
        }
    }

    public void MapEndpoints(WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);
        if (app.Services.GetService<IC6Dialect>() is not null && app.Services.GetServices<IC6Game>().Any())
        {
            app.MapC6();
        }
    }
}
