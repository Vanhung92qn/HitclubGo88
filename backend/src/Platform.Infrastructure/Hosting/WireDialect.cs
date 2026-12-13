using Microsoft.Extensions.Configuration;
using Platform.Core.Cluster;

namespace Platform.Infrastructure.Hosting;

/// <summary>
/// The wire a portal's client speaks (docs/cong/KE-HOACH-HITCLUB-GO88.md §3.1): its envelope and codecs, its socket and REST logins, its
/// frames. Chosen ONCE, where a host is composed (<see cref="WireDialects.From"/>), from the portal it serves: nothing else asks which one
/// it is — the hosts see only the dialect's interfaces (Platform.Architecture.Tests' PortalNamesTests).
/// </summary>
public enum WireDialect
{
    /// <summary>The Sunwin client, generation A: MessagePack (its default) and JSON (docs/cong/sunwin/README.md).</summary>
    Sunwin,

    /// <summary>
    /// The generation-B "Simms" clients, JSON only (docs/cong/go88/HOP-DONG-DANG-NHAP.md): Hitclub and Go88 share it (docs/cong/README.md §3).
    /// </summary>
    SimmsJson,
}

/// <summary>Which dialect each portal speaks: the portals' one table of it, in the portals' layer (CLAUDE.md §9).</summary>
public static class WireDialects
{
    /// <exception cref="InvalidOperationException">
    /// The portal is in no row of the table: its client's wire was never measured, so no dialect is assumed — the host does not start
    /// (CLAUDE.md rule 16). A new portal is a new row, in the commit that writes its wire.
    /// </exception>
    public static WireDialect Of(Portal portal)
    {
        ArgumentNullException.ThrowIfNull(portal);
        return portal.Name switch
        {
            Portal.Original => WireDialect.Sunwin,
            "hitclub" or "go88" => WireDialect.SimmsJson,
            _ => throw new InvalidOperationException(
                $"{Portal.ConfigurationKey} '{portal}' speaks no known wire: no dialect is set for this portal (WireDialects.Of). Refusing to start."),
        };
    }

    /// <inheritdoc cref="Of"/>
    public static WireDialect From(IConfiguration configuration) => Of(Portal.From(configuration));

    /// <summary>
    /// What a portal's balance publisher tells the lobbies, by the wire its client speaks (<see cref="BalancePushPolicy"/>): the
    /// generation-B clients are told every spin of a mini slot (docs/cong/go88/HOP-DONG-MINI-SLOT.md §6), Sunwin's none.
    /// </summary>
    public static BalancePushPolicy BalancePushOf(WireDialect dialect) => dialect switch
    {
        WireDialect.Sunwin => new BalancePushPolicy(PushesSlotSpins: false),
        WireDialect.SimmsJson => new BalancePushPolicy(PushesSlotSpins: true),
        _ => throw new InvalidOperationException($"No balance push policy is set for the wire {dialect}. Refusing to start."),
    };
}
