import { useEffect, useState } from 'react'
import type { ReactNode } from 'react'
import * as api from './api'
import { HouseNet, SOURCE_NAMES, SlotBadge, SpinGrid, Who, clock, money, slotGame } from './SlotParts'

// One spin replayed (docs/THIET-KE-ADMIN-SLOT.md §5 "xem lại", V471): the grid with the client's own images, the money of each part, the
// bonus round, the free spins and their chain, X2 pick by pick.

export type ReplayTarget = { family: 'spin'; id: number }

const GAMBLE_STATUS: Record<number, string> = { 2: 'Đang chơi', 3: 'Đã thu', 4: 'Thua' }
const COLLECTED_BY: Record<number, string> = { 1: 'người chơi dừng', 2: 'lượt quay kế', 3: 'bỏ rảnh (vòng quét)', 4: 'chạm trần lần lật' }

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

export function SlotReplay({ target, onClose, onOpen, onExpired }: {
  target: ReplayTarget
  onClose: () => void
  onOpen: (target: ReplayTarget) => void
  onExpired: () => void
}): ReactNode {
  const [spin, setSpin] = useState<api.SlotSpinDetail | null>(null)
  const [error, setError] = useState('')

  useEffect(() => {
    let alive = true
    setSpin(null)
    setError('')
    const done = (r: api.Result<unknown>): boolean => {
      if (!alive) return false
      if (r.ok) return true
      if (r.status === 401) onExpired()
      else setError(r.status === 404 ? 'Không còn trong cơ sở dữ liệu (đã nén sau 30 ngày).' : 'Không tải được.')
      return false
    }
    void api.getSlotSpin(target.id).then((r) => (done(r) && r.ok ? setSpin(r.value) : undefined))
    return () => {
      alive = false
    }
  }, [target.id, onExpired])

  const game = slotGame(spin?.gameId ?? 0)
  return (
    <div className="sl-drawer" role="dialog" aria-modal="true" aria-label="Xem lại">
      <button type="button" className="sl-drawer-shade" aria-label="Đóng" onClick={onClose} />
      <aside className="sl-drawer-panel">
        <header className="sl-drawer-head">
          <SlotBadge game={game} size={40} />
          <div>
            <span className="sl-kicker">Lượt #{target.id}</span>
            <h2>{game?.name ?? '…'}</h2>
            {spin ? (
              <span className="sl-sub">
                <Who username={spin.player.username} displayName={spin.player.displayName} test={spin.player.test} />{' '}
                {spin.player.bot ? <span className="sl-pill bot">BOT</span> : null} · {clock(spin.at)} · {SOURCE_NAMES[spin.source]}
              </span>
            ) : null}
          </div>
          <button type="button" className="sl-close" onClick={onClose} aria-label="Đóng">
            ×
          </button>
        </header>
        {error ? <p className="sl-error">{error}</p> : null}
        {!spin && !error ? <p className="sl-empty">Đang tải…</p> : null}
        {spin ? <SpinView spin={spin} onOpen={onOpen} /> : null}
      </aside>
    </div>
  )
}
