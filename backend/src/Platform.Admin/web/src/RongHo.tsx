import { useEffect, useRef, useState } from 'react'
import type { ReactNode } from 'react'
import * as api from './api'
import './baucua.css'
import './rongho.css'

// Rồng Hổ (gid 507): one table, on the admin's own cards, tables and labels (light or dark with the system), the client's
// lettering of the three sides (public/rongho/Type_*.png) and its card faces (public/rongho/cards, from Client/assets/base-card).
// A card kind is 4 × (rank − 1) + suit (Games.RongHo.Card): rank 1 = A (the lowest) … 13 = K; suit 0 bích · 1 tép (black) ·
// 2 rô · 3 cơ (red). Gates 1..7 and coup kinds 0..4 as Games.RongHo.Gate / CoupKind; gems 1 đen · 2 đỏ · 3 tím · 4 vàng ·
// 5 xanh. Both levers are for the round running (V104); the board shows the round's real players (V105).
const GID = 507
const POLL_MS = 2000
// The server refuses a lever in a round's last second (V104); the page stops offering it a little before.
const LEVER_MARGIN_MS = 1200
const RANKS = ['A', '2', '3', '4', '5', '6', '7', '8', '9', '10', 'J', 'Q', 'K']
const SUITS: ReadonlyArray<{ symbol: string; red: boolean; file: string }> = [
  { symbol: '♠', red: false, file: 'B' },
  { symbol: '♣', red: false, file: 'T' },
  { symbol: '♦', red: true, file: 'R' },
  { symbol: '♥', red: true, file: 'C' },
]
// The three sides as the client letters them, Hổ left and Rồng right as on its table.
const SIDES: ReadonlyArray<{ gate: number; name: string; logo: string; odds: string; tone: string }> = [
  { gate: 2, name: 'Hổ', logo: 'Type_ho.png', odds: '1:2', tone: 'tiger' },
  { gate: 3, name: 'Hòa', logo: 'Type_hoa.png', odds: '1:10', tone: 'tie' },
  { gate: 1, name: 'Rồng', logo: 'Type_rong.png', odds: '1:2', tone: 'dragon' },
]
const COLOURS: ReadonlyArray<{ gate: number; name: string; red: boolean }> = [
  { gate: 5, name: 'Hổ Đen', red: false },
  { gate: 7, name: 'Hổ Đỏ', red: true },
  { gate: 4, name: 'Rồng Đen', red: false },
  { gate: 6, name: 'Rồng Đỏ', red: true },
]
const KINDS: ReadonlyArray<{ kind: number; name: string; tone: string }> = [
  { kind: 2, name: 'Hổ thắng · lá đen', tone: 'tiger' },
  { kind: 3, name: 'Hổ thắng · lá đỏ', tone: 'tiger' },
  { kind: 4, name: 'Hòa', tone: 'tie' },
  { kind: 0, name: 'Rồng thắng · lá đen', tone: 'dragon' },
  { kind: 1, name: 'Rồng thắng · lá đỏ', tone: 'dragon' },
]
// The jackpot pops on the three sides only, five gems of the side's colour (owner Q5: gold Rồng, purple Hổ, green Hòa).
const POPS: ReadonlyArray<{ gate: number; gem: number }> = [
  { gate: 2, gem: 3 },
  { gate: 3, gem: 5 },
  { gate: 1, gem: 4 },
]
const GATE_NAMES: Record<number, string> = { 1: 'Rồng', 2: 'Hổ', 3: 'Hòa', 4: 'Rồng Đen', 5: 'Hổ Đen', 6: 'Rồng Đỏ', 7: 'Hổ Đỏ' }
// Identity label → the badge (the player directory's names, as Tài Xỉu's and Baccarat's boards).
const LABELS: Record<number, { name: string; cls: string }> = {
  1: { name: 'USER', cls: 'user' },
  2: { name: 'BOT', cls: 'bot' },
  3: { name: 'CROWD', cls: 'crowd' },
  5: { name: 'ADMIN', cls: 'admin' },
  6: { name: 'TEST', cls: 'test' },
  7: { name: 'VIP', cls: 'vip' },
}

function art(file: string): string {
  return `/rongho/${file}`
}
function money(n: number): string {
  return n.toLocaleString('vi-VN')
}
// A signed amount: "+1.000" / "−1.000" / "0".
function signed(n: number): string {
  return n > 0 ? `+${money(n)}` : n < 0 ? `−${money(-n)}` : '0'
}
function rankOf(card: number): number {
  return Math.floor(card / 4) + 1
}
function suitOf(card: number): number {
  return card % 4
}
function cardName(card: number): string {
  return `${RANKS[rankOf(card) - 1]}${SUITS[suitOf(card)].symbol}`
}
function cardImage(card: number): string {
  return art(`cards/Card_${rankOf(card)}${SUITS[suitOf(card)].file}.png`)
}
// The coup kind a pair falls in (Games.RongHo.Coup.Kind): higher rank wins, equal ranks tie whatever the suits.
function kindOf(dragon: number, tiger: number): number {
  const d = rankOf(dragon)
  const t = rankOf(tiger)
  if (d === t) return 4
  if (d > t) return SUITS[suitOf(dragon)].red ? 1 : 0
  return SUITS[suitOf(tiger)].red ? 3 : 2
}
function kindName(kind: number): string {
  return KINDS.find((k) => k.kind === kind)?.name ?? '—'
}
function toneOf(kind: number): string {
  return kind === 4 ? 'tie' : kind <= 1 ? 'dragon' : 'tiger'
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
function describe(p: { coupKind: number | null; dragonCard: number | null; tigerCard: number | null }): string {
  if (p.coupKind !== null) return kindName(p.coupKind)
  if (p.dragonCard !== null && p.tigerCard !== null) {
    return `Rồng ${cardName(p.dragonCard)} · Hổ ${cardName(p.tigerCard)} (${kindName(kindOf(p.dragonCard, p.tigerCard))})`
  }
  return '—'
}

type Toast = { id: number; kind: 'ok' | 'err' | 'info'; text: string; leaving?: boolean }
type Bettor = api.RongHoTable['bettors'][number]

function Gems({ gems }: { gems: ReadonlyArray<number> | null }): ReactNode {
  return (
    <span className="rh-gems" aria-label="5 viên ngọc">
      {gems ? gems.map((g, i) => <i key={i} className={`rh-gem g${g}`} />) : [0, 1, 2, 3, 4].map((i) => <i key={i} className="rh-gem q" />)}
    </span>
  )
}

function CardFace({ card, label }: { card: number | null; label: string }): ReactNode {
  return (
    <figure className="rh-card">
      {card === null ? <span className="rh-card-back">?</span> : <img src={cardImage(card)} alt={`${label} ${cardName(card)}`} />}
      <figcaption>{label}</figcaption>
    </figure>
  )
}

export default function RongHo({ onExpired }: { onExpired: () => void }): ReactNode {
  const [table, setTable] = useState<api.RongHoTable | null>(null)
  const [skew, setSkew] = useState(0) // server clock − this browser's clock, ms
  const [mode, setMode] = useState<'kind' | 'cards'>('kind')
  const [popGate, setPopGate] = useState(1)
  const [kind, setKind] = useState(-1) // -1 = chưa chọn
  const [dragon, setDragon] = useState(4 * 12 + 0) // K♠
  const [tiger, setTiger] = useState(4 * 8 + 3) // 9♥
  const [editing, setEditing] = useState<'tiger' | 'dragon'>('dragon')
  const [toasts, setToasts] = useState<Toast[]>([])
  const toastId = useRef(0)
  const [busy, setBusy] = useState(false)
  const [now, setNow] = useState(() => Date.now())
  const [reload, setReload] = useState(0)

  useEffect(() => {
    let alive = true
    async function tick(): Promise<void> {
      const sent = Date.now()
      const t = await api.getRongHoTable(GID)
      if (!alive) {
        return
      }
      if (t.ok) {
        setTable(t.value)
        const received = Date.now()
        setSkew(new Date(t.value.now).getTime() - (sent + received) / 2)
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
    const h = window.setInterval(() => setNow(Date.now()), 250)
    return () => window.clearInterval(h)
  }, [])

  const serverNow = now + skew
  const round = table?.round ?? null
  const gn = round?.gn ?? null
  const opensAt = round ? new Date(round.bettingAt).getTime() : 0
  const closesAt = round ? new Date(round.closesAt).getTime() : 0
  const left = round ? closesAt - serverNow : 0
  const betting = round?.status === 1 && left > 0
  const canLever = round?.status === 1 && left > LEVER_MARGIN_MS
  const leftFrac = betting && closesAt > opensAt ? Math.max(0, Math.min(1, left / (closesAt - opensAt))) : 0
  const gate = (g: number): { stake: number; players: number } => {
    const row = table?.gates.find((x) => x.gate === g)
    return { stake: row?.stake ?? 0, players: row?.players ?? 0 }
  }
  const shown = (round?.status === 2 || round?.status === 3) && round.dragonCard !== null && round.tigerCard !== null
  const shownKind = shown ? kindOf(round.dragonCard as number, round.tigerCard as number) : null
  const winners = shownKind !== null ? winningGates(shownKind) : new Set<number>()
  const isTie = shownKind === 4
  const gems = shown ? round.gems : null
  const jackpotRound = gems !== null && gems.every((g) => g === gems[0])
  const lever = table?.lever ?? null
  const result = lever?.result ?? null
  const pop = lever?.pop ?? null
  const resultWaits = result?.status === 1
  const popStands = pop !== null && (pop.status === 1 || pop.status === 2)
  // The kind the round's waiting set result names, shown chosen until another is picked.
  const shownChoice = kind >= 0 ? kind : resultWaits && result.coupKind !== null ? result.coupKind : -1
  const bettors = table?.bettors ?? []
  const settled = round?.status === 3
  const staked = bettors.reduce((s, b) => s + b.stake, 0)
  const returned = bettors.reduce((s, b) => s + (b.returned ?? 0), 0)
  const history = table?.history ?? []
  const road = [...history].reverse()
  const counts = { dragon: 0, tie: 0, tiger: 0 }
  for (const h of history) {
    const k = kindOf(h.dragonCard, h.tigerCard)
    if (k === 4) counts.tie += 1
    else if (k <= 1) counts.dragon += 1
    else counts.tiger += 1
  }
  const pairKind = kindOf(dragon, tiger)
  const chosenPop = POPS.find((x) => x.gate === popGate) ?? POPS[0]

  const phase = !round
    ? { cls: 'fail', text: 'Chờ phiên mới' }
    : betting
      ? { cls: 'ok', text: 'Đang nhận cược' }
      : round.status === 1
        ? { cls: 'wait', text: 'Đang chốt cược' }
        : round.status === 2
          ? { cls: 'wait', text: 'Đang mở bài · trả thưởng' }
          : round.status === 3
            ? { cls: '', text: 'Đã trả thưởng · chờ phiên mới' }
            : { cls: 'fail', text: 'Đang huỷ – hoàn' }

  function toast(k: Toast['kind'], text: string): void {
    const id = (toastId.current += 1)
    setToasts((list) => [...list, { id, kind: k, text }])
    window.setTimeout(() => setToasts((list) => list.map((t) => (t.id === id ? { ...t, leaving: true } : t))), 4400)
    window.setTimeout(() => setToasts((list) => list.filter((t) => t.id !== id)), 4700)
  }

  async function setCau(): Promise<void> {
    const choice: api.RongHoChoice = mode === 'kind' ? { coupKind: shownChoice } : { dragonCard: dragon, tigerCard: tiger }
    setBusy(true)
    const r = await api.setRongHoResult(GID, choice, null)
    setBusy(false)
    if (r.ok) { toast('ok', `Đã đặt cầu phiên #${r.value.gn ?? gn ?? '—'}: ${describe(r.value.result)} — áp lúc chốt cược.`); setReload((x) => x + 1) }
    else if (r.status === 401) onExpired()
    else if (r.error === 'closed') toast('err', 'Phiên đã chốt cược (hoặc còn dưới 1 giây) — chờ phiên mới rồi đặt lại.')
    else if (r.error === 'popping') toast('err', `Phiên #${gn ?? '—'} đã hẹn nổ hũ — nổ hũ tự quyết kết quả, không đặt cầu được.`)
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

  async function popJackpot(): Promise<void> {
    const name = GATE_NAMES[chosenPop.gate]
    setBusy(true)
    const r = await api.askRongHoJackpot(GID, chosenPop.gate, null)
    setBusy(false)
    if (!r.ok) {
      if (r.status === 401) onExpired()
      else if (r.error === 'disabled') toast('err', 'Chỉ nổ được khi đăng ký đóng.')
      else if (r.error === 'forbidden') toast('err', 'Cần quyền Super Admin.')
      else toast('err', 'Không hẹn nổ được.')
      return
    }
    const at = `phiên #${r.value.gn ?? gn ?? '—'}`
    if (r.value.status === 'asked') {
      toast('ok', `Đã hẹn nổ hũ cửa ${name} ở ${at} — chốt cược sẽ nổ; mọi người cược cửa ${name}, kể cả người thật, được chia theo tiền cược.`)
      setReload((x) => x + 1)
      return
    }
    switch (r.value.reason) {
      case 'forced': toast('err', `${at} đã đặt cầu — huỷ cầu trước nếu muốn nổ hũ.`); break
      case 'standing': toast('info', `${at} đã có lệnh nổ.`); break
      case 'closed': toast('err', 'Không có phiên đang nhận cược (hoặc còn dưới 1 giây) — chờ phiên mới.'); break
      default: toast('err', 'Không hẹn nổ được.')
    }
  }

  return (
    <>
      <div className="page-head">
        <div>
          <h1 className="page-title reveal">Rồng Hổ — chỉnh cầu & nổ hũ</h1>
          <p className="page-sub reveal d1">
            Mọi lệnh áp cho phiên đang chạy, lúc chốt cược (trước khi lật bài). Tiền trên bàn là tiền người thật; bàn ảo không có trong sổ.
          </p>
        </div>
      </div>

      {/* Phiên · đếm ngược · hũ */}
      <div className="card card-pad reveal d2 bc-top">
        <div className="bc-round">
          <div className="t-label">Phiên</div>
          <div className="bc-gn">#{gn ?? '—'}</div>
          <span className={`pill ${phase.cls}`}>{phase.text}</span>
        </div>
        <div className="bc-count">
          <div className="bc-count-num">{betting ? `${Math.max(0, Math.ceil(left / 1000))}s` : '—'}</div>
          <div className="bc-progress" aria-hidden><i style={{ width: `${(1 - leftFrac) * 100}%` }} /></div>
          <div className="muted-sm" style={{ marginTop: '.3rem' }}>{round ? `${money(round.players)} người thật cược` : 'Chưa có phiên'}</div>
        </div>
        <div className="bc-jackpot">
          <div className="t-label">Hũ hiện tại</div>
          <div className="bc-pot">{table?.jackpot ? money(table.jackpot.pot) : '—'}</div>
          {table?.jackpot ? <div className="muted-sm">mầm {money(table.jackpot.seed)}{table.jackpot.cap ? ` · trần ${money(table.jackpot.cap)}` : ''}</div> : null}
        </div>
      </div>

      {/* Bàn: Hổ · Hòa · Rồng, bốn cửa màu, hai lá và 5 viên */}
      <div className="card card-pad reveal d2" style={{ marginTop: '1rem' }}>
        <div className="rh-sides">
          {SIDES.map((s) => {
            const g = gate(s.gate)
            const state = winners.has(s.gate) ? ' rh-win' : isTie ? ' rh-refund' : ''
            return (
              <div key={s.gate} className={`rh-side ${s.tone}${state}`}>
                <Flag win={winners.has(s.gate)} refund={isTie && s.gate !== 3} />
                <span className="rh-plate"><img className="rh-logo" src={art(s.logo)} alt={s.name} /></span>
                <span className="rh-odds">{s.odds}</span>
                <span className="rh-stake num">{money(g.stake)}</span>
                <span className="muted-sm">{g.players > 0 ? `${g.players} người thật` : 'không ai'}</span>
              </div>
            )
          })}
        </div>
        <div className="rh-row">
          {COLOURS.slice(0, 2).map((c) => <Colour key={c.gate} colour={c} money={gate(c.gate)} win={winners.has(c.gate)} refund={isTie} />)}
          <div className="rh-result">
            <div className="rh-cards">
              <CardFace card={shown ? round.tigerCard : null} label="Hổ" />
              <CardFace card={shown ? round.dragonCard : null} label="Rồng" />
            </div>
            <Gems gems={gems} />
            <div className={`rh-outcome ${shownKind !== null ? toneOf(shownKind) : ''}`}>
              {shownKind !== null ? kindName(shownKind) : betting ? 'Bài úp — lật lúc chốt cược' : 'Chờ lật bài'}
              {jackpotRound ? <span className="tag vip" style={{ marginLeft: '.4rem' }}>NỔ HŨ</span> : null}
            </div>
          </div>
          {COLOURS.slice(2).map((c) => <Colour key={c.gate} colour={c} money={gate(c.gate)} win={winners.has(c.gate)} refund={isTie} />)}
        </div>
      </div>

      {/* Người chơi thật của phiên */}
      <div className="card card-pad reveal d2" style={{ marginTop: '1rem' }}>
        <div className="bc-section-head">
          <span className="t-h">Người chơi thật · phiên #{gn ?? '—'}</span>
          <span className="muted-sm">
            {bettors.length} người · cược {money(staked)}
            {settled ? <> · trả {money(returned)} · nhà cái <b className={staked - returned >= 0 ? 'pnl-up' : 'pnl-dn'}>{signed(staked - returned)}</b></> : null}
          </span>
        </div>
        <div className="table-wrap">
          <table className="tbl compact rh-players">
            <thead>
              <tr>
                <th>Người chơi</th>
                <th>IP</th>
                <th className="num">Số dư</th>
                <th>Cửa đặt</th>
                <th className="num">Tổng cược</th>
                <th className="num">Kết quả phiên</th>
                <th className="num">Phần hũ</th>
                <th className="num">Lãi/lỗ trọn đời</th>
              </tr>
            </thead>
            <tbody>
              {bettors.length === 0 ? (
                <tr><td colSpan={8} className="tbl-empty">Chưa có người thật cược phiên này</td></tr>
              ) : bettors.map((b) => <PlayerRow key={b.id} bettor={b} />)}
            </tbody>
          </table>
        </div>
        <p className="muted-sm" style={{ margin: '.5rem 0 0' }}>
          Số dư = ví + két. Kết quả phiên = tiền trả về − tiền cược (có sau khi trả thưởng). Lãi/lỗ trọn đời tính mọi game.
        </p>
      </div>

      <div className="grid-2" style={{ marginTop: '1rem' }}>
        {/* Chỉnh cầu phiên đang chạy */}
        <div className="card card-pad reveal d2">
          <div className="bc-section-head">
            <span className="t-h">Chỉnh cầu · phiên #{gn ?? '—'}</span>
            <div className="bc-tabs">
              <button type="button" className={`bc-tab${mode === 'kind' ? ' on' : ''}`} onClick={() => setMode('kind')}>Theo kết cục</button>
              <button type="button" className={`bc-tab${mode === 'cards' ? ' on' : ''}`} onClick={() => setMode('cards')}>Hai lá đích danh</button>
            </div>
          </div>
          {mode === 'kind' ? (
            <>
              <p className="muted-sm">Server rút ngẫu nhiên (RNG mật mã) một cặp lá đúng kết cục đã chọn, lúc chốt cược.</p>
              <div className="rh-choices">
                {KINDS.map((k) => (
                  <button key={k.kind} type="button" className={`chip rh-tone ${k.tone}${shownChoice === k.kind ? ' active' : ''}`} onClick={() => setKind(k.kind)}>
                    {k.name}
                  </button>
                ))}
              </div>
            </>
          ) : (
            <>
              <p className="muted-sm">Chọn ô lá rồi chọn lá ở dưới. Kết cục: <b>{kindName(pairKind)}</b>.</p>
              <div className="rh-pair">
                <button type="button" className={`rh-slot${editing === 'tiger' ? ' on' : ''}`} onClick={() => setEditing('tiger')}>
                  <img src={cardImage(tiger)} alt={cardName(tiger)} /><span>Lá Hổ</span>
                </button>
                <button type="button" className={`rh-slot${editing === 'dragon' ? ' on' : ''}`} onClick={() => setEditing('dragon')}>
                  <img src={cardImage(dragon)} alt={cardName(dragon)} /><span>Lá Rồng</span>
                </button>
              </div>
              <div className="rh-deck" aria-label={`Chọn lá ${editing === 'tiger' ? 'Hổ' : 'Rồng'}`}>
                {SUITS.flatMap((_s, suit) => RANKS.map((_r, i) => 4 * i + suit)).map((card) => (
                  <button
                    key={card}
                    type="button"
                    className={(editing === 'tiger' ? tiger : dragon) === card ? 'on' : ''}
                    onClick={() => (editing === 'tiger' ? setTiger(card) : setDragon(card))}
                    title={cardName(card)}
                  >
                    <img src={cardImage(card)} alt={cardName(card)} loading="lazy" />
                  </button>
                ))}
              </div>
            </>
          )}
          <div className="rh-actions">
            <button type="button" className="btn primary" disabled={busy || !canLever || popStands || (mode === 'kind' && shownChoice < 0)} onClick={setCau}>
              Đặt cầu phiên #{gn ?? '—'}
            </button>
            {resultWaits ? <button type="button" className="btn" disabled={busy} onClick={clearCau}>Huỷ cầu</button> : null}
          </div>
          <div className={`rh-lever${!result ? '' : result.status === 1 ? ' wait' : result.status === 2 ? ' done' : ' off'}`}>
            {!result
              ? popStands ? 'Phiên này đã hẹn nổ hũ — nổ hũ tự quyết kết quả, không đặt cầu.' : `Phiên #${gn ?? '—'} chưa có cầu — kết quả theo bài xáo (hoặc auto-lose).`
              : result.status === 1
                ? <>Đã đặt: <b>{describe(result)}</b> — chờ chốt cược ({result.createdBy}).</>
                : result.status === 2
                  ? <>Đã áp vào phiên #{gn}: <b>{describe(result)}</b>.</>
                  : <>Đã huỷ: {result.reason ?? '—'}</>}
          </div>
        </div>

        {/* Nổ hũ phiên đang chạy */}
        <div className="card card-pad reveal d2">
          <div className="bc-section-head">
            <span className="t-h">Nổ hũ · phiên #{gn ?? '—'}</span>
            <span className="muted-sm">Hũ {table?.jackpot ? money(table.jackpot.pot) : '—'}</span>
          </div>
          <p className="muted-sm">
            5 viên cùng màu cửa thắng thì nổ; hũ chia cho mọi người cược đúng cửa theo tiền cược — tên ảo chỉ hiển thị, người thật nhận xu thật vào ví.
          </p>
          <div className="rh-pops">
            {POPS.map((p) => {
              const side = SIDES.find((s) => s.gate === p.gate) ?? SIDES[0]
              const real = gate(p.gate)
              return (
                <button key={p.gate} type="button" className={`rh-pop${popGate === p.gate ? ' on' : ''}`} onClick={() => setPopGate(p.gate)}>
                  <span className="rh-plate"><img className="rh-logo" src={art(side.logo)} alt={side.name} /></span>
                  <Gems gems={[p.gem, p.gem, p.gem, p.gem, p.gem]} />
                  <span className="muted-sm">{real.stake > 0 ? `Người thật ${money(real.stake)}` : 'Không người thật'}</span>
                </button>
              )
            })}
          </div>
          <div className="rh-actions">
            <button type="button" className="btn danger" disabled={busy || !canLever || !table?.jackpot || popStands || resultWaits} onClick={popJackpot}>
              Nổ hũ cửa {GATE_NAMES[chosenPop.gate]} · phiên #{gn ?? '—'}
            </button>
          </div>
          <div className={`rh-lever${!pop ? '' : pop.status === 1 ? ' wait' : pop.status === 2 ? ' done' : ' off'}`}>
            {!pop
              ? resultWaits ? 'Phiên này đã đặt cầu — huỷ cầu trước nếu muốn nổ hũ.' : `Phiên #${gn ?? '—'} chưa hẹn nổ.`
              : pop.status === 1
                ? <>Đã hẹn nổ cửa <b>{GATE_NAMES[pop.gate] ?? pop.gate}</b> — chờ chốt cược ({pop.askedBy}).</>
                : pop.status === 2
                  ? <>Đã nổ cửa <b>{GATE_NAMES[pop.gate] ?? pop.gate}</b>: <b>{money(pop.amount ?? 0)}</b> — {pop.shares} suất, người thật {pop.walletShares} suất <b>{money(pop.walletWon)}</b>.</>
                  : <>Lệnh nổ cửa {GATE_NAMES[pop.gate] ?? pop.gate} đã huỷ: {pop.reason ?? '—'}</>}
          </div>
        </div>
      </div>

      {/* Soi cầu */}
      <div className="card card-pad reveal d2" style={{ marginTop: '1rem' }}>
        <div className="bc-section-head">
          <span className="t-h">Soi cầu · {history.length} phiên gần nhất</span>
          <span className="rh-counts">
            <span><i className="rh-bead tiger">H</i>{counts.tiger}</span>
            <span><i className="rh-bead tie">T</i>{counts.tie}</span>
            <span><i className="rh-bead dragon">R</i>{counts.dragon}</span>
          </span>
        </div>
        <div className="rh-road" aria-label="Bảng cầu, cũ trước">
          {road.map((h) => {
            const k = kindOf(h.dragonCard, h.tigerCard)
            return (
              <i key={h.gn} className={`rh-bead ${toneOf(k)}${h.popped ? ' popped' : ''}`} title={`#${h.gn}: ${kindName(k)} — Rồng ${cardName(h.dragonCard)} · Hổ ${cardName(h.tigerCard)}${h.popped ? ' · nổ hũ' : ''}`}>
                {k === 4 ? 'T' : k <= 1 ? 'R' : 'H'}
              </i>
            )
          })}
          {history.length === 0 ? <span className="muted-sm">Chưa có phiên nào.</span> : null}
        </div>
        {history.length > 0 ? (
          <div className="table-wrap" style={{ marginTop: '.7rem' }}>
            <table className="tbl compact">
              <thead>
                <tr><th>Phiên</th><th>Hổ</th><th>Rồng</th><th>Kết quả</th><th>Ngọc</th></tr>
              </thead>
              <tbody>
                {history.slice(0, 10).map((h) => {
                  const k = kindOf(h.dragonCard, h.tigerCard)
                  return (
                    <tr key={h.gn}>
                      <td className="num" style={{ textAlign: 'left' }}>#{h.gn}</td>
                      <td><span className={`rh-cardtext${SUITS[suitOf(h.tigerCard)].red ? ' red' : ''}`}>{cardName(h.tigerCard)}</span></td>
                      <td><span className={`rh-cardtext${SUITS[suitOf(h.dragonCard)].red ? ' red' : ''}`}>{cardName(h.dragonCard)}</span></td>
                      <td><span className={`rh-outcome ${toneOf(k)}`}>{kindName(k)}</span>{h.popped ? <span className="tag vip" style={{ marginLeft: '.4rem' }}>NỔ HŨ</span> : null}</td>
                      <td><Gems gems={h.gems} /></td>
                    </tr>
                  )
                })}
              </tbody>
            </table>
          </div>
        ) : null}
      </div>

      <div className="toasts">
        {toasts.map((t) => <div key={t.id} className={`toast ${t.kind}${t.leaving ? ' leaving' : ''}`}>{t.text}</div>)}
      </div>
    </>
  )
}

function Colour({ colour, money: m, win, refund }: { colour: { gate: number; name: string; red: boolean }; money: { stake: number; players: number }; win: boolean; refund: boolean }): ReactNode {
  return (
    <div className={`rh-colour${win ? ' rh-win' : refund ? ' rh-refund' : ''}`}>
      <Flag win={win} refund={refund} />
      <span className={`rh-colour-name${colour.red ? ' red' : ''}`}>{colour.name}</span>
      <span className="rh-odds">1:4</span>
      <span className="rh-stake num">{money(m.stake)}</span>
      <span className="muted-sm">{m.players > 0 ? `${m.players} người thật` : 'không ai'}</span>
    </div>
  )
}

// The win (or, on a tie, the refund) of a gate, as a corner flag.
function Flag({ win, refund }: { win: boolean; refund: boolean }): ReactNode {
  return win ? <span className="rh-flag">THẮNG</span> : refund ? <span className="rh-flag refund">HOÀN</span> : null
}

function PlayerRow({ bettor: b }: { bettor: Bettor }): ReactNode {
  const label = LABELS[b.effLabel] ?? LABELS[1]
  const net = b.returned === null ? null : b.returned - b.stake
  return (
    <tr>
      <td>
        <div className="nmcell">
          <span className={`tag ${label.cls}`}>{label.name}</span>
          <span className="u">{b.username}</span>
        </div>
        {b.name && b.name !== b.username ? <div className="muted-sm">{b.name}</div> : null}
      </td>
      <td><span className="ipcell">{b.ip ?? '—'}</span></td>
      <td className="num">{money(b.balance)}</td>
      <td>
        <div className="rh-bets">
          {b.gates.map((g) => <span key={g.gate} className="rh-bet">{GATE_NAMES[g.gate] ?? g.gate} <b>{money(g.stake)}</b></span>)}
        </div>
      </td>
      <td className="num">{money(b.stake)}</td>
      <td className={`num ${net === null ? '' : net >= 0 ? 'pnl-up' : 'pnl-dn'}`}>{net === null ? <span className="muted-sm">chờ</span> : signed(net)}</td>
      <td className="num">{b.jackpot ? <span className="pnl-up">+{money(b.jackpot)}</span> : '—'}</td>
      <td className={`num ${b.pnl >= 0 ? 'pnl-up' : 'pnl-dn'}`}>{signed(b.pnl)}</td>
    </tr>
  )
}
