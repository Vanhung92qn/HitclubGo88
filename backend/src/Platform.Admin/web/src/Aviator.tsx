import { useEffect, useRef, useState } from 'react'
import type { ReactNode } from 'react'
import * as api from './api'
import './aviator.css'

// Aviator (gid 506): the round running, what its wallets hold, the crash lever (docs/THIET-KE-AVIATOR.md §15, V202). Before the
// flight an order waits for the take-off; in flight the crash moves now, a second ahead of the bird at least. Rates are whole
// hundredths on the wire (1.05 is 105). The virtual table's guests are not here: they write no row.
const GID = 506
// As the other games' boards: the host allows 60 requests a minute from an address, and a refused poll leaves the board standing still.
const POLL_MS = 2000
// The server's own lead (CrashLevers.LeastLeadMs); the page adds a little for the way there.
const LEAD_MS = 1000
const WAY_THERE_MS = 300

const KIND_NAMES: Record<number, string> = { 1: 'Đặt trước khi bay', 2: 'Đổi giữa chuyến', 3: 'Auto thua' }
const ORDER_NAMES: Record<number, string> = { 1: 'Đang chờ', 2: 'Đã áp', 3: 'Đã huỷ' }
const BET_NAMES: Record<number, string> = { 1: 'Đang bay', 2: 'Đã chốt', 3: 'Thua', 4: 'Hoàn' }
const ASK_NAMES: Record<number, string> = { 1: 'Chờ cất cánh', 2: 'Đã nổ', 3: 'Đã huỷ' }

function fmt(n: number): string {
  return n.toLocaleString('vi-VN')
}
function rateText(rate: number): string {
  return `×${(rate / 100).toFixed(2)}`
}
// The client's curve, for the display only (Games.Aviator.RateCurve): what is paid is decided on the server.
function rateAt(ms: number): number {
  if (ms <= 0) return 100
  const s = ms / 1000
  return Math.min(10000, Math.floor(100 * Math.exp(0.058 * (1 - 0.0001 * s) * s)))
}
function clockText(at: string): string {
  return new Date(at).toLocaleTimeString('vi-VN')
}
// "2", "2.5", "2,50" to whole hundredths; null when it is not a crash point.
function parseRate(text: string): number | null {
  const value = Number(text.trim().replace(',', '.'))
  if (!Number.isFinite(value)) return null
  const rate = Math.round(value * 100)
  return rate >= 100 && rate <= 10000 ? rate : null
}

type Toast = { id: number; kind: 'ok' | 'err' | 'info'; text: string }

export default function Aviator({ onExpired }: { onExpired: () => void }): ReactNode {
  const [table, setTable] = useState<api.AviatorTable | null>(null)
  const [denied, setDenied] = useState(false)
  const [skew, setSkew] = useState(0) // server clock − this browser's clock, ms
  const [now, setNow] = useState(() => Date.now())
  const [rateDraft, setRateDraft] = useState('')
  const [percentDraft, setPercentDraft] = useState<string | null>(null)
  const [busy, setBusy] = useState(false)
  const [reload, setReload] = useState(0)
  const [toasts, setToasts] = useState<Toast[]>([])
  const toastId = useRef(0)

  useEffect(() => {
    let alive = true
    async function tick(): Promise<void> {
      const sent = Date.now()
      const t = await api.getAviatorTable(GID)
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
    const h = window.setInterval(() => setNow(Date.now()), 100)
    return () => window.clearInterval(h)
  }, [])

  function toast(kind: Toast['kind'], text: string): void {
    const id = (toastId.current += 1)
    setToasts((list) => [...list, { id, kind, text }])
    window.setTimeout(() => setToasts((list) => list.filter((t) => t.id !== id)), 5000)
  }

  const serverNow = now + skew
  const round = table?.round ?? null
  const bets = table?.bets ?? []
  const pending = table?.pending ?? null
  const lever = table?.lever ?? null
  const flying = round?.status === 2 && round.flyingAt !== null && round.crashAt !== null && new Date(round.crashAt).getTime() > serverNow
  const flownMs = flying && round?.flyingAt ? serverNow - new Date(round.flyingAt).getTime() : 0
  const liveRate = flying ? rateAt(flownMs) : null
  const leastRate = flying ? rateAt(flownMs + LEAD_MS + WAY_THERE_MS) + 1 : null
  const crashed = round?.status === 3 || (round?.status === 2 && round.crashAt !== null && new Date(round.crashAt).getTime() <= serverNow)
  const live = round !== null && (round.status === 1 || (round.status === 2 && !crashed))

  const staked = bets.reduce((sum, b) => sum + b.stake, 0)
  const paid = bets.reduce((sum, b) => sum + (b.won ?? 0), 0)
  const openBets = bets.filter((b) => b.status === 1)
  const inTheAir = openBets.reduce((sum, b) => sum + b.stake, 0)
  const players = new Set(bets.map((b) => b.username)).size
  const lowestAuto = openBets.reduce<number | null>((low, b) => (b.autoRate !== null && (low === null || b.autoRate < low) ? b.autoRate : low), null)

  const phase = !round
    ? { cls: 'idle', text: 'Chờ ván đầu tiên' }
    : round.status === 1
      ? { cls: 'betting', text: 'Đang nhận cược' }
      : flying
        ? { cls: 'flying', text: 'Đang bay' }
        : crashed
          ? { cls: 'crashed', text: 'Đã nổ' }
          : round.status === 2
            ? { cls: 'betting', text: 'Đang cất cánh' }
            : { cls: 'idle', text: 'Đang huỷ, hoàn cược' }

  const big = flying && liveRate !== null ? rateText(liveRate) : crashed && round?.crashRate != null ? rateText(round.crashRate) : '—'
  const chosen = parseRate(rateDraft)

  async function setCrash(): Promise<void> {
    if (chosen === null) {
      toast('err', 'Nhập hệ số từ 1.00 đến 100.00.')
      return
    }
    setBusy(true)
    const r = await api.setAviatorCrash(GID, chosen, null)
    setBusy(false)
    if (r.ok) {
      toast('ok', r.value.phase === 'flight'
        ? `Đã đổi điểm nổ ván #${r.value.gn ?? '—'}: ${r.value.fromRate !== null ? rateText(r.value.fromRate) : '—'} thành ${rateText(chosen)}.`
        : `Đã đặt điểm nổ ván #${r.value.gn ?? '—'}: ${rateText(chosen)}, áp lúc cất cánh.`)
      setRateDraft('')
      setReload((x) => x + 1)
    } else if (r.status === 401) onExpired()
    else if (r.error === 'soon') toast('err', 'Mốc đó quá sát máy bay: phải cách hiện tại ít nhất 1 giây.')
    else if (r.error === 'closed') toast('err', 'Không có ván nào nhận lệnh lúc này: chờ ván mới rồi đặt lại.')
    else if (r.error === 'disabled') toast('err', 'Chỉ đặt được khi đăng ký đóng.')
    else if (r.error === 'forbidden') toast('err', 'Cần quyền Super Admin.')
    else toast('err', 'Không đặt được điểm nổ.')
  }

  async function clearOrder(): Promise<void> {
    setBusy(true)
    const r = await api.clearAviatorCrash(GID)
    setBusy(false)
    if (r.ok) {
      toast('info', r.value ? 'Đã huỷ lệnh đang chờ.' : 'Không có lệnh nào đang chờ.')
      setReload((x) => x + 1)
    } else if (r.status === 401) onExpired()
    else toast('err', 'Không huỷ được.')
  }

  async function popJackpot(): Promise<void> {
    setBusy(true)
    const r = await api.askAviatorJackpot(GID, null)
    setBusy(false)
    if (!r.ok) {
      if (r.status === 401) onExpired()
      else if (r.error === 'disabled') toast('err', 'Chỉ nổ được khi đăng ký đóng.')
      else if (r.error === 'forbidden') toast('err', 'Cần quyền Super Admin.')
      else toast('err', 'Không hẹn nổ được.')
      return
    }
    const at = `ván #${r.value.gn ?? round?.gn ?? '—'}`
    if (r.value.status === 'asked') {
      toast('ok', `Đã hẹn nổ hũ ở ${at}: cất cánh sẽ nổ, Phụng nhặt đủ 5 lông, mọi lệnh của ván thắng ở điểm nổ, mọi người cược (kể cả người thật) được chia hũ theo tiền cược.`)
      setReload((x) => x + 1)
      return
    }
    switch (r.value.reason) {
      case 'forced': toast('err', `${at} đã đặt điểm nổ: huỷ lệnh chờ trước nếu muốn nổ hũ.`); break
      case 'standing': toast('info', `${at} đã có lệnh nổ.`); break
      case 'closed': toast('err', 'Không có ván đang nhận cược (hoặc còn dưới 1 giây): chờ ván mới.'); break
      case 'no_pool': toast('err', 'Aviator chưa có hũ.'); break
      default: toast('err', 'Không hẹn nổ được.')
    }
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
    <div className="av">
      <div className="page-head">
        <div>
          <h1 className="page-title reveal">Aviator: điểm nổ & auto thua</h1>
          <p className="page-sub reveal d1">
            Lệnh áp cho <b>ván đang chạy</b>. Trước khi bay: áp lúc cất cánh. Đang bay: đổi ngay, mốc mới cách hiện tại ít nhất 1 giây. Tiền ở đây là tiền <b>người thật</b>; khách ảo không có trong sổ.
          </p>
        </div>
      </div>

      <div className="av-stage card reveal d2">
        <div className="av-head">
          <span className="av-gn">#{round?.gn ?? '—'}</span>
          <span className={`av-state ${phase.cls}`}>{phase.text}</span>
        </div>
        <div className={`av-rate ${phase.cls}`} aria-live="off">{big}</div>
        <dl className="av-facts">
          <div><dt>Điểm nổ</dt><dd>{round?.crashRate != null ? rateText(round.crashRate) : pending ? `${rateText(pending.crashRate)} (chờ)` : 'Rút lúc bay'}</dd></div>
          <div><dt>Người chơi</dt><dd>{fmt(players)}</dd></div>
          <div><dt>Tổng cược</dt><dd>{fmt(staked)}</dd></div>
          <div><dt>Còn trên máy bay</dt><dd>{fmt(inTheAir)}</dd></div>
          <div><dt>Đã trả</dt><dd>{fmt(paid)}</dd></div>
          <div><dt>Tự chốt thấp nhất</dt><dd>{lowestAuto !== null ? rateText(lowestAuto) : '—'}</dd></div>
        </dl>
      </div>

      <div className="av-levers">
        <div className="card card-pad reveal d2">
          <h2 className="av-title">{flying ? 'Đổi điểm nổ giữa chuyến' : 'Đặt điểm nổ ván này'}</h2>
          <div className="row-confirm">
            <span className="muted-sm">×</span>
            <input
              className="input av-input"
              inputMode="decimal"
              placeholder="2.50"
              aria-label="Điểm nổ"
              value={rateDraft}
              disabled={busy}
              onChange={(e) => setRateDraft(e.target.value)}
            />
            <button type="button" className="btn sm primary" disabled={busy || !live || chosen === null} onClick={() => void setCrash()}>
              {flying ? 'Đổi ngay' : 'Đặt'}
            </button>
            {pending ? (
              <button type="button" className="btn sm" disabled={busy} onClick={() => void clearOrder()}>Huỷ lệnh chờ</button>
            ) : null}
          </div>
          <p className="muted-sm av-hint">
            {flying && leastRate !== null
              ? `Thấp nhất đặt được lúc này khoảng ${rateText(leastRate)}. Kéo dài hay rút ngắn đều được.`
              : pending
                ? `Đang chờ ${rateText(pending.crashRate)} cho ván #${pending.gn ?? '—'}, do ${pending.createdBy}.`
                : 'Không đặt gì thì điểm nổ được rút ngẫu nhiên lúc bay.'}
          </p>
          {lever ? (
            <p className="muted-sm av-hint">
              Lệnh gần nhất của ván: {KIND_NAMES[lever.kind]}, {rateText(lever.crashRate)}
              {lever.fromRate !== null ? ` (trước đó ${rateText(lever.fromRate)})` : ''}, {ORDER_NAMES[lever.status]}.
              {lever.reason ? ` ${lever.reason}` : ''}
            </p>
          ) : null}
        </div>

        <div className="card card-pad reveal d2">
          <h2 className="av-title">Auto thua</h2>
          <div className="row-confirm">
            <input
              className="input av-input"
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
          <p className="muted-sm av-hint">
            Ván có người cược và trúng %: nếu mọi lệnh đều đặt tự chốt, điểm nổ hạ xuống ngay dưới mức tự chốt thấp nhất; nếu có lệnh bấm tay, nổ ở ×1.01. Điểm nổ không xuống dưới ×1.01, nên mức tự chốt ×1.01 vẫn ăn. Người chơi vẫn thoát được nếu bấm tay trước điểm nổ hoặc tự hạ mức tự chốt giữa chuyến. Lệnh đặt điểm nổ được ưu tiên hơn auto thua.
          </p>
        </div>
      </div>

      {table?.jackpot ? (
        <div className="card card-pad reveal d2 av-jackpot">
          <div className="av-jackpot-head">
            <div>
              <h2 className="av-title">Hũ</h2>
              <div className="av-jackpot-amount">{fmt(table.jackpot.amount)}</div>
              <p className="muted-sm">Mầm {fmt(table.jackpot.seed)} · góp {(table.jackpot.contributionBps / 100).toFixed(2)}% tiền cược mỗi ván (cả khách ảo)</p>
            </div>
            <button type="button" className="btn primary" disabled={busy || round?.status !== 1} onClick={() => void popJackpot()}>
              Nổ hũ ván này
            </button>
          </div>
          <p className="muted-sm av-hint">
            Hẹn cho <b>ván đang nhận cược</b>, quyết lúc cất cánh. Ván nổ: Phụng nhặt đủ 5 lông, điểm nổ không sớm hơn lông thứ 5 cộng 3 giây, mọi lệnh chưa chốt
            thắng ở điểm nổ, hũ chia cho mọi người cược ván đó theo tiền cược (người thật nhận tiền thật do nhà cái trả), rồi về mầm. Đặt điểm nổ cho ván đó thì lệnh nổ bị huỷ;
            ván sắp nổ thì auto thua không chạy; đang bay không đổi được điểm nổ của ván nổ.
          </p>
          <ul className="av-log">
            {table.jackpot.asks.map((a) => (
              <li key={a.id}>
                <b>#{a.gn}</b> {ASK_NAMES[a.status] ?? a.status}
                {a.status === 2 && a.amount !== null ? `: ${fmt(a.amount)} chia ${fmt(a.shares)} người, người thật ${fmt(a.realShares)} (${fmt(a.realPaid)})` : ''}
                <span className="muted-sm"> · {a.askedBy} · {clockText(a.askedAt)}{a.reason ? ` · ${a.reason}` : ''}</span>
              </li>
            ))}
            {table.jackpot.asks.length === 0 ? <li className="muted-sm">Chưa có lệnh nổ nào.</li> : null}
          </ul>
        </div>
      ) : null}

      <div className="table-wrap reveal d3">
        <table className="tbl">
          <thead>
            <tr>
              <th>Người chơi</th>
              <th>Ô</th>
              <th style={{ textAlign: 'right' }}>Cược</th>
              <th style={{ textAlign: 'right' }}>Tự chốt</th>
              <th>Trạng thái</th>
              <th style={{ textAlign: 'right' }}>Chốt ở</th>
              <th style={{ textAlign: 'right' }}>Nhận</th>
            </tr>
          </thead>
          <tbody>
            {bets.map((b) => (
              <tr key={b.id}>
                <td><div className="nm">{b.name}</div><div className="id">{b.username}</div></td>
                <td>{b.panel}</td>
                <td style={{ textAlign: 'right' }}>{fmt(b.stake)}</td>
                <td style={{ textAlign: 'right' }}>{b.autoRate !== null ? rateText(b.autoRate) : '—'}</td>
                <td><span className={`pill ${b.status === 2 ? 'ok' : b.status === 3 ? 'fail' : ''}`}>{b.jackpot ? 'Thắng nhờ hũ' : BET_NAMES[b.status]}{b.auto ? ' (tự động)' : ''}</span></td>
                <td style={{ textAlign: 'right' }}>{b.cashRate !== null ? rateText(b.cashRate) : '—'}</td>
                <td style={{ textAlign: 'right' }}>{b.won !== null ? fmt(b.won) : '—'}</td>
              </tr>
            ))}
            {bets.length === 0 ? <tr><td colSpan={7} className="tbl-empty">Ván này chưa có người thật cược.</td></tr> : null}
          </tbody>
        </table>
      </div>

      <div className="av-levers">
        <div className="card card-pad reveal d3">
          <h2 className="av-title">60 ván gần nhất</h2>
          <div className="av-road">
            {(table?.history ?? []).map((h) => (
              <span
                key={h.gn}
                className={`av-chip${h.crashRate >= 200 ? ' high' : ''}${h.steered ? ' steered' : ''}${h.jackpot ? ' jackpot' : ''}`}
                title={`#${h.gn}: cược ${fmt(h.stake)}, trả ${fmt(h.won)}${h.steered ? ', có can thiệp' : ''}${h.jackpot ? ', nổ hũ' : ''}`}
              >
                {(h.crashRate / 100).toFixed(2)}
              </span>
            ))}
            {(table?.history ?? []).length === 0 ? <span className="muted-sm">Chưa có ván nào.</span> : null}
          </div>
          <p className="muted-sm av-hint">Viền đậm là ván có can thiệp; nền vàng là ván nổ hũ.</p>
        </div>

        <div className="card card-pad reveal d3">
          <h2 className="av-title">Nhật ký cần gạt</h2>
          <ul className="av-log">
            {(table?.log ?? []).map((l) => (
              <li key={l.id}>
                <b>#{l.gn ?? '—'}</b> {KIND_NAMES[l.kind]}: {l.fromRate !== null ? `${rateText(l.fromRate)} thành ` : ''}{rateText(l.crashRate)}
                <span className="muted-sm"> · {ORDER_NAMES[l.status]} · {l.createdBy} · {clockText(l.createdAt)}{l.reason ? ` · ${l.reason}` : ''}</span>
              </li>
            ))}
            {(table?.log ?? []).length === 0 ? <li className="muted-sm">Chưa có lệnh nào.</li> : null}
          </ul>
        </div>
      </div>

      <div className="av-toasts" role="status">
        {toasts.map((t) => <div key={t.id} className={`av-toast ${t.kind}`}>{t.text}</div>)}
      </div>
    </div>
  )
}
