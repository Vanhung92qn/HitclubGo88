import { Fragment, useCallback, useEffect, useRef, useState } from 'react'
import type { ReactNode } from 'react'
import * as api from './api'
import './minislot.css'

// The mini slots' page (docs/THIET-KE-MINI-SLOT.md §8, §12), drawn with the client's own art (public/minislot, SOURCES.md):
// the three games side by side as the lobby shows them, live; the chosen game's jackpots on its own colours; its bots, its
// players' numbers, its auto-lose, an order for an account's next spin built from the game's symbols, and the recent spins.
//
// Symbols are the server's codes. A grid is row by row as a spin's sbs, row 0 at the BOTTOM of the screen (the client lays a
// reel's first symbol lowest: KimCuong_SlotMachineCmp.ts:74, DragonBall_SlotMachineCmp.ts:58), so rows are drawn 2, 1, 0.
// A Mini Poker card is 4 × rank + suit (rank 0 = A … 12 = K; suit 0 ♠ · 1 ♣ · 2 ♦ · 3 ♥), as the client's decodeCard(BINH).

type GameKey = 'minipoker' | 'kimcuong' | 'dragonball'

interface Game {
  id: number
  key: GameKey
  name: string
  count: number
  reels: number
  tile: string
  logo: string
  cropLogo: boolean
}

const GAMES: readonly Game[] = [
  { id: 199, key: 'minipoker', name: 'Mini Poker', count: 5, reels: 5, tile: '/minislot/lobby/tile-199-minipoker.png', logo: '/minislot/minipoker/title.png', cropLogo: false },
  { id: 202, key: 'kimcuong', name: 'Kim Cương', count: 9, reels: 3, tile: '/minislot/lobby/tile-202-kimcuong.png', logo: '/minislot/kimcuong/title.png', cropLogo: false },
  { id: 219, key: 'dragonball', name: 'Dragon Ball', count: 15, reels: 5, tile: '', logo: '/minislot/dragonball/frame-with-logo.png', cropLogo: true },
]

interface Symbol {
  code: number
  name: string
  file: string
}

const KIM_CUONG: readonly Symbol[] = [
  { code: 0, name: 'Wild', file: 'symbol-0-wild.png' },
  { code: 1, name: 'Xanh dương', file: 'symbol-1-blue.png' },
  { code: 2, name: 'Đỏ', file: 'symbol-2-red.png' },
  { code: 3, name: 'Cam', file: 'symbol-3-orange.png' },
  { code: 4, name: 'Xanh lá', file: 'symbol-4-green.png' },
  { code: 5, name: 'Tím', file: 'symbol-5-purple.png' },
]

const DRAGON_BALL: readonly Symbol[] = [
  { code: 0, name: 'Goku', file: 'symbol-0-goku.png' },
  { code: 1, name: 'Vegeta', file: 'symbol-1-vegeta.png' },
  { code: 2, name: 'Piccolo', file: 'symbol-2-piccolo.png' },
  { code: 3, name: 'Gohan', file: 'symbol-3-gohan.png' },
  { code: 4, name: '×3', file: 'symbol-4-x3.png' },
  { code: 5, name: '×5', file: 'symbol-5-x5.png' },
  { code: 6, name: '×10', file: 'symbol-6-x10.png' },
  { code: 7, name: 'Wild', file: 'symbol-7-wild.png' },
  { code: 8, name: 'Frieza', file: 'symbol-8-frieza.png' },
]

// Dragon Ball's reels 1–3 pay; reels 4–5 hold only the multipliers and Frieza (DragonBall_SlotMachineItemView.ts:56).
const DB_PAY = [0, 1, 2, 3, 7, 8]
const DB_MULTIPLIER = [4, 5, 6, 8]

const RANKS = ['A', '2', '3', '4', '5', '6', '7', '8', '9', '10', 'J', 'Q', 'K']
const SUITS = ['♠', '♣', '♦', '♥']

// Hands an operator reaches for most (Mini Poker's paytable, highest first). A straight flush with a J pops the jackpot.
const POKER_PRESETS: ReadonlyArray<{ name: string; cards: number[] }> = [
  { name: 'Nổ hũ (TPS có J)', cards: [33, 37, 41, 45, 49] },
  { name: 'Thùng phá sảnh', cards: [7, 11, 15, 19, 23] },
  { name: 'Tứ quý', cards: [32, 33, 34, 35, 48] },
  { name: 'Cù lũ', cards: [44, 45, 46, 24, 27] },
  { name: 'Thùng', cards: [6, 18, 30, 42, 50] },
  { name: 'Sảnh', cards: [12, 17, 22, 27, 28] },
  { name: 'Sám', cards: [28, 29, 30, 51, 5] },
  { name: 'Thú', cards: [40, 42, 13, 15, 32] },
  { name: 'Đôi J+', cards: [0, 3, 9, 26, 36] },
  { name: 'Mậu thầu', cards: [4, 23, 34, 41, 48] },
]

const GRID_PRESETS: Record<'kimcuong' | 'dragonball', ReadonlyArray<{ name: string; grid: number[] }>> = {
  kimcuong: [
    { name: 'Không trúng', grid: [2, 2, 2, 2, 2, 2, 2, 2, 2] },
    { name: '3 xanh dương hàng giữa (×85)', grid: [2, 2, 2, 1, 1, 1, 2, 2, 2] },
    { name: '3 cam hàng giữa (×20)', grid: [2, 2, 2, 3, 3, 3, 2, 2, 2] },
  ],
  dragonball: [
    { name: 'Không trúng', grid: [8, 8, 8, 8, 8, 8, 8, 8, 8, 8, 8, 8, 8, 8, 8] },
    { name: '3 Vegeta hàng giữa ×10×10', grid: [8, 8, 8, 8, 8, 1, 1, 1, 6, 6, 8, 8, 8, 8, 8] },
    { name: '3 Gohan hàng giữa ×5', grid: [8, 8, 8, 8, 8, 3, 3, 3, 5, 8, 8, 8, 8, 8, 8] },
  ],
}

const SOURCE: Record<number, string> = { 1: 'Rút ngẫu nhiên', 2: 'Lệnh ép', 3: 'Auto thua' }
const ORDER_STATUS: Record<number, { text: string; pill: string }> = {
  1: { text: 'Chờ áp', pill: 'wait' },
  2: { text: 'Đã áp', pill: 'ok' },
  3: { text: 'Đã huỷ', pill: 'fail' },
}
const ERRORS: Record<string, string> = {
  disabled: 'Cần gạt chỉ chạy khi đăng ký công khai đang đóng (chế độ lab).',
  no_such_player: 'Không có tài khoản này.',
  bad_request: 'Lệnh không hợp lệ cho game này.',
  forbidden: 'Chỉ superadmin được đổi cần gạt.',
  csrf: 'Phiên bảo vệ đã cũ, tải lại trang rồi thử lại.',
  not_found: 'Không có lệnh chờ của tài khoản này.',
  unauthenticated: 'Phiên đăng nhập đã hết.',
}
const POLL_MS = 5000

const fmt = (n: number): string => n.toLocaleString('vi-VN')
const signed = (n: number): string => (n > 0 ? `+${fmt(n)}` : fmt(n))
const percent = (part: number, whole: number): string => (whole > 0 ? `${((100 * part) / whole).toFixed(2).replace('.', ',')}%` : '—')
// A jackpot's growth over its seed is small at first: enough digits to see it move.
const growth = (part: number, whole: number): string => {
  if (whole <= 0) return '—'
  if (part === 0) return '0%'
  const value = (100 * part) / whole
  const digits = Math.abs(value) >= 1 ? 2 : Math.abs(value) >= 0.01 ? 3 : 4
  return `${value > 0 ? '+' : ''}${value.toFixed(digits).replace('.', ',')}%`
}
const today = (): string => new Date(Date.now() + 7 * 3600_000).toISOString().slice(0, 10)
const stakeLabel = (stake: number): string => (stake >= 1000 ? `${stake / 1000}K` : String(stake))
const words = (code: string): string => ERRORS[code] ?? `Lỗi: ${code}`
const at = (iso: string): string =>
  new Date(iso).toLocaleString('vi-VN', { timeZone: 'Asia/Ho_Chi_Minh', hour: '2-digit', minute: '2-digit', second: '2-digit', day: '2-digit', month: '2-digit' })

function cardName(code: number): string {
  return `${RANKS[Math.floor(code / 4)]}${SUITS[code % 4]}`
}

function symbolOf(game: GameKey, code: number): { src: string; name: string } {
  if (game === 'minipoker') {
    return { src: `/minislot/minipoker/cards/${code}.png`, name: cardName(code) }
  }

  const table = game === 'kimcuong' ? KIM_CUONG : DRAGON_BALL
  const symbol = table.find((s) => s.code === code)
  return symbol ? { src: `/minislot/${game}/${symbol.file}`, name: symbol.name } : { src: '', name: String(code) }
}

// Cell indices row by row from the top of the screen: rows 2, 1, 0.
function screenOrder(reels: number): number[] {
  const cells: number[] = []
  for (const row of [2, 1, 0]) {
    for (let reel = 0; reel < reels; reel++) {
      cells.push(row * reels + reel)
    }
  }
  return cells
}

function allowedAt(game: GameKey, cell: number, reels: number): number[] {
  if (game === 'dragonball') {
    return cell % reels >= 3 ? DB_MULTIPLIER : DB_PAY
  }

  return KIM_CUONG.map((s) => s.code)
}

function Symbols({ game, symbols, reels }: { game: GameKey; symbols: number[]; reels: number }): ReactNode {
  if (game === 'minipoker') {
    return (
      <div className="ms-mini cards">
        {symbols.map((code, i) => {
          const s = symbolOf(game, code)
          return <img key={i} src={s.src} alt={s.name} title={s.name} />
        })}
      </div>
    )
  }

  return (
    <div className={`ms-mini-grid r${reels}`}>
      {screenOrder(reels).map((cell) => {
        const s = symbolOf(game, symbols[cell])
        return <img key={cell} src={s.src} alt={s.name} title={s.name} />
      })}
    </div>
  )
}

function Tile({ game, board, active, onPick }: { game: Game; board: api.SlotBoard | null; active: boolean; onPick: () => void }): ReactNode {
  return (
    <button type="button" className={`ms-game ${game.key}${active ? ' on' : ''}`} onClick={onPick} aria-pressed={active}>
      <span className="ms-tile">
        {game.tile ? (
          <img src={game.tile} alt="" />
        ) : (
          // Dragon Ball's lobby tile is a Spine animation, no image: its menu icon over a box like the others'.
          <span className="ms-tile-art">
            <img className="ms-tile-icon" src="/minislot/lobby/minigame-menu-219-dragonball.png" alt="" />
            <span className="ms-tile-box" />
          </span>
        )}
        <span className="ms-tile-jackpots">
          {(board?.pools ?? []).map((pool) => (
            <span key={pool.stake}>
              <em>{stakeLabel(pool.stake)}</em>
              {fmt(pool.amount)}
            </span>
          ))}
        </span>
      </span>
      <span className="ms-game-name">{game.name}</span>
      <span className="ms-game-flags">
        <span className={`ms-flag ${board?.open ? 'open' : 'closed'}`}>{board ? (board.open ? 'Mở' : 'Đóng') : '…'}</span>
        <span className={`ms-flag ${board?.botsOn && board.open ? 'bot' : 'idle'}`}>{board?.botsOn ? 'Bot bật' : 'Bot tắt'}</span>
      </span>
    </button>
  )
}

function Pools({ board, game, popped }: { board: api.SlotBoard; game: Game; popped: Set<number> }): ReactNode {
  return (
    <div className="ms-pools">
      {board.pools.map((pool) => {
        const grown = pool.amount - pool.seed
        // The bar fills at a fifth over the seed: some week of the bots' 3% a day.
        const fill = Math.max(0, Math.min(100, (100 * grown) / (pool.seed * 0.2)))
        return (
          <div key={pool.stake} className={`ms-pool${popped.has(pool.stake) ? ' popped' : ''}`}>
            <div className="ms-pool-stake">
              <span className="ms-chip">
                <img src={`/minislot/${game.key === 'dragonball' ? 'kimcuong' : game.key}/stake-active.png`} alt="" />
                <b>{stakeLabel(pool.stake)}</b>
              </span>
              HŨ MỨC {stakeLabel(pool.stake)}
            </div>
            <div className="ms-pool-amount">{fmt(pool.amount)}</div>
            <div className="ms-bar" aria-hidden="true">
              <i style={{ width: `${fill}%` }} />
            </div>
            <div className="ms-pool-foot">
              <span>
                Mầm <b>{fmt(pool.seed)}</b>
              </span>
              <span className={grown > 0 ? 'up' : ''}>
                {signed(grown)} ({growth(grown, pool.seed)})
              </span>
            </div>
            <div className="ms-pool-foot">
              <span>
                Góp trong kỳ <b>{fmt(pool.contributed)}</b>
              </span>
              <span>
                Nổ <b>{pool.pops}</b> lần
              </span>
            </div>
          </div>
        )
      })}
    </div>
  )
}

type Toast = { id: number; kind: 'ok' | 'err' | 'info'; text: string; leaving?: boolean }

export default function MiniSlot({ onExpired }: { onExpired: () => void }): ReactNode {
  const [gameId, setGameId] = useState<number>(GAMES[0].id)
  const [from, setFrom] = useState(today())
  const [to, setTo] = useState(today())
  const [followToday, setFollowToday] = useState(true)
  const [boards, setBoards] = useState<Record<number, api.SlotBoard>>({})
  const [stale, setStale] = useState(false)
  const [username, setUsername] = useState('')
  const [mode, setMode] = useState<'pop' | 'symbols'>('pop')
  const [hand, setHand] = useState<number[]>([])
  const [grid, setGrid] = useState<number[]>([])
  const [paint, setPaint] = useState(1)
  const [autoLose, setAutoLose] = useState('0')
  const [busy, setBusy] = useState(false)
  const [toasts, setToasts] = useState<Toast[]>([])
  const [popped, setPopped] = useState<Set<number>>(new Set())
  const [recentOf, setRecentOf] = useState<'people' | 'bots'>('people')
  const toastId = useRef(0)
  const inFlight = useRef(false)
  const lastPops = useRef<Record<string, number>>({})

  const game = GAMES.find((g) => g.id === gameId) ?? GAMES[0]
  const board = boards[gameId] ?? null

  const toast = useCallback((kind: Toast['kind'], text: string) => {
    const id = ++toastId.current
    setToasts((list) => [...list, { id, kind, text }])
    window.setTimeout(() => setToasts((list) => list.map((t) => (t.id === id ? { ...t, leaving: true } : t))), 3600)
    window.setTimeout(() => setToasts((list) => list.filter((t) => t.id !== id)), 4000)
  }, [])

  const reload = useCallback(async () => {
    if (inFlight.current) return
    inFlight.current = true
    try {
      const results = await Promise.all(GAMES.map((g) => api.getSlotBoard(g.id, from, to)))
      if (results.some((r) => !r.ok && r.status === 401)) {
        onExpired()
        return
      }

      const next: Record<number, api.SlotBoard> = {}
      let failed = false
      results.forEach((r, i) => {
        if (r.ok) next[GAMES[i].id] = r.value
        else failed = true
      })
      setBoards((old) => ({ ...old, ...next }))
      // A read that fails says so until one succeeds, and no longer (a deploy restarts the admin host for a moment).
      setStale(failed)

      // A pool whose pop count rose since the last read flashes.
      const flashed = new Set<number>()
      for (const g of GAMES) {
        for (const pool of next[g.id]?.pools ?? []) {
          const key = `${g.id}:${pool.stake}`
          if (lastPops.current[key] !== undefined && pool.pops > lastPops.current[key] && g.id === gameId) flashed.add(pool.stake)
          lastPops.current[key] = pool.pops
        }
      }
      if (flashed.size > 0) setPopped(flashed)
    } catch {
      setStale(true)
    } finally {
      inFlight.current = false
    }
  }, [from, to, onExpired, gameId])

  useEffect(() => {
    void reload()
    const timer = window.setInterval(() => {
      if (followToday) {
        const day = today()
        setFrom((f) => (f === day ? f : day))
        setTo((t) => (t === day ? t : day))
      }
      void reload()
    }, POLL_MS)
    return () => window.clearInterval(timer)
  }, [reload, followToday])

  useEffect(() => {
    if (board) setAutoLose(String(board.autoLoseBp / 100))
    // Only when the game changes or first loads: the field is the operator's while typing.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [gameId, board === null])

  useEffect(() => {
    setHand([])
    setGrid(game.key === 'minipoker' ? [] : [...GRID_PRESETS[game.key][0].grid])
    setPaint(1)
    setPopped(new Set())
  }, [game.key])

  const write = async (done: Promise<api.Result<null>>, ok: string): Promise<void> => {
    setBusy(true)
    try {
      const result = await done
      if (!result.ok && result.status === 401) {
        onExpired()
        return
      }

      if (result.ok) toast('ok', ok)
      else toast('err', words(result.error))
      await reload()
    } catch {
      toast('err', 'Không gửi được, kiểm tra kết nối rồi thử lại.')
    } finally {
      setBusy(false)
    }
  }

  const rows = board?.bySource ?? []
  const people = rows.filter((r) => !r.bot)
  const bots = rows.filter((r) => r.bot)
  const sum = (list: api.SlotSourceRow[], pick: (r: api.SlotSourceRow) => number): number => list.reduce((s, r) => s + pick(r), 0)
  const peopleBet = sum(people, (r) => r.bet)
  const peoplePaid = sum(people, (r) => r.won + r.jackpotWon)
  const drawn = people.filter((r) => r.source === 1)
  const botBet = sum(bots, (r) => r.bet)
  const botPaid = sum(bots, (r) => r.won + r.jackpotWon)

  const symbols: number[] | null = mode === 'pop' ? null : game.key === 'minipoker' ? hand : grid
  const symbolsOk = symbols === null || (symbols.length === game.count && (game.key !== 'minipoker' || new Set(symbols).size === 5))
  const name = username.trim()
  const recent = (recentOf === 'people' ? board?.recent : board?.recentBots) ?? []
  // The bots spin only an open game (the driver reads both switches): on but closed says so.
  const botsWord = !board ? '…' : !board.botsOn ? 'Bot tắt' : board.open ? 'Bot đang quay' : 'Bot bật · game đóng'
  const botsFlag = board?.botsOn && board.open ? 'bot' : 'idle'

  const pickCard = (code: number): void => {
    setHand((h) => (h.includes(code) ? h.filter((c) => c !== code) : h.length >= 5 ? h : [...h, code]))
  }
  const paintCell = (cell: number): void => {
    const allowed = allowedAt(game.key, cell, game.reels)
    if (!allowed.includes(paint)) {
      toast('info', game.key === 'dragonball' ? 'Cuộn 4–5 chỉ có ×3, ×5, ×10 và Frieza; cuộn 1–3 không có hệ số.' : 'Ký hiệu này không đặt được ở đây.')
      return
    }
    setGrid((g) => g.map((v, i) => (i === cell ? paint : v)))
  }

  return (
    <div className={`ms ${game.key}`}>
      <div className="page-head">
        <div>
          <h1 className="page-title">Mini Slot — hũ, bot &amp; chỉnh cầu</h1>
          <p className="page-sub">Mini Poker · Kim Cương · Dragon Ball. Số liệu theo ngày nghiệp vụ (giờ Việt Nam), tự làm mới mỗi 5 giây.</p>
        </div>
        <div className="ms-head-actions">
          <span className={`ms-live${stale ? ' stale' : ''}`}>{stale ? 'Mất kết nối — đang thử lại' : 'Trực tiếp'}</span>
          <input
            className="input"
            type="date"
            value={from}
            max={to}
            onChange={(e) => {
              setFollowToday(false)
              setFrom(e.target.value)
            }}
            aria-label="Từ ngày"
          />
          <input
            className="input"
            type="date"
            value={to}
            min={from}
            onChange={(e) => {
              setFollowToday(false)
              setTo(e.target.value)
            }}
            aria-label="Đến ngày"
          />
          {!followToday && (
            <button
              type="button"
              className="btn ghost"
              onClick={() => {
                setFollowToday(true)
                setFrom(today())
                setTo(today())
              }}
            >
              Hôm nay
            </button>
          )}
        </div>
      </div>

      <div className="ms-games">
        {GAMES.map((g) => (
          <Tile key={g.id} game={g} board={boards[g.id] ?? null} active={g.id === gameId} onPick={() => setGameId(g.id)} />
        ))}
      </div>

      <div className="ms-stage">
        <div className="ms-stage-top">
          <img className={`ms-logo${game.cropLogo ? ' crop' : ''}`} src={game.logo} alt={game.name} />
          <div className="ms-stage-flags">
            <span className={`ms-flag ${board?.open ? 'open' : 'closed'}`}>{board ? (board.open ? 'Game đang mở' : 'Game đang đóng') : '…'}</span>
            <span className={`ms-flag ${botsFlag}`}>{botsWord}</span>
            {board && board.autoLoseBp > 0 && <span className="ms-flag lose">Auto thua {board.autoLoseBp / 100}%</span>}
          </div>
        </div>
        {board ? <Pools board={board} game={game} popped={popped} /> : <div className="ms-empty">Đang đọc hũ…</div>}
      </div>

      <div className="ms-panels">
        <section className="ms-panel">
          <div className="ms-panel-head">
            <h2>🤖 Bot quay hũ</h2>
            <small>{board?.botsOn ? 'đang bật' : 'đang tắt'}</small>
            <span className="push ms-row">
              <span className="ms-switch-label">{board?.botsOn ? 'Bật' : 'Tắt'}</span>
              <button
                type="button"
                role="switch"
                className="ms-switch"
                aria-checked={board?.botsOn ?? false}
                aria-label="Bật hoặc tắt bot quay hũ"
                disabled={busy || !board}
                onClick={() => board && void write(api.setSlotBots(game.id, !board.botsOn), board.botsOn ? 'Đã tắt bot.' : 'Đã bật bot: hũ sẽ nhích dần.')}
              />
            </span>
          </div>
          <p className="ms-note">
            Bot của kho game bài quay nhẹ theo giờ trong ngày (giờ đông: mức 100 khoảng 40 giây một lượt, 1K 1,5 phút, 10K 4 phút).
            Hũ tăng khoảng 3% mầm mỗi ngày; lâu lâu một bot nổ hũ (trung bình 3, 7 và 14 ngày một lần mỗi mức).
          </p>
          <div className="ms-kpis">
            <div className="ms-kpi">
              <span>Lượt bot</span>
              <b>{fmt(sum(bots, (r) => r.spins))}</b>
            </div>
            <div className="ms-kpi">
              <span>Bot cược</span>
              <b>{fmt(botBet)}</b>
            </div>
            <div className="ms-kpi">
              <span>Bot thắng</span>
              <b>{fmt(botPaid)}</b>
            </div>
            <div className="ms-kpi">
              <span>Bot nổ hũ</span>
              <b>{fmt(sum(bots, (r) => r.pops))}</b>
            </div>
            <div className="ms-kpi">
              <span>Bot lãi/lỗ</span>
              <b className={botPaid - botBet >= 0 ? 'up' : 'down'}>{signed(botPaid - botBet)}</b>
            </div>
            <div className="ms-kpi">
              <span>Góp hũ (nhà cái bù)</span>
              <b className="up">{fmt(sum(bots, (r) => r.contributed))}</b>
            </div>
          </div>
        </section>

        <section className="ms-panel">
          <div className="ms-panel-head">
            <h2>📊 Người chơi thật</h2>
            <small>trong kỳ đã chọn</small>
          </div>
          <div className="ms-kpis">
            <div className="ms-kpi">
              <span>Lượt</span>
              <b>{fmt(sum(people, (r) => r.spins))}</b>
            </div>
            <div className="ms-kpi">
              <span>Cược</span>
              <b>{fmt(peopleBet)}</b>
            </div>
            <div className="ms-kpi">
              <span>Trả</span>
              <b>{fmt(peoplePaid)}</b>
            </div>
            <div className="ms-kpi">
              <span>RTP thật (rút ngẫu nhiên)</span>
              <b>{percent(sum(drawn, (r) => r.won + r.jackpotWon), sum(drawn, (r) => r.bet))}</b>
            </div>
            <div className="ms-kpi">
              <span>Nổ hũ</span>
              <b>{fmt(sum(people, (r) => r.pops))}</b>
            </div>
            <div className="ms-kpi">
              <span>Người chơi lãi/lỗ</span>
              <b className={peoplePaid - peopleBet >= 0 ? 'up' : 'down'}>{signed(peoplePaid - peopleBet)}</b>
            </div>
          </div>
          <div className="table-wrap ms-gap">
            <table className="tbl compact ms-tbl">
              <thead>
                <tr>
                  <th>Nguồn kết quả</th>
                  <th>Lượt</th>
                  <th>Cược</th>
                  <th>Trả</th>
                  <th>RTP</th>
                </tr>
              </thead>
              <tbody>
                {people.length === 0 ? (
                  <tr>
                    <td colSpan={5} className="tbl-empty">Chưa có lượt nào của người chơi trong kỳ.</td>
                  </tr>
                ) : (
                  people.map((row) => (
                    <tr key={row.source}>
                      <td>
                        <span className={`ms-src s${row.source}`}>{SOURCE[row.source] ?? row.source}</span>
                      </td>
                      <td className="num">{fmt(row.spins)}</td>
                      <td className="num">{fmt(row.bet)}</td>
                      <td className="num">
                        {fmt(row.won + row.jackpotWon)}
                        {row.jackpotWon > 0 && <small className="ms-jp">hũ {fmt(row.jackpotWon)}</small>}
                      </td>
                      <td className="num">{percent(row.won + row.jackpotWon, row.bet)}</td>
                    </tr>
                  ))
                )}
              </tbody>
            </table>
          </div>
        </section>

        <section className="ms-panel">
          <div className="ms-panel-head">
            <h2>🎯 Auto thua</h2>
            <small>% lượt của game bị rút lại tới khi không thắng</small>
          </div>
          <div className="ms-row">
            <input
              className="ms-range"
              type="range"
              min={0}
              max={100}
              step={1}
              value={Number(autoLose) || 0}
              onChange={(e) => setAutoLose(e.target.value)}
              aria-label="Phần trăm auto thua"
            />
            <span className="ms-pct">{Number(autoLose) || 0}%</span>
            <button
              type="button"
              className="btn primary"
              disabled={busy}
              onClick={() => void write(api.setSlotAutoLose(game.id, Math.round((Number(autoLose) || 0) * 100)), `Đã đặt auto thua ${Number(autoLose) || 0}%.`)}
            >
              Lưu
            </button>
          </div>
          <p className="ms-note after">
            Áp cho mọi lượt của game, cả bot. Lệnh ép của một tài khoản và lượt nổ của bot đứng trước auto thua.
          </p>
        </section>

        <section className="ms-panel">
          <div className="ms-panel-head">
            <h2>🎰 Lệnh cho lượt kế tiếp</h2>
            <small>một tài khoản, một lượt</small>
          </div>
          <div className="ms-row">
            <input className="input" value={username} onChange={(e) => setUsername(e.target.value)} placeholder="Tên đăng nhập" aria-label="Tên đăng nhập" />
            <span className="ms-modes" role="tablist" aria-label="Loại lệnh">
              <button type="button" role="tab" aria-selected={mode === 'pop'} className={mode === 'pop' ? 'on' : ''} onClick={() => setMode('pop')}>
                Nổ hũ
              </button>
              <button type="button" role="tab" aria-selected={mode === 'symbols'} className={mode === 'symbols' ? 'on' : ''} onClick={() => setMode('symbols')}>
                Đặt ký hiệu
              </button>
            </span>
          </div>

          <div className="ms-editor">
            <div className="ms-editor-stage">
              {mode === 'pop' ? (
                <div className="ms-pop-hero">
                  <img src={`/minislot/${game.key === 'dragonball' ? 'kimcuong' : game.key}/jackpot-nohu.png`} alt="Nổ hũ" />
                  <p>Lượt kế tiếp của tài khoản nổ hũ đúng mức cược nó quay, trên một dòng nó chơi.</p>
                </div>
              ) : game.key === 'minipoker' ? (
                <>
                  <p className="ms-editor-hint">Chọn 5 lá khác nhau; bấm lá trên tay để bỏ.</p>
                  <div className="ms-hand">
                    {[0, 1, 2, 3, 4].map((i) =>
                      hand[i] !== undefined ? (
                        <button key={i} type="button" onClick={() => pickCard(hand[i])} aria-label={`Bỏ ${cardName(hand[i])}`}>
                          <img src={symbolOf('minipoker', hand[i]).src} alt={cardName(hand[i])} />
                        </button>
                      ) : (
                        <span key={i} className="slot empty">
                          ?
                        </span>
                      ),
                    )}
                  </div>
                  <div className="ms-presets">
                    {POKER_PRESETS.map((p) => (
                      <button key={p.name} type="button" onClick={() => setHand([...p.cards])}>
                        {p.name}
                      </button>
                    ))}
                  </div>
                  <div className="ms-deck">
                    {[0, 1, 2, 3].map((suit) =>
                      RANKS.map((_, rank) => {
                        const code = rank * 4 + suit
                        return (
                          <button key={code} type="button" className={hand.includes(code) ? 'used' : ''} onClick={() => pickCard(code)} aria-label={cardName(code)}>
                            <img src={symbolOf('minipoker', code).src} alt="" loading="lazy" />
                          </button>
                        )
                      }),
                    )}
                  </div>
                </>
              ) : (
                <>
                  <p className="ms-editor-hint">
                    Chọn ký hiệu bên dưới rồi bấm vào ô. Hàng dưới cùng là hàng đầu của dây ký hiệu, như máy của client.
                  </p>
                  <div className={`ms-grid r${game.reels}`}>
                    {screenOrder(game.reels).map((cell) => {
                      const s = symbolOf(game.key, grid[cell] ?? 0)
                      return (
                        <button
                          key={cell}
                          type="button"
                          className={`ms-cell${game.key === 'dragonball' && cell % game.reels >= 3 ? ' mul' : ''}`}
                          onClick={() => paintCell(cell)}
                          aria-label={`Ô ${cell}: ${s.name}`}
                        >
                          <img src={s.src} alt={s.name} />
                        </button>
                      )
                    })}
                  </div>
                  <div className="ms-palette">
                    {(game.key === 'kimcuong' ? KIM_CUONG : DRAGON_BALL).map((s, i, all) => (
                      <Fragment key={s.code}>
                        {game.key === 'dragonball' && i > 0 && all[i - 1].code === 3 && <span className="sep" />}
                        <button type="button" className={paint === s.code ? 'on' : ''} onClick={() => setPaint(s.code)} aria-label={s.name} title={s.name}>
                          <img src={symbolOf(game.key, s.code).src} alt="" />
                        </button>
                      </Fragment>
                    ))}
                  </div>
                  <div className="ms-presets center">
                    {GRID_PRESETS[game.key].map((p) => (
                      <button key={p.name} type="button" onClick={() => setGrid([...p.grid])}>
                        {p.name}
                      </button>
                    ))}
                  </div>
                </>
              )}
            </div>
            <div className="ms-row">
              <button
                type="button"
                className="btn primary"
                disabled={busy || name === '' || !symbolsOk}
                onClick={() => void write(api.orderSlotSpin(game.id, name, symbols), symbols ? `Đã đặt ký hiệu cho lượt kế tiếp của ${name}.` : `Đã đặt nổ hũ cho lượt kế tiếp của ${name}.`)}
              >
                Đặt lệnh
              </button>
              <button type="button" className="btn" disabled={busy || name === ''} onClick={() => void write(api.cancelSlotOrder(game.id, name), `Đã huỷ lệnh chờ của ${name}.`)}>
                Huỷ lệnh chờ
              </button>
              {mode === 'symbols' && game.key === 'minipoker' && hand.length < 5 && <span className="muted-sm">Còn thiếu {5 - hand.length} lá.</span>}
            </div>
          </div>
        </section>

        <section className="ms-panel wide">
          <div className="ms-panel-head">
            <h2>📋 Lệnh đã đặt</h2>
            <small>lệnh chờ lên đầu</small>
          </div>
          {(board?.orders ?? []).length === 0 ? (
            <div className="ms-empty">Chưa có lệnh nào.</div>
          ) : (
            <div className="ms-list">
              {(board?.orders ?? []).map((order) => {
                const status = ORDER_STATUS[order.status] ?? { text: String(order.status), pill: 'wait' }
                return (
                  <div key={order.id} className={`ms-line${order.symbols ? '' : ' pop'}`}>
                    <span className="ms-line-id">#{order.id}</span>
                    <div className="ms-line-main">
                      <div className="ms-line-who">
                        {order.username}
                        <span className={`pill ${status.pill}`}>{status.text}</span>
                        <span className="meta">
                          {at(order.createdAt)} · {order.createdBy}
                          {order.appliedSpinId ? ` · lượt #${order.appliedSpinId}` : ''}
                        </span>
                      </div>
                      {order.symbols ? <Symbols game={game.key} symbols={order.symbols} reels={game.reels} /> : <span className="ms-src s2">💥 Nổ hũ</span>}
                    </div>
                    <span />
                  </div>
                )
              })}
            </div>
          )}
        </section>

        <section className="ms-panel wide">
          <div className="ms-panel-head">
            <h2>🕘 Lượt gần đây</h2>
            <small>{recentOf === 'people' ? '30 lượt mới nhất của người chơi trong kỳ' : '20 lượt mới nhất của bot trong kỳ'}</small>
            <span className="ms-modes push" role="tablist" aria-label="Lượt của ai">
              <button type="button" role="tab" aria-selected={recentOf === 'people'} className={recentOf === 'people' ? 'on' : ''} onClick={() => setRecentOf('people')}>
                Người chơi
              </button>
              <button type="button" role="tab" aria-selected={recentOf === 'bots'} className={recentOf === 'bots' ? 'on' : ''} onClick={() => setRecentOf('bots')}>
                Bot
              </button>
            </span>
          </div>
          {recent.length === 0 ? (
            <div className="ms-empty">{recentOf === 'people' ? 'Chưa có lượt nào của người chơi trong kỳ.' : 'Chưa có lượt nào của bot trong kỳ.'}</div>
          ) : (
            <div className="ms-list">
              {recent.map((spin) => {
                const paid = spin.won + spin.jackpotWon
                return (
                  <div key={spin.id} className={`ms-line${spin.jackpotWon > 0 ? ' pop' : ''}`}>
                    <span className="ms-line-id">#{spin.id}</span>
                    <div className="ms-line-main">
                      <div className="ms-line-who">
                        {spin.displayName || spin.username}
                        <span className={`tag ${spin.bot ? 'bot' : 'user'}`}>{spin.bot ? 'Bot' : 'Người'}</span>
                        <span className={`ms-src s${spin.source}`}>{SOURCE[spin.source] ?? spin.source}</span>
                        <span className="meta">
                          {at(spin.at)} · mức {stakeLabel(spin.stake)} · cược {fmt(spin.bet)}
                        </span>
                      </div>
                      <Symbols game={game.key} symbols={spin.symbols} reels={game.reels} />
                    </div>
                    <div className="ms-line-money">
                      <b className={paid > 0 ? 'up' : 'down'}>{paid > 0 ? `+${fmt(paid)}` : '0'}</b>
                      {spin.jackpotWon > 0 ? <span className="jp">💥 Hũ {fmt(spin.jackpotWon)}</span> : <span className="down">góp {fmt(spin.contributed)}</span>}
                    </div>
                  </div>
                )
              })}
            </div>
          )}
        </section>
      </div>

      <div className="toasts">
        {toasts.map((t) => (
          <div key={t.id} className={`toast ${t.kind}${t.leaving ? ' leaving' : ''}`}>
            {t.text}
          </div>
        ))}
      </div>
    </div>
  )
}
