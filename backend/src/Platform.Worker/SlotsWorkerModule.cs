using Platform.Infrastructure.Games.Slots;
using Platform.Infrastructure.Hosting.Modules;

namespace Platform.Worker;

/// <summary>
/// The slot games' part of the worker: their daily summary (docs/THIET-KE-ADMIN-SLOT.md §6, V472), the ended business days still raw
/// built again hourly, and at start, when something of them moved; kept for good, past the compaction's 30 days. (Admin Slot lane.)
/// </summary>
internal sealed class SlotsWorkerModule : IWorkerModule
{
    public IReadOnlyList<WorkerCommand> Commands { get; } = [];

    public void AddServices(WebApplicationBuilder builder) => builder.Services.AddSlotDayBuilder();

    // None of its own: the worker maps its health alone.
    public void MapEndpoints(WebApplication app)
    {
    }
}
