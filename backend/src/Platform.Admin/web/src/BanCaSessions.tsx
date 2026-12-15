import { useCallback, useState } from 'react'
import type { ReactNode } from 'react'
import * as api from './api'
import {
  AWARDS, CAUSES, Drawer, FishIcon, FishTable, Hero, Kpi, Net, RangeBar, RoomTag, VIAS, VersionPicker, Who, fishName, fmt, lengthText,
  roomsOf, stillWhole, useBanCaGame, usePolled, versionName, vietnamDay, whenText, timeText,
} from './BanCaParts'

// Bắn Cá's sessions (docs/THIET-KE-BAN-CA.md §11.2, V348): every sit of a real player at a desk, of the business days picked — its money
// as the session's row holds it, newest first, searched by name or number — and one in full in a drawer: its player, its minutes, the
// fish it caught and its best catches, its levels, its pops, awards, lasers and frog guns. What a compaction took (about a month) is gone.
const PAGE = 25

// A session of the version the page reads (V591): another version's session is not found there.
export function SessionDrawer({ game, id, onClose, onExpired }: { game: number; id: number; onClose: () => void; onExpired: () => void }): ReactNode {
  const load = useCallback(() => api.getBanCaSession(game, id), [game, id])
  const { data: s, error } = usePolled(load, 0, `${game}|${id}`, onExpired)
  const net = s ? s.won + s.refunded - s.staked : 0
  return (
    <Drawer kicker={s ? `${roomsOf(game)[s.room]?.name ?? `Phòng ${s.room}`} · bàn #${s.deskId} · ghế ${s.seat + 1}` : 'Phiên'} title={`Phiên #${id}`} onClose={onClose}>
      {error ? <p className="bca-error">{error === 'Không tải được dữ liệu.' ? 'Không tìm thấy phiên (có thể đã được nén).' : error}</p> : null}
      {!s ? (
        error ? null : <p className="bca-empty">Đang tải…</p>
      ) : (
        <>
          <div className="bca-card">
            <Who id={s.player.id} name={s.player.name} username={s.player.username} label={s.player.effLabel} />
            <div className="bca-facts" style={{ marginTop: '.75rem' }}>
              <div><span className="bca-kicker">Số dư (ví + két)</span><b>{fmt(s.player.balance)}</b></div>
              <div><span className="bca-kicker">Lãi lỗ trọn đời</span><b><Net value={s.player.pnl} /></b></div>
              <div><span className="bca-kicker">IP gần nhất</span><b className="bca-mono">{s.player.ip ?? '—'}</b></div>
              <div><span className="bca-kicker">Trạng thái</span><b>{s.status === 1 ? 'Đang ngồi' : 'Đã rời'}</b></div>
            </div>
          </div>
          <div className="bca-kpis">
            <Kpi label="Mua vào" value={fmt(s.buyIn + s.topUps)} sub={s.topUpCount > 0 ? `gồm ${s.topUpCount} lần nạp thêm (${fmt(s.topUps)})` : 'không nạp thêm'} />
            <Kpi label="Đã bắn" value={fmt(s.staked - s.refunded)} sub={s.refunded > 0 ? `hoàn ${fmt(s.refunded)}` : `${fmt(s.batches)} lô`} />
            <Kpi label="Đã trúng" value={fmt(s.won)} />
            <Kpi label="Người chơi lãi/lỗ" value={<Net value={net} />} tone={net >= 0 ? 'up' : 'down'} />
            <Kpi label={s.status === 1 ? 'Đang giữ' : 'Trả về ví'} value={fmt(s.status === 1 ? s.holds : s.cashedOut)} sub={s.status === 1 ? `${s.flying} viên đang bay` : undefined} />
            <Kpi label="Thời gian" value={lengthText(s.openedAt, s.closedAt ?? s.lastBatchAt)} sub={`${whenText(s.openedAt)} → ${s.closedAt ? timeText(s.closedAt) : 'đang chơi'}`} />
          </div>

          {s.pops.length > 0 ? (
            <div className="bca-pot">
              <span className="bca-kicker">Nổ hũ trong phiên</span>
              {s.pops.map((p) => (
                <div key={p.id} className="bca-fishrow" style={{ justifyContent: 'space-between' }}>
                  <span>{CAUSES[p.cause] ?? p.cause}{p.ordered ? ' · theo lệnh' : ''} · mức {fmt(p.bet)} · {timeText(p.at)}</span>
                  <b style={{ fontSize: '1.2rem', margin: 0 }}>{fmt(p.amount)}</b>
                </div>
              ))}
            </div>
          ) : null}

          <div className="bca-card">
            <span className="bca-kicker">Cá đã bắt</span>
            <FishTable fish={s.fish} />
          </div>

          {s.catches.length > 0 ? (
            <div className="bca-card">
              <span className="bca-kicker">Phát trúng lớn nhất</span>
              <div className="bca-scroll">
                <table className="tbl">
                  <thead><tr><th>Cá</th><th>Cách</th><th className="bca-right">Mức</th><th className="bca-right">Hệ số</th><th className="bca-right">Trả</th><th>Lúc</th></tr></thead>
                  <tbody>
                    {s.catches.map((c, i) => (
                      <tr key={i}>
                        <td><span className="bca-fishrow"><FishIcon kind={c.kind} size="sm" /><span>{fishName(c.kind)}</span></span></td>
                        <td>{VIAS[c.via] ?? c.via}</td>
                        <td className="bca-right bca-num">{fmt(c.bet)}</td>
                        <td className="bca-right bca-num">×{fmt(c.multiplier)}</td>
                        <td className="bca-right bca-num"><b>{fmt(c.won)}</b></td>
                        <td>{timeText(c.at)}</td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              </div>
            </div>
          ) : null}

          <div className="bca-grid2">
            <div className="bca-card">
              <span className="bca-kicker">Mức đạn đã dùng</span>
              {s.levels.length === 0 ? <p className="bca-empty">Chưa bắn.</p> : (
                <table className="tbl">
                  <thead><tr><th>Mức</th><th className="bca-right">Số viên</th><th className="bca-right">Tiền</th></tr></thead>
                  <tbody>
                    {s.levels.map((l) => (
                      <tr key={l.bet}><td className="bca-num">{fmt(l.bet)}</td><td className="bca-right bca-num">{fmt(l.bullets)}</td><td className="bca-right bca-num">{fmt(l.bet * l.bullets)}</td></tr>
                    ))}
                  </tbody>
                </table>
              )}
            </div>
            <div className="bca-card">
              <span className="bca-kicker">Theo phút</span>
              {s.minutes.length === 0 ? <p className="bca-empty">Chưa có lô nào.</p> : (
                <div className="bca-scroll" style={{ maxHeight: '16rem', overflowY: 'auto' }}>
                  <table className="tbl">
                    <thead><tr><th>Phút</th><th className="bca-right">Phát</th><th className="bca-right">Bắn</th><th className="bca-right">Trúng</th></tr></thead>
                    <tbody>
                      {s.minutes.map((m) => (
                        <tr key={m.at}><td>{timeText(m.at).slice(0, 5)}</td><td className="bca-right bca-num">{fmt(m.shots)}</td><td className="bca-right bca-num">{fmt(m.staked)}</td><td className="bca-right bca-num">{fmt(m.won)}</td></tr>
                      ))}
                    </tbody>
                  </table>
                </div>
              )}
            </div>
          </div>

          {s.awards.length + s.lasers.length + s.guns.length > 0 ? (
            <div className="bca-card">
              <span className="bca-kicker">Thưởng boss · Laser · Súng cóc</span>
              <ul className="bca-hint" style={{ paddingLeft: '1.1rem' }}>
                {s.awards.map((a) => <li key={`a${a.kind}`}>{AWARDS[a.kind] ?? a.kind}: {fmt(a.count)} lần, {fmt(a.won)}</li>)}
                {s.lasers.map((z) => (
                  <li key={`z${z.id}`}>
                    Laser #{z.id} ({z.granted ? 'nhận trong phiên' : 'bắn trong phiên'}): mức {fmt(z.bet)}, ngân sách ×{z.budget}
                    {z.spent !== null ? `, đã dùng ×${z.spent}` : ''} · {z.status === 1 ? 'đang giữ' : z.status === 2 ? 'đã bắn' : 'hết hạn'}
                  </li>
                ))}
                {s.guns.map((g) => (
                  <li key={`g${g.id}`}>Súng cóc #{g.id}: mức {fmt(g.bet)}, {fmt(g.fired)}/{fmt(g.bullets)} viên · {g.status === 1 ? 'đang giữ' : 'xong'}</li>
                ))}
              </ul>
            </div>
          ) : null}
        </>
      )}
    </Drawer>
  )
}

export default function BanCaSessions({ onExpired, initialSearch }: { onExpired: () => void; initialSearch?: string }): ReactNode {
  const [range, setRange] = useState({ from: vietnamDay(-6), to: vietnamDay(0) })
  const [room, setRoom] = useState<number | undefined>(undefined)
  const [q, setQ] = useState(initialSearch ?? '')
  const [search, setSearch] = useState(initialSearch ?? '')
  const [offset, setOffset] = useState(0)
  const [open, setOpen] = useState<number | null>(null)
  const [game, setGame] = useBanCaGame()
  const key = `${game}|${range.from}|${range.to}|${room ?? ''}|${search}|${offset}`
  const load = useCallback(() => api.getBanCaSessions(game, stillWhole(range), room, search, offset, PAGE), [game, range, room, search, offset])
  const { data, error } = usePolled(load, 15_000, key, onExpired)

  return (
    <div className="bca">
      <Hero kicker={`Bắn Cá · ${versionName(game)} · gid ${game}`} title="Lịch sử phiên">
        <VersionPicker game={game} onChange={(next) => { setGame(next); setOffset(0); setOpen(null) }} />
      </Hero>
      <RangeBar value={range} onChange={(r) => { setRange(r); setOffset(0) }}>
        <label>
          Phòng
          <select className="input" value={room ?? ''} onChange={(e) => { setRoom(e.target.value ? Number(e.target.value) : undefined); setOffset(0) }}>
            <option value="">Mọi phòng</option>
            {Object.entries(roomsOf(game)).map(([id, r]) => <option key={id} value={id}>{r.short} · {r.name}</option>)}
          </select>
        </label>
        <label>
          Tìm
          <input
            className="input"
            placeholder="tên, tài khoản, mã người chơi / phiên"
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
                <th>Phiên</th><th>Người chơi</th><th>Phòng</th><th className="bca-right">Mua vào</th><th className="bca-right">Bắn</th>
                <th className="bca-right">Trúng</th><th className="bca-right">Lãi/lỗ người chơi</th><th>Vào lúc</th><th>Thời gian</th>
              </tr>
            </thead>
            <tbody>
              {data?.items.map((s) => (
                <tr key={s.id} className="bca-row" onClick={() => setOpen(s.id)}>
                  <td>
                    <b>#{s.id}</b>
                    <div className="bca-sub">{s.status === 1 ? 'đang ngồi' : 'đã rời'}{s.pops > 0 ? ` · ${s.pops} lần nổ hũ` : ''}</div>
                  </td>
                  <td><Who id={s.playerId} name={s.player} username={s.username} label={s.effLabel} /></td>
                  <td><RoomTag room={s.room} /><div className="bca-sub">bàn #{s.deskId} · ghế {s.seat + 1}</div></td>
                  <td className="bca-right bca-num">{fmt(s.buyIn + s.topUps)}</td>
                  <td className="bca-right bca-num">{fmt(s.staked - s.refunded)}</td>
                  <td className="bca-right bca-num">{fmt(s.won)}</td>
                  <td className="bca-right"><Net value={s.won + s.refunded - s.staked} /></td>
                  <td>{whenText(s.openedAt)}</td>
                  <td>{lengthText(s.openedAt, s.closedAt ?? s.lastBatchAt)}</td>
                </tr>
              )) ?? <tr><td colSpan={9} className="tbl-empty">Đang tải…</td></tr>}
              {data && data.items.length === 0 ? <tr><td colSpan={9} className="tbl-empty">Không có phiên nào trong khoảng này.</td></tr> : null}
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
      <p className="bca-hint">Một phiên là một lần ngồi bàn. Lãi/lỗ người chơi = trúng + hoàn − bắn. Phiên cũ hơn khoảng một tháng đã được nén khỏi DB.</p>
      {open !== null ? <SessionDrawer game={game} id={open} onClose={() => setOpen(null)} onExpired={onExpired} /> : null}
    </div>
  )
}
