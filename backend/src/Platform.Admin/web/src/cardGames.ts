// What every page of the "Game bài" section shares: the card games' names (game.card_game carries none), money and time as the
// pages show them, and who a seat is (identity.player kind and label, V034).

export const CARD_GAMES: Readonly<Record<number, string>> = {
  1: 'Tiến Lên',
  2: 'Sâm Lốc',
  4: 'Mậu Binh',
  5: 'Liêng',
  6: 'Poker',
  7: 'Xì Tố',
  8: 'Phỏm',
}

export function gameName(gameId: number): string {
  return CARD_GAMES[gameId] ?? `Game ${gameId}`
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
