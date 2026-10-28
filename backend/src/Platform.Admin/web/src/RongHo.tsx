import { useEffect, useRef, useState } from 'react'
import type { ReactNode } from 'react'
import * as api from './api'
import './baucua.css'

// Rồng Hổ (gid 507): one table. A card kind is 4 × (rank − 1) + suit (Games.RongHo.Card): rank 1 = A (the lowest) … 13 = K;
// suit 0 bích · 1 tép (black) · 2 rô · 3 cơ (red). Gates 1..7 and coup kinds 0..4 as Games.RongHo.Gate / CoupKind.
const GID = 507
const POLL_MS = 2000
const RANKS = ['A', '2', '3', '4', '5', '6', '7', '8', '9', '10', 'J', 'Q', 'K']
const SUITS: ReadonlyArray<{ symbol: string; red: boolean }> = [
  { symbol: '♠', red: false },
  { symbol: '♣', red: false },
  { symbol: '♦', red: true },
  { symbol: '♥', red: true },
]
const GATES: ReadonlyArray<{ gate: number; name: string }> = [
  { gate: 1, name: 'Rồng' },
  { gate: 3, name: 'Hòa' },
  { gate: 2, name: 'Hổ' },
  { gate: 4, name: 'Rồng Đen' },
  { gate: 6, name: 'Rồng Đỏ' },
  { gate: 5, name: 'Hổ Đen' },
  { gate: 7, name: 'Hổ Đỏ' },
]
// The jackpot pops on the three sides only, each with its gem colour (owner Q5: gold Rồng, purple Hổ, green Hòa).
const POPS: ReadonlyArray<{ gate: number; name: string; colour: string; css: string }> = [
  { gate: 1, name: 'Rồng', colour: 'vàng', css: '#d4a017' },
  { gate: 2, name: 'Hổ', colour: 'tím', css: '#7b3fa0' },
  { gate: 3, name: 'Hòa', colour: 'xanh', css: '#2e9e5b' },
]
const KINDS: ReadonlyArray<{ kind: number; name: string }> = [
  { kind: 0, name: 'Rồng thắng · lá đen' },
  { kind: 1, name: 'Rồng thắng · lá đỏ' },
  { kind: 2, name: 'Hổ thắng · lá đen' },
  { kind: 3, name: 'Hổ thắng · lá đỏ' },
  { kind: 4, name: 'Hòa' },
]

function fmt(n: number): string {
  return n.toLocaleString('vi-VN')
}
function rankOf(card: number): number {
  return Math.floor(card / 4) + 1
}
function suitOf(card: number): number {
  return card % 4
}
function cardOf(rank: number, suit: number): number {
  return 4 * (rank - 1) + suit
}
// The coup kind a pair falls in (Games.RongHo.Coup.Kind): higher rank wins, equal ranks tie whatever the suits.
function kindOf(dragon: number, tiger: number): number {
  const d = rankOf(dragon)
  const t = rankOf(tiger)
  if (d === t) return 4
  if (d > t) return SUITS[suitOf(dragon)].red ? 1 : 0
  return SUITS[suitOf(tiger)].red ? 3 : 2
}
// The gates a coup kind wins (on a tie the six others are refunded, not won).
function winningGates(kind: number): Set<number> {
  switch (kind) {
    case 0: return new Set([1, 4])
    case 1: return new Set([1, 6])
    case 2: return new Set([2, 5])
    case 3: return new Set([2, 7])
    default: return new Set([3])
  }
}

function Card({ card, label }: { card: number; label?: string }): ReactNode {
  const suit = SUITS[suitOf(card)]
  return (
    <span
      title={label}
      style={{
        display: 'inline-flex', alignItems: 'center', justifyContent: 'center', minWidth: '2.6rem', padding: '.35rem .45rem',
        borderRadius: '.4rem', border: '1px solid var(--border, #ccc)', background: '#fff', fontWeight: 700, fontSize: '1.05rem',
        color: suit.red ? '#c62828' : '#111',
      }}
    >
      {RANKS[rankOf(card) - 1]}{suit.symbol}
    </span>
  )
}

function CardPicker({ title, card, onChange }: { title: string; card: number; onChange: (c: number) => void }): ReactNode {
  const rank = rankOf(card)
  const suit = suitOf(card)
  return (
    <div style={{ marginTop: '.5rem' }}>
      <div className="bc-pick-label" style={{ marginBottom: '.25rem' }}>{title}: <Card card={card} /></div>
      <div className="bc-pickrow" style={{ flexWrap: 'wrap' }}>
        {RANKS.map((r, i) => (
          <button key={r} type="button" className={`bc-chip${rank === i + 1 ? ' on' : ''}`} onClick={() => onChange(cardOf(i + 1, suit))}>
            {r}
          </button>
        ))}
      </div>
      <div className="bc-pickrow">
        {SUITS.map((s, i) => (
          <button key={s.symbol} type="button" className={`bc-chip${suit === i ? ' on' : ''}`} style={{ color: s.red ? '#c62828' : undefined }} onClick={() => onChange(cardOf(rank, i))}>
            {s.symbol}
          </button>
        ))}
      </div>
    </div>
  )
}

type Toast = { id: number; kind: 'ok' | 'err' | 'info'; text: string; leaving?: boolean }

function describe(p: { coupKind: number | null; dragonCard: number | null; tigerCard: number | null }): string {
  if (p.coupKind !== null) return KINDS[p.coupKind].name
  if (p.dragonCard !== null && p.tigerCard !== null) {
    const card = (c: number): string => `${RANKS[rankOf(c) - 1]}${SUITS[suitOf(c)].symbol}`
    return `Rồng ${card(p.dragonCard)} · Hổ ${card(p.tigerCard)} (${KINDS[kindOf(p.dragonCard, p.tigerCard)].name})`
  }
  return '—'
}

export default function RongHo({ onExpired }: { onExpired: () => void }): ReactNode {
  const [table, setTable] = useState<api.RongHoTable | null>(null)
  const [mode, setMode] = useState<'kind' | 'cards'>('kind')
  const [popGate, setPopGate] = useState(1)
  const [kind, setKind] = useState(-1) // -1 = chưa chọn
  const [dragon, setDragon] = useState(cardOf(13, 0))
  const [tiger, setTiger] = useState(cardOf(9, 3))
  const [toasts, setToasts] = useState<Toast[]>([])
  const toastId = useRef(0)
  const [busy, setBusy] = useState(false)
  const [now, setNow] = useState(() => Date.now())
  const [reload, setReload] = useState(0)

  useEffect(() => {
    let alive = true
    async function tick(): Promise<void> {
      const t = await api.getRongHoTable(GID)
      if (!alive) {
        return
      }
      if (t.ok) {
        setTable(t.value)
      } else if (t.status === 401) {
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
    const h = window.setInterval(() => setNow(Date.now()), 1000)
    return () => window.clearInterval(h)
  }, [])

  const round = table?.round ?? null
  const open = round?.status === 1
  const closesAt = round ? new Date(round.closesAt).getTime() : 0
  const opensAt = round ? new Date(round.opensAt).getTime() : 0
  const countdown = open ? Math.max(0, Math.ceil((closesAt - now) / 1000)) : null
  const left = open && closesAt > opensAt ? Math.max(0, Math.min(1, (closesAt - now) / (closesAt - opensAt))) : open ? 1 : 0
  const gateStake = (g: number): number => table?.gates.find((x) => x.gate === g)?.stake ?? 0
  const pending = table?.pending ?? null
  const shown = round?.status === 2 && round.dragonCard !== null && round.tigerCard !== null
  const winners = shown ? winningGates(kindOf(round.dragonCard as number, round.tigerCard as number)) : new Set<number>()

  function toast(k: Toast['kind'], text: string): void {
    const id = (toastId.current += 1)
    setToasts((list) => [...list, { id, kind: k, text }])
    window.setTimeout(() => setToasts((list) => list.map((t) => (t.id === id ? { ...t, leaving: true } : t))), 3400)
    window.setTimeout(() => setToasts((list) => list.filter((t) => t.id !== id)), 3700)
  }

  async function setCau(): Promise<void> {
    const choice: api.RongHoChoice = mode === 'kind' ? { coupKind: kind } : { dragonCard: dragon, tigerCard: tiger }
    setBusy(true)
    const r = await api.setRongHoResult(GID, choice, null)
    setBusy(false)
    if (r.ok) { toast('ok', `Đã đặt cầu cho ván kế tiếp được chốt: ${describe(r.value)}`); setReload((x) => x + 1) }
    else if (r.status === 401) onExpired()
    else if (r.error === 'disabled') toast('err', 'Chỉ đặt được khi đăng ký đóng.')
    else if (r.error === 'forbidden') toast('err', 'Cần quyền Super Admin.')
    else toast('err', 'Không đặt được cầu.')
  }

  async function clearCau(): Promise<void> {
    setBusy(true)
    const r = await api.clearRongHoResult(GID)
    setBusy(false)
    if (r.ok) { toast('info', 'Đã huỷ cầu chờ.'); setReload((x) => x + 1) }
    else if (r.status === 401) onExpired()
    else toast('err', 'Không huỷ được.')
  }

  async function pop(): Promise<void> {
    const chosen = POPS.find((x) => x.gate === popGate) ?? POPS[0]
    setBusy(true)
    const r = await api.popJackpot(GID, chosen.gate, null)
    setBusy(false)
    if (r.ok) toast(r.value === 'asked' ? 'ok' : 'info', r.value === 'asked'
      ? `Đã hẹn nổ hũ cửa ${chosen.name} — ván đang chạy nổ lúc chốt cược nếu không có cược ví và không bị đặt cầu.`
      : 'Chưa nổ được (chưa có ván đang nhận cược / đã hẹn rồi).')
    else if (r.status === 401) onExpired()
    else if (r.error === 'disabled') toast('err', 'Chỉ nổ được khi đăng ký đóng.')
    else toast('err', 'Không nổ được hũ.')
  }

  return (
    <>
      <div className="page-head">
        <div>
          <h1 className="page-title reveal">Rồng Hổ — chỉnh cầu & hũ</h1>
          <p className="page-sub reveal d1">Ép kết quả ván đang chạy (áp lúc chốt cược, trước khi lật bài) và nổ hũ. Chỉ áp khi đăng ký đóng.</p>
        </div>
      </div>

      {/* Phiên + đếm ngược */}
      <div className="card card-pad reveal d2 bc-top">
        <div className="bc-round">
          <div className="t-label">Phiên</div>
          <div className="bc-gn">#{round?.gn ?? '—'}</div>
          {round ? <div className="muted-sm">{fmt(round.players)} người cược</div> : null}
          <span className={`pill ${open ? 'ok' : round?.status === 2 ? '' : 'fail'}`}>
            {open ? 'Đang cược' : round?.status === 2 ? 'Đang trả thưởng' : round ? 'Đang xử lý' : 'Chờ phiên mới'}
          </span>
        </div>
        <div className="bc-count">
          <div className="bc-count-num">{countdown !== null ? `${countdown}s` : round?.status === 2 ? 'Trả thưởng' : round ? '…' : 'Chờ ván mới'}</div>
          <div className="bc-progress" aria-hidden><i style={{ width: `${(1 - left) * 100}%` }} /></div>
        </div>
        <div className="bc-jackpot">
          <div className="t-label">🏆 Hũ hiện tại</div>
          <div className="bc-pot">{table?.jackpot ? fmt(table.jackpot.pot) : '—'}</div>
          {table?.jackpot ? <div className="muted-sm">mầm {fmt(table.jackpot.seed)}{table.jackpot.cap ? ` · trần ${fmt(table.jackpot.cap)}` : ' · không trần'}</div> : null}
        </div>
      </div>

      {/* Kết quả ván (khi đã chốt) + bàn cược */}
      <div className="card card-pad reveal d2" style={{ marginTop: '1rem' }}>
        <div className="t-label">Bàn cược {shown ? '· kết quả ván này:' : ''}</div>
        {shown ? (
          <div className="bc-result" style={{ gap: '.6rem', alignItems: 'center' }}>
            <span>Rồng</span><Card card={round.dragonCard as number} />
            <span>Hổ</span><Card card={round.tigerCard as number} />
            <span className="muted-sm">{KINDS[kindOf(round.dragonCard as number, round.tigerCard as number)].name}</span>
          </div>
        ) : null}
        <div className="bc-board">
          {GATES.map((g) => (
            <div key={g.gate} className={`bc-cell${winners.has(g.gate) ? ' bc-win' : ''}`}>
              <div className="bc-name">{g.name}</div>
              <div className="bc-stake num">{fmt(gateStake(g.gate))}</div>
            </div>
          ))}
        </div>
      </div>

      {/* Chỉnh cầu */}
      <div className="card card-pad reveal d2" style={{ marginTop: '1rem' }}>
        <div className="bc-section-head">
          <span className="t-h">🎯 Chỉnh cầu (ép kết quả ván đang chạy)</span>
          <div className="bc-tabs">
            <button type="button" className={`bc-tab${mode === 'kind' ? ' on' : ''}`} onClick={() => setMode('kind')}>Theo kết cục</button>
            <button type="button" className={`bc-tab${mode === 'cards' ? ' on' : ''}`} onClick={() => setMode('cards')}>Hai lá đích danh</button>
          </div>
        </div>
        {mode === 'kind' ? (
          <>
            <p className="muted-sm">Server rút ngẫu nhiên (RNG mật mã) một cặp lá đúng kết cục đã chọn, lúc chốt cược.</p>
            <div className="bc-pickrow" style={{ flexWrap: 'wrap' }}>
              {KINDS.map((k) => (
                <button key={k.kind} type="button" className={`bc-chip${kind === k.kind ? ' on' : ''}`} style={{ width: 'auto', padding: '0 .7rem' }} onClick={() => setKind(k.kind)}>
                  {k.name}
                </button>
              ))}
            </div>
          </>
        ) : (
          <>
            <CardPicker title="Lá Rồng" card={dragon} onChange={setDragon} />
            <CardPicker title="Lá Hổ" card={tiger} onChange={setTiger} />
            <div className="muted-sm" style={{ marginTop: '.4rem' }}>Kết cục: {KINDS[kindOf(dragon, tiger)].name}</div>
          </>
        )}
        <div style={{ display: 'flex', gap: '.5rem', alignItems: 'center', marginTop: '.6rem', flexWrap: 'wrap' }}>
          <button type="button" className="btn primary" disabled={busy || (mode === 'kind' && kind < 0)} onClick={setCau}>Đặt cầu</button>
          {pending ? <button type="button" className="btn" disabled={busy} onClick={clearCau}>Huỷ cầu</button> : null}
        </div>
        <div className="muted-sm" style={{ marginTop: '.4rem' }}>
          {pending ? `Đang chờ: ${describe(pending)} (${pending.createdBy})` : 'Không có cầu chờ.'}
        </div>
      </div>

      {/* Nổ hũ */}
      <div className="card card-pad reveal d2" style={{ marginTop: '1rem' }}>
        <div className="bc-section-head">
          <span className="t-h">🎰 Nổ hũ</span>
        </div>
        <p className="muted-sm">Chọn cửa rồi Nổ hũ: ván đang nhận cược nổ lúc chốt (5 viên cùng màu cửa, bài bên đó thắng) nếu không có cược ví và không bị đặt cầu; hũ chia cho tên ảo cược đúng cửa đó.</p>
        <div className="bc-pickrow" style={{ marginTop: '.3rem', flexWrap: 'wrap' }}>
          {POPS.map((g) => (
            <button key={g.gate} type="button" className={`bc-chip${popGate === g.gate ? ' on' : ''}`} style={{ width: 'auto', padding: '0 .7rem' }} onClick={() => setPopGate(g.gate)}>
              <span style={{ display: 'inline-block', width: '.7rem', height: '.7rem', borderRadius: '50%', background: g.css, marginRight: '.35rem' }} />
              {g.name} ({g.colour})
            </button>
          ))}
        </div>
        <button type="button" className="btn danger" style={{ marginTop: '.6rem' }} disabled={busy || !table?.jackpot} onClick={pop}>
          Nổ hũ cửa {(POPS.find((x) => x.gate === popGate) ?? POPS[0]).name}
        </button>
      </div>

      <div className="toasts">
        {toasts.map((t) => <div key={t.id} className={`toast ${t.kind}${t.leaving ? ' leaving' : ''}`}>{t.text}</div>)}
      </div>

      {/* Lịch sử */}
      <div className="card card-pad reveal d2" style={{ marginTop: '1rem' }}>
        <div className="t-label">Lịch sử gần đây</div>
        <div className="bc-history">
          {(table?.history ?? []).map((h) => (
            <div key={h.gn} className="bc-hist">
              <div className="bc-hist-gn">#{h.gn}</div>
              <div className="bc-hist-dice" style={{ gap: '.25rem' }}>
                <Card card={h.dragonCard} label="Rồng" /><Card card={h.tigerCard} label="Hổ" />
              </div>
              <div className="muted-sm">{['R', 'R', 'H', 'H', 'Hòa'][kindOf(h.dragonCard, h.tigerCard)]}</div>
            </div>
          ))}
          {(table?.history ?? []).length === 0 ? <span className="muted-sm">Chưa có.</span> : null}
        </div>
      </div>
    </>
  )
}
