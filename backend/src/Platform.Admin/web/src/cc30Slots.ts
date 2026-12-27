// The cc30 slot family as the panel names it (docs/cong/go88/THEM-SLOT-KTEK.md): ONE entry a version, and nothing else in the
// panel needs changing when a version joins. The server decides what exists — which versions run (Games.Slots.Cc30.Cc30Slots.All),
// which orders each takes (ICc30Slot.Orders), what its pools are; this file only puts Vietnamese on it.
//
// A version missing here is served all the same - the host runs it and the players play it - but the panel has no page for it and
// names it "Slot cc30 <gid>", its orders "Lệnh #<kind>": the entry here is what gives it a page, a name and Vietnamese orders.

export interface Cc30SlotName {
  /** As the owner reads it, with the portals it runs on. */
  name: string
  /** A picture for its badge, under public/; none: the badge draws its initials. */
  badge?: string
  /** The design return, the jackpot counted in, in percent, and where it is written (the Slot pages show it against the real one). */
  rtp: number
  rtpSource: string
  /** What an order kind means, keyed as orderKey below: "<kind>" or "<kind>:<tier>". */
  orders: Record<string, string>
}

export const CC30_SLOTS: Readonly<Record<number, Cc30SlotName>> = {
  620: {
    name: 'The Witcher (Hitclub/Go88)',
    rtp: 95.12,
    rtpSource: 'WitcherRtpTests: 95,12% ở mức cược rẻ nhất, 94,94% ở mức đắt nhất (hũ tính cả)',
    orders: {
      '1:4': 'Nổ hũ GRAND',
      '2': 'Vòng quay miễn phí (8 lượt)',
      '3': 'Không trúng gì',
    },
  },
}

/** The gids of the family the panel knows a name for, ascending. */
export const CC30_SLOT_IDS: readonly number[] = Object.keys(CC30_SLOTS).map(Number).sort((a, b) => a - b)

export function cc30SlotName(gameId: number): string {
  return CC30_SLOTS[gameId]?.name ?? `Slot cc30 ${gameId}`
}

/** Games.Slots.JackpotTier. */
export const TIER_NAMES: Readonly<Record<number, string>> = { 1: 'MINI', 2: 'MINOR', 3: 'MAJOR', 4: 'GRAND' }

export function orderKey(kind: number, tier: number | null): string {
  return tier === null ? String(kind) : `${kind}:${tier}`
}

export function orderName(gameId: number, kind: number, tier: number | null): string {
  const known = CC30_SLOTS[gameId]?.orders[orderKey(kind, tier)]
  return known ?? `Lệnh #${kind}${tier === null ? '' : ` · hũ ${TIER_NAMES[tier] ?? tier}`}`
}
