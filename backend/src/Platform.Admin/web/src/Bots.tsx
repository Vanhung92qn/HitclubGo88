// The page "Bot & bàn ảo" (docs/THIET-KE-QUAN-LY-BOT.md §10): every game's bots in one place — how many show now and over the day,
// the stock (crowd names, wallet bots, Tài Xỉu's crowd), the knobs of each game, and the log. One draft across the tabs; a save is a
// new version of the settings, every game host applies it 90 s later, at the same instant.
import { useCallback, useEffect, useMemo, useRef, useState } from 'react'
import type { PointerEvent as ReactPointerEvent, ReactNode } from 'react'
import * as api from './api'
import type { BotGame, BotPreview, BotsPage as Page } from './api'
import { gameNameOf } from './gameNames'
import './bots.css'

const NAMES: Record<number, string> = {
  9: 'Xóc Đĩa thường', 12: 'Bầu Cua thường', 14: 'Xóc Đĩa Tứ Linh', 16: 'Bầu Cua Lộc Thú', 302: 'Lô Đề', 303: 'Lô Đề Nhanh',
  305: 'Tài Xỉu Live', 306: 'Xóc Đĩa Live', 313: 'Volta', 320: 'Rồng Hổ Live', 321: 'Xóc Đĩa Techplay', 322: 'Sicbo Live', 323: 'Bầu Cua Live',
  324: 'Baccarat Live', 325: 'Volta S', 327: 'Tài Xỉu Jackpot', 328: 'Baccarat Long Bảo', 329: 'Xóc Đĩa Jackpot', 400: 'Bắn Cá', 404: 'Xèng', 407: 'Sicbo', 415: 'Keno',
  420: 'Baccarat Kim Tài', 422: 'Xì Hoàng Gia', 427: 'Roulette 3D', 435: 'Roulette C5', 501: 'Sun Rồng', 506: 'Aviator', 507: 'Rồng Hổ', 508: 'Kỳ Lân',
  601: 'Bát Môn', 602: 'Tam Hoa', 2009: 'Xóc Đĩa (đời B)', 2012: 'Bầu Cua (đời B)', 2100: 'Tài Xỉu MD5', 2303: 'Lô Đề Siêu Tốc', 2305: 'Tài Xỉu Live (đời B)',
  2306: 'Xóc Đĩa Live (đời B)', 2415: 'Keno (đời B)', 2506: 'Aviator (đời B)', 607: 'Đào Vàng', 609: 'Number Game', 610: 'Hắc Hồng', 611: 'Cò Quay Nga',
  612: 'Long Tu',
  // The games whose row is their ranking's virtual people alone (V995, V847): no seat, no guest. The card games' has their bots' chat too (V1132).
  6: 'Poker', 100: 'Tài Xỉu', 199: 'Mini Poker', 206: 'Trên Dưới', 603: 'Catte', 604: 'Cào Rùa', 608: 'Plinko', 2001: 'Tiến Lên Đếm Lá',
  2002: 'Sâm Lốc', 2004: 'Mậu Binh', 2005: 'Liêng', 2007: 'Xì Tố', 2008: 'Phỏm', 2202: 'Kim Cương', 3001: 'Tiến Lên Miền Nam', 3012: 'Bầu Cua Bonus',
}

// 2100 (Tài Xỉu MD5's virtual table, V771), 601 (Bát Môn's, V985) and 602 (Tam Hoa's, V1130) read their knobs as the live pages do (LiveBotKnobs): lines
// an hour in steps of 60.
const LIVE = new Set([305, 306, 313, 320, 321, 322, 323, 324, 325, 327, 328, 329, 435, 601, 602, 2100, 2305, 2306])
// The games whose guests chat by LiveBotKnobs.LinesPerMinute: the live pages, Aviator Classic (V990), Siêu Tốc MD5 (V845), Number Game (V901),
// Hắc Hồng (V921), Cò Quay Nga (V931), Long Tu (V942) and Keno (V1126).
const BY_THE_MINUTE = new Set([...LIVE, 609, 610, 611, 612, 2303, 2415, 2506])
// The card tables: their bots sit there with coins (the page "Bot game bài"), and their lines an hour are ONE table's, one with a person at it (CardBotTalk).
const CARD_TABLES = new Set([6, 603, 604, 2001, 2002, 2004, 2005, 2007, 2008, 3001])
const REGULARS = new Set([305, 501, 506, 508, 2506])
type Family = 'live' | 'cc30' | 'lode' | 'desk' | 'seat'
const FAMILIES: Record<Family, string> = { live: 'Live / C5', seat: 'Bàn ghế + khách', cc30: 'Bàn cc30', lode: 'Lô Đề', desk: 'Khách theo bàn' }
const FAMILY_ORDER: Family[] = ['live', 'seat', 'cc30', 'lode', 'desk']

function familyOf(gameId: number): Family {
  if (LIVE.has(gameId)) return 'live'
  if ([404, 407, 415, 420, 427].includes(gameId)) return 'cc30'
  if (gameId === 302 || gameId === 303 || gameId === 2303) return 'lode'
  if (gameId === 400 || gameId === 422) return 'desk'
  return 'seat'
}

const SYSTEMS: Record<string, string> = {
  chan: 'Chắn', coup: 'Cờ Úp', trenduoi: 'Trên Dưới', 'card:1': 'Tiến Lên', 'card:2': 'Sâm Lốc', 'card:4': 'Mậu Binh', 'card:5': 'Liêng',
  'card:6': 'Poker', 'card:7': 'Xì Tố', 'card:8': 'Phỏm',
}

// The shared day every game started from (CrowdDay.Shared), and a few shapes to start from; the bars stay draggable.
const SHARED = [620, 520, 420, 330, 290, 280, 300, 370, 450, 530, 600, 650, 680, 680, 700, 730, 770, 820, 880, 940, 980, 1000, 1000, 820]
const SHAPES: { label: string; day: number[] }[] = [
  { label: 'Tối đông (như cũ)', day: SHARED },
  { label: 'Đều cả ngày', day: SHARED.map(() => 850) },
  { label: 'Trưa + tối', day: [400, 320, 260, 220, 200, 200, 240, 320, 450, 600, 780, 920, 1000, 950, 780, 660, 620, 700, 840, 950, 1000, 980, 860, 600] },
  { label: 'Đêm khuya', day: [1000, 980, 920, 840, 720, 600, 480, 400, 360, 340, 340, 360, 380, 400, 420, 440, 480, 550, 620, 700, 800, 880, 940, 980] },
]

const REFRESH_MS = 10_000
const PREVIEW_DELAY_MS = 600
const nf = new Intl.NumberFormat('vi-VN')
const fmt = (n: number) => nf.format(Math.round(n))
const millions = (n: number | null) => (n === null ? '—' : `${nf.format(n / 1_000_000)} tr`)
const time = (iso: string) => new Date(iso).toLocaleTimeString('vi-VN', { hour: '2-digit', minute: '2-digit', second: '2-digit' })
const stamp = (iso: string) => new Date(iso).toLocaleString('vi-VN', { day: '2-digit', month: '2-digit', hour: '2-digit', minute: '2-digit' })
const nameOf = (gameId: number) => NAMES[gameId] ?? gameNameOf(gameId)
// A knob's value in a change: a switch in words.
const valueOf = (value: string | null) => (value === 'true' ? 'bật' : value === 'false' ? 'tắt' : value ?? '—')

const KNOBS: Record<string, string> = {
  reserve: 'Số tên đám đông (Reserve)', visible: 'Hiện bot', seatsSize: 'Sức chứa ghế', seatsStay: 'Ở ghế (phút)', guestsSize: 'Sức chứa khách',
  guestsStay: 'Ở bàn (phút)', day: 'Đường giờ', racers: 'Người đua top / ngày', perDeskMost: 'Khách tối đa mỗi bàn', betPercent: 'Khách cược (%)',
  audiencePeak: 'Khán giả ảo lúc đông', chatOn: 'Chat', chatPerHour: 'Câu mỗi giờ', iconPermille: 'Câu icon (‰)', talkUnwatched: 'Nói khi không ai xem',
  historyLines: 'Dòng cũ cho người mới', tipEverySeconds: 'Tip ảo mỗi (giây)', tipsPerMinute: 'Tip ảo tối đa / phút', topOn: 'Top ảo',
  leaderLeast: 'Người dẫn top: thấp nhất', leaderMost: 'Người dẫn top: cao nhất',
}

// A day's value at a local instant: the hour's per mille towards the next hour's (CrowdDay.At), 0 to 1.
function dayAt(day: number[], at: Date): number {
  const local = new Date(at.toLocaleString('en-US', { timeZone: 'Asia/Ho_Chi_Minh' }))
  const hour = local.getHours()
  const frac = (local.getMinutes() * 60 + local.getSeconds()) / 3600
  return (day[hour] + (day[(hour + 1) % 24] - day[hour]) * frac) / 1000
}

function same(a: BotGame, b: BotGame): boolean {
  return JSON.stringify(a) === JSON.stringify(b)
}

export default function BotsPage({ onExpired }: { onExpired: () => void }) {
  const [page, setPage] = useState<Page | null>(null)
  const [error, setError] = useState<string | null>(null)
  const [tab, setTab] = useState<'overview' | 'stock' | 'tune' | 'log'>('overview')
  const [draft, setDraft] = useState<Record<number, BotGame>>({})
  const [reserve, setReserve] = useState<number | null>(null)
  const [note, setNote] = useState('')
  const [preview, setPreview] = useState<BotPreview | null>(null)
  const [previewError, setPreviewError] = useState<string | null>(null)
  const [busy, setBusy] = useState(false)
  const [notice, setNotice] = useState<string | null>(null)
  const [selected, setSelected] = useState<number>(16)
  const [skew, setSkew] = useState(0)
  const [, setTick] = useState(0)

  const load = useCallback(async () => {
    const res = await api.getBots()
    if (!res.ok) {
      if (res.status === 401) onExpired()
      else setError(res.error)
      return
    }
    setError(null)
    setPage(res.value)
    setSkew(Date.parse(res.value.now) - Date.now())
  }, [onExpired])

  useEffect(() => {
    void load()
    const id = window.setInterval(() => void load(), REFRESH_MS)
    const tick = window.setInterval(() => setTick(n => n + 1), 1000)
    return () => {
      window.clearInterval(id)
      window.clearInterval(tick)
    }
  }, [load])

  const current = page?.current ?? null
  const base = useMemo(() => new Map((current?.games ?? []).map(game => [game.gameId, game])), [current])
  const games = useMemo(() => (current?.games ?? []).map(game => draft[game.gameId] ?? game), [current, draft])
  const edited = useMemo(() => Object.values(draft).filter(game => !same(game, base.get(game.gameId)!)), [draft, base])
  const dirty = edited.length > 0 || (reserve !== null && reserve !== current?.reserve)

  const edit = useCallback((game: BotGame) => {
    setDraft(old => ({ ...old, [game.gameId]: game }))
    setNotice(null)
  }, [])

  // The preview follows the draft, a moment after the last change.
  const timer = useRef<number | null>(null)
  useEffect(() => {
    if (timer.current) window.clearTimeout(timer.current)
    if (!dirty || !page) {
      setPreview(null)
      setPreviewError(null)
      return
    }
    timer.current = window.setTimeout(async () => {
      const res = await api.previewBots({ baseVersion: page.newestVersion, games: edited, reserve, note: null })
      if (res.ok) {
        setPreview(res.value)
        setPreviewError(null)
      } else {
        setPreview(null)
        setPreviewError(res.status === 409 ? 'Có người vừa lưu một bản khác: tải lại trang rồi sửa lại.' : res.error)
      }
    }, PREVIEW_DELAY_MS)
  }, [dirty, edited, reserve, page])

  const save = async () => {
    if (!page) return
    setBusy(true)
    const res = await api.saveBots({ baseVersion: page.newestVersion, games: edited, reserve, note: note.trim() || null })
    setBusy(false)
    if (!res.ok) {
      setNotice(res.status === 409 ? 'Có người vừa lưu một bản khác: tải lại rồi sửa lại.' : res.status === 403 ? 'Chỉ superadmin được lưu.' : `Không lưu: ${res.error}`)
      return
    }
    setDraft({})
    setReserve(null)
    setNote('')
    setNotice(`Đã lưu bản ${res.value.version}: mọi host áp lúc ${time(res.value.effectiveAt)}.`)
    await load()
  }

  const cancel = async (version: number) => {
    const res = await api.cancelBotVersion(version)
    setNotice(res.ok ? `Đã huỷ bản ${version}.` : res.status === 409 ? 'Quá muộn để huỷ: bản sắp có hiệu lực.' : `Không huỷ: ${res.error}`)
    await load()
  }

  if (!page) {
    return <div className="bm"><p className="bm-dim">{error ? `Không đọc được: ${error}` : 'Đang tải…'}</p></div>
  }

  const now = new Date(Date.now() + skew)
  const shownNow = new Map(page.crowd.games.map(game => [game.gameId, game.seatsShown + game.guestsShown]))

  return (
    <div className="bm">
      <header className="bm-head">
        <div>
          <span className="bm-kicker">Hệ thống</span>
          <h1>Bot &amp; bàn ảo</h1>
          <p className="bm-dim">Mọi bot của mọi game ở một chỗ. Đổi ở đây có hiệu lực trên mọi host sau 90 giây, không cần deploy.</p>
        </div>
      </header>

      <Strip page={page} now={now} onCancel={cancel} />
      {notice && <div className="bm-notice">{notice}</div>}

      <nav className="bm-tabs" role="tablist">
        {([['overview', 'Tổng quan'], ['stock', 'Kho bot'], ['tune', 'Điều chỉnh'], ['log', 'Nhật ký']] as const).map(([key, label]) => (
          <button key={key} role="tab" aria-selected={tab === key} className="bm-tab" onClick={() => setTab(key)}>{label}</button>
        ))}
      </nav>

      {tab === 'overview' && (
        <Overview page={page} games={games} shownNow={shownNow} now={now} onEdit={edit}
          onOpen={gameId => { setSelected(gameId); setTab('tune') }} />
      )}
      {tab === 'stock' && <Stock page={page} />}
      {tab === 'tune' && (
        <Tune games={games} base={base} selected={selected} onSelect={setSelected} onEdit={edit}
          reserve={reserve ?? current?.reserve ?? 0} onReserve={setReserve} names={page.crowd.names} now={now} />
      )}
      {tab === 'log' && <Log page={page} />}

      {dirty && (
        <SaveBar preview={preview} error={previewError} note={note} onNote={setNote} busy={busy}
          onSave={save} onDrop={() => { setDraft({}); setReserve(null); setNotice(null) }} />
      )}
    </div>
  )
}

// ---------- the strip: the version in force, the one waiting, every host's read ----------

function Strip({ page, now, onCancel }: { page: Page; now: Date; onCancel: (version: number) => void }) {
  const live = page.hosts.filter(host => now.getTime() - Date.parse(host.seenAt) < 60_000)
  const current = page.current
  const pending = page.pending[0]
  const acked = pending ? live.filter(host => (host.newestSeen ?? 0) >= pending.version).length : live.filter(host => host.appliedVersion === current?.version).length
  const left = pending ? Math.max(0, Math.round((Date.parse(pending.effectiveAt) - now.getTime()) / 1000)) : 0
  const refused = page.hosts.find(host => host.refused)
  return (
    <div className="bm-strip">
      <span className="bm-ver">{current ? `Bản ${current.version}` : 'Chưa có bản nào'}</span>
      {current && <span className="bm-pill ok"><span className="bm-dot live" />Áp từ {stamp(current.effectiveAt)}</span>}
      {live.length === 0
        ? <span className="bm-pill warn">Chưa host nào báo trong 1 phút</span>
        : <span className={`bm-pill ${acked === live.length ? 'ok' : 'warn'}`}>{acked}/{live.length} host đã nhận</span>}
      {pending && (
        <span className="bm-pill wait"><span className="bm-dot live" />Bản {pending.version} chờ — còn {Math.floor(left / 60)}:{String(left % 60).padStart(2, '0')}</span>
      )}
      {refused && <span className="bm-pill bad" title={refused.refused ?? ''}>Host {refused.host} từ chối bản {refused.refused?.split(':')[0]}</span>}
      <span className="bm-grow" />
      {pending && left > 60 && <button className="bm-btn ghost" onClick={() => onCancel(pending.version)}>Huỷ bản chờ</button>}
    </div>
  )
}

// ---------- overview ----------

function Overview({ page, games, shownNow, now, onEdit, onOpen }: {
  page: Page; games: BotGame[]; shownNow: Map<number, number>; now: Date; onEdit: (game: BotGame) => void; onOpen: (gameId: number) => void
}) {
  const total = [...shownNow.values()].reduce((a, b) => a + b, 0)
  const peak = Math.max(0, ...page.crowd.day.map(point => point.games.reduce((a, game) => a + game.seats + game.guests, 0)))
  const shownGames = games.filter(game => game.visible).length
  const w = page.wallets
  return (
    <section className="bm-view">
      <div className="bm-tiles">
        <Tile label="Bot đang hiện" value={total} foot={`lúc đông nhất hôm nay ~${fmt(peak)}`} />
        <Tile label="Tên đám đông còn trống" value={page.crowd.free} foot={`trên ${fmt(page.crowd.names)} tên · Tài Xỉu dùng phần này`}
          bar={page.crowd.names ? page.crowd.free / page.crowd.names : 0} tone="crowd" />
        <Tile label="Bot ví đang rảnh" value={w.idle} foot={`trên ${fmt(w.total)} · ${fmt(w.live)} đang đăng nhập`} bar={w.total ? w.idle / w.total : 0} tone="bot" />
        <Tile label="Game có bot hiển thị" value={shownGames} foot={`${games.length - shownGames} game đang tắt`} />
      </div>

      <div className="bm-card">
        <h2>Bot hiển thị theo giờ — hôm nay</h2>
        <p className="bm-hint">Tính bằng đúng phép chia tên của host, theo các bản cài đặt trong ngày (bản chờ tính từ giờ của nó). Không gồm bot ví.</p>
        <DayChart page={page} now={now} />
      </div>

      <div className="bm-card">
        <h2>Từng game</h2>
        <p className="bm-hint">Bấm tên game để chỉnh. Công tắc đi vào bản nháp; lưu ở thanh dưới cùng.</p>
        <div className="bm-tablewrap">
          <table className="bm-table">
            <thead><tr><th>Game</th><th>Loại bot</th><th>Đang hiện</th><th>Hôm nay</th><th>Thấp – cao</th><th>Hiện · Chat · Top</th></tr></thead>
            <tbody>
              {games.map(game => {
                const series = page.crowd.day.map(point => {
                  const g = point.games.find(item => item.gameId === game.gameId)
                  return g ? g.seats + g.guests : 0
                })
                return (
                  <tr key={game.gameId}>
                    <td><button className="bm-link" onClick={() => onOpen(game.gameId)}>{nameOf(game.gameId)}</button><span className="bm-gid">{game.gameId}</span></td>
                    <td><Chips game={game} /></td>
                    <td className="bm-num bm-now">{fmt(shownNow.get(game.gameId) ?? 0)}</td>
                    <td><Spark series={series} at={(now.getTime() - Date.parse(page.dayStart)) / 86_400_000} /></td>
                    <td className="bm-num">{series.length ? `${fmt(Math.min(...series))} – ${fmt(Math.max(...series))}` : '—'}</td>
                    <td>
                      <div className="bm-sws">
                        <Switch on={game.visible} label={`Hiện bot ${nameOf(game.gameId)}`} onChange={on => onEdit({ ...game, visible: on })} />
                        {game.chatOn === null ? <span className="bm-dash">—</span> : <Switch on={game.chatOn} label="Chat" onChange={on => onEdit({ ...game, chatOn: on })} />}
                        {game.topOn === null ? <span className="bm-dash">—</span> : <Switch on={game.topOn} label="Top ảo" onChange={on => onEdit({ ...game, topOn: on })} />}
                      </div>
                    </td>
                  </tr>
                )
              })}
            </tbody>
          </table>
        </div>
      </div>
    </section>
  )
}

function Tile({ label, value, foot, bar, tone }: { label: string; value: number; foot: string; bar?: number; tone?: 'crowd' | 'bot' }) {
  return (
    <div className="bm-card bm-tile">
      <span className="bm-lbl">{label}</span>
      <Tween value={value} className="bm-big" />
      {bar !== undefined && <div className="bm-bar"><i className={tone} style={{ width: `${Math.min(100, bar * 100).toFixed(1)}%` }} /></div>}
      <span className="bm-foot">{foot}</span>
    </div>
  )
}

function Tween({ value, className }: { value: number; className?: string }) {
  const [shown, setShown] = useState(value)
  const from = useRef(value)
  useEffect(() => {
    if (window.matchMedia('(prefers-reduced-motion: reduce)').matches) {
      setShown(value)
      return
    }
    const start = performance.now()
    const begin = from.current
    let frame = 0
    const step = (t: number) => {
      const k = Math.min(1, (t - start) / 700)
      const eased = 1 - Math.pow(1 - k, 3)
      setShown(begin + (value - begin) * eased)
      if (k < 1) frame = requestAnimationFrame(step)
      else from.current = value
    }
    frame = requestAnimationFrame(step)
    return () => cancelAnimationFrame(frame)
  }, [value])
  return <span className={`${className ?? ''} bm-num`}>{fmt(shown)}</span>
}

function Chips({ game }: { game: BotGame }) {
  const chips: ReactNode[] = []
  if (game.seatsSize > 0) chips.push(<span key="s" className="bm-chip g">{REGULARS.has(game.gameId) ? 'Khách quen' : 'Ghế'}</span>)
  if (game.guestsSize > 0) chips.push(<span key="k" className="bm-chip k">Khách đứng</span>)
  if (game.perDeskMost !== null || game.gameId === 422) chips.push(<span key="d" className="bm-chip k">Khách / bàn</span>)
  if ((game.audiencePeak ?? 0) >= 1000) chips.push(<span key="a" className="bm-chip">Khán giả</span>)
  if (game.chatOn !== null) chips.push(<span key="c" className="bm-chip c">Chat</span>)
  if (game.tipEverySeconds !== null) chips.push(<span key="t" className="bm-chip t">Tip ảo</span>)
  if (game.topOn !== null) chips.push(<span key="o" className="bm-chip t">Top ảo</span>)
  return <div className="bm-chips">{chips}</div>
}

function Switch({ on, label, onChange }: { on: boolean; label: string; onChange: (on: boolean) => void }) {
  return <button className="bm-sw" role="switch" aria-checked={on} aria-label={label} title={label} onClick={() => onChange(!on)} />
}

function Spark({ series, at }: { series: number[]; at: number }) {
  const w = 120
  const h = 28
  const max = Math.max(1, ...series)
  if (series.length < 2) return <span className="bm-dash">—</span>
  const points = series.map((v, i) => [(i / (series.length - 1)) * w, h - 2 - (v / max) * (h - 6)])
  const d = `M${points.map(p => `${p[0].toFixed(1)} ${p[1].toFixed(1)}`).join(' L')}`
  const i = Math.min(series.length - 1, Math.max(0, Math.round(at * (series.length - 1))))
  return (
    <svg className="bm-spark" viewBox={`0 0 ${w} ${h}`} width={w} height={h} aria-hidden="true">
      <path d={`${d} L${w} ${h} L0 ${h} Z`} className="bm-spark-fill" />
      <path d={d} className="bm-spark-line" />
      <circle cx={points[i][0]} cy={points[i][1]} r="2.6" className="bm-spark-now" />
    </svg>
  )
}

function DayChart({ page, now }: { page: Page; now: Date }) {
  const W = 720
  const H = 220
  const L = 44
  const B = 22
  const points = page.crowd.day
  if (points.length < 2) return <p className="bm-dim">Chưa có số.</p>
  const stacks = points.map(point => {
    let acc = 0
    const by: Record<Family, [number, number]> = { live: [0, 0], seat: [0, 0], cc30: [0, 0], lode: [0, 0], desk: [0, 0] }
    for (const family of FAMILY_ORDER) {
      const sum = point.games.filter(game => familyOf(game.gameId) === family).reduce((a, game) => a + game.seats + game.guests, 0)
      by[family] = [acc, acc + sum]
      acc += sum
    }
    return by
  })
  const top = Math.max(1, ...stacks.map(stack => stack.desk[1]))
  const max = Math.ceil(top / 500) * 500
  const x = (i: number) => L + (i / (points.length - 1)) * (W - L - 6)
  const y = (v: number) => H - B - (v / max) * (H - B - 8)
  const dayStart = Date.parse(page.dayStart)
  const nowX = L + ((now.getTime() - dayStart) / 86_400_000) * (W - L - 6)
  const ticks = [0, 0.25, 0.5, 0.75, 1].map(k => Math.round(max * k))
  return (
    <>
      <svg className="bm-chart" viewBox={`0 0 ${W} ${H}`} role="img" aria-label="Số bot hiển thị theo giờ hôm nay">
        {ticks.map(t => (
          <g key={t}>
            <line x1={L} x2={W - 6} y1={y(t)} y2={y(t)} className="bm-grid" />
            <text x={L - 6} y={y(t) + 3} textAnchor="end">{fmt(t)}</text>
          </g>
        ))}
        {[0, 3, 6, 9, 12, 15, 18, 21, 24].map(hh => (
          <text key={hh} x={L + (hh / 24) * (W - L - 6)} y={H - 6} textAnchor={hh === 24 ? 'end' : 'middle'}>{hh}h</text>
        ))}
        {FAMILY_ORDER.map(family => {
          const upper = stacks.map((stack, i) => `${x(i).toFixed(1)} ${y(stack[family][1]).toFixed(1)}`)
          const lower = stacks.map((stack, i) => `${x(i).toFixed(1)} ${y(stack[family][0]).toFixed(1)}`).reverse()
          return <path key={family} d={`M${upper.join(' L')} L${lower.join(' L')} Z`} className={`bm-area ${family}`} />
        })}
        {nowX > L && nowX < W && (
          <g>
            <line x1={nowX} x2={nowX} y1={6} y2={H - B} className="bm-nowline" />
            <text x={nowX + 4} y={14} className="bm-nowtext">bây giờ</text>
          </g>
        )}
      </svg>
      <div className="bm-legend">
        {FAMILY_ORDER.map(family => <span key={family}><i className={`bm-sq ${family}`} />{FAMILIES[family]}</span>)}
      </div>
    </>
  )
}

// ---------- the stock ----------

function Stock({ page }: { page: Page }) {
  const crowd = page.crowd
  const shown = crowd.games.reduce((a, game) => a + game.seatsShown + game.guestsShown, 0)
  const held = crowd.games.reduce((a, game) => a + game.seatsHeld + game.guestsHeld, 0)
  const parts = [
    { label: 'Đang hiện ở các game', value: shown, cls: 'shown' },
    { label: 'Game giữ, chưa tới lượt hiện', value: held, cls: 'held' },
    { label: 'Đua top hôm nay', value: crowd.racers, cls: 'racing' },
    { label: 'Đại gia (riêng Tài Xỉu)', value: crowd.big, cls: 'big' },
    { label: 'Trống — Tài Xỉu dùng', value: crowd.free, cls: 'free' },
  ]
  const settings = page.pools.settings as { peak_bettors?: number; hourly_percent?: number[]; big_entries_peak?: number; enabled?: boolean } | null
  const peakBettors = settings?.peak_bettors ?? 0
  const peakFree = crowd.free
  const w = page.wallets
  const busy = Object.entries(w.busy).sort((a, b) => b[1] - a[1])
  const byGame = [...crowd.games].map(game => ({ ...game, total: game.seatsShown + game.guestsShown })).sort((a, b) => b.total - a.total).slice(0, 14)
  const top = Math.max(1, ...byGame.map(game => game.total + game.seatsHeld + game.guestsHeld))
  return (
    <section className="bm-view">
      <div className="bm-grid2">
        <div className="bm-card">
          <h2>Tên đám đông</h2>
          <p className="bm-hint">Tên ảo: không ví, không đăng nhập, không tiền. Mỗi tên chỉ ở một chỗ tại một lúc.</p>
          <div className="bm-donutbox">
            <Donut parts={parts} total={crowd.names} />
            <div className="bm-kv">
              {parts.map(part => (
                <div key={part.cls} className="bm-kvrow"><i className={`bm-sq ${part.cls}`} /><span>{part.label}</span><b className="bm-num">{fmt(part.value)}</b></div>
              ))}
            </div>
          </div>
        </div>
        <div className="bm-card">
          <h2>Cảnh báo kho</h2>
          <div className="bm-alerts">
            <Alert ok={crowd.names === crowd.reserve}
              title={crowd.names === crowd.reserve ? 'Số tên khớp Reserve' : 'Số tên khác Reserve'}
              text={`Có ${fmt(crowd.names)} tên, Reserve ${fmt(crowd.reserve)}. Thêm tên bằng lệnh worker create-crowd <số>, rồi đặt Reserve bằng đúng số tên ở thẻ Điều chỉnh (mọi game đổi tên một lần).`} />
            <Alert ok={peakFree >= peakBettors * 1.3}
              title={peakFree >= peakBettors * 1.3 ? 'Tài Xỉu đủ tên' : 'Tài Xỉu có thể thiếu tên lúc đông'}
              text={`Lúc này còn ${fmt(peakFree)} tên trống; đám đông Tài Xỉu cần cỡ ${fmt(peakBettors * 1.3)} (1,3 × ${fmt(peakBettors)} người cược lúc đông). Thiếu thì hiện ít người hơn, không lỗi.`} />
            <Alert ok={w.idle >= Math.max(10, w.total / 10)}
              title={w.idle >= Math.max(10, w.total / 10) ? 'Bot ví còn rảnh' : 'Bot ví sắp hết'}
              text={`${fmt(w.idle)} bot ví đăng nhập mà không bận. Thêm bot bằng lệnh worker create-bots <tổng> <ít nhất> <nhiều nhất> (cấp xu: lead chạy).`} />
          </div>
        </div>
      </div>

      <div className="bm-card">
        <h2>Đang hiện theo game</h2>
        <p className="bm-hint">Đậm: đang hiện. Nhạt: game giữ trong ca này nhưng chưa tới lượt hiện.</p>
        <div className="bm-hbars">
          {byGame.map(game => (
            <div key={game.gameId} className="bm-hb">
              <span>{nameOf(game.gameId)}</span>
              <span className="bm-track">
                <i className="shown" style={{ width: `${((game.total / top) * 100).toFixed(1)}%` }} />
                <i className="held" style={{ width: `${(((game.seatsHeld + game.guestsHeld) / top) * 100).toFixed(1)}%` }} />
              </span>
              <b className="bm-num">{fmt(game.total)}</b>
            </div>
          ))}
        </div>
      </div>

      <div className="bm-grid2">
        <div className="bm-card">
          <h2>Bot ví — {fmt(w.total)} tài khoản, tiền thật trong sổ</h2>
          <p className="bm-hint">Dùng chung cho game bài, slot, Trên Dưới. Chỉnh chi tiết ở trang riêng của từng game.</p>
          <div className="bm-hbars">
            {busy.length === 0 && <p className="bm-dim">Không bot ví nào đang bận.</p>}
            {busy.map(([system, n]) => (
              <div key={system} className="bm-hb">
                <span>{SYSTEMS[system] ?? (system.startsWith('slot:') ? `Slot ${system.slice(5)}` : system)}</span>
                <span className="bm-track"><i className="bot" style={{ width: `${Math.min(100, (n / Math.max(1, w.total)) * 300).toFixed(1)}%` }} /></span>
                <b className="bm-num">{fmt(n)}</b>
              </div>
            ))}
            <div className="bm-hb strong"><span>Rảnh</span><span className="bm-track"><i className="bot faint" style={{ width: `${((w.idle / Math.max(1, w.total)) * 100).toFixed(1)}%` }} /></span><b className="bm-num">{fmt(w.idle)}</b></div>
            <div className="bm-hb"><span>Không đăng nhập</span><span className="bm-track"><i className="bad" style={{ width: `${(((w.total - w.live) / Math.max(1, w.total)) * 100).toFixed(1)}%` }} /></span><b className="bm-num">{fmt(w.total - w.live)}</b></div>
          </div>
        </div>
        <div className="bm-card">
          <h2>Bot ví theo số dư</h2>
          <p className="bm-hint">Tổng {fmt(w.coins)} xu.</p>
          <div className="bm-hbars">
            {w.bands.map(band => (
              <div key={band.least} className="bm-hb">
                <span>{band.most === null ? `trên ${millions(band.least)}` : `${millions(band.least)} – ${millions(band.most)}`}</span>
                <span className="bm-track"><i className="bot" style={{ width: `${((band.bots / Math.max(1, ...w.bands.map(b => b.bots))) * 100).toFixed(1)}%` }} /></span>
                <b className="bm-num">{fmt(band.bots)}</b>
              </div>
            ))}
          </div>
        </div>
      </div>

      <div className="bm-card">
        <h2>Đám đông Tài Xỉu (quỹ tiền thật)</h2>
        <p className="bm-hint">
          {settings ? `${settings.enabled ? 'Bật' : 'Tắt'} · ${fmt(peakBettors)} người cược lúc đông · ${settings.big_entries_peak ?? 0} lượt đại gia lúc đông.` : 'Chưa có cài đặt.'}
          {' '}Mức cược và cân kèo vẫn chỉnh bằng lệnh worker crowd-settings.
        </p>
        <div className="bm-hbars">
          {page.pools.pools.map(pool => (
            <div key={pool.playerId} className="bm-hb"><span>Quỹ {pool.side === 1 ? 'Tài' : 'Xỉu'} · {pool.name}</span><span /><b className="bm-num">{fmt(pool.balance)}</b></div>
          ))}
        </div>
        {settings && <CrowdEditor settings={settings} />}
      </div>
    </section>
  )
}

// Tài Xỉu's crowd's numbers (V444): saved on their own (not a version), read by the game host at its next round.
function CrowdEditor({ settings }: { settings: { peak_bettors?: number; hourly_percent?: number[]; big_entries_peak?: number } }) {
  const [peak, setPeak] = useState(settings.peak_bettors ?? 0)
  const [big, setBig] = useState(settings.big_entries_peak ?? 0)
  const [hourly, setHourly] = useState<number[]>(settings.hourly_percent ?? SHARED.map(v => Math.round(v / 10)))
  const [message, setMessage] = useState<string | null>(null)
  const [saving, setSaving] = useState(false)
  const changed = peak !== (settings.peak_bettors ?? 0) || big !== (settings.big_entries_peak ?? 0)
    || hourly.join() !== (settings.hourly_percent ?? []).join()
  const save = async () => {
    setSaving(true)
    const res = await api.setBotCrowd(peak, hourly, big)
    setSaving(false)
    setMessage(res.ok ? 'Đã lưu: ván Tài Xỉu kế tiếp dùng số mới.' : res.status === 403 ? 'Chỉ superadmin được lưu.' : 'Có giá trị ngoài giới hạn (người cược 0–20.000; đại gia 0–20; mỗi giờ 0–100%).')
  }
  return (
    <div className="bm-sect">
      <div className="bm-fields">
        <Num label="Người cược lúc đông" value={peak} min={0} max={20000} onChange={setPeak} />
        <Num label="Lượt đại gia lúc đông" value={big} min={0} max={20} onChange={setBig} />
      </div>
      <Hours day={hourly.map(v => v * 10)} basis={peak} now={new Date()} onChange={day => setHourly(day.map(v => Math.round(v / 10)))} />
      <p className="bm-hint">Mỗi cột: phần trăm của số người cược lúc đông, theo giờ Việt Nam.</p>
      <div className="bm-saveacts">
        <button className="bm-btn primary" disabled={!changed || saving} onClick={save}>Lưu đám đông Tài Xỉu</button>
        {message && <span className="bm-dim">{message}</span>}
      </div>
    </div>
  )
}

function Alert({ ok, title, text }: { ok: boolean; title: string; text: string }) {
  return (
    <div className={`bm-alert ${ok ? 'ok' : ''}`}>
      <span className="bm-alert-mark">{ok ? '✓' : '!'}</span>
      <div><strong>{title}</strong><span>{text}</span></div>
    </div>
  )
}

function Donut({ parts, total }: { parts: { value: number; cls: string }[]; total: number }) {
  const r = 70
  const c = 2 * Math.PI * r
  const sum = Math.max(1, parts.reduce((a, part) => a + part.value, 0))
  let offset = 0
  return (
    <svg className="bm-donut" viewBox="0 0 190 190" role="img" aria-label="Tên đám đông theo chỗ dùng">
      <g transform="translate(95 95) rotate(-90)">
        {parts.map(part => {
          const len = (part.value / sum) * c
          const el = <circle key={part.cls} r={r} className={`bm-arc ${part.cls}`} strokeDasharray={`${len.toFixed(2)} ${(c - len).toFixed(2)}`} strokeDashoffset={(-offset).toFixed(2)} />
          offset += len
          return el
        })}
      </g>
      <text x="95" y="92" textAnchor="middle" className="bm-donut-big">{fmt(total)}</text>
      <text x="95" y="110" textAnchor="middle">tên đám đông</text>
    </svg>
  )
}

// ---------- the knobs ----------

function Tune({ games, base, selected, onSelect, onEdit, reserve, onReserve, names, now }: {
  games: BotGame[]; base: Map<number, BotGame>; selected: number; onSelect: (gameId: number) => void; onEdit: (game: BotGame) => void
  reserve: number; onReserve: (reserve: number) => void; names: number; now: Date
}) {
  const [query, setQuery] = useState('')
  const [unlocked, setUnlocked] = useState<Set<number>>(new Set())
  const game = games.find(item => item.gameId === selected) ?? games[0]
  if (!game) return <p className="bm-dim">Chưa có game nào trong bản cài đặt.</p>
  const was = base.get(game.gameId)
  const byTheMinute = BY_THE_MINUTE.has(game.gameId)
  const cards = CARD_TABLES.has(game.gameId)
  const basis = game.guestsSize > 0 ? game.guestsSize : game.perDeskMost ?? 3
  const unit = game.guestsSize > 0 ? 'khách đứng' : 'khách mỗi bàn'
  const capacity = unlocked.has(game.gameId)
  const set = (patch: Partial<BotGame>) => onEdit({ ...game, ...patch })
  const lo = Math.min(...game.day)
  const hi = Math.max(...game.day)
  const rescale = (least: number, most: number) => {
    const span = hi - lo || 1
    set({ day: game.day.map(v => Math.round(Math.min(1000, Math.max(0, least + ((v - lo) / span) * (most - least))))) })
  }

  return (
    <section className="bm-view">
      <div className="bm-edit">
        <div className="bm-card bm-glist">
          <input type="search" placeholder="Tìm game…" aria-label="Tìm game" value={query} onChange={e => setQuery(e.target.value)} />
          {games.filter(item => nameOf(item.gameId).toLowerCase().includes(query.toLowerCase()) || String(item.gameId).includes(query)).map(item => (
            <button key={item.gameId} className="bm-gitem" aria-current={item.gameId === game.gameId}
              onClick={() => onSelect(item.gameId)}>
              <span>{nameOf(item.gameId)}{!same(item, base.get(item.gameId)!) && <i className="bm-edited" title="Đã sửa, chưa lưu" />}</span>
              <small>{item.gameId}</small>
            </button>
          ))}
          <div className="bm-sect">
            <label className="bm-field">Số tên đám đông (Reserve)
              <input type="number" min={1} value={reserve} onChange={e => onReserve(Number(e.target.value))} />
            </label>
            <p className="bm-hint">Có {fmt(names)} tên. Đổi Reserve làm tên ở mọi game đổi một lần (dần trong 20 phút).</p>
          </div>
        </div>

        <div className="bm-card">
          <div className="bm-edithead">
            <div>
              <span className="bm-kicker">Điều chỉnh</span>
              <h2 className="bm-title">{nameOf(game.gameId)} <span className="bm-gid">gid {game.gameId}</span></h2>
              <Chips game={game} />
            </div>
            <div className="bm-sws"><label>Hiện bot</label><Switch on={game.visible} label="Hiện bot" onChange={on => set({ visible: on })} /></div>
          </div>

          {(game.guestsSize > 0 || game.perDeskMost !== null || game.gameId === 422) && (
            <div className="bm-sect">
              <h3>Số {unit} theo giờ</h3>
              <div className="bm-fields">
                <label className="bm-field">Thấp nhất ({unit})
                  <input type="number" min={0} value={Math.round((basis * lo) / 1000)} onChange={e => rescale(Math.round((Number(e.target.value) * 1000) / basis), hi)} />
                </label>
                <label className="bm-field">Cao nhất ({unit})
                  <input type="number" min={0} max={basis} value={Math.round((basis * hi) / 1000)} onChange={e => rescale(lo, Math.round((Math.min(basis, Number(e.target.value)) * 1000) / basis))} />
                </label>
                <label className="bm-field">Bây giờ
                  <input type="number" value={Math.round(basis * dayAt(game.day, now))} disabled />
                </label>
              </div>
              <div className="bm-presets">
                {SHAPES.map(shape => {
                  const slo = Math.min(...shape.day)
                  const shi = Math.max(...shape.day)
                  return (
                    <button key={shape.label} className="bm-btn" onClick={() => set({
                      day: shape.day.map(v => Math.round(lo + ((v - slo) / (shi - slo || 1)) * (hi - lo))),
                    })}>{shape.label}</button>
                  )
                })}
                {was && game.day.join() !== was.day.join() && <button className="bm-btn ghost" onClick={() => set({ day: was.day })}>Về như bản đang áp</button>}
              </div>
              <Hours day={game.day} basis={basis} now={now} onChange={day => set({ day })} />
              <p className="bm-hint">Kéo từng cột. Đổi số theo giờ không làm tên ở game khác đổi; tên bị ẩn trở thành tên trống cho Tài Xỉu.</p>
            </div>
          )}

          <div className="bm-sect">
            <h3>Sức chứa {!capacity && <span className="bm-lock">khoá · đổi sẽ làm tên ở các game sau đổi một lần</span>}</h3>
            <div className="bm-fields">
              <Num label={REGULARS.has(game.gameId) ? 'Khách quen (tên)' : 'Ghế (tên)'} value={game.seatsSize} disabled={!capacity} onChange={v => set({ seatsSize: v })} />
              <Num label="Ở ghế (phút)" value={game.seatsStay} step={0.1} disabled={!capacity} onChange={v => set({ seatsStay: v })} />
              <Num label="Khách lúc đông (tên)" value={game.guestsSize} disabled={!capacity || game.guestsSize === 0 && familyOf(game.gameId) === 'desk'} onChange={v => set({ guestsSize: v })} />
              <Num label="Ở bàn (phút)" value={game.guestsStay} step={0.1} disabled={!capacity} onChange={v => set({ guestsStay: v })} />
              <Num label="Người đua top / ngày" value={game.racers} disabled={!capacity} onChange={v => set({ racers: v })} />
            </div>
            {!capacity && <button className="bm-btn" onClick={() => setUnlocked(old => new Set(old).add(game.gameId))}>Đổi sức chứa…</button>}
            {capacity && <p className="bm-hint">Xem trước ở thanh dưới cho biết game nào đổi tên và bao nhiêu. Người đua đổi từ ngày mai.</p>}
          </div>

          {(game.betPercent !== null || game.audiencePeak !== null || game.perDeskMost !== null) && (
            <div className="bm-sect">
              <h3>Khách</h3>
              <div className="bm-fields">
                {game.betPercent !== null && <Num label="Khách đặt cược (%)" value={game.betPercent} min={0} max={100} onChange={v => set({ betPercent: v })} />}
                {game.audiencePeak !== null && <Num label="Khán giả ảo lúc đông" value={game.audiencePeak} min={0} onChange={v => set({ audiencePeak: v })} />}
                {game.perDeskMost !== null && <Num label="Khách tối đa mỗi bàn" value={game.perDeskMost} min={0} max={3} onChange={v => set({ perDeskMost: v })} />}
              </div>
            </div>
          )}

          {game.chatOn !== null && (
            <div className="bm-sect">
              <h3>Chat <Switch on={game.chatOn} label="Chat" onChange={on => set({ chatOn: on })} /></h3>
              <div className="bm-fields">
                <Num label={byTheMinute ? 'Câu mỗi giờ (bước 60)' : cards ? 'Câu mỗi giờ của một bàn' : 'Câu mỗi giờ'} value={game.chatPerHour ?? 0} min={byTheMinute ? 60 : 0} max={3600} step={byTheMinute ? 60 : 1}
                  onChange={v => set({ chatPerHour: byTheMinute ? Math.max(60, Math.round(v / 60) * 60) : v })} />
                {!cards && <Num label="Câu có icon (‰)" value={game.iconPermille ?? 0} min={0} max={1000} onChange={v => set({ iconPermille: v })} />}
                {!cards && <Num label="Dòng cũ cho người mới" value={game.historyLines ?? 0} min={0} max={50} onChange={v => set({ historyLines: v })} />}
                {game.tipEverySeconds !== null && <Num label="Tip ảo mỗi (giây)" value={game.tipEverySeconds} min={1} max={3600} onChange={v => set({ tipEverySeconds: v })} />}
                {game.tipsPerMinute !== null && <Num label="Tip ảo tối đa / phút" value={game.tipsPerMinute} min={1} max={120} onChange={v => set({ tipsPerMinute: v })} />}
              </div>
              <p className="bm-hint">= {((game.chatPerHour ?? 0) / 60).toLocaleString('vi-VN', { maximumFractionDigits: 1 })} câu/phút{cards
                ? '. Bot chỉ nói ở bàn có người chơi, từ ván người đó được chia bài: chào, khen, than, giục, trả lời người chơi; không bao giờ nói về bài. Bàn chỉ có bot thì im.'
                : ` · icon: câu gọi và câu vu vơ ${(game.iconPermille ?? 0) / 10}%, câu phản ứng ${(game.iconPermille ?? 0) / 5}%.`}</p>
              {game.talkUnwatched !== null && (
                <div className="bm-sws"><label>Nói cả khi không ai xem</label><Switch on={game.talkUnwatched} label="Nói cả khi không ai xem" onChange={on => set({ talkUnwatched: on })} /></div>
              )}
            </div>
          )}

          {game.topOn !== null && (
            <div className="bm-sect">
              <h3>Top ảo <Switch on={game.topOn} label="Top ảo" onChange={on => set({ topOn: on })} /></h3>
              <div className="bm-fields">
                <Num label="Người dẫn cuối ngày: thấp nhất (triệu)" value={(game.leaderLeast ?? 0) / 1_000_000} min={0} onChange={v => set({ leaderLeast: Math.round(v * 1_000_000) })} />
                <Num label="… cao nhất (triệu)" value={(game.leaderMost ?? 0) / 1_000_000} min={0} onChange={v => set({ leaderMost: Math.round(v * 1_000_000) })} />
              </div>
              <p className="bm-hint">Bật/tắt top áp ngay sau 90 giây. Mức tiền người dẫn áp từ ngày mai (00:00 giờ Việt Nam), để tiền người đua không nhảy giữa ngày.</p>
            </div>
          )}
        </div>
      </div>
    </section>
  )
}

function Num({ label, value, onChange, min, max, step, disabled }: {
  label: string; value: number; onChange: (value: number) => void; min?: number; max?: number; step?: number; disabled?: boolean
}) {
  return (
    <label className="bm-field">{label}
      <input type="number" value={value} min={min} max={max} step={step ?? 1} disabled={disabled}
        onChange={e => { const v = Number(e.target.value); if (Number.isFinite(v)) onChange(v) }} />
    </label>
  )
}

function Hours({ day, basis, now, onChange }: { day: number[]; basis: number; now: Date; onChange: (day: number[]) => void }) {
  const ref = useRef<HTMLDivElement>(null)
  const dragging = useRef(false)
  const hour = new Date(now.toLocaleString('en-US', { timeZone: 'Asia/Ho_Chi_Minh' })).getHours()
  const setFrom = (e: ReactPointerEvent<HTMLDivElement>) => {
    const box = ref.current?.getBoundingClientRect()
    if (!box) return
    const i = Math.max(0, Math.min(23, Math.floor(((e.clientX - box.left) / box.width) * 24)))
    const v = Math.max(0, Math.min(1000, Math.round((1 - (e.clientY - box.top) / box.height) * 100) * 10))
    if (day[i] !== v) onChange(day.map((old, j) => (j === i ? v : old)))
  }
  return (
    <>
      <div ref={ref} className="bm-hours"
        onPointerDown={e => { dragging.current = true; e.currentTarget.setPointerCapture(e.pointerId); setFrom(e) }}
        onPointerMove={e => { if (dragging.current) setFrom(e) }}
        onPointerUp={() => { dragging.current = false }}>
        {day.map((v, i) => (
          <div key={i} className={`bm-hcol${i === hour ? ' now' : ''}`} title={`${i}h: ${fmt((basis * v) / 1000)}`}>
            <i style={{ height: `${v / 10}%` }} />
          </div>
        ))}
      </div>
      <div className="bm-hlabels">{day.map((_, i) => <span key={i}>{i % 3 === 0 ? i : ''}</span>)}</div>
    </>
  )
}

// ---------- the save bar ----------

function SaveBar({ preview, error, note, onNote, busy, onSave, onDrop }: {
  preview: BotPreview | null; error: string | null; note: string; onNote: (note: string) => void; busy: boolean; onSave: () => void; onDrop: () => void
}) {
  const moves = preview?.places.filter(place => place.left > 0 || place.came > 0) ?? []
  return (
    <div className="bm-savebar" role="region" aria-label="Bản nháp">
      <div className="bm-diff">
        {error && <span className="bm-bad">{error}</span>}
        {!preview && !error && <span className="bm-dim">Đang xem trước…</span>}
        {preview && preview.changes.slice(0, 8).map((change, i) => (
          <div key={i} className="bm-ln">
            <b>{change.gameId === 0 ? 'Chung' : nameOf(change.gameId)}</b> · {KNOBS[change.knob] ?? change.knob}
            {change.knob === 'day' ? <span className="bm-new"> đổi</span> : <><span className="bm-old">{valueOf(change.from)}</span>→<span className="bm-new">{valueOf(change.to)}</span></>}
          </div>
        ))}
        {preview && preview.changes.length > 8 && <span className="bm-dim">và {preview.changes.length - 8} thay đổi khác.</span>}
        {preview && preview.problems.map((problem, i) => <span key={i} className="bm-bad">Không lưu được: {problem}</span>)}
        {preview && (preview.movesNames ? (
          <span className="bm-warn">Tên đổi một lần, dần trong 20 phút: {moves.slice(0, 6).map(place =>
            `${nameOf(place.gameId)} ${place.place === 'seats' ? 'ghế' : 'khách'} ${Math.round((place.left / Math.max(1, place.kept + place.left)) * 100)}%`).join(' · ')}
            {moves.length > 6 && ` · và ${moves.length - 6} chỗ khác`}. Σ phần tên {preview.placedBefore.toFixed(3)} → {preview.placedAfter.toFixed(3)} (tối đa 0,5).</span>
        ) : <span className="bm-dim">Không game nào đổi tên.</span>)}
        {preview?.racersChange && <span className="bm-dim">Người đua top đổi từ ngày mai.</span>}
      </div>
      <div className="bm-saveacts">
        <input className="bm-note" placeholder="Ghi chú (tuỳ chọn)" maxLength={200} value={note} onChange={e => onNote(e.target.value)} />
        <button className="bm-btn ghost" onClick={onDrop}>Bỏ thay đổi</button>
        <button className="bm-btn primary" disabled={busy || !preview || preview.problems.length > 0} onClick={onSave}>Áp dụng sau 90 giây</button>
      </div>
    </div>
  )
}

// ---------- the log ----------

function Log({ page }: { page: Page }) {
  return (
    <section className="bm-view">
      <div className="bm-card">
        <h2>Nhật ký</h2>
        <p className="bm-hint">Mỗi lần lưu là một bản; dòng là núm đã đổi, từ giá trị cũ sang mới. Đổi bot ví nằm ở nhật ký admin chung.</p>
        <div className="bm-tl">
          {page.log.map(entry => (
            <div key={entry.version} className="bm-ev">
              <time>{stamp(entry.createdAt)}</time>
              <span className="bm-rail"><b className={entry.cancelled ? 'off' : ''} /></span>
              <div>
                <span className="bm-who">{entry.by ?? 'hệ thống'} · bản {entry.version}{entry.cancelled ? ' · đã huỷ' : ` · áp ${stamp(entry.effectiveAt)}`}</span>
                {entry.note && <p className="bm-dim">“{entry.note}”</p>}
                <ul>
                  {entry.changes.length === 0 && <li>{entry.version === 1 ? 'Bản gieo: cài đặt các game đang chạy trước khi có trang này.' : 'Không đổi gì so với bản trước.'}</li>}
                  {entry.changes.slice(0, 12).map((change, i) => (
                    <li key={i}>{change.gameId === 0 ? 'Chung' : nameOf(change.gameId)}: {KNOBS[change.knob] ?? change.knob}
                      {change.knob === 'day' ? ' đổi' : ` ${valueOf(change.from)} → ${valueOf(change.to)}`}</li>
                  ))}
                  {entry.changes.length > 12 && <li>và {entry.changes.length - 12} thay đổi khác.</li>}
                </ul>
              </div>
            </div>
          ))}
        </div>
      </div>
    </section>
  )
}
