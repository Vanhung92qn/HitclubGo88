import { useCallback, useEffect, useMemo, useRef, useState } from 'react'
import type { CSSProperties, ReactNode } from 'react'
import * as api from './api'
import { CC30_SLOTS, TIER_NAMES, cc30SlotArt, cc30SlotName, cc30Symbol, orderKey, orderName } from './cc30Slots'
import type { Cc30SlotArt } from './cc30Slots'
import { Hero, HouseNet, Kpi, LiveDot, SOURCE_NAMES, SpanPicker, ago, clock, compact, money, percent, rtpOf, spanDays, usePolled, vietnamToday } from './SlotParts'
import type { Span } from './SlotParts'

// One version of the cc30 slot family, from its gid alone: its switch, its pools, what it has paid over a span of business days,
// who is playing it, the order waiting for a player's next paid spin, and the last sessions drawn with the game's own symbols
// (docs/cong/go88/THEM-SLOT-KTEK.md §6; the board is game.admin_cc30_slot_board, V282, the levers V962, the grids V963). A new
// version of the family needs no change here: gamePages.tsx gets one line, cc30Slots.ts one entry — a name, and the art block that
// gives its page the game's own look. A version with no art block still gets every figure, in the system's colours alone.
//
// Auto thua is NOT here, on the owner's rule: every game's auto-lose lives on the Auto thua page alone. This page shows what it
// stands at, and says where to change it.

const POLL_MS = 10_000
// What a running number takes to reach its new value, and what a new row takes to slide in.
const RUN_MS = 700
const SPANS = [
  { span: 'today' as Span, name: 'Hôm nay' },
  { span: '7d' as Span, name: '7 ngày' },
  { span: '30d' as Span, name: '30 ngày' },
  { span: 'custom' as Span, name: 'Tuỳ chọn' },
]
const ORDER_STATUS: Record<number, { name: string; pill: string }> = {
  1: { name: 'Đang chờ lượt', pill: 'warn' },
  2: { name: 'Đã áp', pill: '' },
  3: { name: 'Đã huỷ', pill: 'off' },
}

// CSS custom properties, set through the style object (the CSSOM: the admin CSP has no 'unsafe-inline', and this is no attribute).
function vars(values: Record<string, string | number>): CSSProperties {
  return values as CSSProperties
}

function lessMotion(): boolean {
  return typeof window !== 'undefined' && window.matchMedia('(prefers-reduced-motion: reduce)').matches
}

// A figure that runs up to its new value instead of jumping: the pool grows on every paid spin. It jumps when the machine asks for
// less motion, and it never shows a number the read did not give — only the way there.
function Running({ value }: { value: number }): ReactNode {
  const [shown, setShown] = useState(value)
  const from = useRef(value)
  useEffect(() => {
    const was = from.current
    from.current = value
    if (was === value || lessMotion()) {
      setShown(value)
      return undefined
    }

    const start = performance.now()
    let frame = requestAnimationFrame(function step(at: number): void {
      const t = Math.min(1, (at - start) / RUN_MS)
      setShown(t >= 1 ? value : Math.round(was + ((value - was) * (1 - ((1 - t) ** 3)))))
      if (t < 1) {
        frame = requestAnimationFrame(step)
      }
    })
    return () => cancelAnimationFrame(frame)
  }, [value])
  return <>{money(shown)}</>
}

// The code of a cell a reel does not have (Cc30SlotGrid.NoCell): the page draws nothing there.
const NO_CELL = 0

// A grid as the game shows it: reels across, rows down a reel, row 0 at the top (Cc30SlotGrid). A reel every row of which carries a
// symbol that fills a reel (Geralt) is drawn once, tall, as the game draws it; a cell a win covered is lit; a cell carrying the
// version's sub-symbol wears it in the corner.
//
// 🔴 The shape is the grid's own, never the art block's: a version's free game can be a different shape from its paid spin (Ngũ
// Long 9987 spins 5×3 and gives free spins on [3, 4, 4, 4, 3], 9906 is [2, 3, 4, 4, 3, 2] over six reels). Reels of unequal height
// come as a rectangle Rows tall, the tallest reel's height, with NO_CELL where a reel has no cell; those cells are left out and
// what the reel does hold is centred against the tall ones.
function Grid({ art, grid, big }: { art: Cc30SlotArt; grid: api.Cc30SlotGrid; big?: boolean }): ReactNode {
  const lit = new Set(grid.lit)
  const marks = new Set(grid.marks)
  const gilt = new Set(grid.gilt ?? [])
  return (
    <div className={`cc-grid${big ? ' big' : ''}`} style={vars({ '--cc-rows': grid.rows })}>
      {Array.from({ length: grid.reels }, (_, reel) => {
        const cells = Array.from({ length: grid.rows }, (_, row) => (reel * grid.rows) + row)
          .filter((at) => grid.cells[at] !== NO_CELL)
        const first = cells.length > 0 ? grid.cells[cells[0]!] : undefined
        const tall = first !== undefined && (art.tall ?? []).includes(first) && cells.every((at) => grid.cells[at] === first)
        if (tall) {
          const symbol = cc30Symbol(art, first, reel)
          return (
            <div
              className={`cc-reel tall${cells.some((at) => lit.has(at)) ? ' on' : ''}`}
              key={reel}
              style={vars({ '--cc-tall': cells.length })}
              data-code={first}
              data-rows={cells.length}
            >
              <img src={symbol.src} alt={symbol.name} title={symbol.name} />
            </div>
          )
        }

        return (
          <div className="cc-reel" key={reel} data-rows={cells.length}>
            {cells.map((at) => {
              const code = grid.cells[at]
              const symbol = code === undefined ? { src: '', name: '?' } : cc30Symbol(art, code, reel)
              // A version that frames its marked cells (Kho Báu Aztec's tall boxes) says so in its art block, and the gold ones
              // come marked a second way. A version that declares no boxes draws its marks exactly as it always did.
              const boxed = art.boxes && marks.has(at) ? (gilt.has(at) ? 'gold' : 'silver') : null
              const says = boxed ? `${symbol.name} · ${art.boxes![boxed]}` : symbol.name
              return (
                <div className={`cc-cell${lit.has(at) ? ' on' : ''}${boxed ? ` boxed ${boxed}` : ''}`} key={at} title={says} data-code={code}>
                  {symbol.src ? <img src={symbol.src} alt={says} /> : null}
                  {marks.has(at) && art.mark ? <img className="cc-mark" src={`${art.dir}/${art.mark.file}`} alt={art.mark.name} title={art.mark.name} /> : null}
                </div>
              )
            })}
          </div>
        )
      })}
    </div>
  )
}

// Every step of one session, under its row: the paid spin and then the free spins, each with what it paid.
function Steps({ art, steps }: { art: Cc30SlotArt; steps: api.Cc30SlotStepLine[] }): ReactNode {
  return (
    <div className="cc-steps">
      {steps.map((step) => (
        <div className="cc-step" key={step.version}>
          <span className="sl-kicker">
            {step.grid?.free ? 'Lượt miễn phí' : 'Lượt tính tiền'} #{step.version}
          </span>
          {step.grid ? <Grid art={art} grid={step.grid} /> : <span className="sl-sub">Bước này không có lưới.</span>}
          <span className={`cc-step-won${step.won > 0 ? ' won' : ''}`}>{step.won > 0 ? `+${money(step.won)}` : '—'}</span>
          {step.jackpotTier === null ? null : (
            <span className="sl-pill gold">nổ hũ {TIER_NAMES[step.jackpotTier] ?? step.jackpotTier} · {money(step.jackpotWon)}</span>
          )}
        </div>
      ))}
      {steps.length === 0 ? <span className="sl-sub">Đang tải…</span> : null}
    </div>
  )
}

export default function Cc30SlotPage({ gid, onExpired }: { gid: number; onExpired: () => void }): ReactNode {
  const today = vietnamToday()
  const [span, setSpan] = useState<Span>('today')
  const [custom, setCustom] = useState({ from: today, to: today })
  const [username, setUsername] = useState('')
  const [pick, setPick] = useState('')
  const [busy, setBusy] = useState(false)
  const [said, setSaid] = useState('')
  const [failed, setFailed] = useState('')
  const [grids, setGrids] = useState<Record<number, api.Cc30SlotStepLine[]>>({})
  const [opened, setOpened] = useState<number | null>(null)
  const [openSteps, setOpenSteps] = useState<{ id: number; steps: api.Cc30SlotStepLine[] } | null>(null)
  const { from, to } = spanDays(span, today, custom)
  const art = cc30SlotArt(gid)

  const loadBoard = useCallback(() => api.getCc30SlotBoard(gid, from, to), [gid, from, to])
  const { data, error, at, reload } = usePolled(loadBoard, POLL_MS, `${gid}:${from}:${to}`, onExpired)
  const loadGames = useCallback(() => api.getCc30Slots(), [])
  const { data: games } = usePolled(loadGames, POLL_MS, String(gid), onExpired)

  const board = data?.board
  const now = data?.now ?? new Date().toISOString()
  const game = (games ?? []).find((g) => g.gameId === gid)
  const kinds = game?.orders ?? []
  const chosen = kinds.find((o) => orderKey(o.kind, o.tier) === pick) ?? kinds[0]
  const pools = board?.pools ?? []
  const held = pools.reduce((sum, p) => sum + p.amount, 0)
  const bet = (board?.bySource ?? []).reduce((sum, s) => sum + s.bet, 0)
  const won = (board?.bySource ?? []).reduce((sum, s) => sum + s.won, 0)
  const sessions = (board?.bySource ?? []).reduce((sum, s) => sum + s.sessions, 0)
  const drawn = (board?.bySource ?? []).find((s) => s.source === 1)
  // The gamble is counted apart (V1057): it pays back every coin it takes, so counting it with the spins would pull the return
  // towards 100 % and hide what the machine gives back. A version with no gamble has three zeroes here and no card.
  const gamble = board?.gamble ?? { rounds: 0, bet: 0, won: 0 }
  const waiting = (board?.orders ?? []).filter((o) => o.status === 1)
  const recent = useMemo(() => board?.recent ?? [], [board])
  const idsKey = recent.map((r) => r.id).join(',')

  // The paid spin of every session the table lists, in one read (V963). It follows the board's own poll: the key is the ids it gave.
  useEffect(() => {
    if (art === null || idsKey === '') {
      setGrids({})
      return undefined
    }

    let alive = true
    void api.getCc30SlotGrids(gid, idsKey.split(',').map(Number), 1).then((result) => {
      if (alive && result.ok) {
        setGrids(Object.fromEntries(result.value.map((session) => [session.id, session.steps])))
      }
    })
    return () => {
      alive = false
    }
  }, [gid, idsKey, art])

  // The session the operator opened: all of its steps, the free spins with it.
  useEffect(() => {
    if (art === null || opened === null) {
      setOpenSteps(null)
      return undefined
    }

    let alive = true
    void api.getCc30SlotGrids(gid, [opened], api.CC30_SLOT_MOST_STEPS).then((result) => {
      if (alive && result.ok) {
        setOpenSteps({ id: opened, steps: result.value[0]?.steps ?? [] })
      }
    })
    return () => {
      alive = false
    }
  }, [gid, opened, art])

  // Rows the page has already drawn: a session that was not among them slides in.
  const seen = useRef<Set<number>>(new Set())
  const fresh = new Set(recent.map((r) => r.id).filter((id) => !seen.current.has(id)))
  useEffect(() => {
    seen.current = new Set(recent.map((r) => r.id))
  }, [recent])

  async function write(what: () => Promise<api.Result<null>>, done: string): Promise<void> {
    setBusy(true)
    setFailed('')
    setSaid('')
    const result = await what()
    setBusy(false)
    if (result.ok) {
      setSaid(done)
      reload()
      return
    }

    if (result.status === 401) {
      onExpired()
    } else if (result.error === 'forbidden') {
      setFailed('Cần quyền Super Admin.')
    } else if (result.error === 'csrf') {
      setFailed('Phiên bảo vệ đã cũ, tải lại trang rồi thử lại.')
    } else if (result.error === 'disabled') {
      setFailed('Lệnh chỉ áp được khi đăng ký công khai đang đóng (chế độ lab).')
    } else if (result.error === 'no_such_player') {
      setFailed('Không có tài khoản này.')
    } else {
      setFailed('Không gửi được lệnh.')
    }
  }

  return (
    <div className={`sl${art ? ' cc' : ''}`} style={art ? vars({ '--cc-accent': art.accent }) : undefined}>
      <Hero kicker={`Slot cc30 (Ktek) · ${game?.serviceId ? `dịch vụ ${game.serviceId} · ` : ''}#${gid}`} title={cc30SlotName(gid)}>
        {art?.title ? <img className="cc-title" src={art.title} alt="" /> : null}
        <LiveDot at={at} />
      </Hero>
      <SpanPicker span={span} custom={custom} onSpan={setSpan} onCustom={setCustom} spans={SPANS} />
      {error ? <p className="sl-error">{error}</p> : null}
      {failed ? <p className="sl-error" role="alert">{failed}</p> : null}
      {said ? <p className="sl-hint">{said}</p> : null}

      <div className="sl-kpis">
        <Kpi
          label="Công tắc game"
          value={board?.open ? 'Đang mở' : 'Đang đóng'}
          sub={board?.open ? 'người chơi vào được' : 'bật ở mục Game'}
          tone={board?.open ? undefined : 'down'}
        />
        <Kpi label="Hũ đang giữ" value={<Running value={held} />} sub={`${pools.length} quỹ`} tone="gold" />
        <Kpi label="Nhà cái giữ lại" value={<HouseNet value={bet - won} big />} sub={`${money(sessions)} phiên · cược ${compact(bet)}`} />
        <Kpi label="Trả lại (RTP)" value={percent(rtpOf(bet, won))} sub={drawn ? `phần tự rút: ${percent(rtpOf(drawn.bet, drawn.won))}` : 'chưa có phiên nào'} />
        {gamble.rounds > 0 ? (
          <Kpi
            label="Nhân đôi (tính riêng)"
            value={<HouseNet value={gamble.bet - gamble.won} big />}
            sub={`${money(gamble.rounds)} lượt · đặt ${compact(gamble.bet)} · trả lại ${percent(rtpOf(gamble.bet, gamble.won))}`}
          />
        ) : null}
        <Kpi
          label="Auto thua"
          value={`${((game?.autoLoseBp ?? board?.autoLoseBp ?? 0) / 100).toFixed(2).replace('.', ',')}%`}
          sub="đổi ở mục Auto thua"
          tone={(game?.autoLoseBp ?? board?.autoLoseBp ?? 0) > 0 ? 'down' : undefined}
        />
        <Kpi label="Lệnh đang chờ" value={money(waiting.length)} sub={waiting.length > 0 ? waiting.map((o) => o.username).join(', ') : 'không có'} tone={waiting.length > 0 ? 'warn' : undefined} />
      </div>

      <section className="sl-card">
        <div className="sl-ptitle">
          <h2>Lệnh cho lượt quay kế tiếp</h2>
          <span className="sl-sub">
            Áp cho lượt quay <b>có tính tiền</b> kế tiếp của tài khoản đó, rồi tiêu luôn. Lệnh mới thay lệnh đang chờ. Lượt miễn phí
            và lượt của bot không nhận lệnh.
          </span>
        </div>
        <div className="row-confirm" style={{ flexWrap: 'wrap' }}>
          <input
            className="input"
            style={{ maxWidth: '14rem' }}
            placeholder="Tài khoản"
            value={username}
            disabled={busy}
            onChange={(e) => setUsername(e.target.value)}
          />
          <select
            className="sl-scope"
            style={{ fontSize: '16px', minHeight: '36px' }}
            aria-label="Lệnh"
            value={chosen ? orderKey(chosen.kind, chosen.tier) : ''}
            disabled={busy || kinds.length === 0}
            onChange={(e) => setPick(e.target.value)}
          >
            {kinds.map((o) => (
              <option key={orderKey(o.kind, o.tier)} value={orderKey(o.kind, o.tier)}>
                {orderName(gid, o.kind, o.tier)}
              </option>
            ))}
          </select>
          <button
            type="button"
            className="btn sm primary"
            disabled={busy || !username.trim() || !chosen}
            onClick={() => write(() => api.orderCc30SlotSpin(gid, username.trim(), chosen!.kind, chosen!.tier), `Đã đặt lệnh "${orderName(gid, chosen!.kind, chosen!.tier)}" cho ${username.trim()}.`)}
          >
            {busy ? '…' : 'Đặt lệnh'}
          </button>
          <button
            type="button"
            className="btn sm"
            disabled={busy || !username.trim()}
            onClick={() => write(() => api.cancelCc30SlotOrder(gid, username.trim()), `Đã huỷ lệnh đang chờ của ${username.trim()}.`)}
          >
            Huỷ lệnh
          </button>
        </div>
        {board && board.orders.length > 0 ? (
          <div className="sl-table-wrap">
            <table className="sl-table">
              <thead>
                <tr>
                  <th>Lúc đặt</th>
                  <th>Tài khoản</th>
                  <th>Lệnh</th>
                  <th>Trạng thái</th>
                  <th>Người đặt</th>
                  <th>Đã áp vào</th>
                </tr>
              </thead>
              <tbody>
                {board.orders.map((o) => (
                  <tr key={o.id}>
                    <td className="sl-mono">{clock(o.createdAt)} <span className="sl-sub">{new Date(o.createdAt).toLocaleDateString('vi-VN', { timeZone: 'Asia/Ho_Chi_Minh' })}</span></td>
                    <td><b>{o.username}</b></td>
                    <td>{orderName(gid, o.kind, o.tier)}</td>
                    <td><span className={`sl-pill ${ORDER_STATUS[o.status]?.pill ?? ''}`}>{ORDER_STATUS[o.status]?.name ?? o.status}</span></td>
                    <td className="sl-sub">{o.createdBy}</td>
                    <td className="sl-sub">{o.appliedSessionId === null ? '—' : `phiên #${o.appliedSessionId}${o.appliedAt ? ` · ${clock(o.appliedAt)}` : ''}`}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        ) : (
          <p className="sl-empty">{data ? 'Chưa có lệnh nào cho game này.' : 'Đang tải…'}</p>
        )}
      </section>

      <section className="sl-card">
        <h2 className="sl-h2">Hũ</h2>
        <div className="sl-table-wrap">
        <table className="sl-table">
          <thead>
            <tr>
              <th>Mức cược</th>
              <th>Hũ</th>
              <th className="num">Đang giữ</th>
              <th className="num">Mầm</th>
              <th className="num">Góp mỗi lượt</th>
            </tr>
          </thead>
          <tbody>
            {pools.map((p) => (
              <tr key={`${p.betLevel}:${p.tier}`} className={p.amount < p.seed ? 'sl-bad' : undefined}>
                <td>mức {p.betLevel}</td>
                <td>{TIER_NAMES[p.tier] ?? p.tier}</td>
                <td className="num sl-goldtext">{money(p.amount)}</td>
                <td className="num">{money(p.seed)}</td>
                <td className="num">{(p.contributionBp / 100).toFixed(2).replace('.', ',')}%</td>
              </tr>
            ))}
            {pools.length === 0 ? <tr><td colSpan={5} className="sl-empty">{data ? 'Game này không có hũ.' : 'Đang tải…'}</td></tr> : null}
          </tbody>
        </table>
        </div>
        {CC30_SLOTS[gid] && pools.length === 1 ? (
          <p className="sl-sub">Bản này dùng <b>một quỹ chung</b> cho mọi mức cược: client chỉ đọc được một khoá hũ.</p>
        ) : null}
        {data && pools.length > 0 ? (
          <div className="sl-toggle">
            <div>
              <b>Lịch sử nổ hũ ảo</b>
              <p className="sl-sub">
                Lần nổ của người ảo hiện trong Lịch sử nổ hũ của game, cùng lần nổ thật. Chỉ để xem: không ghi sổ, không trừ hũ. Tắt thì
                sau khoảng 30 giây chỉ còn lần nổ thật.
              </p>
            </div>
            <button
              type="button"
              role="switch"
              className="sl-switch"
              aria-checked={data.virtualOn}
              aria-label="Bật hoặc tắt lịch sử nổ hũ ảo"
              disabled={busy}
              onClick={() => write(() => api.setSlotVirtual(gid, !data.virtualOn), data.virtualOn ? 'Đã tắt lịch sử nổ hũ ảo.' : 'Đã bật lịch sử nổ hũ ảo.')}
            />
          </div>
        ) : null}
      </section>

      <section className="sl-card">
        <h2 className="sl-h2">Theo nguồn kết quả</h2>
        <div className="sl-table-wrap">
        <table className="sl-table">
          <thead>
            <tr>
              <th>Nguồn</th>
              <th className="num">Phiên</th>
              <th className="num">Cược</th>
              <th className="num">Trả</th>
              <th className="num">Nhà cái giữ</th>
              <th className="num">RTP</th>
              <th className="num">Nổ hũ</th>
            </tr>
          </thead>
          <tbody>
            {(board?.bySource ?? []).map((s) => (
              <tr key={s.source}>
                <td><span className={`sl-pill${s.source === 1 ? '' : ' warn'}`}>{SOURCE_NAMES[s.source] ?? s.source}</span></td>
                <td className="num">{money(s.sessions)}</td>
                <td className="num">{money(s.bet)}</td>
                <td className="num">{money(s.won)}</td>
                <td className="num"><HouseNet value={s.bet - s.won} /></td>
                <td className="num">{percent(rtpOf(s.bet, s.won))}</td>
                <td className="num">{s.pops > 0 ? `${money(s.pops)} lần · ${compact(s.jackpotWon)}` : '—'}</td>
              </tr>
            ))}
            {(board?.bySource ?? []).length === 0 ? <tr><td colSpan={7} className="sl-empty">{data ? 'Không có phiên nào trong kỳ.' : 'Đang tải…'}</td></tr> : null}
          </tbody>
        </table>
        </div>
      </section>

      <div className="sl-two">
        <section className="sl-card">
          <h2 className="sl-h2">Đang chơi (5 phút gần nhất)</h2>
          {(board?.live ?? []).length === 0 ? (
            <p className="sl-empty">{data ? 'Không ai đang chơi.' : 'Đang tải…'}</p>
          ) : (
            <div className="sl-table-wrap">
            <table className="sl-table">
              <thead>
                <tr>
                  <th>Tài khoản</th>
                  <th>Lượt cuối</th>
                  <th>Phiên dở</th>
                </tr>
              </thead>
              <tbody>
                {(board?.live ?? []).map((p) => (
                  <tr key={p.username}>
                    <td><b>{p.username}</b></td>
                    <td className="sl-sub">{ago(p.lastAt, now)}</td>
                    <td>{p.waiting ? <span className="sl-pill warn">Đang dở</span> : '—'}</td>
                  </tr>
                ))}
              </tbody>
            </table>
            </div>
          )}
        </section>

        <section className="sl-card">
          <h2 className="sl-h2">Theo ngày</h2>
          <div className="sl-table-wrap">
          <table className="sl-table">
            <thead>
              <tr>
                <th>Ngày</th>
                <th className="num">Phiên</th>
                <th className="num">Người</th>
                <th className="num">Cược</th>
                <th className="num">Nhà cái giữ</th>
              </tr>
            </thead>
            <tbody>
              {(board?.days ?? []).map((d) => (
                <tr key={d.day}>
                  <td className="sl-mono">{d.day}</td>
                  <td className="num">{money(d.sessions)}</td>
                  <td className="num">{money(d.players)}</td>
                  <td className="num">{money(d.bet)}</td>
                  <td className="num"><HouseNet value={d.bet - d.won} /></td>
                </tr>
              ))}
              {(board?.days ?? []).length === 0 ? <tr><td colSpan={5} className="sl-empty">{data ? 'Không có ngày nào.' : 'Đang tải…'}</td></tr> : null}
            </tbody>
          </table>
          </div>
        </section>
      </div>

      <section className="sl-card">
        <h2 className="sl-h2">Người chơi trong kỳ</h2>
        {(board?.players ?? []).length === 0 ? (
          <p className="sl-empty">{data ? 'Không ai chơi trong kỳ.' : 'Đang tải…'}</p>
        ) : (
          <div className="sl-table-wrap">
            <table className="sl-table">
              <thead>
                <tr>
                  <th>Tài khoản</th>
                  <th className="num">Phiên</th>
                  <th className="num">Cược</th>
                  <th className="num">Trả</th>
                  <th className="num">Nhà cái giữ</th>
                  <th>Lượt cuối</th>
                </tr>
              </thead>
              <tbody>
                {(board?.players ?? []).map((p) => (
                  <tr key={p.username}>
                    <td><b>{p.username}</b></td>
                    <td className="num">{money(p.sessions)}</td>
                    <td className="num">{money(p.bet)}</td>
                    <td className="num">{money(p.won)}</td>
                    <td className="num"><HouseNet value={p.bet - p.won} /></td>
                    <td className="sl-sub">{p.lastAt ? ago(p.lastAt, now) : '—'}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        )}
      </section>

      <section className="sl-card">
        <h2 className="sl-h2">30 phiên gần nhất</h2>
        {art ? (
          <p className="sl-sub">
            Lưới là <b>lượt quay tính tiền</b> mở phiên, vẽ bằng ký hiệu của chính game; ô sáng là ô ăn tiền
            {art.mark ? <> và {art.mark.name.toLowerCase()}</> : null}. Bấm một dòng để xem cả các lượt miễn phí.
            {gamble.rounds > 0 ? ' Lượt nhân đôi là phiên riêng, không có lưới, và không tính vào tỉ lệ trả của máy.' : ''}
          </p>
        ) : null}
        {recent.length === 0 ? (
          <p className="sl-empty">{data ? 'Không có phiên nào trong kỳ.' : 'Đang tải…'}</p>
        ) : (
          <div className="sl-table-wrap">
            <table className="sl-table cc-sessions">
              <thead>
                <tr>
                  <th>Lúc</th>
                  <th>Tài khoản</th>
                  {art ? <th>Lượt quay</th> : null}
                  <th>Mức</th>
                  <th className="num">Cược</th>
                  <th className="num">Trả</th>
                  <th>Nguồn</th>
                  <th>Trạng thái</th>
                </tr>
              </thead>
              <tbody>
                {recent.map((s) => {
                  const paid = grids[s.id]?.find((step) => step.grid !== null)
                  const open = opened === s.id
                  return [
                    <tr
                      key={s.id}
                      data-session={s.id}
                      data-gamble={s.gamble ? '1' : undefined}
                      className={`${fresh.has(s.id) ? 'cc-fresh' : ''}${art ? ' cc-row' : ''}${open ? ' open' : ''}`}
                      onClick={art ? () => setOpened(open ? null : s.id) : undefined}
                    >
                      <td className="sl-mono">{clock(s.at)}</td>
                      <td><b>{s.username}</b></td>
                      {art ? (
                        <td>{paid?.grid ? <Grid art={art} grid={paid.grid} /> : <span className="sl-sub">—</span>}</td>
                      ) : null}
                      <td>{s.gamble ? <span className="sl-pill accent">Nhân đôi</span> : `mức ${s.betLevel}`}</td>
                      <td className="num">{money(s.bet)}</td>
                      <td className="num">{money(s.won)}{s.pops > 0 ? <span className="sl-pill accent">nổ hũ</span> : null}</td>
                      <td><span className={`sl-pill${s.source === 1 ? '' : ' warn'}`}>{SOURCE_NAMES[s.source] ?? s.source}</span></td>
                      <td>{s.finished ? '—' : <span className="sl-pill warn">Đang dở</span>}</td>
                    </tr>,
                    art && open ? (
                      <tr key={`${s.id}:steps`} className="cc-open">
                        <td colSpan={8}>
                          <Steps art={art} steps={openSteps?.id === s.id ? openSteps.steps : []} />
                        </td>
                      </tr>
                    ) : null,
                  ]
                })}
              </tbody>
            </table>
          </div>
        )}
      </section>
    </div>
  )
}
