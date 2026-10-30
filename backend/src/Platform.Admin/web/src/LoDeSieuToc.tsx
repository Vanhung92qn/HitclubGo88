import { useEffect, useMemo, useState } from 'react'
import type { ReactNode } from 'react'
import * as api from './api'
import {
  Balls, Bars, DayRange, KIND_NAMES, Kpis, LoTo, POLL_MS, PRIZE_NAMES, SheetView, SourcePill, Toasts, TopPlayers,
  businessDay, kindRows, money, prizesOf, randomDigits, short, signed, useLoDeBoard, useNow, useToasts,
} from './LoDeParts'
import './lode.css'

// Lô Đề Nhanh (gid 303) — chỉnh kết quả (docs/THIET-KE-LO-DE.md §20). Its three streams side by side as the game runs them,
// each a machine with its draw on sale, its countdown, the money on it and the result it last drew; under them the set result
// of a stream's draw on sale — its special prize on five balls, or its whole sheet as the game's result panel lays it out —
// beside the map of that draw's money number by number (Games.LoDe.Exposure: what the special alone would pay on each), the
// last results and the statistics of a span of business days. The art is the client's own (Client/assets/lodesieutoc, in
// public/lodesieutoc; its former operator's logo left out).
const GID = 303
const art = (file: string): string => `/lodesieutoc/${file}`
const STREAMS = [
  { id: '60', name: '1 phút', seconds: 60 },
  { id: '180', name: '3 phút', seconds: 180 },
  { id: '300', name: '5 phút', seconds: 300 },
] as const
const MEDALS = [art('rank_1.png'), art('rank_2.png'), art('rank_3.png')]
const OVERRIDE: Record<number, { name: string; cls: string }> = { 1: { name: 'Chờ áp', cls: 'wait' }, 2: { name: 'Đã áp', cls: 'ok' }, 3: { name: 'Đã huỷ', cls: 'fail' } }
// The server refuses a set in a draw's last second (V133); the page stops offering it a little before.
const LEVER_MARGIN_MS = 1500
const NOTE_MAX = 500
const RESULTS_SHOWN = 12

type Stream = (typeof STREAMS)[number]

function countdown(ms: number): string {
  const s = Math.max(0, Math.ceil(ms / 1000))
  return s >= 60 ? `${Math.floor(s / 60)}:${String(s % 60).padStart(2, '0')}` : String(s)
}

export default function LoDeSieuToc({ onExpired }: { onExpired: () => void }): ReactNode {
  const today = businessDay(Date.now())
  const [from, setFrom] = useState(today)
  const [to, setTo] = useState(today)
  const { board, skew, error, reload } = useLoDeBoard(GID, from, to, onExpired)
  const [exposure, setExposure] = useState<api.LoDeStreamExposure[] | null>(null)
  const [stream, setStream] = useState<Stream['id']>('60')
  const [mode, setMode] = useState<'special' | 'whole'>('special')
  const [special, setSpecial] = useState('')
  const [rest, setRest] = useState<string[]>(() => Array.from({ length: 26 }, () => ''))
  const [note, setNote] = useState('')
  const [heat, setHeat] = useState<'de' | 'lo'>('de')
  const [shownKey, setShownKey] = useState<string | null>(null)
  const [busy, setBusy] = useState(false)
  const [autoLose, setAutoLose] = useState<number | null>(null)
  const [autoDraft, setAutoDraft] = useState(0)
  const [toasts, toast] = useToasts()
  const now = useNow(250) + skew

  useEffect(() => {
    let alive = true
    async function load(): Promise<void> {
      const r = await api.getLoDeExposure()
      if (!alive) return
      if (r.ok) setExposure(r.value)
      else if (r.status === 401) onExpired()
    }
    void load()
    const h = window.setInterval(() => void load(), POLL_MS)
    return () => {
      alive = false
      window.clearInterval(h)
    }
  }, [onExpired])

  useEffect(() => {
    let alive = true
    void api.getAutoLose(GID).then((r) => {
      if (!alive) return
      if (r.ok) { setAutoLose(r.value); setAutoDraft(r.value) }
      else if (r.status === 401) onExpired()
    })
    return () => { alive = false }
  }, [onExpired])

  const meta = STREAMS.find((s) => s.id === stream) ?? STREAMS[0]
  const live = board?.live.find((d) => d.stream === stream) ?? null
  const map = exposure?.find((e) => e.stream === stream) ?? null
  const byNumber = useMemo(() => new Map((map?.numbers ?? []).map((n) => [n.number, n])), [map])
  const pending = board?.overrides.find((o) => o.stream === stream && o.status === 1) ?? null
  const lastLever = board?.overrides.find((o) => o.stream === stream) ?? null
  const left = live ? Date.parse(live.closesAt) - now : 0
  const canSet = live !== null && left > LEVER_MARGIN_MS
  const results = (board?.recent ?? []).filter((r) => r.stream === stream).slice(0, RESULTS_SHOWN)
  const shown = results.find((r) => r.drawKey === shownKey) ?? results[0] ?? null
  const sheet = [special, ...rest]

  function choose(next: Stream['id']): void {
    setStream(next)
    setShownKey(null)
  }

  function pick(number: string): void {
    setSpecial((special.length >= 3 ? special.slice(0, 3) : randomDigits(3)) + number)
  }

  function fillRest(): void {
    const prizes = prizesOf(sheet, 1)
    const filled: string[] = []
    for (const { tier, numbers } of prizes) {
      for (const n of numbers) filled.push(n.length === tier.digits ? n : randomDigits(tier.digits))
    }
    setRest(filled.slice(1))
    if (special.length !== 5) setSpecial(filled[0])
  }

  async function setResult(): Promise<void> {
    if (!/^\d{5}$/.test(special)) { toast('err', 'ĐB phải đủ 5 chữ số.'); return }
    let numbers: string[] | null = null
    if (mode === 'whole') {
      const bad = prizesOf(sheet, 1).find(({ tier, numbers: ns }) => ns.some((n) => n.length !== tier.digits))
      if (bad) { toast('err', `${PRIZE_NAMES[bad.tier.prize]}: mỗi số phải đủ ${bad.tier.digits} chữ số (hoặc bấm "Điền ngẫu nhiên ô trống").`); return }
      numbers = sheet
    }
    setBusy(true)
    const r = await api.setLoDeResult(stream, special, numbers, note.trim() === '' ? null : note.trim())
    setBusy(false)
    if (r.ok) { toast('ok', `Đã đặt ĐB ${special}${numbers ? ' (cả bảng)' : ''} cho kỳ ${r.value.drawKey ?? ''} · dòng ${meta.name} — áp lúc kỳ đóng.`); setNote(''); reload() }
    else if (r.status === 401) onExpired()
    else if (r.error === 'forbidden') toast('err', 'Cần quyền Super Admin để chỉnh kết quả.')
    else if (r.error === 'closed') toast('err', 'Kỳ của dòng này đã hoặc sắp đóng (còn dưới 1 giây) — đặt lại cho kỳ kế.')
    else if (r.error === 'disabled') toast('err', 'Đăng ký công khai đang mở: chỉnh kết quả bị khoá.')
    else toast('err', 'Số không hợp lệ.')
  }

  async function clearResult(): Promise<void> {
    setBusy(true)
    const r = await api.clearLoDeResult(stream)
    setBusy(false)
    if (r.ok) { toast('info', r.value ? `Đã huỷ lệnh của dòng ${meta.name}.` : 'Dòng này không có lệnh chờ.'); reload() }
    else if (r.status === 401) onExpired()
    else toast('err', r.error === 'forbidden' ? 'Cần quyền Super Admin.' : 'Không huỷ được lệnh.')
  }

  async function saveAutoLose(): Promise<void> {
    setBusy(true)
    const r = await api.setAutoLose(GID, autoDraft)
    setBusy(false)
    if (r.ok) { setAutoLose(r.value); setAutoDraft(r.value); toast('ok', r.value === 0 ? 'Đã tắt auto thua.' : `Auto thua ${r.value}% số kỳ.`) }
    else if (r.status === 401) onExpired()
    else if (r.error === 'forbidden') toast('err', 'Cần quyền Super Admin để đổi auto thua.')
    else toast('err', 'Không lưu được % auto thua.')
  }

  return (
    <div className="ld sieutoc">
      <div className="page-head">
        <div className="ld-brand">
          <img className="ld-logo" src={art('logo.png')} alt="Lô Đề Nhanh" />
          <div>
            <h1 className="page-title reveal">Lô Đề Nhanh — chỉnh kết quả</h1>
            <p className="page-sub reveal d1">
              Ba dòng kỳ 1 · 3 · 5 phút chạy song song, server tự quay (RNG mật mã). Đặt ĐB — hoặc cả bảng 27 số — cho kỳ đang bán của
              một dòng: áp đúng lúc kỳ đóng, ưu tiên hơn auto thua; chỉ khi đăng ký đóng.
            </p>
          </div>
        </div>
        <div className="page-actions reveal d2">
          <span className="live"><span className="live-dot" />LIVE</span>
        </div>
      </div>

      {error ? <div className="card card-pad ld-alert" role="alert">{error}</div> : null}

      <div className="ld-stage reveal d2">
        <div className="lds-machines">
          {STREAMS.map((s) => (
            <Machine
              key={s.id}
              stream={s}
              live={board?.live.find((d) => d.stream === s.id) ?? null}
              map={exposure?.find((e) => e.stream === s.id) ?? null}
              pending={board?.overrides.find((o) => o.stream === s.id && o.status === 1) ?? null}
              last={(board?.recent ?? []).find((r) => r.stream === s.id) ?? null}
              now={now}
              loaded={board !== null}
              on={s.id === stream}
              onPick={() => choose(s.id)}
            />
          ))}
        </div>
      </div>

      <div className="lds-control reveal d3">
        <div className="ld-panel lds-editor">
          <div className="ld-panel-head">
            <h2 className="ld-panel-title">🎯 Chỉnh kết quả <small>kỳ {live?.drawKey ?? '—'}</small></h2>
            <div className="ld-tabs" role="tablist" aria-label="Dòng kỳ">
              {STREAMS.map((s) => (
                <button key={s.id} type="button" role="tab" aria-selected={s.id === stream} className={`ld-tab${s.id === stream ? ' on' : ''}`} onClick={() => choose(s.id)}>{s.name}</button>
              ))}
            </div>
          </div>

          {pending ? (
            <div className="ld-ticket">
              <Balls digits={pending.special} size="sm" />
              <div className="ld-ticket-body">
                <span>Đang chờ: <b>ĐB {pending.special}</b>{pending.whole ? ' · cả bảng' : ''} → kỳ {pending.drawKey}</span>
                <span className="muted-sm">bởi {pending.createdBy}{pending.note ? ` · “${pending.note}”` : ''}</span>
              </div>
              <button type="button" className="ld-btn ghost sm" disabled={busy} onClick={clearResult}>Huỷ</button>
            </div>
          ) : null}

          <div className="ld-tabs small" role="tablist" aria-label="Cách đặt">
            <button type="button" className={`ld-tab${mode === 'special' ? ' on' : ''}`} onClick={() => setMode('special')}>Chỉ ĐB</button>
            <button type="button" className={`ld-tab${mode === 'whole' ? ' on' : ''}`} onClick={() => setMode('whole')}>Cả bảng 27 số</button>
          </div>

          <div className="lds-special">
            <img className="lds-db" src={art('dac_biet.png')} alt="Đặc biệt" />
            <Balls digits={special} length={5} size="lg" hot />
            <div className="lds-special-row">
              <input
                className="input lds-special-input"
                inputMode="numeric"
                autoComplete="off"
                maxLength={5}
                placeholder="5 chữ số"
                aria-label="Giải đặc biệt"
                value={special}
                onChange={(e) => setSpecial(e.target.value.replace(/\D/g, '').slice(0, 5))}
              />
              <button type="button" className="ld-btn ghost" onClick={() => setSpecial(randomDigits(5))} title="ĐB ngẫu nhiên">🎲</button>
              <button type="button" className="ld-btn ghost" disabled={special === ''} onClick={() => setSpecial('')}>Xoá</button>
            </div>
            <p className="ld-note">{mode === 'special' ? 'Máy quay 26 số còn lại lúc kỳ đóng. Bấm một ô ở lưới bên cạnh để lấy số đó làm 2 số cuối ĐB.' : 'Bảng xếp như popup kết quả trong game: giải bảy trên cùng, đặc biệt dưới cùng.'}</p>
          </div>

          {mode === 'whole' ? (
            <div className="lds-sheet-edit">
              {[...prizesOf(sheet, 1)].reverse().map(({ tier }) => {
                const start = prizesOf(sheet, 1).filter((p) => p.tier.prize < tier.prize).reduce((n, p) => n + p.tier.count, 0)
                return (
                  <div key={tier.prize} className={`lds-edit-row${tier.prize === 0 ? ' special' : ''}`}>
                    <span className="lds-edit-name">{PRIZE_NAMES[tier.prize]}</span>
                    <span className="lds-edit-cells">
                      {Array.from({ length: tier.count }, (_, i) => {
                        const at = start + i
                        return tier.prize === 0 ? (
                          <b key={i} className="lds-edit-db">{special || '·····'}</b>
                        ) : (
                          <input
                            key={i}
                            className="input"
                            inputMode="numeric"
                            autoComplete="off"
                            maxLength={tier.digits}
                            style={{ ['--d' as string]: tier.digits }}
                            aria-label={`${PRIZE_NAMES[tier.prize]} số ${i + 1}`}
                            value={rest[at - 1]}
                            onChange={(e) => {
                              const next = [...rest]
                              next[at - 1] = e.target.value.replace(/\D/g, '').slice(0, tier.digits)
                              setRest(next)
                            }}
                          />
                        )
                      })}
                    </span>
                  </div>
                )
              })}
              <div className="lds-edit-tools">
                <button type="button" className="ld-btn ghost sm" onClick={fillRest}>🎲 Điền ngẫu nhiên ô trống</button>
                <button type="button" className="ld-btn ghost sm" onClick={() => setRest(Array.from({ length: 26 }, () => ''))}>Xoá bảng</button>
              </div>
            </div>
          ) : null}

          <Projection map={map} special={special} whole={mode === 'whole'} />

          <div className="ld-actions">
            <input className="input" maxLength={NOTE_MAX} placeholder="Ghi chú (không bắt buộc)" value={note} onChange={(e) => setNote(e.target.value)} />
            <button type="button" className="ld-btn" disabled={busy || !canSet || special.length !== 5} onClick={setResult}>
              Đặt kết quả · {meta.name}
            </button>
          </div>
          <div className={`ld-lever${!lastLever ? '' : ` ${OVERRIDE[lastLever.status]?.cls ?? ''}`}`}>
            {!live
              ? `Dòng ${meta.name} chưa có kỳ đang bán — chờ kỳ mới.`
              : !canSet
                ? `Kỳ ${live.drawKey} sắp đóng — đặt cho kỳ kế sau khi nó mở.`
                : !lastLever
                  ? `Kỳ ${live.drawKey} chưa có lệnh — máy quay ngẫu nhiên${autoLose ? `, hoặc auto thua ${autoLose}%` : ''}.`
                  : lastLever.status === 1
                    ? <>Đã đặt ĐB <b>{lastLever.special}</b>{lastLever.whole ? ' (cả bảng)' : ''} cho kỳ {lastLever.drawKey} — chờ kỳ đóng ({lastLever.createdBy}).</>
                    : lastLever.status === 2
                      ? <>Lệnh gần nhất: ĐB <b>{lastLever.special}</b> đã áp vào kỳ {lastLever.drawKey}.</>
                      : <>Lệnh gần nhất (kỳ {lastLever.drawKey}) đã huỷ: {lastLever.reason ?? '—'}</>}
          </div>

          <div className="ld-auto">
            <div className="ld-label">Auto thua</div>
            <div className="ld-auto-row">
              <input type="range" min={0} max={100} step={5} value={autoDraft} onChange={(e) => setAutoDraft(Number(e.target.value))} aria-label="% số kỳ auto thua" />
              <span className="ld-auto-val num">{autoDraft}%</span>
              <button type="button" className="ld-btn ghost sm" disabled={busy || autoLose === null || autoDraft === autoLose} onClick={saveAutoLose}>Lưu</button>
            </div>
            <p className="ld-note">
              {autoLose === null ? 'Đang tải…' : autoLose === 0 ? 'Đang tắt.' : `Đang bật ${autoLose}%.`} Mỗi kỳ có vé và không có lệnh chờ: với xác suất này, server lấy bảng nhà cái giữ nhiều nhất trong 200 bảng quay.
            </p>
          </div>
        </div>

        <div className="ld-panel lds-map">
          <div className="ld-panel-head">
            <h2 className="ld-panel-title">🔥 Tiền theo số <small>{map ? `kỳ ${map.drawKey}` : '—'}</small></h2>
            <div className="ld-tabs small" role="tablist" aria-label="Tô theo">
              <button type="button" className={`ld-tab${heat === 'de' ? ' on' : ''}`} onClick={() => setHeat('de')}>Trả nếu ĐB về</button>
              <button type="button" className={`ld-tab${heat === 'lo' ? ' on' : ''}`} onClick={() => setHeat('lo')}>Tiền lô</button>
            </div>
          </div>
          <NumberMap map={map} byNumber={byNumber} heat={heat} special={special} pending={pending?.special ?? null} onPick={pick} />
          <MapSummary map={map} />
        </div>
      </div>

      <div className="ld-panel lds-results reveal d3">
        <div className="ld-panel-head">
          <h2 className="ld-panel-title">🎱 Kết quả vừa quay <small>dòng {meta.name}</small></h2>
        </div>
        {results.length === 0 ? <div className="ld-empty">Chưa có kỳ nào đã trả của dòng này trong khoảng ngày đang xem.</div> : (
          <div className="lds-results-body">
            <div className="ld-strip">
              {results.map((r) => (
                <button key={r.drawKey} type="button" className={`ld-res${shown?.drawKey === r.drawKey ? ' on' : ''}`} onClick={() => setShownKey(r.drawKey)}>
                  <span className="k num">#{r.drawKey.slice(-4)}</span>
                  <span className="sp num">{r.special ?? '—'}</span>
                  <SourcePill from={r.from} />
                  <span className={`net num ${r.cost - r.returned >= 0 ? 'up' : 'dn'}`}>{r.tickets > 0 ? signed(r.cost - r.returned) : '0 vé'}</span>
                </button>
              ))}
            </div>
            {shown ? (
              <div className="ld-result">
                <div className="ld-result-title"><span>KẾT QUẢ</span></div>
                <div className="ld-result-meta">
                  <span className="num">{shown.drawKey}</span>
                  <SourcePill from={shown.from} />
                  <span className="muted-sm">{money(shown.tickets)} vé · cược {money(shown.cost)} · trả {money(shown.returned)}</span>
                </div>
                <div className="ld-result-body">
                  <SheetView sheet={shown.sheet} region={1} />
                  <LoTo sheet={shown.sheet} />
                </div>
              </div>
            ) : null}
          </div>
        )}
      </div>

      <div className="ld-stats reveal d4">
        <div className="ld-stats-head">
          <img className="ld-stats-title" src={art('thong_ke.png')} alt="Thống kê" />
          <DayRange from={from} to={to} today={today} onChange={(f, t) => { setFrom(f); setTo(t) }} />
        </div>
        {board ? (
          <>
            <Kpis totals={board.totals} />
            <div className="ld-grid2">
              <div className="card card-pad">
                <div className="card-head"><h3>Theo dòng kỳ</h3><span className="sub">kỳ đã trả</span></div>
                <Bars rows={STREAMS.map((s) => {
                  const row = board.streams.find((r) => r.stream === s.id)
                  return { key: s.id, name: s.name, draws: row?.draws ?? 0, tickets: row?.tickets ?? 0, cost: row?.cost ?? 0, returned: row?.returned ?? 0 }
                })} />
              </div>
              <div className="card card-pad">
                <div className="card-head"><h3>Theo loại cược</h3><span className="sub">nhà cái lời (+) / lỗ (−)</span></div>
                <Bars rows={kindRows(board.kinds)} />
              </div>
            </div>
            <div className="card card-pad">
              <div className="card-head"><h3>Người chơi thắng / thua nhiều nhất</h3><span className="sub">{money(board.players.length)} người</span></div>
              <TopPlayers players={board.players} medals={MEDALS} />
            </div>
            <div className="card card-pad">
              <div className="card-head"><h3>Lệnh chỉnh kết quả gần nhất</h3><span className="sub">20 lệnh mới nhất</span></div>
              {board.overrides.length === 0 ? <div className="ld-empty">Chưa có lệnh nào.</div> : (
                <div className="table-wrap">
                  <table className="tbl compact">
                    <thead><tr><th>Dòng</th><th>Kỳ</th><th>ĐB</th><th>Trạng thái</th><th>Người đặt</th><th>Lúc</th><th>Ghi chú / lý do</th></tr></thead>
                    <tbody>
                      {board.overrides.map((o, i) => (
                        <tr key={i}>
                          <td>{STREAMS.find((s) => s.id === o.stream)?.name ?? o.stream}</td>
                          <td className="num">{o.drawKey}</td>
                          <td><b className="num">{o.special}</b>{o.whole ? <span className="ld-chip">cả bảng</span> : null}</td>
                          <td><span className={`pill ${OVERRIDE[o.status]?.cls ?? ''}`}>{OVERRIDE[o.status]?.name ?? o.status}</span></td>
                          <td>{o.createdBy}</td>
                          <td className="muted-sm">{new Date(o.createdAt).toLocaleString('vi-VN')}</td>
                          <td className="muted-sm">{o.reason ?? o.note ?? ''}</td>
                        </tr>
                      ))}
                    </tbody>
                  </table>
                </div>
              )}
            </div>
          </>
        ) : <div className="ld-empty">Đang tải…</div>}
      </div>

      <Toasts list={toasts} />
    </div>
  )
}

function Machine({ stream, live, map, pending, last, now, loaded, on, onPick }: {
  stream: Stream
  live: api.LoDeLiveDraw | null
  map: api.LoDeStreamExposure | null
  pending: api.LoDeOverride | null
  last: api.LoDeRecentDraw | null
  now: number
  loaded: boolean
  on: boolean
  onPick: () => void
}): ReactNode {
  const left = live ? Date.parse(live.closesAt) - now : 0
  const share = live ? Math.max(0, Math.min(1, left / (stream.seconds * 1000))) : 0
  const hot = (map?.numbers ?? []).reduce<api.LoDeNumberExposure | null>((top, n) => (n.paysIfSpecial > (top?.paysIfSpecial ?? 0) ? n : top), null)
  return (
    <button type="button" className={`lds-machine${on ? ' on' : ''}`} onClick={onPick} aria-pressed={on}>
      <span className="lds-mhead">
        <span className="lds-mname">{stream.name}</span>
        <span className="lds-mkey num">{live?.drawKey ?? (loaded ? 'chờ kỳ mới' : '…')}</span>
      </span>
      <span className={`lds-clock${live && left < 10_000 ? ' hurry' : ''}${live && left >= 60_000 ? ' long' : ''}`} aria-label={live ? `còn ${countdown(left)}` : 'chờ'}>
        <span className="lds-ring" style={{ ['--p' as string]: share }} />
        <b className="num">{live ? countdown(left) : '—'}</b>
      </span>
      <span className="lds-mrow">
        <span className="l">Vé · tiền</span>
        <span className="v num">{money(map?.tickets ?? live?.tickets ?? 0)} · {short(map?.cost ?? live?.cost ?? 0)}</span>
      </span>
      <span className="lds-mrow">
        <span className="l">Lệnh</span>
        {pending ? <span className="v"><Balls digits={pending.special} size="sm" />{pending.whole ? <span className="ld-chip">cả bảng</span> : null}</span> : <span className="v muted">máy quay</span>}
      </span>
      <span className="lds-mrow">
        <span className="l">Nặng nhất</span>
        <span className="v num">{hot ? <><b className="hotnum">{hot.number}</b> trả {short(hot.paysIfSpecial)}</> : '—'}</span>
      </span>
      <span className="lds-mlast">
        <span className="l">Vừa ra {last ? `#${last.drawKey.slice(-4)}` : ''}</span>
        {last?.special ? <span className="sp num">{last.special}</span> : <span className="sp muted">—</span>}
        {last ? <SourcePill from={last.from} /> : null}
      </span>
    </button>
  )
}

/** What the typed special would cost the house on the tickets the special alone decides, exactly. */
function Projection({ map, special, whole }: { map: api.LoDeStreamExposure | null; special: string; whole: boolean }): ReactNode {
  if (!map) return null
  if (special.length !== 5) {
    return <div className="lds-proj muted">Nhập đủ 5 chữ số ĐB để xem nhà cái giữ bao nhiêu trên vé kỳ {map.drawKey}.</div>
  }
  const two = special.slice(-2)
  const three = special.slice(-3)
  const number = map.numbers.find((n) => n.number === two)
  const pays2 = number?.paysIfSpecial ?? 0
  const pays3 = map.triples.find((t) => t.number === three)?.paysIfSpecial ?? 0
  const keep = map.specialCost + map.tripleCost - pays2 - pays3
  return (
    <div className="lds-proj">
      <div className="lds-proj-main">
        <span className="l">Nếu ĐB = <b className="num">{special}</b> · nhà cái giữ (đề, đầu, đuôi, 3 càng)</span>
        <span className={`v num ${keep >= 0 ? 'up' : 'dn'}`}>{signed(keep)}</span>
      </div>
      <div className="lds-proj-lines">
        <span>Đề · đầu · đuôi {two}: trả <b className="num">{money(pays2)}</b> / thu {money(map.specialCost)}</span>
        <span>3 càng {three}: trả <b className="num">{money(pays3)}</b> / thu {money(map.tripleCost)}</span>
        <span>Lô {two}: ít nhất 1 nháy, trả <b className="num">{money(number?.loPaysPerMatch ?? 0)}</b> mỗi nháy</span>
      </div>
      <p className="ld-note">
        {whole
          ? 'Cả bảng do admin đặt: lô, xiên, trượt và đề đầu cũng theo bảng này; con số trên chỉ tính các vé nhìn mỗi ĐB.'
          : 'Lô, xiên, trượt và đề đầu còn tuỳ 26 số máy quay — đặt cả bảng để quyết hết.'}
      </p>
    </div>
  )
}

function NumberMap({ map, byNumber, heat, special, pending, onPick }: {
  map: api.LoDeStreamExposure | null
  byNumber: Map<string, api.LoDeNumberExposure>
  heat: 'de' | 'lo'
  special: string
  pending: string | null
  onPick: (number: string) => void
}): ReactNode {
  const valueOf = (n: api.LoDeNumberExposure | undefined): number => (n ? (heat === 'de' ? n.paysIfSpecial : n.loStaked) : 0)
  const most = Math.max(1, ...(map?.numbers ?? []).map(valueOf))
  const typed = special.length === 5 ? special.slice(-2) : null
  const waiting = pending ? pending.slice(-2) : null
  return (
    <>
      <div className={`lds-grid ${heat}`} aria-label="Lưới 00–99">
        {Array.from({ length: 100 }, (_, i) => {
          const number = String(i).padStart(2, '0')
          const n = byNumber.get(number)
          const value = valueOf(n)
          const k = value / most
          return (
            <button
              key={number}
              type="button"
              className={`lds-cell${value > 0 ? ' hot' : ''}${typed === number ? ' typed' : ''}${waiting === number ? ' waiting' : ''}`}
              style={value > 0 ? { ['--k' as string]: k.toFixed(3) } : undefined}
              title={n ? `${number}: đề trả ${money(n.paysIfSpecial)} nếu ĐB về · đề cược ${money(n.staked)} · lô cược ${money(n.loStaked)}, ${money(n.loPaysPerMatch)}/nháy` : `${number}: không ai đặt`}
              onClick={() => onPick(number)}
            >
              <b className="num">{number}</b>
              {value > 0 ? <small className="num">{short(value)}</small> : null}
              {n && n.staked > 0 ? <i className="de" /> : null}
              {n && n.loStaked > 0 ? <i className="lo" /> : null}
            </button>
          )
        })}
      </div>
      <div className="lds-legend">
        <span><i className="sw" /> {heat === 'de' ? 'Đề · đầu · đuôi trả nếu 2 số cuối ĐB là số đó' : 'Tiền lô 2 số đặt trên số đó'}</span>
        <span><i className="dot de" /> có đề</span>
        <span><i className="dot lo" /> có lô</span>
        <span><i className="sq typed" /> ĐB đang nhập</span>
        <span><i className="sq waiting" /> lệnh chờ</span>
      </div>
    </>
  )
}

function MapSummary({ map }: { map: api.LoDeStreamExposure | null }): ReactNode {
  if (!map) return <div className="ld-empty">Đang tải tiền của kỳ đang bán…</div>
  const paying = map.numbers.filter((n) => n.paysIfSpecial > 0)
  const top = [...map.numbers].sort((a, b) => b.paysIfSpecial - a.paysIfSpecial).slice(0, 5).filter((n) => n.paysIfSpecial > 0)
  return (
    <div className="lds-summary">
      <div className="lds-chips">
        <span className="ld-chip big">{money(map.tickets)} vé · {money(map.cost)}</span>
        <span className="ld-chip big">Đề · đầu · đuôi thu {money(map.specialCost)}</span>
        <span className="ld-chip big ok">{100 - paying.length}/100 đuôi không phải trả đề</span>
      </div>
      {top.length > 0 ? (
        <div className="lds-top">
          <span className="ld-label">Nặng nhất</span>
          {top.map((n) => <span key={n.number} className="lds-topnum"><b className="num">{n.number}</b> {short(n.paysIfSpecial)}</span>)}
        </div>
      ) : null}
      {map.triples.length > 0 ? (
        <div className="lds-top">
          <span className="ld-label">3 càng</span>
          {map.triples.slice(0, 8).map((t) => <span key={t.number} className="lds-topnum"><b className="num">{t.number}</b> {short(t.paysIfSpecial)}</span>)}
        </div>
      ) : null}
      {map.kinds.length > 0 ? (
        <div className="lds-kinds">
          {map.kinds.map((k) => <span key={k.kind} className="ld-chip">{KIND_NAMES[k.kind] ?? `Loại ${k.kind}`} · {money(k.tickets)} vé · {short(k.cost)}</span>)}
        </div>
      ) : <div className="ld-empty small">Kỳ này chưa có vé nào.</div>}
    </div>
  )
}
