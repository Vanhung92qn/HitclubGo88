import { useEffect, useMemo, useRef, useState } from 'react'
import type { ReactNode } from 'react'
import * as api from './api'
import type { SicboBonus, SicboPeriod, SicboPreview, SicboTable } from './api'
import './baucua.css'
import './trenduoi.css'
import './sicbo.css'

// Sicbo (gid 407; docs/HOP-DONG-SICBO-ADMIN.md, docs/THIET-KE-SICBO-ADMIN.md): one table, on the admin's own cards, tables and labels
// (light or dark with the system); the dice faces are the client's (public/sicbo, from cc30-sicbo-taiphu-3979 Popup_History). A set
// result is for the round taking bets and is laid at its close (the owner's Q1); its bonus falls on a gate the dice win — a double,
// a two-dice combination or a total — ×2, ×5, ×10 or ×88 (Q2). Auto-lose lays the house's best roll without a bonus (Q3). The MD5
// players saw before the bets stays the round's (Q4). The money on the table is the people's: the virtual table writes nothing.
const POLL_MS = 2000
const TICK_MS = 250
const PERIOD_MS = 30_000
// The server refuses a set in a round's last second (V300); the page stops offering it a little before.
const LEVER_MARGIN_MS = 1200
const MULTIPLES: readonly number[] = [2, 5, 10, 88]
// Games.Sicbo.GateKind of the gates a bonus may fall on (BonusOdds.Approved): Đôi, Cặp số, Tổng.
const BONUS_KINDS: ReadonlySet<number> = new Set([5, 8, 10])
const TYPE_NAMES: Record<number, string> = { 3: 'Tài', 4: 'Xỉu', 11: 'Bão' }
// Identity label → the badge (the player directory's names, as the other boards).
const LABELS: Record<number, { name: string; cls: string }> = {
  1: { name: 'USER', cls: 'user' },
  2: { name: 'BOT', cls: 'bot' },
  3: { name: 'CROWD', cls: 'crowd' },
  5: { name: 'ADMIN', cls: 'admin' },
  6: { name: 'TEST', cls: 'test' },
  7: { name: 'VIP', cls: 'vip' },
}
type PeriodKind = 'today' | 'yesterday' | 'week' | 'month' | 'custom'
const PERIODS: ReadonlyArray<{ kind: PeriodKind; name: string }> = [
  { kind: 'today', name: 'Hôm nay' },
  { kind: 'yesterday', name: 'Hôm qua' },
  { kind: 'week', name: '7 ngày' },
  { kind: 'month', name: 'Tháng này' },
  { kind: 'custom', name: 'Tuỳ chọn' },
]
const VN_DATE = new Intl.DateTimeFormat('en-CA', { timeZone: 'Asia/Ho_Chi_Minh', year: 'numeric', month: '2-digit', day: '2-digit' })
const VN_TIME = new Intl.DateTimeFormat('vi-VN', { timeZone: 'Asia/Ho_Chi_Minh', hour: '2-digit', minute: '2-digit', second: '2-digit', hour12: false })

type Toast = { id: number; kind: 'ok' | 'err' | 'info'; text: string; leaving?: boolean }
type Gate = SicboTable['gates'][number]
type Bettor = SicboTable['bettors'][number]

function money(n: number): string {
  return n.toLocaleString('vi-VN')
}
function signed(n: number): string {
  return n > 0 ? `+${money(n)}` : n < 0 ? `−${money(-n)}` : '0'
}
function tone(n: number): string {
  return n > 0 ? 'pnl-up' : n < 0 ? 'pnl-dn' : ''
}
function compact(n: number): string {
  const a = Math.abs(n)
  const sign = n < 0 ? '−' : ''
  const unit = (x: number, u: string): string => `${sign}${x.toLocaleString('vi-VN', { maximumFractionDigits: x < 10 ? 2 : 1 })}${u}`
  if (a >= 1e9) return unit(a / 1e9, ' tỷ')
  if (a >= 1e6) return unit(a / 1e6, ' tr')
  if (a >= 1e3) return unit(a / 1e3, 'K')
  return `${sign}${a}`
}
function vnDay(ms: number): string {
  return VN_DATE.format(new Date(ms))
}
function addDays(day: string, n: number): string {
  const [y, m, d] = day.split('-').map(Number)
  return new Date(Date.UTC(y, m - 1, d + n)).toISOString().slice(0, 10)
}
function dayName(day: string): string {
  return `${day.slice(8, 10)}/${day.slice(5, 7)}`
}
function spanOf(kind: PeriodKind, today: string, custom: { from: string; to: string }): { from: string; to: string } {
  switch (kind) {
    case 'yesterday': return { from: addDays(today, -1), to: addDays(today, -1) }
    case 'week': return { from: addDays(today, -6), to: today }
    case 'month': return { from: `${today.slice(0, 8)}01`, to: today }
    case 'custom': return custom
    default: return { from: today, to: today }
  }
}
function sorted(dice: readonly number[]): number[] {
  return [...dice].sort((a, b) => a - b)
}
function sameRoll(a: readonly number[], b: readonly number[]): boolean {
  const x = sorted(a)
  const y = sorted(b)
  return x[0] === y[0] && x[1] === y[1] && x[2] === y[2]
}
function diceText(dice: readonly number[]): string {
  return dice.join('-')
}
function typeOf(dice: readonly number[]): number {
  const total = dice[0] + dice[1] + dice[2]
  return dice[0] === dice[1] && dice[1] === dice[2] ? 11 : total >= 11 ? 3 : 4
}

// What the page only DRAWS (which boxes light up, which a bonus may be put on); every number of money comes from the server, worked
// out there by the game's own rules (SicboResultAdmin). Gate ids as Games.Sicbo.Gates: 1 Chẵn, 2 Lẻ, 3 Tài, 4 Xỉu, 5–10 Đôi, 11 Bão
// bất kỳ, 12–17 Bộ ba, 18–32 Cặp số, 33–38 Một mặt, 39–52 Tổng 4–17.
function lit(gate: number, dice: readonly number[]): boolean {
  const count = (face: number): number => dice.filter((d) => d === face).length
  const total = dice[0] + dice[1] + dice[2]
  const triple = dice[0] === dice[1] && dice[1] === dice[2]
  if (gate === 1) return !triple && total % 2 === 0
  if (gate === 2) return !triple && total % 2 === 1
  if (gate === 3) return !triple && total >= 11
  if (gate === 4) return !triple && total <= 10
  if (gate <= 10) return count(gate - 4) === 2
  if (gate === 11) return triple
  if (gate <= 17) return triple && dice[0] === gate - 11
  if (gate <= 32) {
    const [low, high] = PAIRS[gate - 18]
    return count(low) > 0 && count(high) > 0
  }
  if (gate <= 38) return count(gate - 32) > 0
  return total === gate - 35
}
const PAIRS: ReadonlyArray<[number, number]> = (() => {
  const pairs: Array<[number, number]> = []
  for (let low = 1; low <= 5; low++) for (let high = low + 1; high <= 6; high++) pairs.push([low, high])
  return pairs
})()

function Die({ face, size = 'md' }: { face: number | null; size?: 'sm' | 'md' | 'lg' }): ReactNode {
  return face === null
    ? <span className={`sb-die q ${size}`} aria-label="chưa biết">?</span>
    : <img className={`sb-die ${size}`} src={`/sicbo/dice-${face}.png`} alt={String(face)} />
}

function Dice({ dice, size }: { dice: readonly number[] | null; size?: 'sm' | 'md' | 'lg' }): ReactNode {
  return (
    <span className="sb-dice">
      {(dice ?? [null, null, null]).map((face, i) => <Die key={i} face={face} size={size} />)}
    </span>
  )
}

function BonusTag({ bonus, gates }: { bonus: SicboBonus | null; gates: ReadonlyArray<Gate> }): ReactNode {
  if (!bonus) return null
  const name = gates.find((g) => g.gate === bonus.gate)?.name ?? `cửa ${bonus.gate}`
  return <span className={`sb-bonus${bonus.multiple === 88 ? ' hot' : ''}`}>{name} ×{bonus.multiple}</span>
}

export default function Sicbo({ onExpired }: { onExpired: () => void }): ReactNode {
  const [table, setTable] = useState<SicboTable | null>(null)
  const [failed, setFailed] = useState(false)
  const [reload, setReload] = useState(0)
  const [nowMs, setNowMs] = useState(() => Date.now())
  const [pick, setPick] = useState<number[]>([1, 2, 3])
  const [bonus, setBonus] = useState<SicboBonus | null>(null)
  const [note, setNote] = useState('')
  const [preview, setPreview] = useState<SicboPreview | null>(null)
  const [busy, setBusy] = useState(false)
  const [toasts, setToasts] = useState<Toast[]>([])
  const [periodKind, setPeriodKind] = useState<PeriodKind>('today')
  const [custom, setCustom] = useState(() => ({ from: addDays(vnDay(Date.now()), -13), to: vnDay(Date.now()) }))
  const [period, setPeriod] = useState<SicboPeriod | null>(null)
  const [periodFailed, setPeriodFailed] = useState(false)
  const skew = useRef(0)
  const toastId = useRef(0)

  useEffect(() => {
    let live = true
    async function load(): Promise<void> {
      const sent = Date.now()
      const result = await api.getSicboTable()
      if (!live) return
      if (result.ok) {
        skew.current = Date.parse(result.value.now) - (sent + Date.now()) / 2
        setTable(result.value)
        setFailed(false)
      } else if (result.status === 401) {
        onExpired()
      } else {
        setFailed(true)
      }
    }
    void load()
    const timer = window.setInterval(() => void load(), POLL_MS)
    return () => {
      live = false
      window.clearInterval(timer)
    }
  }, [onExpired, reload])

  useEffect(() => {
    const timer = window.setInterval(() => setNowMs(Date.now() + skew.current), TICK_MS)
    return () => window.clearInterval(timer)
  }, [])

  // The server's preview of the chosen result (its winning gates and money), asked again when the choice changes.
  useEffect(() => {
    let live = true
    const timer = window.setTimeout(async () => {
      const result = await api.getSicboPreview(pick, bonus)
      if (!live) return
      if (result.ok) setPreview(result.value)
      else if (result.status === 401) onExpired()
      else setPreview(null)
    }, 300)
    return () => {
      live = false
      window.clearTimeout(timer)
    }
  }, [pick, bonus, onExpired])

  const today = vnDay(nowMs)
  const span = spanOf(periodKind, today, custom)
  useEffect(() => {
    let live = true
    async function load(): Promise<void> {
      const result = await api.getSicboPeriod(span.from, span.to)
      if (!live) return
      if (result.ok) {
        setPeriod(result.value)
        setPeriodFailed(false)
      } else if (result.status === 401) {
        onExpired()
      } else {
        setPeriodFailed(true)
      }
    }
    void load()
    const timer = window.setInterval(() => void load(), PERIOD_MS)
    return () => {
      live = false
      window.clearInterval(timer)
    }
  }, [onExpired, span.from, span.to, reload])

  const gates = table?.gates ?? []
  const gateOf = (id: number): Gate | undefined => gates.find((g) => g.gate === id)
  const nameOf = (id: number): string => gateOf(id)?.name ?? `cửa ${id}`
  const round = table?.round ?? null
  const gn = round?.gn ?? null
  const bettingAt = round ? Date.parse(round.bettingAt) : 0
  const closesAt = round ? Date.parse(round.closesAt) : 0
  const revealsAt = round ? Date.parse(round.revealsAt) : 0
  const left = round ? closesAt - nowMs : 0
  const taking = round?.status === 1 && nowMs >= bettingAt && left > 0
  const canSet = round?.status === 1 && left > LEVER_MARGIN_MS
  const leftFrac = taking && closesAt > bettingAt ? Math.max(0, Math.min(1, left / (closesAt - bettingAt))) : 0
  const shownDice = round?.dice ?? null
  const pending = table?.pending ?? null
  const lastOrder = table?.lastOrder ?? null
  const orderOfRound = lastOrder && lastOrder.gn === gn ? lastOrder : null
  const bettors = table?.bettors ?? []

  // The lit boxes: the round's dice once shown, the chosen result otherwise.
  const litDice = shownDice ?? pick
  const litBonus = shownDice ? round?.bonus ?? null : bonus
  const showingChoice = !shownDice

  // A bonus may go on a winning double, two-dice combination or total of the chosen dice.
  const bonusGates = useMemo(
    () => (table?.gates ?? []).filter((g) => BONUS_KINDS.has(g.kind) && lit(g.gate, pick)),
    [table, pick],
  )
  useEffect(() => {
    if (bonus && !bonusGates.some((g) => g.gate === bonus.gate)) setBonus(null)
  }, [bonus, bonusGates])

  // The house's net on the chosen result over the money on the table NOW: the 56 results' nets come with every read (no bonus); a bonus
  // takes its gate's stake × rate × (multiple − 1) more (a bonus gate pays its listed rate: Đôi, Cặp số, Tổng).
  const combo = table?.combos.find((c) => sameRoll(c.dice, pick)) ?? null
  const bonusCost = bonus ? (gateOf(bonus.gate)?.stake ?? 0) * (gateOf(bonus.gate)?.rate ?? 0) * (bonus.multiple - 1) : 0
  const liveNet = combo ? combo.houseNet - bonusCost : null
  // The server's preview is shown only once it is of the result chosen now (it is asked again a moment after each change).
  const previewFresh = preview !== null && preview.dice.join() === pick.join()
    && (preview.bonus?.gate ?? null) === (bonus?.gate ?? null) && (preview.bonus?.multiple ?? null) === (bonus?.multiple ?? null)
  const staked = gates.reduce((s, g) => s + g.stake, 0)

  const phase = !round
    ? { cls: 'fail', text: 'Chưa có ván' }
    : round.status === 1
      ? nowMs < bettingAt ? { cls: 'wait', text: 'Chuẩn bị mở cược' } : taking ? { cls: 'ok', text: 'Đang nhận cược' } : { cls: 'wait', text: 'Đang khoá cược' }
      : round.status === 2
        ? nowMs < revealsAt ? { cls: 'wait', text: 'Đã khoá · đang lắc' } : { cls: 'wait', text: 'Đang mở kết quả' }
        : round.status === 3
          ? { cls: '', text: 'Đã trả thưởng · chờ ván mới' }
          : { cls: 'fail', text: round.status === 5 ? 'Đang huỷ – hoàn' : 'Đã huỷ – hoàn' }

  function toast(kind: Toast['kind'], text: string): void {
    const id = ++toastId.current
    setToasts((list) => [...list, { id, kind, text }])
    window.setTimeout(() => setToasts((list) => list.map((t) => (t.id === id ? { ...t, leaving: true } : t))), 4400)
    window.setTimeout(() => setToasts((list) => list.filter((t) => t.id !== id)), 4700)
  }

  async function best(): Promise<void> {
    setBusy(true)
    const result = await api.getSicboBest()
    setBusy(false)
    if (result.ok) {
      setPick(result.value.dice)
      setBonus(null)
      toast('info', `Nhà lời nhất lúc này: ${diceText(result.value.dice)} — nhà cái ${signed(result.value.houseNet)}.`)
    } else if (result.status === 401) onExpired()
    else toast('err', 'Không đọc được.')
  }

  async function setResult(): Promise<void> {
    setBusy(true)
    const result = await api.setSicboResult(pick, bonus, note.trim() === '' ? null : note.trim())
    setBusy(false)
    if (result.ok) {
      toast('ok', `Đã đặt ván #${result.value.gn ?? gn ?? '—'}: ${diceText(pick)}${bonus ? ` · thưởng ${nameOf(bonus.gate)} ×${bonus.multiple}` : ''} — áp lúc khoá cược.`)
      setNote('')
      setReload((x) => x + 1)
    } else if (result.status === 401) onExpired()
    else if (result.error === 'closed') toast('err', 'Ván đã khoá cược (hoặc còn dưới 1 giây) — chờ ván sau mở cược rồi đặt lại.')
    else if (result.error === 'disabled') toast('err', 'Chỉ đặt được khi đăng ký đóng.')
    else if (result.error === 'forbidden') toast('err', 'Cần quyền Super Admin.')
    else if (result.error === 'bad_request') toast('err', 'Kết quả không hợp luật (thưởng phải ở cửa thắng: Đôi, Cặp số, Tổng).')
    else toast('err', 'Không đặt được.')
  }

  async function clearResult(): Promise<void> {
    setBusy(true)
    const result = await api.clearSicboResult()
    setBusy(false)
    if (result.ok) {
      toast('info', result.value ? 'Đã huỷ lệnh chờ.' : 'Không còn lệnh nào chờ.')
      setReload((x) => x + 1)
    } else if (result.status === 401) onExpired()
    else toast('err', 'Không huỷ được.')
  }

  function choose(dice: readonly number[]): void {
    setPick([...dice])
  }

  const totals = period?.totals
  const periodNet = totals ? totals.staked - totals.returned : 0
  const ranked = period?.players ?? []
  const history = table?.history ?? []

  return (
    <>
      <div className="page-head">
        <div>
          <h1 className="page-title reveal">Sicbo — chỉnh cầu</h1>
          <p className="page-sub reveal d1">
            Lệnh đặt cho ván đang nhận cược và áp lúc khoá cược, trước khi lắc. MD5 người chơi thấy lúc cược giữ nguyên. Tiền trên bàn là tiền người
            thật; bàn ảo không có trong sổ.
          </p>
        </div>
      </div>

      {/* Ván · đếm ngược · công tắc · auto thua · lệnh chờ */}
      <div className="card card-pad reveal d2 bc-top sb-top">
        <div className="bc-round">
          <div className="t-label">Ván</div>
          <div className="bc-gn">#{gn ?? '—'}</div>
          <span className={`pill ${phase.cls}`}>{phase.text}</span>
          {failed ? <div className="muted-sm pnl-dn">Không đọc được — đang thử lại.</div> : null}
        </div>
        <div className="bc-count">
          <div className="bc-count-num">{taking ? `${Math.max(0, Math.ceil(left / 1000))}s` : '—'}</div>
          <div className="bc-progress" aria-hidden><i style={{ width: `${(1 - leftFrac) * 100}%` }} /></div>
          <div className="muted-sm" style={{ marginTop: '.3rem' }}>
            {round ? <>{money(round.players)} người thật · cược {money(round.staked)}</> : 'Chưa có ván'}
          </div>
        </div>
        <div className="sb-flags">
          <div><span className="t-label">Công tắc</span><span className={`pill ${table?.open ? 'ok' : 'fail'}`}>{table?.open ? 'Mở' : 'Đóng'}</span></div>
          <div><span className="t-label">Auto thua</span><b className="num">{table ? `${table.autoLosePercent}%` : '—'}</b><span className="muted-sm">chỉnh ở mục Auto thua</span></div>
        </div>
      </div>

      {/* Kết quả của ván (sau khoá) */}
      {shownDice ? (
        <div className="card card-pad reveal d2 sb-outcome">
          <Dice dice={shownDice} size="lg" />
          <div className="sb-outcome-text">
            <b>{round?.total} · {TYPE_NAMES[round?.type ?? 0] ?? '—'}</b>
            <BonusTag bonus={round?.bonus ?? null} gates={gates} />
            {round?.steered
              ? <span className="tag test">{round.lever === 'set' ? 'ĐÃ SET' : 'AUTO THUA'}</span>
              : round?.lever === 'set' ? <span className="tag user">SET = RNG</span> : <span className="muted-sm">kết quả RNG</span>}
            {round?.drawn ? <span className="muted-sm">RNG lúc mở: {diceText(round.drawn.dice)}{round.drawn.bonus ? ` · thưởng ${nameOf(round.drawn.bonus.gate)} ×${round.drawn.bonus.multiple}` : ''}</span> : null}
          </div>
          <div className="sb-outcome-net">
            <span className="t-label">Nhà cái ván này</span>
            <b className={`num ${tone(round?.houseNet ?? 0)}`}>{signed(round?.houseNet ?? 0)}</b>
          </div>
        </div>
      ) : null}

      {/* Bàn 52 cửa */}
      <div className="card card-pad reveal d2" style={{ marginTop: '1rem' }}>
        <div className="bc-section-head">
          <span className="t-h">Bàn cược · ván #{gn ?? '—'}</span>
          <span className="muted-sm">
            Tiền người thật trên bàn {money(staked)}
            {showingChoice ? <> · đang tô theo kết quả chọn <b>{diceText(pick)}</b></> : <> · tô theo kết quả của ván</>}
          </span>
        </div>
        <Board gates={gates} dice={litDice} bonus={litBonus} />
      </div>

      <div className="grid-2" style={{ marginTop: '1rem' }}>
        {/* Chọn kết quả, xem trước, đặt */}
        <div className="card card-pad reveal d2">
          <div className="bc-section-head">
            <span className="t-h">Chỉnh cầu · ván #{gn ?? '—'}</span>
            <button type="button" className="btn sm" disabled={busy} onClick={() => void best()}>Nhà lời nhất</button>
          </div>
          <div className="sb-pick">
            {[0, 1, 2].map((slot) => (
              <div key={slot} className="sb-pick-die" role="radiogroup" aria-label={`Xúc xắc ${slot + 1}`}>
                <span className="t-label">Xúc xắc {slot + 1}</span>
                <div className="sb-faces">
                  {[1, 2, 3, 4, 5, 6].map((face) => (
                    <button
                      key={face}
                      type="button"
                      role="radio"
                      aria-checked={pick[slot] === face}
                      className={`sb-face${pick[slot] === face ? ' on' : ''}`}
                      onClick={() => setPick((p) => p.map((x, i) => (i === slot ? face : x)))}
                    >
                      <Die face={face} size="sm" />
                    </button>
                  ))}
                </div>
              </div>
            ))}
          </div>
          <div className="sb-bonus-pick">
            <span className="t-label">Thưởng Thiềm Thừ</span>
            <div className="sb-chips">
              <button type="button" className={`chip${bonus === null ? ' active' : ''}`} onClick={() => setBonus(null)}>Không thưởng</button>
              {bonusGates.map((g) => (
                <button
                  key={g.gate}
                  type="button"
                  className={`chip${bonus?.gate === g.gate ? ' active' : ''}`}
                  onClick={() => setBonus({ gate: g.gate, multiple: bonus?.multiple ?? 2 })}
                >
                  {g.name}
                </button>
              ))}
            </div>
            {bonus ? (
              <div className="sb-chips">
                {MULTIPLES.map((m) => (
                  <button key={m} type="button" className={`chip${bonus.multiple === m ? ' active' : ''}`} onClick={() => setBonus({ gate: bonus.gate, multiple: m })}>×{m}</button>
                ))}
              </div>
            ) : null}
          </div>
          <div className="sb-preview">
            <Dice dice={pick} />
            <div>
              <div><b>{pick[0] + pick[1] + pick[2]}</b> · {TYPE_NAMES[typeOf(pick)]}{bonus ? <> · <BonusTag bonus={bonus} gates={gates} /></> : null}</div>
              <div className="muted-sm sb-preview-money">{previewFresh ? `${preview.winning.length} cửa thắng · trả ${money(preview.returned)} / thu ${money(preview.staked)}` : '…'}</div>
            </div>
            <div className="sb-preview-net">
              <span className="t-label">Nhà cái</span>
              <b className={`num ${tone(liveNet ?? 0)}`}>{liveNet === null ? '—' : signed(liveNet)}</b>
              <span className="muted-sm">tốt nhất {table ? signed(table.bestNet) : '—'}</span>
            </div>
          </div>
          <input className="input" placeholder="Ghi chú (không bắt buộc)" value={note} maxLength={500} onChange={(e) => setNote(e.target.value)} />
          <div className="sb-actions">
            <button type="button" className="btn primary" disabled={busy || !canSet} onClick={() => void setResult()}>Đặt cho ván #{gn ?? '—'}</button>
            {pending ? <button type="button" className="btn" disabled={busy} onClick={() => void clearResult()}>Huỷ lệnh chờ</button> : null}
          </div>
          <div className={`sb-lever${pending ? ' wait' : orderOfRound?.status === 2 ? ' done' : orderOfRound?.status === 3 ? ' off' : ''}`}>
            {pending
              ? <>Đang chờ: ván #{pending.gn ?? '—'} → <b>{diceText(pending.dice)}</b>{pending.bonus ? <> · <BonusTag bonus={pending.bonus} gates={gates} /></> : null} ({pending.createdBy}) — áp lúc khoá cược.</>
              : orderOfRound?.status === 2
                ? <>Đã áp vào ván #{gn}: <b>{diceText(orderOfRound.dice)}</b>{orderOfRound.bonus ? <> · <BonusTag bonus={orderOfRound.bonus} gates={gates} /></> : null}.</>
                : orderOfRound?.status === 3
                  ? <>Lệnh của ván #{gn} đã huỷ: {orderOfRound.reason ?? '—'}</>
                  : <>Ván #{gn ?? '—'} chưa có lệnh — kết quả theo RNG{table && table.autoLosePercent > 0 ? ` (auto thua ${table.autoLosePercent}%)` : ''}.</>}
          </div>
        </div>

        {/* 56 kết quả */}
        <div className="card card-pad reveal d2">
          <div className="bc-section-head">
            <span className="t-h">Nhà cái theo từng kết quả</span>
            <span className="muted-sm">không thưởng · bấm để chọn</span>
          </div>
          <div className="sb-combos">
            {(table?.combos ?? []).map((c) => (
              <button
                key={c.dice.join('')}
                type="button"
                className={`sb-combo${sameRoll(c.dice, pick) ? ' on' : ''}${table && c.houseNet === table.bestNet && staked > 0 ? ' best' : ''}`}
                onClick={() => choose(c.dice)}
                title={`${diceText(c.dice)} · ${c.total} ${TYPE_NAMES[c.type]} · nhà cái ${signed(c.houseNet)}`}
              >
                <Dice dice={c.dice} size="sm" />
                <span className={`num ${tone(c.houseNet)}`}>{compact(c.houseNet)}</span>
              </button>
            ))}
          </div>
        </div>
      </div>

      {/* Người chơi thật */}
      <div className="card card-pad reveal d2" style={{ marginTop: '1rem' }}>
        <div className="bc-section-head">
          <span className="t-h">Người chơi thật · ván #{gn ?? '—'}</span>
          <span className="muted-sm">{bettors.length} người · cược {money(bettors.reduce((s, b) => s + b.stake, 0))}</span>
        </div>
        <div className="table-wrap">
          <table className="tbl compact">
            <thead>
              <tr>
                <th>Người chơi</th><th>IP</th><th className="num">Số dư</th><th>Cửa đặt</th><th className="num">Tổng cược</th>
                <th className="num">Kết quả ván</th><th className="num">Lãi/lỗ trọn đời</th>
              </tr>
            </thead>
            <tbody>
              {bettors.length === 0
                ? <tr><td colSpan={7} className="tbl-empty">Chưa có người thật cược ván này</td></tr>
                : bettors.map((b) => <PlayerRow key={b.id} bettor={b} nameOf={nameOf} />)}
            </tbody>
          </table>
        </div>
        <p className="muted-sm" style={{ margin: '.5rem 0 0' }}>Số dư = ví + két. Kết quả ván = tiền trả về − tiền cược (có sau khi trả thưởng). Lãi/lỗ trọn đời tính mọi game.</p>
      </div>

      {/* Lịch sử */}
      <div className="card card-pad reveal d2" style={{ marginTop: '1rem' }}>
        <div className="bc-section-head">
          <span className="t-h">Lịch sử · {history.length} ván gần nhất</span>
          <span className="muted-sm">{history.filter((h) => h.steered).length} ván bị chỉnh</span>
        </div>
        <div className="table-wrap">
          <table className="tbl compact sb-history">
            <thead>
              <tr>
                <th>Ván</th><th>Giờ</th><th>Kết quả</th><th>Thưởng</th><th className="num">Người</th><th className="num">Thu</th><th className="num">Trả</th>
                <th className="num">Nhà cái</th><th>Chỉnh</th>
              </tr>
            </thead>
            <tbody>
              {history.length === 0 ? <tr><td colSpan={9} className="tbl-empty">Chưa có ván nào trả thưởng.</td></tr> : null}
              {history.map((h) => (
                <tr key={h.gn}>
                  <td className="num" style={{ textAlign: 'left' }}>#{h.gn}</td>
                  <td className="muted-sm">{VN_TIME.format(new Date(h.settledAt))}</td>
                  <td><span className="sb-hist-dice"><Dice dice={h.dice} size="sm" /><b>{h.total}</b> {TYPE_NAMES[h.type]}</span></td>
                  <td>{h.bonus ? <BonusTag bonus={h.bonus} gates={gates} /> : <span className="muted-sm">—</span>}</td>
                  <td className="num">{h.players}</td>
                  <td className="num">{money(h.staked)}</td>
                  <td className="num">{money(h.returned)}</td>
                  <td className={`num ${tone(h.houseNet)}`}>{signed(h.houseNet)}</td>
                  <td>
                    {h.steered
                      ? <><span className="tag test">{h.lever === 'set' ? 'SET' : 'AUTO'}</span>{h.drawn ? <span className="muted-sm"> RNG {diceText(h.drawn.dice)}{h.drawn.bonus ? ` · ${nameOf(h.drawn.bonus.gate)} ×${h.drawn.bonus.multiple}` : ''}</span> : null}</>
                      : h.lever === 'set' ? <span className="muted-sm">set = RNG</span> : <span className="muted-sm">—</span>}
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      </div>

      {/* Lãi lỗ nhà cái theo kỳ */}
      <section className="card card-pad reveal d2 td-section" style={{ marginTop: '1rem' }}>
        <div className="bc-section-head">
          <span className="t-h">Lãi lỗ nhà cái</span>
          <div className="bc-tabs" role="tablist" aria-label="Khoảng ngày">
            {PERIODS.map((x) => (
              <button key={x.kind} type="button" role="tab" aria-selected={periodKind === x.kind} className={`bc-tab${periodKind === x.kind ? ' on' : ''}`} onClick={() => setPeriodKind(x.kind)}>{x.name}</button>
            ))}
          </div>
        </div>
        {periodKind === 'custom' ? (
          <div className="td-range">
            <label>Từ <input type="date" className="input" value={custom.from} max={custom.to} onChange={(e) => e.target.value && setCustom((c) => ({ ...c, from: e.target.value }))} /></label>
            <label>Đến <input type="date" className="input" value={custom.to} min={custom.from} max={today} onChange={(e) => e.target.value && setCustom((c) => ({ ...c, to: e.target.value }))} /></label>
            <span className="muted-sm">Tối đa 92 ngày.</span>
          </div>
        ) : null}
        <p className="muted-sm td-span">
          {span.from === span.to ? `Ngày ${dayName(span.from)}` : `Từ ${dayName(span.from)} đến ${dayName(span.to)}`} · tính theo lúc ván trả thưởng, giờ Việt Nam · chỉ người thật.
          {periodFailed ? <span className="pnl-dn"> Không đọc được — đang thử lại.</span> : null}
        </p>
        <div className="td-period-kpis">
          <div><span className="t-label">Nhà cái</span><b className={`num ${tone(periodNet)}`}>{signed(periodNet)}</b></div>
          <div><span className="t-label">Tiền cược</span><b className="num">{money(totals?.staked ?? 0)}</b></div>
          <div><span className="t-label">Trả về</span><b className="num">{money(totals?.returned ?? 0)}</b></div>
          <div><span className="t-label">Ván có người</span><b className="num">{money(totals?.rounds ?? 0)}</b></div>
          <div><span className="t-label">Người chơi</span><b className="num">{money(totals?.players ?? 0)}</b></div>
          <div><span className="t-label">Ván bị chỉnh</span><b className="num">{money(totals?.steered ?? 0)}</b></div>
        </div>
        {period && period.days.length > 1 ? (
          <Columns
            label="Nhà cái lãi lỗ từng ngày"
            rows={period.days.map((d, i) => ({
              key: d.day,
              tick: period.days.length <= 16 || i % Math.ceil(period.days.length / 12) === 0 ? dayName(d.day) : null,
              value: d.staked - d.returned,
              now: d.day === today,
            }))}
            read={(i) => {
              const d = period.days[i]
              return (
                <>
                  <b>{dayName(d.day)}</b>
                  <span>{d.rounds === null ? `${d.plays} lượt (đã nén)` : `${d.rounds} ván · ${d.steered ?? 0} bị chỉnh`} · {d.players} người</span>
                  <span>cược {money(d.staked)} · trả {money(d.returned)}</span>
                  <span className={tone(d.staked - d.returned)}>nhà cái {signed(d.staked - d.returned)}</span>
                </>
              )
            }}
          />
        ) : null}
        <div className="table-wrap td-table">
          <table className="tbl compact">
            <thead>
              <tr>
                <th>#</th><th>Người chơi</th><th className="num">Ngày</th><th className="num">Ván</th><th className="num">Tiền cược</th><th className="num">Trả về</th>
                <th className="num">Người chơi lãi/lỗ</th>
              </tr>
            </thead>
            <tbody>
              {ranked.length === 0 ? <tr><td colSpan={7} className="tbl-empty">Không có ván nào của người thật trong khoảng này.</td></tr> : null}
              {ranked.map((line, i) => {
                const net = line.returned - line.staked
                const label = LABELS[line.effLabel] ?? LABELS[1]
                return (
                  <tr key={line.playerId}>
                    <td className="num muted-sm">{i + 1}</td>
                    <td><div className="nmcell"><span className={`tag ${label.cls}`}>{label.name}</span><span className="u">{line.username}</span>{line.name && line.name !== line.username ? <span className="muted-sm">{line.name}</span> : null}</div></td>
                    <td className="num">{line.days}</td>
                    <td className="num">{money(line.rounds)}</td>
                    <td className="num">{money(line.staked)}</td>
                    <td className="num">{money(line.returned)}</td>
                    <td className={`num ${tone(net)}`}>{signed(net)}</td>
                  </tr>
                )
              })}
            </tbody>
          </table>
        </div>
      </section>

      <div className="toasts">
        {toasts.map((t) => <div key={t.id} className={`toast ${t.kind}${t.leaving ? ' leaving' : ''}`}>{t.text}</div>)}
      </div>
    </>
  )
}

// The table as the client lays it out: the four even-money boxes, the doubles and triples, the totals, the two-dice combinations,
// the single faces. A box shows its rate, the people's money on it and how many hold it; lit when the dice win it, gold under a bonus.
function Board({ gates, dice, bonus }: { gates: ReadonlyArray<Gate>; dice: readonly number[]; bonus: SicboBonus | null }): ReactNode {
  const cell = (id: number, wide = false): ReactNode => {
    const g = gates.find((x) => x.gate === id)
    const win = lit(id, dice)
    const hot = bonus?.gate === id
    return (
      <div key={id} data-gate={id} className={`sb-cell${wide ? ' wide' : ''}${win ? ' win' : ''}${hot ? ' hot' : ''}${g && g.stake > 0 ? ' staked' : ''}`}>
        <span className="sb-cell-name">{g?.name ?? id}</span>
        <span className="sb-cell-rate">1:{g?.rate ?? '—'}{hot && bonus ? ` ×${bonus.multiple}` : ''}</span>
        <span className="sb-cell-stake num">{g && g.stake > 0 ? compact(g.stake) : '·'}</span>
        {g && g.players > 0 ? <span className="sb-cell-who">{g.players} người</span> : null}
      </div>
    )
  }
  const range = (from: number, to: number): number[] => Array.from({ length: to - from + 1 }, (_v, i) => from + i)
  return (
    <div className="sb-board">
      <div className="sb-row sb-sides">{[4, 1, 2, 3].map((id) => cell(id, true))}</div>
      <div className="sb-row sb-doubles">
        {range(5, 10).map((id) => cell(id))}
        {cell(11)}
        {range(12, 17).map((id) => cell(id))}
      </div>
      <div className="sb-row sb-totals">{range(39, 52).map((id) => cell(id))}</div>
      <div className="sb-row sb-pairs">{range(18, 32).map((id) => cell(id))}</div>
      <div className="sb-row sb-singles">{range(33, 38).map((id) => cell(id, true))}</div>
    </div>
  )
}

function PlayerRow({ bettor: b, nameOf }: { bettor: Bettor; nameOf: (id: number) => string }): ReactNode {
  const label = LABELS[b.effLabel] ?? LABELS[1]
  const net = b.returned === null ? null : b.returned - b.stake
  return (
    <tr>
      <td>
        <div className="nmcell"><span className={`tag ${label.cls}`}>{label.name}</span><span className="u">{b.username}</span></div>
        {b.name && b.name !== b.username ? <div className="muted-sm">{b.name}</div> : null}
      </td>
      <td><span className="ipcell">{b.ip ?? '—'}</span></td>
      <td className="num">{money(b.balance)}</td>
      <td><div className="sb-bets">{b.gates.map((g) => <span key={g.gate} className="sb-bet">{nameOf(g.gate)} <b>{money(g.stake)}</b></span>)}</div></td>
      <td className="num">{money(b.stake)}</td>
      <td className={`num ${net === null ? '' : tone(net)}`}>{net === null ? <span className="muted-sm">chờ</span> : signed(net)}</td>
      <td className={`num ${tone(b.pnl)}`}>{signed(b.pnl)}</td>
    </tr>
  )
}

// The days' bars (Trên Dưới's chart: td-chart in trenduoi.css), signed: the house up, the house down.
function Columns({ rows, label, read }: {
  rows: ReadonlyArray<{ key: string; tick: string | null; value: number; now?: boolean }>
  label: string
  read: (index: number) => ReactNode
}): ReactNode {
  const [hover, setHover] = useState<number | null>(null)
  const W = 720
  const H = 170
  const top = 14
  const bottom = 24
  const band = W / Math.max(1, rows.length)
  const bar = Math.max(4, Math.min(22, band - 6))
  const most = Math.max(1, ...rows.map((r) => Math.abs(r.value)))
  const zero = top + (H - top - bottom) / 2
  const scale = (H - top - bottom) / 2 / most
  return (
    <div className="td-chart">
      <svg viewBox={`0 0 ${W} ${H}`} role="img" aria-label={label}>
        <line className="td-grid" x1={0} x2={W} y1={top} y2={top} />
        <line className="td-grid" x1={0} x2={W} y1={H - bottom} y2={H - bottom} />
        <line className="td-axis" x1={0} x2={W} y1={zero} y2={zero} />
        <text className="td-tick" x={2} y={top - 3}>{`+${compact(most)}`}</text>
        {rows.map((r, i) => {
          const x = i * band + (band - bar) / 2
          const h = Math.abs(r.value) * scale
          const up = r.value >= 0
          return (
            <g key={r.key}>
              {r.value !== 0 ? <rect className={`td-bar ${up ? 'up' : 'dn'}${hover === i ? ' on' : ''}`} x={x} y={up ? zero - h : zero} width={bar} height={h} rx={Math.min(4, h / 2)} /> : null}
              {r.tick ? <text className={`td-tick${r.now ? ' now' : ''}`} x={i * band + band / 2} y={H - 7} textAnchor="middle">{r.tick}</text> : null}
              <rect
                className="td-hit"
                x={i * band}
                y={0}
                width={band}
                height={H}
                tabIndex={0}
                onMouseEnter={() => setHover(i)}
                onMouseLeave={() => setHover(null)}
                onFocus={() => setHover(i)}
                onBlur={() => setHover(null)}
              />
            </g>
          )
        })}
      </svg>
      <div className="td-chart-read" aria-live="polite">{hover !== null ? read(hover) : <span className="muted-sm">Rê chuột hoặc chạm vào một cột để xem số.</span>}</div>
    </div>
  )
}
