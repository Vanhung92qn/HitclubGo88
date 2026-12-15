using Microsoft.AspNetCore.Builder;

namespace Platform.Infrastructure.Hosting.Modules;

// FROZEN seam (backend/tests/Platform.Architecture.Tests/FrozenSeams/HostModuleContracts.frozen.txt): the lines' games and the hosts are
// built against these signatures in parallel (docs/KE-HOACH-TAI-CAU-TRUC.md §2.3, step B1). A signature changes only through the lead,
// with its listing, in one commit. Signatures only: the code that calls them is HostModules.

/// <summary>
/// One block a host is composed of (docs/KE-HOACH-TAI-CAU-TRUC.md §2.3): a version of a game, or a part of the host's frame. A host's
/// Program.cs lists its blocks ONCE, in order, and hands the list to <see cref="HostModules.AddModules{TModule}"/> before the host is
/// built and to <see cref="HostModules.MapModules{TModule}"/> after: adding or taking away a game is adding or taking away a line of
/// that list. A block's type is its identity: a host refuses one listed twice.
/// </summary>
public interface IHostModule
{
    /// <summary>
    /// Registers the block's services — its stores, its drivers, its hosted services, its options — on the host's
    /// <paramref name="builder"/>. Called once, in the list's order, before the host is built: what the container gives back in
    /// order (the hosted services' start, the drain's participants, a game list) is in the order of the list.
    /// </summary>
    void AddServices(WebApplicationBuilder builder);

    /// <summary>
    /// Maps the block's endpoints — REST routes, socket paths — on <paramref name="app"/>. Called once, in the list's order, after the
    /// host is built. It ONLY adds endpoints: a middleware (an <c>app.Use…</c>) is the frame's, added by the frame's block that stands
    /// FIRST in the list, so that no block's place in the list can change the request pipeline.
    /// </summary>
    void MapEndpoints(WebApplication app);
}

/// <summary>A block of the game host (Platform.GameHost): a game version's sockets, rounds, bots and REST, or a part of the frame.</summary>
public interface IGameHostModule : IHostModule
{
}

/// <summary>A block of the API (Platform.Api): a group of the REST a client calls.</summary>
public interface IApiModule : IHostModule
{
}

/// <summary>A block of the admin host (Platform.Admin): a game's back-office services and endpoints.</summary>
public interface IAdminModule : IHostModule
{
}

/// <summary>
/// A block of the worker (Platform.Worker): its services, and the one-shot commands it adds to the worker's table. The table is built
/// BEFORE the host — a command runs in a container without it — so a block is made with <c>new</c>, never from the container.
/// </summary>
public interface IWorkerModule : IHostModule
{
    /// <summary>The one-shot commands the block adds to the worker's table (<c>docker exec … dotnet Platform.Worker.dll &lt;name&gt;</c>).</summary>
    IReadOnlyList<WorkerCommand> Commands { get; }
}

/// <summary>A one-shot command of the worker: the word it is asked by, and what runs, given the process's arguments, to its exit code.</summary>
/// <param name="Name">The word, as the image's label and the runbook name it (backend/Dockerfile, docs/VAN-HANH.md).</param>
/// <param name="RunAsync">What runs: the process's arguments in, its exit code out.</param>
public sealed record WorkerCommand(string Name, Func<string[], Task<int>> RunAsync);
