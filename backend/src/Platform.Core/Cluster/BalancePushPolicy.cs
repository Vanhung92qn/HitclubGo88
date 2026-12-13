namespace Platform.Core.Cluster;

/// <summary>
/// Which of the ledger's moves a portal's balance publisher tells the players' lobbies (<see cref="PlayerBalancesChanged"/>). Chosen
/// ONCE, from the wire the portal's client speaks, in the portals' layer (docs/cong/README.md §9): business code reads the flag, never a
/// portal's name.
/// </summary>
/// <param name="PushesSlotSpins">
/// A mini slot's spin is told too. Sunwin's client asks for its balance when the reels stop and shows a pushed one at once, while they
/// still turn: no. The generation-B clients lock their balance label from the click to the stop and replay the last pushed balance
/// then, never asking for one (docs/cong/go88/HOP-DONG-MINI-SLOT.md §6): yes.
/// </param>
public sealed record BalancePushPolicy(bool PushesSlotSpins);
