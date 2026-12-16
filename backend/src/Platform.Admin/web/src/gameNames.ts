// Every game a player can play, by gid, as the admin's pages name it — and the families of versions that share a name
// (docs/THIET-KE-CHI-TIET-NGUOI-CHOI.md §4.1: a ban by gid, a button for the whole family). The player detail page reads it.

export const GAME_NAMES: Readonly<Record<number, string>> = {
  1: 'Tiến Lên Miền Nam',
  2: 'Sâm Lốc',
  4: 'Mậu Binh',
  5: 'Liêng',
  6: 'Poker',
  7: 'Xì Tố',
  8: 'Phỏm',
  9: 'Xóc Đĩa thường',
  12: 'Bầu Cua thường',
  14: 'Xóc Đĩa Tứ Linh',
  16: 'Bầu Cua Lộc Thú',
  100: 'Tài Xỉu',
  199: 'Mini Poker',
  206: 'Trên Dưới',
  302: 'Lô Đề',
  303: 'Lô Đề Nhanh',
  305: 'Tài Xỉu Live',
  306: 'Xóc Đĩa Live',
  313: 'Volta',
  320: 'Rồng Hổ Live',
  321: 'Xóc Đĩa Techplay (Live)',
  322: 'Sicbo Live',
  323: 'Bầu Cua Live',
  324: 'Baccarat Live',
  325: 'Volta S',
  327: 'Tài Xỉu Jackpot (Live)',
  328: 'Baccarat Long Bảo (Live)',
  329: 'Xóc Đĩa Jackpot (Live)',
  400: 'Bắn Cá',
  407: 'Sicbo',
  415: 'Keno',
  420: 'Baccarat Kim Tài',
  422: 'Xì Dách Hoàng Gia',
  426: 'Poker AOF',
  427: 'Roulette',
  435: 'Roulette Live',
  506: 'Aviator',
  507: 'Rồng Hổ',
  2012: 'Bầu Cua 4 ô',
  2202: 'Kim Cương AnyTwo',
  2204: 'Thần Tài WildPops',
  2400: 'Bắn Cá Hải Thần',
  2422: 'Xì Dách (Hitclub/Go88)',
  2506: 'Aviator (Hitclub/Go88)',
  3012: 'Bầu Cua Bonus',
}

// The families: the versions of one game (CLAUDE.md, "họ game và bản game"), and the slots by their frame — the ban dialog's "cả họ".
export const GAME_FAMILIES: ReadonlyArray<{ name: string; games: readonly number[] }> = [
  { name: 'Tài Xỉu', games: [100, 305, 327] },
  { name: 'Xóc Đĩa', games: [9, 14, 306, 321, 329] },
  { name: 'Bầu Cua', games: [12, 16, 323, 2012, 3012] },
  { name: 'Baccarat', games: [420, 324, 328] },
  { name: 'Rồng Hổ', games: [507, 320] },
  { name: 'Sicbo', games: [407, 322] },
  { name: 'Roulette', games: [427, 435] },
  { name: 'Poker', games: [6, 426] },
  { name: 'Volta', games: [313, 325] },
  { name: 'Lô Đề', games: [302, 303] },
  { name: 'Game bài', games: [1, 2, 4, 5, 7, 8, 422] },
  { name: 'Mini Slot', games: [199] },
  { name: 'Khác', games: [206, 400, 2400, 415, 506, 2506] },
]

export function gameNameOf(gameId: number | null | undefined): string {
  return gameId == null ? '—' : GAME_NAMES[gameId] ?? `Game ${gameId}`
}

// What a ledger entry of no game came from (Platform.Core's LedgerReferenceKind): the sign-up's coins, the safe, a money order, a giftcode…
export const REFERENCE_NAMES: Readonly<Record<number, string>> = {
  1: 'Tài khoản',
  8: 'Két',
  10: 'Mua / rút chip bàn bài',
  31: 'Mua / rút chip Poker AOF',
  33: 'Tip Dealer',
  35: 'Nạp / rút / cộng-trừ',
  36: 'Giftcode',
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
