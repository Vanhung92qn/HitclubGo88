import { useEffect, useMemo, useRef, useState } from 'react'
import type { ReactNode } from 'react'
import * as api from './api'
import './ronghoktek.css'

// Rồng Hổ Ktek (gid 2507, the bundle ktek_rng_3919): the table as the client draws it — Rồng blue on the left, Hổ red on the
// right, Hòa between them, each side's eight gates beside it in the client's own order — over the bundle's two heads
// and its 52 card faces (public/ronghoktek, SOURCES.md). A card kind is
// 4 × (rank − 1) + suit (Games.RongHo.Card): rank 1 = A (the lowest) … 13 = K; suit 0 bích · 1 tép (black) · 2 rô · 3 cơ (red).
// Coup kinds 0..4 as Games.RongHo.CoupKind; gates 1..19 as RongHoKtekGate — this board is NOT the Dual bundle's seven, and from
// gate 5 on even the ones they share are numbered differently. The lever is for the round running (V104); the board shows the
// round's real players (V105). No jackpot and no gems here: the Ktek bundle has neither.
const GID = 2507
const POLL_MS = 2000
// The server refuses a lever in a round's last second (V104); the page stops offering it a little before.
const LEVER_MARGIN_MS = 1200
const RANKS = ['A', '2', '3', '4', '5', '6', '7', '8', '9', '10', 'J', 'Q', 'K']
const SUITS: ReadonlyArray<{ symbol: string; red: boolean; file: string; name: string }> = [
  { symbol: '♠', red: false, file: 'B', name: 'bích' },
  { symbol: '♣', red: false, file: 'T', name: 'tép' },
  { symbol: '♦', red: true, file: 'R', name: 'rô' },
  { symbol: '♥', red: true, file: 'C', name: 'cơ' },
]
// What a winning gate gives back, the stake included, in ten-thousandths of it. 🔴 A copy of Games.RongHo.Ktek.RongHoKtekPaytable,
// held to it gate by gate by Games.RongHo.Tests' AdminPaytableTests: the Dual bundle's rates are not this version's.
const PAYS = { main: 20_000, tie: 160_000, colour: 19_500, highLow: 21_000, suit: 39_000 }
// What Rồng and Hổ give back on a tie.
const TIE_REFUND = 5_000
type Box = { gate: number; face: string; cls: string; pays: number }
const DRAGON: Box = { gate: 1, face: 'Rồng', cls: 'dragon', pays: PAYS.main }
const TIGER: Box = { gate: 2, face: 'Hổ', cls: 'tiger', pays: PAYS.main }
const TIE: Box = { gate: 3, face: 'Hòa', cls: 'tie', pays: PAYS.tie }
// Each side's eight gates, two a row, in the client's order (the scene R3919L): they stand on that side's own card alone, whoever
// wins. Tài is a card of 8..13 (8, 9, 10, J, Q, K), Xỉu one of A..6; a 7 loses both.
const DRAGON_WING: readonly Box[] = [
  { gate: 9, face: 'Xỉu', cls: 'word', pays: PAYS.highLow },
  { gate: 8, face: 'Tài', cls: 'word', pays: PAYS.highLow },
  { gate: 12, face: '♥', cls: 'suit red', pays: PAYS.suit },
  { gate: 14, face: '♦', cls: 'suit red', pays: PAYS.suit },
  { gate: 16, face: '♣', cls: 'suit', pays: PAYS.suit },
  { gate: 18, face: '♠', cls: 'suit', pays: PAYS.suit },
  { gate: 4, face: 'Đen', cls: 'word black', pays: PAYS.colour },
  { gate: 5, face: 'Đỏ', cls: 'word crimson', pays: PAYS.colour },
]
const TIGER_WING: readonly Box[] = [
  { gate: 10, face: 'Tài', cls: 'word', pays: PAYS.highLow },
  { gate: 11, face: 'Xỉu', cls: 'word', pays: PAYS.highLow },
  { gate: 15, face: '♦', cls: 'suit red', pays: PAYS.suit },
  { gate: 13, face: '♥', cls: 'suit red', pays: PAYS.suit },
  { gate: 19, face: '♠', cls: 'suit', pays: PAYS.suit },
  { gate: 17, face: '♣', cls: 'suit', pays: PAYS.suit },
  { gate: 7, face: 'Đỏ', cls: 'word crimson', pays: PAYS.colour },
  { gate: 6, face: 'Đen', cls: 'word black', pays: PAYS.colour },
]
const PAYS_OF: ReadonlyMap<number, number> = new Map([DRAGON, TIGER, TIE, ...DRAGON_WING, ...TIGER_WING].map((b) => [b.gate, b.pays]))
// A rate as the table's own boxes print it (the server's gr): "1 ăn 16", "1 ăn 1,95".
function rate(units: number): string {
  return `1 ăn ${(units / 10_000).toLocaleString('vi-VN', { maximumFractionDigits: 4 })}`
}
const KINDS: ReadonlyArray<{ kind: number; name: string; tone: string }> = [
  { kind: 0, name: 'Rồng thắng · lá đen', tone: 'dragon' },
  { kind: 1, name: 'Rồng thắng · lá đỏ', tone: 'dragon' },
  { kind: 4, name: 'Hòa', tone: 'tie' },
  { kind: 2, name: 'Hổ thắng · lá đen', tone: 'tiger' },
  { kind: 3, name: 'Hổ thắng · lá đỏ', tone: 'tiger' },
]
const GATE_NAMES: Record<number, string> = {
  1: 'Rồng', 2: 'Hổ', 3: 'Hòa',
  4: 'Rồng Đen', 5: 'Rồng Đỏ', 6: 'Hổ Đen', 7: 'Hổ Đỏ',
  8: 'Rồng Tài', 9: 'Rồng Xỉu', 10: 'Hổ Tài', 11: 'Hổ Xỉu',
  12: 'Rồng Cơ', 13: 'Hổ Cơ', 14: 'Rồng Rô', 15: 'Hổ Rô',
  16: 'Rồng Tép', 17: 'Hổ Tép', 18: 'Rồng Bích', 19: 'Hổ Bích',
}
// Identity label → the badge (the player directory's names, as Tài Xỉu's and Baccarat's boards).
const LABELS: Record<number, { name: string; cls: string }> = {
  1: { name: 'USER', cls: 'user' },
  2: { name: 'BOT', cls: 'bot' },
  3: { name: 'CROWD', cls: 'crowd' },
  5: { name: 'ADMIN', cls: 'admin' },
  6: { name: 'TEST', cls: 'test' },
  7: { name: 'VIP', cls: 'vip' },
}

type Bettor = api.RongHoKtekTable['bettors'][number]

function art(file: string): string {
  return `/ronghoktek/${file}`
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

// 🔴 The gates a pair WINS, on this bundle's board (Games.RongHo.Ktek.RongHoKtekGates.Winning): a gate that only gets its
// stake back — Rồng or Hổ on a tie — does not win. Side, colour, Tài/Xỉu and suit are read off each card on its own, so the
// Tiger's gates win even on a round the Dragon takes.
function winningGates(dragon: number, tiger: number): Set<number> {
  const won = new Set<number>()
  const kind = kindOf(dragon, tiger)
  if (kind === 4) won.add(3)
  else if (kind <= 1) won.add(1)
  else won.add(2)

  const d = suitOf(dragon)
  const t = suitOf(tiger)
  won.add(SUITS[d].red ? 5 : 4)
  won.add(SUITS[t].red ? 7 : 6)
  // A 7 (rank 7) is neither Tài nor Xỉu: it loses both.
  if (rankOf(dragon) >= 8) won.add(8)
  else if (rankOf(dragon) <= 6) won.add(9)
  if (rankOf(tiger) >= 8) won.add(10)
  else if (rankOf(tiger) <= 6) won.add(11)
  // The suit gates go cơ, rô, tép, bích, the Dragon's then the Tiger's: 12..19.
  won.add(12 + 2 * (3 - d))
  won.add(13 + 2 * (3 - t))
  return won
}

// What the house keeps of the round's real stakes if these two cards come out: the settlement's rule on each player's gates.
function houseKeeps(bettors: readonly Bettor[], dragon: number, tiger: number): number {
  const won = winningGates(dragon, tiger)
  const tie = kindOf(dragon, tiger) === 4
  let kept = 0
  for (const b of bettors) {
    for (const g of b.gates) {
      const back = won.has(g.gate) ? (PAYS_OF.get(g.gate) ?? 0) : tie && g.gate <= 2 ? TIE_REFUND : 0
      kept += g.stake - Math.floor((g.stake * back) / 10_000)
    }
  }
  return kept
}
// The same over every pair of a coup kind: the least, the mean and the most the house keeps — the shoe still draws the pair.
function houseOfKind(bettors: readonly Bettor[], kind: number): { least: number; mean: number; most: number } {
  let least = Infinity
  let most = -Infinity
  let sum = 0
  let pairs = 0
  for (let d = 0; d < 52; d += 1) {
    for (let t = 0; t < 52; t += 1) {
      if (d === t || kindOf(d, t) !== kind) continue
      const kept = houseKeeps(bettors, d, t)
      least = Math.min(least, kept)
      most = Math.max(most, kept)
      sum += kept
      pairs += 1
    }
  }
  return { least, mean: Math.round(sum / pairs), most }
}
// What a coup kind alone settles: its side, and the winning side's colour. The suits and the ranks are still the shoe's, so
// no other gate can be called before the cards are dealt.
function gatesOfKind(kind: number): Set<number> {
  switch (kind) {
    case 0: return new Set([1, 4])
    case 1: return new Set([1, 5])
    case 2: return new Set([2, 6])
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

function CardFace({ card, side }: { card: number | null; side: 'dragon' | 'tiger' }): ReactNode {
  const name = side === 'dragon' ? 'Rồng' : 'Hổ'
  return (
    <figure className={`rhk-card ${side}`}>
      {card === null ? <img src={art('cards/back.png')} alt={`Lá ${name} còn úp`} /> : <img src={cardImage(card)} alt={`${name} ${cardName(card)}`} />}
    </figure>
  )
}

export default function RongHoKtek({ onExpired }: { onExpired: () => void }): ReactNode {
  const [table, setTable] = useState<api.RongHoKtekTable | null>(null)
  const [skew, setSkew] = useState(0) // server clock − this browser's clock, ms
  const [mode, setMode] = useState<'kind' | 'cards'>('kind')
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
      const t = await api.getRongHoKtekTable(GID)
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
  const winners = shown ? winningGates(round.dragonCard as number, round.tigerCard as number) : new Set<number>()
  const isTie = shownKind === 4
  const lever = table?.lever ?? null
  const result = lever?.result ?? null
  const resultWaits = result?.status === 1
  // The kind the round's waiting set result names, shown chosen until another is picked.
  const shownChoice = kind >= 0 ? kind : resultWaits && result.coupKind !== null ? result.coupKind : -1
  const bettors = useMemo(() => table?.bettors ?? [], [table])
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
  const ofKind = useMemo(() => (shownChoice >= 0 && bettors.length > 0 ? houseOfKind(bettors, shownChoice) : null), [bettors, shownChoice])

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
    const choice: api.RongHoKtekChoice = mode === 'kind' ? { coupKind: shownChoice } : { dragonCard: dragon, tigerCard: tiger }
    setBusy(true)
    const r = await api.setRongHoKtekResult(GID, choice, null)
    setBusy(false)
    if (r.ok) { toast('ok', `Đã đặt cho phiên #${r.value.gn ?? gn ?? '—'}: ${describe(r.value.result)}. Áp lúc chốt cược.`); setReload((x) => x + 1) }
    else if (r.status === 401) onExpired()
    else if (r.error === 'closed') toast('err', 'Phiên đã chốt cược hoặc còn dưới 1 giây. Chờ phiên mới rồi đặt lại.')
    else if (r.error === 'disabled') toast('err', 'Chỉ đặt được khi đăng ký đóng.')
    else if (r.error === 'forbidden') toast('err', 'Cần quyền Super Admin.')
    else toast('err', 'Không đặt được kết quả.')
  }

  async function clearCau(): Promise<void> {
    setBusy(true)
    const r = await api.clearRongHoKtekResult(GID)
    setBusy(false)
    if (r.ok) { toast('info', 'Đã huỷ lệnh đang chờ.'); setReload((x) => x + 1) }
    else if (r.status === 401) onExpired()
    else toast('err', 'Không huỷ được.')
  }

  const box = (b: Box): ReactNode => (
    <GateBox key={b.gate} box={b} money={gate(b.gate)} win={winners.has(b.gate)} refund={isTie && b.gate <= 2} over={shown} />
  )

  return (
    <div className="rhk">
      <div className="page-head">
        <div>
          <h1 className="page-title reveal">Rồng Hổ (Hitclub/Go88) — chỉnh cầu</h1>
          <p className="page-sub reveal d1">
            Lệnh áp cho phiên đang chạy, lúc chốt cược. Phiên bị chỉnh sẽ không khớp mã MD5 đã công bố của chính nó.
          </p>
        </div>
      </div>

      <div className="rhk-top reveal d2">
        {/* The table as the client lays it out: Rồng's gates, the two sides and the tie, Hổ's gates. */}
        <section className="rhk-felt" aria-label={`Bàn Rồng Hổ, phiên #${gn ?? '—'}`}>
          <header className="rhk-bar">
            <div className="rhk-round">
              <span className="rhk-gn"><small>Phiên</small>#{gn ?? '—'}</span>
              <span className={`rhk-phase ${phase.cls}`}>{phase.text}</span>
            </div>
            <Clock seconds={betting ? Math.max(0, Math.ceil(left / 1000)) : null} left={leftFrac} />
            <div className="rhk-sum">
              <small>Tiền người thật</small>
              <b>{money(staked)}</b>
              <small>{round ? `${money(round.players)} người` : 'chưa có phiên'}</small>
            </div>
          </header>

          <div className="rhk-board">
            <div className="rhk-wing dragon" aria-label="Các cửa của lá Rồng">{DRAGON_WING.map(box)}</div>
            <div className="rhk-centre">
              <div className="rhk-cards">
                <CardFace card={shown ? round.dragonCard : null} side="dragon" />
                <span className={`rhk-medal ${shownKind !== null ? toneOf(shownKind) : ''}`}>
                  {shownKind === null ? (betting ? 'Bài úp' : 'Chờ lật') : shownKind === 4 ? 'Hòa' : shownKind <= 1 ? 'Rồng thắng' : 'Hổ thắng'}
                </span>
                <CardFace card={shown ? round.tigerCard : null} side="tiger" />
              </div>
              <div className="rhk-main">{box(DRAGON)}{box(TIGER)}{box(TIE)}</div>
            </div>
            <div className="rhk-wing tiger" aria-label="Các cửa của lá Hổ">{TIGER_WING.map(box)}</div>
          </div>
          <p className="rhk-note">Số trên bàn là tiền người thật; bàn ảo không có trong sổ. Hòa thì cửa Rồng và Hổ được trả lại nửa cược.</p>
        </section>

        {/* The lever, for the round running. */}
        <section className="card card-pad rhk-ctl">
          <div className="rhk-head">
            <h2>Đặt kết quả</h2>
            <span className="muted-sm">áp cho phiên #{gn ?? '—'}</span>
          </div>
          <div className="rhk-tabs" role="tablist">
            <button type="button" role="tab" aria-selected={mode === 'kind'} className={mode === 'kind' ? 'on' : ''} onClick={() => setMode('kind')}>Theo kết cục</button>
            <button type="button" role="tab" aria-selected={mode === 'cards'} className={mode === 'cards' ? 'on' : ''} onClick={() => setMode('cards')}>Đúng hai lá</button>
          </div>
          {mode === 'kind' ? (
            <>
              <div className="rhk-kinds">
                {KINDS.map((k) => (
                  <button key={k.kind} type="button" className={`rhk-kind ${k.tone}${shownChoice === k.kind ? ' on' : ''}`} aria-pressed={shownChoice === k.kind} onClick={() => setKind(k.kind)}>
                    {k.kind === 4 ? null : <img src={art(k.kind <= 1 ? 'ic_dragon.png' : 'ic_tiger.png')} alt="" />}
                    <b>{k.kind === 4 ? 'Hòa' : k.kind <= 1 ? 'Rồng' : 'Hổ'}</b>
                    <span>{k.kind === 4 ? 'hai lá bằng nhau' : k.kind % 2 === 0 ? 'thắng, lá đen' : 'thắng, lá đỏ'}</span>
                  </button>
                ))}
              </div>
              <p className="muted-sm">
                {shownChoice >= 0
                  ? <>Chắc chắn thắng: <b>{[...gatesOfKind(shownChoice)].map((g) => GATE_NAMES[g]).join(', ')}</b>. Chất và Tài/Xỉu do bài rút ra.</>
                  : 'Chọn một kết cục; server rút ngẫu nhiên một cặp lá đúng kết cục đó.'}
              </p>
              {ofKind ? (
                <div className="rhk-house">
                  <span>Nhà cái, trung bình</span>
                  <b className={ofKind.mean >= 0 ? 'pnl-up' : 'pnl-dn'}>{signed(ofKind.mean)}</b>
                  <small>từ {signed(ofKind.least)} tới {signed(ofKind.most)}, tuỳ lá rút ra</small>
                </div>
              ) : null}
            </>
          ) : (
            <>
              <div className="rhk-pair">
                <button type="button" className={`rhk-slot dragon${editing === 'dragon' ? ' on' : ''}`} aria-pressed={editing === 'dragon'} onClick={() => setEditing('dragon')}>
                  <img src={cardImage(dragon)} alt={cardName(dragon)} /><span>Lá Rồng</span>
                </button>
                <span className={`rhk-verdict ${toneOf(pairKind)}`}>{kindName(pairKind)}</span>
                <button type="button" className={`rhk-slot tiger${editing === 'tiger' ? ' on' : ''}`} aria-pressed={editing === 'tiger'} onClick={() => setEditing('tiger')}>
                  <img src={cardImage(tiger)} alt={cardName(tiger)} /><span>Lá Hổ</span>
                </button>
              </div>
              <div className="rhk-deck" aria-label={`Chọn lá ${editing === 'tiger' ? 'Hổ' : 'Rồng'}`}>
                {SUITS.map((s, suit) => (
                  <div key={s.file} className="rhk-suit">
                    {RANKS.map((_r, i) => 4 * i + suit).map((card) => {
                      const other = editing === 'tiger' ? dragon : tiger
                      return (
                        <button
                          key={card}
                          type="button"
                          className={(editing === 'tiger' ? tiger : dragon) === card ? 'on' : ''}
                          disabled={card === other}
                          onClick={() => (editing === 'tiger' ? setTiger(card) : setDragon(card))}
                          title={card === other ? `${cardName(card)} đang là lá bên kia` : cardName(card)}
                        >
                          <img src={cardImage(card)} alt={cardName(card)} loading="lazy" />
                        </button>
                      )
                    })}
                  </div>
                ))}
              </div>
              <p className="muted-sm">Thắng: <b>{[...winningGates(dragon, tiger)].sort((a, b) => a - b).map((g) => GATE_NAMES[g]).join(', ')}</b>.</p>
              {bettors.length > 0 ? (
                <div className="rhk-house">
                  <span>Nhà cái, với hai lá này</span>
                  <b className={houseKeeps(bettors, dragon, tiger) >= 0 ? 'pnl-up' : 'pnl-dn'}>{signed(houseKeeps(bettors, dragon, tiger))}</b>
                </div>
              ) : null}
            </>
          )}
          <div className="rhk-actions">
            <button type="button" className="btn primary" disabled={busy || !canLever || (mode === 'kind' && shownChoice < 0)} onClick={setCau}>
              Đặt cho phiên #{gn ?? '—'}
            </button>
            {resultWaits ? <button type="button" className="btn" disabled={busy} onClick={clearCau}>Huỷ lệnh</button> : null}
          </div>
          <div className={`rhk-lever${!result ? '' : result.status === 1 ? ' wait' : result.status === 2 ? ' done' : ' off'}`}>
            {!result
              ? `Phiên #${gn ?? '—'} chưa có lệnh: kết quả theo bài xáo, hoặc auto thua.`
              : result.status === 1
                ? <>Đã đặt <b>{describe(result)}</b>, chờ chốt cược ({result.createdBy}).</>
                : result.status === 2
                  ? <>Đã áp vào phiên #{gn}: <b>{describe(result)}</b>.</>
                  : <>Lệnh không áp: {result.reason ?? '—'}</>}
          </div>
        </section>
      </div>

      {/* The round's real players. */}
      <section className="card card-pad reveal d2 rhk-block">
        <div className="rhk-head">
          <h2>Người chơi thật</h2>
          <span className="muted-sm">
            {bettors.length} người, cược {money(staked)}
            {settled ? <>, trả {money(returned)}, nhà cái <b className={staked - returned >= 0 ? 'pnl-up' : 'pnl-dn'}>{signed(staked - returned)}</b></> : null}
          </span>
        </div>
        <div className="table-wrap">
          <table className="tbl compact rhk-players">
            <thead>
              <tr>
                <th>Người chơi</th>
                <th>IP</th>
                <th className="num">Số dư</th>
                <th>Cửa đặt</th>
                <th className="num">Tổng cược</th>
                <th className="num">Kết quả phiên</th>
                <th className="num">Lãi/lỗ trọn đời</th>
              </tr>
            </thead>
            <tbody>
              {bettors.length === 0 ? (
                <tr><td colSpan={7} className="tbl-empty">Chưa có người thật cược phiên này</td></tr>
              ) : bettors.map((b) => <PlayerRow key={b.id} bettor={b} />)}
            </tbody>
          </table>
        </div>
        <p className="muted-sm rhk-under">Số dư gồm ví và két. Lãi/lỗ trọn đời tính mọi game.</p>
      </section>

      {/* The road. */}
      <section className="card card-pad reveal d2 rhk-block">
        <div className="rhk-head">
          <h2>Soi cầu, {history.length} phiên gần nhất</h2>
          <span className="rhk-counts">
            <span><i className="dragon" />Rồng <b>{counts.dragon}</b></span>
            <span><i className="tie" />Hòa <b>{counts.tie}</b></span>
            <span><i className="tiger" />Hổ <b>{counts.tiger}</b></span>
          </span>
        </div>
        {history.length === 0 ? <p className="muted-sm">Chưa có phiên nào.</p> : (
          <>
            <div className="rhk-road" aria-label="Bảng cầu, cũ trước">
              {road.map((h, i) => {
                const k = kindOf(h.dragonCard, h.tigerCard)
                return (
                  <i key={h.gn} className={`rhk-bead ${toneOf(k)}${i === road.length - 1 ? ' last' : ''}`} title={`#${h.gn}: ${kindName(k)}. Rồng ${cardName(h.dragonCard)}, Hổ ${cardName(h.tigerCard)}`}>
                    {RANKS[Math.max(rankOf(h.dragonCard), rankOf(h.tigerCard)) - 1]}
                  </i>
                )
              })}
            </div>
            <p className="muted-sm rhk-under">Màu là bên thắng, chữ là lá thắng (hòa: hai lá bằng nhau). Viên có viền là phiên mới nhất.</p>
            <div className="table-wrap">
              <table className="tbl compact rhk-last">
                <thead>
                  <tr><th>Phiên</th><th>Rồng</th><th>Hổ</th><th>Kết quả</th><th>Cửa thắng</th></tr>
                </thead>
                <tbody>
                  {history.slice(0, 10).map((h) => {
                    const k = kindOf(h.dragonCard, h.tigerCard)
                    return (
                      <tr key={h.gn}>
                        <td className="rhk-mono">#{h.gn}</td>
                        <td><span className={`rhk-cardtext${SUITS[suitOf(h.dragonCard)].red ? ' red' : ''}`}>{cardName(h.dragonCard)}</span></td>
                        <td><span className={`rhk-cardtext${SUITS[suitOf(h.tigerCard)].red ? ' red' : ''}`}>{cardName(h.tigerCard)}</span></td>
                        <td><span className={`rhk-verdict ${toneOf(k)}`}>{kindName(k)}</span></td>
                        <td className="muted-sm">{[...winningGates(h.dragonCard, h.tigerCard)].sort((a, b) => a - b).map((g) => GATE_NAMES[g]).join(', ')}</td>
                      </tr>
                    )
                  })}
                </tbody>
              </table>
            </div>
          </>
        )}
      </section>

      <div className="toasts">
        {toasts.map((t) => <div key={t.id} className={`toast ${t.kind}${t.leaving ? ' leaving' : ''}`}>{t.text}</div>)}
      </div>
    </div>
  )
}

// The countdown to the close, as a ring that empties.
function Clock({ seconds, left }: { seconds: number | null; left: number }): ReactNode {
  const round = 2 * Math.PI * 26
  return (
    <div className={`rhk-clock${seconds === null ? ' idle' : seconds <= 5 ? ' hurry' : ''}`} role="timer" aria-label={seconds === null ? 'Không nhận cược' : `Còn ${seconds} giây`}>
      <svg viewBox="0 0 60 60" aria-hidden>
        <circle className="track" cx="30" cy="30" r="26" />
        {seconds === null ? null : <circle className="left" cx="30" cy="30" r="26" strokeDasharray={round} strokeDashoffset={round * (1 - left)} />}
      </svg>
      <b>{seconds ?? '—'}</b>
    </div>
  )
}

// A gate of the table: its face, its rate and the real money on it. Lit when the round's cards won it, dimmed when they did not.
function GateBox({ box, money: m, win, refund, over }: { box: Box; money: { stake: number; players: number }; win: boolean; refund: boolean; over: boolean }): ReactNode {
  const state = win ? ' win' : refund ? ' refund' : over ? ' lost' : ''
  return (
    <div className={`rhk-gate ${box.cls}${state}`} title={GATE_NAMES[box.gate]}>
      {box.gate === 1 ? <img className="rhk-beast" src={art('ic_dragon.png')} alt="" /> : box.gate === 2 ? <img className="rhk-beast" src={art('ic_tiger.png')} alt="" /> : null}
      <span className="rhk-face">{box.face}</span>
      <span className="rhk-rate">{rate(box.pays)}</span>
      <span className={`rhk-stake${m.stake > 0 ? ' on' : ''}`}>{money(m.stake)}</span>
      {m.players > 0 ? <span className="rhk-people">{m.players} người</span> : null}
      {win ? <span className="rhk-flag">thắng</span> : refund ? <span className="rhk-flag back">hoàn ½</span> : null}
    </div>
  )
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
        <div className="rhk-bets">
          {b.gates.map((g) => <span key={g.gate} className="rhk-bet">{GATE_NAMES[g.gate] ?? g.gate} <b>{money(g.stake)}</b></span>)}
        </div>
      </td>
      <td className="num">{money(b.stake)}</td>
      <td className={`num ${net === null ? '' : net >= 0 ? 'pnl-up' : 'pnl-dn'}`}>{net === null ? <span className="muted-sm">chờ</span> : signed(net)}</td>
      <td className={`num ${b.pnl >= 0 ? 'pnl-up' : 'pnl-dn'}`}>{signed(b.pnl)}</td>
    </tr>
  )
}
