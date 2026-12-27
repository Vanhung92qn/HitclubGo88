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
  /** The version's own pictures, so its page looks like the game; a version without them gets the page in the system's colours alone. */
  art?: Cc30SlotArt
}

/**
 * What a version's page draws its spins with (docs/cong/go88/THEM-SLOT-KTEK.md §6). The pictures are the client's own, copied byte
 * for byte into public/cc30/<gid>/ with a SOURCES.md beside them; a symbol is public/cc30/<gid>/symbol-<code>.png, where the code is
 * the version's own (Games.Slots.<Version>Symbols), which is what the server sends in a grid's cells.
 *
 * 🔴 No shape here: how many reels a grid has and how tall they are comes from the grid the server sent, never from this block. A
 * version's free game can be a different shape from its paid spin (Ngũ Long 9987 spins 5×3 and gives free spins on [3, 4, 4, 4, 3]),
 * and a reel shorter than the tallest carries code 0 where it has no cell — the page draws nothing there and centres the reel.
 */
export interface Cc30SlotArt {
  /** Where the pictures live, under public/, without a trailing slash. */
  dir: string
  /** The game's own title art, drawn in the head of the page; leave it out for a version with none. */
  title?: string
  /** The version's one colour, "r, g, b": the page tints its own frames with it and never the system's surfaces. */
  accent: string
  /** What each symbol code is, in Vietnamese: the cell's tooltip and its alt text. A code missing here draws as "Ký hiệu <code>". */
  symbols: Record<number, string>
  /** Codes that fill a whole reel: a reel showing one in every row is drawn once, tall, as the game draws it. */
  tall?: number[]
  /** A code the game draws with another picture on one reel (the Witcher: Triss on reel 1, Yennefer on reel 5). */
  swapped?: { code: number; reel: number; file: string; name: string }[]
  /** The sub-symbol a grid marks cells with (the Witcher's twin swords), as marks names them. */
  mark?: { file: string; name: string }
}

export const CC30_SLOTS: Readonly<Record<number, Cc30SlotName>> = {
  620: {
    name: 'The Witcher (Hitclub/Go88)',
    // The wolf medallion: the game's own mark, and the one symbol that reads at badge size (the portraits do not).
    badge: '/cc30/620/symbol-9.png',
    rtp: 95.12,
    rtpSource: 'WitcherRtpTests: 95,12% ở mức cược rẻ nhất, 94,94% ở mức đắt nhất (hũ tính cả)',
    orders: {
      '1:4': 'Nổ hũ GRAND',
      '2': 'Vòng quay miễn phí (8 lượt)',
      '3': 'Không trúng gì',
    },
    art: {
      dir: '/cc30/620',
      title: '/cc30/620/title.png',
      // The game's own red (BG_MainG, the frame of the reels); the page's figures stay on the system's surfaces.
      accent: '190, 49, 49',
      symbols: {
        1: 'Ciri', 2: 'Renfri', 3: 'Sabrina', 4: 'Jaskier', 5: 'Đá quý', 6: 'Túi vàng', 7: 'Bản đồ', 8: 'Sách',
        9: 'Huy hiệu sói', 10: 'Móng vuốt', 11: 'Đinh ba cạnh', 12: 'Scatter — bình thuốc (3 cái: 8 lượt miễn phí)',
        13: 'Wild Geralt (phủ cả cuộn)', 14: 'Wild Triss (nhân theo thanh phép)',
      },
      tall: [13],
      swapped: [{ code: 14, reel: 4, file: 'symbol-14b.png', name: 'Wild Yennefer (nhân theo thanh phép)' }],
      mark: { file: 'mark.png', name: 'Song kiếm — đủ 5 cuộn thì nổ hũ' },
    },
  },
  621: {
    name: 'Hắc Thoại Ngộ Không (Hitclub/Go88)',
    // Wukong himself: the wild, and the only symbol that reads at badge size.
    badge: '/cc30/621/symbol-10.png',
    rtp: 95.35,
    rtpSource: 'NgoKhongRtpTests, 30.000.000 lượt mỗi đầu thang (27/12): 95,3475 % ± 0,1651 % ở mức "b0" và 95,3411 % ± 0,1658 % ở mức "10" — hũ tính cả; như nhau ở cả mười một mức vì mầm hũ là 400 lượt cược ở mức nào cũng vậy',
    orders: {
      '1:4': 'Nổ hũ GRAND (diệt đủ sáu Yêu Vương)',
      '2': 'Vòng quay miễn phí',
      '3': 'Không trúng gì',
    },
    art: {
      dir: '/cc30/621',
      // The gold of its jackpot bar (Sprites/9831_UI_Jackpot_BG.jpg); the page's figures stay on the system's surfaces.
      accent: '255, 212, 117',
      symbols: {
        2: 'Giáp Hầu Vương', 3: 'Mũ giáp', 4: 'Giày giáp', 5: 'Mặt nạ quỷ', 6: 'Thạch thú', 7: 'Chuông đá',
        10: 'Wild Ngộ Không (chỉ cuộn 2-3-4)', 11: 'Scatter — cổng trời (3 cái: 5 lượt miễn phí, 4: 7, 5: 10)',
        21: 'Tiểu yêu lam', 22: 'Tiểu yêu lục', 23: 'Tiểu yêu tím',
        31: 'Yêu Vương 1 — gấu nâu (×10)', 32: 'Yêu Vương 2 — lợn vàng (×14)', 33: 'Yêu Vương 3 — lực sĩ trọc (×24)',
        34: 'Yêu Vương 4 — lão tóc bạc (×50)', 35: 'Yêu Vương 5 — quỷ đỏ (×70)',
        36: 'Yêu Vương 6 — sói bạc (×100), giết là nổ hũ',
        40: 'Nhị Lang Thần — nhiệm vụ ẩn, giết thì hũ gấp ba mầm',
      },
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

/** The version's pictures, or null for one that declares none. */
export function cc30SlotArt(gameId: number): Cc30SlotArt | null {
  return CC30_SLOTS[gameId]?.art ?? null
}

/** The picture of a cell and what it is, taking the reel into account for a code the game swaps there. */
export function cc30Symbol(art: Cc30SlotArt, code: number, reel: number): { src: string; name: string } {
  const swapped = art.swapped?.find((s) => s.code === code && s.reel === reel)
  return swapped
    ? { src: `${art.dir}/${swapped.file}`, name: swapped.name }
    : { src: `${art.dir}/symbol-${code}.png`, name: art.symbols[code] ?? `Ký hiệu ${code}` }
}

export function orderName(gameId: number, kind: number, tier: number | null): string {
  const known = CC30_SLOTS[gameId]?.orders[orderKey(kind, tier)]
  return known ?? `Lệnh #${kind}${tier === null ? '' : ` · hũ ${TIER_NAMES[tier] ?? tier}`}`
}
