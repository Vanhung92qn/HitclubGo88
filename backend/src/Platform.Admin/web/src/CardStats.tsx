import { Fragment, useEffect, useState } from 'react'
import type { ReactNode } from 'react'
import { Icon } from './icons'
import * as api from './api'
import type { CardDayStat, CardRange, CardStats as Stats } from './api'
import CardRangePicker from './CardRangePicker'
import { gameName, money, signed } from './cardGames'

type Totals = Omit<CardDayStat, 'day' | 'gameId'>

const ZERO: Totals = {
  settled: 0,
  withPeople: 0,
  voided: 0,
  rake: 0,
  stagedRake: 0,
  peopleNet: 0,
  botNet: 0,
  people: 0,
  seats: 0,
  averageSeconds: 0,
  personTurns: 0,
  personMachineTurns: 0,
  housePaid: 0,
  stagedHousePaid: 0,
}

// Adds rows up. `people` is per day and game, so a sum counts a person once per day and game: the page calls it that.
// The average length is weighted by the settled rounds.
function total(rows: readonly CardDayStat[]): Totals {
  const sum = rows.reduce<Totals>(
    (t, r) => ({
      settled: t.settled + r.settled,
      withPeople: t.withPeople + r.withPeople,
      voided: t.voided + r.voided,
      rake: t.rake + r.rake,
      stagedRake: t.stagedRake + r.stagedRake,
      peopleNet: t.peopleNet + r.peopleNet,
      botNet: t.botNet + r.botNet,
      people: t.people + r.people,
      seats: t.seats + r.seats,
      averageSeconds: t.averageSeconds + r.averageSeconds * r.settled,
      personTurns: t.personTurns + r.personTurns,
      personMachineTurns: t.personMachineTurns + r.personMachineTurns,
      housePaid: t.housePaid + r.housePaid,
      stagedHousePaid: t.stagedHousePaid + r.stagedHousePaid,
    }),
    ZERO,
  )
  return { ...sum, averageSeconds: sum.settled > 0 ? Math.round(sum.averageSeconds / sum.settled) : 0 }
}

function seconds(n: number): string {
  return n >= 60 ? `${Math.floor(n / 60)} phút ${n % 60} giây` : `${n} giây`
}

function share(part: number, whole: number): string {
  return whole > 0 ? `${((100 * part) / whole).toLocaleString('vi-VN', { maximumFractionDigits: 1 })}%` : '—'
}

function day(d: string): string {
  const [y, m, dd] = d.split('-')
  return `${dd}/${m}/${y}`
}

function Cells({ t }: { t: Totals }): ReactNode {
  return (
    <>
      <td style={{ textAlign: 'right' }} className="num">{money(t.settled)}</td>
      <td style={{ textAlign: 'right' }} className="num">{money(t.withPeople)}</td>
      <td style={{ textAlign: 'right' }} className="num">{money(t.voided)}</td>
      <td style={{ textAlign: 'right' }} className="num">{money(t.rake)}</td>
      <td style={{ textAlign: 'right' }} className="num">{money(t.stagedRake)}</td>
      <td style={{ textAlign: 'right' }} className="num">{money(t.housePaid)} ({money(t.stagedHousePaid)})</td>
      <td style={{ textAlign: 'right', color: t.peopleNet > 0 ? 'var(--success)' : t.peopleNet < 0 ? 'var(--danger)' : undefined }} className="num">{signed(t.peopleNet)}</td>
      <td style={{ textAlign: 'right' }} className="num">{signed(t.botNet)}</td>
      <td style={{ textAlign: 'right' }} className="num">{money(t.people)}</td>
      <td style={{ textAlign: 'right' }} className="num">{t.settled > 0 ? (t.seats / t.settled).toLocaleString('vi-VN', { maximumFractionDigits: 1 }) : '—'}</td>
      <td style={{ textAlign: 'right' }} className="num">{t.settled > 0 ? seconds(t.averageSeconds) : '—'}</td>
      <td style={{ textAlign: 'right' }} className="num">{share(t.personMachineTurns, t.personTurns)}</td>
    </>
  )
}

const HEAD = (
  <>
    <th style={{ textAlign: 'right' }}>Ván xong</th>
    <th style={{ textAlign: 'right' }}>Có người</th>
    <th style={{ textAlign: 'right' }}>Huỷ</th>
    <th style={{ textAlign: 'right' }}>Phế</th>
    <th style={{ textAlign: 'right' }}>Phế dàn sẵn</th>
    <th style={{ textAlign: 'right' }}>Nhà trả (dàn sẵn)</th>
    <th style={{ textAlign: 'right' }}>Người ròng</th>
    <th style={{ textAlign: 'right' }}>Bot ròng</th>
    <th style={{ textAlign: 'right' }}>Lượt người</th>
    <th style={{ textAlign: 'right' }}>Ghế / ván</th>
    <th style={{ textAlign: 'right' }}>Ván dài TB</th>
    <th style={{ textAlign: 'right' }}>Máy đánh hộ</th>
  </>
)

export default function CardStats({ onExpired }: { onExpired: () => void }): ReactNode {
  const [range, setRange] = useState<CardRange>({})
  const [page, setPage] = useState<Stats | null>(null)
  const [error, setError] = useState('')
  const [loading, setLoading] = useState(false)
  const [open, setOpen] = useState<ReadonlySet<string>>(new Set())

  useEffect(() => {
    let alive = true
    setLoading(true)
    api.getCardStats(range).then((r) => {
      if (!alive) {
        return
      }
      setLoading(false)
      if (r.ok) {
        setPage(r.value)
        setError('')
      } else if (r.status === 401) {
        onExpired()
      } else {
        setError(r.status === 400 ? 'Khoảng ngày không hợp lệ: chỉ xem được 30 ngày gần nhất, "Đến" không trước "Từ".' : 'Không tải được thống kê.')
      }
    })
    return () => {
      alive = false
    }
  }, [range, onExpired])

  const rows = page?.days ?? []
  const all = total(rows)
  const days = [...new Set(rows.map((r) => r.day))].sort().reverse()
  const games = [...new Set(rows.map((r) => r.gameId))].sort((a, b) => a - b)
  const kpis: ReadonlyArray<{ icon: string; tone: string; label: string; value: string; foot: string }> = [
    { icon: 'play', tone: '', label: 'Ván xong', value: money(all.settled), foot: `${money(all.withPeople)} ván có người · ${money(all.voided)} huỷ` },
    { icon: 'coins', tone: 'ok', label: 'Phế', value: money(all.rake), foot: `${money(all.stagedRake)} từ ván dàn sẵn (chỉ bot)` },
    { icon: 'users', tone: 'warn', label: 'Người ròng', value: signed(all.peopleNet), foot: `bot ròng ở ván có người ${signed(all.botNet)}${all.housePaid > 0 ? ` · nhà trả ${money(all.housePaid)}` : ''}` },
    { icon: 'bot', tone: 'dn', label: 'Máy đánh hộ người', value: share(all.personMachineTurns, all.personTurns), foot: `${money(all.personMachineTurns)} / ${money(all.personTurns)} lượt` },
  ]

  function toggle(key: string): void {
    setOpen((was) => {
      const next = new Set(was)
      if (next.has(key)) {
        next.delete(key)
      } else {
        next.add(key)
      }
      return next
    })
  }

  return (
    <>
      <div className="page-head">
        <div>
          <h1 className="page-title reveal">Game bài · Thống kê</h1>
          <p className="page-sub reveal d1">
            Theo ngày (giờ Việt Nam; một ván tính vào ngày nó kết thúc), theo game và theo mức cược. Số tiền là số đã ghi sổ cái lúc quyết
            toán.{page ? ` Đang xem ${day(page.from)} – ${day(page.to)}.` : ''}
          </p>
        </div>
        <div className="page-actions reveal d2">{loading ? <span className="muted-sm">Đang tải…</span> : null}</div>
      </div>

      <CardRangePicker value={range} onChange={setRange} />

      {error ? <div className="card card-pad reveal" style={{ color: 'var(--danger)', marginBottom: '1rem' }} role="alert">{error}</div> : null}

      <div className="grid kpis" style={{ marginBottom: '1rem' }}>
        {kpis.map((kpi, i) => (
          <div key={kpi.label} className={`card hover card-pad reveal d${i + 1}`}>
            <div className="kpi-top">
              <div className={`kpi-ic${kpi.tone ? ` ${kpi.tone}` : ''}`}>
                <Icon name={kpi.icon} />
              </div>
              <div className="kpi-label">{kpi.label}</div>
            </div>
            <div className="kpi-value">{page ? kpi.value : '…'}</div>
            <div className="kpi-foot">{page ? kpi.foot : ''}</div>
          </div>
        ))}
      </div>

      <div className="t-h reveal" style={{ margin: '.5rem 0' }}>Theo game</div>
      <div className="table-wrap reveal d1" style={{ marginBottom: '1.25rem' }}>
        <table className="tbl">
          <thead>
            <tr>
              <th>Game</th>
              {HEAD}
            </tr>
          </thead>
          <tbody>
            {games.map((g) => (
              <tr key={g}>
                <td className="nm">{gameName(g)}</td>
                <Cells t={total(rows.filter((r) => r.gameId === g))} />
              </tr>
            ))}
            {page && games.length === 0 ? <tr><td colSpan={13} className="tbl-empty">Không có ván nào kết thúc trong khoảng này.</td></tr> : null}
          </tbody>
        </table>
      </div>

      <div className="t-h reveal" style={{ margin: '.5rem 0' }}>Theo ngày</div>
      <div className="table-wrap reveal d2" style={{ marginBottom: '1.25rem' }}>
        <table className="tbl">
          <thead>
            <tr>
              <th>Ngày</th>
              {HEAD}
            </tr>
          </thead>
          <tbody>
            {days.map((d) => {
              const of = rows.filter((r) => r.day === d)
              return (
                <Fragment key={d}>
                  <tr onClick={() => toggle(d)} style={{ cursor: 'pointer' }} aria-expanded={open.has(d)}>
                    <td className="nm">{open.has(d) ? '▾' : '▸'} {day(d)}</td>
                    <Cells t={total(of)} />
                  </tr>
                  {open.has(d)
                    ? of.map((r) => (
                        <tr key={`${d}-${r.gameId}`} style={{ background: 'var(--surface-2)' }}>
                          <td className="muted-sm" style={{ paddingLeft: '1.5rem' }}>{gameName(r.gameId)}</td>
                          <Cells t={r} />
                        </tr>
                      ))
                    : null}
                </Fragment>
              )
            })}
          </tbody>
        </table>
      </div>

      <div className="t-h reveal" style={{ margin: '.5rem 0' }}>Theo mức cược</div>
      <div className="table-wrap reveal d3">
        <table className="tbl">
          <thead>
            <tr>
              <th>Game</th>
              <th style={{ textAlign: 'right' }}>Mức cược</th>
              <th style={{ textAlign: 'right' }}>Ván xong</th>
              <th style={{ textAlign: 'right' }}>Có người</th>
              <th style={{ textAlign: 'right' }}>Phế</th>
              <th style={{ textAlign: 'right' }}>Nhà trả</th>
              <th style={{ textAlign: 'right' }}>Người ròng</th>
              <th style={{ textAlign: 'right' }}>Bot ròng</th>
              <th style={{ textAlign: 'right' }}>Người chơi</th>
            </tr>
          </thead>
          <tbody>
            {(page?.stakes ?? []).map((s) => (
              <tr key={`${s.gameId}-${s.stake}`}>
                <td>{gameName(s.gameId)}</td>
                <td style={{ textAlign: 'right' }} className="num">{money(s.stake)}</td>
                <td style={{ textAlign: 'right' }} className="num">{money(s.settled)}</td>
                <td style={{ textAlign: 'right' }} className="num">{money(s.withPeople)}</td>
                <td style={{ textAlign: 'right' }} className="num">{money(s.rake)}</td>
                <td style={{ textAlign: 'right' }} className="num">{money(s.housePaid)}</td>
                <td style={{ textAlign: 'right', color: s.peopleNet > 0 ? 'var(--success)' : s.peopleNet < 0 ? 'var(--danger)' : undefined }} className="num">{signed(s.peopleNet)}</td>
                <td style={{ textAlign: 'right' }} className="num">{signed(s.botNet)}</td>
                <td style={{ textAlign: 'right' }} className="num">{money(s.people)}</td>
              </tr>
            ))}
          </tbody>
        </table>
      </div>
      <p className="page-sub" style={{ marginTop: '.75rem' }}>
        "Phế dàn sẵn": phế của ván chỉ có bot (tiền đi từ ví bot sang nhà cái). "Nhà trả (dàn sẵn)": tiền nhà cái trả vào ván (Cào Rùa:
        thưởng J♥ Q♥ K♥, đã nằm trong ròng của ghế nhận; mọi game khác là 0), trong ngoặc phần của ván chỉ có bot. "Người ròng" / "Bot ròng":
        thắng thua sau phế của người, và của bot ở các ván có người; ở các ván có người, người ròng + bot ròng + phế (trừ phế dàn sẵn) = nhà
        trả (trừ phần dàn sẵn). "Lượt người": số người khác nhau mỗi ngày mỗi game, cộng lại — một người chơi ba ngày được đếm ba
        lần (danh sách từng người ở trang "Người chơi"). "Máy đánh hộ": phần lượt của người mà server đánh thay vì hết giờ.
      </p>
    </>
  )
}
