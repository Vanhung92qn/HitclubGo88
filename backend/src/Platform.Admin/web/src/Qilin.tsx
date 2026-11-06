import { useEffect, useRef, useState } from 'react'
import type { ReactNode } from 'react'
import * as api from './api'
import './qilin.css'

// Kỳ Lân (gid 508): the round running, the board with where the qilin stands, the real money on each gate, the set-result lever
// (a tile, three alike or not) and auto-lose (docs/THIET-KE-QILIN.md §10, V292). An order waits for the close of the round taking
// bets, which throws dice that stop the qilin there; a round holds no throw before its close, so nothing here can show one earlier.
const GID = 508
// As the other games' boards: the host allows 60 requests a minute from an address, and a refused poll leaves the board standing still.
const POLL_MS = 2000
// The set function's own guard (V292): an order needs a second before the close; the page adds a little for the way there.
const LAST_MS = 1300

// Games.Qilin.Gate, in code order; "1 : N" is the client's own label (the stake back N times, stake included).
const GATES: ReadonlyArray<{ code: number; name: string; cls: string; rate: number }> = [
  { code: 0, name: 'Chẵn', cls: 'even', rate: 2 },
  { code: 1, name: 'Lẻ', cls: 'odd', rate: 2 },
  { code: 2, name: 'Vàng', cls: 'yellow', rate: 10 },
  { code: 3, name: 'Hồng', cls: 'pink', rate: 10 },
  { code: 4, name: 'Đỏ', cls: 'red', rate: 5 },
  { code: 5, name: 'Tím', cls: 'purple', rate: 3 },
  { code: 6, name: 'Lam', cls: 'blue', rate: 3 },
]
// Games.Qilin.Board: tile 1..32's colour, as the client's board and its rules picture (docs/HOP-DONG-QILIN.md §7). Y Vàng, P Hồng,
// R Đỏ, U Tím, B Lam.
const BOARD = 'YBURBPBURBYUBRUBPURUBYURUBPBURUB'
const COLOUR_OF: Record<string, number> = { Y: 2, P: 3, R: 4, U: 5, B: 6 }
const SOURCE_NAMES: Record<number, string> = { 1: 'Xúc xắc', 2: 'Chỉnh cầu', 3: 'Auto thua', 4: 'Nổ hũ' }
const KIND_NAMES: Record<number, string> = { 1: 'Chỉnh cầu', 2: 'Auto thua' }
const ORDER_NAMES: Record<number, string> = { 1: 'Đang chờ', 2: 'Đã áp', 3: 'Đã huỷ' }
const ASK_NAMES: Record<number, string> = { 1: 'Chờ đóng cược', 2: 'Đã nổ', 3: 'Đã huỷ' }

function colourOf(tile: number): (typeof GATES)[number] {
  return GATES[COLOUR_OF[BOARD[tile - 1]]]
}
function parityOf(tile: number): (typeof GATES)[number] {
  return GATES[tile % 2 === 0 ? 0 : 1]
}
// How many steps the tile is ahead of the start on the ring: 0..31.
function stepsTo(start: number, tile: number): number {
  return (((tile - start) % 32) + 32) % 32
}
// Games.Qilin.Steering.CanStopOn: three alike walk 3, 6, 9, 12, 15 or 18 steps; any other throw 4..17.
function reachable(start: number, tile: number, triple: boolean): boolean {
  const steps = stepsTo(start, tile)
  return triple ? steps >= 3 && steps <= 18 && steps % 3 === 0 : steps >= 4 && steps <= 17
}
function tileName(tile: number, triple = false): string {
  return `ô ${tile} (${colourOf(tile).name}, ${parityOf(tile).name}${triple ? ', bộ ba' : ''})`
}
// The ring drawn on a 9 × 9 grid, clockwise from the top left: 9 along the top, 8 down the right, 8 back along the bottom, 7 up the left.
function cellOf(tile: number): { row: number; col: number } {
  if (tile <= 9) return { row: 1, col: tile }
  if (tile <= 17) return { row: tile - 8, col: 9 }
  if (tile <= 25) return { row: 9, col: 26 - tile }
  return { row: 34 - tile, col: 1 }
}
function fmt(n: number): string {
  return n.toLocaleString('vi-VN')
}
function clockText(at: string): string {
  return new Date(at).toLocaleTimeString('vi-VN')
}

type Toast = { id: number; kind: 'ok' | 'err' | 'info'; text: string }

export default function Qilin({ onExpired }: { onExpired: () => void }): ReactNode {
  const [table, setTable] = useState<api.QilinTable | null>(null)
  const [denied, setDenied] = useState(false)
  const [skew, setSkew] = useState(0) // server clock − this browser's clock, ms
  const [now, setNow] = useState(() => Date.now())
  const [triple, setTriple] = useState(false)
  const [percentDraft, setPercentDraft] = useState<string | null>(null)
  const [busy, setBusy] = useState(false)
  const [reload, setReload] = useState(0)
  const [toasts, setToasts] = useState<Toast[]>([])
  const toastId = useRef(0)

  useEffect(() => {
    let alive = true
    async function tick(): Promise<void> {
      const sent = Date.now()
      const t = await api.getQilinTable(GID)
      if (!alive) return
      if (t.ok) {
        setTable(t.value)
        setSkew(new Date(t.value.now).getTime() - (sent + Date.now()) / 2)
      } else if (t.status === 401) {
        onExpired()
      } else if (t.status === 403) {
        setDenied(true)
      }
    }
    void tick()
    const h = window.setInterval(() => void tick(), POLL_MS)
    return () => {
      alive = false
      window.clearInterval(h)
    }
  }, [reload, onExpired])

  useEffect(() => {
    const h = window.setInterval(() => setNow(Date.now()), 250)
    return () => window.clearInterval(h)
  }, [])

  function toast(kind: Toast['kind'], text: string): void {
    const id = (toastId.current += 1)
    setToasts((list) => [...list, { id, kind, text }])
    window.setTimeout(() => setToasts((list) => list.filter((t) => t.id !== id)), 5000)
  }

  const serverNow = now + skew
  const round = table?.round ?? null
  const pending = table?.pending ?? null
  const lever = table?.lever ?? null
  const history = table?.history ?? []
  const bets = table?.bets ?? []
  const leftMs = round?.status === 1 ? new Date(round.closesAt).getTime() - serverNow : 0
  const settable = round?.status === 1 && leftMs > LAST_MS
  // Where the qilin stands: the round's stop once it threw, else where the round starts (the last stop).
  const standing = round ? (round.end ?? round.start) : null
  const phase = !round
    ? { cls: 'idle', text: 'Chờ ván đầu tiên' }
    : round.status === 1
      ? leftMs > 0
        ? { cls: 'betting', text: `Đang nhận cược · còn ${Math.ceil(leftMs / 1000)} giây` }
        : { cls: 'betting', text: 'Hết giờ cược, chờ đóng' }
      : round.status === 2
        ? { cls: 'walking', text: 'Kỳ lân đang đi' }
        : round.status === 3
          ? { cls: 'ended', text: 'Đã có kết quả' }
          : { cls: 'idle', text: round.status === 5 ? 'Đang huỷ, hoàn cược' : 'Đã huỷ, đã hoàn cược' }

  const staked = (table?.gates ?? []).reduce((sum, g) => sum + g.stake, 0)
  const players = new Set(bets.map((b) => b.username)).size
  const stakeOn = (code: number): number => table?.gates.find((g) => g.gate === code)?.stake ?? 0
  const thrown = round && round.status >= 2 && round.end !== null && round.d1 !== null

  async function setTile(tile: number): Promise<void> {
    setBusy(true)
    const r = await api.setQilinResult(GID, tile, triple, null)
    setBusy(false)
    if (r.ok) {
      toast('ok', `Đã đặt ${tileName(tile, triple)} cho ván #${r.value.gn ?? '—'}: áp lúc đóng cược.`)
      setReload((x) => x + 1)
    } else if (r.status === 401) onExpired()
    else if (r.error === 'closed') toast('err', 'Không có ván nào nhận lệnh lúc này (hoặc còn dưới 1 giây): chờ ván mới rồi đặt lại.')
    else if (r.error === 'unreachable') toast('err', `Kỳ lân không tới được ${tileName(tile)} từ ô xuất phát${triple ? ' bằng bộ ba' : ''}.`)
    else if (r.error === 'disabled') toast('err', 'Chỉ đặt được khi đăng ký đóng.')
    else if (r.error === 'forbidden') toast('err', 'Cần quyền Super Admin.')
    else toast('err', 'Không đặt được ô.')
  }

  async function askJackpot(code: number): Promise<void> {
    setBusy(true)
    const r = await api.askQilinJackpot(GID, code, null)
    setBusy(false)
    if (!r.ok) {
      if (r.status === 401) onExpired()
      else if (r.error === 'disabled') toast('err', 'Chỉ nổ được khi đăng ký đóng.')
      else if (r.error === 'forbidden') toast('err', 'Cần quyền Super Admin.')
      else toast('err', 'Không hẹn nổ được.')
      return
    }
    const at = `ván #${r.value.gn ?? round?.gn ?? '—'}`
    const gate = GATES[code]?.name ?? code
    if (r.value.status === 'asked') {
      toast('ok', `Đã hẹn nổ hũ cửa ${gate} ở ${at}: lúc đóng cược, có người cược ${gate} thì kỳ lân dừng ở một ô thắng ${gate}, ba viên ${gate}, hũ chia cho người cược ${gate} theo tiền cược.`)
      setReload((x) => x + 1)
      return
    }
    switch (r.value.reason) {
      case 'forced': toast('err', `${at} đã đặt ô: huỷ lệnh chờ trước nếu muốn nổ hũ.`); break
      case 'standing': toast('info', `${at} đã có lệnh nổ.`); break
      case 'closed': toast('err', 'Không có ván đang nhận cược (hoặc còn dưới 1 giây): chờ ván mới.'); break
      case 'no_pool': toast('err', 'Kỳ Lân chưa có hũ.'); break
      default: toast('err', 'Không hẹn nổ được.')
    }
  }

  async function clearOrder(): Promise<void> {
    setBusy(true)
    const r = await api.clearQilinResult(GID)
    setBusy(false)
    if (r.ok) {
      toast('info', r.value ? 'Đã huỷ lệnh đang chờ.' : 'Không có lệnh nào đang chờ.')
      setReload((x) => x + 1)
    } else if (r.status === 401) onExpired()
    else toast('err', 'Không huỷ được.')
  }

  async function saveAutoLose(): Promise<void> {
    const n = Math.round(Number(percentDraft))
    if (percentDraft === null || !Number.isFinite(n) || n < 0 || n > 100) {
      toast('err', 'Nhập số 0 đến 100.')
      return
    }
    setBusy(true)
    const r = await api.setAutoLose(GID, n)
    setBusy(false)
    if (r.ok) {
      toast('ok', `Auto thua: ${r.value}%.`)
      setPercentDraft(null)
      setReload((x) => x + 1)
    } else if (r.status === 401) onExpired()
    else if (r.error === 'forbidden') toast('err', 'Cần quyền Super Admin.')
    else toast('err', 'Không lưu được % auto thua.')
  }

  if (denied) {
    return <div className="card card-pad" role="alert">Trang này cần quyền Super Admin.</div>
  }

  const tiles = Array.from({ length: 32 }, (_, i) => i + 1)

  return (
    <div className="ql">
      <div className="page-head">
        <div>
          <h1 className="page-title reveal">Kỳ Lân: chỉnh cầu & auto thua</h1>
          <p className="page-sub reveal d1">
            Lệnh áp cho <b>ván đang nhận cược</b>, lúc đóng cược: xúc xắc ra một cách gieo đưa kỳ lân tới đúng ô đã chọn (rút ngẫu nhiên trong các cách gieo
            tới ô đó). Ván chưa đóng thì chưa có kết quả, nên trang này cũng không thấy trước được. Tiền ở đây là tiền <b>người thật</b>.
          </p>
        </div>
      </div>

      <div className="card card-pad reveal d2 ql-stage">
        <div className="ql-board" role="group" aria-label="Bàn cờ 32 ô">
          {tiles.map((tile) => {
            const cell = cellOf(tile)
            const canSet = settable && round !== null && reachable(round.start, tile, triple)
            const classes = [
              'ql-tile',
              colourOf(tile).cls,
              tile === standing ? 'here' : '',
              round && tile === round.start && round.end !== null ? 'from' : '',
              pending && tile === pending.tile ? 'chosen' : '',
              canSet ? 'reach' : '',
            ].filter(Boolean).join(' ')
            return (
              <button
                key={tile}
                type="button"
                className={classes}
                style={{ gridRow: cell.row, gridColumn: cell.col }}
                disabled={busy || !canSet}
                onClick={() => void setTile(tile)}
                title={canSet ? `Đặt ${tileName(tile, triple)} cho ván #${round?.gn ?? '—'}` : tileName(tile)}
              >
                <span className="ql-tile-no">{tile}</span>
                <span className="ql-tile-parity">{parityOf(tile).name}</span>
              </button>
            )
          })}
          <div className="ql-centre">
            <div className="ql-head">
              <span className="ql-gn">#{round?.gn ?? '—'}</span>
              <span className={`ql-state ${phase.cls}`}>{phase.text}</span>
            </div>
            <div className="ql-result">
              {thrown && round
                ? `${round.d1}-${round.d2}-${round.d3} · ${round.start} → ${tileName(round.end!, round.d1 === round.d2 && round.d2 === round.d3)} (${SOURCE_NAMES[round.source ?? 1] ?? '—'})`
                : round
                  ? `Kỳ lân đứng ở ${tileName(round.start)}`
                  : 'Chưa có ván'}
            </div>
            <label className="ql-triple">
              <input type="checkbox" checked={triple} disabled={busy} onChange={(e) => setTriple(e.target.checked)} />
              Bộ ba (ba xúc xắc giống nhau, cửa thắng ×1,5)
            </label>
          </div>
        </div>
        <dl className="ql-facts">
          <div><dt>Người chơi</dt><dd>{fmt(players)}</dd></div>
          <div><dt>Tổng cược</dt><dd>{fmt(staked)}</dd></div>
          <div><dt>Lệnh chờ</dt><dd>{pending ? `${tileName(pending.tile, pending.triple)} (ván #${pending.gn ?? '—'})` : 'Không'}</dd></div>
          <div><dt>Auto thua</dt><dd>{table?.autoLose ?? 0}%</dd></div>
        </dl>
        <div className="row-confirm ql-row">
          <p className="muted-sm ql-hint">
            {pending
              ? `Đang chờ ${tileName(pending.tile, pending.triple)} cho ván #${pending.gn ?? '—'}, do ${pending.createdBy}.`
              : settable
                ? `Bấm một ô sáng để đặt (${triple ? 'bộ ba: cách 3, 6, 9, 12, 15 hoặc 18 ô' : 'cách 4 đến 17 ô'}). Không đặt gì thì xúc xắc ngẫu nhiên.`
                : 'Chỉ đặt được khi ván đang nhận cược và còn hơn 1 giây.'}
            {lever ? ` Lệnh của ván: ${KIND_NAMES[lever.kind]} ${tileName(lever.tile, lever.triple)}${lever.fromTile !== null ? ` (xúc xắc ra ô ${lever.fromTile})` : ''}, ${ORDER_NAMES[lever.status]}.` : ''}
          </p>
          {pending ? <button type="button" className="btn sm" disabled={busy} onClick={() => void clearOrder()}>Huỷ lệnh chờ</button> : null}
        </div>
      </div>

      <div className="card card-pad reveal d2 ql-gates">
        <h2 className="ql-title">Tiền thật mỗi cửa</h2>
        <div className="ql-gate-grid">
          {GATES.map((g) => (
            <div key={g.code} className={`ql-gate ${g.cls}`}>
              <span className="ql-gate-name">{g.name}</span>
              <span className="ql-gate-rate">1 : {g.rate}</span>
              <span className="ql-gate-stake">{fmt(stakeOn(g.code))}</span>
            </div>
          ))}
        </div>
      </div>

      <div className="ql-levers">
        <div className="card card-pad reveal d2">
          <h2 className="ql-title">Auto thua</h2>
          <div className="row-confirm ql-row">
            <input
              className="input ql-input"
              type="number"
              min={0}
              max={100}
              aria-label="Phần trăm auto thua"
              value={percentDraft ?? String(table?.autoLose ?? 0)}
              disabled={busy || table === null}
              onChange={(e) => setPercentDraft(e.target.value)}
            />
            <span className="muted-sm">%</span>
            <button type="button" className="btn sm primary" disabled={busy || percentDraft === null} onClick={() => void saveAutoLose()}>Lưu</button>
          </div>
          <p className="muted-sm ql-hint">
            Ván có người cược và trúng %: xúc xắc ra cách gieo nhà cái giữ được nhiều nhất (hoà thì rút ngẫu nhiên giữa các cách đó). Lệnh chỉnh cầu được ưu
            tiên hơn auto thua. Chỉ chạy khi đăng ký đóng.
          </p>
        </div>

        <div className="card card-pad reveal d2">
          <h2 className="ql-title">Người cược ván này</h2>
          <ul className="ql-log">
            {bets.map((b) => (
              <li key={`${b.username}-${b.gate}`}>
                <span className={`ql-dot ${GATES[b.gate]?.cls ?? ''}`} />
                <b>{b.name}</b> {GATES[b.gate]?.name}: {fmt(b.stake)}
                <span className="muted-sm"> · {b.username}</span>
              </li>
            ))}
            {bets.length === 0 ? <li className="muted-sm">Ván này chưa có người thật cược.</li> : null}
          </ul>
        </div>
      </div>

      {table?.jackpot ? (
        <div className="card card-pad reveal d2 ql-jackpot">
          <h2 className="ql-title">Hũ</h2>
          <div className="ql-jackpot-amount">{fmt(table.jackpot.amount)}</div>
          <p className="muted-sm">Mầm {fmt(table.jackpot.seed)} · góp {(table.jackpot.contributionBps / 100).toFixed(2)}% tiền cược mỗi ván</p>
          <div className="ql-jackpot-gates">
            {GATES.map((g) => (
              <button
                key={g.code}
                type="button"
                className="btn sm"
                disabled={busy || !settable}
                onClick={() => void askJackpot(g.code)}
                title={`Nổ hũ cửa ${g.name} ở ván #${round?.gn ?? '—'}`}
              >
                <span className={`ql-dot ${g.cls}`} />
                {g.name}
              </button>
            ))}
          </div>
          <p className="muted-sm ql-hint">
            Hẹn cho <b>ván đang nhận cược</b>, quyết lúc đóng cược. Có người cược cửa đó thì kỳ lân dừng ở một ô thắng cửa đó (rút ngẫu nhiên trong các cách gieo),
            máy hiện ba viên của cửa đó, hũ chia cho mọi người cược cửa đó theo tiền cược (người thật nhận tiền thật do nhà cái trả), rồi về mầm; không ai cược cửa đó
            thì lệnh bị huỷ. Đặt ô cho ván đó thì lệnh nổ bị huỷ; ván sắp nổ thì auto thua không chạy.
          </p>
          <ul className="ql-log">
            {table.jackpot.asks.map((a) => (
              <li key={a.id}>
                <span className={`ql-dot ${GATES[a.gate]?.cls ?? ''}`} />
                <b>#{a.gn}</b> {GATES[a.gate]?.name ?? a.gate}: {ASK_NAMES[a.status] ?? a.status}
                {a.status === 2 && a.amount !== null ? ` ${fmt(a.amount)} chia ${fmt(a.shares)} người, người thật ${fmt(a.realShares)} (${fmt(a.realPaid)})` : ''}
                <span className="muted-sm"> · {a.askedBy} · {clockText(a.askedAt)}{a.reason ? ` · ${a.reason}` : ''}</span>
              </li>
            ))}
            {table.jackpot.asks.length === 0 ? <li className="muted-sm">Chưa có lệnh nổ nào.</li> : null}
          </ul>
        </div>
      ) : null}

      <div className="ql-levers">
        <div className="card card-pad reveal d2">
          <h2 className="ql-title">Cầu 60 ván gần nhất</h2>
          <div className="ql-road">
            {history.map((h) => (
              <span
                key={h.gn}
                className={`ql-road-dot ${colourOf(h.end).cls}${h.source === 2 || h.source === 3 ? ' steered' : ''}${h.jackpot ? ' jackpot' : ''}`}
                title={`#${h.gn}: ${h.d1}-${h.d2}-${h.d3}, ${h.start} → ${tileName(h.end, h.d1 === h.d2 && h.d2 === h.d3)} · ${SOURCE_NAMES[h.source] ?? '—'} · cược ${fmt(h.stake)}, trả ${fmt(h.returned)}`}
              >
                {h.end}
              </span>
            ))}
            {history.length === 0 ? <span className="muted-sm">Chưa có ván nào.</span> : null}
          </div>
          <p className="muted-sm ql-hint">Viền vàng: ván do chỉnh cầu hoặc auto thua; nền vàng: ván nổ hũ.</p>
        </div>

        <div className="card card-pad reveal d2">
          <h2 className="ql-title">Nhật ký cần gạt</h2>
          <ul className="ql-log">
            {(table?.log ?? []).map((l) => (
              <li key={l.id}>
                <b>#{l.gn ?? '—'}</b> {KIND_NAMES[l.kind]}: {tileName(l.tile, l.triple)}
                {l.fromTile !== null ? ` (xúc xắc ra ô ${l.fromTile})` : ''}, {ORDER_NAMES[l.status]}
                <span className="muted-sm"> · {l.createdBy} · {clockText(l.createdAt)}{l.reason ? ` · ${l.reason}` : ''}</span>
              </li>
            ))}
            {(table?.log ?? []).length === 0 ? <li className="muted-sm">Chưa có lệnh nào.</li> : null}
          </ul>
        </div>
      </div>

      <div className="ql-toasts" aria-live="polite">
        {toasts.map((t) => (
          <div key={t.id} className={`ql-toast ${t.kind}`}>{t.text}</div>
        ))}
      </div>
    </div>
  )
}
