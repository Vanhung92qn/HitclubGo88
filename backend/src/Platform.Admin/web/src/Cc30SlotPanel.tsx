import { useCallback, useEffect, useState } from 'react'
import type { ReactNode } from 'react'
import * as api from './api'

// The cc30 slot family on the Mini Slot page (docs/THIET-KE-SLOT-CC30.md §9, Q6): one block a version — who plays now, what the house
// kept, the pools and the orders for a player's next paid spin, the players of the span. Its auto-lose is set on the Auto thua page.

// An order a version takes for a player's next paid spin: its kind, and its jackpot — fixed by the option, chosen on the page ('choose'),
// or none (null).
export type Option = { kind: number; tier: number | null | 'choose'; name: string }

// What the page knows of a version: its name (the project's: the clients have none in text), its bet levels as its client shows them,
// its pools by JackpotTier code (1 MINI … 4 GRAND), its orders, and what to say of them.
export type Version = { name: string; levels: string[]; tiers: { tier: number; name: string }[]; options: Option[]; note: string }

export const VERSIONS: Record<number, Version> = {
  // Na Tra: 25 … 25,000 a coin (Config9929.ts BETS), its four fires (IMG 4), NaTraOrders.
  421: {
    name: 'Na Tra',
    levels: ['×1', '×5', '×10', '×50', '×100', '×500', '×1000'],
    tiers: [{ tier: 1, name: 'Xích Hỏa' }, { tier: 2, name: 'Tử Hỏa' }, { tier: 3, name: 'Thanh Hỏa' }, { tier: 4, name: 'Lam Hỏa' }],
    options: [
      { kind: 1, tier: 'choose', name: 'Thiên Kiếp + hũ trúng' },
      { kind: 2, tier: null, name: '≥ 6 Scatter (vào màn chọn)' },
      { kind: 3, tier: null, name: '15 Scatter (hũ cao)' },
      { kind: 4, tier: null, name: 'Không trúng gì' },
    ],
    note: 'Thanh Hỏa, Lam Hỏa chỉ trúng ở mức nâng cấp 38 trở lên — lệnh chờ tới lượt hợp.',
  },
  // Ông Đồ: 1,000 … 1,000,000 a spin (Config9932.ts BETS), Hũ Lộc (MAJOR) and Hũ Tài (GRAND) (JP_NAMES), OngDoOrders (OD6, cách A).
  418: {
    name: 'Ông Đồ',
    levels: ['1K', '5K', '10K', '25K', '50K', '100K', '250K', '1M'],
    tiers: [{ tier: 3, name: 'Hũ Lộc' }, { tier: 4, name: 'Hũ Tài' }],
    options: [
      { kind: 1, tier: null, name: 'Vòng miễn phí' },
      { kind: 1, tier: 3, name: 'Vòng miễn phí + Hũ Lộc' },
      { kind: 1, tier: 4, name: 'Vòng miễn phí + Hũ Tài' },
      { kind: 2, tier: null, name: 'Không trúng gì' },
    ],
    note:
      'Không đổi ô người chơi đã thấy: nếu dải có ô vàng sắp lên cột 1, 3, 5 thì lượt kế vào vòng miễn phí; chưa có thì lượt kế gửi một ô vàng vào ô ẩn, lệnh vẫn "Đang chờ" (hủy được) và lượt sau của cùng mức cược vào vòng. Đổi mức giữa chừng thì mức mới cũng nhận một ô vàng ẩn. Hũ nổ ở một lượt miễn phí trong 10 lượt đầu.',
  },
  // Bí Ngô Ma Quái: 1,500 … 1,500,000 a spin, keyed 1 to 9 and "a" (Config9801.ts BETS), one GRAND (JP_NAMES), BiNgoOrders (BN7).
  429: {
    name: 'Bí Ngô Ma Quái',
    levels: ['1.5K', '3K', '6K', '15K', '30K', '60K', '150K', '300K', '600K', '1.5M'],
    tiers: [{ tier: 4, name: 'GRAND' }],
    options: [
      { kind: 3, tier: null, name: 'Respin (rơi Wild)' },
      { kind: 1, tier: null, name: 'Vòng miễn phí' },
      { kind: 1, tier: 4, name: 'Vòng miễn phí + GRAND' },
      { kind: 2, tier: null, name: 'Không trúng gì' },
    ],
    note:
      'Không đổi trăng người chơi đang thấy: lệnh vào miễn phí đặt hai Scatter đẩy trăng; trăng mức đó từ 0 hoặc 1 thì chưa đầy sau một lượt (lượt ấy không rơi Wild), lệnh vẫn "Đang chờ" và lượt trả tiền kế đặt thêm hai. Đổi mức giữa chừng thì mức mới cũng nhận hai Scatter. Vòng mở ở cuối chuỗi respin. GRAND: lưới kín 15 Wild ở một lượt miễn phí trong 8 lượt đầu.',
  },
  // Tứ Thần Thú: 1,000 … 500,000 a spin (Info_1; mb), one GRAND (JP_NAMES), TuThanThuOrders (TT8): the chain led to a bar.
  411: {
    name: 'Tứ Thần Thú',
    levels: ['1K', '5K', '10K', '20K', '50K', '100K', '200K', '500K'],
    tiers: [{ tier: 4, name: 'GRAND' }],
    options: [
      { kind: 1, tier: null, name: 'Mở Huyền Vũ (thanh 10)' },
      { kind: 2, tier: null, name: 'Mở tới Thanh Long (thanh 30)' },
      { kind: 3, tier: null, name: 'Mở tới Bạch Hổ (thanh 50)' },
      { kind: 4, tier: null, name: 'Mở cả 4 thần thú (thanh 70)' },
      { kind: 5, tier: 4, name: 'Nổ GRAND (thanh 350)' },
      { kind: 6, tier: null, name: 'Không trúng gì' },
    ],
    note:
      'Không đổi ô người chơi đã thấy: lượt trả tiền kế rút có cụm, rồi mỗi lần rơi chỉ các ô mới (cùng ký hiệu Bạch Hổ, đích Chu Tước) được rút lại tới khi chuỗi còn đi tiếp, cho tới khi thanh đạt mức của lệnh; sau đó chuỗi chạy tự nhiên. Thanh về 0 mỗi lượt trả tiền. GRAND nổ ở bước thanh vượt 350, chuỗi chơi tiếp.',
  },
  // Lân Sinh Phú Quý: 1,000 … 1,000,000 a spin, keyed 1 to 9 and "a" (LSIMG 5), its four jackpots (JP_NAMES), LanSinhOrders (LS8).
  330: {
    name: 'Lân Sinh Phú Quý',
    levels: ['1K', '2K', '5K', '10K', '20K', '50K', '100K', '200K', '500K', '1M'],
    tiers: [{ tier: 1, name: 'MINI' }, { tier: 2, name: 'MINOR' }, { tier: 3, name: 'MAJOR' }, { tier: 4, name: 'GRAND' }],
    options: [
      { kind: 1, tier: 'choose', name: 'Lì Xì Phát Lộc + hũ trúng' },
      { kind: 2, tier: null, name: '8 lượt miễn phí (3 Scatter)' },
      { kind: 3, tier: null, name: '12 lượt miễn phí (4 Scatter)' },
      { kind: 4, tier: null, name: '20 lượt miễn phí (5 Scatter)' },
      { kind: 5, tier: null, name: 'Không trúng gì' },
    ],
    note:
      'Lì Xì mở ở lượt trả tiền kế (lưới có Wild), bàn rút sẵn kết ở phong bao thứ ba của hũ đã chọn: trả trọn hũ cộng thưởng kèm của hai phong bao trước (nhà cái trả). Lệnh miễn phí đặt Scatter liên tiếp từ cột 1 đúng 3, 4 hoặc 5 cột.',
  },
  // Frankenstein: 1,000 … 1,000,000 a spin, keyed 1 to 9 and "a" (mb; FRIMG Info_6), one GRAND (GameConfig97652.ts:29-41), FrankensteinOrders (FK6):
  // kinds 6 … 14 lay that many Mini pins.
  433: {
    name: 'Frankenstein',
    levels: ['1K', '2K', '5K', '10K', '20K', '50K', '100K', '200K', '500K', '1M'],
    tiers: [{ tier: 4, name: 'GRAND' }],
    options: [
      { kind: 1, tier: null, name: 'Vòng miễn phí (Pin Mega đủ)' },
      { kind: 1, tier: 4, name: 'Vòng miễn phí + GRAND' },
      { kind: 6, tier: null, name: 'Tiền Thưởng 6 Pin (×5)' },
      { kind: 7, tier: null, name: 'Tiền Thưởng 7 Pin (×10)' },
      { kind: 8, tier: null, name: 'Tiền Thưởng 8 Pin (×20)' },
      { kind: 9, tier: null, name: 'Tiền Thưởng 9 Pin (×30)' },
      { kind: 10, tier: null, name: 'Tiền Thưởng 10 Pin (×50)' },
      { kind: 11, tier: null, name: 'Tiền Thưởng 11 Pin (×100)' },
      { kind: 12, tier: null, name: 'Tiền Thưởng 12 Pin (×200)' },
      { kind: 13, tier: null, name: 'Tiền Thưởng 13 Pin (×300)' },
      { kind: 14, tier: null, name: 'Tiền Thưởng 14 Pin (×500)' },
      { kind: 2, tier: null, name: 'Không trúng gì' },
    ],
    note:
      'Tiền Thưởng: lượt trả tiền kế có đúng số Pin Mini đã chọn (không Pin Mega), trả ngay hệ số × tổng cược; dòng vẫn trả như rút. Vòng miễn phí: Pin Mega đủ, 10 lượt. GRAND: một lượt miễn phí rút trong 10 lượt có 5–8 Pin Mini, mỗi respin thêm 1–4 Pin tới kín 15 ô; vòng chơi tiếp sau khi nổ.',
  },
  // Tây Du: 2,000 … 500,000 a spin (TDIMG 2; mb), its three jackpots (JP_NAMES GRAND, MAJOR, MINOR), TayDuOrders (TD9).
  412: {
    name: 'Tây Du',
    levels: ['2K', '5K', '10K', '50K', '100K', '500K'],
    tiers: [{ tier: 2, name: 'MINOR' }, { tier: 3, name: 'MAJOR' }, { tier: 4, name: 'GRAND' }],
    options: [
      { kind: 1, tier: 'choose', name: 'Tiệc Bàn Đào + hũ trúng' },
      { kind: 2, tier: null, name: 'Đại Náo Thiên Cung (8 lượt miễn phí)' },
      { kind: 3, tier: null, name: 'Không trúng gì' },
    ],
    note:
      'Tiệc Bàn Đào mở ở lượt trả tiền kế (3 Hồ Lô ở cột 1, 3, 5), bàn rút sẵn kết ở quả đào thứ ba của hũ đã chọn: trả trọn hũ, không phần thêm. Đại Náo Thiên Cung: Kim Đan ở cả 3 cột 2-3-4, lưới mở 6 hàng, 8 lượt Wild dính, tổng thắng nhân hệ số ở lượt cuối.',
  },
  // Santa Hậu Đậu: 1,000 … 1,000,000 a spin, keyed 1 to 9 and "a" (9780_Info_6), one GRAND (JP_NAMES), SantaOrders (SA13); the free game
  // can be bought (extra level 1, 100 total bets).
  431: {
    name: 'Santa Hậu Đậu',
    levels: ['1K', '2K', '5K', '10K', '20K', '50K', '100K', '200K', '500K', '1M'],
    tiers: [{ tier: 4, name: 'GRAND' }],
    options: [
      { kind: 1, tier: null, name: 'Vòng miễn phí (3 Scatter)' },
      { kind: 1, tier: 4, name: 'Vòng miễn phí + GRAND' },
      { kind: 2, tier: null, name: 'Không trúng gì' },
    ],
    note:
      'Lệnh miễn phí đặt 3 Scatter (cột 1, 3, 5) lên lưới rút của lượt trả tiền kế; vòng mở ở bước cuối của lượt, sau mọi lần rơi. GRAND: một lượt trong 8 lượt miễn phí đầu có xe trượt tuyết và một quà Tuần Lộc Mũi Đỏ. Lượt mua vòng (100 × tổng cược) chỉ nhận "Vòng miễn phí + GRAND"; "Không trúng gì" chờ lượt trả tiền thường kế; auto thua không áp cho lượt mua.',
  },
  // Momotaro: 1,000 … 1,000,000 a spin, keyed 1 to 9 and "a" (mb; MOIMG 6), one GRAND (JP_NAMES, Config9812.ts:25), MomotaroOrders (MO5).
  432: {
    name: 'Momotaro',
    levels: ['1K', '2K', '5K', '10K', '20K', '50K', '100K', '200K', '500K', '1M'],
    tiers: [{ tier: 4, name: 'GRAND' }],
    options: [
      { kind: 3, tier: null, name: 'Chó (respin)' },
      { kind: 1, tier: null, name: 'Vòng miễn phí (đầy thanh quỷ)' },
      { kind: 1, tier: 4, name: 'Vòng miễn phí + GRAND' },
      { kind: 2, tier: null, name: 'Không trúng gì' },
    ],
    note:
      'Không đổi thanh quỷ người chơi đang thấy: lệnh vào miễn phí đặt Momotaro với Quỷ Binh trong chữ thập, đúng số thanh còn thiếu (tối đa 4 một lượt); chưa đầy thì lệnh vẫn "Đang chờ" và lượt trả tiền kế của mức đó đặt tiếp (lượt chờ không có Chó). Đổi mức giữa chừng thì mức mới cũng được đặt. GRAND: mọi lượt miễn phí của vòng đặt Momotaro và Khỉ cạnh Quỷ Vương tới khi nó gục.',
  },
  // Lộc Mã Như Ý: 1,000 … 1,000,000 a spin, keyed 1 to 9 and "a" (Q2), one GRAND (DEFAULT_TRIAL_JACKPOT, GameConfig9756.ts:96-108),
  // LocMaNhuYOrders (Q9). The Horses on a level's board stay the player's: no order moves them.
  333: {
    name: 'Lộc Mã Như Ý',
    levels: ['1K', '2K', '5K', '10K', '20K', '50K', '100K', '200K', '500K', '1M'],
    tiers: [{ tier: 4, name: 'GRAND' }],
    options: [
      { kind: 1, tier: null, name: 'Vòng miễn phí (2 Scatter)' },
      { kind: 1, tier: 4, name: 'Mã Đáo Thành Công (vòng miễn phí + GRAND)' },
      { kind: 2, tier: null, name: 'Không trúng gì' },
    ],
    note:
      'Không đổi Wild Mã người chơi đang thấy trên bàn của mức: lệnh chỉ đặt hai ô Bonus (và lưới khi "Không trúng gì"), Mã cũ vẫn đi như rút. Vòng miễn phí: hai Scatter ở hai ô Bonus, 8 lượt. Mã Đáo Thành Công: mọi lượt miễn phí của vòng có Đồng Mã ở ô phải và Trống ở ô trái tới khi Mã thứ 8 rời bàn (khoảng lượt 11), nổ GRAND và vòng kết thúc. Không trúng gì / auto thua: hai ô Bonus trống, lấy lưới trả ít nhất trong 64 lần rút; Mã trên bàn vẫn có thể làm dòng thắng.',
  },
}

function versionOf(gameId: number | null): Version | null {
  return gameId === null ? null : VERSIONS[gameId] ?? null
}

const SOURCES: Record<number, string> = { 1: 'Rút ngẫu nhiên', 2: 'Lệnh admin', 3: 'Auto thua' }
const STATUS: Record<number, string> = { 1: 'Đang chờ', 2: 'Đã áp', 3: 'Đã hủy' }

type Period = 'today' | 'yesterday' | 'week' | 'month'
const PERIODS: { key: Period; name: string }[] = [
  { key: 'today', name: 'Hôm nay' },
  { key: 'yesterday', name: 'Hôm qua' },
  { key: 'week', name: '7 ngày' },
  { key: 'month', name: '30 ngày' },
]

const POLL_MS = 5000
const money = new Intl.NumberFormat('vi-VN')

function vietnamToday(): string {
  const parts = new Intl.DateTimeFormat('en-CA', { timeZone: 'Asia/Ho_Chi_Minh', year: 'numeric', month: '2-digit', day: '2-digit' }).formatToParts(new Date())
  const part = (type: string): string => parts.find((p) => p.type === type)?.value ?? ''
  return `${part('year')}-${part('month')}-${part('day')}`
}

function addDays(day: string, days: number): string {
  const d = new Date(`${day}T00:00:00Z`)
  d.setUTCDate(d.getUTCDate() + days)
  return d.toISOString().slice(0, 10)
}

function spanOf(period: Period): { from: string; to: string } {
  const today = vietnamToday()
  switch (period) {
    case 'yesterday':
      return { from: addDays(today, -1), to: addDays(today, -1) }
    case 'week':
      return { from: addDays(today, -6), to: today }
    case 'month':
      return { from: addDays(today, -29), to: today }
    default:
      return { from: today, to: today }
  }
}

function ago(at: string, now: string): string {
  const seconds = Math.max(0, Math.round((Date.parse(now) - Date.parse(at)) / 1000))
  return seconds < 60 ? `${seconds} giây trước` : `${Math.floor(seconds / 60)} phút trước`
}

function signed(n: number): ReactNode {
  return <span style={{ color: n > 0 ? 'var(--ok, #2e7d32)' : n < 0 ? 'var(--danger, #c62828)' : undefined }}>{n > 0 ? '+' : ''}{money.format(n)}</span>
}

function kindName(version: Version | null, order: api.Cc30SlotOrder): string {
  const options = version?.options ?? []
  const fixed = options.find((o) => o.kind === order.kind && (o.tier === order.tier || (o.tier === null && !order.tier)))
  if (fixed) return fixed.name
  const chosen = options.find((o) => o.kind === order.kind && o.tier === 'choose')
  const tier = version?.tiers.find((t) => t.tier === order.tier)?.name ?? order.tier
  return chosen ? `${chosen.name} (${tier})` : `Lệnh ${order.kind}${order.tier ? ` (${tier})` : ''}`
}

export default function Cc30SlotPanel({ onExpired }: { onExpired: () => void }): ReactNode {
  const [games, setGames] = useState<api.Cc30SlotGame[]>([])
  const [gameId, setGameId] = useState<number | null>(null)
  const [period, setPeriod] = useState<Period>('today')
  const [page, setPage] = useState<api.Cc30SlotBoardPage | null>(null)
  const [error, setError] = useState('')
  const [notice, setNotice] = useState('')
  const [busy, setBusy] = useState(false)
  const [username, setUsername] = useState('')
  const [option, setOption] = useState(-1)
  const [tier, setTier] = useState(1)
  const version = versionOf(gameId)
  // A version's orders open on "nothing", its last; its jackpot choice on its first tier.
  const chosen = version?.options[option >= 0 && option < version.options.length ? option : version.options.length - 1] ?? null

  // The versions, read again until a read succeeds: the admin's per-address limit (60 a minute) refuses with 429 for the rest of a minute
  // once a page has spent it — the auto-lose page reads one row per game, each time it opens and after each save.
  useEffect(() => {
    let alive = true
    let retry: number | undefined
    const read = async (): Promise<void> => {
      let r: api.Result<api.Cc30SlotGame[]>
      try {
        r = await api.getCc30SlotGames()
      } catch {
        r = { ok: false, error: 'network', status: 0 }
      }
      if (!alive) return
      if (r.ok) {
        setGames(r.value)
        setError('')
        setGameId((id) => id ?? r.value[0]?.gameId ?? null)
      } else if (r.status === 401) {
        onExpired()
      } else {
        setError('Không tải được danh sách slot cc30 — đang thử lại.')
        retry = window.setTimeout(() => void read(), POLL_MS)
      }
    }
    void read()
    return () => {
      alive = false
      window.clearTimeout(retry)
    }
  }, [onExpired])

  // A read that fails says so until one succeeds; the board is polled like the rest of the page.
  const load = useCallback(async () => {
    if (gameId === null) return
    const span = spanOf(period)
    const r = await api.getCc30SlotBoard(gameId, span.from, span.to)
    if (r.ok) {
      setPage(r.value)
      setError('')
    } else if (r.status === 401) {
      onExpired()
    } else {
      setError('Không tải được bảng slot cc30 — đang thử lại.')
    }
  }, [gameId, period, onExpired])

  useEffect(() => {
    void load()
    const timer = window.setInterval(() => void load(), POLL_MS)
    return () => window.clearInterval(timer)
  }, [load])

  function said(r: api.Result<null>, done: string): void {
    if (r.ok) {
      setNotice(done)
      void load()
    } else if (r.status === 401) {
      onExpired()
    } else {
      setNotice(
        r.error === 'disabled' ? 'Chỉ chạy khi đăng ký công khai đang đóng (chế độ lab).'
          : r.error === 'no_such_player' ? 'Không có người chơi này (hoặc là bot).'
            : r.error === 'forbidden' ? 'Cần quyền Super Admin.'
              : r.error === 'csrf' ? 'Phiên bảo vệ đã cũ, tải lại trang rồi thử lại.'
                : r.error === 'not_found' ? 'Không có lệnh nào đang chờ.'
                  : 'Lệnh này không hợp với game.')
    }
  }

  async function order(): Promise<void> {
    if (gameId === null || !username.trim() || chosen === null) {
      setNotice('Nhập tên đăng nhập người chơi.')
      return
    }
    setBusy(true)
    const orderedTier = chosen.tier === 'choose' ? tier : chosen.tier
    said(await api.orderCc30SlotSpin(gameId, username.trim(), chosen.kind, orderedTier), `Đã đặt lệnh cho ${username.trim()}: lượt quay kế áp lệnh.`)
    setBusy(false)
  }

  function choose(id: number): void {
    setGameId(id)
    setOption(-1)
    setTier(VERSIONS[id]?.tiers[0]?.tier ?? 1)
  }

  async function cancel(name: string): Promise<void> {
    if (gameId === null) return
    setBusy(true)
    said(await api.cancelCc30SlotOrder(gameId, name), `Đã hủy lệnh đang chờ của ${name}.`)
    setBusy(false)
  }

  if (games.length === 0 && !error) return null
  const board = page?.board
  const bet = board?.days.reduce((s, d) => s + d.bet, 0) ?? 0
  const won = board?.days.reduce((s, d) => s + d.won, 0) ?? 0
  const sessions = board?.days.reduce((s, d) => s + d.sessions, 0) ?? 0

  return (
    <div className="card card-pad" style={{ marginTop: '1.5rem' }}>
      <div className="page-head" style={{ marginBottom: '0.75rem' }}>
        <div>
          <h2 className="page-title" style={{ fontSize: '1.25rem' }}>Slot cc30</h2>
          <p className="page-sub">Phiên chơi của họ slot cc30 (mỗi phiên: lượt quay trả tiền và các bước miễn phí sau nó). Tiền "trả" gồm cả hũ nổ và Thưởng Thêm.</p>
        </div>
        <span className="row-confirm">
          {games.map((g) => (
            <button key={g.gameId} type="button" className={`btn sm${g.gameId === gameId ? ' primary' : ''}`} onClick={() => choose(g.gameId)}>
              {VERSIONS[g.gameId]?.name ?? `Game ${g.gameId}`}
            </button>
          ))}
        </span>
      </div>

      {error ? <div style={{ color: 'var(--danger)', marginBottom: '0.75rem' }} role="alert">{error}</div> : null}
      {notice ? <div className="muted-sm" style={{ marginBottom: '0.75rem' }} role="status">{notice}</div> : null}

      {board && page && version ? (
        <>
          <div className="row-confirm" style={{ marginBottom: '1rem', flexWrap: 'wrap', gap: '0.5rem' }}>
            <span className={`pill ${board.open ? 'ok' : 'fail'}`}>{board.open ? 'Đang mở' : 'Đang đóng (công tắc)'}</span>
            <span className={`pill ${board.autoLoseBp > 0 ? 'fail' : 'ok'}`}>{board.autoLoseBp > 0 ? `Auto thua ${board.autoLoseBp / 100}%` : 'Auto thua tắt'}</span>
            <span className="muted-sm">#{gameId} · cập nhật {new Date(page.now).toLocaleTimeString('vi-VN')}</span>
          </div>

          <h3 className="page-sub" style={{ fontWeight: 600 }}>Đang chơi ({board.live.length})</h3>
          <div className="table-wrap" style={{ marginBottom: '1rem' }}>
            <table className="tbl">
              <thead><tr><th>Người chơi</th><th>Bước gần nhất</th><th>Phiên đang dở</th></tr></thead>
              <tbody>
                {board.live.map((p) => (
                  <tr key={p.username}><td>{p.username}</td><td>{ago(p.lastAt, page.now)}</td><td>{p.waiting ? 'Có' : '—'}</td></tr>
                ))}
                {board.live.length === 0 ? <tr><td colSpan={3} className="tbl-empty">Không ai chơi trong 5 phút qua.</td></tr> : null}
              </tbody>
            </table>
          </div>

          <h3 className="page-sub" style={{ fontWeight: 600 }}>Lãi lỗ</h3>
          <div className="row-confirm" style={{ marginBottom: '0.5rem' }}>
            {PERIODS.map((p) => (
              <button key={p.key} type="button" className={`btn sm${p.key === period ? ' primary' : ''}`} onClick={() => setPeriod(p.key)}>{p.name}</button>
            ))}
            <span className="muted-sm">{sessions} phiên · cược {money.format(bet)} · trả {money.format(won)} · nhà cái {signed(bet - won)}</span>
          </div>
          <div className="table-wrap" style={{ marginBottom: '0.5rem' }}>
            <table className="tbl">
              <thead><tr><th>Ngày</th><th>Phiên</th><th>Người</th><th>Cược</th><th>Trả</th><th>Nhà cái</th></tr></thead>
              <tbody>
                {board.days.map((d) => (
                  <tr key={d.day}><td>{d.day}</td><td>{d.sessions}</td><td>{d.players}</td><td>{money.format(d.bet)}</td><td>{money.format(d.won)}</td><td>{signed(d.bet - d.won)}</td></tr>
                ))}
              </tbody>
            </table>
          </div>
          <div className="table-wrap" style={{ marginBottom: '1rem' }}>
            <table className="tbl">
              <thead><tr><th>Nguồn kết quả</th><th>Phiên</th><th>Cược</th><th>Trả</th><th>Hũ nổ</th><th>Tiền hũ</th></tr></thead>
              <tbody>
                {board.bySource.map((s) => (
                  <tr key={s.source}><td>{SOURCES[s.source] ?? s.source}</td><td>{s.sessions}</td><td>{money.format(s.bet)}</td><td>{money.format(s.won)}</td><td>{s.pops}</td><td>{money.format(s.jackpotWon)}</td></tr>
                ))}
                {board.bySource.length === 0 ? <tr><td colSpan={6} className="tbl-empty">Chưa có phiên nào trong khoảng này.</td></tr> : null}
              </tbody>
            </table>
          </div>

          <h3 className="page-sub" style={{ fontWeight: 600 }}>Chỉnh cầu</h3>
          <div className="table-wrap" style={{ marginBottom: '0.5rem' }}>
            <table className="tbl">
              <thead><tr><th>Mức cược</th>{version.tiers.map((t) => <th key={t.tier}>{t.name}</th>)}</tr></thead>
              <tbody>
                {version.levels.map((name, i) => (
                  <tr key={name}>
                    <td>{name}</td>
                    {version.tiers.map((t) => {
                      const pool = board.pools.find((p) => p.betLevel === i + 1 && p.tier === t.tier)
                      return <td key={t.tier}>{pool ? money.format(pool.amount) : '—'}</td>
                    })}
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
          <div className="row-confirm" style={{ marginBottom: '0.5rem', flexWrap: 'wrap', gap: '0.5rem' }}>
            <input className="input" style={{ maxWidth: '12rem' }} placeholder="Tên đăng nhập" value={username} onChange={(e) => setUsername(e.target.value)} disabled={busy} />
            <select className="input" style={{ maxWidth: '16rem' }} value={chosen ? version.options.indexOf(chosen) : 0} onChange={(e) => setOption(Number(e.target.value))} disabled={busy}>
              {version.options.map((o, i) => <option key={o.name} value={i}>{o.name}</option>)}
            </select>
            {chosen?.tier === 'choose' ? (
              <select className="input" style={{ maxWidth: '10rem' }} value={tier} onChange={(e) => setTier(Number(e.target.value))} disabled={busy}>
                {version.tiers.map((t) => <option key={t.tier} value={t.tier}>{t.name}</option>)}
              </select>
            ) : null}
            <button type="button" className="btn sm primary" onClick={() => void order()} disabled={busy}>{busy ? '…' : 'Đặt lệnh lượt kế'}</button>
          </div>
          <p className="muted-sm" style={{ marginBottom: '0.5rem' }}>
            Lệnh áp cho lượt quay trả tiền kế của người đó; lệnh mới thay lệnh đang chờ. {version.note} Không bao giờ áp cho bot.
          </p>
          <div className="table-wrap" style={{ marginBottom: '1rem' }}>
            <table className="tbl">
              <thead><tr><th>Người chơi</th><th>Lệnh</th><th>Trạng thái</th><th>Đặt bởi</th><th>Lúc</th><th></th></tr></thead>
              <tbody>
                {board.orders.map((o) => (
                  <tr key={o.id}>
                    <td>{o.username}</td>
                    <td>{kindName(version, o)}</td>
                    <td><span className={`pill ${o.status === 1 ? 'fail' : 'ok'}`}>{STATUS[o.status] ?? o.status}{o.appliedSessionId ? ` · phiên #${o.appliedSessionId}` : ''}</span></td>
                    <td>{o.createdBy}</td>
                    <td>{ago(o.createdAt, page.now)}</td>
                    <td style={{ textAlign: 'right' }}>
                      {o.status === 1 ? <button type="button" className="btn sm" onClick={() => void cancel(o.username)} disabled={busy}>Hủy</button> : null}
                    </td>
                  </tr>
                ))}
                {board.orders.length === 0 ? <tr><td colSpan={6} className="tbl-empty">Chưa có lệnh nào.</td></tr> : null}
              </tbody>
            </table>
          </div>

          <h3 className="page-sub" style={{ fontWeight: 600 }}>Người chơi trong kỳ ({board.players.length})</h3>
          <div className="table-wrap">
            <table className="tbl">
              <thead><tr><th>Người chơi</th><th>Phiên</th><th>Cược</th><th>Nhận</th><th>Người chơi lãi/lỗ</th><th>Lần cuối</th></tr></thead>
              <tbody>
                {board.players.map((p) => (
                  <tr key={p.username}>
                    <td>{p.username}</td><td>{p.sessions}</td><td>{money.format(p.bet)}</td><td>{money.format(p.won)}</td><td>{signed(p.won - p.bet)}</td><td>{ago(p.lastAt, page.now)}</td>
                  </tr>
                ))}
                {board.players.length === 0 ? <tr><td colSpan={6} className="tbl-empty">Chưa có ai chơi trong khoảng này.</td></tr> : null}
              </tbody>
            </table>
          </div>
        </>
      ) : (
        <div className="muted-sm">Đang tải…</div>
      )}
    </div>
  )
}
