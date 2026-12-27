import { useCallback, useState } from 'react'
import type { ReactNode } from 'react'
import * as api from './api'
import { CC30_SLOTS, TIER_NAMES, cc30SlotName, orderKey, orderName } from './cc30Slots'
import { Hero, HouseNet, Kpi, LiveDot, SOURCE_NAMES, SpanPicker, ago, clock, compact, money, percent, rtpOf, spanDays, usePolled, vietnamToday } from './SlotParts'
import type { Span } from './SlotParts'

// One version of the cc30 slot family, from its gid alone: its switch, its pools, what it has paid over a span of business days,
// who is playing it, and the order waiting for a player's next paid spin (docs/cong/go88/THEM-SLOT-KTEK.md §6; the board is
// game.admin_cc30_slot_board, V282, and the levers are V962). A new version of the family needs no change here: gamePages.tsx gets
// one line, cc30Slots.ts one entry.
//
// Auto thua is NOT here, on the owner's rule: every game's auto-lose lives on the Auto thua page alone. This page shows what it
// stands at, and says where to change it.

const POLL_MS = 10_000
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

export default function Cc30SlotPage({ gid, onExpired }: { gid: number; onExpired: () => void }): ReactNode {
  const today = vietnamToday()
  const [span, setSpan] = useState<Span>('today')
  const [custom, setCustom] = useState({ from: today, to: today })
  const [username, setUsername] = useState('')
  const [pick, setPick] = useState('')
  const [busy, setBusy] = useState(false)
  const [said, setSaid] = useState('')
  const [failed, setFailed] = useState('')
  const { from, to } = spanDays(span, today, custom)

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
  const waiting = (board?.orders ?? []).filter((o) => o.status === 1)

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
    <div className="sl">
      <Hero kicker={`Slot cc30 (Ktek) · ${game?.serviceId ? `dịch vụ ${game.serviceId} · ` : ''}#${gid}`} title={cc30SlotName(gid)}>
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
        <Kpi label="Hũ đang giữ" value={compact(held)} sub={`${pools.length} quỹ`} tone="gold" />
        <Kpi label="Nhà cái giữ lại" value={<HouseNet value={bet - won} big />} sub={`${money(sessions)} phiên · cược ${compact(bet)}`} />
        <Kpi label="Trả lại (RTP)" value={percent(rtpOf(bet, won))} sub={drawn ? `phần tự rút: ${percent(rtpOf(drawn.bet, drawn.won))}` : 'chưa có phiên nào'} />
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
        {(board?.recent ?? []).length === 0 ? (
          <p className="sl-empty">{data ? 'Không có phiên nào trong kỳ.' : 'Đang tải…'}</p>
        ) : (
          <div className="sl-table-wrap">
            <table className="sl-table">
              <thead>
                <tr>
                  <th>Lúc</th>
                  <th>Tài khoản</th>
                  <th>Mức</th>
                  <th className="num">Cược</th>
                  <th className="num">Trả</th>
                  <th>Nguồn</th>
                  <th>Trạng thái</th>
                </tr>
              </thead>
              <tbody>
                {(board?.recent ?? []).map((s) => (
                  <tr key={s.id}>
                    <td className="sl-mono">{clock(s.at)}</td>
                    <td><b>{s.username}</b></td>
                    <td>mức {s.betLevel}</td>
                    <td className="num">{money(s.bet)}</td>
                    <td className="num">{money(s.won)}{s.pops > 0 ? <span className="sl-pill accent">nổ hũ</span> : null}</td>
                    <td><span className={`sl-pill${s.source === 1 ? '' : ' warn'}`}>{SOURCE_NAMES[s.source] ?? s.source}</span></td>
                    <td>{s.finished ? '—' : <span className="sl-pill warn">Đang dở</span>}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        )}
      </section>
    </div>
  )
}
