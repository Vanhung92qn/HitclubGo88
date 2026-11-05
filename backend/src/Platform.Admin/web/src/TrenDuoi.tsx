import { useEffect, useRef, useState } from 'react'
import type { ReactNode } from 'react'
import * as api from './api'
import type { TrenDuoiBoard, TrenDuoiOpenSession, TrenDuoiPeriod, TrenDuoiPool, TrenDuoiStep } from './api'
import './trenduoi.css'

// Trên Dưới (gid 206) on the admin's own surfaces (the owner, 2026-11-05: the layout of §9 approved, the system's light or dark
// theme, the client's art as accents: its lettering on a dark plate, the card faces, the ace lamps, the arrows, the chips — see
// public/trenduoi/SOURCES.md; the faces are Rồng Hổ's copy of Client/assets/base-card). A card is 4 × (rank − 1) + suit, rank 1 =
// A (the highest here), suit 0 bích · 1 tép · 2 rô · 3 cơ (Games.TrenDuoi.Card). The page never sees a session's stored next card
// nor the game's guess for a timeout: the server does not give them (V184). What a guess pays is Games.TrenDuoi.Paytable, copied
// below for the page's previews only — the server decides every guess. People and bots are apart: bots (§16) have their panel.
const POLL_MS = 2000
const TICK_MS = 500
const PERIOD_MS = 30_000
const HURRY_MS = 10_000
const RANKS = ['A', '2', '3', '4', '5', '6', '7', '8', '9', '10', 'J', 'Q', 'K']
const SUITS: ReadonlyArray<{ symbol: string; file: string; name: string; red: boolean }> = [
  { symbol: '♠', file: 'B', name: 'Bích', red: false },
  { symbol: '♣', file: 'T', name: 'Tép', red: false },
  { symbol: '♦', file: 'R', name: 'Rô', red: true },
  { symbol: '♥', file: 'C', name: 'Cơ', red: true },
]
// Low to high, as a guess compares them: 2 … K, then A.
const VALUES = [2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14]
const ACE = 14
const LOWEST = 2
const FACTOR_SCALE = 10_000
const CONSTANT = 9_795
const OTHER_VALUES = 12
const ACES_FOR_JACKPOT = 3
const LABELS: Record<number, { name: string; cls: string }> = {
  1: { name: 'USER', cls: 'user' },
  2: { name: 'BOT', cls: 'bot' },
  3: { name: 'CROWD', cls: 'crowd' },
  5: { name: 'ADMIN', cls: 'admin' },
  6: { name: 'TEST', cls: 'test' },
  7: { name: 'VIP', cls: 'vip' },
}
const VN = 'Asia/Ho_Chi_Minh'
const VN_TIME = new Intl.DateTimeFormat('vi-VN', { timeZone: VN, hour: '2-digit', minute: '2-digit', second: '2-digit', hourCycle: 'h23' })
const VN_HOUR = new Intl.DateTimeFormat('en-GB', { timeZone: VN, hour: '2-digit', hourCycle: 'h23' })
const VN_DATE = new Intl.DateTimeFormat('en-CA', { timeZone: VN, year: 'numeric', month: '2-digit', day: '2-digit' })

type Outcome = 'win' | 'tie' | 'lose'
type Toast = { id: number; kind: 'ok' | 'err' | 'info'; text: string; leaving?: boolean }
type PeriodKind = 'today' | 'yesterday' | 'week' | 'month' | 'custom'
const PERIODS: ReadonlyArray<{ kind: PeriodKind; name: string }> = [
  { kind: 'today', name: 'Hôm nay' },
  { kind: 'yesterday', name: 'Hôm qua' },
  { kind: 'week', name: '7 ngày' },
  { kind: 'month', name: 'Tháng này' },
  { kind: 'custom', name: 'Tuỳ chọn' },
]

function art(file: string): string {
  return `/trenduoi/${file}`
}
function rankIndex(card: number): number {
  return Math.floor(card / 4)
}
function cardImage(card: number): string {
  return `/rongho/cards/Card_${rankIndex(card) + 1}${SUITS[card % 4].file}.png`
}
function cardName(card: number): string {
  return `${RANKS[rankIndex(card)]}${SUITS[card % 4].symbol}`
}
function valueOf(card: number): number {
  const rank = rankIndex(card)
  return rank === 0 ? ACE : rank + 1
}
function codeOf(value: number, suit: number): number {
  return (value === ACE ? 0 : value - 1) * 4 + suit
}
function winningValues(card: number, dir: number): number {
  return dir > 0 ? ACE - valueOf(card) : valueOf(card) - LOWEST
}
function factor(card: number, dir: number): number {
  const values = winningValues(card, dir)
  return values <= 0 ? 0 : Math.floor((CONSTANT * OTHER_VALUES) / values)
}
function paid(credit: number, card: number, dir: number): number {
  return Number((BigInt(credit) * BigInt(factor(card, dir))) / BigInt(FACTOR_SCALE))
}
function outcomeOf(current: number, next: number, dir: number): Outcome | null {
  if (factor(current, dir) === 0) return null
  const a = valueOf(current)
  const b = valueOf(next)
  if (a === b) return 'tie'
  return b > a === dir > 0 ? 'win' : 'lose'
}
function fmt(n: number): string {
  return n.toLocaleString('vi-VN')
}
function signed(n: number): string {
  return n > 0 ? `+${fmt(n)}` : n < 0 ? `−${fmt(-n)}` : '0'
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
function stakeName(stake: number): string {
  return stake >= 1000 ? `${stake / 1000}K` : String(stake)
}
function factorText(f: number): string {
  return (f / FACTOR_SCALE).toLocaleString('vi-VN', { minimumFractionDigits: 2, maximumFractionDigits: 2 })
}
function clock(ms: number): string {
  const seconds = Math.max(0, Math.ceil(ms / 1000))
  return `${String(Math.floor(seconds / 60)).padStart(2, '0')}:${String(seconds % 60).padStart(2, '0')}`
}
function ago(ms: number): string {
  const s = Math.max(0, Math.floor(ms / 1000))
  if (s < 5) return 'vừa xong'
  if (s < 60) return `${s} giây trước`
  if (s < 3600) return `${Math.floor(s / 60)} phút trước`
  if (s < 86_400) return `${Math.floor(s / 3600)} giờ trước`
  return `${Math.floor(s / 86_400)} ngày trước`
}
function timeOf(iso: string): string {
  return VN_TIME.format(new Date(iso))
}
function device(ua: string | null): string {
  if (!ua) return 'không rõ thiết bị'
  if (ua === 'bot' || ua === 'crowd') return ua
  const os = /iPhone|iPad/.test(ua) ? 'iOS' : /Android/.test(ua) ? 'Android' : /Windows/.test(ua) ? 'Windows' : /Mac OS X|Macintosh/.test(ua) ? 'macOS' : /Linux/.test(ua) ? 'Linux' : ''
  const browser = /Edg\//.test(ua) ? 'Edge' : /OPR\//.test(ua) ? 'Opera' : /Firefox\//.test(ua) ? 'Firefox' : /CriOS|Chrome\//.test(ua) ? 'Chrome' : /Safari\//.test(ua) ? 'Safari' : ''
  return [browser, os].filter(Boolean).join(' · ') || ua.slice(0, 40)
}
function guessText(outcome: Outcome | null, credit: number, current: number, dir: number): string {
  switch (outcome) {
    case 'win': return `thắng, giữ ${fmt(paid(credit, current, dir))}`
    case 'tie': return 'hoà, giữ nguyên tiền'
    case 'lose': return `thua, mất ${fmt(credit)}`
    default: return 'không đoán được'
  }
}
// Business days are the server's (Asia/Ho_Chi_Minh): the page only names them.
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

function Tag({ label }: { label: number }): ReactNode {
  const l = LABELS[label] ?? LABELS[1]
  return <span className={`tag ${l.cls}`}>{l.name}</span>
}

function Who({ username, name, label, sub }: { username: string; name: string | null; label: number; sub?: ReactNode }): ReactNode {
  return (
    <div className="td-who">
      <span className="td-avatar" aria-hidden="true">{(username[0] ?? '?').toUpperCase()}</span>
      <div className="td-who-text">
        <div className="nmcell">
          <Tag label={label} />
          <span className="u">{username}</span>
          {name && name !== username ? <span className="muted-sm td-name">{name}</span> : null}
        </div>
        {sub ? <div className="muted-sm td-who-sub">{sub}</div> : null}
      </div>
    </div>
  )
}

function Arrow({ dir, lit = true }: { dir: number; lit?: boolean }): ReactNode {
  return (
    <span className={`td-arrow${dir < 0 ? ' down' : ''}${lit ? '' : ' dim'}`} aria-hidden="true">
      <img src={art(lit ? 'arrow-on.png' : 'arrow.png')} alt="" />
    </span>
  )
}

function Aces({ aces, popped }: { aces: number; popped: boolean }): ReactNode {
  return (
    <div className="td-aces" title={popped ? 'Đã nổ hũ' : `${aces}/3 lá A`}>
      {[0, 1, 2].map((i) => <img key={i} src={art(i < aces ? 'ace-on.png' : 'ace-off.png')} alt="" />)}
    </div>
  )
}

function Kpi({ label, value, foot, valueClass }: { label: string; value: ReactNode; foot?: ReactNode; valueClass?: string }): ReactNode {
  return (
    <div className="card td-kpi">
      <span className="kpi-label">{label}</span>
      <b className={`td-kpi-value${valueClass ? ` ${valueClass}` : ''}`}>{value}</b>
      {foot ? <span className="muted-sm">{foot}</span> : null}
    </div>
  )
}

function SectionHead({ title, aside, icon }: { title: string; aside?: ReactNode; icon?: string }): ReactNode {
  return (
    <div className="bc-section-head">
      <span className="t-h td-title">{icon ? <img src={art(icon)} alt="" /> : null}{title}</span>
      {aside ? <div className="td-aside">{aside}</div> : null}
    </div>
  )
}

function TrailCard({ step, last }: { step: TrenDuoiStep; last: boolean }): ReactNode {
  const tie = step.step > 0 && step.before === step.after && step.jackpot === null
  const title = [
    `Bước ${step.step} · ${timeOf(step.at)}`,
    step.step > 0 ? `${step.dir > 0 ? 'Đoán TRÊN' : 'Đoán DƯỚI'}${step.auto ? ' (hết giờ, máy đoán)' : ''}` : 'Lá đầu của phiên',
    `${cardName(step.card)} · tiền ${fmt(step.before)} → ${fmt(step.after)}`,
    step.steered && step.drawn !== null ? `Lá đã bị chỉnh: lá rút sẵn là ${cardName(step.drawn)}` : '',
  ].filter(Boolean).join('\n')
  return (
    <div className={`td-tcard${last ? ' current' : ''}${step.steered ? ' steered' : ''}`} title={title}>
      <span className="td-tcard-dir">
        {step.step === 0 ? 'Lá đầu' : <><Arrow dir={step.dir} lit={!step.auto} />{step.dir > 0 ? 'Trên' : 'Dưới'}</>}
      </span>
      <img className="td-face" src={cardImage(step.card)} alt={cardName(step.card)} />
      <span className={`td-tcard-credit num${step.after > step.before ? ' pnl-up' : ''}`}>{compact(step.after)}</span>
      <span className="td-tcard-tags">
        {step.steered ? <i className="td-mini steer">Chỉnh</i> : null}
        {step.auto ? <i className="td-mini">Máy</i> : null}
        {tie ? <i className="td-mini">Hoà</i> : null}
        {step.jackpot !== null ? <i className="td-mini hot">Hũ</i> : null}
      </span>
    </div>
  )
}

function Odds({ dir, current, credit, pending }: { dir: number; current: number; credit: number; pending: number | null }): ReactNode {
  const f = factor(current, dir)
  const outcome = pending !== null ? outcomeOf(current, pending, dir) : null
  return (
    <div className={`td-odd${f === 0 ? ' locked' : ''}${outcome ? ` ${outcome}` : ''}`}>
      <Arrow dir={dir} lit={f > 0} />
      <div className="td-odd-text">
        <b>{dir > 0 ? 'TRÊN' : 'DƯỚI'}</b>
        <span>{f === 0 ? 'không đoán được' : `×${factorText(f)} · ${winningValues(current, dir)}/12 giá trị`}</span>
      </div>
      <strong className="num">{f === 0 ? '—' : fmt(paid(credit, current, dir))}</strong>
      {outcome ? <em>Lá đã đặt ⇒ {outcome === 'win' ? 'THẮNG' : outcome === 'tie' ? 'HOÀ' : 'THUA'}</em> : null}
    </div>
  )
}

type SeatProps = {
  session: TrenDuoiOpenSession
  nowMs: number
  jackpot: number | null
  leversOn: boolean
  busy: boolean
  editing: boolean
  chosen: number | null
  note: string
  onEdit: (on: boolean) => void
  onChoose: (card: number) => void
  onNote: (note: string) => void
  onSet: () => void
  onClear: () => void
}

function Seat(p: SeatProps): ReactNode {
  const s = p.session
  const current = s.steps.length > 0 ? s.steps[s.steps.length - 1].card : null
  const remaining = Date.parse(s.deadlineAt) - p.nowMs
  const hurry = remaining <= HURRY_MS
  const sessionNet = s.credit - s.stake
  const todayNet = s.today.returned - s.today.staked
  const steered = s.steps.filter((t) => t.steered).length
  const thirdAce = (card: number): boolean => valueOf(card) === ACE && s.jackpotWon === null && s.aces + 1 >= ACES_FOR_JACKPOT
  const trail = useRef<HTMLDivElement>(null)
  // A new card or a card set brings the end of the trail into view (it scrolls sideways on a narrow screen).
  useEffect(() => {
    if (trail.current) trail.current.scrollLeft = trail.current.scrollWidth
  }, [s.steps.length, s.pendingCard])
  return (
    <article className={`td-seat${s.pendingCard !== null ? ' armed' : ''}`}>
      <div className="td-seat-top">
        <Who
          username={s.username}
          name={s.name}
          label={s.effLabel}
          sub={<>ID {s.playerId} · phiên #{s.sessionId} · <span className="ipcell">{s.login?.ip ?? 'không rõ IP'}</span> · {device(s.login?.device ?? null)}</>}
        />
        <dl className="td-facts">
          <div><dt>Cược</dt><dd><span className="td-chip-stake">{stakeName(s.stake)}</span></dd></div>
          <div><dt>Đang giữ</dt><dd className="num td-credit"><img src={art('coin.png')} alt="" />{fmt(s.credit)}</dd></div>
          <div><dt>Lãi/lỗ phiên</dt><dd className={`num ${tone(sessionNet)}`}>{signed(sessionNet)}</dd></div>
          <div><dt>Hôm nay</dt><dd className={`num ${tone(todayNet)}`}>{signed(todayNet)}<small> · {s.today.sessions} phiên</small></dd></div>
          <div><dt>Trọn đời</dt><dd className={`num ${tone(s.pnl)}`}>{signed(s.pnl)}</dd></div>
          <div><dt>Số dư</dt><dd className="num">{fmt(s.balance)}</dd></div>
        </dl>
      </div>

      <div className="td-seat-mid">
        <div className="td-trail" ref={trail} aria-label="Các lá đã lật">
          {s.steps.map((t, i) => <TrailCard key={t.step} step={t} last={i === s.steps.length - 1} />)}
          <div className={`td-tcard next${s.pendingCard !== null ? ' armed' : ''}`}>
            <span className="td-tcard-dir">Lá kế</span>
            {s.pendingCard !== null
              ? <img className="td-face" src={cardImage(s.pendingCard)} alt={cardName(s.pendingCard)} />
              : <span className="td-back" aria-label="Chưa lật">?</span>}
            <span className="td-tcard-credit">{s.pendingCard !== null ? 'Đã đặt' : 'Chưa lật'}</span>
          </div>
        </div>
        <div className="td-play">
          <div className="td-play-row">
            <div className="td-ace-box">
              <Aces aces={s.aces} popped={s.jackpotWon !== null} />
              <span className="muted-sm">{s.jackpotWon !== null ? `Nổ hũ ${compact(s.jackpotWon)}` : `${s.aces}/3 lá A`}</span>
            </div>
            <div className={`td-clock${hurry ? ' hurry' : ''}`} title="Hết giờ thì máy đoán thay">
              <b className="num">{clock(remaining)}</b>
              <span className="muted-sm">{s.step} lần đoán{steered > 0 ? ` · ${steered} chỉnh` : ''}</span>
            </div>
          </div>
          {current !== null ? (
            <div className="td-odds">
              <Odds dir={1} current={current} credit={s.credit} pending={s.pendingCard} />
              <Odds dir={-1} current={current} credit={s.credit} pending={s.pendingCard} />
            </div>
          ) : null}
        </div>
      </div>

      <div className="td-seat-foot">
        {!p.editing ? (
          <div className="td-lever-line">
            {s.pendingCard !== null ? (
              <span className="td-lever-state on">
                <img src={cardImage(s.pendingCard)} alt="" />
                <span>Đã đặt <b>{cardName(s.pendingCard)}</b> cho lần đoán kế tiếp — dù đoán gì, bước đó mang dấu “Chỉnh”.</span>
              </span>
            ) : (
              <span className="td-lever-state muted-sm">Chưa đặt lá. Lần đoán kế tiếp lật lá đã rút sẵn (trang không thấy lá đó).</span>
            )}
            <span className="td-lever-buttons">
              <button type="button" className="btn primary sm" disabled={!p.leversOn || p.busy || current === null} onClick={() => p.onEdit(true)}>
                {s.pendingCard !== null ? 'Đổi lá' : 'Chọn lá kế'}
              </button>
              {s.pendingCard !== null ? <button type="button" className="btn sm" disabled={p.busy} onClick={p.onClear}>Huỷ lá</button> : null}
            </span>
            <span className="muted-sm td-started">Bắt đầu {timeOf(s.startedAt)} · lần đoán cuối {ago(p.nowMs - Date.parse(s.lastStepAt))}</span>
          </div>
        ) : current !== null ? (
          <div className="td-picker">
            <div className="bc-section-head">
              <span className="t-label">Chọn lá cho lần đoán kế tiếp · lá đang lật {cardName(current)}</span>
              <span className="td-legend">
                <span className="hi">Cao hơn: TRÊN thắng</span>
                <span className="lo">Thấp hơn: DƯỚI thắng</span>
                <span className="eq">Bằng: hoà</span>
              </span>
            </div>
            <div className="td-deck-wrap">
              <div className="td-deck" role="listbox" aria-label="Bộ bài">
                {SUITS.map((suit, si) => (
                  <div className="td-deck-row" key={suit.file}>
                    <img className="td-suit" src={art(`suit-${si}.png`)} alt={suit.name} />
                    {VALUES.map((v) => {
                      const card = codeOf(v, si)
                      const rel = v > valueOf(current) ? 'hi' : v < valueOf(current) ? 'lo' : 'eq'
                      return (
                        <button
                          type="button"
                          role="option"
                          aria-selected={p.chosen === card}
                          key={card}
                          className={`td-deck-card ${rel}${p.chosen === card ? ' on' : ''}${thirdAce(card) ? ' ace' : ''}`}
                          onClick={() => p.onChoose(card)}
                          title={cardName(card)}
                        >
                          <img src={cardImage(card)} alt={cardName(card)} loading="lazy" />
                        </button>
                      )
                    })}
                  </div>
                ))}
              </div>
            </div>
            <div className="td-preview">
              {p.chosen !== null ? (
                <>
                  <img src={cardImage(p.chosen)} alt={cardName(p.chosen)} />
                  <ul>
                    <li><Arrow dir={1} />Đoán TRÊN: <b className={outcomeOf(current, p.chosen, 1) ?? ''}>{guessText(outcomeOf(current, p.chosen, 1), s.credit, current, 1)}</b></li>
                    <li><Arrow dir={-1} />Đoán DƯỚI: <b className={outcomeOf(current, p.chosen, -1) ?? ''}>{guessText(outcomeOf(current, p.chosen, -1), s.credit, current, -1)}</b></li>
                    {thirdAce(p.chosen) ? <li className="hot">Lá A thứ ba: lần đoán không thua thì NỔ HŨ{p.jackpot !== null ? ` (${fmt(p.jackpot)})` : ''}.</li> : null}
                  </ul>
                </>
              ) : <span className="muted-sm">Bấm một lá để xem đoán Trên / Dưới ra sao.</span>}
            </div>
            <div className="td-picker-actions">
              <input className="input td-note-input" placeholder="Ghi chú vào nhật ký (không bắt buộc)" maxLength={200} value={p.note} onChange={(event) => p.onNote(event.target.value)} aria-label="Ghi chú" />
              <button type="button" className="btn primary" disabled={p.chosen === null || p.busy} onClick={p.onSet}>{p.chosen !== null ? `Đặt ${cardName(p.chosen)}` : 'Đặt lá'}</button>
              <button type="button" className="btn" onClick={() => p.onEdit(false)}>Đóng</button>
            </div>
          </div>
        ) : null}
      </div>
    </article>
  )
}

// One series a chart: a column a bar (the sessions of an hour, or the house's net of a day). Hover or focus a column to read it.
function Columns({ rows, signedValues, label, read }: {
  rows: ReadonlyArray<{ key: string; tick: string | null; value: number; now?: boolean }>
  signedValues: boolean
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
  const zero = signedValues ? top + (H - top - bottom) / 2 : H - bottom
  const scale = signedValues ? (H - top - bottom) / 2 / most : (H - top - bottom) / most
  return (
    <div className="td-chart">
      <svg viewBox={`0 0 ${W} ${H}`} role="img" aria-label={label}>
        <line className="td-grid" x1={0} x2={W} y1={top} y2={top} />
        {signedValues ? <line className="td-grid" x1={0} x2={W} y1={H - bottom} y2={H - bottom} /> : null}
        <line className="td-axis" x1={0} x2={W} y1={zero} y2={zero} />
        <text className="td-tick" x={2} y={top - 3}>{signedValues ? `+${compact(most)}` : compact(most)}</text>
        {rows.map((r, i) => {
          const x = i * band + (band - bar) / 2
          const h = Math.abs(r.value) * scale
          const up = r.value >= 0
          const radius = Math.min(4, h)
          const y0 = zero
          const y1 = up ? zero - h : zero + h
          const d = up
            ? `M${x},${y0} V${y1 + radius} Q${x},${y1} ${x + radius},${y1} H${x + bar - radius} Q${x + bar},${y1} ${x + bar},${y1 + radius} V${y0} Z`
            : `M${x},${y0} V${y1 - radius} Q${x},${y1} ${x + radius},${y1} H${x + bar - radius} Q${x + bar},${y1} ${x + bar},${y1 - radius} V${y0} Z`
          return (
            <g key={r.key}>
              {r.value !== 0 ? <path className={`td-bar${signedValues ? (up ? ' up' : ' dn') : ''}${hover === i ? ' on' : ''}`} d={d} /> : null}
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

export default function TrenDuoi({ onExpired }: { onExpired: () => void }): ReactNode {
  const [board, setBoard] = useState<TrenDuoiBoard | null>(null)
  const [failed, setFailed] = useState(false)
  const [reload, setReload] = useState(0)
  const [nowMs, setNowMs] = useState(() => Date.now())
  const [editing, setEditing] = useState<number | null>(null)
  const [chosen, setChosen] = useState<Record<number, number>>({})
  const [notes, setNotes] = useState<Record<number, string>>({})
  const [amounts, setAmounts] = useState<Record<number, string>>({})
  const [busy, setBusy] = useState(false)
  const [toasts, setToasts] = useState<Toast[]>([])
  const [periodKind, setPeriodKind] = useState<PeriodKind>('today')
  const [custom, setCustom] = useState(() => ({ from: addDays(vnDay(Date.now()), -13), to: vnDay(Date.now()) }))
  const [period, setPeriod] = useState<TrenDuoiPeriod | null>(null)
  const [periodFailed, setPeriodFailed] = useState(false)
  const skew = useRef(0)
  const toastId = useRef(0)

  useEffect(() => {
    let live = true
    async function load(): Promise<void> {
      const result = await api.getTrenDuoiBoard()
      if (!live) {
        return
      }
      if (result.ok) {
        skew.current = Date.parse(result.value.now) - Date.now()
        setBoard(result.value)
        setFailed(false)
      } else if (result.status === 401) {
        onExpired()
      } else {
        setFailed(true)
      }
    }
    void load()
    const timer = setInterval(() => void load(), POLL_MS)
    return () => {
      live = false
      clearInterval(timer)
    }
  }, [onExpired, reload])

  useEffect(() => {
    const timer = setInterval(() => setNowMs(Date.now() + skew.current), TICK_MS)
    return () => clearInterval(timer)
  }, [])

  const today = vnDay(nowMs)
  const span = spanOf(periodKind, today, custom)
  useEffect(() => {
    let live = true
    async function load(): Promise<void> {
      const result = await api.getTrenDuoiPeriod(span.from, span.to)
      if (!live) {
        return
      }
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
    const timer = setInterval(() => void load(), PERIOD_MS)
    return () => {
      live = false
      clearInterval(timer)
    }
  }, [onExpired, span.from, span.to, reload])

  function toast(kind: Toast['kind'], text: string): void {
    const id = ++toastId.current
    setToasts((list) => [...list, { id, kind, text }])
    window.setTimeout(() => setToasts((list) => list.map((t) => (t.id === id ? { ...t, leaving: true } : t))), 4400)
    window.setTimeout(() => setToasts((list) => list.filter((t) => t.id !== id)), 4700)
  }

  async function act(run: () => Promise<api.Result<boolean>>, done: string, refused: string): Promise<boolean> {
    setBusy(true)
    const result = await run()
    setBusy(false)
    if (result.ok) {
      toast('ok', done)
      setReload((x) => x + 1)
      return true
    }
    if (result.status === 401) {
      onExpired()
    } else if (result.error === 'disabled') {
      toast('err', 'Đăng ký đang mở: không can thiệp được.')
    } else if (result.error === 'below_seed') {
      toast('err', 'Tiền hũ không được thấp hơn mầm.')
    } else if (result.error === 'gone') {
      toast('err', 'Không còn lệnh nào để huỷ: một bot đã nhận lệnh và đang nổ hũ.')
    } else if (result.error === 'forbidden') {
      toast('err', 'Chỉ superadmin được dùng cần gạt.')
    } else {
      toast('err', refused)
    }
    return false
  }

  async function setCard(session: TrenDuoiOpenSession): Promise<void> {
    const card = chosen[session.playerId]
    if (card === undefined) return
    const note = (notes[session.playerId] ?? '').trim()
    if (await act(() => api.setTrenDuoiCard(session.playerId, card, note === '' ? null : note), `Đã đặt ${cardName(card)} cho lần đoán kế tiếp của ${session.username}.`, 'Không đặt được lá.')) {
      setEditing(null)
    }
  }

  async function setJackpot(pool: TrenDuoiPool): Promise<void> {
    const amount = Number((amounts[pool.stake] ?? '').replace(/[.\s,]/g, ''))
    if (!Number.isSafeInteger(amount) || amount < 1) {
      toast('err', 'Số tiền hũ phải là số nguyên dương.')
      return
    }
    if (amount < pool.seed) {
      toast('err', `Tiền hũ mức ${stakeName(pool.stake)} không được thấp hơn mầm ${fmt(pool.seed)}.`)
      return
    }
    if (await act(() => api.setTrenDuoiJackpot(pool.stake, amount), `Đã gửi lệnh đặt hũ ${stakeName(pool.stake)} = ${fmt(amount)}; game thực hiện qua sổ cái ở nhịp kế.`, 'Không đặt được tiền hũ.')) {
      setAmounts((all) => ({ ...all, [pool.stake]: '' }))
    }
  }

  const day = board?.day
  const houseNet = day ? day.staked - day.returned : 0
  const sessions = board?.sessions ?? []
  const bots = board?.bots
  const leversOn = board?.leversOn ?? false
  const totals = period?.totals
  const periodNet = totals ? totals.staked - totals.returned : 0
  const ranked = period?.players ?? []
  const winner = ranked.length > 0 && ranked[0].returned - ranked[0].staked > 0 ? ranked[0] : null
  const loser = ranked.length > 0 && ranked[ranked.length - 1].returned - ranked[ranked.length - 1].staked < 0 ? ranked[ranked.length - 1] : null
  const nowHour = Number(VN_HOUR.format(new Date(nowMs)))
  const hours = Array.from({ length: 24 }, (_, hour) => board?.hours.find((h) => h.hour === hour) ?? { hour, sessions: 0, staked: 0, returned: 0 })

  return (
    <>
      <div className="page-head td-head">
        <div className="td-headline">
          <span className="td-plate"><img className="td-logo" src={art('logo.png')} alt="Trên Dưới" /></span>
          <div>
            <h1 className="page-title reveal">Trên Dưới · Cao Thấp</h1>
            <p className="page-sub reveal d1">Ai đang chơi, lãi lỗ theo ngày · tuần · tháng, chỉnh lá kế, hũ và bot — cập nhật mỗi 2 giây.</p>
          </div>
        </div>
        <div className="td-status reveal d1">
          <span className={`pill ${board?.open ? 'ok' : 'fail'}`}>{board?.open ? 'Game đang mở' : 'Game đang đóng'}</span>
          <span className={`pill ${leversOn ? 'ok' : 'fail'}`}>{leversOn ? 'Cần gạt bật' : 'Cần gạt tắt (đăng ký mở)'}</span>
          <span className={`pill ${board?.botsOn ? 'ok' : 'wait'}`}>{board?.botsOn ? 'Bot đang chơi' : 'Bot tắt'}</span>
          <span className="pill wait">Auto thua {board?.autoLosePercent ?? 0}%</span>
          {failed ? <span className="pill fail">Mất kết nối — đang thử lại</span> : null}
        </div>
      </div>

      <div className="td-kpis reveal d1">
        <Kpi label="Nhà cái hôm nay (người thật)" value={signed(houseNet)} valueClass={`big ${tone(houseNet)}`} foot={`cược ${fmt(day?.staked ?? 0)} − trả ${fmt(day?.returned ?? 0)} (cả hũ)`} />
        <Kpi label="Đang chơi" value={fmt(sessions.length)} foot={bots && bots.open > 0 ? `+ ${bots.open} bot` : 'người thật'} />
        <Kpi label="Phiên hôm nay" value={fmt(day?.sessions ?? 0)} foot={`${day?.stopped ?? 0} dừng · ${day?.lost ?? 0} thua`} />
        <Kpi label="Người chơi hôm nay" value={fmt(day?.players ?? 0)} foot={`lời nhất một phiên ${signed(day?.best ?? 0)}`} />
        <Kpi label="Lần đoán" value={fmt(day?.guesses ?? 0)} foot={`${day?.steered ?? 0} bị chỉnh · ${day?.auto ?? 0} máy đoán`} />
        <Kpi label="Nổ hũ hôm nay" value={fmt(day?.jackpots ?? 0)} foot={`người thật nhận ${compact(day?.jackpotPaid ?? 0)}`} />
      </div>

      <section className="card card-pad reveal d2 td-section">
        <SectionHead icon="icon.png" title={`Đang chơi · ${sessions.length}`} aside={<span className="muted-sm">Chỉ người thật. Lá kế đã rút sẵn không bao giờ hiện ở đây.</span>} />
        {sessions.length === 0 ? (
          <div className="tbl-empty td-empty">
            <img src={art('icon.png')} alt="" />
            <span>{board ? 'Không có người thật nào đang chơi.' : 'Đang tải…'}</span>
          </div>
        ) : (
          <div className="td-seats">
            {sessions.map((session) => (
              <Seat
                key={session.sessionId}
                session={session}
                nowMs={nowMs}
                jackpot={board?.pools.find((pool) => pool.stake === session.stake)?.amount ?? null}
                leversOn={leversOn}
                busy={busy}
                editing={editing === session.playerId}
                chosen={chosen[session.playerId] ?? null}
                note={notes[session.playerId] ?? ''}
                onEdit={(on) => setEditing(on ? session.playerId : null)}
                onChoose={(card) => setChosen((all) => ({ ...all, [session.playerId]: card }))}
                onNote={(note) => setNotes((all) => ({ ...all, [session.playerId]: note }))}
                onSet={() => void setCard(session)}
                onClear={() => void act(() => api.clearTrenDuoiCard(session.playerId), `Đã huỷ lá đặt cho ${session.username}.`, 'Không huỷ được.')}
              />
            ))}
          </div>
        )}
      </section>

      <section className="card card-pad reveal d2 td-section">
        <SectionHead
          title="Lãi lỗ người thật"
          aside={
            <div className="bc-tabs" role="tablist" aria-label="Khoảng ngày">
              {PERIODS.map((x) => (
                <button key={x.kind} type="button" role="tab" aria-selected={periodKind === x.kind} className={`bc-tab${periodKind === x.kind ? ' on' : ''}`} onClick={() => setPeriodKind(x.kind)}>{x.name}</button>
              ))}
            </div>
          }
        />
        {periodKind === 'custom' ? (
          <div className="td-range">
            <label>Từ <input type="date" className="input" value={custom.from} max={custom.to} onChange={(event) => event.target.value && setCustom((c) => ({ ...c, from: event.target.value }))} /></label>
            <label>Đến <input type="date" className="input" value={custom.to} min={custom.from} max={today} onChange={(event) => event.target.value && setCustom((c) => ({ ...c, to: event.target.value }))} /></label>
            <span className="muted-sm">Tối đa 92 ngày.</span>
          </div>
        ) : null}
        <p className="muted-sm td-span">
          {span.from === span.to ? `Ngày ${dayName(span.from)}` : `Từ ${dayName(span.from)} đến ${dayName(span.to)}`} · tính theo lúc phiên kết thúc, giờ Việt Nam · không tính bot.
          {periodFailed ? <span className="pnl-dn"> Không đọc được — đang thử lại.</span> : null}
        </p>
        <div className="td-period-kpis">
          <div><span className="t-label">Nhà cái</span><b className={`num ${tone(periodNet)}`}>{signed(periodNet)}</b></div>
          <div><span className="t-label">Tiền cược</span><b className="num">{fmt(totals?.staked ?? 0)}</b></div>
          <div><span className="t-label">Trả về</span><b className="num">{fmt(totals?.returned ?? 0)}</b></div>
          <div><span className="t-label">Phiên</span><b className="num">{fmt(totals?.sessions ?? 0)}</b></div>
          <div><span className="t-label">Người chơi</span><b className="num">{fmt(totals?.players ?? 0)}</b></div>
          <div><span className="t-label">Nổ hũ</span><b className="num">{fmt(totals?.jackpots ?? 0)}</b></div>
        </div>
        {winner || loser ? (
          <div className="td-podium">
            {winner ? <div className="td-podium-card up"><span className="t-label">Thắng nhiều nhất</span><Who username={winner.username} name={winner.name} label={winner.effLabel} /><b className="num pnl-up">{signed(winner.returned - winner.staked)}</b></div> : null}
            {loser ? <div className="td-podium-card dn"><span className="t-label">Thua nhiều nhất</span><Who username={loser.username} name={loser.name} label={loser.effLabel} /><b className="num pnl-dn">{signed(loser.returned - loser.staked)}</b></div> : null}
          </div>
        ) : null}
        {period && period.days.length > 1 ? (
          <Columns
            label="Nhà cái lãi lỗ từng ngày"
            signedValues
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
                  <span>{d.sessions} phiên · {d.players} người</span>
                  <span>cược {fmt(d.staked)} · trả {fmt(d.returned)}</span>
                  <span className={tone(d.staked - d.returned)}>nhà cái {signed(d.staked - d.returned)}</span>
                </>
              )
            }}
          />
        ) : null}
        <div className="table-wrap td-table">
          <table className="tbl compact td-people">
            <thead>
              <tr>
                <th>#</th><th>Người chơi</th><th className="num">Ngày</th><th className="num">Phiên</th><th className="num">Tiền cược</th>
                <th className="num">Trả về</th><th className="num">Lãi/lỗ</th><th className="num">Nổ hũ</th><th>Gần nhất</th>
              </tr>
            </thead>
            <tbody>
              {ranked.length === 0 ? <tr><td colSpan={9} className="tbl-empty">Không có phiên nào của người thật trong khoảng này.</td></tr> : null}
              {ranked.map((line, i) => {
                const net = line.returned - line.staked
                return (
                  <tr key={line.playerId}>
                    <td className="num muted-sm">{i + 1}</td>
                    <td><Who username={line.username} name={line.name} label={line.effLabel} /></td>
                    <td className="num">{line.days}</td>
                    <td className="num">{fmt(line.sessions)}</td>
                    <td className="num">{fmt(line.staked)}</td>
                    <td className="num">{fmt(line.returned)}</td>
                    <td className={`num ${tone(net)}`}>{signed(net)}</td>
                    <td className="num">{line.jackpots ? <span className="tag vip">{line.jackpots}</span> : '—'}</td>
                    <td className="muted-sm">{line.lastAt ? ago(nowMs - Date.parse(line.lastAt)) : 'đã nén'}</td>
                  </tr>
                )
              })}
            </tbody>
          </table>
        </div>
      </section>

      <div className="grid-2 td-grid2">
        <section className="card card-pad reveal d2 td-section">
          <SectionHead icon="coin.png" title="Hũ theo mức cược" aside={<span className="muted-sm">Gom đủ 3 lá A trong một phiên là nổ hũ của mức đó.</span>} />
          <div className="td-pools">
            {(board?.pools ?? []).map((pool) => (
              <div className={`td-pool${pool.popOrder ? ' ordered' : ''}`} key={pool.stake}>
                <div className="td-pool-head">
                  <span className="td-chip-stake">{stakeName(pool.stake)}</span>
                  <div className="td-pool-amount"><img src={art('coin.png')} alt="" /><b className="num">{fmt(pool.amount)}</b></div>
                  <span className="muted-sm td-pool-meta">mầm {compact(pool.seed)} · góp {pool.contributeBp / 100}% · nổ {pool.pops} lần · bot hôm nay {pool.botSessionsToday} phiên, góp {fmt(pool.botContributedToday)}</span>
                </div>
                <div className="td-pool-actions">
                  <input
                    className="input"
                    inputMode="numeric"
                    placeholder={`Đặt tiền hũ ≥ ${fmt(pool.seed)}`}
                    value={amounts[pool.stake] ?? ''}
                    onChange={(event) => setAmounts((all) => ({ ...all, [pool.stake]: event.target.value }))}
                    aria-label={`Tiền hũ mức ${pool.stake}`}
                  />
                  <button type="button" className="btn sm" disabled={busy || !leversOn} onClick={() => void setJackpot(pool)}>Đặt</button>
                  {pool.popOrder ? (
                    <button type="button" className="btn sm" disabled={busy} onClick={() => void act(() => api.cancelTrenDuoiPop(pool.stake), `Đã huỷ lệnh bot nổ hũ ${stakeName(pool.stake)}.`, 'Không huỷ được.')}>Huỷ lệnh nổ</button>
                  ) : (
                    <button
                      type="button"
                      className="btn danger sm"
                      disabled={busy || !leversOn || !board?.botsOn}
                      title={board?.botsOn ? 'Bot kế tiếp ở mức này gom đủ 3 lá A' : 'Bật bot trước'}
                      onClick={() => void act(() => api.orderTrenDuoiPop(pool.stake), `Đã ra lệnh: bot kế tiếp ở mức ${stakeName(pool.stake)} sẽ nổ hũ.`, 'Không ra lệnh được.')}
                    >
                      Cho bot nổ
                    </button>
                  )}
                </div>
                {pool.pendingAmount !== null ? <span className="pill wait">Chờ đặt tiền hũ {fmt(pool.pendingAmount)}</span> : null}
                {pool.popOrder ? <span className="pill wait">Chờ bot nổ · {pool.popOrder.by} · {timeOf(pool.popOrder.at)}</span> : null}
              </div>
            ))}
          </div>
        </section>

        <section className="card card-pad reveal d2 td-section">
          <SectionHead
            title="Bot giữ hũ"
            aside={
              <button
                type="button"
                className={`btn sm ${board?.botsOn ? '' : 'primary'}`}
                disabled={busy || (!board?.botsOn && !leversOn)}
                onClick={() => void act(() => api.setTrenDuoiBots(!board?.botsOn), board?.botsOn ? 'Đã tắt bot Trên Dưới.' : 'Đã bật bot Trên Dưới (có hiệu lực trong 30 giây).', 'Không đổi được.')}
              >
                {board?.botsOn ? 'Tắt bot' : 'Bật bot'}
              </button>
            }
          />
          <p className="muted-sm">
            Bot của kho bot chơi khoảng 60 phiên mỗi ngày ở mỗi mức cược, thưa về đêm, để mỗi hũ tăng chừng 3% mầm/ngày như có người chơi.
            Bot không tự nổ hũ: chỉ nổ khi admin bấm “Cho bot nổ”.
          </p>
          <div className="td-bot-kpis">
            <div><span className="t-label">Phiên bot hôm nay</span><b className="num">{fmt(bots?.sessions ?? 0)}</b></div>
            <div><span className="t-label">Đang chơi</span><b className="num">{fmt(bots?.open ?? 0)}</b></div>
            <div><span className="t-label">Bot cược</span><b className="num">{fmt(bots?.staked ?? 0)}</b></div>
            <div><span className="t-label">Nhà cái từ bot</span><b className={`num ${tone((bots?.staked ?? 0) - (bots?.returned ?? 0))}`}>{signed((bots?.staked ?? 0) - (bots?.returned ?? 0))}</b></div>
          </div>
          <div className="table-wrap td-table">
            <table className="tbl compact">
              <thead><tr><th>Bot</th><th>Mức</th><th>Kết cục</th><th>Lúc</th></tr></thead>
              <tbody>
                {(bots?.recent ?? []).length === 0 ? <tr><td colSpan={4} className="tbl-empty">Chưa có phiên bot nào.</td></tr> : null}
                {(bots?.recent ?? []).map((line) => (
                  <tr key={line.sessionId}>
                    <td><div className="nmcell"><Tag label={2} /><span className="u">{line.name ?? line.username}</span></div></td>
                    <td><span className="td-chip-stake mini">{stakeName(line.stake)}</span></td>
                    <td>
                      {line.status === 1 ? <span className="pill wait">Đang chơi · {line.step} lần</span>
                        : line.status === 2 ? <span className="pnl-up num">Dừng {fmt(line.credit)}</span>
                          : <span className="pnl-dn">Thua</span>}
                      {line.jackpotWon !== null ? <span className="tag vip td-gap">Nổ hũ {compact(line.jackpotWon)}{line.popOrder ? ' · theo lệnh' : ''}</span> : null}
                      {line.popOrder && line.jackpotWon === null && line.status !== 1 ? <span className="tag admin td-gap" title="Phiên nhận lệnh nhưng không nổ (đọc cần gạt lỗi, hoặc bot mất dấu phiên). Ra lệnh lại nếu muốn.">Lệnh nổ không thành</span> : null}
                    </td>
                    <td className="muted-sm">{ago(nowMs - Date.parse(line.at))}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        </section>
      </div>

      <div className="grid-2 td-grid2">
        <section className="card card-pad reveal d3 td-section">
          <SectionHead title="Số phiên mỗi giờ hôm nay" aside={<span className="muted-sm">người thật · giờ Việt Nam</span>} />
          <Columns
            label="Số phiên mỗi giờ hôm nay"
            signedValues={false}
            rows={hours.map((h) => ({ key: String(h.hour), tick: h.hour % 3 === 0 || h.hour === nowHour ? `${h.hour}h` : null, value: h.sessions, now: h.hour === nowHour }))}
            read={(i) => {
              const h = hours[i]
              return (
                <>
                  <b>{h.hour}:00–{h.hour + 1}:00</b>
                  <span>{h.sessions} phiên</span>
                  <span>cược {fmt(h.staked)} · trả {fmt(h.returned)}</span>
                  <span className={tone(h.staked - h.returned)}>nhà cái {signed(h.staked - h.returned)}</span>
                </>
              )
            }}
          />
        </section>
        <section className="card card-pad reveal d3 td-section">
          <SectionHead icon="ace-on.png" title="Nổ hũ gần đây" />
          {(board?.pops ?? []).length === 0 ? <p className="muted-sm">Chưa có lần nổ hũ nào.</p> : (
            <ul className="td-pops">
              {(board?.pops ?? []).map((pop) => (
                <li key={pop.sessionId}>
                  <span className="td-chip-stake mini">{stakeName(pop.stake)}</span>
                  <div className="nmcell">
                    <Tag label={pop.bot ? 2 : pop.effLabel} />
                    <span className="u">{pop.username}</span>
                    {pop.ordered ? <span className="muted-sm">theo lệnh admin</span> : null}
                  </div>
                  <span className="muted-sm">#{pop.sessionId} · {timeOf(pop.at)}</span>
                  <b className="num pnl-up">+{fmt(pop.amount)}</b>
                </li>
              ))}
            </ul>
          )}
        </section>
      </div>

      <section className="card card-pad reveal d3 td-section">
        <SectionHead title="Phiên vừa kết thúc" aside={<span className="muted-sm">40 phiên người thật gần nhất · viền cam: lá bị chỉnh · M: máy đoán lúc hết giờ</span>} />
        <div className="table-wrap td-table">
          <table className="tbl compact td-recent">
            <thead>
              <tr><th>Người chơi</th><th>Mức</th><th>Các lá</th><th>Kết cục</th><th className="num">Lãi/lỗ</th><th>Lúc</th></tr>
            </thead>
            <tbody>
              {(board?.recent ?? []).length === 0 ? <tr><td colSpan={6} className="tbl-empty">Chưa có phiên nào kết thúc.</td></tr> : null}
              {(board?.recent ?? []).map((line) => {
                const back = (line.status === 2 ? line.credit : 0) + (line.jackpotWon ?? 0)
                const net = back - line.stake
                return (
                  <tr key={line.sessionId}>
                    <td><Who username={line.username} name={line.name} label={line.effLabel} sub={`#${line.sessionId} · ${line.step} lần đoán`} /></td>
                    <td><span className="td-chip-stake mini">{stakeName(line.stake)}</span></td>
                    <td>
                      <div className="td-mini-cards">
                        {line.steps.map((t, i) => (
                          <span key={i} className={`td-mini-card${t.steered ? ' steered' : ''}`} title={`${i === 0 ? 'Lá đầu' : t.dir > 0 ? 'Trên' : 'Dưới'}${t.auto ? ' (máy)' : ''} · ${cardName(t.card)} · ${fmt(t.after)}`}>
                            <img src={cardImage(t.card)} alt={cardName(t.card)} loading="lazy" />
                            {t.auto ? <i>M</i> : null}
                          </span>
                        ))}
                      </div>
                    </td>
                    <td>
                      {line.status === 2 ? <span className="pill ok">Dừng · nhận {fmt(line.credit)}</span> : <span className="pill fail">Thua</span>}
                      {line.jackpotWon !== null ? <span className="tag vip td-gap">Nổ hũ +{compact(line.jackpotWon)}</span> : null}
                    </td>
                    <td className={`num ${tone(net)}`}>{signed(net)}</td>
                    <td className="muted-sm">{line.endedAt ? timeOf(line.endedAt) : ''}</td>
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
