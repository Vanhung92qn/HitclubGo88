import { useEffect, useMemo, useRef, useState } from 'react'
import type { ReactNode } from 'react'
import * as api from './api'
import './longtu.css'

// Chỉnh cầu — Long Tu 612 (the gen-B portals' two sides of four cards; docs/cong/go88/HOP-DONG-LONG-TU.md), built on Tam Hoa's page. The round
// running — its three betting turns, the cards TURNED OVER on each side (the fourth of each side never reaches this page before the result: it
// is the one a lever may still swap, V941), the quote and the real money on each of its six cells — beside the set result: a side (or a draw),
// laid at the next close that can be made to end that way, with what it would leave the house and whether this round can still reach it (the
// game's own rules, worked out by the server: LongTuResultAdmin). 🔴 A lever here CAN MISS — with six cards up the gap is fixed to within one
// card each way — so the page says so plainly and counts the closes that passed the order by. Auto thua is on the Auto thua page.
const GID = 612
const POLL_MS = 2000
const TICK_MS = 500
const NOTE_MAX = 500
const ROAD_SHOWN = 60
const TABLE_SHOWN = 20
const TURNS = 3

// The two sides as the client names them (LongTu.WiningSide, T595/LongTuData.ts:25-29) and the draw.
const SIDES: Record<number, string> = { 1: 'Xanh', 2: 'Đỏ', 3: 'Hoà' }
const RESULT_IDS: ReadonlyArray<number> = [1, 2, 3]
const STEPS: ReadonlyArray<string> = ['Vòng 1', 'Vòng 2', 'Vòng 3', 'Kết quả']
// Where the result shown came from (game.longtu_round.result_source): the deal is no lever.
const SOURCES: Record<number, string> = { 1: 'Bài rút', 2: 'Chỉnh cầu', 3: 'Auto thua' }
const STATUSES: Record<number, string> = { 1: 'Đang nhận cược', 2: 'Đã khoá cược', 3: 'Đã trả thưởng', 4: 'Đã hoàn tiền', 5: 'Đang hoàn tiền' }
const SET_STATES: Record<number, string> = { 1: 'Đang chờ', 2: 'Đã áp', 3: 'Đã huỷ' }
const LABELS: Record<number, { name: string; cls: string }> = {
  1: { name: 'USER', cls: 'user' },
  2: { name: 'BOT', cls: 'bot' },
  3: { name: 'CROWD', cls: 'crowd' },
  5: { name: 'ADMIN', cls: 'admin' },
  6: { name: 'TEST', cls: 'test' },
  7: { name: 'VIP', cls: 'vip' },
}
// A card code 0..51 as the client draws it: rank ⌊code / 4⌋ + 1, suit code % 4 + 1 (T604/GameCardSprite.ts:126-161). The ace shows A and
// counts one, the king K and thirteen — the score is the rank itself (Games.LongTu.Deck.ScoreOf).
const RANKS: ReadonlyArray<string> = ['A', '2', '3', '4', '5', '6', '7', '8', '9', '10', 'J', 'Q', 'K']
const SUITS: ReadonlyArray<{ pip: string; name: string }> = [
  { pip: '♠', name: 'bích' },
  { pip: '♣', name: 'chuồn' },
  { pip: '♦', name: 'rô' },
  { pip: '♥', name: 'cơ' },
]

type Toast = { id: number; kind: 'ok' | 'err' | 'info'; text: string; leaving?: boolean }
type Table = api.LongTuTable
type Round = NonNullable<Table['round']>

function money(n: number): string {
  return n.toLocaleString('vi-VN')
}

function signed(n: number): string {
  return (n > 0 ? '+' : n < 0 ? '−' : '') + money(Math.abs(n))
}

/** A compact amount of money on the table: 1,2tr · 340k · 2,1 tỷ. */
function short(a: number): string {
  const fmt = (v: number, digits: number): string => v.toLocaleString('vi-VN', { maximumFractionDigits: digits })
  if (a >= 1e9) return `${fmt(a / 1e9, 2)} tỷ`
  if (a >= 1e6) return `${fmt(a / 1e6, a >= 1e8 ? 0 : 1)}tr`
  if (a >= 1e3) return `${fmt(a / 1e3, 0)}k`
  return `${a}`
}

function netClass(n: number): string {
  return n > 0 ? 'lt-up' : n < 0 ? 'lt-down' : 'lt-dim'
}

function sideName(side: number): string {
  return SIDES[side] ?? `${side}`
}

/** A quote as the client shows it: hundredths on the wire, ×1,93 on screen; a cell of 0 takes no bets. */
function odds(hundredths: number): string {
  return hundredths === 0 ? '—' : `×${(hundredths / 100).toLocaleString('vi-VN', { minimumFractionDigits: 2, maximumFractionDigits: 2 })}`
}

/** A lever's mark: the deal is none. */
function steered(source: number | null): boolean {
  return source !== null && source !== 1
}

/** One card, or its back while it is not turned over. */
function Card({ code }: { code: number | null }): ReactNode {
  if (code === null || code === undefined) return <span className="lt-card back" title="Chưa lật">?</span>
  const rank = Math.floor(code / 4)
  const suit = code % 4
  return (
    <span className={`lt-card s${suit + 1}`} title={`${RANKS[rank]} ${SUITS[suit].name} · ${rank + 1} điểm`}>
      <b>{RANKS[rank]}</b>
      <i>{SUITS[suit].pip}</i>
    </span>
  )
}

/** A side's dot, its name beside it when asked. */
function Side({ side, named }: { side: number; named?: boolean }): ReactNode {
  return (
    <span className={`lt-side w${side}`} title={sideName(side)}>
      <i />
      {named ? <b>{sideName(side)}</b> : null}
    </span>
  )
}

/**
 * Where the round stands at `now` (the database's clock): a betting turn each third of the betting time, then the result until the end.
 * The schedule is the row's own — the page counts no span of its own (contract §4).
 */
function phaseOf(round: Round, now: number): { index: number; to: number; waiting: boolean; voided: boolean } {
  const opens = Date.parse(round.opensAt)
  const settles = Date.parse(round.settlesAt)
  const ends = Date.parse(round.endsAt)
  const span = (settles - opens) / TURNS
  if (round.status === 4 || round.status === 5) return { index: TURNS, to: settles, waiting: false, voided: true }
  if (round.status === 3 || now >= settles) return { index: TURNS, to: ends, waiting: now >= ends, voided: false }
  if (round.status === 2) return { index: TURNS, to: settles, waiting: false, voided: false }
  const index = Math.max(0, Math.min(TURNS - 1, Math.floor((now - opens) / span)))
  return { index, to: opens + (index + 1) * span, waiting: false, voided: false }
}

export default function LongTu({ onExpired }: { onExpired: () => void }): ReactNode {
  const [table, setTable] = useState<Table | null>(null)
  const [offset, setOffset] = useState(0)
  const [now, setNow] = useState(() => Date.now())
  const [chosen, setChosen] = useState<number | null>(null)
  const [note, setNote] = useState('')
  const [lookup, setLookup] = useState('')
  const [looked, setLooked] = useState<Table | null>(null)
  const [busy, setBusy] = useState(false)
  const [reload, setReload] = useState(0)
  const [toasts, setToasts] = useState<Toast[]>([])
  const toastId = useRef(0)
  const picked = useRef(false)

  useEffect(() => {
    let alive = true
    async function tick(): Promise<void> {
      const asked = Date.now()
      const r = await api.getLongTuTable(GID)
      if (!alive) return
      if (r.ok) {
        // The database's clock, as the countdowns run on it: its now, half the round trip later.
        setOffset(Date.parse(r.value.now) - (asked + Date.now()) / 2)
        setTable(r.value)
        if (!picked.current && r.value.pending) setChosen(r.value.pending.result)
        picked.current = true
      } else if (r.status === 401) {
        onExpired()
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
    const h = window.setInterval(() => setNow(Date.now()), TICK_MS)
    return () => window.clearInterval(h)
  }, [])

  function toast(kind: Toast['kind'], text: string): void {
    const id = (toastId.current += 1)
    setToasts((list) => [...list, { id, kind, text }])
    window.setTimeout(() => setToasts((list) => list.map((t) => (t.id === id ? { ...t, leaving: true } : t))), 3400)
    window.setTimeout(() => setToasts((list) => list.filter((t) => t.id !== id)), 3700)
  }

  const clock = now + offset
  const round = table?.round ?? null
  const phase = round ? phaseOf(round, clock) : null
  const left = phase && !phase.waiting && !phase.voided ? Math.max(0, Math.ceil((phase.to - clock) / 1000)) : null
  const open = round?.status === 1 && clock < Date.parse(round.closesAt)
  const cells = useMemo(() => new Map((table?.cells ?? []).map((c) => [`${c.turn}:${c.side}`, c])), [table])
  const stake = (table?.cells ?? []).reduce((s, c) => s + c.stake, 0)
  const pending = table?.pending ?? null
  // What each result would leave the house, and whether this round can still be laid to it (null: not all three cards are up yet).
  const weighed = useMemo(() => new Map((round?.weighed ?? []).map((w) => [w.result, w])), [round])
  const weigh = chosen === null ? null : weighed.get(chosen) ?? null

  async function setCau(): Promise<void> {
    if (chosen === null) return
    setBusy(true)
    const r = await api.setLongTuResult(GID, chosen, note.trim() === '' ? null : note.trim().slice(0, NOTE_MAX))
    setBusy(false)
    if (r.ok) { toast('ok', `Đã đặt ${sideName(chosen)} — áp lúc khoá cược ${open ? `ván #${round?.counter}` : 'ván kế'} nếu thế bài cho phép.`); setNote(''); setReload((x) => x + 1) }
    else if (r.status === 401) onExpired()
    else if (r.error === 'disabled') toast('err', 'Chỉ đặt được khi đăng ký đóng.')
    else if (r.error === 'forbidden') toast('err', 'Cần quyền Super Admin.')
    else toast('err', 'Không đặt được kết quả.')
  }

  async function clearCau(): Promise<void> {
    setBusy(true)
    const r = await api.clearLongTuResult(GID)
    setBusy(false)
    if (r.ok) { toast('info', 'Đã huỷ kết quả chờ.'); setReload((x) => x + 1) }
    else if (r.status === 401) onExpired()
    else toast('err', 'Không huỷ được.')
  }

  async function lookRound(counter: number): Promise<void> {
    if (!Number.isSafeInteger(counter) || counter < 1) {
      toast('err', 'Nhập số ván (từ 1).')
      return
    }
    const r = await api.getLongTuTable(GID, counter)
    if (r.ok) {
      if (r.value.round === null) toast('info', `Không có ván #${counter}.`)
      setLooked(r.value.round === null ? null : r.value)
    } else if (r.status === 401) onExpired()
    else toast('err', 'Không đọc được ván.')
  }

  /** The two sides as they stand on the table: four cards each (the ones turned over), the quote and the real money on each cell. */
  const board = (r: Round | null, of: Table | null): ReactNode => {
    if (!r) return <span className="lt-dim">Chưa có ván.</span>
    const at = (turn: number, side: number) => (of === table ? cells.get(`${turn}:${side}`) : (of?.cells ?? []).find((c) => c.turn === turn && c.side === side))
    const row = (side: number, cards: number[], score: number, quotes: number[]): ReactNode => (
      <div className={`lt-row w${side}${r.result === side ? ' won' : ''}`}>
        <span className="lt-row-name"><Side side={side} named /><b>{score}</b></span>
        {[0, 1, 2, 3].map((turn) => {
          const cell = turn < TURNS ? at(turn, side) : undefined
          const quote = turn < TURNS ? quotes[turn] ?? 0 : 0
          return (
            <div key={turn} className={`lt-cell${turn === TURNS ? ' last' : ''}${quote === 0 && turn < TURNS ? ' shut' : ''}${(cell?.stake ?? 0) > 0 ? ' has' : ''}`}>
              <Card code={cards[turn] ?? null} />
              {turn < TURNS ? (
                <>
                  <small className="lt-odd">{odds(quote)}</small>
                  <small className="lt-money">{(cell?.stake ?? 0) > 0 ? `${short(cell?.stake ?? 0)} · ${cell?.players ?? 0}ng` : '—'}</small>
                </>
              ) : <small className="lt-dim">lá cuối</small>}
            </div>
          )
        })}
      </div>
    )
    return (
      <div className="lt-board">
        {row(1, r.blue, r.blueScore, r.oddsBlue)}
        {row(2, r.red, r.redScore, r.oddsRed)}
      </div>
    )
  }

  const result = (r: Round | null, voided: boolean): ReactNode => {
    if (!r) return <span className="lt-dim">Chưa có ván.</span>
    if (voided) return <span className="lt-void">Ván hoàn tiền</span>
    if (r.result === null) return <span className="lt-dim">Kết quả chỉ hiện khi ván đã khoá cược.</span>
    return (
      <>
        <div className="lt-result-side">
          <Side side={r.result} named />
          <span className="lt-dim">{r.blueScore} — {r.redScore}</span>
        </div>
        <div className="lt-result-line">
          {r.houseNet !== undefined ? <span className={netClass(r.houseNet)}>nhà cái {signed(r.houseNet)}</span> : null}
          <span className="lt-dim">thu {money(r.staked)} · trả {money(r.paid ?? 0)}</span>
          {steered(r.source) ? <small className="lt-lever" title="Cần gạt đã chọn kết quả này">{SOURCES[r.source ?? 0] ?? r.source}</small> : null}
        </div>
      </>
    )
  }

  const bettors = (rows: Table['bettors']): ReactNode => (
    <div className="table-wrap">
      <table className="tbl compact">
        <thead>
          <tr><th>Người chơi · IP</th><th className="num">Số dư</th><th>Cược</th><th className="num">Trả</th><th className="num">Lãi/lỗ đời</th></tr>
        </thead>
        <tbody>
          {rows.map((b) => (
            <tr key={b.id}>
              <td>
                <b>{b.name}</b> <span className={`lt-label ${LABELS[b.effLabel]?.cls ?? ''}`}>{LABELS[b.effLabel]?.name ?? b.effLabel}</span>
                <div className="lt-dim">{b.username}{b.ip ? ` · ${b.ip}` : ''}</div>
              </td>
              <td className="num">{money(b.balance)}</td>
              <td>
                <b>{money(b.stake)}</b>
                <div className="lt-chips">
                  {b.cells.map((c) => (
                    <span key={`${c.turn}:${c.side}`} className="lt-chip-line" title={`Vòng ${c.turn + 1} · ${sideName(c.side)} · ${odds(c.odds)}`}>
                      <Side side={c.side} /> v{c.turn + 1} {short(c.stake)} <em>{odds(c.odds)}</em>
                    </span>
                  ))}
                </div>
              </td>
              <td className="num">{b.returned === null ? '—' : money(b.returned)}</td>
              <td className={`num ${netClass(b.pnl)}`}>{signed(b.pnl)}</td>
            </tr>
          ))}
          {rows.length === 0 ? <tr><td colSpan={5} className="lt-dim">Chưa có người cược thật trong ván này.</td></tr> : null}
        </tbody>
      </table>
    </div>
  )

  return (
    <div className="lt-page">
      <div className="toasts">
        {toasts.map((t) => <div key={t.id} className={`toast ${t.kind}${t.leaving ? ' leaving' : ''}`}>{t.text}</div>)}
      </div>

      <div className="page-head">
        <div>
          <h1 className="page-title reveal">Chỉnh cầu — Long Tu</h1>
          <p className="page-sub reveal d1">
            Long Tu hai bên bốn lá của cổng Hitclub · Go88: ba vòng cược, mỗi vòng lật thêm một lá mỗi bên, lá thứ tư lật ở kết quả.
            Cần gạt chỉ đổi được <b>lá cuối mỗi bên</b> — ba lá đầu đã lật và đã được cược theo hệ số của chúng — nên thế bài quá lệch
            thì kết quả đặt <b>không áp được ván này</b> và nằm chờ ván sau. Auto thua đặt ở trang Auto thua.
          </p>
        </div>
        <div className="page-actions reveal d2">
          <span className="lt-gn"><small>Phiên</small>#{round?.counter ?? '—'}</span>
        </div>
      </div>

      <div className="lt-top">
        <div className="lt-left">
          <div className="card card-pad reveal d2">
            <div className="lt-rail" aria-label="Pha của ván">
              {STEPS.map((name, i) => {
                const state = !phase ? '' : phase.voided ? (i < TURNS ? 'done' : '') : i < phase.index || phase.waiting ? 'done' : i === phase.index ? 'now' : ''
                return <span key={name} className={`lt-step ${state}`}>{name}{state === 'now' && left !== null ? <b> {left}s</b> : null}</span>
              })}
            </div>
            <div className="lt-result">{result(round, phase?.voided ?? false)}</div>
            {board(round, table)}
            <div className="lt-foot">
              <span>Cược <b>{money(stake)}</b></span>
              <span><b>{round?.players ?? 0}</b> người chơi thật</span>
              {round ? <span className="lt-dim">{STATUSES[round.status] ?? round.status}</span> : null}
            </div>
          </div>

          <div className="card card-pad reveal d3">
            <div className="card-head"><h3>Các ván trước</h3><span className="sub">{table?.history.length ?? 0} ván gần nhất · viền vàng: cần gạt</span></div>
            <div className="lt-road">
              {(table?.history ?? []).slice(0, ROAD_SHOWN).map((h) => (
                <span
                  key={h.counter}
                  className={`lt-dot w${h.result}${steered(h.source) ? ' steered' : ''}`}
                  title={`Ván #${h.counter}: ${sideName(h.result)}${steered(h.source) ? ` — ${SOURCES[h.source] ?? h.source}` : ''}`}
                >
                  <i />
                </span>
              ))}
            </div>
            <div className="table-wrap lt-history">
              <table className="tbl compact">
                <thead>
                  <tr><th>Ván</th><th>Kết quả</th><th>Bài</th><th className="num">Người</th><th className="num">Thu</th><th className="num">Trả</th><th className="num">Nhà cái</th></tr>
                </thead>
                <tbody>
                  {(table?.history ?? []).slice(0, TABLE_SHOWN).map((h) => (
                    <tr key={h.counter}>
                      <td>
                        <button type="button" className="lt-link" onClick={() => { setLookup(`${h.counter}`); void lookRound(h.counter) }}>
                          #{h.counter}
                        </button>
                        {steered(h.source) ? <small className="lt-lever">{SOURCES[h.source] ?? h.source}</small> : null}
                      </td>
                      <td><Side side={h.result} named /></td>
                      <td>
                        <div className="lt-hand"><Side side={1} />{h.blue.map((code, i) => <Card key={i} code={code} />)}</div>
                        <div className="lt-hand"><Side side={2} />{h.red.map((code, i) => <Card key={i} code={code} />)}</div>
                      </td>
                      <td className="num">{h.players}</td>
                      <td className="num">{money(h.stake)}</td>
                      <td className="num">{money(h.returned)}</td>
                      <td className={`num ${netClass(h.stake - h.returned)}`}>{signed(h.stake - h.returned)}</td>
                    </tr>
                  ))}
                  {(table?.history.length ?? 0) === 0 ? <tr><td colSpan={7} className="lt-dim">Chưa có ván đã trả thưởng.</td></tr> : null}
                </tbody>
              </table>
            </div>
          </div>

          <div className="card card-pad reveal d3">
            <div className="card-head"><h3>Người cược thật</h3><span className="sub">{round ? `ván #${round.counter} · ${table?.bettors.length ?? 0} người` : '—'}</span></div>
            {bettors(table?.bettors ?? [])}
          </div>

          <div className="card card-pad reveal d3">
            <div className="card-head"><h3>Xem lại một ván</h3><span className="sub">bài, kết quả, nguồn, người cược thật</span></div>
            <form className="lt-lookup" onSubmit={(e) => { e.preventDefault(); void lookRound(Number.parseInt(lookup.trim(), 10)) }}>
              <input className="input" inputMode="numeric" placeholder="Số ván" value={lookup} onChange={(e) => setLookup(e.target.value)} />
              <button type="submit" className="btn sm">Xem</button>
              {looked ? <button type="button" className="btn sm" onClick={() => setLooked(null)}>Đóng</button> : null}
            </form>
            {looked?.round ? (
              <div className="lt-looked">
                <div className="lt-dim">Ván #{looked.round.counter} · {STATUSES[looked.round.status] ?? looked.round.status}</div>
                <div className="lt-result">{result(looked.round, looked.round.status === 4 || looked.round.status === 5)}</div>
                {board(looked.round, looked)}
                {bettors(looked.bettors)}
              </div>
            ) : null}
          </div>
        </div>

        <div className="lt-right">
          <div className="card card-pad reveal d2">
            <div className="card-head"><h3>Đặt kết quả</h3><span className="sub">áp lúc khoá cược</span></div>
            {pending ? (
              <div className="lt-pending">
                <Side side={pending.result} named />
                <div className="lt-pending-line">
                  <div>
                    <b>Đang chờ khoá cược</b>
                    <div className="lt-dim">{pending.createdBy}{pending.note ? ` · ${pending.note}` : ''}</div>
                    {pending.missed > 0
                      ? <div className="lt-miss">Đã lỡ {pending.missed} ván: thế bài không cho bên này thắng. Lệnh vẫn chờ ván sau.</div>
                      : null}
                  </div>
                  <button type="button" className="btn sm" disabled={busy} onClick={() => void clearCau()}>Huỷ</button>
                </div>
              </div>
            ) : null}
            <div className="lt-picker">
              {RESULT_IDS.map((side) => {
                const w = weighed.get(side)
                return (
                  <button
                    type="button"
                    key={side}
                    className={`lt-pick w${side}${chosen === side ? ' on' : ''}${w?.reachable === false ? ' out' : ''}`}
                    title={w?.reachable === false ? `Ván này không thể cho ${sideName(side)}` : sideName(side)}
                    aria-label={sideName(side)}
                    aria-pressed={chosen === side}
                    onClick={() => setChosen((s) => (s === side ? null : side))}
                  >
                    <i />
                    <b>{sideName(side)}</b>
                    <small className={w ? netClass(w.houseNet) : 'lt-dim'}>{w ? signed(w.houseNet) : '—'}</small>
                    <em>{w?.reachable === true ? 'áp được' : w?.reachable === false ? 'không áp được' : 'chưa rõ'}</em>
                  </button>
                )
              })}
            </div>
            <div className="lt-preview">
              {weigh ? (
                <>
                  <span>Nhà cái <b className={netClass(weigh.houseNet)}>{signed(weigh.houseNet)}</b></span>
                  <span className="lt-dim">trả {money(weigh.paid)} / thu {money(round?.staked ?? 0)}</span>
                  {weigh.reachable === false ? <span className="lt-miss">Ván đang chạy không thể cho {sideName(chosen ?? 0)}: lệnh sẽ nằm chờ ván sau.</span> : null}
                  {weigh.reachable === null ? <span className="lt-dim">Còn chờ đủ ba lá mỗi bên mới biết ván này có áp được không.</span> : null}
                </>
              ) : <span className="lt-dim">Chọn bên thắng (hoặc hoà).</span>}
            </div>
            <input className="input" placeholder="Ghi chú (không bắt buộc)" maxLength={NOTE_MAX} value={note} onChange={(e) => setNote(e.target.value)} />
            <button type="button" className="btn lt-go" disabled={busy || chosen === null} onClick={() => void setCau()}>
              {chosen === null ? 'Chọn bên thắng' : 'Đặt kết quả'}
            </button>
            <p className="lt-hint">
              Lệnh áp vào lúc khoá cược của ván kế tiếp: máy đổi lá cuối mỗi bên sao cho ra đúng bên đã chọn. Không cặp lá nào làm được
              (thế bài lệch quá) thì ván đó ra theo bài rút, lệnh đếm thêm một lần lỡ và chờ tiếp. Ba lá đầu mỗi bên và sáu hệ số không
              bao giờ đổi.
            </p>
          </div>

          <div className="card card-pad reveal d3">
            <div className="card-head"><h3>Lệnh đã đặt</h3><span className="sub">10 lệnh gần nhất</span></div>
            <div className="lt-sets">
              {(table?.sets ?? []).map((s) => (
                <div key={s.id} className={`lt-set s${s.status}`}>
                  <Side side={s.result} named />
                  <b>{SET_STATES[s.status] ?? s.status}</b>
                  {s.appliedCounter !== null ? <span>ván #{s.appliedCounter}</span> : null}
                  {s.missed > 0 ? <span className="lt-miss">lỡ {s.missed} ván</span> : null}
                  <span className="lt-dim">{s.createdBy}{s.note ? ` · ${s.note}` : ''}</span>
                </div>
              ))}
              {(table?.sets.length ?? 0) === 0 ? <span className="lt-dim">Chưa có lệnh nào.</span> : null}
            </div>
          </div>
        </div>
      </div>
    </div>
  )
}
