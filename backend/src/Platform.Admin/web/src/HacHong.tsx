import { useEffect, useMemo, useRef, useState } from 'react'
import type { ReactNode } from 'react'
import * as api from './api'
import './hachong.css'

// Chỉnh cầu — Hắc Hồng 610 (the gen-B portals' three cards on nine entries; docs/cong/go88/HOP-DONG-HAC-HONG.md), a copy of Tam Hoa's page.
// The round running — its phases, the three cards shown and where they came from (hidden until the bets close: the board never gives the hand
// drawn at the open, V922), the entries they pay, the real money on each entry beside what the virtual table shows (V975) — then the set result:
// three cards, laid at the next close (§8.3), with what they would leave the house (the game's own rules, worked out by the server:
// HacHongResultAdmin); the jackpot and its pop on a SUIT (§8.4); the last rounds, a round by its number, the real bettors. Auto-lose itself is on
// the Auto thua page.
const GID = 610
const POLL_MS = 2000
const TICK_MS = 500
const NOTE_MAX = 500
const ROAD_SHOWN = 60
const TABLE_SHOWN = 20
const DEALT = 3
// The ask function's own guard (V922): an ask needs a second before the close; the page adds a little for the way there.
const LAST_MS = 1300

// A card is rank × 4 + suit (contract §1): rank 0 ace … 12 king, suit 0 bích · 1 nhép · 2 rô · 3 cơ.
const RANKS: ReadonlyArray<string> = ['A', '2', '3', '4', '5', '6', '7', '8', '9', '10', 'J', 'Q', 'K']
const SUITS: ReadonlyArray<{ sym: string; name: string; red: boolean }> = [
  { sym: '♠', name: 'Bích', red: false },
  { sym: '♣', name: 'Nhép', red: false },
  { sym: '♦', name: 'Rô', red: true },
  { sym: '♥', name: 'Cơ', red: true },
]

// The nine entries by the client's own eid, with the rate printed on the felt (contract §2); the suit ones are 5..8, in suit order.
const ENTRIES: ReadonlyArray<{ id: number; name: string; rate: string; wide?: boolean; suit?: number }> = [
  { id: 0, name: 'Đỏ', rate: '1:2', wide: true },
  { id: 1, name: 'Đen', rate: '1:2', wide: true },
  { id: 2, name: 'Sảnh', rate: '1:28' },
  { id: 3, name: 'Đôi', rate: '1:5.5' },
  { id: 4, name: 'Thùng', rate: '1:19' },
  { id: 5, name: 'Bích', rate: '1:1.68', suit: 0 },
  { id: 6, name: 'Nhép', rate: '1:1.68', suit: 1 },
  { id: 7, name: 'Rô', rate: '1:1.68', suit: 2 },
  { id: 8, name: 'Cơ', rate: '1:1.68', suit: 3 },
]
// 🔴 Only a suit entry pops: the pop deals a straight flush of that suit, which pays four entries at once (§8.4).
const POP_ENTRIES: ReadonlyArray<number> = [5, 6, 7, 8]
const STEPS: ReadonlyArray<string> = ['Đặt cược', 'Chia bài', 'Trả thưởng']
// Where the cards shown came from (game.hachong_round.result_source): the draw is no lever.
const SOURCES: Record<number, string> = { 1: 'Rút', 2: 'Chỉnh cầu', 3: 'Auto thua', 4: 'Nổ hũ' }
const ASKS: Record<number, string> = { 1: 'Chờ đóng cược', 2: 'Đã nổ', 3: 'Đã huỷ' }
const STATUSES: Record<number, string> = { 1: 'Đang nhận cược', 2: 'Đã khoá cược', 3: 'Đã trả thưởng', 4: 'Đã hoàn tiền', 5: 'Đang hoàn tiền' }
const LABELS: Record<number, { name: string; cls: string }> = {
  1: { name: 'USER', cls: 'user' },
  2: { name: 'BOT', cls: 'bot' },
  3: { name: 'CROWD', cls: 'crowd' },
  5: { name: 'ADMIN', cls: 'admin' },
  6: { name: 'TEST', cls: 'test' },
  7: { name: 'VIP', cls: 'vip' },
}

type Toast = { id: number; kind: 'ok' | 'err' | 'info'; text: string; leaving?: boolean }
type Table = api.HacHongTable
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
  return n > 0 ? 'hh-up' : n < 0 ? 'hh-down' : 'hh-dim'
}

function entryName(entry: number): string {
  return ENTRIES.find((e) => e.id === entry)?.name ?? `${entry}`
}

function rankOf(card: number): number {
  return Math.floor(card / SUITS.length)
}

function suitOf(card: number): number {
  return card % SUITS.length
}

function cardName(card: number): string {
  return `${RANKS[rankOf(card)]}${SUITS[suitOf(card)].sym}`
}

/** A lever's mark: the draw is none. */
function steered(source: number | null): boolean {
  return source !== null && source !== 1
}

/** Where the round stands at `now` (the database's clock): betting up to the close, the deal up to the settlement, the payout up to the end. */
function phaseOf(round: Round, now: number): { index: number; to: number; waiting: boolean; voided: boolean } {
  const times = [round.opensAt, round.closesAt, round.settlesAt, round.endsAt].map((t) => Date.parse(t))
  if (round.status === 4 || round.status === 5) {
    return { index: 1, to: times[1], waiting: false, voided: true }
  }
  let index = times.findIndex((t, i) => i > 0 && now < t) - 1
  if (index < 0) index = now < times[0] ? 0 : 3
  if (round.status === 1 && index > 0) index = 0
  if (round.status === 2 && index > 1) index = 1
  if (index >= 3) return { index: 2, to: times[3], waiting: true, voided: false }
  return { index, to: times[index + 1], waiting: false, voided: false }
}

/** One card face: its rank and its suit, red suits in red. */
function Card({ card, small }: { card: number; small?: boolean }): ReactNode {
  const suit = SUITS[suitOf(card)]
  return (
    <span className={`hh-card${small ? ' sm' : ''}${suit.red ? ' red' : ''}`} title={`${RANKS[rankOf(card)]} ${suit.name}`}>
      <b>{RANKS[rankOf(card)]}</b>
      <i>{suit.sym}</i>
    </span>
  )
}

/** The three cards of a round, in the order the dealer turns them. */
function Hand({ cards, small }: { cards: readonly number[]; small?: boolean }): ReactNode {
  return <span className="hh-hand">{cards.map((card, i) => <Card key={i} card={card} small={small} />)}</span>
}

/** The entries a hand pays, as chips. */
function Won({ entries }: { entries: readonly number[] }): ReactNode {
  return (
    <span className="hh-won">
      {entries.map((e) => <b key={e} className={`e${e}`}>{entryName(e)}</b>)}
    </span>
  )
}

export default function HacHong({ onExpired }: { onExpired: () => void }): ReactNode {
  const [table, setTable] = useState<Table | null>(null)
  const [offset, setOffset] = useState(0)
  const [now, setNow] = useState(() => Date.now())
  const [chosen, setChosen] = useState<number[]>([])
  const [rank, setRank] = useState<number | null>(null)
  const [suit, setSuit] = useState(0)
  const [preview, setPreview] = useState<api.HacHongPreview | null>(null)
  const [note, setNote] = useState('')
  const [popNote, setPopNote] = useState('')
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
      const r = await api.getHacHongTable(GID)
      if (!alive) return
      if (r.ok) {
        // The database's clock, as the countdowns run on it: its now, half the round trip later.
        setOffset(Date.parse(r.value.now) - (asked + Date.now()) / 2)
        setTable(r.value)
        if (!picked.current && r.value.pending) setChosen(r.value.pending.cards)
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

  // What the chosen cards would do, asked again whenever they, the round or the money on the table change.
  const moneyKey = useMemo(
    () => JSON.stringify([table?.round?.counter, table?.round?.status, table?.entries.map((e) => e.stake)]),
    [table],
  )
  useEffect(() => {
    if (chosen.length !== DEALT) {
      setPreview(null)
      return
    }
    let alive = true
    void api.previewHacHong(GID, chosen).then((r) => {
      if (!alive) return
      if (r.ok) setPreview(r.value)
      else if (r.status === 401) onExpired()
    })
    return () => { alive = false }
  }, [chosen, moneyKey, onExpired])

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
  const askable = round?.status === 1 && clock < Date.parse(round.closesAt) - LAST_MS
  const stakes = useMemo(() => new Map((table?.entries ?? []).map((e) => [e.entry, e])), [table])
  const guests = useMemo(() => new Map((table?.virtual?.entries ?? []).map((e) => [e.gate, e])), [table])
  const stake = (table?.entries ?? []).reduce((s, e) => s + e.stake, 0)
  const pending = table?.pending ?? null
  const jackpot = table?.jackpot ?? null
  const won = useMemo(() => new Set(round?.winningEntries ?? []), [round])

  /** Adds the card now chosen by rank and suit to the hand, up to three; a card already in it is taken out instead. */
  function addCard(): void {
    if (rank === null) return
    const card = rank * SUITS.length + suit
    setChosen((hand) => (hand.includes(card) ? hand.filter((c) => c !== card) : hand.length >= DEALT ? hand : [...hand, card]))
    setRank(null)
  }

  async function setCau(): Promise<void> {
    if (chosen.length !== DEALT) return
    setBusy(true)
    const r = await api.setHacHongResult(GID, chosen, note.trim() === '' ? null : note.trim().slice(0, NOTE_MAX))
    setBusy(false)
    if (r.ok) {
      toast('ok', `Đã đặt ${chosen.map(cardName).join(' ')} — áp lúc chốt cược ${open ? `ván #${round?.counter}` : 'ván kế'}.`)
      setNote('')
      setReload((x) => x + 1)
    } else if (r.status === 401) onExpired()
    else if (r.error === 'disabled') toast('err', 'Chỉ đặt được khi đăng ký đóng.')
    else if (r.error === 'forbidden') toast('err', 'Cần quyền Super Admin.')
    else toast('err', 'Không đặt được kết quả.')
  }

  async function clearCau(): Promise<void> {
    setBusy(true)
    const r = await api.clearHacHongResult(GID)
    setBusy(false)
    if (r.ok) { toast('info', 'Đã huỷ kết quả chờ.'); setReload((x) => x + 1) }
    else if (r.status === 401) onExpired()
    else toast('err', 'Không huỷ được.')
  }

  async function askPop(entry: number): Promise<void> {
    setBusy(true)
    const r = await api.askHacHongJackpot(GID, entry, popNote.trim() === '' ? null : popNote.trim().slice(0, NOTE_MAX))
    setBusy(false)
    if (!r.ok) {
      if (r.status === 401) onExpired()
      else if (r.error === 'disabled') toast('err', 'Hũ Hắc Hồng đang tắt (Jackpot:Games:610:Enabled), hoặc đăng ký đang mở.')
      else if (r.error === 'forbidden') toast('err', 'Cần quyền Super Admin.')
      else toast('err', 'Không hẹn nổ được.')
      return
    }
    const at = `ván #${r.value.gn ?? round?.counter ?? '—'}`
    const name = entryName(entry)
    if (r.value.status === 'asked') {
      toast('ok', `Đã hẹn nổ hũ cửa ${name} ở ${at}: lúc đóng cược, ba lá là sảnh đồng chất ${name}; hũ chia cho người cược ${name} theo tiền cược.`)
      setPopNote('')
      setReload((x) => x + 1)
      return
    }
    switch (r.value.reason) {
      case 'forced':
        toast('err', `${at} đã có kết quả đặt: huỷ kết quả chờ trước nếu muốn nổ hũ.`)
        break
      case 'standing':
        toast('info', `${at} đã có lệnh nổ.`)
        break
      case 'closed':
        toast('err', 'Không có ván đang nhận cược (hoặc còn dưới 1 giây): chờ ván mới.')
        break
      case 'gate':
        toast('err', 'Hũ chỉ nổ được ở cửa chất: Bích, Nhép, Rô, Cơ.')
        break
      case 'no_pool':
        toast('err', 'Hắc Hồng chưa có hũ.')
        break
      default:
        toast('err', 'Không hẹn nổ được.')
    }
  }

  async function lookRound(counter: number): Promise<void> {
    if (!Number.isSafeInteger(counter) || counter < 1) {
      toast('err', 'Nhập số ván (từ 1).')
      return
    }
    const r = await api.getHacHongTable(GID, counter)
    if (r.ok) {
      if (r.value.round === null) toast('info', `Không có ván #${counter}.`)
      setLooked(r.value.round === null ? null : r.value)
    } else if (r.status === 401) onExpired()
    else toast('err', 'Không đọc được ván.')
  }

  const result = (r: Round | null, voided: boolean): ReactNode => {
    if (!r) return <span className="hh-dim">Chưa có ván.</span>
    if (voided) return <span className="hh-void">Ván hoàn tiền</span>
    if (r.cards === null) return <span className="hh-dim">Ba lá chỉ hiện khi ván đã khoá cược.</span>
    return (
      <>
        <div className="hh-result-hand">
          <Hand cards={r.cards} />
          <Won entries={r.winningEntries ?? []} />
        </div>
        <div className="hh-result-line">
          {r.houseNet !== undefined ? <span className={netClass(r.houseNet)}>nhà cái {signed(r.houseNet)}</span> : null}
          {r.straightFlush ? <small className="hh-sf" title="Sảnh đồng chất">Sảnh đồng chất</small> : null}
          {steered(r.lever) ? <small className={r.lever === 4 ? 'hh-jp' : 'hh-lever'} title="Cần gạt đã chọn ba lá này">{SOURCES[r.lever ?? 0] ?? r.lever}</small> : null}
        </div>
      </>
    )
  }

  const bettors = (rows: Table['bettors']): ReactNode => (
    <div className="table-wrap">
      <table className="tbl compact">
        <thead>
          <tr><th>Người chơi · IP</th><th className="num">Số dư</th><th>Cửa</th><th className="num">Trả</th><th className="num">Lãi/lỗ đời</th></tr>
        </thead>
        <tbody>
          {rows.map((b) => (
            <tr key={b.id}>
              <td>
                <b>{b.name}</b> <span className={`hh-label ${LABELS[b.effLabel]?.cls ?? ''}`}>{LABELS[b.effLabel]?.name ?? b.effLabel}</span>
                <div className="hh-dim">{b.username}{b.ip ? ` · ${b.ip}` : ''}</div>
              </td>
              <td className="num">{money(b.balance)}</td>
              <td>
                <b>{money(b.stake)}</b>
                <div className="hh-chips">{b.entries.map((e) => <span key={e.entry} className={`hh-chip-line e${e.entry}`}>{entryName(e.entry)} {short(e.stake)}</span>)}</div>
              </td>
              <td className="num">{b.returned === null ? '—' : money(b.returned)}</td>
              <td className={`num ${netClass(b.pnl)}`}>{signed(b.pnl)}</td>
            </tr>
          ))}
          {rows.length === 0 ? <tr><td colSpan={5} className="hh-dim">Chưa có người cược thật trong ván này.</td></tr> : null}
        </tbody>
      </table>
    </div>
  )

  return (
    <div className="hh-page">
      <div className="toasts">
        {toasts.map((t) => <div key={t.id} className={`toast ${t.kind}${t.leaving ? ' leaving' : ''}`}>{t.text}</div>)}
      </div>

      <div className="page-head">
        <div>
          <h1 className="page-title reveal">Chỉnh cầu — Hắc Hồng</h1>
          <p className="page-sub reveal d1">
            Hắc Hồng ba lá × 9 cửa của cổng Hitclub · Go88. Tiền thật từng cửa, tiền khách ảo để riêng; đặt ba lá, áp lúc chốt cược tới. Ván bị cần
            gạt chọn mang dấu nguồn; chuỗi kết quả của nó chỉ khớp mã băm đã công bố khi ba lá đặt trùng ba lá rút lúc mở. Auto thua đặt ở trang Auto thua.
          </p>
        </div>
        <div className="page-actions reveal d2">
          <span className="hh-gn"><small>Phiên</small>#{round?.counter ?? '—'}</span>
        </div>
      </div>

      <div className="hh-top">
        <div className="hh-left">
          <div className="card card-pad reveal d2">
            <div className="hh-rail" aria-label="Pha của ván">
              {STEPS.map((name, i) => {
                const state = !phase ? '' : phase.voided ? (i < 1 ? 'done' : '') : i < phase.index || phase.waiting ? 'done' : i === phase.index ? 'now' : ''
                return <span key={name} className={`hh-step ${state}`}>{name}{state === 'now' && left !== null ? <b> {left}s</b> : null}</span>
              })}
            </div>
            <div className="hh-result">{result(round, phase?.voided ?? false)}</div>

            <div className="hh-board">
              {ENTRIES.map((entry) => {
                const e = stakes.get(entry.id)
                const g = guests.get(entry.id)
                const has = (e?.stake ?? 0) > 0
                return (
                  <div
                    key={entry.id}
                    className={`hh-box e${entry.id}${entry.wide ? ' wide' : ''}${has ? ' has' : ''}${won.has(entry.id) ? ' won' : ''}`}
                    title={e ? `${e.players} người thật${e.pays === undefined ? '' : ` · trả ${money(e.pays)} nếu về`}` : undefined}
                  >
                    <span className="hh-box-name">{entry.suit === undefined ? entry.name : `${SUITS[entry.suit].sym} ${entry.name}`}</span>
                    <small className="hh-rate">{entry.rate}</small>
                    <b>{has && e ? short(e.stake) : '—'}</b>
                    {g && g.stake > 0 ? <span className="hh-ghost" title={`${g.people} khách ảo`}>ảo {short(g.stake)}</span> : null}
                  </div>
                )
              })}
            </div>

            <div className="hh-foot">
              <span>Cược thật <b>{money(stake)}</b></span>
              <span><b>{round?.players ?? 0}</b> người chơi thật</span>
              {table?.virtual ? <span className="hh-dim">{table.virtual.people} khách ảo tại bàn</span> : null}
              {round ? <span className="hh-dim">{STATUSES[round.status] ?? round.status}</span> : null}
            </div>
          </div>

          <div className="card card-pad reveal d3">
            <div className="card-head"><h3>Các ván trước</h3><span className="sub">{table?.history.length ?? 0} ván gần nhất · viền vàng: cần gạt · viền đỏ: nổ hũ</span></div>
            <div className="hh-road">
              {(table?.history ?? []).slice(0, ROAD_SHOWN).map((h) => (
                <span
                  key={h.counter}
                  className={`hh-dot ${h.winningEntries.includes(1) ? 'black' : 'red'}${h.lever === 4 ? ' jp' : steered(h.lever) ? ' steered' : ''}`}
                  title={`Ván #${h.counter}: ${h.cards.map(cardName).join(' ')}${steered(h.lever) ? ` — ${SOURCES[h.lever ?? 0] ?? h.lever}` : ''}`}
                >
                  <i>{h.winningEntries.includes(1) ? 'Đ' : 'H'}</i>
                </span>
              ))}
            </div>
            <div className="table-wrap hh-history">
              <table className="tbl compact">
                <thead>
                  <tr><th>Ván</th><th>Ba lá</th><th>Cửa về</th><th className="num">Người</th><th className="num">Thu</th><th className="num">Trả</th><th className="num">Nhà cái</th></tr>
                </thead>
                <tbody>
                  {(table?.history ?? []).slice(0, TABLE_SHOWN).map((h) => (
                    <tr key={h.counter}>
                      <td>
                        <button type="button" className="hh-link" onClick={() => { setLookup(`${h.counter}`); void lookRound(h.counter) }}>
                          #{h.counter}
                        </button>
                        {steered(h.lever) ? <small className={h.lever === 4 ? 'hh-jp' : 'hh-lever'}>{SOURCES[h.lever ?? 0] ?? h.lever}</small> : null}
                      </td>
                      <td><Hand cards={h.cards} small /></td>
                      <td><Won entries={h.winningEntries} /></td>
                      <td className="num">{h.players}</td>
                      <td className="num">{money(h.stake)}</td>
                      <td className="num">{money(h.returned)}</td>
                      <td className={`num ${netClass(h.stake - h.returned)}`}>{signed(h.stake - h.returned)}</td>
                    </tr>
                  ))}
                  {(table?.history.length ?? 0) === 0 ? <tr><td colSpan={7} className="hh-dim">Chưa có ván đã trả thưởng.</td></tr> : null}
                </tbody>
              </table>
            </div>
          </div>

          <div className="card card-pad reveal d3">
            <div className="card-head"><h3>Người cược thật</h3><span className="sub">{round ? `ván #${round.counter} · ${table?.bettors.length ?? 0} người` : '—'}</span></div>
            {bettors(table?.bettors ?? [])}
          </div>

          <div className="card card-pad reveal d3">
            <div className="card-head"><h3>Xem lại một ván</h3><span className="sub">ba lá, nguồn, người cược thật</span></div>
            <form className="hh-lookup" onSubmit={(e) => { e.preventDefault(); void lookRound(Number.parseInt(lookup.trim(), 10)) }}>
              <input className="input" inputMode="numeric" placeholder="Số ván" value={lookup} onChange={(e) => setLookup(e.target.value)} />
              <button type="submit" className="btn sm">Xem</button>
              {looked ? <button type="button" className="btn sm" onClick={() => setLooked(null)}>Đóng</button> : null}
            </form>
            {looked?.round ? (
              <div className="hh-looked">
                <div className="hh-dim">Ván #{looked.round.counter} · {STATUSES[looked.round.status] ?? looked.round.status}</div>
                <div className="hh-result">{result(looked.round, looked.round.status === 4 || looked.round.status === 5)}</div>
                {bettors(looked.bettors)}
              </div>
            ) : null}
          </div>
        </div>

        <div className="hh-right">
          <div className="card card-pad reveal d2">
            <div className="card-head"><h3>Đặt kết quả</h3><span className="sub">ba lá, áp lúc chốt cược</span></div>
            {pending ? (
              <div className="hh-pending">
                <Hand cards={pending.cards} small />
                <Won entries={pending.winningEntries} />
                <div className="hh-pending-line">
                  <div>
                    <b>Đang chờ chốt cược</b>
                    <div className="hh-dim">{pending.createdBy}{pending.note ? ` · ${pending.note}` : ''} · nhà cái {signed(pending.houseNet)}</div>
                  </div>
                  <button type="button" className="btn sm" disabled={busy} onClick={() => void clearCau()}>Huỷ</button>
                </div>
              </div>
            ) : null}

            <div className="hh-slots" aria-label="Ba lá đã chọn">
              {[0, 1, 2].map((i) => (
                chosen[i] === undefined
                  ? <span key={i} className="hh-slot empty">{i + 1}</span>
                  : (
                    <button
                      key={i}
                      type="button"
                      className="hh-slot"
                      title={`Bỏ ${cardName(chosen[i])}`}
                      aria-label={`Bỏ lá ${cardName(chosen[i])}`}
                      onClick={() => setChosen((hand) => hand.filter((_, at) => at !== i))}
                    >
                      <Card card={chosen[i]} />
                    </button>
                  )
              ))}
              {chosen.length > 0 ? <button type="button" className="btn sm" onClick={() => setChosen([])}>Xoá hết</button> : null}
            </div>

            <div className="hh-suits">
              {SUITS.map((s, i) => (
                <button
                  type="button"
                  key={i}
                  className={`hh-suit${s.red ? ' red' : ''}${suit === i ? ' on' : ''}`}
                  aria-pressed={suit === i}
                  onClick={() => setSuit(i)}
                >
                  <b>{s.sym}</b>
                  <span>{s.name}</span>
                </button>
              ))}
            </div>
            <div className="hh-ranks">
              {RANKS.map((name, r) => {
                const card = r * SUITS.length + suit
                const taken = chosen.includes(card)
                return (
                  <button
                    type="button"
                    key={name}
                    className={`hh-rank${taken ? ' taken' : ''}${rank === r ? ' on' : ''}`}
                    aria-pressed={rank === r}
                    disabled={chosen.length >= DEALT && !taken}
                    onClick={() => setRank(r)}
                  >
                    {name}
                  </button>
                )
              })}
            </div>
            <button
              type="button"
              className="btn sm hh-add"
              disabled={rank === null || (chosen.length >= DEALT && !chosen.includes(rank * SUITS.length + suit))}
              onClick={() => addCard()}
            >
              {rank === null
                ? 'Chọn chất và hạng'
                : chosen.includes(rank * SUITS.length + suit)
                  ? `Bỏ ${RANKS[rank]}${SUITS[suit].sym}`
                  : `Thêm ${RANKS[rank]}${SUITS[suit].sym}`}
            </button>

            <div className="hh-preview">
              {preview ? (
                <>
                  <Won entries={preview.winningEntries} />
                  <span>Nhà cái <b className={netClass(preview.houseNet)}>{signed(preview.houseNet)}</b></span>
                  <span className="hh-dim">trả {money(preview.returned)} / thu {money(preview.staked)}</span>
                  {preview.straightFlush ? <span className="hh-warn">Sảnh đồng chất đặt tay KHÔNG nổ hũ — muốn nổ thì dùng nút nổ hũ.</span> : null}
                </>
              ) : <span className="hh-dim">Chọn đủ ba lá.</span>}
            </div>
            <input className="input" placeholder="Ghi chú (không bắt buộc)" maxLength={NOTE_MAX} value={note} onChange={(e) => setNote(e.target.value)} />
            <button type="button" className="btn hh-go" disabled={busy || chosen.length !== DEALT} onClick={() => void setCau()}>
              {chosen.length === DEALT ? 'Đặt kết quả' : `Chọn ${DEALT - chosen.length} lá nữa`}
            </button>
          </div>

          <div className="card card-pad reveal d3">
            <div className="card-head"><h3>Hũ Hắc Hồng</h3><span className="sub">nổ = sảnh đồng chất của chất đã chọn</span></div>
            {jackpot ? (
              <>
                <div className="hh-pot"><b>{money(jackpot.amount)}</b><span className="hh-dim">mầm {short(jackpot.seed)} · góp {jackpot.contributionBps / 100}% tiền cược{jackpot.cap ? ` · trần ${short(jackpot.cap)}` : ''}</span></div>
                <div className="hh-pop">
                  {POP_ENTRIES.map((entry) => {
                    const s = ENTRIES.find((e) => e.id === entry)
                    return (
                      <button
                        type="button"
                        key={entry}
                        className={`hh-suit${s?.suit !== undefined && SUITS[s.suit].red ? ' red' : ''}`}
                        title={`Nổ hũ cửa ${entryName(entry)}`}
                        aria-label={`Nổ hũ cửa ${entryName(entry)}`}
                        disabled={busy || !askable}
                        onClick={() => void askPop(entry)}
                      >
                        <b>{s?.suit === undefined ? '' : SUITS[s.suit].sym}</b>
                        <span>{entryName(entry)}</span>
                      </button>
                    )
                  })}
                </div>
                <input className="input" placeholder="Ghi chú lệnh nổ (không bắt buộc)" maxLength={NOTE_MAX} value={popNote} onChange={(e) => setPopNote(e.target.value)} />
                <p className="hh-hint">
                  Lệnh áp vào ván đang nhận cược (trước khi khoá cược hơn 1 giây). Chỉ nổ được ở bốn cửa chất: sảnh đồng chất trả cả đỏ-hoặc-đen,
                  sảnh, thùng và chất đó cùng lúc. Có kết quả đặt đang chờ thì kết quả đặt đi trước. Công tắc hũ (Jackpot:Games:610:Enabled) đang
                  tắt thì lệnh bị từ chối.
                </p>
                <div className="hh-asks">
                  {jackpot.asks.map((a) => (
                    <div key={a.id} className={`hh-ask s${a.status}`}>
                      <b className={`e${a.gate}`}>{entryName(a.gate)}</b>
                      <span>ván #{a.gn}</span>
                      <b>{ASKS[a.status] ?? a.status}</b>
                      {a.amount !== null ? <span>{money(a.amount)} · {a.realShares} người thật nhận {money(a.realPaid)}</span> : null}
                      <span className="hh-dim">{a.askedBy}{a.reason ? ` · ${a.reason}` : ''}{a.note ? ` · ${a.note}` : ''}</span>
                    </div>
                  ))}
                  {jackpot.asks.length === 0 ? <span className="hh-dim">Chưa có lệnh nổ.</span> : null}
                </div>
              </>
            ) : <span className="hh-dim">Hắc Hồng chưa có hũ.</span>}
          </div>
        </div>
      </div>
    </div>
  )
}
