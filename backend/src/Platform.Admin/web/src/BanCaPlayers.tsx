import { useCallback, useState } from 'react'
import type { ReactNode } from 'react'
import * as api from './api'
import { SessionDrawer } from './BanCaSessions'
import {
  Drawer, Hero, Net, RangeBar, RoomTag, VersionPicker, Who, fmt, lengthText, stillWhole, useBanCaGame, usePolled, versionName, vietnamDay, whenText,
} from './BanCaParts'

// Bắn Cá's players (docs/THIET-KE-BAN-CA.md §11.2, V349): who played the business days picked, most staked first — their sessions and
// money there, their balance, lifetime net and latest IP — and one player's sessions of those days in a drawer, each opening in full.
const PAGE = 25

function PlayerSessions({ game, player, range, onClose, onExpired }: { game: number; player: api.BanCaPlayerLine; range: { from: string; to: string }; onClose: () => void; onExpired: () => void }): ReactNode {
  const load = useCallback(() => api.getBanCaSessions(game, range, undefined, String(player.id), 0, 100), [game, player.id, range])
  const { data } = usePolled(load, 0, `${game}|${player.id}|${range.from}|${range.to}`, onExpired)
  const [open, setOpen] = useState<number | null>(null)
  // The search by number also finds a session whose own number is the player's: keep the player's.
  const items = (data?.items ?? []).filter((s) => s.playerId === player.id)
  return (
    <Drawer kicker={`Người chơi · ${range.from === range.to ? range.from : `${range.from} → ${range.to}`}`} title={player.name} onClose={onClose}>
      <div className="bca-card">
        <Who id={player.id} name={player.name} username={player.username} label={player.effLabel} />
        <div className="bca-facts" style={{ marginTop: '.75rem' }}>
          <div><span className="bca-kicker">Số dư (ví + két)</span><b>{fmt(player.balance)}</b></div>
          <div><span className="bca-kicker">Lãi lỗ trọn đời</span><b><Net value={player.pnl} /></b></div>
          <div><span className="bca-kicker">IP gần nhất</span><b className="bca-mono">{player.ip ?? '—'}</b></div>
          <div><span className="bca-kicker">Trong khoảng</span><b><Net value={player.won - player.staked} /></b></div>
        </div>
      </div>
      <div className="bca-card">
        <span className="bca-kicker">Các phiên</span>
        {!data ? <p className="bca-empty">Đang tải…</p> : items.length === 0 ? <p className="bca-empty">Không có phiên.</p> : (
          <div className="bca-scroll">
            <table className="tbl">
              <thead><tr><th>Phiên</th><th>Phòng</th><th className="bca-right">Bắn</th><th className="bca-right">Trúng</th><th className="bca-right">Lãi/lỗ</th><th>Vào lúc</th></tr></thead>
              <tbody>
                {items.map((s) => (
                  <tr key={s.id} className="bca-row" onClick={() => setOpen(s.id)}>
                    <td><b>#{s.id}</b><div className="bca-sub">{lengthText(s.openedAt, s.closedAt ?? s.lastBatchAt)}</div></td>
                    <td><RoomTag room={s.room} /></td>
                    <td className="bca-right bca-num">{fmt(s.staked - s.refunded)}</td>
                    <td className="bca-right bca-num">{fmt(s.won)}</td>
                    <td className="bca-right"><Net value={s.won + s.refunded - s.staked} /></td>
                    <td>{whenText(s.openedAt)}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        )}
      </div>
      {open !== null ? <SessionDrawer game={game} id={open} onClose={() => setOpen(null)} onExpired={onExpired} /> : null}
    </Drawer>
  )
}

export default function BanCaPlayers({ onExpired }: { onExpired: () => void }): ReactNode {
  const [range, setRange] = useState({ from: vietnamDay(-6), to: vietnamDay(0) })
  const [q, setQ] = useState('')
  const [search, setSearch] = useState('')
  const [offset, setOffset] = useState(0)
  const [open, setOpen] = useState<api.BanCaPlayerLine | null>(null)
  const [game, setGame] = useBanCaGame()
  const load = useCallback(() => api.getBanCaPlayers(game, stillWhole(range), search, offset, PAGE), [game, range, search, offset])
  const { data, error } = usePolled(load, 30_000, `${game}|${range.from}|${range.to}|${search}|${offset}`, onExpired)

  return (
    <div className="bca">
      <Hero kicker={`Bắn Cá · ${versionName(game)} · gid ${game}`} title="Người chơi">
        <VersionPicker game={game} onChange={(next) => { setGame(next); setOffset(0); setOpen(null) }} />
      </Hero>
      <RangeBar value={range} onChange={(r) => { setRange(r); setOffset(0) }}>
        <label>
          Tìm
          <input
            className="input"
            placeholder="tên, tài khoản hoặc mã"
            value={q}
            maxLength={64}
            onChange={(e) => setQ(e.target.value)}
            onKeyDown={(e) => { if (e.key === 'Enter') { e.preventDefault(); setSearch(q.trim()); setOffset(0) } }}
            onBlur={() => { if (q.trim() !== search) { setSearch(q.trim()); setOffset(0) } }}
          />
        </label>
      </RangeBar>
      {error ? <p className="bca-error">{error}</p> : null}
      <div className="bca-card">
        <div className="bca-scroll wide">
          <table className="tbl">
            <thead>
              <tr>
                <th>Người chơi</th><th>Phòng</th><th className="bca-right">Phiên</th><th className="bca-right">Bắn</th><th className="bca-right">Trúng</th>
                <th className="bca-right">Lãi/lỗ</th><th className="bca-right">Số dư</th><th className="bca-right">Trọn đời</th><th>Lần cuối</th>
              </tr>
            </thead>
            <tbody>
              {data?.items.map((p) => (
                <tr key={p.id} className="bca-row" onClick={() => setOpen(p)}>
                  <td>
                    <Who id={p.id} name={p.name} username={p.username} label={p.effLabel} />
                    {p.playing ? <div className="bca-sub">đang ngồi bàn</div> : null}
                  </td>
                  <td><span className="bca-fishrow">{p.rooms.map((r) => <RoomTag key={r} room={r} />)}</span></td>
                  <td className="bca-right bca-num">{fmt(p.sessions)}{p.pops > 0 ? <div className="bca-sub">{p.pops} lần nổ hũ</div> : null}</td>
                  <td className="bca-right bca-num">{fmt(p.staked)}</td>
                  <td className="bca-right bca-num">{fmt(p.won)}</td>
                  <td className="bca-right"><Net value={p.won - p.staked} /></td>
                  <td className="bca-right bca-num">{fmt(p.balance)}</td>
                  <td className="bca-right"><Net value={p.pnl} /></td>
                  <td>{whenText(p.lastAt)}<div className="bca-sub bca-mono">{p.ip ?? ''}</div></td>
                </tr>
              )) ?? <tr><td colSpan={9} className="tbl-empty">Đang tải…</td></tr>}
              {data && data.items.length === 0 ? <tr><td colSpan={9} className="tbl-empty">Không có người chơi nào trong khoảng này.</td></tr> : null}
            </tbody>
          </table>
        </div>
        {data && data.total > PAGE ? (
          <div className="bca-pager">
            <span>{fmt(offset + 1)}–{fmt(Math.min(offset + PAGE, data.total))} / {fmt(data.total)}</span>
            <button type="button" className="btn sm" disabled={offset === 0} onClick={() => setOffset(Math.max(0, offset - PAGE))}>Trước</button>
            <button type="button" className="btn sm" disabled={offset + PAGE >= data.total} onClick={() => setOffset(offset + PAGE)}>Sau</button>
          </div>
        ) : null}
      </div>
      <p className="bca-hint">Lãi/lỗ trong khoảng = trúng − bắn (đã trừ đạn hoàn). "Trọn đời" là lãi lỗ của người chơi trên mọi game.</p>
      {open ? <PlayerSessions game={game} player={open} range={range} onClose={() => setOpen(null)} onExpired={onExpired} /> : null}
    </div>
  )
}
