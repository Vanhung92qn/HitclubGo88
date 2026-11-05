import { useEffect, useRef, useState } from 'react'
import type { ReactNode } from 'react'
import * as api from './api'
import './sunrong.css'

// Sun Rồng (gid 501): the round running, the real money on each colour, the set-result lever and auto-lose (docs/THIET-KE-SUN-RONG.md
// §9, V232), and the jackpot (§10, V233). A colour set waits for the close of the round taking bets, which lays one of its segments; a
// round holds no result before its close, so nothing here can show one earlier. The pictures are the client's own
// (superdragonball/data/sprites).
const GID = 501
// As the other games' boards: the host allows 60 requests a minute from an address, and a refused poll leaves the board standing still.
const POLL_MS = 2000
// The set function's own guard (V232): an order needs a second before the close; the page adds a little for the way there.
const LAST_MS = 1300

// Games.SunRong.Gem, in code order; "1 : N" is the client's own label (the stake back N times, stake included).
const GEMS: ReadonlyArray<{ code: number; name: string; art: string; dot: string; rate: number }> = [
  { code: 1, name: 'Vàng', art: 'gem_yl.png', dot: 'sc_yellow.png', rate: 36 },
  { code: 2, name: 'Hồng', art: 'gem_pin.png', dot: 'sc_pink.png', rate: 36 },
  { code: 3, name: 'Đỏ', art: 'gem_red.png', dot: 'sc_red.png', rate: 18 },
  { code: 4, name: 'Tím', art: 'gem_pur.png', dot: 'sc_purple.png', rate: 12 },
  { code: 5, name: 'Lam', art: 'gem_blu.png', dot: 'sc_blue.png', rate: 9 },
  { code: 6, name: 'Lục', art: 'gem_gre.png', dot: 'sc_green.png', rate: 4 },
  { code: 7, name: 'Trắng', art: 'gem_whi.png', dot: 'sc_white.png', rate: 2 },
]
const SOURCE_NAMES: Record<number, string> = { 1: 'Bánh xe', 2: 'Chỉnh cầu', 3: 'Auto thua', 4: 'Nổ hũ' }
const KIND_NAMES: Record<number, string> = { 1: 'Chỉnh cầu', 2: 'Auto thua' }
const ORDER_NAMES: Record<number, string> = { 1: 'Đang chờ', 2: 'Đã áp', 3: 'Đã huỷ' }
const ASK_NAMES: Record<number, string> = { 1: 'Chờ đóng cược', 2: 'Đã nổ', 3: 'Đã huỷ' }
// 38 segments of 360/38 degrees; segment k is the k-th clockwise from the pointer (docs/HOP-DONG-SUN-RONG.md §6.1). At rest the client
// turns its wheel 9.4737 × (37 − k) degrees and a little more clockwise: half a segment puts the pointer in the middle of segment k.
const SEGMENT_DEG = 360 / 38

function gemOf(code: number | null | undefined): (typeof GEMS)[number] | null {
  return GEMS.find((g) => g.code === code) ?? null
}
function fmt(n: number): string {
  return n.toLocaleString('vi-VN')
}
function clockText(at: string): string {
  return new Date(at).toLocaleTimeString('vi-VN')
}
function wheelDegrees(segment: number): number {
  return SEGMENT_DEG * (37 - segment) + SEGMENT_DEG / 2
}

type Toast = { id: number; kind: 'ok' | 'err' | 'info'; text: string }

export default function SunRong({ onExpired }: { onExpired: () => void }): ReactNode {
  const [table, setTable] = useState<api.SunRongTable | null>(null)
  const [denied, setDenied] = useState(false)
  const [skew, setSkew] = useState(0) // server clock − this browser's clock, ms
  const [now, setNow] = useState(() => Date.now())
  const [percentDraft, setPercentDraft] = useState<string | null>(null)
  const [busy, setBusy] = useState(false)
  const [reload, setReload] = useState(0)
  const [toasts, setToasts] = useState<Toast[]>([])
  const toastId = useRef(0)

  useEffect(() => {
    let alive = true
    async function tick(): Promise<void> {
      const sent = Date.now()
      const t = await api.getSunRongTable(GID)
      if (!alive) return
      if (t.ok) {
        setTable(t.value)
        setSkew(new Date(t.value.now).getTime() - (sent + Date.now()) / 2)
      } else if (t.status === 401) {
        onExpired()
      } else if (t.status === 403) {
        setDenied(true)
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

  function toast(kind: Toast['kind'], text: string): void {
    const id = (toastId.current += 1)
    setToasts((list) => [...list, { id, kind, text }])
    window.setTimeout(() => setToasts((list) => list.filter((t) => t.id !== id)), 5000)
  }

  const serverNow = now + skew
  const round = table?.round ?? null
  const pending = table?.pending ?? null
  const lever = table?.lever ?? null
  const history = table?.history ?? []
  const bets = table?.bets ?? []
  const leftMs = round?.status === 1 ? new Date(round.closesAt).getTime() - serverNow : 0
  const settable = round?.status === 1 && leftMs > LAST_MS

  // The wheel rests on this round's segment once it turned, else on the last settled round's.
  const shownSegment = round?.segment ?? history[0]?.segment ?? null
  const shownGem = gemOf(round?.gem ?? history[0]?.gem)
  const phase = !round
    ? { cls: 'idle', text: 'Chờ ván đầu tiên' }
    : round.status === 1
      ? leftMs > 0
        ? { cls: 'betting', text: `Đang nhận cược · còn ${Math.ceil(leftMs / 1000)} giây` }
        : { cls: 'betting', text: 'Hết giờ cược, chờ đóng' }
      : round.status === 2
        ? { cls: 'spinning', text: 'Bánh xe đang quay' }
        : round.status === 3
          ? { cls: 'ended', text: 'Đã có kết quả' }
          : { cls: 'idle', text: round.status === 5 ? 'Đang huỷ, hoàn cược' : 'Đã huỷ, đã hoàn cược' }

  const staked = (table?.gates ?? []).reduce((sum, g) => sum + g.stake, 0)
  const players = new Set(bets.map((b) => b.username)).size
  const stakeOn = (code: number): number => table?.gates.find((g) => g.gem === code)?.stake ?? 0

  async function setColour(code: number): Promise<void> {
    setBusy(true)
    const r = await api.setSunRongResult(GID, code, null)
    setBusy(false)
    const colour = gemOf(code)?.name ?? code
    if (r.ok) {
      toast('ok', `Đã đặt màu ${colour} cho ván #${r.value.gn ?? '—'}: áp lúc đóng cược.`)
      setReload((x) => x + 1)
    } else if (r.status === 401) onExpired()
    else if (r.error === 'closed') toast('err', 'Không có ván nào nhận lệnh lúc này (hoặc còn dưới 1 giây): chờ ván mới rồi đặt lại.')
    else if (r.error === 'disabled') toast('err', 'Chỉ đặt được khi đăng ký đóng.')
    else if (r.error === 'forbidden') toast('err', 'Cần quyền Super Admin.')
    else toast('err', 'Không đặt được màu.')
  }

  async function askJackpot(code: number): Promise<void> {
    setBusy(true)
    const r = await api.askSunRongJackpot(GID, code, null)
    setBusy(false)
    if (!r.ok) {
      if (r.status === 401) onExpired()
      else if (r.error === 'disabled') toast('err', 'Chỉ nổ được khi đăng ký đóng.')
      else if (r.error === 'forbidden') toast('err', 'Cần quyền Super Admin.')
      else toast('err', 'Không hẹn nổ được.')
      return
    }
    const at = `ván #${r.value.gn ?? round?.gn ?? '—'}`
    const colour = gemOf(code)?.name ?? code
    if (r.value.status === 'asked') {
      toast('ok', `Đã hẹn nổ hũ màu ${colour} ở ${at}: lúc đóng cược, có người cược ${colour} thì bánh xe dừng ở ô ${colour}, ba viên ${colour}, hũ chia cho người cược ${colour} theo tiền cược.`)
      setReload((x) => x + 1)
      return
    }
    switch (r.value.reason) {
      case 'forced': toast('err', `${at} đã đặt màu: huỷ lệnh chờ trước nếu muốn nổ hũ.`); break
      case 'standing': toast('info', `${at} đã có lệnh nổ.`); break
      case 'closed': toast('err', 'Không có ván đang nhận cược (hoặc còn dưới 1 giây): chờ ván mới.'); break
      case 'no_pool': toast('err', 'Sun Rồng chưa có hũ.'); break
      default: toast('err', 'Không hẹn nổ được.')
    }
  }

  async function clearOrder(): Promise<void> {
    setBusy(true)
    const r = await api.clearSunRongResult(GID)
    setBusy(false)
    if (r.ok) {
      toast('info', r.value ? 'Đã huỷ lệnh đang chờ.' : 'Không có lệnh nào đang chờ.')
      setReload((x) => x + 1)
    } else if (r.status === 401) onExpired()
    else toast('err', 'Không huỷ được.')
  }

  async function saveAutoLose(): Promise<void> {
    const n = Math.round(Number(percentDraft))
    if (percentDraft === null || !Number.isFinite(n) || n < 0 || n > 100) {
      toast('err', 'Nhập số 0 đến 100.')
      return
    }
    setBusy(true)
    const r = await api.setAutoLose(GID, n)
    setBusy(false)
    if (r.ok) {
      toast('ok', `Auto thua: ${r.value}%.`)
      setPercentDraft(null)
      setReload((x) => x + 1)
    } else if (r.status === 401) onExpired()
    else if (r.error === 'forbidden') toast('err', 'Cần quyền Super Admin.')
    else toast('err', 'Không lưu được % auto thua.')
  }

  if (denied) {
    return <div className="card card-pad" role="alert">Trang này cần quyền Super Admin.</div>
  }

  return (
    <div className="sr">
      <div className="page-head">
        <div>
          <h1 className="page-title reveal">Sun Rồng: chỉnh cầu & auto thua</h1>
          <p className="page-sub reveal d1">
            Lệnh áp cho <b>ván đang nhận cược</b>, lúc đóng cược: bánh xe dừng ở một ô của màu đã chọn. Ván chưa đóng thì chưa có kết quả, nên trang này cũng
            không thấy trước được. Tiền ở đây là tiền <b>người thật</b>.
          </p>
        </div>
      </div>

      <div className="sr-stage card reveal d2">
        <div className="sr-wheel" aria-hidden="true">
          <img
            className="sr-wheel-img"
            src="/sunrong/wheel.png"
            alt=""
            style={{ transform: shownSegment !== null ? `rotate(${wheelDegrees(shownSegment)}deg)` : undefined }}
          />
          <span className="sr-pointer" />
        </div>
        <div className="sr-stage-text">
          <div className="sr-head">
            <span className="sr-gn">#{round?.gn ?? '—'}</span>
            <span className={`sr-state ${phase.cls}`}>{phase.text}</span>
          </div>
          <div className="sr-result">
            {shownGem ? <img className="sr-gem-lg" src={`/sunrong/${shownGem.art}`} alt="" /> : null}
            <span>
              {round && round.status >= 2 && round.gem !== null
                ? `${shownGem?.name ?? '—'} (${SOURCE_NAMES[round.source ?? 1] ?? '—'})`
                : shownGem
                  ? `Ván trước: ${shownGem.name}`
                  : 'Chưa có kết quả'}
            </span>
          </div>
          <dl className="sr-facts">
            <div><dt>Người chơi</dt><dd>{fmt(players)}</dd></div>
            <div><dt>Tổng cược</dt><dd>{fmt(staked)}</dd></div>
            <div><dt>Lệnh chờ</dt><dd>{pending ? `${gemOf(pending.gem)?.name ?? pending.gem} (ván #${pending.gn ?? '—'})` : 'Không'}</dd></div>
            <div><dt>Auto thua</dt><dd>{table?.autoLose ?? 0}%</dd></div>
          </dl>
        </div>
      </div>

      <div className="card card-pad reveal d2 sr-gates">
        <h2 className="sr-title">Tiền thật mỗi màu · bấm một màu để đặt kết quả ván này</h2>
        <div className="sr-gate-grid">
          {GEMS.map((g) => (
            <button
              key={g.code}
              type="button"
              className={`sr-gate${pending?.gem === g.code ? ' chosen' : ''}`}
              disabled={busy || !settable}
              onClick={() => void setColour(g.code)}
              title={`Đặt ${g.name} cho ván #${round?.gn ?? '—'}`}
            >
              <img src={`/sunrong/${g.art}`} alt="" />
              <span className="sr-gate-name">{g.name}</span>
              <span className="sr-gate-rate">1 : {g.rate}</span>
              <span className="sr-gate-stake">{fmt(stakeOn(g.code))}</span>
            </button>
          ))}
        </div>
        <div className="row-confirm sr-row">
          <p className="muted-sm sr-hint">
            {pending
              ? `Đang chờ ${gemOf(pending.gem)?.name ?? pending.gem} cho ván #${pending.gn ?? '—'}, do ${pending.createdBy}.`
              : settable
                ? 'Không đặt gì thì bánh xe dừng ngẫu nhiên.'
                : 'Chỉ đặt được khi ván đang nhận cược và còn hơn 1 giây.'}
            {lever ? ` Lệnh của ván: ${KIND_NAMES[lever.kind]} ${gemOf(lever.gem)?.name ?? lever.gem}${lever.fromGem !== null ? ` (bánh xe ra ${gemOf(lever.fromGem)?.name ?? lever.fromGem})` : ''}, ${ORDER_NAMES[lever.status]}.` : ''}
          </p>
          {pending ? <button type="button" className="btn sm" disabled={busy} onClick={() => void clearOrder()}>Huỷ lệnh chờ</button> : null}
        </div>
      </div>

      <div className="sr-levers">
        <div className="card card-pad reveal d2">
          <h2 className="sr-title">Auto thua</h2>
          <div className="row-confirm sr-row">
            <input
              className="input sr-input"
              type="number"
              min={0}
              max={100}
              aria-label="Phần trăm auto thua"
              value={percentDraft ?? String(table?.autoLose ?? 0)}
              disabled={busy || table === null}
              onChange={(e) => setPercentDraft(e.target.value)}
            />
            <span className="muted-sm">%</span>
            <button type="button" className="btn sm primary" disabled={busy || percentDraft === null} onClick={() => void saveAutoLose()}>Lưu</button>
          </div>
          <p className="muted-sm sr-hint">
            Ván có người cược và trúng %: bánh xe dừng ở màu nhà cái giữ được nhiều nhất (hoà thì rút ngẫu nhiên giữa các màu đó). Lệnh chỉnh cầu được ưu tiên hơn
            auto thua. Chỉ chạy khi đăng ký đóng.
          </p>
        </div>

        <div className="card card-pad reveal d2">
          <h2 className="sr-title">Người cược ván này</h2>
          <ul className="sr-log">
            {bets.map((b) => (
              <li key={`${b.username}-${b.gem}`}>
                <img className="sr-dot" src={`/sunrong/${gemOf(b.gem)?.dot ?? 'sc_white.png'}`} alt="" />
                <b>{b.name}</b> {gemOf(b.gem)?.name}: {fmt(b.stake)}
                <span className="muted-sm"> · {b.username}</span>
              </li>
            ))}
            {bets.length === 0 ? <li className="muted-sm">Ván này chưa có người thật cược.</li> : null}
          </ul>
        </div>
      </div>

      {table?.jackpot ? (
        <div className="card card-pad reveal d2 sr-jackpot">
          <div className="sr-jackpot-head">
            <div>
              <h2 className="sr-title">Hũ</h2>
              <div className="sr-jackpot-amount">{fmt(table.jackpot.amount)}</div>
              <p className="muted-sm">Mầm {fmt(table.jackpot.seed)} · góp {(table.jackpot.contributionBps / 100).toFixed(2)}% tiền cược mỗi ván</p>
            </div>
          </div>
          <div className="sr-jackpot-gems">
            {GEMS.map((g) => (
              <button
                key={g.code}
                type="button"
                className="btn sm"
                disabled={busy || !settable}
                onClick={() => void askJackpot(g.code)}
                title={`Nổ hũ màu ${g.name} ở ván #${round?.gn ?? '—'}`}
              >
                <img className="sr-dot" src={`/sunrong/${g.dot}`} alt="" />
                {g.name}
              </button>
            ))}
          </div>
          <p className="muted-sm sr-hint">
            Hẹn cho <b>ván đang nhận cược</b>, quyết lúc đóng cược. Có người cược màu đó thì bánh xe dừng ở một ô của màu đó, máy hiện ba viên cùng màu, hũ chia cho mọi
            người cược màu đó theo tiền cược (người thật nhận tiền thật do nhà cái trả), rồi về mầm; không ai cược màu đó thì lệnh bị huỷ. Đặt màu cho ván đó thì lệnh nổ
            bị huỷ; ván sắp nổ thì auto thua không chạy.
          </p>
          <ul className="sr-log">
            {table.jackpot.asks.map((a) => (
              <li key={a.id}>
                <img className="sr-dot" src={`/sunrong/${gemOf(a.gem)?.dot ?? 'sc_white.png'}`} alt="" />
                <b>#{a.gn}</b> {gemOf(a.gem)?.name ?? a.gem}: {ASK_NAMES[a.status] ?? a.status}
                {a.status === 2 && a.amount !== null ? ` ${fmt(a.amount)} chia ${fmt(a.shares)} người, người thật ${fmt(a.realShares)} (${fmt(a.realPaid)})` : ''}
                <span className="muted-sm"> · {a.askedBy} · {clockText(a.askedAt)}{a.reason ? ` · ${a.reason}` : ''}</span>
              </li>
            ))}
            {table.jackpot.asks.length === 0 ? <li className="muted-sm">Chưa có lệnh nổ nào.</li> : null}
          </ul>
        </div>
      ) : null}

      <div className="sr-levers">
        <div className="card card-pad reveal d3">
          <h2 className="sr-title">60 ván gần nhất</h2>
          <div className="sr-road">
            {history.map((h) => (
              <img
                key={h.gn}
                className={`sr-road-dot${h.source !== 1 ? ' steered' : ''}${h.jackpot ? ' jackpot' : ''}`}
                src={`/sunrong/${gemOf(h.gem)?.dot ?? 'sc_white.png'}`}
                alt={gemOf(h.gem)?.name ?? ''}
                title={`#${h.gn}: ${gemOf(h.gem)?.name ?? '—'} (${SOURCE_NAMES[h.source] ?? '—'}), cược ${fmt(h.stake)}, trả ${fmt(h.returned)}`}
              />
            ))}
            {history.length === 0 ? <span className="muted-sm">Chưa có ván nào.</span> : null}
          </div>
          <p className="muted-sm sr-hint">Mới nhất bên trái. Viền đậm là ván có can thiệp; nền vàng là ván nổ hũ.</p>
        </div>

        <div className="card card-pad reveal d3">
          <h2 className="sr-title">Nhật ký cần gạt</h2>
          <ul className="sr-log">
            {(table?.log ?? []).map((l) => (
              <li key={l.id}>
                <b>#{l.gn ?? '—'}</b> {KIND_NAMES[l.kind]}: {l.fromGem !== null ? `${gemOf(l.fromGem)?.name ?? l.fromGem} thành ` : ''}{gemOf(l.gem)?.name ?? l.gem}
                <span className="muted-sm"> · {ORDER_NAMES[l.status]} · {l.createdBy} · {clockText(l.createdAt)}{l.reason ? ` · ${l.reason}` : ''}</span>
              </li>
            ))}
            {(table?.log ?? []).length === 0 ? <li className="muted-sm">Chưa có lệnh nào.</li> : null}
          </ul>
        </div>
      </div>

      <div className="sr-toasts" role="status">
        {toasts.map((t) => <div key={t.id} className={`sr-toast ${t.kind}`}>{t.text}</div>)}
      </div>
    </div>
  )
}
