import { useEffect, useState } from 'react'
import type { ReactNode } from 'react'
import * as api from './api'
import { AheadView, naTraValue } from './SlotAhead'
import {
  COMMAND_NAMES, HouseNet, SOURCE_NAMES, SlotBadge, SpinGrid, StepGridView, Who, clock, compact, money, slotGame, stepGrid,
} from './SlotParts'

// One spin or one cc30 session replayed (docs/THIET-KE-ADMIN-SLOT.md §5 "xem lại", V471): the grid with the client's own images, the money of
// each part, the bonus round, the free spins and their chain, X2 pick by pick; a session step by step from what each step showed. An open
// session's steps come without what it drew ahead (§7.2).

export type ReplayTarget = { family: 'spin' | 'cc30'; id: number }

const GAMBLE_STATUS: Record<number, string> = { 2: 'Đang chơi', 3: 'Đã thu', 4: 'Thua' }
const COLLECTED_BY: Record<number, string> = { 1: 'người chơi dừng', 2: 'lượt quay kế', 3: 'bỏ rảnh (vòng quét)', 4: 'chạm trần lần lật' }

const GUARDIANS: Record<number, string> = { 1: 'Huyền Vũ', 2: 'Thanh Long', 3: 'Bạch Hổ', 4: 'Chu Tước' }

type Json = Record<string, unknown>
const asObj = (v: unknown): Json | null => (v && typeof v === 'object' && !Array.isArray(v) ? (v as Json) : null)
const asArr = (v: unknown): unknown[] | null => (Array.isArray(v) ? v : null)

// What a step showed beyond its grid, in words: the version's own JSON (§4.1) read by its field names.
function stepFacts(gameId: number, step: api.SlotSessionStep): string[] {
  const facts: string[] = []
  const shown = asObj(step.shown)
  if (!shown) return facts
  const tierName = (tier: unknown): string => slotGame(gameId)?.version?.tiers.find((t) => t.tier === Number(tier))?.name ?? `tầng ${String(tier)}`

  if (step.command === 2 && typeof shown.Option === 'number') {
    facts.push(`Chọn kiểu ${shown.Option}${gameId === 421 ? (shown.Option === 1 ? ' — Đại Chiến' : ' — Luyện Công') : ''}`)
  }

  const pick = asObj(shown.Pick)
  if (step.command === 4 && pick) {
    if (typeof pick.Value === 'number') facts.push(`Mở ô ${Number(pick.Cell) + 1}: ${naTraValue(pick.Value)}`)
    else if (pick.Tier !== undefined) facts.push(`Mở ô ${Number(pick.Cell) + 1}: ${tierName(pick.Tier)}`)
  }

  const spin = asObj(shown.Spin) ?? asObj(shown.Free) ?? asObj(shown.FreeSpin) ?? asObj(shown.Play) ?? shown
  const wins = asArr(spin.Wins) ?? asArr(spin.Lines) ?? asArr(shown.Lines)
  if (wins && wins.length > 0) facts.push(`${wins.length} tổ hợp thắng`)
  if (Number(shown.FreeSpinsWon ?? 0) > 0) facts.push(`+${String(shown.FreeSpinsWon)} lượt miễn phí`)
  if (spin !== shown && spin.Pick && gameId === 421) facts.push('Mở Thiên Kiếp')
  if (spin.Envelopes === true) facts.push('Mở Lì Xì Phát Lộc')
  if (Number(spin.Spirits ?? 0) > 0) facts.push(`${String(spin.Spirits)} Nguyên Thần`)
  if (Number(shown.Feature ?? 0) > 0) facts.push(`Thần thú: ${GUARDIANS[Number(shown.Feature)] ?? String(shown.Feature)}`)
  if (shown.Sleigh) facts.push('Xe trượt tuyết')
  if (Number(spin.Prize ?? 0) > 0) facts.push(`Phần Thưởng Nóng ×${String(spin.Prize)}`)
  if (Number(shown.KingMultiplier ?? 0) > 1) facts.push(`Quỷ Vương ×${String(shown.KingMultiplier)}`)
  const topUp = asObj(shown.TopUp)
  if (topUp) facts.push(`Luyện Công: ${asArr(topUp.Greens)?.length ?? 0} lửa xanh lá, ${asArr(topUp.Blues)?.length ?? 0} xanh lam, ${asArr(topUp.Pluses)?.length ?? 0} ô +1`)
  if (typeof shown.NextRoll === 'string') facts.push(`Dải kế: ${shown.NextRoll}`)
  if (Number(shown.Remaining ?? 0) > 0) facts.push(`còn ${String(shown.Remaining)} lần rơi`)
  return facts
}

function SpinView({ spin, onOpen }: { spin: api.SlotSpinDetail; onOpen: (t: ReplayTarget) => void }): ReactNode {
  const game = slotGame(spin.gameId)
  const paid = spin.won + spin.bonusWon + spin.jackpotWon
  return (
    <>
      <div className="sl-replay-grid sl-big">{game ? <SpinGrid game={game} symbols={spin.symbols} /> : null}</div>
      <div className="sl-facts">
        <div><span className="sl-kicker">Mức cược</span><b>{money(spin.stake)} × {spin.lines.length} dòng</b></div>
        <div><span className="sl-kicker">Người chơi bỏ ra</span><b>{spin.free ? 'Lượt miễn phí (0)' : money(spin.bet)}</b></div>
        <div><span className="sl-kicker">Dòng trả</span><b>{money(spin.won)}</b><span className="sl-sub">{spin.paidLines.length > 0 ? `dòng ${spin.paidLines.map((l) => l + 1).join(', ')}` : 'không dòng nào'}</span></div>
        <div><span className="sl-kicker">Tổng trả</span><b className={paid > 0 ? 'sl-win' : ''}>{money(paid)}</b></div>
        <div><span className="sl-kicker">Nhà cái giữ</span><HouseNet value={spin.bet - paid} /></div>
        <div><span className="sl-kicker">Góp hũ · nhà cái bù</span><b>{money(spin.contribution)} · {money(spin.topUp)}</b></div>
      </div>
      {spin.jackpotWon > 0 ? <p className="sl-callout gold">Nổ hũ: {money(spin.jackpotWon)}</p> : null}
      {spin.bonusMultiplier !== null ? (
        <p className="sl-callout">
          Vòng thưởng ×{spin.bonusMultiplier}: vật {spin.bonusItems?.join(' · ')} — trả {money(spin.bonusWon)}
        </p>
      ) : null}
      {spin.free || spin.freeSpinsWon > 0 || spin.freeSpinsLeft > 0 ? (
        <p className="sl-callout">
          {spin.free ? 'Lượt miễn phí. ' : ''}
          {spin.freeSpinsWon > 0 ? `Trúng ${spin.freeSpinsWon} lượt miễn phí. ` : ''}
          Còn {spin.freeSpinsLeft} lượt ở mức này.
          {spin.multiplier > 1 ? ` Hệ số chuỗi ×${spin.multiplier}.` : ''}
          {spin.stickyReels > 0 ? ` Cột dính: ${[0, 1, 2, 3, 4].filter((r) => (spin.stickyReels >> r) & 1).map((r) => r + 1).join(', ')}.` : ''}
          {spin.freeSpinsFrom !== null ? (
            <>
              {' '}
              <button type="button" className="sl-link" onClick={() => onOpen({ family: 'spin', id: spin.freeSpinsFrom! })}>
                ← lượt #{spin.freeSpinsFrom}
              </button>
            </>
          ) : null}
        </p>
      ) : null}
      {spin.next.length > 0 ? (
        <p className="sl-callout">
          Chuỗi tiếp theo:{' '}
          {spin.next.map((id) => (
            <button key={id} type="button" className="sl-link" onClick={() => onOpen({ family: 'spin', id })}>
              #{id}
            </button>
          ))}
        </p>
      ) : null}
      {spin.order ? (
        <p className="sl-callout warn">
          Lệnh admin #{spin.order.id} ({spin.order.symbols ? 'đặt ký hiệu' : 'nổ hũ'}) của {spin.order.createdBy} lúc {clock(spin.order.createdAt)}.
        </p>
      ) : null}
      {spin.gamble ? (
        <div className="sl-gamble">
          <h3>
            X2 #{spin.gamble.id} — {GAMBLE_STATUS[spin.gamble.status]}
            {spin.gamble.collectedBy ? ` (${COLLECTED_BY[spin.gamble.collectedBy]})` : ''}: gốc {money(spin.gamble.base)} → {money(spin.gamble.credit)}
          </h3>
          <ol>
            {spin.gamble.steps.map((s) => (
              <li key={s.step} className={s.won ? 'win' : 'lose'}>
                Lần {s.step}: {money(s.before)} → {money(s.after)} {s.won ? 'thắng' : 'thua'}
                {s.steered ? <span className="sl-pill warn">cần gạt X2 thua</span> : null}
              </li>
            ))}
          </ol>
        </div>
      ) : null}
    </>
  )
}

function SessionView({ session }: { session: api.SlotSessionDetail }): ReactNode {
  const [ahead, setAhead] = useState<api.SlotAheadLine | null>(null)
  useEffect(() => {
    if (!session.open) return
    let alive = true
    void api.getSlotAhead([session.id]).then((r) => {
      if (alive && r.ok) setAhead(r.value[0] ?? null)
    })
    return () => {
      alive = false
    }
  }, [session.id, session.open])
  const game = slotGame(session.gameId)
  const level = game?.version?.levels[session.betLevel - 1] ?? `mức ${session.betLevel}`
  const option = session.order ? game?.version?.options.find((o) => o.kind === session.order!.kind && (o.tier === session.order!.tier || o.tier === 'choose' || o.tier === null)) : undefined
  return (
    <>
      <div className="sl-facts">
        <div><span className="sl-kicker">Mức cược</span><b>{level}</b><span className="sl-sub">nâng cấp {session.extraLevel} · xu {money(session.coin)}</span></div>
        <div><span className="sl-kicker">Người chơi bỏ ra</span><b>{money(session.bet)}</b></div>
        <div><span className="sl-kicker">Phiên đã trả</span><b className={session.won > 0 ? 'sl-win' : ''}>{money(session.won)}</b></div>
        <div><span className="sl-kicker">Nhà cái giữ</span><HouseNet value={session.bet - session.won} /></div>
        <div><span className="sl-kicker">Bước</span><b>{session.version}</b><span className="sl-sub">{session.open ? `đang dở · chờ ${COMMAND_NAMES[session.nextCommand ?? 0] ?? ''}` : 'đã xong'}</span></div>
        <div><span className="sl-kicker">Ngày nghiệp vụ</span><b>{session.businessDay}</b></div>
      </div>
      {session.order ? (
        <p className="sl-callout warn">
          Lệnh admin #{session.order.id}: {option?.name ?? `loại ${session.order.kind}`}
          {session.order.tier ? ` · ${game?.version?.tiers.find((t) => t.tier === session.order!.tier)?.name ?? session.order.tier}` : ''} — {session.order.createdBy} lúc{' '}
          {clock(session.order.createdAt)}
        </p>
      ) : null}
      {session.open ? <p className="sl-callout">Phiên đang dở: các bước dưới đây không kèm phần server đã rút sẵn; phần đó ở khung vàng.</p> : null}
      {session.open && ahead ? <AheadView gameId={session.gameId} state={ahead.state} /> : null}
      <ol className="sl-steps">
        {session.steps.map((step) => {
          const grid = stepGrid(session.gameId, step.shown)
          const paid = step.won + step.jackpotWon + step.boost
          return (
            <li key={step.version} className={step.jackpotTier ? 'pop' : paid > 0 ? 'win' : undefined}>
              <div className="sl-step-head">
                <b>
                  Bước {step.version} · {COMMAND_NAMES[step.command] ?? step.command}
                </b>
                <span className="sl-sub">{clock(step.at)}</span>
                {paid > 0 ? <span className="sl-win">+{money(paid)}</span> : null}
                {step.jackpotTier ? (
                  <span className="sl-pill gold">
                    Nổ {game?.version?.tiers.find((t) => t.tier === step.jackpotTier)?.name ?? `tầng ${step.jackpotTier}`} {compact(step.jackpotWon)}
                    {step.boost > 0 ? ` + Thưởng Thêm ${compact(step.boost)}` : ''}
                  </span>
                ) : null}
                {step.contribution > 0 ? <span className="sl-sub">góp hũ {money(step.contribution)}</span> : null}
              </div>
              <div className="sl-step-body">
                {grid ? <StepGridView gameId={session.gameId} grid={grid} size={40} /> : null}
                <ul className="sl-step-facts">
                  {stepFacts(session.gameId, step).map((f, i) => (
                    <li key={i}>{f}</li>
                  ))}
                </ul>
              </div>
            </li>
          )
        })}
      </ol>
    </>
  )
}

export function SlotReplay({ target, onClose, onOpen, onExpired }: {
  target: ReplayTarget
  onClose: () => void
  onOpen: (target: ReplayTarget) => void
  onExpired: () => void
}): ReactNode {
  const [spin, setSpin] = useState<api.SlotSpinDetail | null>(null)
  const [session, setSession] = useState<api.SlotSessionDetail | null>(null)
  const [error, setError] = useState('')

  useEffect(() => {
    let alive = true
    setSpin(null)
    setSession(null)
    setError('')
    const done = (r: api.Result<unknown>): boolean => {
      if (!alive) return false
      if (r.ok) return true
      if (r.status === 401) onExpired()
      else setError(r.status === 404 ? 'Không còn trong cơ sở dữ liệu (đã nén sau 30 ngày).' : 'Không tải được.')
      return false
    }
    if (target.family === 'spin') {
      void api.getSlotSpin(target.id).then((r) => (done(r) && r.ok ? setSpin(r.value) : undefined))
    } else {
      void api.getSlotSession(target.id).then((r) => (done(r) && r.ok ? setSession(r.value) : undefined))
    }
    return () => {
      alive = false
    }
  }, [target.family, target.id, onExpired])

  const detail = spin ?? session
  const game = slotGame(detail?.gameId ?? 0)
  return (
    <div className="sl-drawer" role="dialog" aria-modal="true" aria-label="Xem lại">
      <button type="button" className="sl-drawer-shade" aria-label="Đóng" onClick={onClose} />
      <aside className="sl-drawer-panel">
        <header className="sl-drawer-head">
          <SlotBadge game={game} size={40} />
          <div>
            <span className="sl-kicker">{target.family === 'spin' ? `Lượt #${target.id}` : `Phiên #${target.id}`}</span>
            <h2>{game?.name ?? '…'}</h2>
            {detail ? (
              <span className="sl-sub">
                <Who username={detail.player.username} displayName={detail.player.displayName} test={detail.player.test} />{' '}
                {detail.player.bot ? <span className="sl-pill bot">BOT</span> : null} · {clock(spin?.at ?? session?.openedAt ?? '')} ·{' '}
                {SOURCE_NAMES[spin?.source ?? session?.source ?? 1]}
              </span>
            ) : null}
          </div>
          <button type="button" className="sl-close" onClick={onClose} aria-label="Đóng">
            ×
          </button>
        </header>
        {error ? <p className="sl-error">{error}</p> : null}
        {!detail && !error ? <p className="sl-empty">Đang tải…</p> : null}
        {spin ? <SpinView spin={spin} onOpen={onOpen} /> : null}
        {session ? <SessionView session={session} /> : null}
      </aside>
    </div>
  )
}
