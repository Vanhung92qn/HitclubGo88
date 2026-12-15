using Microsoft.AspNetCore.Builder;

namespace Platform.Infrastructure.Hosting.Modules;

/// <summary>
/// How a host is composed of its blocks (<see cref="IHostModule"/>, docs/KE-HOACH-TAI-CAU-TRUC.md §2.3): every block's services in the
/// list's order before the host is built, every block's endpoints in the same order after.
/// </summary>
public static class HostModules
{
    /// <summary>
    /// Registers the services of every block of <paramref name="modules"/>, in the list's order. A block type listed twice stops the host
    /// here, before anything is registered: its services would be registered twice — two hosted services, two drivers of one game.
    /// </summary>
    public static WebApplicationBuilder AddModules<TModule>(this WebApplicationBuilder builder, IReadOnlyList<TModule> modules)
        where TModule : IHostModule
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(modules);
        var listed = new HashSet<Type>();
        foreach (var module in modules)
        {
            ArgumentNullException.ThrowIfNull(module, nameof(modules));
            if (!listed.Add(module.GetType()))
            {
                throw new InvalidOperationException(
                    $"The block {module.GetType().FullName} is listed twice in the host's blocks: each block is listed once. Refusing to start.");
            }
        }

        foreach (var module in modules)
        {
            module.AddServices(builder);
        }

        return builder;
    }

    /// <summary>Maps the endpoints of every block of <paramref name="modules"/>, in the list's order: the list given to <see cref="AddModules{TModule}"/>.</summary>
    public static WebApplication MapModules<TModule>(this WebApplication app, IReadOnlyList<TModule> modules)
        where TModule : IHostModule
    {
        ArgumentNullException.ThrowIfNull(app);
        ArgumentNullException.ThrowIfNull(modules);
        foreach (var module in modules)
        {
            module.MapEndpoints(app);
        }

        return app;
    }
}
