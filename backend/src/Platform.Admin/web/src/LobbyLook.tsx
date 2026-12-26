import { useCallback, useEffect, useRef, useState } from 'react'
import type { ReactNode } from 'react'
import { Icon } from './icons'
import * as api from './api'
import type { LobbyLinks, LobbyLookBoard } from './api'
import './lobbylook.css'

// "Mùa & link sảnh" (V830; the owner, 2026-12-26): the season the lobby is dressed in and the links of its support menu. The client reads
// both from its profile as its page loads, so a change reaches a player at their next load, with no client build. Every season's picture is
// the portal's own lobby in it (public/season/<portal>/, taken by e2e/genb-lobby-look.mjs).

// In the year's order; the number is the client's ThemeType (T607/RMCThemeConfig.ts:3-12 in both clients).
const SEASONS: readonly { season: number; name: string; note: string }[] = [
  { season: 0, name: 'Mặc định', note: 'Không trang trí, nhạc nền thường' },
  { season: 2, name: 'Năm mới', note: 'Có trang trí và nhạc riêng' },
  { season: 5, name: 'Lễ 30/4', note: 'Có trang trí và nhạc riêng' },
  { season: 1, name: 'EURO', note: 'Client có rất ít hình cho mùa này, gần như mặc định' },
  { season: 4, name: 'World Cup', note: 'Có trang trí và nhạc riêng' },
  { season: 6, name: 'Trung thu', note: 'Có trang trí và nhạc riêng' },
  { season: 7, name: 'Halloween', note: 'Có trang trí và nhạc riêng' },
  { season: 3, name: 'Noel', note: 'Có trang trí và nhạc riêng' },
]

const LINKS: readonly { key: keyof LobbyLinks; label: string; placeholder: string; where: string; empty: string }[] = [
  {
    key: 'liveChatUrl',
    label: 'Live chat',
    placeholder: 'https://…',
    where: 'Ở sảnh: Menu › Live chat. Ở màn đăng nhập và trang nạp tiền: nút Hỗ trợ.',
    empty: 'Để trống thì bấm nút chỉ mở lại trang game.',
  },
  { key: 'telegramUrl', label: 'Telegram', placeholder: 'https://t.me/…', where: 'Ở sảnh: Menu › Cộng đồng.', empty: 'Để trống thì nút tự ẩn.' },
  { key: 'facebookUrl', label: 'Facebook', placeholder: 'https://facebook.com/…', where: 'Ở sảnh: Menu › Cộng đồng.', empty: 'Để trống thì nút tự ẩn.' },
]

const ERRORS: Record<string, string> = {
  bad_season: 'Mùa không hợp lệ.',
  hotlines: 'Hotline: mỗi dòng một số điện thoại, nhiều nhất 5 số.',
  bad_request: 'Yêu cầu không hợp lệ, tải lại trang rồi thử lại.',
  forbidden: 'Chỉ tài khoản superadmin được sửa.',
  csrf: 'Phiên đã cũ, tải lại trang rồi thử lại.',
  throttled: 'Bấm nhanh quá, đợi một chút rồi thử lại.',
}
const LINK_NAMES: Record<string, string> = { live_chat_: 'Link live chat', telegram_: 'Link Telegram', facebook_: 'Link Facebook' }
const LINK_RULES: Record<string, string> = {
  too_long: 'dài quá 500 ký tự.',
  not_https: 'phải bắt đầu bằng https:// và không có dấu cách.',
  session: 'không được chứa [SESSION]: client sẽ thay chỗ đó bằng mã đăng nhập của người chơi.',
}

function errorText(code: string): string {
  const link = Object.keys(LINK_NAMES).find((name) => code.startsWith(name))
  const rule = link && LINK_RULES[code.slice(link.length)]
  return rule ? `${LINK_NAMES[link]} ${rule}` : (ERRORS[code] ?? `Lỗi: ${code}`)
}

const when = (iso: string): string =>
  new Date(iso).toLocaleString('vi-VN', { timeZone: 'Asia/Ho_Chi_Minh', hour: '2-digit', minute: '2-digit', day: '2-digit', month: '2-digit', year: 'numeric' })

const changed = (by: string | null, at: string | null): string | null => (at ? `Sửa lần cuối ${when(at)} bởi ${by?.replace(/^admin:/, '') ?? '?'}` : null)

type Act = (run: () => Promise<api.Result<null>>, done: string) => Promise<void>

export default function LobbyLook({ onExpired }: { onExpired: () => void }): ReactNode {
  const [board, setBoard] = useState<LobbyLookBoard | null>(null)
  const [failed, setFailed] = useState(false)
  const [toast, setToast] = useState<{ tone: 'ok' | 'fail'; text: string } | null>(null)
  const [busy, setBusy] = useState(false)
  // One change at a time, held at once: `busy` disables the buttons only after React renders, so a double click could send twice.
  const inFlight = useRef(false)

  const load = useCallback(async () => {
    const r = await api.getLobbyLook()
    if (r.ok) setBoard(r.value)
    else if (r.status === 401) onExpired()
    setFailed(!r.ok)
  }, [onExpired])

  useEffect(() => {
    void load()
  }, [load])

  useEffect(() => {
    if (!toast) return
    const t = window.setTimeout(() => setToast(null), 4000)
    return () => window.clearTimeout(t)
  }, [toast])

  const act: Act = async (run, done) => {
    if (inFlight.current) return
    inFlight.current = true
    setBusy(true)
    try {
      const r = await run()
      if (!r.ok && r.status === 401) onExpired()
      setToast(r.ok ? { tone: 'ok', text: done } : { tone: 'fail', text: errorText(r.error) })
      if (r.ok) await load()
    } finally {
      inFlight.current = false
      setBusy(false)
    }
  }

  if (!board) {
    return (
      <div className="ll">
        <section className="ll-card">
          <p className="ll-hint">{failed ? 'Không tải được cấu hình sảnh.' : 'Đang tải…'}</p>
          {failed && <button className="ll-button" onClick={() => void load()}>Thử lại</button>}
        </section>
      </div>
    )
  }

  const { pictures, look } = board
  const now = SEASONS.find((s) => s.season === look.season)

  return (
    <div className="ll">
      <header className="ll-hero">
        <div>
          <span className="ll-kicker">Sảnh game</span>
          <h1>Mùa &amp; link sảnh</h1>
          <p className="ll-hint">Lưu là có hiệu lực: người chơi thấy khi tải lại trang game. Không cần build lại client.</p>
        </div>
        <figure className="ll-now" key={look.season}>
          <img src={`/season/${pictures}/${look.season}.webp`} alt="" width={640} height={360} />
          <figcaption><i aria-hidden="true" /> Đang bật: <strong>{now?.name ?? `mùa ${look.season}`}</strong></figcaption>
        </figure>
      </header>

      <section className="ll-card">
        <h2>Phong cách mùa</h2>
        <ul className="ll-seasons">
          {SEASONS.map(({ season, name, note }) => {
            const on = season === look.season
            return (
              <li key={season} className={`ll-season${on ? ' on' : ''}`} data-season={season}>
                <img src={`/season/${pictures}/${season}.webp`} alt={`Sảnh mùa ${name}`} width={640} height={360} loading="lazy" />
                <div className="ll-season-body">
                  <strong>{name}</strong>
                  <span>{note}</span>
                </div>
                {on ? (
                  <span className="ll-on"><Icon name="check" /> Đang bật</span>
                ) : (
                  <button className="ll-button" disabled={busy} onClick={() => void act(() => api.setLobbySeason(season), `Đã bật mùa ${name}. Người chơi thấy khi tải lại trang.`)}>
                    Bật
                  </button>
                )}
              </li>
            )
          })}
        </ul>
        {look.seasonAt && <p className="ll-meta">{changed(look.seasonBy, look.seasonAt)}</p>}
      </section>

      <LinksCard key={look.linksAt ?? ''} board={board} busy={busy} act={act} />

      {toast && <div className={`ll-toast ${toast.tone}`} role="status">{toast.text}</div>}
    </div>
  )
}

function LinksCard({ board, busy, act }: { board: LobbyLookBoard; busy: boolean; act: Act }): ReactNode {
  const { look, mostHotlines } = board
  const saved: LobbyLinks = {
    liveChatUrl: look.liveChatUrl ?? '',
    telegramUrl: look.telegramUrl ?? '',
    facebookUrl: look.facebookUrl ?? '',
    hotlines: (look.hotlines ?? '').split(',').join('\n'),
  }
  const [links, setLinks] = useState(saved)
  const dirty = (Object.keys(saved) as (keyof LobbyLinks)[]).some((key) => links[key].trim() !== saved[key])
  const set = (key: keyof LobbyLinks, value: string): void => setLinks((was) => ({ ...was, [key]: value }))

  return (
    <section className="ll-card">
      <h2>Link cộng đồng và hỗ trợ</h2>
      <form
        className="ll-form"
        onSubmit={(e) => {
          e.preventDefault()
          void act(() => api.setLobbyLinks(links), 'Đã lưu link. Người chơi thấy khi tải lại trang.')
        }}
      >
        {LINKS.map(({ key, label, placeholder, where, empty }) => (
          <div className="ll-field" key={key}>
            <label htmlFor={`ll-${key}`}>{label}</label>
            <div className="ll-input">
              <input id={`ll-${key}`} type="url" inputMode="url" autoComplete="off" value={links[key]} placeholder={placeholder} onChange={(e) => set(key, e.target.value)} />
              {links[key].trim().startsWith('https://') && (
                <a className="ll-button" href={links[key].trim()} target="_blank" rel="noreferrer">Mở thử</a>
              )}
            </div>
            <p className="ll-hint">{where} {empty}</p>
          </div>
        ))}
        <div className="ll-field">
          <label htmlFor="ll-hotlines">Hotline</label>
          <textarea id="ll-hotlines" rows={3} inputMode="tel" autoComplete="off" value={links.hotlines} placeholder={'0901234567\n0907654321'} onChange={(e) => set('hotlines', e.target.value)} />
          <p className="ll-hint">Ở sảnh: Menu › Hotline. Mỗi dòng một số, nhiều nhất {mostHotlines} số. Để trống thì nút không bấm được.</p>
        </div>
        <div className="ll-save">
          <button className="ll-primary" type="submit" disabled={busy || !dirty}>
            {busy ? <span className="ll-spin" aria-hidden="true" /> : <Icon name="check" />} Lưu link
          </button>
          {look.linksAt && <p className="ll-meta">{changed(look.linksBy, look.linksAt)}</p>}
        </div>
      </form>
    </section>
  )
}
