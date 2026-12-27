import { useEffect, useState } from 'react'
import type { ReactNode } from 'react'
import * as api from './api'
import {
  Balls, Bars, DayRange, Kpis, LoTo, REGION_NAMES, SheetView, SourcePill, TopPlayers,
  addDays, businessDay, clockOf, dayName, kindRows, money, short, signed, useLoDeBoard,
} from './LoDeParts'
import './lode.css'

// Lô Đề (gid 302) — the state lottery's results (docs/THIET-KE-LO-DE.md §16, §20): never set from here (the owner,
// 2026-10-28). A day's draws region by region in the order they are drawn — the South, the Centre, then the North —, each
// station on sale, closed awaiting the results the two sources agree on, or settled with its special; the sheet of a settled
// draw as the game's result panel shows it, with its lô tô; the draws on sale for the days ahead; and the statistics of a span
// of business days. The art is the client's own (Client/assets/lode, in public/lode).
const GID = 302
const art = (file: string): string => `/lode/${file}`
const MEDALS = [art('rank_1.png'), art('rank_2.png'), art('rank_3.png')]
const PRIZE_ART = ['giai_db.png', 'giai_1.png', 'giai_2.png', 'giai_3.png', 'giai_4.png', 'giai_5.png', 'giai_6.png', 'giai_7.png', 'giai_8.png']
const PRIZE_ALT = ['Đặc biệt', 'Giải nhất', 'Giải nhì', 'Giải ba', 'Giải tư', 'Giải năm', 'Giải sáu', 'Giải bảy', 'Giải tám']
// The order a day's regions are drawn in.
const REGIONS = [3, 2, 1] as const
const STATUS: Record<number, { name: string; cls: string }> = {
  1: { name: 'Đang bán', cls: 'sale' },
  2: { name: 'Chờ kết quả', cls: 'wait' },
  3: { name: 'Đã trả thưởng', cls: 'done' },
}
// The most numbers the money map lists at once; the rest are behind "xem tất cả".
const MAP_ROWS = 12

/** The server's clock as this page counts on it (the board's now, less this browser's), a second at a time: never the browser's own. */
function useServerClock(skew: number): number {
  const [at, setAt] = useState(() => Date.now())
  useEffect(() => {
    const timer = window.setInterval(() => setAt(Date.now()), 1000)
    return () => window.clearInterval(timer)
  }, [])
  return at + skew
}

/** How long until the sale closes: "2 giờ 41", "41 phút 07", "07 giây" — null once it has closed. */
function until(at: string, now: number): string | null {
  const left = Math.floor((Date.parse(at) - now) / 1000)
  if (!Number.isFinite(left) || left <= 0) {
    return null
  }
  const pad = (n: number): string => String(n).padStart(2, '0')
  if (left >= 3600) {
    return `${Math.floor(left / 3600)} giờ ${pad(Math.floor((left % 3600) / 60))}`
  }
  return left >= 60 ? `${Math.floor(left / 60)} phút ${pad(left % 60)}` : `${left} giây`
}

/** A station's draw of a day as the schedule shows it: on sale or awaiting results (live), or settled (recent). */
type DayDraw =
  | { settled: false; draw: api.LoDeLiveDraw }
  | { settled: true; draw: api.LoDeRecentDraw }

export default function LoDeClassic({ onExpired }: { onExpired: () => void }): ReactNode {
  const today = businessDay(Date.now())
  const [from, setFrom] = useState(today)
  const [to, setTo] = useState(today)
  const [shownKey, setShownKey] = useState<string | null>(null)
  const [mapKey, setMapKey] = useState<string | null>(null)
  const { board, skew, error } = useLoDeBoard(GID, from, to, onExpired)
  const now = useServerClock(skew)

  const day = to
  const draws: DayDraw[] = [
    ...(board?.live ?? []).filter((d) => d.day === day).map((draw) => ({ settled: false as const, draw })),
    ...(board?.recent ?? []).filter((r) => r.day === day).map((draw) => ({ settled: true as const, draw })),
  ]
  const upcoming = (board?.live ?? []).filter((d) => d.day > day)
  const upcomingDays = [...new Set(upcoming.map((d) => d.day))].sort()
  const recent = board?.recent ?? []
  const shown = recent.find((r) => `${r.stream}-${r.drawKey}` === shownKey) ?? recent.find((r) => r.day === day) ?? recent[0] ?? null
  // The draws whose tickets the server mapped number by number: the ones still taking money, dearest first.
  const mapped = (board?.live ?? []).filter((d) => d.exposure).sort((a, b) => b.cost - a.cost || a.closesAt.localeCompare(b.closesAt))
  const mapping = mapped.find((d) => `${d.stream}-${d.drawKey}` === mapKey) ?? mapped[0] ?? null
  const regionRows = REGIONS.map((region) => {
    const rows = (board?.streams ?? []).filter((s) => s.region === region)
    return {
      key: String(region),
      name: REGION_NAMES[region],
      draws: rows.reduce((n, r) => n + r.draws, 0),
      tickets: rows.reduce((n, r) => n + r.tickets, 0),
      cost: rows.reduce((n, r) => n + r.cost, 0),
      returned: rows.reduce((n, r) => n + r.returned, 0),
    }
  })

  function oneDay(next: string): void {
    setFrom(next)
    setTo(next)
    setShownKey(null)
  }

  return (
    <div className="ld classic">
      <div className="page-head">
        <div className="ld-brand">
          <img className="ld-logo" src={art('logo.png')} alt="Lô Đề" />
          <div>
            <h1 className="page-title reveal">Lô Đề — xổ số kiến thiết</h1>
            <p className="page-sub reveal d1">
              Kết quả nhà nước ba miền, chỉ lấy khi hai nguồn khớp từng chữ số (hoặc admin xác nhận tay). Trang này chỉ xem và thống
              kê — Lô Đề thường không chỉnh kết quả.
            </p>
          </div>
        </div>
        <div className="page-actions reveal d2">
          <span className="ldc-badge" title="Kết quả nhà nước — không can thiệp">🛡 Không chỉnh kết quả</span>
        </div>
      </div>

      {error ? <div className="card card-pad ld-alert" role="alert">{error}</div> : null}

      <div className="ld-stage reveal d2">
        <div className="ldc-dayhead">
          <button type="button" className="ld-btn ghost sm" onClick={() => oneDay(addDays(day, -1))} aria-label="Ngày trước">‹</button>
          <div className="ldc-day">
            <span className="l">Lịch xổ</span>
            <b>{dayName(day)}</b>
          </div>
          <button type="button" className="ld-btn ghost sm" onClick={() => oneDay(addDays(day, 1))} aria-label="Ngày sau">›</button>
          {day !== today ? <button type="button" className="ld-btn ghost sm" onClick={() => oneDay(today)}>Hôm nay</button> : null}
        </div>
        <div className="ldc-regions">
          {REGIONS.map((region) => {
            const mine = draws.filter((d) => d.draw.region === region)
            const drawing = mine.some((d) => !d.settled && d.draw.status === 2)
            const closes = mine.find((d) => !d.settled)?.draw as api.LoDeLiveDraw | undefined
            // The countdown runs on the server's clock, and only while the stations of this region are still selling.
            const left = closes?.status === 1 ? until(closes.closesAt, now) : null
            return (
              <div key={region} className={`ldc-region r${region}`}>
                <div className="ldc-region-head">
                  <span className="n">{REGION_NAMES[region]}</span>
                  {closes ? <span className="ldc-close num" title="Giờ chốt bán">{clockOf(closes.closesAt)}</span> : null}
                  {left ? <span className="ldc-left num" title="Đếm ngược theo giờ máy chủ">còn {left}</span> : null}
                  {drawing ? <img className="ldc-live" src={art('live.png')} alt="Đang xổ" title="Đã chốt, đang chờ kết quả" /> : null}
                </div>
                {!board ? <div className="ld-empty">…</div> : mine.length === 0 ? <div className="ld-empty small">Không có kỳ.</div> : (
                  <div className="ldc-stations">
                    {mine.map((d) => <Station key={`${d.draw.stream}-${d.draw.drawKey}`} d={d} now={now} on={d.settled && shown?.drawKey === d.draw.drawKey && shown.stream === d.draw.stream} onShow={() => setShownKey(`${d.draw.stream}-${d.draw.drawKey}`)} />)}
                  </div>
                )}
              </div>
            )
          })}
        </div>
      </div>

      <div className="ldc-mid reveal d3">
        <div className="ld-panel ldc-result-panel">
          {shown ? (
            <div className="ld-result">
              <div className="ld-result-title"><img src={art('ket_qua.png')} alt="Kết quả" /></div>
              <div className="ld-result-meta">
                <b>{shown.name ?? shown.stream}</b>
                <span>{dayName(shown.day)} · {REGION_NAMES[shown.region]}</span>
                <SourcePill from={shown.from} />
              </div>
              <div className="ld-result-body">
                <SheetView sheet={shown.sheet} region={shown.region} label={(prize) => <img src={art(PRIZE_ART[prize])} alt={PRIZE_ALT[prize]} />} />
                <LoTo sheet={shown.sheet} />
              </div>
              <div className="ld-result-foot muted-sm">
                {money(shown.tickets)} vé · cược {money(shown.cost)} · trả {money(shown.returned)} · nhà cái <span className={shown.cost - shown.returned >= 0 ? 'up' : 'dn'}>{signed(shown.cost - shown.returned)}</span>
              </div>
            </div>
          ) : <div className="ld-empty">Chưa có kỳ nào đã trả trong khoảng ngày đang xem.</div>}
        </div>

        <div className="ld-panel ldc-upcoming">
          <div className="ld-panel-head"><h2 className="ld-panel-title">📅 Đang mở bán <small>các ngày sau</small></h2></div>
          {upcomingDays.length === 0 ? <div className="ld-empty small">Không có kỳ nào của các ngày sau.</div> : upcomingDays.map((d) => {
            const mine = upcoming.filter((u) => u.day === d)
            return (
              <div key={d} className="ldc-upday">
                <div className="ldc-upday-head"><b>{dayName(d)}</b><span className="muted-sm">{money(mine.reduce((n, u) => n + u.tickets, 0))} vé · {short(mine.reduce((n, u) => n + u.cost, 0))}</span></div>
                <div className="ldc-upday-list">
                  {REGIONS.flatMap((r) => mine.filter((u) => u.region === r)).map((u) => (
                    <span key={`${u.stream}-${u.drawKey}`} className={`ldc-up r${u.region}`} title={`${REGION_NAMES[u.region]} · chốt ${clockOf(u.closesAt)}`}>
                      {u.name ?? u.stream}{u.tickets > 0 ? <b className="num"> · {u.tickets} vé · {short(u.cost)}</b> : null}
                    </span>
                  ))}
                </div>
              </div>
            )
          })}
        </div>
      </div>

      <NumberMoney draws={mapped} picked={mapping} onPick={setMapKey} />

      <div className="ld-stats reveal d4">
        <div className="ld-stats-head">
          <h2 className="ld-stats-text">THỐNG KÊ</h2>
          <DayRange from={from} to={to} today={today} onChange={(f, t) => { setFrom(f); setTo(t); setShownKey(null) }} />
        </div>
        {board ? (
          <>
            <Kpis totals={board.totals} />
            <div className="ld-grid2">
              <div className="card card-pad">
                <div className="card-head"><h3>Theo miền</h3><span className="sub">kỳ đã trả</span></div>
                <Bars rows={regionRows} />
              </div>
              <div className="card card-pad">
                <div className="card-head"><h3>Theo loại cược</h3><span className="sub">nhà cái lời (+) / lỗ (−)</span></div>
                <Bars rows={kindRows(board.kinds)} />
              </div>
            </div>
            <div className="card card-pad">
              <div className="card-head"><h3>Theo đài</h3><span className="sub">{money(board.streams.length)} đài có kỳ đã trả</span></div>
              <Bars rows={board.streams.map((s) => ({ key: s.stream, name: <><span className={`ldc-dot r${s.region}`} />{s.name ?? s.stream}</>, draws: s.draws, tickets: s.tickets, cost: s.cost, returned: s.returned }))} />
            </div>
            <div className="card card-pad">
              <div className="card-head"><h3>Người chơi thắng / thua nhiều nhất</h3><span className="sub">{money(board.players.length)} người</span></div>
              <TopPlayers players={board.players} medals={MEDALS} />
            </div>
            <div className="card card-pad">
              <div className="card-head"><h3>Kỳ đã trả gần nhất</h3><span className="sub">bấm một dòng để xem bảng giải</span></div>
              {recent.length === 0 ? <div className="ld-empty">Chưa có.</div> : (
                <div className="table-wrap">
                  <table className="tbl compact">
                    <thead><tr><th>Ngày</th><th>Đài</th><th>ĐB</th><th>Kết quả từ</th><th className="num">Vé</th><th className="num">Tiền cược</th><th className="num">Tiền trả</th><th className="num">Nhà cái</th></tr></thead>
                    <tbody>
                      {recent.map((r) => (
                        <tr key={`${r.stream}-${r.drawKey}`} className={`ldc-row${shown === r ? ' on' : ''}`} onClick={() => setShownKey(`${r.stream}-${r.drawKey}`)}>
                          <td className="num">{r.day.split('-').reverse().join('/')}</td>
                          <td><span className={`ldc-dot r${r.region}`} />{r.name ?? r.stream}</td>
                          <td><b className="num ldc-sp">{r.special ?? '—'}</b></td>
                          <td><SourcePill from={r.from} /></td>
                          <td className="num">{money(r.tickets)}</td>
                          <td className="num">{money(r.cost)}</td>
                          <td className="num">{money(r.returned)}</td>
                          <td className={`num ${r.cost - r.returned >= 0 ? 'pnl-up' : 'pnl-dn'}`}>{signed(r.cost - r.returned)}</td>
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
    </div>
  )
}

/**
 * The money riding on each number of a draw that is still taking tickets (V852, mapped by Games.LoDe.Exposure): what the đề, đầu and
 * đuôi tickets staked on it and what they get back if the special prize ends in it — the house keeps their whole cost less that —, and
 * what the Lô 2 số tickets staked on it and get back for each time it comes up. The numbers no ticket is on are left out; the dearest
 * for the house come first. Read only: Lô Đề's results are the state's.
 */
function NumberMoney({
  draws,
  picked,
  onPick,
}: {
  draws: ReadonlyArray<api.LoDeLiveDraw>
  picked: api.LoDeLiveDraw | null
  onPick: (key: string) => void
}): ReactNode {
  const [all, setAll] = useState(false)
  const exposure = picked?.exposure
  const rows = [...(exposure?.numbers ?? [])].sort(
    (a, b) => b.paysIfSpecial - a.paysIfSpecial || b.loPaysPerMatch - a.loPaysPerMatch || a.number.localeCompare(b.number),
  )
  const some = all ? rows : rows.slice(0, MAP_ROWS)

  return (
    <div className="ldc-money reveal d3">
      <div className="ld-panel-head">
        <h2 className="ld-panel-title">🎯 Tiền theo từng con số <small>kỳ chưa xổ</small></h2>
        {draws.length > 1 ? (
          <div className="ldc-money-pick">
            {draws.map((d) => {
              const key = `${d.stream}-${d.drawKey}`
              return (
                <button
                  key={key}
                  type="button"
                  className={`ld-btn ghost sm${d === picked ? ' on' : ''}`}
                  aria-pressed={d === picked}
                  onClick={() => onPick(key)}
                >
                  <span className={`ldc-dot r${d.region}`} />{d.name ?? d.stream} <b className="num">{money(d.tickets)} vé</b>
                </button>
              )
            })}
          </div>
        ) : null}
      </div>
      {!picked || !exposure ? (
        <div className="ld-empty small">Chưa kỳ nào chưa xổ có vé.</div>
      ) : (
        <div className="card card-pad">
          <div className="ldc-money-head">
            <b>{picked.name ?? picked.stream}</b>
            <span className="muted-sm">{dayName(picked.day)} · {REGION_NAMES[picked.region]} · {STATUS[picked.status]?.name ?? ''}</span>
            <span className="muted-sm num">
              {money(exposure.tickets)} vé · cược {money(exposure.cost)} · đề/đầu/đuôi {money(exposure.specialCost)} · 3 càng {money(exposure.tripleCost)}
            </span>
            {exposure.partial ? <span className="ldc-cut" title="Kỳ quá nhiều vé: chỉ tính phần tiền lớn nhất">⚠ đang cắt</span> : null}
          </div>
          {rows.length === 0 ? <div className="ld-empty small">Vé của kỳ này không đặt vào con số nào của bảng đề.</div> : (
            <div className="table-wrap">
              <table className="tbl compact">
                <thead>
                  <tr>
                    <th>Số</th>
                    <th className="num">Đề · đầu · đuôi đặt</th>
                    <th className="num">Trả nếu về</th>
                    <th className="num">Nhà cái</th>
                    <th className="num">Lô 2 số đặt</th>
                    <th className="num">Trả mỗi nháy</th>
                  </tr>
                </thead>
                <tbody>
                  {some.map((row) => {
                    const house = exposure.specialCost - row.paysIfSpecial
                    return (
                      <tr key={row.number}>
                        <td><b className="num ldc-sp">{row.number}</b></td>
                        <td className="num">{money(row.staked)}</td>
                        <td className="num">{money(row.paysIfSpecial)}</td>
                        <td className={`num ${house >= 0 ? 'pnl-up' : 'pnl-dn'}`}>{signed(house)}</td>
                        <td className="num">{money(row.loStaked)}</td>
                        <td className="num">{money(row.loPaysPerMatch)}</td>
                      </tr>
                    )
                  })}
                </tbody>
              </table>
            </div>
          )}
          {rows.length > MAP_ROWS ? (
            <button type="button" className="ld-btn ghost sm" onClick={() => setAll((on) => !on)}>
              {all ? 'Thu gọn' : `Xem tất cả ${rows.length} số`}
            </button>
          ) : null}
          {exposure.triples.length > 0 ? (
            <div className="ldc-triples">
              <span className="muted-sm">3 càng:</span>
              {exposure.triples.slice(0, 5).map((t) => (
                <span key={t.number} className="ldc-triple">
                  <b className="num">{t.number}</b>
                  <span className="num">đặt {money(t.staked)} · trả {money(t.paysIfSpecial)}</span>
                </span>
              ))}
            </div>
          ) : null}
        </div>
      )}
    </div>
  )
}

function Station({ d, now, on, onShow }: { d: DayDraw; now: number; on: boolean; onShow: () => void }): ReactNode {
  if (!d.settled) {
    const s = STATUS[d.draw.status] ?? STATUS[1]
    const left = d.draw.status === 1 ? until(d.draw.closesAt, now) : null
    return (
      <div className={`ldc-station ${s.cls}`}>
        <div className="ldc-st-head"><b>{d.draw.name ?? d.draw.stream}</b><span className={`ldc-status ${s.cls}`}>{s.name}</span></div>
        <div className="ldc-st-special"><Balls digits="" length={d.draw.region === 1 ? 5 : 6} size="sm" /></div>
        <div className="ldc-st-foot num">
          {money(d.draw.tickets)} vé · {short(d.draw.cost)} · chốt {clockOf(d.draw.closesAt)}
          {left ? <b className="ldc-left">còn {left}</b> : null}
        </div>
      </div>
    )
  }
  const net = d.draw.cost - d.draw.returned
  return (
    <button type="button" className={`ldc-station done${on ? ' on' : ''}`} onClick={onShow} aria-pressed={on}>
      <span className="ldc-st-head"><b>{d.draw.name ?? d.draw.stream}</b><span className="ldc-status done">{STATUS[3].name}</span></span>
      <span className="ldc-st-special"><Balls digits={d.draw.special ?? ''} size="sm" hot /></span>
      <span className="ldc-st-foot num">{money(d.draw.tickets)} vé · {short(d.draw.cost)} · <span className={net >= 0 ? 'up' : 'dn'}>{signed(net)}</span> <SourcePill from={d.draw.from} /></span>
    </button>
  )
}
