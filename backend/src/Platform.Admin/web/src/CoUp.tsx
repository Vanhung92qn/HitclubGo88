import { useCallback, useEffect, useMemo, useRef, useState } from 'react'
import type { CSSProperties, ReactNode } from 'react'
import * as api from './api'
import './coup.css'

// Cờ Úp (gid 402), "Chỉnh cầu → Cờ Úp" (docs/THIET-KE-CO-UP.md §11.2), in the Sun Rồng version-2 style (the owner, 2026-11-08): every open
// table with its live round on the client's own board and pieces, the face-down ones shown as what they really are (Q18 — this page only,
// no frame of the client ever carries it); the arrangement orders for the next round (strong or weak for a player, the exact thirty digits
// for a table); the void of a round being played; the bias by label and the bots (Siêu cao thủ, the give percent); the business day and
// the history, each round replayed move by move. The pictures are the client's own (public/coup/SOURCES.md). No auto-lose control here:
// a round of chess has no result to set, and the auto-lose page is the one place for that dial.
const POLL_MS = 2000
const ART = '/coup/'

// Where the client's board picture puts its points (public/coup/SOURCES.md): x of file 0..8, y of row 0..9 from the top, in its 694 × 789.
const BOARD_W = 694
const BOARD_H = 789
const X0 = 50
const DX = 74.125
const Y0 = 48
const DY = 74.2

// The view's letters (CoUpAdmin) to the client's piece codes (1 Tốt … 7 Tướng, 8 face down) and their Vietnamese names.
const CODES: Record<string, number> = { P: 1, A: 2, E: 3, H: 4, C: 5, R: 6, K: 7 }
const KIND_NAMES: Record<number, string> = { 1: 'Tốt', 2: 'Sĩ', 3: 'Tượng', 4: 'Mã', 5: 'Pháo', 6: 'Xe', 7: 'Tướng' }
const KIND_SHORT: Record<number, string> = { 1: 'B', 2: 'S', 3: 'T', 4: 'M', 5: 'P', 6: 'X', 7: 'Tg' }

// The kind each starting square holds (Games.CoUp.Squares' layout, the client's XiangqiBoard), by square — 0 where nothing starts.
const LAYOUT: ReadonlyArray<number> = [
  6, 4, 3, 2, 7, 2, 3, 4, 6, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 5, 0, 0, 0, 0, 0, 5, 0, 1, 0, 1, 0, 1, 0, 1, 0, 1, 0, 0, 0, 0, 0, 0, 0, 0, 0,
  0, 0, 0, 0, 0, 0, 0, 0, 0, 1, 0, 1, 0, 1, 0, 1, 0, 1, 0, 5, 0, 0, 0, 0, 0, 5, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 6, 4, 3, 2, 7, 2, 3, 4, 6,
]
// A side's fifteen face-down starting squares in the order of an arrangement's digits (Squares.HiddenOrigins): Red's, then Black's.
const RED_HIDDEN = LAYOUT.map((k, s) => (k > 0 && k !== 7 && s < 45 ? s : -1)).filter((s) => s >= 0)
const BLACK_HIDDEN = LAYOUT.map((k, s) => (k > 0 && k !== 7 && s >= 45 ? s : -1)).filter((s) => s >= 0)
const STANDARD = [...RED_HIDDEN, ...BLACK_HIDDEN].map((s) => String(LAYOUT[s])).join('')

const PHASES: Record<number, string> = { 0: 'Chờ người', 9: 'Xác nhận', 7: 'Chuẩn bị', 1: 'Đang chơi', 5: 'Kết quả', 6: 'Chờ ván sau' }
const REASONS: Record<number, string> = { 1: 'Chiếu bí', 2: 'Hết nước', 3: 'Xin thua', 4: 'Hết giờ', 5: 'Bỏ đấu', 6: 'Hoà thoả thuận', 7: 'Hoà 60 nước' }
const LEVERS: Record<number, { name: string; cls: string }> = {
  1: { name: 'Bias', cls: 'bias' },
  2: { name: 'Mạnh', cls: 'strong' },
  3: { name: 'Yếu', cls: 'weak' },
  4: { name: 'Nguyên văn', cls: 'exact' },
  5: { name: 'Nhả', cls: 'give' },
}
const ORDER_KINDS: Record<number, string> = { 1: 'Mạnh cho', 2: 'Yếu cho', 3: 'Nguyên văn' }
const ORDER_STATUS: Record<number, string> = { 1: 'Đang chờ', 2: 'Đã áp', 3: 'Đã huỷ' }
const VOID_STATUS: Record<number, string> = { 1: 'Chờ người lái', 2: 'Đã huỷ – hoàn', 3: 'Không huỷ được' }
const SKILLS: ReadonlyArray<{ skill: number; name: string; note: string }> = [
  { skill: 1, name: 'Mới tập', note: 'nước ngẫu nhiên, hay ăn quân an toàn' },
  { skill: 2, name: 'Mốc', note: 'tìm kiếm alpha-beta, không đoán quân úp' },
  { skill: 3, name: 'Cao thủ', note: 'rút thử nhiều thế xếp, chọn nước tốt trung bình' },
  { skill: 4, name: 'Siêu cao thủ', note: 'nhìn được quân úp thật (chỉ khi đăng ký đóng)' },
]
const LABELS: Record<number, { name: string; cls: string }> = {
  1: { name: 'USER', cls: 'user' },
  2: { name: 'BOT', cls: 'bot' },
  3: { name: 'CROWD', cls: 'crowd' },
  5: { name: 'ADMIN', cls: 'admin' },
  6: { name: 'TEST', cls: 'test' },
  7: { name: 'VIP', cls: 'vip' },
}
type HistoryFilter = 'all' | 'steered' | 'given' | 'voided'
type Toast = { id: number; kind: 'ok' | 'err' | 'info'; text: string }

function fmt(n: number): string {
  return Math.round(n).toLocaleString('vi-VN')
}
function signed(n: number): string {
  const r = Math.round(n)
  return r > 0 ? `+${fmt(r)}` : r < 0 ? `−${fmt(-r)}` : '0'
}
function compact(n: number): string {
  const a = Math.abs(n)
  const sign = n < 0 ? '−' : ''
  const short = (v: number): string => v.toLocaleString('vi-VN', { maximumFractionDigits: v >= 100 ? 0 : v >= 10 ? 1 : 2 })
  if (a >= 1e9) return `${sign}${short(a / 1e9)} tỷ`
  if (a >= 1e6) return `${sign}${short(a / 1e6)} tr`
  if (a >= 1e3) return `${sign}${short(a / 1e3)} k`
  return `${sign}${fmt(a)}`
}
function netClass(n: number): string {
  return n > 0 ? 'up' : n < 0 ? 'down' : 'flat'
}
function clock(ms: number): string {
  const s = Math.max(0, Math.ceil(ms / 1000))
  return `${Math.floor(s / 60)}:${String(s % 60).padStart(2, '0')}`
}
function timeText(at: string): string {
  return new Date(at).toLocaleTimeString('vi-VN')
}
// CSS custom properties through the style object (the CSSOM: the admin CSP has no 'unsafe-inline').
function vars(values: Record<string, string | number>): CSSProperties {
  return values as CSSProperties
}
function pointStyle(square: number): CSSProperties {
  const file = square % 9
  const row = 9 - Math.floor(square / 9)
  return vars({ '--x': `${((X0 + DX * file) / BOARD_W) * 100}%`, '--y': `${((Y0 + DY * row) / BOARD_H) * 100}%` })
}

const LESS_MOTION = '(prefers-reduced-motion: reduce)'
function useReducedMotion(): boolean {
  const [reduced, setReduced] = useState(() => window.matchMedia(LESS_MOTION).matches)
  useEffect(() => {
    const m = window.matchMedia(LESS_MOTION)
    const on = (): void => setReduced(m.matches)
    m.addEventListener('change', on)
    return () => m.removeEventListener('change', on)
  }, [])
  return reduced
}

function Tag({ label }: { label: number }): ReactNode {
  const l = LABELS[label] ?? { name: `#${label}`, cls: 'user' }
  return <span className={`cu-tag ${l.cls}`}>{l.name}</span>
}
function Net({ value }: { value: number }): ReactNode {
  return <span className={`cu-net ${netClass(value)}`}>{signed(value)}</span>
}
function Title({ kicker, children, aside }: { kicker?: string; children: ReactNode; aside?: ReactNode }): ReactNode {
  return (
    <div className="cu-ptitle">
      <div>
        {kicker ? <span className="cu-kicker">{kicker}</span> : null}
        <h2>{children}</h2>
      </div>
      {aside ? <div className="cu-ptitle-aside">{aside}</div> : null}
    </div>
  )
}
function LeverChips({ levers }: { levers: number[] }): ReactNode {
  if (levers.length === 0) return <span className="cu-dim">—</span>
  return (
    <span className="cu-chips">
      {levers.map((l) => (
        <span key={l} className={`cu-lever ${LEVERS[l]?.cls ?? ''}`}>
          {LEVERS[l]?.name ?? l}
        </span>
      ))}
    </span>
  )
}

// ---------------------------------------------------------------------------------------------------------------------------------
// The board: the client's picture and pieces; a face-down piece drawn face down with what it really is on a badge (this page only).
// ---------------------------------------------------------------------------------------------------------------------------------

function Board({
  view,
  from,
  to,
  picked,
  onPick,
  compactSize,
}: {
  view: api.CoUpView
  from?: number | null
  to?: number | null
  picked?: number | null
  onPick?: (square: number) => void
  compactSize?: boolean
}): ReactNode {
  const pieces: ReactNode[] = []
  for (let square = 0; square < 90; square++) {
    const letter = view.board[square]
    if (letter === '.' || letter === undefined) {
      if (onPick) {
        pieces.push(<span key={`e${square}`} className="cu-point" style={pointStyle(square)} />)
      }
      continue
    }
    const red = letter === letter.toUpperCase()
    const code = CODES[letter.toUpperCase()] ?? 1
    const hidden = view.hidden[square] === '1'
    const cls = `cu-piece${hidden ? ' hidden' : ''}${square === to ? ' moved' : ''}${square === picked ? ' picked' : ''}${onPick && hidden ? ' pickable' : ''}`
    const title = `${red ? 'Đỏ' : 'Đen'} ${KIND_NAMES[code]}${hidden ? ' (đang úp)' : ''}`
    const body = (
      <>
        <img src={`${ART}${red ? 'r' : 'b'}${hidden ? 8 : code}.png`} alt="" draggable={false} />
        {hidden ? <b className={`cu-truth ${red ? 'red' : 'black'}`}>{KIND_SHORT[code]}</b> : null}
      </>
    )
    pieces.push(
      onPick && hidden ? (
        <button key={square} type="button" className={cls} style={pointStyle(square)} title={title} aria-label={title} onClick={() => onPick(square)}>
          {body}
        </button>
      ) : (
        <span key={square} className={cls} style={pointStyle(square)} title={title}>
          {body}
        </span>
      ),
    )
  }
  return (
    <div className={`cu-board${compactSize ? ' small' : ''}`}>
      <img className="cu-board-img" src={`${ART}board.png`} alt="Bàn cờ" draggable={false} />
      {from !== null && from !== undefined ? <span className="cu-mark from" style={pointStyle(from)} aria-hidden="true" /> : null}
      {to !== null && to !== undefined ? <span className="cu-mark to" style={pointStyle(to)} aria-hidden="true" /> : null}
      {pieces}
      {view.inCheck ? <span className="cu-check">Chiếu!</span> : null}
    </div>
  )
}

function Captures({ view }: { view: api.CoUpView }): ReactNode {
  const by = (side: number): api.CoUpCapture[] => view.captures.filter((c) => c.by === side)
  return (
    <div className="cu-captures">
      {[1, 2].map((side) => (
        <div key={side} className="cu-captures-row">
          <span className="cu-dim">{side === 1 ? 'Đỏ ăn' : 'Đen ăn'}</span>
          {by(side).length === 0 ? <span className="cu-dim">—</span> : null}
          {by(side).map((c) => (
            <span key={c.ply} className={`cu-taken${c.hidden ? ' was-hidden' : ''}`} title={`${KIND_NAMES[c.kind]}${c.hidden ? ' (ăn lúc còn úp)' : ''} · nước ${c.ply}`}>
              <img src={`${ART}${side === 1 ? 'b' : 'r'}${c.kind}.png`} alt={KIND_NAMES[c.kind]} />
            </span>
          ))}
        </div>
      ))}
    </div>
  )
}

// How much stronger Red's arrangement starts than Black's (ArrangementLevers: how early each square's piece moves × what it is).
function EdgeBar({ edges }: { edges: api.CoUpEdges }): ReactNode {
  const total = Math.max(1, edges.red + edges.black)
  const red = edges.red / total
  return (
    <div className="cu-edge" title="Sức thế xếp: Σ độ đi sớm của ô gốc × giá trị quân thật (như cần gạt bias / mạnh / yếu đo)">
      <div className="cu-edge-text">
        <span>Sức thế xếp</span>
        <b className={netClass(edges.redEdge)}>Đỏ {signed(edges.redEdge / 1000)}k</b>
      </div>
      <div className="cu-edge-track">
        <i className="red" style={vars({ '--w': `${red * 100}%` })} />
      </div>
    </div>
  )
}

// ---------------------------------------------------------------------------------------------------------------------------------
// The arrangement editor: the opening as the order would make it; two face-down squares of a side clicked in turn swap their pieces.
// ---------------------------------------------------------------------------------------------------------------------------------

function arrangementView(digits: string): api.CoUpView {
  const board = new Array<string>(90).fill('.')
  const hidden = new Array<string>(90).fill('0')
  const letter = (code: number): string => Object.keys(CODES).find((k) => CODES[k] === code) ?? 'P'
  ;[...RED_HIDDEN, ...BLACK_HIDDEN].forEach((square, i) => {
    const red = i < 15
    const l = letter(Number(digits[i]))
    board[square] = red ? l : l.toLowerCase()
    hidden[square] = '1'
  })
  board[4] = 'K'
  board[85] = 'k'
  return { board: board.join(''), hidden: hidden.join(''), toMove: 1, inCheck: false, captures: [] }
}

function shuffled(digits: string): string {
  const side = (part: string): string => {
    const a = part.split('')
    for (let i = a.length - 1; i > 0; i--) {
      const j = Math.floor(Math.random() * (i + 1))
      ;[a[i], a[j]] = [a[j], a[i]]
    }
    return a.join('')
  }
  return side(digits.slice(0, 15)) + side(digits.slice(15))
}

function validArrangement(digits: string): boolean {
  if (!/^[1-6]{30}$/.test(digits)) return false
  const wanted: Record<string, number> = { '1': 5, '2': 2, '3': 2, '4': 2, '5': 2, '6': 2 }
  return [digits.slice(0, 15), digits.slice(15)].every((part) => Object.keys(wanted).every((k) => part.split(k).length - 1 === wanted[k]))
}

function OrderForm({
  table,
  busy,
  onOrder,
  onClose,
}: {
  table: api.CoUpTableRow
  busy: boolean
  onOrder: (order: { kind: number; playerId: number | null; tableId: number | null; arrangement: string | null; note: string | null }) => void
  onClose: () => void
}): ReactNode {
  const [kind, setKind] = useState(1)
  const [player, setPlayer] = useState<number | null>(table.seats[0]?.playerId ?? null)
  const [digits, setDigits] = useState(STANDARD)
  const [picked, setPicked] = useState<number | null>(null)
  const [note, setNote] = useState('')
  const valid = validArrangement(digits)
  const order = [...RED_HIDDEN, ...BLACK_HIDDEN]

  function pick(square: number): void {
    if (picked === null) {
      setPicked(square)
      return
    }
    const a = order.indexOf(picked)
    const b = order.indexOf(square)
    if (a >= 0 && b >= 0 && a !== b && a < 15 === b < 15) {
      const d = digits.split('')
      ;[d[a], d[b]] = [d[b], d[a]]
      setDigits(d.join(''))
    }
    setPicked(null)
  }

  return (
    <div className="cu-order">
      <div className="cu-seg" role="radiogroup" aria-label="Loại lệnh">
        {[1, 2, 3].map((k) => (
          <button key={k} type="button" role="radio" aria-checked={kind === k} className={kind === k ? 'on' : ''} onClick={() => setKind(k)}>
            {k === 3 ? 'Nguyên văn (cả bàn)' : ORDER_KINDS[k]}
          </button>
        ))}
      </div>
      {kind !== 3 ? (
        <div className="cu-order-row">
          <span className="cu-dim">Ván kế của người:</span>
          {table.seats.map((s) => (
            <button key={s.playerId} type="button" className={`cu-pill${player === s.playerId ? ' on' : ''}`} onClick={() => setPlayer(s.playerId)}>
              {s.name} <Tag label={s.label} />
            </button>
          ))}
          <p className="cu-hint">
            Lúc ván kế của người này mở (ở bàn nào cũng được), server rút 64 thế xếp và giữ thế {kind === 1 ? 'mạnh' : 'yếu'} nhất cho bên của họ. Không có
            "thắng chắc" — vẫn là cờ.
          </p>
        </div>
      ) : (
        <div className="cu-order-row">
          <p className="cu-hint">
            Ván kế của <b>bàn #{table.id}</b> mở với đúng thế xếp này. Bấm hai quân úp cùng màu để đổi chỗ; chữ trên quân là loại thật.
          </p>
          <Board view={arrangementView(digits)} picked={picked} onPick={pick} compactSize />
          <div className="cu-order-row">
            <button type="button" className="btn sm" onClick={() => setDigits(STANDARD)}>
              Như cờ tướng
            </button>
            <button type="button" className="btn sm" onClick={() => setDigits(shuffled(digits))}>
              Xáo ngẫu nhiên
            </button>
            <input className="cu-digits" value={digits} maxLength={30} spellCheck={false} aria-label="30 chữ số thế xếp" onChange={(e) => setDigits(e.target.value.trim())} />
            {valid ? null : <span className="cu-bad">Mỗi bên phải đủ 5 Tốt và 2 mỗi loại khác</span>}
          </div>
        </div>
      )}
      <div className="cu-order-row">
        <input className="cu-note" value={note} maxLength={500} placeholder="Ghi chú (không bắt buộc)" onChange={(e) => setNote(e.target.value)} />
        <button
          type="button"
          className="btn primary sm"
          disabled={busy || (kind === 3 ? !valid : player === null)}
          onClick={() =>
            onOrder({
              kind,
              playerId: kind === 3 ? null : player,
              tableId: kind === 3 ? table.id : null,
              arrangement: kind === 3 ? digits : null,
              note: note.trim() === '' ? null : note.trim(),
            })
          }
        >
          Đặt lệnh
        </button>
        <button type="button" className="btn sm" onClick={onClose}>
          Đóng
        </button>
      </div>
    </div>
  )
}

// ---------------------------------------------------------------------------------------------------------------------------------
// A table on the stage: its board, players, clocks, the levers of its round and its last moves.
// ---------------------------------------------------------------------------------------------------------------------------------

function Stage({
  table,
  serverNow,
  busy,
  orders,
  onOrder,
  onVoid,
  onRound,
}: {
  table: api.CoUpTableRow
  serverNow: number
  busy: boolean
  orders: api.CoUpOrderRow[]
  onOrder: (order: { kind: number; playerId: number | null; tableId: number | null; arrangement: string | null; note: string | null }) => void
  onVoid: (round: api.CoUpRoundBody) => void
  onRound: (id: number) => void
}): ReactNode {
  const [ordering, setOrdering] = useState(false)
  const round = table.round
  const last = round?.lines && round.lines.length > 0 ? round.lines[round.lines.length - 1] : null
  const pending = orders.filter(
    (o) => o.status === 1 && (o.tableId === table.id || table.seats.some((s) => s.playerId === o.playerId)),
  )
  const sideOf = (playerId: number): string => (round ? (round.redPlayer === playerId ? 'Đỏ' : 'Đen') : '')
  const running = round?.status === 1 && table.phase === 1
  const elapsed = running ? Math.max(0, serverNow - new Date(round.turnAt).getTime()) : 0

  return (
    <section className="cu-stage reveal d1">
      <div className="cu-stage-board">
        {round ? <Board view={round.view} from={last?.from} to={last?.to} /> : <EmptyBoard phase={table.phase} />}
        {round ? <Captures view={round.view} /> : null}
      </div>
      <div className="cu-stage-info">
        <div className="cu-stage-top">
          <span className="cu-gn">{round ? `#${round.gn}` : `Bàn #${table.id}`}</span>
          <span className={`cu-phase p${table.phase}`}>{PHASES[table.phase] ?? table.phase}</span>
          <span className="cu-dim">
            {compact(table.stake)} · {table.minutes}' · {table.kind === 2 ? `bàn riêng ${table.code ?? ''}` : 'bàn thường'}
          </span>
        </div>

        <div className="cu-seats">
          {table.seats.map((s) => {
            const red = round ? round.redPlayer === s.playerId : false
            const toMove = round && round.status === 1 && ((round.view.toMove === 1) === red)
            const bank = round ? (red ? round.redBankMs : round.blackBankMs) : 0
            return (
              <div key={s.playerId} className={`cu-seat${round ? (red ? ' red' : ' black') : ''}${toMove ? ' turn' : ''}`}>
                <div className="cu-seat-name">
                  <b>{s.name}</b> <Tag label={s.label} />
                  {round ? <span className="cu-side">{sideOf(s.playerId)}</span> : null}
                </div>
                <div className="cu-seat-meta">
                  <span>Ví {compact(s.wallet)}</span>
                  {round ? <span>Quỹ giờ {clock(bank - (toMove ? Math.max(0, elapsed - round.turnMs) * round.speedRate : 0))}</span> : null}
                  {toMove ? <span className="cu-turn">Lượt {clock(Math.max(0, round.turnMs - elapsed))}</span> : null}
                </div>
              </div>
            )
          })}
          {table.seats.length < 2 ? <div className="cu-seat empty">Chờ đối thủ…</div> : null}
        </div>

        {round ? (
          <>
            <div className="cu-kpis">
              <div>
                <span>Nước</span>
                <b>{round.ply}</b>
              </div>
              <div>
                <span>Ký quỹ</span>
                <b>{compact(20 * round.stake)}</b>
              </div>
              <div>
                <span>Cần gạt ván này</span>
                <b>
                  <LeverChips levers={round.rigging.map((r) => r.lever)} />
                </b>
              </div>
            </div>
            <EdgeBar edges={round.edges} />
            <ol className="cu-lines">
              {(round.lines ?? []).map((l) => (
                <li key={l.ply} className={l.side === 1 ? 'red' : 'black'}>
                  <span className="cu-dim">{l.ply}.</span> <b>{l.notation}</b> <span className="cu-dim">{(l.spentMs / 1000).toFixed(1)}s</span>
                </li>
              ))}
            </ol>
          </>
        ) : null}

        {pending.map((o) => (
          <div key={o.id} className={`cu-pending k${o.kind}`}>
            <span className="cu-pending-stripes" aria-hidden="true" />
            <div>
              <b>
                Lệnh chờ: {ORDER_KINDS[o.kind]} {o.kind === 3 ? `bàn #${o.tableId}` : o.name}
              </b>
              <span>áp lúc ván kế mở · {o.createdBy}</span>
            </div>
          </div>
        ))}

        <div className="cu-actions">
          <button type="button" className="btn primary sm" disabled={busy} onClick={() => setOrdering((x) => !x)}>
            Đặt thế xếp ván kế
          </button>
          {round && (round.status === 1 || round.status === 2) ? (
            <button type="button" className="btn danger sm" disabled={busy} onClick={() => onVoid(round)}>
              Huỷ – hoàn ván
            </button>
          ) : null}
          {round ? (
            <button type="button" className="btn sm" onClick={() => onRound(round.id)}>
              Xem từng nước
            </button>
          ) : null}
        </div>
        {ordering ? (
          <OrderForm
            table={table}
            busy={busy}
            onOrder={(o) => {
              onOrder(o)
              setOrdering(false)
            }}
            onClose={() => setOrdering(false)}
          />
        ) : null}
      </div>
    </section>
  )
}

function EmptyBoard({ phase }: { phase: number }): ReactNode {
  return (
    <div className="cu-board empty">
      <img className="cu-board-img" src={`${ART}board.png`} alt="Bàn cờ" draggable={false} />
      <span className="cu-board-wait">{PHASES[phase] ?? 'Chờ'}</span>
    </div>
  )
}

// ---------------------------------------------------------------------------------------------------------------------------------
// One round replayed move by move.
// ---------------------------------------------------------------------------------------------------------------------------------

function RoundDrawer({ id, onClose, onExpired }: { id: number; onClose: () => void; onExpired: () => void }): ReactNode {
  const [round, setRound] = useState<api.CoUpRoundBody | null>(null)
  const [failed, setFailed] = useState(false)
  const [step, setStep] = useState(0)
  const [playing, setPlaying] = useState(false)
  const reduced = useReducedMotion()

  useEffect(() => {
    let alive = true
    void api.getCoUpRound(id).then((r) => {
      if (!alive) return
      if (r.ok) {
        setRound(r.value)
        setStep(r.value.steps?.length ?? 0)
      } else if (r.status === 401) onExpired()
      else setFailed(true)
    })
    return () => {
      alive = false
    }
  }, [id, onExpired])

  const steps = round?.steps ?? []
  useEffect(() => {
    if (!playing) return
    if (step >= steps.length) {
      setPlaying(false)
      return
    }
    const h = window.setTimeout(() => setStep((s) => s + 1), reduced ? 300 : 900)
    return () => window.clearTimeout(h)
  }, [playing, step, steps.length, reduced])

  useEffect(() => {
    const onKey = (e: KeyboardEvent): void => {
      if (e.key === 'Escape') onClose()
      if (e.key === 'ArrowRight') setStep((s) => Math.min(steps.length, s + 1))
      if (e.key === 'ArrowLeft') setStep((s) => Math.max(0, s - 1))
    }
    window.addEventListener('keydown', onKey)
    return () => window.removeEventListener('keydown', onKey)
  }, [onClose, steps.length])

  const shown = step === 0 ? round?.opening : steps[step - 1]?.view
  const line = step > 0 ? steps[step - 1] : null

  return (
    <div className="cu-drawer-back" role="presentation" onClick={onClose}>
      <aside className="cu-drawer" role="dialog" aria-modal="true" aria-label={`Ván ${round?.gn ?? ''}`} onClick={(e) => e.stopPropagation()}>
        <div className="cu-drawer-head">
          <div>
            <span className="cu-kicker">Xem lại ván</span>
            <h2>#{round?.gn ?? '…'}</h2>
          </div>
          <button type="button" className="btn sm" onClick={onClose}>
            Đóng
          </button>
        </div>
        {failed ? <p className="cu-empty">Không đọc được ván này.</p> : null}
        {round && shown ? (
          <>
            <div className="cu-drawer-who">
              <span className="red">
                Đỏ: <b>{round.redName}</b> <Tag label={round.redLabel} />
              </span>
              <span className="black">
                Đen: <b>{round.blackName}</b> <Tag label={round.blackLabel} />
              </span>
            </div>
            <div className="cu-drawer-result">
              {round.status === 4 ? (
                <span className="cu-badge void">Đã huỷ – hoàn</span>
              ) : round.winner ? (
                <span className={`cu-badge ${round.winner === 1 ? 'red' : 'black'}`}>{round.winner === 1 ? 'Đỏ' : 'Đen'} thắng</span>
              ) : round.reason ? (
                <span className="cu-badge draw">Hoà</span>
              ) : (
                <span className="cu-badge live">Đang chơi</span>
              )}
              {round.reason ? <span>{REASONS[round.reason] ?? round.reason}</span> : null}
              {round.amount !== null && round.amount > 0 ? (
                <span>
                  {compact(round.amount)} · phế {compact(round.rake ?? 0)}
                </span>
              ) : null}
              <LeverChips levers={round.rigging.map((r) => r.lever)} />
            </div>
            <EdgeBar edges={round.edges} />
            <Board view={shown} from={line?.from} to={line?.to} />
            <Captures view={shown} />
            <div className="cu-replay">
              <button type="button" className="btn sm" disabled={step === 0} onClick={() => setStep(0)} aria-label="Về đầu">
                ⏮
              </button>
              <button type="button" className="btn sm" disabled={step === 0} onClick={() => setStep((s) => s - 1)} aria-label="Lùi">
                ◀
              </button>
              <button type="button" className="btn primary sm" disabled={steps.length === 0} onClick={() => (step >= steps.length ? (setStep(0), setPlaying(true)) : setPlaying((p) => !p))}>
                {playing ? 'Dừng' : 'Chạy'}
              </button>
              <button type="button" className="btn sm" disabled={step >= steps.length} onClick={() => setStep((s) => s + 1)} aria-label="Tiến">
                ▶
              </button>
              <input type="range" min={0} max={steps.length} value={step} onChange={(e) => setStep(Number(e.target.value))} aria-label="Nước" />
              <span className="cu-dim">
                {step}/{steps.length}
              </span>
            </div>
            <ol className="cu-lines all">
              {steps.map((s, i) => (
                <li key={s.ply} className={`${s.side === 1 ? 'red' : 'black'}${i + 1 === step ? ' on' : ''}`}>
                  <button type="button" className="cu-link" onClick={() => setStep(i + 1)}>
                    {s.ply}. {s.notation}
                  </button>
                </li>
              ))}
            </ol>
          </>
        ) : null}
      </aside>
    </div>
  )
}

// ---------------------------------------------------------------------------------------------------------------------------------
// The levers: the bias by label and the bots.
// ---------------------------------------------------------------------------------------------------------------------------------

function BiasCard({ bias, busy, onSave }: { bias: api.CoUpBias | null; busy: boolean; onSave: (b: api.CoUpBiasInput) => void }): ReactNode {
  const [draft, setDraft] = useState<api.CoUpBiasInput | null>(null)
  const value: api.CoUpBiasInput = draft ?? (bias ? { ...bias } : { biasPercent: 0, rankTest: 3, rankBot: 2, rankVip: 0, rankOther: 0 })
  const set = (k: keyof api.CoUpBiasInput, v: number): void => setDraft({ ...value, [k]: v })
  return (
    <section className="cu-card reveal d2">
      <Title kicker="Thế xếp lúc mở ván" aside={bias ? <span className="cu-dim">{bias.updatedBy}</span> : null}>
        Bias theo nhãn
      </Title>
      <label className="cu-slider">
        <span>
          Áp ở <b>{value.biasPercent}%</b> số ván hai người khác hạng
        </span>
        <input type="range" min={0} max={100} value={value.biasPercent} onChange={(e) => set('biasPercent', Number(e.target.value))} />
      </label>
      <div className="cu-ranks">
        {(
          [
            ['rankTest', 'TEST'],
            ['rankBot', 'BOT'],
            ['rankVip', 'VIP'],
            ['rankOther', 'Còn lại'],
          ] as const
        ).map(([k, name]) => (
          <label key={k}>
            <span>{name}</span>
            <select value={value[k]} onChange={(e) => set(k, Number(e.target.value))}>
              {[0, 1, 2, 3, 4].map((r) => (
                <option key={r} value={r}>
                  hạng {r}
                </option>
              ))}
            </select>
          </label>
        ))}
      </div>
      <p className="cu-hint">Bên hạng cao hơn được thế mạnh nhất trong 64 thế rút. Hai bên cùng hạng thì không bias.</p>
      <button type="button" className="btn primary sm" disabled={busy || draft === null} onClick={() => (onSave(value), setDraft(null))}>
        Lưu bias
      </button>
    </section>
  )
}

function BotsCard({ bots, busy, onSave }: { bots: api.CoUpBots | null; busy: boolean; onSave: (b: api.CoUpBotsInput) => void }): ReactNode {
  const [draft, setDraft] = useState<api.CoUpBotsInput | null>(null)
  const base: api.CoUpBotsInput = bots
    ? { ...bots }
    : { enabled: false, skill: 2, joinMinMs: 3000, joinMaxMs: 10000, roundsMin: 1, roundsMax: 5, rematchPercent: 70, stakeMax: null, givePercent: 0 }
  const value = draft ?? base
  const set = <K extends keyof api.CoUpBotsInput>(k: K, v: api.CoUpBotsInput[K]): void => setDraft({ ...value, [k]: v })
  return (
    <section className="cu-card reveal d2">
      <Title kicker="Bot ngồi vào bàn người chờ" aside={<span className={`cu-badge ${value.enabled ? 'live' : 'off'}`}>{value.enabled ? 'Đang bật' : 'Đang tắt'}</span>}>
        Bot Cờ Úp
      </Title>
      <label className="cu-switch">
        <input type="checkbox" checked={value.enabled} onChange={(e) => set('enabled', e.target.checked)} /> Bật bot
      </label>
      <div className="cu-skills" role="radiogroup" aria-label="Sức chơi">
        {SKILLS.map((s) => (
          <button key={s.skill} type="button" role="radio" aria-checked={value.skill === s.skill} className={`cu-skill${value.skill === s.skill ? ' on' : ''}${s.skill === 4 ? ' super' : ''}`} onClick={() => set('skill', s.skill)}>
            <b>{s.name}</b>
            <span>{s.note}</span>
          </button>
        ))}
      </div>
      <label className="cu-slider">
        <span>
          Nhả <b>{value.givePercent}%</b> số ván bot – người (bot chơi để thua, nước vẫn tự nhiên)
        </span>
        <input type="range" min={0} max={100} value={value.givePercent} onChange={(e) => set('givePercent', Number(e.target.value))} />
      </label>
      <div className="cu-grid">
        <label>
          <span>Vào bàn sau (s)</span>
          <span className="cu-pair">
            <input type="number" min={0} max={600} value={value.joinMinMs / 1000} onChange={(e) => set('joinMinMs', Math.round(Number(e.target.value) * 1000))} />
            <input type="number" min={0} max={600} value={value.joinMaxMs / 1000} onChange={(e) => set('joinMaxMs', Math.round(Number(e.target.value) * 1000))} />
          </span>
        </label>
        <label>
          <span>Số ván rồi rời</span>
          <span className="cu-pair">
            <input type="number" min={1} max={100} value={value.roundsMin} onChange={(e) => set('roundsMin', Number(e.target.value))} />
            <input type="number" min={1} max={100} value={value.roundsMax} onChange={(e) => set('roundsMax', Number(e.target.value))} />
          </span>
        </label>
        <label>
          <span>Tái đấu (%)</span>
          <input type="number" min={0} max={100} value={value.rematchPercent} onChange={(e) => set('rematchPercent', Number(e.target.value))} />
        </label>
        <label>
          <span>Trần mức cược</span>
          <input
            type="number"
            min={1000}
            placeholder="không giới hạn"
            value={value.stakeMax ?? ''}
            onChange={(e) => set('stakeMax', e.target.value === '' ? null : Number(e.target.value))}
          />
        </label>
      </div>
      <button type="button" className="btn primary sm" disabled={busy || draft === null} onClick={() => (onSave(value), setDraft(null))}>
        Lưu cài đặt bot
      </button>
    </section>
  )
}

// ---------------------------------------------------------------------------------------------------------------------------------
// The page.
// ---------------------------------------------------------------------------------------------------------------------------------

export default function CoUp({ onExpired }: { onExpired: () => void }): ReactNode {
  const [board, setBoard] = useState<api.CoUpBoard | null>(null)
  const [denied, setDenied] = useState(false)
  const [stale, setStale] = useState(false)
  const [skew, setSkew] = useState(0)
  const [now, setNow] = useState(() => Date.now())
  const [busy, setBusy] = useState(false)
  const [reload, setReload] = useState(0)
  const [toasts, setToasts] = useState<Toast[]>([])
  const [selected, setSelected] = useState<number | null>(null)
  const [drawer, setDrawer] = useState<number | null>(null)
  const [filter, setFilter] = useState<HistoryFilter>('all')
  const toastId = useRef(0)
  const reduced = useReducedMotion()

  useEffect(() => {
    let alive = true
    async function tick(): Promise<void> {
      const sent = Date.now()
      const t = await api.getCoUpTable()
      if (!alive) return
      if (t.ok) {
        setBoard(t.value)
        setStale(false)
        setSkew(new Date(t.value.now).getTime() - (sent + Date.now()) / 2)
      } else if (t.status === 401) onExpired()
      else if (t.status === 403) setDenied(true)
      else setStale(true)
    }
    void tick()
    const h = window.setInterval(() => void tick(), POLL_MS)
    return () => {
      alive = false
      window.clearInterval(h)
    }
  }, [reload, onExpired])

  useEffect(() => {
    const h = window.setInterval(() => setNow(Date.now()), 500)
    return () => window.clearInterval(h)
  }, [])

  function toast(kind: Toast['kind'], text: string): void {
    const id = (toastId.current += 1)
    setToasts((list) => [...list, { id, kind, text }])
    window.setTimeout(() => setToasts((list) => list.filter((t) => t.id !== id)), 5500)
  }

  function refused(r: { error: string; status: number }, what: string): void {
    if (r.status === 401) onExpired()
    else if (r.error === 'disabled') toast('err', `${what}: chỉ được khi đăng ký đóng.`)
    else if (r.error === 'forbidden') toast('err', 'Cần quyền Super Admin.')
    else if (r.error === 'out_of_bounds') toast('err', `${what}: giá trị ngoài giới hạn.`)
    else if (r.error === 'not_found') toast('err', `${what}: không có người / bàn này.`)
    else if (r.error === 'not_live') toast('err', 'Ván không còn đang chơi.')
    else toast('err', `${what}: không được (${r.error}).`)
  }

  async function order(o: { kind: number; playerId: number | null; tableId: number | null; arrangement: string | null; note: string | null }): Promise<void> {
    setBusy(true)
    const r = await api.setCoUpOrder(o)
    setBusy(false)
    if (r.ok) {
      toast('ok', `Đã đặt lệnh ${ORDER_KINDS[o.kind]}${o.kind === 3 ? ` cho bàn #${o.tableId}` : ''}: áp lúc ván kế mở.`)
      setReload((x) => x + 1)
    } else refused(r, 'Đặt lệnh')
  }

  async function cancel(id: number): Promise<void> {
    setBusy(true)
    const r = await api.cancelCoUpOrder(id)
    setBusy(false)
    if (r.ok) {
      toast('info', r.value ? 'Đã huỷ lệnh.' : 'Lệnh không còn chờ.')
      setReload((x) => x + 1)
    } else refused(r, 'Huỷ lệnh')
  }

  async function voidRound(round: api.CoUpRoundBody): Promise<void> {
    if (!window.confirm(`Huỷ ván #${round.gn} và hoàn cho mỗi người ${fmt(10 * round.stake)}? Ván dừng ngay, không ai thắng.`)) return
    setBusy(true)
    const r = await api.voidCoUpRound(round.id, null)
    setBusy(false)
    if (r.ok) {
      toast('ok', `Đã xin huỷ – hoàn ván #${round.gn}: người lái thực hiện trong vài trăm mili giây.`)
      setReload((x) => x + 1)
    } else refused(r, 'Huỷ – hoàn')
  }

  async function saveBias(b: api.CoUpBiasInput): Promise<void> {
    setBusy(true)
    const r = await api.setCoUpBias(b)
    setBusy(false)
    if (r.ok) {
      toast('ok', `Đã lưu bias ${b.biasPercent}%.`)
      setReload((x) => x + 1)
    } else refused(r, 'Lưu bias')
  }

  async function saveBots(b: api.CoUpBotsInput): Promise<void> {
    setBusy(true)
    const r = await api.setCoUpBots(b)
    setBusy(false)
    if (r.ok) {
      toast('ok', `Đã lưu cài đặt bot (${SKILLS.find((s) => s.skill === b.skill)?.name}, nhả ${b.givePercent}%).`)
      setReload((x) => x + 1)
    } else refused(r, 'Lưu bot')
  }

  const closeDrawer = useCallback(() => setDrawer(null), [])
  const tables = useMemo(() => board?.tables ?? [], [board])
  const current = tables.find((t) => t.id === selected) ?? tables.find((t) => t.round) ?? tables[0] ?? null
  const history = board?.history ?? []
  const shownHistory = history.filter((h) =>
    filter === 'all' ? true : filter === 'steered' ? h.levers.some((l) => l <= 4) : filter === 'given' ? h.levers.includes(5) : h.status === 4,
  )
  const day = board?.day ?? null
  const serverNow = now + skew

  if (denied) {
    return (
      <div className="card card-pad" role="alert">
        Trang này cần quyền Super Admin.
      </div>
    )
  }

  return (
    <div className={`cu${reduced ? ' calm' : ''}`}>
      <div className="cu-head">
        <div>
          <h1 className="page-title reveal">Cờ Úp · Chỉnh cầu</h1>
          <p className="page-sub reveal d1">
            Quân úp hiện <b>loại thật</b> (chỉ trang này thấy). Lệnh thế xếp áp lúc <b>ván kế mở</b>; huỷ – hoàn trả mỗi người đủ 10 lần tiền bàn. Cần gạt
            chỉ chạy khi đăng ký đóng.
          </p>
        </div>
        <div className={`cu-live${stale ? ' stale' : ''}`} role="status">
          <i aria-hidden="true" />
          {stale ? 'Mất kết nối, đang thử lại' : 'Trực tiếp'}
          <span className="cu-dim"> · {new Date(serverNow).toLocaleTimeString('vi-VN')}</span>
          {board && !board.open ? <span className="cu-badge off">Game đang đóng</span> : null}
        </div>
      </div>

      <div className="cu-tables reveal d1" role="tablist" aria-label="Bàn đang mở">
        {tables.length === 0 ? <span className="cu-empty">Chưa có bàn nào mở.</span> : null}
        {tables.map((t) => (
          <button
            key={t.id}
            type="button"
            role="tab"
            aria-selected={current?.id === t.id}
            className={`cu-tablecard${current?.id === t.id ? ' on' : ''}${t.round ? ' live' : ''}`}
            onClick={() => setSelected(t.id)}
          >
            <span className="cu-tablecard-top">
              <b>{t.round ? `#${t.round.gn}` : `Bàn ${t.id}`}</b>
              <span className={`cu-phase p${t.phase}`}>{PHASES[t.phase] ?? t.phase}</span>
            </span>
            <span className="cu-dim">
              {compact(t.stake)} · {t.minutes}'{t.round ? ` · nước ${t.round.ply}` : ''}
            </span>
            <span className="cu-tablecard-who">
              {t.seats.map((s) => (
                <span key={s.playerId}>
                  {s.name} <Tag label={s.label} />
                </span>
              ))}
            </span>
          </button>
        ))}
      </div>

      {current ? (
        <Stage
          key={current.id}
          table={current}
          serverNow={serverNow}
          busy={busy}
          orders={board?.orders ?? []}
          onOrder={(o) => void order(o)}
          onVoid={(r) => void voidRound(r)}
          onRound={setDrawer}
        />
      ) : null}

      <div className="cu-two">
        <BiasCard bias={board?.bias ?? null} busy={busy} onSave={(b) => void saveBias(b)} />
        <BotsCard bots={board?.bots ?? null} busy={busy} onSave={(b) => void saveBots(b)} />
      </div>

      <section className="cu-card reveal d2">
        <Title kicker="Thế xếp ván kế" aside={<span className="cu-dim">30 lệnh gần nhất, lệnh chờ trước</span>}>
          Lệnh
        </Title>
        {(board?.orders ?? []).length === 0 ? <p className="cu-empty">Chưa có lệnh nào.</p> : null}
        <div className="cu-tablewrap">
          <table className="cu-table">
            <tbody>
              {(board?.orders ?? []).map((o) => (
                <tr key={o.id} className={o.status === 1 ? 'pending' : ''}>
                  <td>
                    <span className={`cu-lever ${LEVERS[o.kind + 1]?.cls ?? ''}`}>{ORDER_KINDS[o.kind]}</span>
                  </td>
                  <td>{o.kind === 3 ? `bàn #${o.tableId}` : o.name}</td>
                  <td>
                    <span className={`cu-status s${o.status}`}>{ORDER_STATUS[o.status]}</span>
                    {o.gn ? (
                      <span className="cu-dim">
                        {' '}
                        ván #{o.gn}
                        {o.side && o.winner ? (o.winner === o.side ? ' · thắng' : ' · thua') : o.roundStatus === 3 ? ' · hoà' : ''}
                      </span>
                    ) : null}
                  </td>
                  <td className="cu-dim">
                    {o.createdBy} · {timeText(o.createdAt)}
                    {o.note ? ` · ${o.note}` : ''}
                  </td>
                  <td className="num">
                    {o.status === 1 ? (
                      <button type="button" className="btn sm" disabled={busy} onClick={() => void cancel(o.id)}>
                        Huỷ
                      </button>
                    ) : null}
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
        {(board?.voids ?? []).length > 0 ? (
          <>
            <h3 className="cu-h3">Huỷ – hoàn</h3>
            <ul className="cu-voids">
              {(board?.voids ?? []).map((v) => (
                <li key={v.id}>
                  <span className={`cu-status v${v.status}`}>{VOID_STATUS[v.status]}</span> ván id {v.roundId} · {v.createdBy} · {timeText(v.createdAt)}
                  {v.reason ? <span className="cu-dim"> · {v.reason === 'settled before the void' ? 'ván đã quyết toán trước' : v.reason}</span> : null}
                </li>
              ))}
            </ul>
          </>
        ) : null}
      </section>

      <section className="cu-card reveal d3">
        <Title kicker="Từ 00:00 hôm nay" aside={<span className="cu-dim">{board ? `từ ${new Date(board.since).toLocaleString('vi-VN')}` : ''}</span>}>
          Ngày nghiệp vụ
        </Title>
        <div className="cu-kpis wide">
          <div>
            <span>Ván</span>
            <b>{day?.rounds ?? 0}</b>
          </div>
          <div>
            <span>Thắng · hoà · huỷ</span>
            <b>
              {day?.wins ?? 0} · {day?.draws ?? 0} · {day?.voided ?? 0}
            </b>
          </div>
          <div>
            <span>Phế nhà cái</span>
            <b className="cu-gold">{compact(day?.rake ?? 0)}</b>
          </div>
          <div>
            <span>Ròng của người</span>
            <b>
              <Net value={day?.peopleNet ?? 0} />
            </b>
          </div>
          <div>
            <span>Ròng của bot</span>
            <b>
              <Net value={day?.botsNet ?? 0} />
            </b>
          </div>
          <div>
            <span>Can thiệp · nhả</span>
            <b>
              {day?.steered ?? 0} · {day?.given ?? 0}
            </b>
          </div>
        </div>
        {(board?.players ?? []).length > 0 ? (
          <div className="cu-tablewrap">
            <table className="cu-table">
              <thead>
                <tr>
                  <th>Người chơi</th>
                  <th className="num">Ván</th>
                  <th className="num">Thắng · thua · hoà</th>
                  <th className="num">Phế</th>
                  <th className="num">Ròng</th>
                </tr>
              </thead>
              <tbody>
                {(board?.players ?? []).map((p) => (
                  <tr key={p.playerId}>
                    <td>
                      {p.name} <Tag label={p.label} />
                    </td>
                    <td className="num">{p.rounds}</td>
                    <td className="num">
                      {p.won} · {p.lost} · {p.drawn}
                    </td>
                    <td className="num">{fmt(p.rake)}</td>
                    <td className="num">
                      <Net value={p.net} />
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        ) : null}
      </section>

      <section className="cu-card reveal d3">
        <Title
          kicker="60 ván gần nhất"
          aside={
            <span className="cu-seg" role="radiogroup" aria-label="Lọc">
              {(
                [
                  ['all', 'Tất cả'],
                  ['steered', 'Can thiệp'],
                  ['given', 'Nhả'],
                  ['voided', 'Huỷ'],
                ] as const
              ).map(([f, name]) => (
                <button key={f} type="button" role="radio" aria-checked={filter === f} className={filter === f ? 'on' : ''} onClick={() => setFilter(f)}>
                  {name}
                </button>
              ))}
            </span>
          }
        >
          Lịch sử ván
        </Title>
        {shownHistory.length === 0 ? <p className="cu-empty">Không có ván nào.</p> : null}
        <div className="cu-tablewrap">
          <table className="cu-table">
            <tbody>
              {shownHistory.map((h) => (
                <tr key={h.id} className="click" onClick={() => setDrawer(h.id)}>
                  <td>
                    <button type="button" className="cu-link" onClick={() => setDrawer(h.id)}>
                      #{h.gn}
                    </button>
                    <div className="cu-sub">{timeText(h.endedAt)}</div>
                  </td>
                  <td>
                    <span className={h.winner === 1 ? 'cu-won' : ''}>
                      {h.redName} <Tag label={h.redLabel} />
                    </span>
                    <span className="cu-dim"> vs </span>
                    <span className={h.winner === 2 ? 'cu-won' : ''}>
                      {h.blackName} <Tag label={h.blackLabel} />
                    </span>
                  </td>
                  <td>
                    {h.status === 4 ? <span className="cu-badge void">Huỷ – hoàn</span> : h.reason ? (REASONS[h.reason] ?? h.reason) : '—'}
                    <div className="cu-sub">
                      {compact(h.stake)} · {h.ply} nước
                    </div>
                  </td>
                  <td className="num">{h.amount ? compact(h.amount) : '—'}</td>
                  <td>
                    <LeverChips levers={h.levers} />
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      </section>

      {drawer !== null ? <RoundDrawer id={drawer} onClose={closeDrawer} onExpired={onExpired} /> : null}

      <div className="cu-toasts" role="status">
        {toasts.map((t) => (
          <div key={t.id} className={`cu-toast ${t.kind}`}>
            {t.text}
          </div>
        ))}
      </div>
    </div>
  )
}
