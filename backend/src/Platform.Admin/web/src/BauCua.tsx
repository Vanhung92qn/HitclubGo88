import { useCallback, useEffect, useMemo, useRef, useState } from 'react'
import type { CSSProperties, FormEvent, ReactNode } from 'react'
import * as api from './api'
import './baucua.css'

// Gates 0..5 (Games.BauCua/Gate.cs), in the order the game's own board prints them: Nai Bầu Gà over Cá Cua Tôm. The admin speaks the
// family's gates on every version: the generation-B client's own eid order never reaches this page. Art: public/baucua/SOURCES.md.
const ANIMALS: ReadonlyArray<{ name: string; key: string }> = [
  { name: 'Nai', key: 'nai' },
  { name: 'Bầu', key: 'bau' },
  { name: 'Gà', key: 'ga' },
  { name: 'Cá', key: 'ca' },
  { name: 'Cua', key: 'cua' },
  { name: 'Tôm', key: 'tom' },
]
const GAMES: Record<number, string> = { 2012: 'Bầu Cua 4 ô', 3012: 'Bầu Cua Bonus', 4012: 'Bầu Cua Mini' }
// 2012 is built on every portal's hosts, its switch closed where unused (docs/cong/README.md §6): always a tab.
const GIDS = [2012]
// The versions only some portals serve (docs/cong/README.md §6): a tab only where /api/admin/portal-games names it.
const PORTAL_GIDS: readonly number[] = [3012, 4012]
// The versions without a jackpot (Bầu Cua Bonus: docs/cong/go88/HOP-DONG-BAU-CUA-BONUS.md §1, "Hũ"): no pot, no pop.
const NO_JACKPOT: readonly number[] = [3012]
// The versions whose jackpot runs on a lucky number instead of the slot's four cells (Bầu Cua Mini:
// docs/cong/go88/HOP-DONG-BAU-CUA-MINI.md §6). Their pop lays nothing on the dice; what the operator must see is the number.
const LUCKY_NUMBER: readonly number[] = [4012]
const LABELS: Record<number, { name: string; cls: string }> = {
  1: { name: 'USER', cls: 'user' },
  2: { name: 'BOT', cls: 'bot' },
  3: { name: 'CROWD', cls: 'crowd' },
  4: { name: 'MKT', cls: 'mkt' },
  5: { name: 'ADMIN', cls: 'admin' },
  6: { name: 'TEST', cls: 'test' },
  7: { name: 'VIP', cls: 'vip' },
}
const ASK_STATES: Record<number, string> = { 1: 'Chờ chốt', 2: 'Đã nổ', 3: 'Đã huỷ' }
const POLL_MS = 2000
const DAY_POLL_MS = 15000
// A round over for this long with none after it: the game is closed, or no host drives it.
const GONE_MS = 4000
// The slot's cells turn while the bowl lifts, and stop one after another.
const REEL_FIRST_MS = 700
const REEL_NEXT_MS = 320
// Where the three dice lie on the plate.
const DICE_AT: ReadonlyArray<CSSProperties> = [
  { left: '31%', top: '36%', rotate: '-11deg' },
  { left: '53%', top: '27%', rotate: '9deg' },
  { left: '49%', top: '56%', rotate: '-4deg' },
]

type Toast = { id: number; kind: 'ok' | 'err' | 'info'; text: string; leaving?: boolean }
// A bonus cell as the setter holds it: no gate until the admin picks one, no payout until it picks one (the close draws it then).
type PickedCell = { gate: number | null; dice: number; payout: number | null }
// As many as the version's table lights a round (BonusTable.CellsPerRound = 2, contract §2), none of them picked yet.
const CELLS_PER_ROUND = 2
function noCells(): PickedCell[] {
  return Array.from({ length: CELLS_PER_ROUND }, () => ({ gate: null, dice: 1, payout: null }))
}
type Table = api.BauCuaTable
type Round = NonNullable<Table['round']>
type Phase = 'none' | 'start' | 'betting' | 'locked' | 'open' | 'paid' | 'void'

const PHASES: Record<Phase, string> = {
  none: 'Chờ ván mới',
  start: 'Xóc bát',
  betting: 'Đang cược',
  locked: 'Khoá cược',
  open: 'Mở bát',
  paid: 'Trả thưởng',
  void: 'Huỷ ván, hoàn cược',
}

function icon(gate: number): string {
  return `/baucua/thuong/icon_${ANIMALS[gate].key}.png`
}
function gold(gate: number): string {
  return `/baucua/vang/${ANIMALS[gate].key}.png`
}
function nameOf(gate: number | null): string {
  return gate === null ? '—' : (ANIMALS[gate]?.name ?? String(gate))
}
function fmt(n: number): string {
  return Math.round(n).toLocaleString('vi-VN')
}
function signed(n: number): string {
  return n > 0 ? `+${fmt(n)}` : n < 0 ? `−${fmt(-n)}` : '0'
}
function compact(n: number): string {
  const short = (v: number): string => v.toLocaleString('vi-VN', { maximumFractionDigits: v < 100 ? 1 : 0 })
  const a = Math.abs(n)
  const sign = n < 0 ? '−' : ''
  if (a >= 1e9) return `${sign}${short(a / 1e9)} tỷ`
  if (a >= 1e6) return `${sign}${short(a / 1e6)} tr`
  if (a >= 1e4) return `${sign}${short(a / 1e3)} k`
  return `${sign}${fmt(a)}`
}
function tone(n: number): string {
  return n > 0 ? 'up' : n < 0 ? 'down' : 'flat'
}
function clock(at: string): string {
  return new Date(at).toLocaleTimeString('vi-VN')
}
// A lucky number as the players read it: six digits, zero-padded, the client's own RNGBaseUtil.formatJackpotNo.
function ticket(n: number): string {
  return String(n).padStart(6, '0')
}
function ms(at: string): number {
  return new Date(at).getTime()
}
function diceOf(r: { die1: number | null; die2: number | null; die3: number | null }): number[] | null {
  return r.die1 === null || r.die2 === null || r.die3 === null ? null : [r.die1, r.die2, r.die3]
}
// What a gate gives back over its stake (Games.BauCua/Paytable.ReturnMultiple): as many times as it shows, and the stake; 0 when it
// does not. A bonus cell of that gate naming exactly that many dice pays its own multiple instead (Bầu Cua Bonus, contract §8.1).
function returnMultiple(gate: number, dice: readonly number[], cells?: readonly api.BauCuaCell[] | null): number {
  const shown = dice.filter((d) => d === gate).length
  const cell = (cells ?? []).find((c) => c.gate === gate && c.dice === shown && c.payout !== null)
  return cell ? (cell.payout ?? 0) + 1 : shown === 0 ? 0 : shown + 1
}
function cellsOf(r: { cells?: api.BauCuaCell[] | null }): api.BauCuaCell[] | null {
  return r.cells ?? null
}
function calm(): boolean {
  return window.matchMedia('(prefers-reduced-motion: reduce)').matches
}

// ---------------------------------------------------------------------------------------------------------------------------------
// Small pieces
// ---------------------------------------------------------------------------------------------------------------------------------

/** The time on the server's clock, read again every `every` ms; still while the tab is hidden. */
function useClock(skew: number, every: number): number {
  const [now, setNow] = useState(() => Date.now())
  useEffect(() => {
    const tick = (): void => {
      if (!document.hidden) setNow(Date.now())
    }
    const h = window.setInterval(tick, every)
    document.addEventListener('visibilitychange', tick)
    return () => {
      window.clearInterval(h)
      document.removeEventListener('visibilitychange', tick)
    }
  }, [every])
  return now + skew
}

/** A number that runs to its new value. */
function Num({ value, show = fmt }: { value: number; show?: (n: number) => string }): ReactNode {
  const [at, setAt] = useState(value)
  const from = useRef(value)
  useEffect(() => {
    const start = from.current
    if (start === value || document.hidden || calm()) {
      from.current = value
      setAt(value)
      return
    }
    let frame = 0
    const began = performance.now()
    const step = (t: number): void => {
      const k = Math.min(1, (t - began) / 700)
      const v = start + (value - start) * (1 - Math.pow(1 - k, 3))
      from.current = k === 1 ? value : v
      setAt(from.current)
      if (k < 1) frame = window.requestAnimationFrame(step)
    }
    frame = window.requestAnimationFrame(step)
    return () => window.cancelAnimationFrame(frame)
  }, [value])
  return <span className="bc-num">{show(at)}</span>
}

function Net({ value }: { value: number }): ReactNode {
  return <span className={`bc-num bc-net ${tone(value)}`}>{signed(value)}</span>
}

function Die({ gate, small, style }: { gate: number; small?: boolean; style?: CSSProperties }): ReactNode {
  return (
    <span className={`bc-die${small ? ' small' : ''}`} style={style}>
      <img src={icon(gate)} alt={nameOf(gate)} />
    </span>
  )
}

/** One bonus cell of Bầu Cua Bonus: the gate it lights, how many dice it names and what it pays. */
function Lit({ cell, small }: { cell: api.BauCuaCell; small?: boolean }): ReactNode {
  return (
    <span className={`bc-lit${small ? ' small' : ''}`} title={`${nameOf(cell.gate)} ra đúng ${cell.dice} viên: ăn ${cell.payout ?? '?'} lần`}>
      <img src={icon(cell.gate)} alt={nameOf(cell.gate)} />
      <b>{cell.dice} viên</b>
      <i>{cell.payout === null ? 'rút bảng' : `×${cell.payout}`}</i>
    </span>
  )
}

/** The slot's cells as they stopped: four on 2012. */
function Cells({ cells }: { cells: readonly number[] }): ReactNode {
  return (
    <span className="bc-cells" title="Bốn ô quay của hũ">
      {cells.map((c, i) => (
        <img key={i} src={gold(c)} alt={nameOf(c)} />
      ))}
    </span>
  )
}

function Who({ name, username, playerId, label }: { name: string; username: string | null; playerId: number; label: number }): ReactNode {
  const tag = LABELS[label] ?? LABELS[1]
  return (
    <div className="bc-who">
      <b>{name}</b>
      <span className={`bc-tag ${tag.cls}`}>{tag.name}</span>
      <small>{username ?? `#${playerId}`}</small>
    </div>
  )
}

function Stakes({ gates, dice, cells }: { gates: readonly api.BauCuaStake[]; dice: readonly number[] | null; cells?: readonly api.BauCuaCell[] | null }): ReactNode {
  return (
    <div className="bc-stakes">
      {gates.map((g) => (
        <span key={g.gate} className={dice && returnMultiple(g.gate, dice, cells) > 0 ? 'won' : undefined}>
          <img src={icon(g.gate)} alt={nameOf(g.gate)} />
          {compact(g.amount)}
        </span>
      ))}
    </div>
  )
}

function Head({ title, note, children }: { title: string; note?: ReactNode; children?: ReactNode }): ReactNode {
  return (
    <div className="bc-head">
      <div>
        <h2>{title}</h2>
        {note ? <p>{note}</p> : null}
      </div>
      {children ? <div className="bc-head-side">{children}</div> : null}
    </div>
  )
}

function Lantern({ className }: { className: string }): ReactNode {
  return (
    <svg className={`bc-lantern ${className}`} viewBox="0 0 60 120" aria-hidden="true">
      <path d="M30 0v18" stroke="#d9a441" strokeWidth="1.5" />
      <rect x="20" y="17" width="20" height="7" rx="2" fill="#d9a441" />
      <ellipse cx="30" cy="48" rx="26" ry="25" fill="#c62a22" />
      <path d="M30 23c-9 5-13 15-13 25s4 20 13 25M30 23c9 5 13 15 13 25s-4 20-13 25M30 23v50" fill="none" stroke="#8f1712" strokeWidth="1.3" />
      <ellipse cx="22" cy="40" rx="6" ry="11" fill="#f4745a" opacity=".5" />
      <rect x="20" y="72" width="20" height="6" rx="2" fill="#d9a441" />
      <path d="M26 78v22M30 78v28M34 78v22" stroke="#d9a441" strokeWidth="2" strokeLinecap="round" />
    </svg>
  )
}

// ---------------------------------------------------------------------------------------------------------------------------------
// The stage: the bowl on its mat, the slot, the round
// ---------------------------------------------------------------------------------------------------------------------------------

function phaseOf(round: Round | null, now: number): Phase {
  if (!round || (now > ms(round.endsAt) + GONE_MS && round.status !== 1 && round.status !== 2)) return 'none'
  if (round.status === 4 || round.status === 5) return 'void'
  if (now < ms(round.bettingAt)) return 'start'
  if (now < ms(round.closesAt)) return 'betting'
  if (!diceOf(round) || now < ms(round.revealsAt)) return 'locked'
  return round.status === 3 ? 'paid' : 'open'
}

function Ring({ share }: { share: number }): ReactNode {
  const length = 2 * Math.PI * 47
  return (
    <svg className="bc-ring" viewBox="0 0 100 100" aria-hidden="true">
      <circle cx="50" cy="50" r="47" className="track" />
      <circle cx="50" cy="50" r="47" className="left" strokeDasharray={length} strokeDashoffset={length * (1 - share)} transform="rotate(-90 50 50)" />
    </svg>
  )
}

/** One cell of the slot: a strip of the six animals running past, then the animal it stops on. */
function Reel({ gate, turning }: { gate: number | null; turning: boolean }): ReactNode {
  return (
    <span className={`bc-reel${turning ? ' turning' : ''}`}>
      {turning ? (
        <span className="bc-strip" aria-hidden="true">
          {[0, 1, 2, 3, 4, 5, 0].map((g, i) => (
            <img key={i} src={gold(g)} alt="" />
          ))}
        </span>
      ) : gate !== null ? (
        <img key={gate} className="stopped" src={gold(gate)} alt={nameOf(gate)} />
      ) : (
        <i aria-hidden="true">福</i>
      )}
    </span>
  )
}

function Stage({ table, skew, jackpot, lucky }: { table: Table | null; skew: number; jackpot: boolean; lucky: boolean }): ReactNode {
  const now = useClock(skew, 200)
  const round = table?.round ?? null
  const phase = phaseOf(round, now)
  const dice = round ? diceOf(round) : null
  const opened = phase === 'open' || phase === 'paid'
  const left = round && phase === 'betting' ? Math.max(0, ms(round.closesAt) - now) : 0
  const share = round && phase === 'betting' ? left / Math.max(1, ms(round.closesAt) - ms(round.bettingAt)) : 0
  const since = round && opened ? now - ms(round.revealsAt) : 0
  const pop = opened ? (table?.pop ?? null) : null
  const cells = round?.reels ?? null
  const stopped = !opened || since >= REEL_FIRST_MS + 3 * REEL_NEXT_MS
  const result = opened && dice ? [...new Set(dice)].sort((a, b) => a - b).map((g) => `${nameOf(g)} ×${dice.filter((d) => d === g).length}`).join(' · ') : null

  return (
    <section className={`bc-stage reveal d1 ${phase}${left > 0 && left < 5000 ? ' hurry' : ''}`} aria-label="Ván đang chạy">
      <Lantern className="one" />
      <Lantern className="two" />
      <div className="bc-round">
        <span className="bc-gn">#{round?.gn ?? '—'}</span>
        <span className={`bc-phase ${phase}`} role="status">{PHASES[phase]}</span>
        {round?.set ? <span className="bc-phase set">Ván đã đặt cầu</span> : null}
      </div>

      <div className="bc-plate">
        <Ring share={share} />
        <img className="bc-dish" src="/baucua/dia.png" alt="" />
        {dice && opened ? (
          <div className="bc-dice" key={round?.gn}>
            {dice.map((d, i) => (
              <Die key={i} gate={d} style={DICE_AT[i]} />
            ))}
          </div>
        ) : null}
        <img className="bc-bowl" src="/baucua/bat.png" alt="" />
      </div>
      <div className="bc-count" aria-live="off">
        {phase === 'betting' ? (
          <>
            <b>{Math.ceil(left / 1000)}</b> giây nữa khoá cược
          </>
        ) : (
          (result ?? (phase === 'none' ? 'Chưa có ván nào đang chạy' : phase === 'void' ? 'Cược của ván được hoàn lại' : 'Bát còn úp'))
        )}
      </div>

      {jackpot ? (
        <div className={`bc-slot${pop && stopped ? ' popped' : ''}`}>
          <img className="bc-jar" src="/baucua/hu.png" alt="" />
          <div className="bc-pot">
            <span>{lucky ? 'Hũ Đại Lộc' : 'Hũ Bầu Cua'}</span>
            <b>{table?.jackpot ? <Num value={table.jackpot.pot} /> : '—'}</b>
          </div>
          {lucky ? (
            <div className="bc-lucky" aria-label="Mã may mắn của ván">
              <span>Mã may mắn</span>
              <b>{round?.jpTicket === undefined ? '—' : ticket(round.jpTicket)}</b>
            </div>
          ) : (
            <div className="bc-reels" aria-label="Bốn ô quay của hũ">
              {[0, 1, 2, 3].map((i) => (
                <Reel key={i} gate={opened && cells ? (cells[i] ?? null) : null} turning={opened && cells !== null && since < REEL_FIRST_MS + i * REEL_NEXT_MS && since >= 0} />
              ))}
            </div>
          )}
          {pop && stopped ? (
            <div className="bc-boom" key={round?.gn}>
              <img className="spark" src="/baucua/phao.png" alt="" />
              <img className="word" src="/baucua/nohu.png" alt="Nổ hũ" />
              <b>{fmt(pop.amount ?? 0)}</b>
              <small>
                {lucky ? `mã ${round?.jpTicket === undefined ? '—' : ticket(round.jpTicket)}` : `bốn ${nameOf(pop.gate)}`} · chia {pop.shares} người, {pop.real.length} người thật
              </small>
            </div>
          ) : null}
        </div>
      ) : null}
    </section>
  )
}

// ---------------------------------------------------------------------------------------------------------------------------------
// The six gates
// ---------------------------------------------------------------------------------------------------------------------------------

function Gates({ table, total }: { table: Table | null; total: number }): ReactNode {
  const round = table?.round ?? null
  const dice = round ? diceOf(round) : null
  const cells = round ? cellsOf(round) : null
  const most = Math.max(1, ...(table?.gates ?? []).map((g) => g.stake + g.virtualStake))
  const guests = table?.guests ?? null
  return (
    <div className="bc-gates">
      {ANIMALS.map((a, gate) => {
        const g = table?.gates.find((x) => x.gate === gate)
        const stake = g?.stake ?? 0
        const shown = g?.virtualStake ?? 0
        const times = dice ? returnMultiple(gate, dice, cells) - 1 : 0
        const lit = (cells ?? []).find((c) => c.gate === gate) ?? null
        return (
          <article key={a.key} className={`bc-gate ${a.key}${times > 0 ? ' won' : ''}${lit ? ' lit' : ''}`}>
            <div className="bc-gate-art">
              <img src={gold(gate)} alt="" />
              <h3>{a.name}</h3>
              {times > 0 ? <span className="bc-times">ăn {times} lần</span> : null}
              {lit ? <Lit cell={lit} small /> : null}
            </div>
            <div className="bc-gate-body">
              <div className="bc-gate-real">
                <span>Tiền thật</span>
                <b>
                  <Num value={stake} />
                </b>
              </div>
              <div className="bc-bar" aria-hidden="true">
                <i style={{ transform: `scaleX(${stake / most})` }} />
                <i className="shown" style={{ transform: `scaleX(${(stake + shown) / most})` }} />
              </div>
              <dl>
                <dt>Người thật</dt>
                <dd>{g?.players ?? 0}</dd>
                <dt>Tiền ảo</dt>
                <dd>{guests === null ? '—' : <Num value={shown} show={compact} />}</dd>
                <dt>Người ảo</dt>
                <dd>{guests === null ? '—' : (g?.virtualPlayers ?? 0)}</dd>
                <dt>Nhà cái nếu ra 3 {a.name}</dt>
                <dd>
                  <Net value={total - stake * returnMultiple(gate, [gate, gate, gate], cells)} />
                </dd>
              </dl>
            </div>
          </article>
        )
      })}
    </div>
  )
}

// ---------------------------------------------------------------------------------------------------------------------------------
// The two levers: the round's three dice, the jackpot's pop
// ---------------------------------------------------------------------------------------------------------------------------------

function Preview({ dice, table, total, cells }: { dice: readonly number[]; table: Table | null; total: number; cells?: readonly api.BauCuaCell[] | null }): ReactNode {
  const gates = [...new Set(dice)].sort((a, b) => a - b)
  const paid = gates.reduce((sum, gate) => sum + (table?.gates.find((g) => g.gate === gate)?.stake ?? 0) * returnMultiple(gate, dice, cells), 0)
  return (
    <div className="bc-preview">
      {gates.map((gate) => {
        const g = table?.gates.find((x) => x.gate === gate)
        const shown = returnMultiple(gate, dice, cells) - 1
        return (
          <div key={gate}>
            <span>
              <b>{nameOf(gate)}</b> ăn {shown} lần
            </span>
            <span>{(g?.stake ?? 0) > 0 ? `trả ${fmt((g?.stake ?? 0) * (shown + 1))} cho ${g?.players ?? 0} người` : 'chưa ai cược'}</span>
          </div>
        )
      })}
      <div className="sum">
        <span>Nhà cái, theo cược lúc này</span>
        <Net value={total - paid} />
      </div>
    </div>
  )
}

function Setter({
  gid,
  table,
  total,
  busy,
  onSet,
  onClear,
}: {
  gid: number
  table: Table | null
  total: number
  busy: boolean
  onSet: (dice: readonly number[], cells: readonly api.BauCuaCell[]) => void
  onClear: () => void
}): ReactNode {
  const [picked, setPicked] = useState<number[]>([])
  const [lit, setLit] = useState<PickedCell[]>(noCells)
  const pending = table?.pending ?? null
  const bonus = table?.bonus ?? null
  // A result already waiting when the page opens is what the dice and the cells show; from then on they are the admin's own.
  const seen = useRef<number | null>(null)
  useEffect(() => {
    if (table && seen.current !== gid) {
      seen.current = gid
      setPicked(table.pending ? [table.pending.die1, table.pending.die2, table.pending.die3] : [])
      setLit(
        table.pending?.cells && table.pending.cells.length === CELLS_PER_ROUND
          ? table.pending.cells.map((c) => ({ gate: c.gate, dice: c.dice, payout: c.payout }))
          : noCells(),
      )
    }
  }, [gid, table])
  const open = table?.round?.status === 1
  const full = picked.length === 3
  // The cells: none at all (the close draws them, as it does an unset round's), or every one of them on a gate of its own.
  const chosen: api.BauCuaCell[] = lit.every((c) => c.gate !== null) ? lit.map((c) => ({ gate: c.gate ?? 0, dice: c.dice, payout: c.payout })) : []
  const litState = lit.every((c) => c.gate === null) ? 'none' : chosen.length > 0 && chosen[0].gate !== chosen[1].gate ? 'ok' : 'bad'
  const change = (at: number, part: Partial<PickedCell>): void => setLit((all) => all.map((c, i) => (i === at ? { ...c, ...part } : c)))

  return (
    <section className="card card-pad bc-setter reveal d2">
      <Head
        title="Đặt kết quả"
        note={open ? `Áp cho ván #${table?.round?.gn} lúc khoá cược. Không đặt gì thì xóc ngẫu nhiên.` : 'Áp cho ván kế tiếp, lúc khoá cược. Không đặt gì thì xóc ngẫu nhiên.'}
      />
      {pending ? (
        <div className="bc-pending">
          <span className="bc-row">
            <Die gate={pending.die1} small />
            <Die gate={pending.die2} small />
            <Die gate={pending.die3} small />
          </span>
          <span>
            <b>Cầu đang chờ</b>
            <small>
              {pending.createdBy} · {clock(pending.createdAt)}
            </small>
            {pending.cells ? (
              <span className="bc-lits">
                {pending.cells.map((c, i) => (
                  <Lit key={i} cell={c} small />
                ))}
              </span>
            ) : null}
          </span>
          <button type="button" className="btn" disabled={busy} onClick={onClear}>
            Huỷ cầu
          </button>
        </div>
      ) : null}
      <div className="bc-picked" aria-label="Ba viên đã chọn">
        {[0, 1, 2].map((i) =>
          i < picked.length ? (
            <button key={i} type="button" className="bc-die" title="Bấm để bỏ viên này" onClick={() => setPicked((p) => p.filter((_, k) => k !== i))}>
              <img src={icon(picked[i])} alt={`Viên ${i + 1}: ${nameOf(picked[i])}, bấm để bỏ`} />
            </button>
          ) : (
            <span key={i} className="bc-die empty" aria-hidden="true">
              {i + 1}
            </span>
          ),
        )}
        <span className="bc-dim">{full ? 'Bấm vào viên để bỏ' : `Bấm ${3 - picked.length} linh vật nữa`}</span>
      </div>
      <div className="bc-pick">
        {ANIMALS.map((a, gate) => {
          const times = picked.filter((d) => d === gate).length
          return (
            <button
              key={a.key}
              type="button"
              className={`bc-mascot ${a.key}${times > 0 ? ' on' : ''}`}
              disabled={full && times === 0}
              onClick={() => setPicked((p) => (p.length < 3 ? [...p, gate] : p))}
            >
              <img src={gold(gate)} alt="" />
              <span>{a.name}</span>
              {times > 0 ? <i>×{times}</i> : null}
            </button>
          )
        })}
      </div>
      {bonus ? (
        <div className="bc-cells-pick">
          <h3>
            Ô thưởng <small>tuỳ chọn — không chọn thì vẫn rút theo bảng</small>
          </h3>
          {lit.map((c, at) => (
            <div key={at} className="bc-cell-pick">
              <div className="bc-pick six">
                {ANIMALS.map((a, gate) => (
                  <button
                    key={a.key}
                    type="button"
                    className={`bc-mascot ${a.key}${c.gate === gate ? ' on' : ''}`}
                    disabled={lit.some((o, k) => k !== at && o.gate === gate)}
                    aria-label={`Ô ${at + 1}: ${a.name}`}
                    onClick={() => change(at, { gate: c.gate === gate ? null : gate })}
                  >
                    <img src={gold(gate)} alt="" />
                    <span>{a.name}</span>
                  </button>
                ))}
              </div>
              <div className="bc-cell-row">
                <div className="bc-dice-count" role="group" aria-label={`Ô ${at + 1}: số viên`}>
                  {[1, 2, 3].map((n) => (
                    <button key={n} type="button" className={c.dice === n ? 'on' : undefined} onClick={() => change(at, { dice: n, payout: null })}>
                      {n} viên
                    </button>
                  ))}
                </div>
                <label className="bc-cell-pay">
                  <span>Hệ số</span>
                  <select
                    className="input"
                    value={c.payout === null ? '' : String(c.payout)}
                    onChange={(e) => change(at, { payout: e.target.value === '' ? null : Number(e.target.value) })}
                  >
                    <option value="">Rút theo bảng</option>
                    {bonus.rows
                      .filter((row) => row.dice === c.dice)
                      .map((row) => (
                        <option key={row.payout} value={row.payout}>
                          ×{row.payout} ({((row.weight / bonus.totalWeight) * 100).toLocaleString('vi-VN', { maximumFractionDigits: 1 })}%)
                        </option>
                      ))}
                  </select>
                </label>
              </div>
            </div>
          ))}
          {litState === 'bad' ? <p className="bc-warn">Chọn đủ {CELLS_PER_ROUND} ô, mỗi ô một con khác nhau — hoặc bỏ trống cả hai để máy rút.</p> : null}
          {litState === 'ok' ? (
            <button type="button" className="btn" onClick={() => setLit(noCells())}>
              Bỏ ô đã chọn
            </button>
          ) : null}
        </div>
      ) : null}
      {full ? <Preview dice={picked} table={table} total={total} cells={chosen} /> : null}
      <div className="bc-actions">
        <button type="button" className="btn primary" disabled={busy || !full || litState === 'bad'} onClick={() => onSet(picked, chosen)}>
          {pending ? 'Thay cầu đang chờ' : 'Đặt cầu'}
        </button>
        <button type="button" className="btn" disabled={picked.length === 0 && litState === 'none'} onClick={() => { setPicked([]); setLit(noCells()) }}>
          Chọn lại
        </button>
      </div>
    </section>
  )
}

function Jackpot({
  table,
  lucky,
  busy,
  onPop,
  onOpen,
}: {
  table: Table | null
  lucky: boolean
  busy: boolean
  onPop: (gate: number) => void
  onOpen: (gn: number) => void
}): ReactNode {
  const [picked, setPicked] = useState<number | null>(null)
  // Bầu Cua Mini's jar is no animal's: its ask names gate 0 alone and its shares go by what a player staked over the whole round
  // (docs/cong/go88/HOP-DONG-BAU-CUA-MINI.md §6), so there is nothing to pick.
  const gate = lucky ? 0 : picked
  // The round the admin is being asked about: the question goes away with it.
  const [asking, setAsking] = useState<number | null>(null)
  const pool = table?.jackpot ?? null
  const round = table?.round ?? null
  const sharing = (table?.gates ?? []).filter((g) => lucky || g.gate === gate)
  const real = sharing.reduce((sum, g) => sum + g.stake, 0)
  const all = real + sharing.reduce((sum, g) => sum + g.virtualStake, 0)
  const players = lucky ? (table?.bettors.length ?? 0) : (sharing[0]?.players ?? 0)
  const where = lucky ? 'trong ván' : 'trên cửa'
  const standing = pool?.asks.find((a) => a.status === 1 && a.gn === round?.gn) ?? null
  const open = round?.status === 1

  return (
    <section className="card card-pad bc-jackpot reveal d2">
      <Head
        title={lucky ? 'Nổ hũ Đại Lộc' : 'Nổ hũ'}
        note={pool ? `Mầm ${fmt(pool.seed)} · góp ${(pool.contributionBps / 100).toLocaleString('vi-VN')}% tổng cược mỗi ván${pool.cap ? ` · trần ${fmt(pool.cap)}` : ''}` : undefined}
      >
        <b className="bc-pot-small">{pool ? <Num value={pool.pot} /> : '—'}</b>
      </Head>
      {pool && !pool.on ? <p className="bc-off">{api.JACKPOT_OFF_WORDS}</p> : null}
      {standing ? (
        <div className="bc-pending gold">
          {standing.gate !== null && !lucky ? <Die gate={standing.gate} small /> : null}
          <span>
            <b>{lucky ? 'Đang hẹn nổ hũ Đại Lộc' : `Đang hẹn nổ con ${nameOf(standing.gate)}`}</b>
            <small>
              ván #{standing.gn} · {standing.askedBy} · {clock(standing.askedAt)}
            </small>
          </span>
        </div>
      ) : null}
      {lucky ? (
        <div className="bc-facts three">
          <div>
            <span>Người thật cược</span>
            <b>
              <Num value={real} />
            </b>
            <small>{players} người</small>
          </div>
          <div>
            <span>Khách ảo cược</span>
            <b>
              <Num value={all - real} />
            </b>
            <small>chỉ để hiện</small>
          </div>
          <div>
            <span>Người thật hưởng</span>
            <b className="bc-num">{all > 0 ? `${((real / all) * 100).toLocaleString('vi-VN', { maximumFractionDigits: 1 })}%` : '—'}</b>
            <small>nếu nổ lúc này</small>
          </div>
        </div>
      ) : (
        <div className="bc-pick six">
          {ANIMALS.map((a, g) => (
            <button
              key={a.key}
              type="button"
              className={`bc-mascot ${a.key}${gate === g ? ' on' : ''}`}
              aria-pressed={gate === g}
              onClick={() => {
                setPicked(g)
                setAsking(null)
              }}
            >
              <img src={gold(g)} alt="" />
              <span>{a.name}</span>
            </button>
          ))}
        </div>
      )}
      <p className="bc-dim">
        {lucky
          ? 'Ván đang chạy nổ lúc khoá cược: hũ chia cho mọi người cược ván đó theo tổng tiền cược, không kể cược con nào, rồi về mầm. Xúc xắc và mã may mắn giữ nguyên. Không ai cược thì lệnh bị huỷ.'
          : 'Ván đang chạy nổ lúc khoá cược: bốn ô cùng một con, hũ chia cho mọi người cược con đó theo tiền cược, rồi về mầm. Không ai cược con đó thì lệnh bị huỷ.'}
      </p>
      {gate !== null && open && !standing && asking === round?.gn ? (
        <div className="bc-confirm" role="alertdialog" aria-label="Xác nhận nổ hũ">
          <p>
            Nổ <b>{pool ? fmt(pool.pot) : 'hũ'}</b>
            {lucky ? null : (
              <>
                {' '}
                ở con <b>{nameOf(gate)}</b>
              </>
            )}
            , ván #{round?.gn ?? '—'}?
          </p>
          <small>
            {real > 0
              ? all > real
                ? `${players} người thật ${where}, nhận khoảng ${fmt(((pool?.pot ?? 0) * real) / all)} theo cược lúc này.`
                : `Chỉ có ${players} người thật ${where}: nhận cả hũ.`
              : `Chưa có người thật nào ${where} này.`}
          </small>
          <div className="bc-actions">
            <button
              type="button"
              className="btn danger"
              disabled={busy}
              onClick={() => {
                setAsking(null)
                onPop(gate)
              }}
            >
              {lucky ? 'Nổ hũ Đại Lộc' : `Nổ hũ con ${nameOf(gate)}`}
            </button>
            <button type="button" className="btn" onClick={() => setAsking(null)}>
              Thôi
            </button>
          </div>
        </div>
      ) : (
        <button type="button" className="btn danger block" disabled={busy || gate === null || !open || standing !== null || pool?.on === false} onClick={() => setAsking(round?.gn ?? null)}>
          {standing ? 'Ván này đã có lệnh nổ' : !open ? 'Chờ ván sau nhận cược' : gate === null ? 'Chọn một con để nổ' : lucky ? 'Nổ hũ Đại Lộc' : `Nổ hũ con ${nameOf(gate)}`}
        </button>
      )}

      <h3 className="bc-sub">Các lệnh nổ gần đây</h3>
      <ul className="bc-asks">
        {(pool?.asks ?? []).map((a) => (
          <li key={a.id}>
            {lucky ? <img src="/baucua/hu.png" alt="Hũ" /> : a.gate !== null ? <img src={icon(a.gate)} alt={nameOf(a.gate)} /> : <i aria-hidden="true">?</i>}
            <div>
              <button type="button" className="bc-link" onClick={() => onOpen(a.gn)}>
                #{a.gn}
              </button>
              <span className={`bc-state s${a.status}`}>{ASK_STATES[a.status] ?? a.status}</span>
              {a.status === 2 && a.amount !== null ? (
                <span>
                  {fmt(a.amount)} · {a.realShares} người thật nhận {fmt(a.realPaid)}
                </span>
              ) : null}
              <small>
                {a.askedBy} · {clock(a.askedAt)}
                {a.reason ? ` · ${a.reason}` : ''}
              </small>
            </div>
          </li>
        ))}
        {(pool?.asks ?? []).length === 0 ? <li className="bc-dim">Chưa có lệnh nổ nào.</li> : null}
      </ul>
    </section>
  )
}

// ---------------------------------------------------------------------------------------------------------------------------------
// Who bets, the day, the rounds
// ---------------------------------------------------------------------------------------------------------------------------------

function Bettors({ table, guests }: { table: Table | null; guests: number | null }): ReactNode {
  const round = table?.round ?? null
  const dice = round ? diceOf(round) : null
  const cells = round ? cellsOf(round) : null
  const paid = round?.status === 3
  const bettors = table?.bettors ?? []
  return (
    <section className="card card-pad reveal d2">
      <Head title="Người cược ván này" note={`${bettors.length} người thật${guests !== null ? ` · ${guests} khách ảo trong phòng` : ''}`} />
      {bettors.length === 0 ? (
        <p className="bc-empty">Ván này chưa có người thật cược.</p>
      ) : (
        <div className="bc-people">
          <div className="bc-people-head" aria-hidden="true">
            <span>Người chơi</span>
            <span>Cược từng con</span>
            <span>Tổng cược</span>
            <span>Được trả</span>
            <span>Số dư</span>
          </div>
          {bettors.map((b) => (
            <div key={b.playerId} className="bc-person">
              <Who {...b} />
              <Stakes gates={b.gates} dice={dice} cells={cells} />
              <div data-label="Tổng cược" className="bc-num">{fmt(b.stake)}</div>
              <div data-label="Được trả" className="bc-num">
                {paid && b.returned !== null ? (
                  <>
                    {fmt(b.returned)} <Net value={b.returned - b.stake} />
                  </>
                ) : dice ? (
                  <span className="bc-dim">{fmt(b.gates.reduce((sum, g) => sum + g.amount * returnMultiple(g.gate, dice, cells), 0))}</span>
                ) : (
                  <span className="bc-dim">chờ mở bát</span>
                )}
              </div>
              <div data-label="Số dư" className="bc-num">{fmt(b.balance)}</div>
            </div>
          ))}
        </div>
      )}
    </section>
  )
}

/** The bonus cells of the version that has them: the round's, and the table they are drawn from. */
function BonusBoard({ table }: { table: Table | null }): ReactNode {
  const bonus = table?.bonus ?? null
  const round = table?.round ?? null
  const cells = round ? cellsOf(round) : null
  const counts = [1, 2, 3]
  return (
    <section className="card card-pad reveal d2">
      <Head
        title="Ô thưởng"
        note={bonus ? `${bonus.cellsPerRound} ô mỗi ván, mỗi ô một con, rút lúc khoá cược — admin đặt được ở ô "Đặt kết quả".` : undefined}
      />
      <div className="bc-lits big">
        {cells && cells.length > 0 ? (
          cells.map((c, i) => <Lit key={i} cell={c} />)
        ) : (
          <span className="bc-dim">{round?.status === 1 ? 'Ván đang cược: ô thưởng rút lúc khoá cược.' : 'Chưa có ô thưởng của ván này.'}</span>
        )}
      </div>
      {bonus ? (
        <div className="bc-table">
          {counts.map((n) => {
            const rows = bonus.rows.filter((row) => row.dice === n)
            if (rows.length === 0) return null
            return (
              <div key={n} className="bc-table-row">
                <b>{n} viên</b>
                <span>
                  {rows.map((row) => (
                    <i key={row.payout}>
                      ×{row.payout}
                      <small>{((row.weight / bonus.totalWeight) * 100).toLocaleString('vi-VN', { maximumFractionDigits: 1 })}%</small>
                    </i>
                  ))}
                </span>
              </div>
            )
          })}
        </div>
      ) : null}
      <p className="bc-dim">Bản này không có hũ. Một ô chỉ ăn khi con của nó ra ĐÚNG số viên ghi trên ô; ăn theo hệ số của ô thay cho trả thường.</p>
    </section>
  )
}

function Today({ day }: { day: api.BauCuaDay | null }): ReactNode {
  if (!day) return <section className="card card-pad"><Head title="Hôm nay" /><div className="bc-loading" /></section>
  const t = day.totals
  const most = Math.max(1, ...day.gates.map((g) => g.shown))
  const dice = day.gates.reduce((sum, g) => sum + g.shown, 0)
  const facts: Array<[string, ReactNode, string?]> = [
    ['Nhà cái', <Net key="n" value={t.stake - t.returned} />, 'cược trừ trả thưởng'],
    ['Tổng cược', <Num key="s" value={t.stake} />],
    ['Trả thưởng', <Num key="r" value={t.returned} />],
    ['Người chơi', <Num key="p" value={t.players} />, `${t.roundsWithBets} ván có cược`],
    ['Ván đã chạy', <Num key="o" value={t.rounds} />, t.voided > 0 ? `huỷ ${t.voided}, hoàn ${fmt(t.refunded)}` : `đặt cầu ${t.set}`],
    ['Hũ trả người thật', <Num key="j" value={t.jackpotPaid} />, `${t.pops} lần nổ`],
  ]
  return (
    <section className="card card-pad reveal d3">
      <Head title="Hôm nay" note={`Từ 0 giờ ngày ${new Date(day.since).toLocaleDateString('vi-VN')}, tiền thật`} />
      <div className="bc-facts">
        {facts.map(([label, value, note]) => (
          <div key={label}>
            <span>{label}</span>
            <b>{value}</b>
            {note ? <small>{note}</small> : null}
          </div>
        ))}
      </div>
      <div className="bc-day">
        <div>
          <h3 className="bc-sub">Mỗi con đã ra bao nhiêu viên</h3>
          <div className="bc-freq">
            {day.gates.map((g) => (
              <div key={g.gate} className={ANIMALS[g.gate].key}>
                <img src={icon(g.gate)} alt="" />
                <span>{nameOf(g.gate)}</span>
                <div className="bc-track">
                  <i style={{ transform: `scaleX(${g.shown / most})` }} />
                </div>
                <b className="bc-num">{fmt(g.shown)}</b>
                <small className="bc-num">{dice > 0 ? `${((g.shown / dice) * 100).toLocaleString('vi-VN', { maximumFractionDigits: 1 })}%` : '—'}</small>
              </div>
            ))}
          </div>
          <p className="bc-dim">Xóc đều thì mỗi con khoảng 16,7%.</p>
        </div>
        <div>
          <h3 className="bc-sub">Người chơi hôm nay</h3>
          <p className="bc-dim">Tổng cược, rồi người chơi được hay mất.</p>
          {day.players.length === 0 ? <p className="bc-empty">Hôm nay chưa có người thật cược.</p> : null}
          <ul className="bc-ranks">
            {day.players.map((p) => (
              <li key={p.playerId}>
                <Who {...p} />
                <span>
                  <b className="bc-num">{fmt(p.stake)}</b>
                  <small>
                    {p.rounds} ván, thắng {p.wins}
                  </small>
                </span>
                <span>
                  <Net value={p.returned - p.stake} />
                  {p.jackpot > 0 ? <small>hũ {fmt(p.jackpot)}</small> : null}
                </span>
              </li>
            ))}
          </ul>
        </div>
      </div>
    </section>
  )
}

function History({ table, onOpen }: { table: Table | null; onOpen: (gn: number) => void }): ReactNode {
  const [wanted, setWanted] = useState('')
  const history = table?.history ?? []
  const gn = Number(wanted.replace(/\D/g, ''))
  function find(e: FormEvent): void {
    e.preventDefault()
    if (gn > 0) onOpen(gn)
  }
  return (
    <section className="card card-pad reveal d3">
      <Head title="Lịch sử ván" note={`${history.length} ván gần nhất, mới nhất đứng đầu. Bấm một ván để xem chi tiết.`}>
        <form className="bc-find" onSubmit={find}>
          <input className="input" inputMode="numeric" placeholder="Số ván" aria-label="Tra số ván" value={wanted} onChange={(e) => setWanted(e.target.value)} />
          <button type="submit" className="btn" disabled={!(gn > 0)}>
            Tra ván
          </button>
        </form>
      </Head>
      <div className="bc-road">
        {history.map((h) => (
          <button key={h.gn} type="button" className={`${h.set ? 'set' : ''}${h.popped ? ' popped' : ''}`} onClick={() => onOpen(h.gn)}>
            <small>#{h.gn}</small>
            <span className="bc-row">
              <img src={icon(h.die1)} alt={nameOf(h.die1)} />
              <img src={icon(h.die2)} alt={nameOf(h.die2)} />
              <img src={icon(h.die3)} alt={nameOf(h.die3)} />
            </span>
            {h.reels ? <Cells cells={h.reels} /> : null}
            {h.jpTicket === undefined ? null : <small className="bc-tn">{ticket(h.jpTicket)}</small>}
            {h.cells ? (
              <span className="bc-lits">
                {h.cells.map((c, i) => (
                  <Lit key={i} cell={c} small />
                ))}
              </span>
            ) : null}
            {h.players > 0 ? <Net value={h.stake - h.returned} /> : <small>không cược</small>}
          </button>
        ))}
        {history.length === 0 ? <p className="bc-empty">Chưa có ván nào.</p> : null}
      </div>
      <p className="bc-dim">Số dưới mỗi ván: nhà cái lời lỗ. Viền đỏ là ván đã đặt cầu, nền vàng là ván nổ hũ.</p>
    </section>
  )
}

function RoundSheet({ gid, gn, onClose, onExpired }: { gid: number; gn: number; onClose: () => void; onExpired: () => void }): ReactNode {
  const [detail, setDetail] = useState<api.BauCuaRoundDetail | null>(null)
  const [problem, setProblem] = useState<string | null>(null)
  const close = useRef<HTMLButtonElement>(null)
  useEffect(() => {
    let alive = true
    setDetail(null)
    setProblem(null)
    api.getBauCuaRound(gid, gn).then((r) => {
      if (!alive) return
      if (r.ok) setDetail(r.value)
      else if (r.status === 401) onExpired()
      else setProblem(r.status === 404 ? `Không có ván #${gn} (ván quá 30 ngày đã được nén).` : 'Không đọc được ván này, thử lại sau.')
    }).catch(() => {
      if (alive) setProblem('Không đọc được ván này, thử lại sau.')
    })
    return () => {
      alive = false
    }
  }, [gid, gn, onExpired])
  useEffect(() => {
    close.current?.focus()
    const key = (e: KeyboardEvent): void => {
      if (e.key === 'Escape') onClose()
    }
    window.addEventListener('keydown', key)
    return () => window.removeEventListener('keydown', key)
  }, [onClose])

  const dice = detail ? diceOf(detail.round) : null
  const bettors = detail?.bettors ?? []
  const stake = bettors.reduce((sum, b) => sum + b.stake, 0)
  const settled = detail?.round.status === 3
  const returned = bettors.reduce((sum, b) => sum + (b.returned ?? 0), 0)
  return (
    <div className="bc-sheet-back" role="presentation" onClick={onClose}>
      <aside className="bc-sheet" role="dialog" aria-modal="true" aria-label={`Ván #${gn}`} onClick={(e) => e.stopPropagation()}>
        <div className="bc-sheet-head">
          <h2>Ván #{gn}</h2>
          <button ref={close} type="button" className="btn" onClick={onClose}>
            Đóng
          </button>
        </div>
        {problem ? <p className="bc-empty">{problem}</p> : null}
        {!detail && !problem ? <div className="bc-loading" /> : null}
        {detail ? (
          <>
            <div className="bc-sheet-result">
              {dice ? dice.map((d, i) => <Die key={i} gate={d} />) : <span className="bc-dim">{detail.round.status === 4 ? 'Ván đã huỷ, cược đã hoàn.' : 'Chưa có kết quả.'}</span>}
              {detail.round.reels ? <Cells cells={detail.round.reels} /> : null}
              {detail.round.jpTicket === undefined ? null : <span className="bc-tn">Mã may mắn {ticket(detail.round.jpTicket)}</span>}
              {detail.round.cells ? (
                <span className="bc-lits">
                  {detail.round.cells.map((c, i) => (
                    <Lit key={i} cell={c} />
                  ))}
                </span>
              ) : null}
            </div>
            <p className="bc-dim">
              Mở {new Date(detail.round.opensAt).toLocaleString('vi-VN')}
              {detail.round.settledAt ? ` · trả thưởng ${clock(detail.round.settledAt)}` : ''}
              {detail.set ? ` · đặt cầu bởi ${detail.set.createdBy} lúc ${clock(detail.set.createdAt)}` : ''}
            </p>
            {detail.pop ? (
              <div className="bc-pending gold">
                {detail.pop.gate !== null && detail.round.jpTicket === undefined ? <Die gate={detail.pop.gate} small /> : null}
                <span>
                  <b>Nổ hũ {fmt(detail.pop.amount ?? 0)}</b>
                  <small>
                    chia {detail.pop.shares} người · {detail.pop.real.length} người thật nhận {fmt(detail.pop.real.reduce((sum, r) => sum + r.won, 0))} · {detail.pop.askedBy}
                  </small>
                </span>
              </div>
            ) : null}
            <div className="bc-facts three">
              <div>
                <span>Cược</span>
                <b className="bc-num">{fmt(stake)}</b>
              </div>
              <div>
                <span>Trả thưởng</span>
                <b className="bc-num">{settled ? fmt(returned) : '—'}</b>
              </div>
              <div>
                <span>Nhà cái</span>
                <b>{settled ? <Net value={stake - returned} /> : '—'}</b>
              </div>
            </div>
            <h3 className="bc-sub">Người cược</h3>
            {bettors.length === 0 ? <p className="bc-empty">Không có người thật cược ván này.</p> : null}
            <ul className="bc-ranks">
              {bettors.map((b) => (
                <li key={b.playerId}>
                  <Who {...b} />
                  <span>
                    <b className="bc-num">{fmt(b.stake)}</b>
                    <small>lúc {clock(b.firstBetAt)}</small>
                  </span>
                  <span>
                    {settled && b.returned !== null ? <Net value={b.returned - b.stake} /> : '—'}
                    {detail.pop?.real.find((r) => r.playerId === b.playerId) ? <small>hũ {fmt(detail.pop.real.find((r) => r.playerId === b.playerId)?.won ?? 0)}</small> : null}
                  </span>
                  <Stakes gates={b.gates} dice={dice} cells={detail.round.cells} />
                </li>
              ))}
            </ul>
          </>
        ) : null}
      </aside>
    </div>
  )
}

// ---------------------------------------------------------------------------------------------------------------------------------
// The page
// ---------------------------------------------------------------------------------------------------------------------------------

export default function BauCua({ onExpired }: { onExpired: () => void }): ReactNode {
  const [gid, setGid] = useState(2012)
  const [served, setServed] = useState<readonly number[]>([])
  const [table, setTable] = useState<Table | null>(null)
  const [day, setDay] = useState<api.BauCuaDay | null>(null)
  const [skew, setSkew] = useState(0) // the server's clock less this browser's, ms
  const [stale, setStale] = useState(false)
  const [busy, setBusy] = useState(false)
  const [reload, setReload] = useState(0)
  const [sheet, setSheet] = useState<number | null>(null)
  const [toasts, setToasts] = useState<Toast[]>([])
  const toastId = useRef(0)
  const tabs: readonly number[] = [...GIDS, ...served]
  const jackpot = !NO_JACKPOT.includes(gid)
  const lucky = LUCKY_NUMBER.includes(gid)

  useEffect(() => {
    let alive = true
    api.getPortalGames().then((portal) => {
      if (alive && portal.ok) setServed(PORTAL_GIDS.filter((id) => portal.value.includes(id)))
    }).catch(() => undefined)
    return () => {
      alive = false
    }
  }, [])

  // The board: every two seconds while the tab is seen, and once more just after the round is due to close and to be paid, so the bowl
  // opens when the game's does.
  const marks = useRef<number[]>([])
  useEffect(() => {
    let alive = true
    let timer = 0
    async function tick(): Promise<void> {
      if (!document.hidden) {
        const sent = Date.now()
        const t = await api.getBauCuaTable(gid).catch(() => null)
        if (!alive) return
        if (t?.ok) {
          setTable(t.value)
          setStale(false)
          const ahead = ms(t.value.now) - (sent + Date.now()) / 2
          setSkew(ahead)
          const r = t.value.round
          marks.current = r ? [ms(r.closesAt) + 350, ms(r.settlesAt) + 350, ms(r.endsAt) + 350].map((at) => at - ahead) : []
        } else if (t?.status === 401) {
          onExpired()
          return
        } else {
          setStale(true)
        }
      }
      const now = Date.now()
      const next = Math.min(POLL_MS, ...marks.current.map((at) => at - now).filter((wait) => wait > 0))
      timer = window.setTimeout(() => void tick(), Math.max(150, next))
    }
    void tick()
    const seen = (): void => {
      if (!document.hidden) {
        window.clearTimeout(timer)
        void tick()
      }
    }
    document.addEventListener('visibilitychange', seen)
    return () => {
      alive = false
      window.clearTimeout(timer)
      document.removeEventListener('visibilitychange', seen)
    }
  }, [gid, reload, onExpired])

  // The day: every fifteen seconds, and as soon as another round has ended.
  const newest = table?.history[0]?.gn ?? null
  useEffect(() => {
    let alive = true
    async function read(): Promise<void> {
      if (document.hidden) return
      const d = await api.getBauCuaDay(gid).catch(() => null)
      if (!alive) return
      if (d?.ok) setDay(d.value)
      else if (d?.status === 401) onExpired()
    }
    void read()
    const h = window.setInterval(() => void read(), DAY_POLL_MS)
    return () => {
      alive = false
      window.clearInterval(h)
    }
  }, [gid, newest, onExpired])

  const total = useMemo(() => (table?.gates ?? []).reduce((sum, g) => sum + g.stake, 0), [table])
  const closeSheet = useCallback(() => setSheet(null), [])

  function choose(id: number): void {
    if (id === gid) return
    setGid(id)
    setTable(null)
    setDay(null)
  }

  function toast(kind: Toast['kind'], text: string): void {
    const id = (toastId.current += 1)
    setToasts((list) => [...list, { id, kind, text }])
    window.setTimeout(() => setToasts((list) => list.map((t) => (t.id === id ? { ...t, leaving: true } : t))), 4600)
    window.setTimeout(() => setToasts((list) => list.filter((t) => t.id !== id)), 4900)
  }

  async function setCau(dice: readonly number[], cells: readonly api.BauCuaCell[]): Promise<void> {
    setBusy(true)
    const r = await api.setBauCuaResult(gid, dice[0], dice[1], dice[2], null, cells)
    setBusy(false)
    if (r.ok) {
      const lit = cells.length === 0 ? '' : `, ô thưởng ${cells.map((c) => `${nameOf(c.gate)} ${c.dice} viên ${c.payout === null ? '(rút bảng)' : `×${c.payout}`}`).join(' · ')}`
      toast('ok', `Đã đặt cầu ${dice.map(nameOf).join(' · ')}${lit}: áp lúc khoá cược.`)
      setReload((x) => x + 1)
    } else if (r.status === 401) onExpired()
    else if (r.error === 'disabled') toast('err', 'Chỉ đặt được khi đăng ký đóng.')
    else if (r.error === 'forbidden') toast('err', 'Cần quyền Super Admin.')
    else toast('err', 'Không đặt được cầu.')
  }

  async function clearCau(): Promise<void> {
    setBusy(true)
    const r = await api.clearBauCuaResult(gid)
    setBusy(false)
    if (r.ok) {
      toast('info', 'Đã huỷ cầu đang chờ.')
      setReload((x) => x + 1)
    } else if (r.status === 401) onExpired()
    else toast('err', 'Không huỷ được cầu.')
  }

  async function pop(gate: number): Promise<void> {
    setBusy(true)
    const r = await api.popJackpot(gid, gate, null)
    setBusy(false)
    if (r.ok) {
      if (r.value === 'asked')
        toast(
          'ok',
          lucky
            ? 'Đã hẹn nổ hũ Đại Lộc: nổ lúc khoá cược, chia cho mọi người cược ván này theo tổng tiền cược. Không ai cược thì lệnh bị huỷ.'
            : `Đã hẹn nổ hũ con ${nameOf(gate)}: nổ lúc khoá cược, chia cho người cược con này. Không ai cược thì lệnh bị huỷ.`,
        )
      else toast('info', 'Chưa hẹn nổ được: chưa có ván đang nhận cược, hoặc ván này đã có lệnh nổ.')
      setReload((x) => x + 1)
    } else if (r.status === 401) onExpired()
    else if (r.error === 'disabled') toast('err', api.JACKPOT_OFF_WORDS)
    else if (r.error === 'forbidden') toast('err', 'Cần quyền Super Admin.')
    else toast('err', 'Không nổ được hũ.')
  }

  return (
    <div className="bc">
      <div className="page-head">
        <div>
          <h1 className="page-title reveal">Bầu Cua</h1>
          <p className="page-sub reveal d1">Đặt kết quả ván đang chạy và nổ hũ. Chỉ áp khi đăng ký đóng.</p>
        </div>
        <div className="page-actions reveal d2">
          {stale ? <span className="pill fail">Mất kết nối, đang thử lại</span> : null}
          {tabs.length > 1 ? (
            <div className="bc-tabs" role="group" aria-label="Phiên bản">
              {tabs.map((g) => (
                <button key={g} type="button" className={g === gid ? 'on' : undefined} aria-pressed={g === gid} onClick={() => choose(g)}>
                  {GAMES[g]}
                </button>
              ))}
            </div>
          ) : null}
        </div>
      </div>

      <div className="bc-top">
        <Stage key={gid} table={table} skew={skew} jackpot={jackpot} lucky={lucky} />
        <Setter gid={gid} table={table} total={total} busy={busy} onSet={(dice, cells) => void setCau(dice, cells)} onClear={() => void clearCau()} />
      </div>
      <Gates table={table} total={total} />
      <div className="bc-mid">
        <Bettors table={table} guests={table?.guests ?? null} />
        {jackpot ? (
          <Jackpot key={gid} table={table} lucky={lucky} busy={busy} onPop={(gate) => void pop(gate)} onOpen={setSheet} />
        ) : (
          <BonusBoard table={table} />
        )}
      </div>
      <Today day={day} />
      <History table={table} onOpen={setSheet} />

      {sheet !== null ? <RoundSheet gid={gid} gn={sheet} onClose={closeSheet} onExpired={onExpired} /> : null}
      <div className="toasts" role="status">
        {toasts.map((t) => (
          <div key={t.id} className={`toast ${t.kind}${t.leaving ? ' leaving' : ''}`}>
            {t.text}
          </div>
        ))}
      </div>
    </div>
  )
}
