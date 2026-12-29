// Every game a player can play, by gid, as its lobby tile names it (the lead, 27/12) — the six card games of the Sunwin wire whose
// name a generation-B game carries too (1, 2, 4, 5, 7, 8: this line serves neither) say so, so no two rows read alike
// — every game of game.game_switch (LobbyGameNamesTests) — and the groups the ban dialogs offer them in
// (docs/THIET-KE-CHI-TIET-NGUOI-CHOI.md §4.1: a ban by gid, a button for the whole group). The player detail page reads it; so do the
// quests' page (the games a quest counts) and every page that prints a game by its id.

export const GAME_NAMES: Readonly<Record<number, string>> = {
  1: 'Tiến Lên Miền Nam (dây Sunwin)',
  2: 'Sâm Lốc (dây Sunwin)',
  4: 'Mậu Binh (dây Sunwin)',
  5: 'Liêng (dây Sunwin)',
  6: 'Poker',
  7: 'Xì Tố (dây Sunwin)',
  8: 'Phỏm (dây Sunwin)',
  100: 'Tài Xỉu',
  199: 'Mini Poker',
  206: 'Trên Dưới',
  302: 'Lô Đề',
  313: 'Volta',
  320: 'Rồng Hổ Live',
  321: 'Xóc Đĩa Techplay (Live)',
  322: 'Sicbo Live',
  323: 'Bầu Cua Live',
  324: 'Baccarat Live',
  327: 'Tài Xỉu Jackpot (Live)',
  328: 'Baccarat Long Bảo (Live)',
  400: 'Bắn Cá',
  407: 'Sicbo',
  420: 'Baccarat Kim Tài',
  435: 'Roulette Live',
  601: 'Bát Môn',
  602: 'Tam Hoa',
  603: 'Catte',
  604: 'Cào Rùa',
  605: 'Mèo Tài Lộc',
  606: 'Tây Du Ký',
  607: 'Đào Vàng',
  608: 'Plinko',
  609: 'Number Game',
  610: 'Hắc Hồng',
  611: 'Cò Quay Nga',
  612: 'Long Tu',
  620: 'The Witcher',
  621: 'Hắc Thoại Ngộ Không',
  622: 'Sắc Xuân Chợ Tết',
  623: 'Linh Châu Ất Tỵ',
  624: 'Ăn Khế Trả Vàng',
  625: 'Sơn Tinh Thuỷ Tinh',
  627: 'Ngũ Long',
  628: 'Kho Báu Tứ Linh',
  629: 'Cung Hỷ Phát Tài',
  630: 'Bí Mật Cleopatra',
  631: 'Nhịp Điệu Sân Cỏ',
  632: 'Thỏ Ngố',
  633: 'Khủng Long',
  634: 'Sư Tử Hộ Vệ',
  635: 'Kho Báu Aztec',
  2001: 'Tiến Lên Đếm Lá',
  2002: 'Sâm Lốc',
  2004: 'Mậu Binh',
  2005: 'Liêng',
  2007: 'Xì Tố',
  2008: 'Phỏm',
  2009: 'Xóc Đĩa SevenGates',
  2012: 'Bầu Cua 4 ô',
  2100: 'Tài Xỉu MD5',
  2202: 'Kim Cương AnyTwo',
  2204: 'Thần Tài WildPops',
  2303: 'Lô Đề Siêu Tốc MD5',
  2305: 'Tài Xỉu Live',
  2306: 'Xóc Đĩa Live',
  2400: 'Bắn Cá Hải Thần',
  2407: 'Sicbo Dragon',
  2415: 'Keno 2415',
  2420: 'Baccarat Classic',
  2422: 'Xì Dách',
  2506: 'Aviator',
  2507: 'Rồng Hổ',
  3001: 'Tiến Lên Miền Nam',
  3012: 'Bầu Cua Bonus',
  3407: 'Sicbo Super',
  4012: 'Bầu Cua Mini',
}

// The groups of "Cấm game" and "Khoá chat": the versions of one game together (CLAUDE.md, "họ game và bản game"), then the card games,
// the one-screen games and the slots by their frame. Every game the portals play is in exactly one (LobbyGameNamesTests) — 43 of the 66
// were in none until 2026-12-29, so nobody could be banned from them. The Sunwin wire's nine are in none: a ban of one that stands is
// still listed and lifted, both dialogs reading it from the server.
export const GAME_FAMILIES: ReadonlyArray<{ name: string; games: readonly number[] }> = [
  { name: 'Tài Xỉu', games: [100, 2100, 2305, 327] },
  { name: 'Xóc Đĩa', games: [2009, 2306, 321] },
  { name: 'Bầu Cua', games: [2012, 3012, 4012, 323] },
  { name: 'Sicbo', games: [2407, 3407, 322] },
  { name: 'Baccarat', games: [2420, 324, 328] },
  { name: 'Rồng Hổ', games: [2507, 320] },
  { name: 'Lô Đề, Keno', games: [302, 2303, 2415, 609] },
  { name: 'Game bài', games: [3001, 2001, 2002, 2004, 2008, 2005, 2007, 6, 603, 604, 2422] },
  { name: 'Mini game', games: [206, 2506, 601, 602, 607, 608, 610, 611, 612] },
  { name: 'Live khác', games: [313, 435] },
  { name: 'Bắn Cá', games: [2400] },
  { name: 'Slot', games: [199, 2202, 2204, 605, 606] },
  { name: 'Slot Ktek', games: [620, 621, 622, 623, 624, 625, 627, 628, 629, 630, 631, 632, 633, 634, 635] },
]

export function gameNameOf(gameId: number | null | undefined): string {
  return gameId == null ? '—' : GAME_NAMES[gameId] ?? `Game ${gameId}`
}

// What a ledger entry of no game came from (Platform.Core's LedgerReferenceKind): the sign-up's coins, the safe, a money order, a giftcode…
// A round's entry reads its game (game.admin_reference_game). A kind in neither turns LobbyGameNamesTests red.
export const REFERENCE_NAMES: Readonly<Record<number, string>> = {
  1: 'Tài khoản',
  8: 'Két',
  10: 'Mua / rút chip bàn bài',
  31: 'Mua / rút chip Poker AOF',
  33: 'Tip Dealer',
  35: 'Nạp / rút / cộng-trừ',
  36: 'Giftcode',
  41: 'Thưởng nhiệm vụ',
}

// A ledger transaction's kind (ledger.transaction_kind).
export const TRANSACTION_NAMES: Readonly<Record<number, string>> = {
  1: 'Chuyển',
  10: 'Phát hành',
  20: 'Cược',
  21: 'Trả thưởng',
  22: 'Hoàn',
  23: 'Giữ tiền ván',
  24: 'Mua chip',
  25: 'Rút chip',
}
