import { useEffect, useRef, useState } from 'react'
import type { ReactNode } from 'react'
import * as api from './api'
import './rongho.css'

// Rồng Hổ (gid 507): one table, drawn with the client's own art (public/rongho: Client/assets/rongho, the card faces from
// Client/assets/base-card). A card kind is 4 × (rank − 1) + suit (Games.RongHo.Card): rank 1 = A (the lowest) … 13 = K; suit
// 0 bích · 1 tép (black) · 2 rô · 3 cơ (red). Gates 1..7 and coup kinds 0..4 as Games.RongHo.Gate / CoupKind; gems 1 đen ·
// 2 đỏ · 3 tím · 4 vàng · 5 xanh. Both levers are for the round running (V104): the page names it, and a set or an ask
// between two rounds is refused by the server.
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
const KINDS: ReadonlyArray<{ kind: number; name: string; art: string; red: boolean | null }> = [
  { kind: 2, name: 'Hổ thắng · lá đen', art: 'ho.png', red: false },
  { kind: 3, name: 'Hổ thắng · lá đỏ', art: 'ho.png', red: true },
  { kind: 4, name: 'Hòa', art: 'ig_soicau_hoa-001.png', red: null },
  { kind: 0, name: 'Rồng thắng · lá đen', art: 'rong.png', red: false },
  { kind: 1, name: 'Rồng thắng · lá đỏ', art: 'rong.png', red: true },
]
// The jackpot pops on the three sides only, five gems of the side's colour (owner Q5: gold Rồng, purple Hổ, green Hòa).
const POPS: ReadonlyArray<{ gate: number; name: string; gem: number; face: string }> = [
  { gate: 2, name: 'Hổ', gem: 3, face: 'ho.png' },
  { gate: 3, name: 'Hòa', gem: 5, face: 'ig_soicau_hoa-001.png' },
  { gate: 1, name: 'Rồng', gem: 4, face: 'rong.png' },
]
const GATE_NAMES: Record<number, string> = { 1: 'Rồng', 2: 'Hổ', 3: 'Hòa', 4: 'Rồng Đen', 5: 'Hổ Đen', 6: 'Rồng Đỏ', 7: 'Hổ Đỏ' }
const ROAD_ICON = ['ig_soicau_rong.png', 'ig_soicau_rong.png', 'ig_soicau_ho.png', 'ig_soicau_ho.png', 'ig_soicau_hoa.png']
// The client's banner of a coup kind: the side and the colour of its card ("RỒNG ĐỎ THẮNG"), or "HOÀ THẮNG".
const BANNER = ['ig_txt_rongden.png', 'ig_txt_rongdo.png', 'ig_txt_hoden.png', 'ig_txt_hodo.png', 'ig_txt_hoa.png']

function art(file: string): string {
  return `/rongho/${file}`
}
function fmt(n: number): string {
  return n.toLocaleString('vi-VN')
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

function Gems({ gems, size }: { gems: ReadonlyArray<number> | null; size?: 'burst' }): ReactNode {
  return (
    <div className={`rh-gems${size === 'burst' ? ' burst' : ''}`}>
      {gems
        ? gems.map((g, i) => <img key={i} src={art(`item_slot_${g}.png`)} alt="" />)
        : [0, 1, 2, 3, 4].map((i) => <span key={i} className="rh-gem-q">?</span>)}
    </div>
  )
}

function Money({ stake, players, label = 'Tiền thật' }: { stake: number; players: number; label?: string }): ReactNode {
  return (
    <div className="rh-money real">
      <span>{label}</span>
      <b>{fmt(stake)}</b>
      {players > 0 ? <span className="who">{players} người thật</span> : null}
    </div>
  )
}

function Slot({ side, card, label, editing, onClick }: { side: 'tiger' | 'dragon'; card: number | null; label?: string; editing?: boolean; onClick?: () => void }): ReactNode {
  const body = card === null ? <span className="q">?</span> : <img src={cardImage(card)} alt={cardName(card)} />
  return onClick ? (
    <button type="button" className={`rh-slot ${side}${editing ? ' editing' : ''}`} style={{ border: 0, padding: 0 }} onClick={onClick} aria-label={label}>
      {body}
      {label ? <span className="rh-slot-label">{label}</span> : null}
    </button>
  ) : (
    <div className={`rh-slot ${side}`}>
      {body}
      {label ? <span className="rh-slot-label">{label}</span> : null}
    </div>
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
  const closesAt = round ? new Date(round.closesAt).getTime() : 0
  const left = round ? closesAt - serverNow : 0
  const betting = round?.status === 1 && left > 0
  const canLever = round?.status === 1 && left > LEVER_MARGIN_MS
  const gate = (g: number): { stake: number; players: number } => {
    const row = table?.gates.find((x) => x.gate === g)
    return { stake: row?.stake ?? 0, players: row?.players ?? 0 }
  }
  const shown = round?.status === 2 && round.dragonCard !== null && round.tigerCard !== null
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
    ? { cls: 'idle', text: 'Chờ phiên mới' }
    : betting
      ? { cls: 'betting', text: 'Đang nhận cược' }
      : round.status === 1
        ? { cls: 'showing', text: 'Đang chốt cược' }
        : round.status === 2
          ? { cls: 'showing', text: 'Đang mở bài · trả thưởng' }
          : { cls: 'idle', text: 'Đang huỷ – hoàn' }

  function toast(k: Toast['kind'], text: string): void {
    const id = (toastId.current += 1)
    setToasts((list) => [...list, { id, kind: k, text }])
    window.setTimeout(() => setToasts((list) => list.map((t) => (t.id === id ? { ...t, leaving: true } : t))), 4400)
    window.setTimeout(() => setToasts((list) => list.filter((t) => t.id !== id)), 4700)
  }

  async function setCau(): Promise<void> {
    const choice: api.RongHoChoice = mode === 'kind' ? { coupKind: kind } : { dragonCard: dragon, tigerCard: tiger }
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
      toast('ok', `Đã hẹn nổ hũ cửa ${chosenPop.name} ở ${at} — chốt cược sẽ nổ, trừ khi có người thật vào cược cửa ${chosenPop.name}.`)
      setReload((x) => x + 1)
      return
    }
    switch (r.value.reason) {
      case 'wallet': toast('err', `Người thật đang cược cửa ${chosenPop.name} ở ${at} — không hẹn nổ được.`); break
      case 'forced': toast('err', `${at} đã đặt cầu — huỷ cầu trước nếu muốn nổ hũ.`); break
      case 'standing': toast('info', `${at} đã có lệnh nổ.`); break
      case 'closed': toast('err', 'Không có phiên đang nhận cược (hoặc còn dưới 1 giây) — chờ phiên mới.'); break
      default: toast('err', 'Không hẹn nổ được.')
    }
  }

  const clock = betting
    ? <b>{Math.max(0, Math.ceil(left / 1000))}</b>
    : <b className="small">{round?.status === 2 ? 'Mở bài' : round ? 'Chốt' : 'Chờ'}</b>

  return (
    <div className="rh">
      <div className="page-head">
        <div>
          <h1 className="page-title reveal">Rồng Hổ — chỉnh cầu & nổ hũ</h1>
          <p className="page-sub reveal d1">
            Mọi lệnh áp cho <b>phiên đang chạy</b>, lúc chốt cược (trước khi lật bài). Tiền trên bàn là tiền <b>người thật</b>; bàn ảo không có trong sổ.
          </p>
        </div>
      </div>

      {/* Bàn: Hổ trái · Hòa + hũ giữa · Rồng phải, như trong game */}
      <div className="rh-stage reveal d2">
        <div className="rh-strip">
          <div className="rh-round">
            <span className="rh-round-label">Phiên đang chạy</span>
            <span className="rh-round-gn">#{gn ?? '—'}</span>
            <span className={`rh-state ${phase.cls}`}>{phase.text}</span>
          </div>
          <div className={`rh-clock${betting && left < 5000 ? ' hurry' : ''}`} aria-label="Đếm ngược chốt cược">{clock}</div>
          <div className="rh-counts" aria-label={`${history.length} phiên gần nhất`}>
            <span className="rh-count"><img src={art('ig_soicau_ho.png')} alt="Hổ" />{counts.tiger}</span>
            <span className="rh-count"><img src={art('ig_soicau_hoa.png')} alt="Hòa" />{counts.tie}</span>
            <span className="rh-count"><img src={art('ig_soicau_rong.png')} alt="Rồng" />{counts.dragon}</span>
            <span className="rh-count">👥 {round ? fmt(round.players) : 0}</span>
          </div>
        </div>

        <div className="rh-sides">
          <div className={`rh-side tiger${winners.has(2) ? ' rh-win' : isTie ? ' rh-refund' : ''}`}>
            <img className="rh-side-art" src={art('ho.png')} alt="" />
            <img className="rh-side-name" src={art('Type_ho.png')} alt="Hổ" />
            <span className="rh-odds">1:2</span>
            <Money {...gate(2)} />
          </div>
          <div className="rh-centre">
            <div className={`rh-orb${winners.has(3) ? ' rh-win' : ''}`}>
              <img src={art('Type_hoa.png')} alt="Hòa" />
              <span className="rh-odds">1:10</span>
              <Money {...gate(3)} />
            </div>
            <div className="rh-jackpot">
              <img className="rh-jackpot-title" src={art('Ig_jackpot_txt.png')} alt="Jackpot" />
              <span className="rh-jackpot-pot">{table?.jackpot ? fmt(table.jackpot.pot) : '—'}</span>
              <Gems gems={gems} size={jackpotRound ? 'burst' : undefined} />
            </div>
          </div>
          <div className={`rh-side dragon${winners.has(1) ? ' rh-win' : isTie ? ' rh-refund' : ''}`}>
            <img className="rh-side-art" src={art('rong.png')} alt="" />
            <img className="rh-side-name" src={art('Type_rong.png')} alt="Rồng" />
            <span className="rh-odds">1:2</span>
            <Money {...gate(1)} />
          </div>
        </div>

        <div className="rh-colours">
          <div className={`rh-colour hoden${winners.has(5) ? ' rh-win' : ''}`} aria-label="Hổ Đen 1:4"><Money {...gate(5)} /></div>
          <div className={`rh-colour hodo${winners.has(7) ? ' rh-win' : ''}`} aria-label="Hổ Đỏ 1:4"><Money {...gate(7)} /></div>
          <div className="rh-duel-wrap">
            <div className="rh-duel">
              <Slot side="tiger" card={shown ? round.tigerCard : null} label="Hổ" />
              <img className="rh-vs" src={art('ig_vs.png')} alt="VS" />
              <Slot side="dragon" card={shown ? round.dragonCard : null} label="Rồng" />
            </div>
            <div className="rh-banner">
              {shownKind !== null ? (
                <img src={art(BANNER[shownKind])} alt={kindName(shownKind)} />
              ) : (
                <span className="muted">{betting ? 'Bài úp — lật lúc chốt cược' : 'Chờ lật bài'}</span>
              )}
            </div>
          </div>
          <div className={`rh-colour rongden${winners.has(4) ? ' rh-win' : ''}`} aria-label="Rồng Đen 1:4"><Money {...gate(4)} /></div>
          <div className={`rh-colour rongdo${winners.has(6) ? ' rh-win' : ''}`} aria-label="Rồng Đỏ 1:4"><Money {...gate(6)} /></div>
        </div>
      </div>

      <div className="rh-panels">
        {/* Chỉnh cầu phiên đang chạy */}
        <div className="rh-panel">
          <div className="rh-panel-head">
            <h2 className="rh-panel-title">🎯 Chỉnh cầu <small>phiên #{gn ?? '—'}</small></h2>
            <div className="rh-tabs">
              <button type="button" className={`rh-tab${mode === 'kind' ? ' on' : ''}`} onClick={() => setMode('kind')}>Theo kết cục</button>
              <button type="button" className={`rh-tab${mode === 'cards' ? ' on' : ''}`} onClick={() => setMode('cards')}>Hai lá đích danh</button>
            </div>
          </div>
          {mode === 'kind' ? (
            <>
              <p className="rh-note">Server rút ngẫu nhiên (RNG mật mã) một cặp lá đúng kết cục đã chọn, lúc chốt cược.</p>
              <div className="rh-kinds">
                {KINDS.map((k) => (
                  <button key={k.kind} type="button" className={`rh-kind${shownChoice === k.kind ? ' on' : ''}`} onClick={() => setKind(k.kind)}>
                    <img src={art(k.art)} alt="" />
                    <span>{k.name}</span>
                    {k.red === null
                      ? <span className="rh-suits b">cùng điểm</span>
                      : k.red
                        ? <span className="rh-suits r">♦ ♥</span>
                        : <span className="rh-suits b">♠ ♣</span>}
                  </button>
                ))}
              </div>
            </>
          ) : (
            <>
              <p className="rh-note">Chạm một ô bài rồi chọn lá ở dưới. Kết cục: <b>{kindName(pairKind)}</b>.</p>
              <div className="rh-pair">
                <Slot side="tiger" card={tiger} label="Lá Hổ" editing={editing === 'tiger'} onClick={() => setEditing('tiger')} />
                <img className="rh-vs" src={art('ig_vs.png')} alt="VS" />
                <Slot side="dragon" card={dragon} label="Lá Rồng" editing={editing === 'dragon'} onClick={() => setEditing('dragon')} />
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
            <button type="button" className="rh-btn" disabled={busy || !canLever || popStands || (mode === 'kind' && kind < 0)} onClick={setCau}>
              Đặt cầu phiên #{gn ?? '—'}
            </button>
            {resultWaits ? <button type="button" className="rh-btn ghost" disabled={busy} onClick={clearCau}>Huỷ cầu</button> : null}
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
        <div className="rh-panel">
          <div className="rh-panel-head">
            <h2 className="rh-panel-title">🎰 Nổ hũ <small>phiên #{gn ?? '—'}</small></h2>
            <span className="rh-note" style={{ margin: 0 }}>Hũ {table?.jackpot ? fmt(table.jackpot.pot) : '—'} · mầm {table?.jackpot ? fmt(table.jackpot.seed) : '—'}</span>
          </div>
          <p className="rh-note">
            5 viên cùng màu cửa thắng thì nổ; hũ chia cho tên ảo cược đúng cửa. Cửa nào có người thật cược thì không hẹn được — người thật vào cược cửa đó sau thì lệnh tự huỷ.
          </p>
          <div className="rh-pops">
            {POPS.map((p) => {
              const real = gate(p.gate)
              const blocked = real.stake > 0
              return (
                <button
                  key={p.gate}
                  type="button"
                  className={`rh-pop${popGate === p.gate ? ' on' : ''}${blocked ? ' blocked' : ''}`}
                  onClick={() => setPopGate(p.gate)}
                  aria-disabled={blocked}
                >
                  <img className="face" src={art(p.face)} alt="" />
                  <b>{p.name}</b>
                  <Gems gems={[p.gem, p.gem, p.gem, p.gem, p.gem]} />
                  <small>{blocked ? `Người thật đang cược ${fmt(real.stake)}` : 'Không có người thật cược'}</small>
                </button>
              )
            })}
          </div>
          <div className="rh-actions">
            <button
              type="button"
              className="rh-btn red"
              disabled={busy || !canLever || !table?.jackpot || popStands || resultWaits || gate(chosenPop.gate).stake > 0}
              onClick={popJackpot}
            >
              Nổ hũ cửa {chosenPop.name} · phiên #{gn ?? '—'}
            </button>
          </div>
          <div className={`rh-lever${!pop ? '' : pop.status === 1 ? ' wait' : pop.status === 2 ? ' done' : ' off'}`}>
            {!pop
              ? resultWaits ? 'Phiên này đã đặt cầu — huỷ cầu trước nếu muốn nổ hũ.' : `Phiên #${gn ?? '—'} chưa hẹn nổ.`
              : pop.status === 1
                ? <>Đã hẹn nổ cửa <b>{GATE_NAMES[pop.gate] ?? pop.gate}</b> — chờ chốt cược ({pop.askedBy}).</>
                : pop.status === 2
                  ? <>Đã nổ cửa <b>{GATE_NAMES[pop.gate] ?? pop.gate}</b>: <b>{fmt(pop.amount ?? 0)}</b>, chia cho {pop.shares} tên ảo.</>
                  : <>Lệnh nổ cửa {GATE_NAMES[pop.gate] ?? pop.gate} đã huỷ: {pop.reason ?? '—'}</>}
          </div>
        </div>
      </div>

      {/* Soi cầu */}
      <div className="rh-panel rh-road-panel">
        <div className="rh-panel-head">
          <h2 className="rh-panel-title">📜 Soi cầu <small>{history.length} phiên gần nhất · chấm vàng = nổ hũ</small></h2>
        </div>
        <div className="rh-road">
          {road.map((h) => (
            <span key={h.gn} className={`rh-bead${h.popped ? ' popped' : ''}`} title={`#${h.gn}: Rồng ${cardName(h.dragonCard)} · Hổ ${cardName(h.tigerCard)}`}>
              <img src={art(ROAD_ICON[kindOf(h.dragonCard, h.tigerCard)])} alt="" />
            </span>
          ))}
        </div>
        <div className="rh-recent">
          {history.slice(0, 12).map((h) => (
            <div key={h.gn} className={`rh-past${h.popped ? ' popped' : ''}`}>
              <span className="rh-past-gn">#{h.gn}</span>
              <div className="rh-past-cards">
                <img src={cardImage(h.tigerCard)} alt={`Hổ ${cardName(h.tigerCard)}`} />
                <img src={cardImage(h.dragonCard)} alt={`Rồng ${cardName(h.dragonCard)}`} />
              </div>
              <Gems gems={h.gems} />
            </div>
          ))}
          {history.length === 0 ? <span className="rh-note">Chưa có phiên nào.</span> : null}
        </div>
      </div>

      <div className="toasts">
        {toasts.map((t) => <div key={t.id} className={`toast ${t.kind}${t.leaving ? ' leaving' : ''}`}>{t.text}</div>)}
      </div>
    </div>
  )
}
