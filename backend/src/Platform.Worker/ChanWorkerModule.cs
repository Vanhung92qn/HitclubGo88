using Platform.Infrastructure.Hosting.Modules;

namespace Platform.Worker;

/// <summary>
/// Chắn's part of the worker: the operator's void of a Chắn round nothing will end (<see cref="ChanVoidCommand"/>, docs/THIET-KE-CHAN.md §5).
/// No service of its own: the worker that serves runs nothing of Chắn's.
/// </summary>
internal sealed class ChanWorkerModule : IWorkerModule
{
    // An operator's void of a Chắn round nothing will end (its moves no longer replay, its escrow's brake) — by a person.
    public IReadOnlyList<WorkerCommand> Commands { get; } = [new WorkerCommand(ChanVoidCommand.Name, ChanVoidCommand.RunAsync)];

    // None of its own.
    public void AddServices(WebApplicationBuilder builder)
    {
    }

    // None of its own: the worker maps its health alone.
    public void MapEndpoints(WebApplication app)
    {
    }
}
