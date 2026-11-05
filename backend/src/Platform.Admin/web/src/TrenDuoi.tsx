import { useEffect, useRef, useState } from 'react'
import type { ReactNode } from 'react'
import * as api from './api'
import type { TrenDuoiBoard, TrenDuoiOpenSession, TrenDuoiStep } from './api'
import './trenduoi.css'

// Trên Dưới (gid 206), drawn with the client's own art (public/trenduoi, its SOURCES.md; the card faces are Rồng Hổ's copy of
// Client/assets/base-card). A card is 4 × (rank − 1) + suit, rank 1 = A (the highest here), suit 0 bích · 1 tép · 2 rô · 3 cơ
// (Games.TrenDuoi.Card). The page never sees a session's stored next card nor the game's guess for a timeout: the server does
// not give them (V183). What a guess pays is Games.TrenDuoi.Paytable, copied below for the page's previews only — the server
// decides every guess.
const POLL_MS = 2000
const TICK_MS = 500
const HURRY_MS = 10_000
const RANKS = ['A', '2', '3', '4', '5', '6', '7', '8', '9', '10', 'J', 'Q', 'K']
const SUITS: ReadonlyArray<{ symbol: string; file: string; name: string }> = [
  { symbol: '♠', file: 'B', name: 'Bích' },
  { symbol: '♣', file: 'T', name: 'Tép' },
  { symbol: '♦', file: 'R', name: 'Rô' },
  { symbol: '♥', file: 'C', name: 'Cơ' },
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
const VN_TIME = new Intl.DateTimeFormat('vi-VN', { timeZone: 'Asia/Ho_Chi_Minh', hour: '2-digit', minute: '2-digit', second: '2-digit', hourCycle: 'h23' })
const VN_HOUR = new Intl.DateTimeFormat('en-GB', { timeZone: 'Asia/Ho_Chi_Minh', hour: '2-digit', hourCycle: 'h23' })

type Outcome = 'win' | 'tie' | 'lose'
type Toast = { id: number; kind: 'ok' | 'err' | 'info'; text: string; leaving?: boolean }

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
  return `${Math.floor(s / 3600)} giờ trước`
}
function timeOf(iso: string): string {
  return VN_TIME.format(new Date(iso))
}
function device(ua: string | null): string {
  if (!ua) return 'không rõ thiết bị'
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

function Tag({ label }: { label: number }): ReactNode {
  const l = LABELS[label] ?? LABELS[1]
  return <span className={`tag ${l.cls}`}>{l.name}</span>
}

function Arrow({ dir, lit = true }: { dir: number; lit?: boolean }): ReactNode {
  return <img className={`td-arrow${dir < 0 ? ' down' : ''}`} src={art(lit ? 'arrow-on.png' : 'arrow.png')} alt="" />
}

function Tile({ label, value, sub }: { label: string; value: string; sub?: string }): ReactNode {
  return (
    <div className="td-tile">
      <span className="td-tile-label">{label}</span>
      <b className="td-tile-value">{value}</b>
      {sub ? <span className="td-tile-sub">{sub}</span> : null}
    </div>
  )
}

function PanelHead({ icon, title, note }: { icon?: string; title: string; note?: string }): ReactNode {
  return (
    <div className="td-panel-head">
      <h2 className="td-panel-title">
        {icon ? <img src={art(icon)} alt="" /> : null}
        {title}
      </h2>
      {note ? <p className="td-note">{note}</p> : null}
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
        {step.step === 0 ? 'Lá đầu' : (
          <>
            <Arrow dir={step.dir} lit={!step.auto} />
            {step.dir > 0 ? 'Trên' : 'Dưới'}
          </>
        )}
      </span>
      <img className="td-face" src={cardImage(step.card)} alt={cardName(step.card)} />
      <span className={`td-tcard-credit${step.after > step.before ? ' up' : ''}`}>{compact(step.after)}</span>
      <span className="td-tcard-tags">
        {step.steered ? <i className="td-mini gold">Chỉnh</i> : null}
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
        <span>{f === 0 ? 'không đoán được' : `×${factorText(f)} · ${winningValues(current, dir)}/12 giá trị thắng`}</span>
      </div>
      <strong>{f === 0 ? '—' : fmt(paid(credit, current, dir))}</strong>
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
  const todayNet = s.today.returned - s.today.staked
  const steered = s.steps.filter((t) => t.steered).length
  const thirdAce = (card: number): boolean => valueOf(card) === ACE && s.jackpotWon === null && s.aces + 1 >= ACES_FOR_JACKPOT
  const trail = useRef<HTMLDivElement>(null)
  // A new card or a card set brings the end of the trail into view (it scrolls sideways on a narrow screen).
  useEffect(() => {
    if (trail.current) trail.current.scrollLeft = trail.current.scrollWidth
  }, [s.steps.length, s.pendingCard])
  return (
    <article className={`td-seat${s.pendingCard !== null ? ' armed' : ''}${hurry ? ' hurry' : ''}`}>
      <header className="td-seat-head">
        <div className="td-who">
          <span className="td-avatar" aria-hidden="true">{(s.username[0] ?? '?').toUpperCase()}</span>
          <div className="td-who-text">
            <div className="td-who-line">
              <b>{s.username}</b>
              <Tag label={s.effLabel} />
              {s.name && s.name !== s.username ? <span className="td-muted">“{s.name}”</span> : null}
            </div>
            <div className="td-who-sub" title={s.login?.device ?? undefined}>
              ID {s.playerId} · phiên #{s.sessionId} · {s.login?.ip ?? 'không rõ IP'} · {device(s.login?.device ?? null)}
            </div>
          </div>
        </div>
        <dl className="td-who-money">
          <div><dt>Số dư</dt><dd>{fmt(s.balance)}</dd></div>
          <div><dt>Lãi/lỗ trọn đời</dt><dd className={s.pnl > 0 ? 'up' : s.pnl < 0 ? 'down' : ''}>{signed(s.pnl)}</dd></div>
          <div><dt>Hôm nay (đã xong)</dt><dd className={todayNet > 0 ? 'up' : todayNet < 0 ? 'down' : ''}>{s.today.sessions} phiên · {signed(todayNet)}</dd></div>
        </dl>
      </header>

      <div className="td-seat-body">
        <div className="td-table">
          <div className="td-table-top">
            <span className="td-chip-stake on" title="Mức cược">{stakeName(s.stake)}</span>
            <div className="td-credit">
              <span>Đang giữ</span>
              <b><img src={art('coin.png')} alt="" />{fmt(s.credit)}</b>
              <small>gấp {(s.credit / s.stake).toLocaleString('vi-VN', { maximumFractionDigits: 2 })} lần cược · {s.step} lần đoán{steered > 0 ? ` · ${steered} bị chỉnh` : ''}</small>
            </div>
            <div className="td-aces" title={`${s.aces}/3 lá A${s.jackpotWon !== null ? ' · đã nổ hũ' : ''}`}>
              <div>{[0, 1, 2].map((i) => <img key={i} src={art(i < s.aces ? 'ace-on.png' : 'ace-off.png')} alt="" />)}</div>
              <small>{s.jackpotWon !== null ? `Nổ hũ ${compact(s.jackpotWon)}` : `${s.aces}/3 lá A`}</small>
            </div>
            <div className={`td-clock${hurry ? ' hurry' : ''}`} title="Hết giờ thì máy đoán thay">
              <b>{clock(remaining)}</b>
              <small>{ago(p.nowMs - Date.parse(s.lastStepAt))}</small>
            </div>
          </div>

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

          {current !== null ? (
            <div className="td-odds">
              <Odds dir={1} current={current} credit={s.credit} pending={s.pendingCard} />
              <Odds dir={-1} current={current} credit={s.credit} pending={s.pendingCard} />
            </div>
          ) : null}
          <p className="td-foot">Bắt đầu {timeOf(s.startedAt)} · đăng nhập gần nhất {s.login ? ago(p.nowMs - Date.parse(s.login.at)) : '—'}</p>
        </div>

        <div className="td-lever">
          {!p.editing ? (
            <>
              <h3 className="td-lever-title">Cần gạt lá kế</h3>
              {s.pendingCard !== null ? (
                <div className="td-armed">
                  <img src={cardImage(s.pendingCard)} alt={cardName(s.pendingCard)} />
                  <div>
                    <b>Đã đặt {cardName(s.pendingCard)}</b>
                    <span>Lần đoán kế tiếp của {s.username} sẽ lật lá này, dù đoán gì; bước đó mang dấu “Chỉnh”.</span>
                  </div>
                </div>
              ) : (
                <p className="td-note">Chưa đặt. Lần đoán kế tiếp lật lá đã rút sẵn (trang không thấy lá đó).</p>
              )}
              <div className="td-row">
                <button type="button" className="td-btn" disabled={!p.leversOn || p.busy || current === null} onClick={() => p.onEdit(true)}>
                  {s.pendingCard !== null ? 'Đổi lá' : 'Chọn lá kế'}
                </button>
                {s.pendingCard !== null ? (
                  <button type="button" className="td-btn ghost" disabled={p.busy} onClick={p.onClear}>Huỷ lá đã đặt</button>
                ) : null}
              </div>
              {!p.leversOn ? <p className="td-note warn">Đăng ký đang mở: cần gạt không chạy.</p> : null}
            </>
          ) : current !== null ? (
            <>
              <div className="td-picker-head">
                <h3 className="td-lever-title">Chọn lá cho lần đoán kế tiếp</h3>
                <span>Lá đang lật: <b>{cardName(current)}</b></span>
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
                            <img src={cardImage(card)} alt={cardName(card)} />
                          </button>
                        )
                      })}
                    </div>
                  ))}
                </div>
              </div>
              <div className="td-legend">
                <span className="hi">Cao hơn: TRÊN thắng</span>
                <span className="lo">Thấp hơn: DƯỚI thắng</span>
                <span className="eq">Bằng: hoà</span>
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
                ) : <span className="td-note">Bấm một lá để xem đoán Trên / Dưới ra sao.</span>}
              </div>
              <input
                className="td-input"
                placeholder="Ghi chú vào nhật ký (không bắt buộc)"
                maxLength={200}
                value={p.note}
                onChange={(event) => p.onNote(event.target.value)}
                aria-label="Ghi chú"
              />
              <div className="td-row">
                <button type="button" className="td-btn" disabled={p.chosen === null || p.busy} onClick={p.onSet}>
                  {p.chosen !== null ? `Đặt ${cardName(p.chosen)}` : 'Đặt lá'}
                </button>
                <button type="button" className="td-btn ghost" onClick={() => p.onEdit(false)}>Đóng</button>
              </div>
            </>
          ) : null}
        </div>
      </div>
    </article>
  )
}

function Hours({ hours, nowMs }: { hours: TrenDuoiBoard['hours']; nowMs: number }): ReactNode {
  const [hover, setHover] = useState<number | null>(null)
  const byHour = new Map(hours.map((h) => [h.hour, h]))
  const rows = Array.from({ length: 24 }, (_, hour) => byHour.get(hour) ?? { hour, sessions: 0, staked: 0, returned: 0 })
  const most = Math.max(1, ...rows.map((r) => r.sessions))
  const nowHour = Number(VN_HOUR.format(new Date(nowMs)))
  const W = 720
  const H = 170
  const top = 14
  const bottom = 24
  const band = W / 24
  const bar = Math.min(18, band - 6)
  const y = (v: number): number => top + (H - top - bottom) * (1 - v / most)
  const shown = hover !== null ? rows[hover] : null
  return (
    <div className="td-hours">
      <svg className="td-hours-plot" viewBox={`0 0 ${W} ${H}`} role="img" aria-label="Số phiên mỗi giờ hôm nay">
        <line className="td-grid" x1={0} x2={W} y1={y(most)} y2={y(most)} />
        <line className="td-grid" x1={0} x2={W} y1={y(most / 2)} y2={y(most / 2)} />
        <line className="td-axis" x1={0} x2={W} y1={y(0)} y2={y(0)} />
        <text className="td-tick" x={2} y={y(most) - 3}>{most}</text>
        {rows.map((r) => {
          const x = r.hour * band + (band - bar) / 2
          const peak = y(r.sessions)
          const radius = Math.min(4, y(0) - peak)
          return (
            <g key={r.hour}>
              {r.sessions > 0 ? (
                <path
                  className={`td-bar${hover === r.hour ? ' on' : ''}`}
                  d={`M${x},${y(0)} V${peak + radius} Q${x},${peak} ${x + radius},${peak} H${x + bar - radius} Q${x + bar},${peak} ${x + bar},${peak + radius} V${y(0)} Z`}
                />
              ) : null}
              {r.hour % 3 === 0 || r.hour === nowHour ? (
                <text className={`td-tick${r.hour === nowHour ? ' now' : ''}`} x={r.hour * band + band / 2} y={H - 7} textAnchor="middle">{r.hour}h</text>
              ) : null}
              <rect
                className="td-hit"
                x={r.hour * band}
                y={0}
                width={band}
                height={H}
                onMouseEnter={() => setHover(r.hour)}
                onMouseLeave={() => setHover(null)}
                onFocus={() => setHover(r.hour)}
                onBlur={() => setHover(null)}
                tabIndex={r.sessions > 0 ? 0 : -1}
                aria-label={`${r.hour}h: ${r.sessions} phiên`}
              />
            </g>
          )
        })}
      </svg>
      <div className="td-hours-read" aria-live="polite">
        {shown ? (
          <>
            <b>{shown.hour}:00–{shown.hour + 1}:00</b>
            <span>{shown.sessions} phiên</span>
            <span>cược {fmt(shown.staked)}</span>
            <span>trả về {fmt(shown.returned)}</span>
            <span className={shown.staked - shown.returned >= 0 ? 'up' : 'down'}>nhà cái {signed(shown.staked - shown.returned)}</span>
          </>
        ) : <span className="td-note">Rê chuột lên một cột để xem giờ đó. Tiền tính các phiên đã kết thúc.</span>}
      </div>
      <details className="td-details">
        <summary>Xem dạng bảng</summary>
        <div className="td-scroll">
          <table className="td-tbl">
            <thead><tr><th>Giờ</th><th>Phiên</th><th>Cược</th><th>Trả về</th><th>Nhà cái</th></tr></thead>
            <tbody>
              {rows.filter((r) => r.sessions > 0).map((r) => (
                <tr key={r.hour}>
                  <td>{r.hour}:00</td><td>{r.sessions}</td><td>{fmt(r.staked)}</td><td>{fmt(r.returned)}</td>
                  <td className={r.staked - r.returned >= 0 ? 'up' : 'down'}>{signed(r.staked - r.returned)}</td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      </details>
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

  async function setJackpot(stake: number, seed: number): Promise<void> {
    const amount = Number((amounts[stake] ?? '').replace(/[.\s,]/g, ''))
    if (!Number.isSafeInteger(amount) || amount < 1) {
      toast('err', 'Số tiền hũ phải là số nguyên dương.')
      return
    }
    if (amount < seed) {
      toast('err', `Tiền hũ mức ${stakeName(stake)} không được thấp hơn mầm ${fmt(seed)}.`)
      return
    }
    if (await act(() => api.setTrenDuoiJackpot(stake, amount), `Đã gửi lệnh đặt hũ ${stakeName(stake)} = ${fmt(amount)}; host thực hiện qua sổ cái ở nhịp kế.`, 'Không đặt được tiền hũ.')) {
      setAmounts((all) => ({ ...all, [stake]: '' }))
    }
  }

  const day = board?.day
  const houseNet = day ? day.staked - day.returned : 0
  const sessions = board?.sessions ?? []
  const players = board?.players ?? []
  const pops = board?.pops ?? []
  const recent = board?.recent ?? []

  return (
    <div className="td">
      <section className="td-hero reveal">
        <div className="td-brand">
          <img className="td-logo" src={art('logo.png')} alt="Trên Dưới" />
          <div className="td-brand-text">
            <span className="td-kicker">Cao Thấp · gid 206 · chỉnh cầu</span>
            <h1 className="td-title">Bảng điều khiển Trên Dưới</h1>
            <div className="td-chips">
              <span className={`td-chip ${board?.open ? 'on' : 'off'}`}>{board?.open ? 'Game đang mở' : 'Game đang đóng'}</span>
              <span className={`td-chip ${board?.leversOn ? 'on' : 'off'}`}>{board?.leversOn ? 'Cần gạt bật' : 'Cần gạt tắt (đăng ký mở)'}</span>
              <span className="td-chip">Auto thua {board?.autoLosePercent ?? 0}% · chỉnh ở trang Auto thua</span>
              <span className={`td-chip ${failed ? 'off' : 'live'}`}>{failed ? 'Mất kết nối bảng' : 'Trực tiếp · 2 giây'}</span>
            </div>
          </div>
        </div>
        <div className="td-hero-figure">
          <span className="td-hero-label">Nhà cái giữ hôm nay</span>
          <b className={`td-hero-value ${houseNet >= 0 ? 'up' : 'down'}`}>{signed(houseNet)}</b>
          <span className="td-hero-sub">cược {fmt(day?.staked ?? 0)} − trả về {fmt(day?.returned ?? 0)} (cả hũ) · phiên đã kết thúc</span>
        </div>
      </section>

      <div className="td-tiles reveal d1">
        <Tile label="Đang chơi" value={fmt(sessions.length)} sub="phiên đang mở" />
        <Tile label="Phiên hôm nay" value={fmt(day?.sessions ?? 0)} sub={`${day?.stopped ?? 0} dừng · ${day?.lost ?? 0} thua`} />
        <Tile label="Người chơi hôm nay" value={fmt(day?.players ?? 0)} />
        <Tile label="Lần đoán" value={fmt(day?.guesses ?? 0)} sub={`${day?.steered ?? 0} bị chỉnh · ${day?.auto ?? 0} máy đoán`} />
        <Tile label="Nổ hũ hôm nay" value={fmt(day?.jackpots ?? 0)} sub={`đã trả ${compact(day?.jackpotPaid ?? 0)}`} />
        <Tile label="Phiên lời nhất" value={signed(day?.best ?? 0)} sub="người chơi lời nhất một phiên" />
      </div>

      <section className="td-panel reveal d2">
        <PanelHead icon="icon.png" title={`Đang chơi · ${sessions.length}`} note="Mỗi thẻ là một phiên đang mở. Lá kế đã rút sẵn không bao giờ hiện ở đây; đặt một lá thì lần đoán kế tiếp lật đúng lá đó, bước ấy mang dấu “Chỉnh” trong lịch sử." />
        {sessions.length === 0 ? (
          <div className="td-empty">
            <img src={art('icon.png')} alt="" />
            <span>{board ? 'Không có ai đang chơi.' : 'Đang tải…'}</span>
          </div>
        ) : (
          <div className="td-seats">
            {sessions.map((session) => (
              <Seat
                key={session.sessionId}
                session={session}
                nowMs={nowMs}
                jackpot={board?.pools.find((pool) => pool.stake === session.stake)?.amount ?? null}
                leversOn={board?.leversOn ?? false}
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

      <section className="td-panel reveal d2">
        <PanelHead icon="coin.png" title="Hũ theo mức cược" note="Tiền hũ là số dư thật trong sổ cái. Gom đủ 3 lá A trong một phiên là nổ hũ của mức cược đó. Đặt tiền hũ: host thực hiện qua sổ cái ở nhịp kế, không thấp hơn mầm." />
        <div className="td-pools">
          {(board?.pools ?? []).map((pool) => (
            <div className={`td-pool${pool.pendingAmount !== null ? ' pending' : ''}`} key={pool.stake}>
              <span className="td-chip-stake">{stakeName(pool.stake)}</span>
              <div className="td-pool-amount"><img src={art('coin.png')} alt="" /><b>{fmt(pool.amount)}</b></div>
              <div className="td-pool-meta">mầm {compact(pool.seed)} · góp {pool.contributeBp / 100}% · nổ {pool.pops} lần</div>
              {pool.pendingAmount !== null ? <span className="td-pill wait">Chờ đặt {fmt(pool.pendingAmount)}</span> : null}
              <div className="td-pool-set">
                <input
                  className="td-input"
                  inputMode="numeric"
                  placeholder={`≥ ${fmt(pool.seed)}`}
                  value={amounts[pool.stake] ?? ''}
                  onChange={(event) => setAmounts((all) => ({ ...all, [pool.stake]: event.target.value }))}
                  aria-label={`Tiền hũ mức ${pool.stake}`}
                />
                <button type="button" className="td-btn small" disabled={busy || !board?.leversOn} onClick={() => void setJackpot(pool.stake, pool.seed)}>Đặt</button>
              </div>
            </div>
          ))}
        </div>
      </section>

      <section className="td-panel reveal d3">
        <PanelHead title={`Người chơi hôm nay · ${players.length}`} note="Mỗi người một dòng, người chơi gần nhất trước. Cược và trả về tính các phiên đã kết thúc; “Lời/lỗ” là của người chơi." />
        <div className="td-scroll">
          <table className="td-tbl">
            <thead>
              <tr>
                <th>Người chơi</th><th>Trạng thái</th><th>Phiên</th><th>Cược</th><th>Trả về</th><th>Lời/lỗ</th>
                <th>Dừng · Thua</th><th>Nổ hũ</th><th>Phiên tốt nhất</th><th>Gần nhất</th>
              </tr>
            </thead>
            <tbody>
              {players.length === 0 ? <tr><td colSpan={10} className="td-note">Hôm nay chưa ai chơi.</td></tr> : null}
              {players.map((line) => {
                const net = line.returned - line.staked
                return (
                  <tr key={line.playerId}>
                    <td>
                      <span className="td-cell-who"><b>{line.username}</b><Tag label={line.effLabel} /></span>
                      {line.name && line.name !== line.username ? <span className="td-muted"> {line.name}</span> : null}
                    </td>
                    <td>{line.playing ? <span className="td-pill on">Đang chơi</span> : <span className="td-pill">Nghỉ</span>}</td>
                    <td>{line.sessions}</td>
                    <td>{fmt(line.staked)}</td>
                    <td>{fmt(line.returned)}</td>
                    <td className={net > 0 ? 'up' : net < 0 ? 'down' : ''}>{signed(net)}</td>
                    <td>{line.stopped} · {line.lost}</td>
                    <td>{line.jackpots > 0 ? <span className="td-pill hot">{line.jackpots}</span> : '—'}</td>
                    <td>{line.best !== null ? signed(line.best) : '—'}</td>
                    <td title={timeOf(line.lastAt)}>{ago(nowMs - Date.parse(line.lastAt))}</td>
                  </tr>
                )
              })}
            </tbody>
          </table>
        </div>
      </section>

      <div className="td-split reveal d3">
        <section className="td-panel">
          <PanelHead title="Số phiên mỗi giờ" note="Theo giờ Việt Nam, từ 0h của ngày nghiệp vụ." />
          <Hours hours={board?.hours ?? []} nowMs={nowMs} />
        </section>
        <section className="td-panel">
          <PanelHead icon="coin.png" title="Nổ hũ gần đây" />
          {pops.length === 0 ? <p className="td-note">Chưa có lần nổ hũ nào.</p> : (
            <ul className="td-pops">
              {pops.map((pop) => (
                <li key={pop.sessionId}>
                  <img src={art('ace-on.png')} alt="" />
                  <div>
                    <span className="td-cell-who"><b>{pop.username}</b><Tag label={pop.effLabel} /></span>
                    <small>mức {stakeName(pop.stake)} · phiên #{pop.sessionId} · {timeOf(pop.at)}</small>
                  </div>
                  <strong>+{fmt(pop.amount)}</strong>
                </li>
              ))}
            </ul>
          )}
        </section>
      </div>

      <section className="td-panel reveal d3">
        <PanelHead title="Phiên vừa kết thúc" note="40 phiên gần nhất. Viền vàng: lá bị chỉnh; chữ M: máy đoán lúc hết giờ." />
        <div className="td-recent">
          {recent.length === 0 ? <p className="td-note">Chưa có phiên nào kết thúc.</p> : null}
          {recent.map((line) => {
            const back = (line.status === 2 ? line.credit : 0) + (line.jackpotWon ?? 0)
            const net = back - line.stake
            return (
              <div className={`td-past${line.jackpotWon !== null ? ' popped' : ''}`} key={line.sessionId}>
                <div className="td-past-who">
                  <span className="td-cell-who"><b>{line.username}</b><Tag label={line.effLabel} /></span>
                  <small>#{line.sessionId} · {line.endedAt ? timeOf(line.endedAt) : ''} · {line.step} lần đoán</small>
                </div>
                <span className="td-chip-stake mini">{stakeName(line.stake)}</span>
                <div className="td-past-cards">
                  {line.steps.map((t, i) => (
                    <span key={i} className={`td-mini-card${t.steered ? ' steered' : ''}`} title={`${i === 0 ? 'Lá đầu' : t.dir > 0 ? 'Trên' : 'Dưới'}${t.auto ? ' (máy)' : ''} · ${cardName(t.card)} · ${fmt(t.after)}`}>
                      <img src={cardImage(t.card)} alt={cardName(t.card)} />
                      {t.auto ? <i>M</i> : null}
                    </span>
                  ))}
                </div>
                <div className="td-past-result">
                  {line.status === 2 ? <span className="td-pill on">Dừng · nhận {fmt(line.credit)}</span> : <span className="td-pill off">Thua</span>}
                  {line.jackpotWon !== null ? <span className="td-pill hot">Hũ +{compact(line.jackpotWon)}</span> : null}
                  <b className={net > 0 ? 'up' : net < 0 ? 'down' : ''}>{signed(net)}</b>
                </div>
              </div>
            )
          })}
        </div>
      </section>

      <div className="toasts">
        {toasts.map((t) => <div key={t.id} className={`toast ${t.kind}${t.leaving ? ' leaving' : ''}`}>{t.text}</div>)}
      </div>
    </div>
  )
}
