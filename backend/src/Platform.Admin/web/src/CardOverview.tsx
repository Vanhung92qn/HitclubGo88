import { useEffect, useState } from 'react'
import type { ReactNode } from 'react'
import { Icon } from './icons'
import * as api from './api'
import type { CardGameGlance, CardOverview as Overview } from './api'
import { ago, clock, gameName, money, signed } from './cardGames'

const REFRESH_MS = 5000

// A round that plays this long is worth a look: a staged round held for a person lasts up to half an hour and some minutes.
const LONG_ROUND_MS = 45 * 60 * 1000

function sum(games: CardGameGlance[], pick: (g: CardGameGlance) => number): number {
  return games.reduce((total, g) => total + pick(g), 0)
}

// What the page says needs a look, game by game: rounds an operator must end, a round in play for long, a switch closed, no bots.
function warnings(overview: Overview): string[] {
  const out: string[] = []
  for (const g of overview.games) {
    const name = gameName(g.gameId)
    if (g.quarantined > 0) {
      out.push(`${name}: ${g.quarantined} ván bị cách ly đang chờ người vận hành xử (mục Vận hành).`)
    }
    if (g.oldestInPlaySince && new Date(overview.at).getTime() - new Date(g.oldestInPlaySince).getTime() > LONG_ROUND_MS) {
      out.push(`${name}: có ván đang chơi đã ${ago(g.oldestInPlaySince, overview.at)} (bắt đầu ${clock(g.oldestInPlaySince)}).`)
    }
    if (!g.open) {
      out.push(`${name}: công tắc game đang ĐÓNG — không chia ván mới.`)
    }
    if (g.voided > 0) {
      out.push(`${name}: ${g.voided} ván bị huỷ-hoàn từ 00:00 hôm nay.`)
    }
  }
  return out
}

export default function CardOverview({ onExpired }: { onExpired: () => void }): ReactNode {
  const [page, setPage] = useState<Overview | null>(null)
  const [error, setError] = useState('')
  const [said, setSaid] = useState('')

  function flip(g: CardGameGlance): void {
    const open = !g.open
    const note = window.prompt(
      open
        ? `MỞ ${gameName(g.gameId)}? Các bàn lại chia ván mới.\n\nGhi chú (không bắt buộc):`
        : `ĐÓNG ${gameName(g.gameId)}? Các bàn thôi chia ván mới; ván đang chơi vẫn chơi tới cùng, không ván nào bị huỷ.\n\nGhi chú (không bắt buộc):`,
      '',
    )
    if (note === null) {
      return
    }
    api.setCardGameSwitch(g.gameId, open, note).then((r) => {
      if (r.ok) {
        setSaid(`${gameName(g.gameId)}: ${r.value === 'opened' ? 'đã mở' : r.value === 'closed' ? 'đã đóng' : 'không đổi'}. Trang cập nhật trong vài giây.`)
      } else if (r.status === 401) {
        onExpired()
      } else {
        setSaid(
          r.status === 409
            ? `${gameName(g.gameId)}: không mở được — không máy chủ bàn nào đang phục vụ.`
            : r.error === api.STEP_UP_REQUIRED
              ? api.STEP_UP_WORDS
              : r.status === 403
              ? 'Cần quyền superadmin để mở/đóng game.'
              : `${gameName(g.gameId)}: không đổi được công tắc (${r.error}).`,
        )
      }
    })
  }

  useEffect(() => {
    let alive = true
    function load(): void {
      api.getCardOverview().then((r) => {
        if (!alive) {
          return
        }
        if (r.ok) {
          setPage(r.value)
          setError('')
        } else if (r.status === 401) {
          onExpired()
        } else {
          setError('Không tải được tổng quan game bài.')
        }
      })
    }
    load()
    const timer = setInterval(load, REFRESH_MS)
    return () => {
      alive = false
      clearInterval(timer)
    }
  }, [onExpired])

  const games = page?.games ?? []
  const housePaid = sum(games, (g) => g.housePaid)
  const kpis: ReadonlyArray<{ icon: string; tone: string; label: string; value: string; foot: string }> = [
    { icon: 'grid', tone: '', label: 'Bàn đang mở', value: money(sum(games, (g) => g.tables)), foot: `${money(sum(games, (g) => g.inPlay))} bàn đang có ván` },
    { icon: 'users', tone: 'ok', label: 'Đang ngồi', value: `${money(sum(games, (g) => g.peopleSeated))} người`, foot: `${money(sum(games, (g) => g.botsSeated))} bot` },
    { icon: 'play', tone: 'warn', label: 'Ván hôm nay', value: money(sum(games, (g) => g.settled)), foot: `${money(sum(games, (g) => g.withPeople))} ván có người` },
    { icon: 'coins', tone: 'dn', label: 'Phế hôm nay', value: money(sum(games, (g) => g.rake)), foot: `người ${signed(sum(games, (g) => g.peopleNet))} · bot ${signed(sum(games, (g) => g.botNet))}${housePaid > 0 ? ` · nhà trả ${money(housePaid)}` : ''}` },
  ]
  const look = page ? warnings(page) : []

  return (
    <>
      <div className="page-head">
        <div>
          <h1 className="page-title reveal">Game bài · Tổng quan</h1>
          <p className="page-sub reveal d1">
            Bảy game bài theo bàn. "Hôm nay" tính từ 00:00 giờ Việt Nam{page ? ` (${clock(page.since)})` : ''}: các ván đã kết thúc, phế và
            số ròng của người và bot (số của sổ cái). Tự làm mới mỗi 5 giây.
          </p>
        </div>
        <div className="page-actions reveal d2">
          {page ? <span className="live"><span className="live-dot" />Đọc lúc {clock(page.at)}</span> : null}
        </div>
      </div>

      {error ? (
        <div className="card card-pad reveal" style={{ color: 'var(--danger)', marginBottom: '1rem' }} role="alert">{error}</div>
      ) : null}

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

      {said ? (
        <div className="card card-pad reveal" style={{ marginBottom: '1rem' }} role="status">
          {said} <button type="button" className="btn sm" onClick={() => setSaid('')}>OK</button>
        </div>
      ) : null}

      {look.length > 0 ? (
        <div className="card card-pad reveal" style={{ marginBottom: '1rem', borderColor: 'var(--warning)' }} role="status">
          <div className="t-h" style={{ marginBottom: '.35rem' }}>Cần xem</div>
          {look.map((line) => (
            <div key={line} className="muted-sm">• {line}</div>
          ))}
        </div>
      ) : null}

      <div className="table-wrap reveal d2">
        <table className="tbl">
          <thead>
            <tr>
              <th>Game</th>
              <th>Công tắc</th>
              <th>Bot</th>
              <th style={{ textAlign: 'right' }}>Bàn mở</th>
              <th style={{ textAlign: 'right' }}>Đang có ván</th>
              <th style={{ textAlign: 'right' }}>Người / bot ngồi</th>
              <th style={{ textAlign: 'right' }}>Ván hôm nay</th>
              <th style={{ textAlign: 'right' }}>Có người</th>
              <th style={{ textAlign: 'right' }}>Huỷ · cách ly</th>
              <th style={{ textAlign: 'right' }}>Phế (dàn sẵn)</th>
              <th style={{ textAlign: 'right' }}>Nhà trả (dàn sẵn)</th>
              <th style={{ textAlign: 'right' }}>Người ròng</th>
              <th style={{ textAlign: 'right' }}>Bot ròng</th>
            </tr>
          </thead>
          <tbody>
            {games.map((g) => (
              <tr key={g.gameId}>
                <td>
                  <div className="nm">{gameName(g.gameId)}</div>
                  <div className="id">#{g.gameId}{g.oldestInPlaySince && page ? ` · ván lâu nhất ${ago(g.oldestInPlaySince, page.at)}` : ''}</div>
                </td>
                <td>
                  <span className={`pill ${g.open ? 'ok' : 'fail'}`}>{g.open ? 'Mở' : 'Đóng'}</span>{' '}
                  <button type="button" className="btn sm" onClick={() => flip(g)}>{g.open ? 'Đóng game' : 'Mở game'}</button>
                </td>
                <td>
                  {g.botsOn === null ? <span className="muted-sm">chưa có bot</span> : <span className={`pill ${g.botsOn ? 'ok' : 'wait'}`}>{g.botsOn ? 'Bật' : 'Tắt'}</span>}
                </td>
                <td style={{ textAlign: 'right' }} className="num">{money(g.tables)}</td>
                <td style={{ textAlign: 'right' }} className="num">{money(g.inPlay)}</td>
                <td style={{ textAlign: 'right' }} className="num">{money(g.peopleSeated)} / {money(g.botsSeated)}</td>
                <td style={{ textAlign: 'right' }} className="num">{money(g.settled)}</td>
                <td style={{ textAlign: 'right' }} className="num">{money(g.withPeople)}{g.people > 0 ? ` · ${g.people} người` : ''}</td>
                <td style={{ textAlign: 'right' }} className="num">{money(g.voided)} · {money(g.quarantined)}</td>
                <td style={{ textAlign: 'right' }} className="num">{money(g.rake)} ({money(g.stagedRake)})</td>
                <td style={{ textAlign: 'right' }} className="num">{money(g.housePaid)} ({money(g.stagedHousePaid)})</td>
                <td style={{ textAlign: 'right' }} className="num">{signed(g.peopleNet)}</td>
                <td style={{ textAlign: 'right' }} className="num">{signed(g.botNet)}</td>
              </tr>
            ))}
            {!page && !error ? <tr><td colSpan={13} className="tbl-empty">Đang tải…</td></tr> : null}
          </tbody>
        </table>
      </div>
      <p className="page-sub" style={{ marginTop: '.75rem' }}>
        "Phế (dàn sẵn)": phế của mọi ván đã quyết toán hôm nay, trong ngoặc phần của ván chỉ có bot (tiền đi từ ví bot sang nhà cái). "Nhà
        trả (dàn sẵn)": tiền nhà cái trả vào ván (Cào Rùa: thưởng J♥ Q♥ K♥, đã nằm trong ròng của ghế nhận; mọi game khác là 0), trong ngoặc
        phần của ván chỉ có bot. "Người ròng" / "Bot ròng": tổng tiền thắng thua sau phế của người và của bot ở các ván có người. Các ván có
        người khép: người ròng + bot ròng + phế ngoài ngoặc trừ phế trong ngoặc = nhà trả ngoài ngoặc trừ nhà trả trong ngoặc. Bàn và ván
        đang chơi xem chi tiết ở trang "Bàn &amp; ván dở".
      </p>
    </>
  )
}
