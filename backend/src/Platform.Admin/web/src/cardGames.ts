// What every page of the "Game bài" section shares: the card games' names (game.card_game carries none), money and time as the
// pages show them, and who a seat is (identity.player kind and label, V034).
import { gameNameOf } from './gameNames'

// The card games the portals play, as the pages' filters list them (LobbyGameNamesTests holds it to game.card_game). The six of
// the Sunwin wire (1, 2, 4, 5, 7, 8) are open on neither portal: a row of one is named, no filter offers it.
export const CARD_GAMES: readonly number[] = [3001, 2001, 2002, 2008, 2004, 2005, 6, 2007, 603, 604]

// The family of a version (CLAUDE.md, "họ game và bản game"): what a page draws of a round — the last play, the stock, the hole
// card — is the family's whichever version was played, and so are the names of a set hand. A family is known by its first id.
const FAMILY: Readonly<Record<number, number>> = { 2001: 1, 3001: 1, 2002: 2, 2004: 4, 2005: 5, 2007: 7, 2008: 8 }

export function cardFamily(gameId: number): number {
  return FAMILY[gameId] ?? gameId
}

export function gameName(gameId: number): string {
  return gameNameOf(gameId)
}

export function money(n: number): string {
  return n.toLocaleString('vi-VN')
}

// A signed amount: "+1.000" / "−1.000" / "0".
export function signed(n: number): string {
  return n > 0 ? `+${money(n)}` : n < 0 ? `−${money(-n)}` : '0'
}

export function clock(at: string | null | undefined): string {
  return at ? new Date(at).toLocaleString('vi-VN') : '—'
}

// How long ago, from the server's own "now" of the same read: "45 giây", "12 phút", "3 giờ 5 phút".
export function ago(at: string | null | undefined, now: string): string {
  if (!at) {
    return '—'
  }
  const seconds = Math.max(0, Math.round((new Date(now).getTime() - new Date(at).getTime()) / 1000))
  if (seconds < 60) {
    return `${seconds} giây`
  }
  const minutes = Math.floor(seconds / 60)
  if (minutes < 60) {
    return `${minutes} phút`
  }
  return `${Math.floor(minutes / 60)} giờ ${minutes % 60} phút`
}

// Who a seat is: a bot (kind 2), the crowd (3), else a person — with its label when it has one (4 marketing · 5 admin · 6 test · 7 vip).
export function who(kind: number, label: number | null): { text: string; cls: string } {
  if (kind === 2) {
    return { text: 'BOT', cls: 'bot' }
  }
  if (kind === 3) {
    return { text: 'ĐÁM ĐÔNG', cls: 'mkt' }
  }
  switch (label) {
    case 4:
      return { text: 'MARKETING', cls: 'mkt' }
    case 5:
      return { text: 'ADMIN', cls: 'admin' }
    case 6:
      return { text: 'TEST', cls: 'test' }
    case 7:
      return { text: 'VIP', cls: 'vip' }
    default:
      return { text: 'NGƯỜI', cls: 'user' }
  }
}

// A card's code, the same in the seven games (each game's Card.Code): face = floor(code / 4) + 1, suit = code % 4.
const SUITS = ['♠', '♣', '♦', '♥'] as const
const FACES: Readonly<Record<number, string>> = { 1: 'A', 11: 'J', 12: 'Q', 13: 'K' }

export function cardFace(code: number): string {
  const face = Math.floor(code / 4) + 1
  return FACES[face] ?? String(face)
}

export function cardSuit(code: number): string {
  return SUITS[code % 4]
}

export function cardRed(code: number): boolean {
  return code % 4 >= 2
}

export function cardText(code: number): string {
  return `${cardFace(code)}${cardSuit(code)}`
}

// game.card_round.status
export const ROUND_STATUS: Readonly<Record<number, { text: string; cls: string }>> = {
  1: { text: 'Đang chơi', cls: 'wait' },
  2: { text: 'Đã quyết toán', cls: 'ok' },
  3: { text: 'Huỷ-hoàn', cls: 'fail' },
  4: { text: 'Cách ly', cls: 'fail' },
}

// game.card_round.void_reason
export const VOID_REASON: Readonly<Record<number, string>> = {
  1: 'máy chủ bàn chết giữa ván',
  2: 'máy chủ bàn hết hạn nghỉ dần',
  3: 'lỗi của bàn',
  4: 'máy chủ bàn dừng',
  5: 'người vận hành huỷ',
  6: 'huỷ trước khi chia bài',
}

// What a step of a record is called, by its kind (CardReplays on the server); Phỏm's discard is "Đánh" too, its declare "Ù";
// Catte's card face up is a play, its card face down "Thiệp"; Cào Rùa's card turned over "Lật", a card drawn after a tie "Rút thêm".
const STEP_NAMES: Readonly<Record<string, string>> = {
  play: 'Đánh',
  pass: 'Bỏ lượt',
  decline: 'Không báo Sâm',
  draw: 'Bốc',
  eat: 'Ăn',
  lay: 'Hạ phỏm',
  send: 'Gửi',
  discard: 'Đánh',
  check: 'Xem',
  call: 'Theo',
  raise: 'Tố',
  fold: 'Úp bỏ',
  show: 'Lật bài cho cả bàn',
  open: 'Hết nặn bài, mở cược',
  runout: 'Lật lá chung',
  reveal: 'Chọn lá ngửa',
  revealTimeout: 'Hết giờ chọn, máy lật',
  down: 'Thiệp',
  flip: 'Lật',
  extraDraw: 'Rút thêm',
}

export function stepName(gameId: number, kind: string): string {
  if (kind === 'declare') {
    return cardFamily(gameId) === 8 ? 'Ù' : 'Báo Sâm'
  }
  return STEP_NAMES[kind] ?? kind
}

// Mậu Binh: the code of a declared Mậu Binh (NaturalKind).
export const NATURALS: Readonly<Record<number, string>> = {
  2: '3 Sảnh',
  3: '3 Thùng',
  4: '6 Đôi',
  5: '5 Đôi 1 Xám',
  8: 'Đồng Hoa',
  10: 'Sảnh Rồng',
  11: 'Sảnh Rồng Đồng Hoa',
}

// Poker: the board cards face up on a street (0 preflop · 1 flop · 2 turn · 3 river).
export const POKER_BOARD_SHOWN = [0, 3, 4, 5] as const
export const POKER_STREETS = ['Trước flop', 'Flop', 'Turn', 'River'] as const
