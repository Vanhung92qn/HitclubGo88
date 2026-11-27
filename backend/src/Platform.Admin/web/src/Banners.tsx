import { useCallback, useEffect, useRef, useState } from 'react'
import type { ReactNode, RefObject } from 'react'
import { Icon } from './icons'
import * as api from './api'
import type { AdminGame, LobbyBanner, LobbyBannerBoard, LobbyBannerRules } from './api'
import './banners.css'

// "Banner & CSKH" (V530, V531; the owner 2026-11-27): the lobby's banners and the live-chat button's links, changed here with no client
// build. A banner is uploaded OFF, set, then turned on; the lobby reads the list at each login. Every player-facing word is the client's
// own — this page adds none.

const ACTIONS: { value: number; label: string }[] = [
  { value: 0, label: 'Không làm gì' },
  { value: 1, label: 'Mở link' },
  { value: 2, label: 'Mở game' },
  { value: 3, label: 'Mở nạp tiền' },
  { value: 4, label: 'Mở rút tiền' },
  { value: 5, label: 'Mở kích hoạt số điện thoại' },
]

// gid -> name for the games a banner may open (the lobby's full-screen icons).
const NAMES: Record<number, string> = {
  1: 'Tiến Lên Miền Nam', 2: 'Sâm Lốc', 4: 'Mậu Binh', 5: 'Liêng', 6: 'Poker', 7: 'Xì Tố', 8: 'Phỏm', 9: 'Xóc Đĩa thường',
  12: 'Bầu Cua thường', 13: 'Blackjack', 14: 'Xóc Đĩa Tứ Linh', 16: 'Bầu Cua Lộc Thú', 204: 'Thần Tài', 205: 'Thủy Cung', 217: 'Hải Tặc',
  218: 'Avenger', 302: 'Lô Đề', 303: 'Lô Đề Nhanh', 305: 'Tài Xỉu Live', 306: 'Xóc Đĩa Live', 313: 'Volta', 320: 'Rồng Hổ Live',
  321: 'Xóc Đĩa Techplay', 322: 'Sicbo Live', 323: 'Bầu Cua Live', 324: 'Baccarat Live', 325: 'Volta S', 327: 'Tài Xỉu Jackpot',
  328: 'Baccarat Long Bảo', 329: 'Xóc Đĩa Jackpot', 330: 'Lân Sinh Phú Quý', 333: 'Lộc Mã Như Ý', 400: 'Bắn Cá', 402: 'Cờ Úp',
  404: 'Xèng Tài Xỉu', 407: 'Sicbo', 408: 'Chắn', 411: 'Tứ Thần Thú', 412: 'Tây Du', 415: 'Keno', 418: 'Ông Đồ', 420: 'Baccarat Kim Tài',
  421: 'Na Tra', 422: 'Xì Dách Hoàng Gia', 426: 'Poker AOF', 427: 'Roulette', 429: 'Bí Ngô Ma Quái', 431: 'Santa Hậu Đậu',
  432: 'Momotaro', 433: 'Frankenstein', 435: 'Roulette Live', 501: 'Sun Rồng', 506: 'Aviator', 507: 'Rồng Hổ', 508: 'Kỳ Lân',
}

const ERRORS: Record<string, string> = {
  empty: 'Tệp rỗng.',
  not_an_image: 'Không phải ảnh PNG hay JPEG.',
  unreadable: 'Ảnh hỏng, không đọc được kích thước.',
  bad_size: 'Mỗi cạnh ảnh phải từ 100 đến 2048 điểm ảnh.',
  too_large: 'Ảnh lớn hơn 2 MB.',
  full: 'Đã đủ 10 banner. Xoá bớt một cái trước.',
  link_not_https: 'Link phải bắt đầu bằng https:// và không có dấu cách.',
  link_too_long: 'Link dài quá 500 ký tự.',
  not_a_lobby_game: 'Game này không mở được từ banner (game mini hoặc không có ở sảnh).',
  bad_action: 'Lệnh bấm không hợp lệ.',
  bad_window: 'Giờ kết thúc phải sau giờ bắt đầu.',
  chat_not_https: 'Link CSKH thường phải bắt đầu bằng https:// và không có dấu cách.',
  chat_too_long: 'Link CSKH thường dài quá 500 ký tự.',
  vip_not_https: 'Link CSKH VIP phải bắt đầu bằng https:// và không có dấu cách.',
  vip_too_long: 'Link CSKH VIP dài quá 500 ký tự.',
  refused: 'Cơ sở dữ liệu từ chối giá trị này.',
  not_found: 'Banner không còn nữa (có thể vừa bị xoá).',
  forbidden: 'Chỉ tài khoản superadmin được sửa.',
  csrf: 'Phiên đã cũ, tải lại trang rồi thử lại.',
}

const errorText = (code: string): string => ERRORS[code] ?? `Lỗi: ${code}`

// A banner's window is entered and shown in Vietnam time (UTC+7, no daylight saving).
const VN_MS = 7 * 3600 * 1000
const toVnInput = (iso: string | null): string => (iso ? new Date(Date.parse(iso) + VN_MS).toISOString().slice(0, 16) : '')
const fromVnInput = (value: string): string | null => (value ? new Date(`${value}:00+07:00`).toISOString() : null)
const vnText = (iso: string): string => toVnInput(iso).replace('T', ' ')

const kb = (bytes: number): string => (bytes >= 1024 * 1024 ? `${(bytes / 1024 / 1024).toFixed(2)} MB` : `${Math.round(bytes / 1024)} KB`)

const offFrame = (rules: LobbyBannerRules, width: number, height: number): boolean =>
  Math.abs(width * rules.frameHeight - height * rules.frameWidth) * 100 > rules.framePercent * height * rules.frameWidth

type Say = (tone: 'ok' | 'fail', text: string) => void

export default function Banners({ onExpired }: { onExpired: () => void }): ReactNode {
  const [board, setBoard] = useState<LobbyBannerBoard | null>(null)
  const [games, setGames] = useState<AdminGame[]>([])
  const [toast, setToast] = useState<{ tone: 'ok' | 'fail'; text: string } | null>(null)
  const [busy, setBusy] = useState(false)
  // One change at a time, held at once: `busy` disables the buttons only after React renders, so a double click could send twice.
  const inFlight = useRef(false)

  const load = useCallback(async () => {
    const r = await api.getLobbyBanners()
    if (r.ok) setBoard(r.value)
    else if (r.status === 401) onExpired()
  }, [onExpired])

  useEffect(() => {
    void load()
    void api.listGames().then((r) => {
      if (r.ok) setGames(r.value)
    })
  }, [load])

  useEffect(() => {
    if (!toast) return
    const t = window.setTimeout(() => setToast(null), 4000)
    return () => window.clearTimeout(t)
  }, [toast])

  const say: Say = (tone, text) => setToast({ tone, text })

  async function act(run: () => Promise<api.Result<{ id: number }>>, done: string): Promise<boolean> {
    if (inFlight.current) return false
    inFlight.current = true
    setBusy(true)
    try {
      const r = await run()
      if (!r.ok) {
        if (r.status === 401) onExpired()
        say('fail', errorText(r.error))
        return false
      }
      say('ok', done)
      return true
    } finally {
      inFlight.current = false
      setBusy(false)
      await load()
    }
  }

  if (!board) {
    return (
      <div className="bn">
        <section className="bn-card"><p className="bn-empty">Đang tải…</p></section>
      </div>
    )
  }

  const showing = board.banners.filter((b) => b.showing)
  const openGames = new Map(games.map((g) => [g.id, g.open]))

  return (
    <div className="bn">
      <header className="bn-hero">
        <div>
          <span className="bn-kicker">Sảnh game</span>
          <h1>Banner &amp; CSKH</h1>
          <p className="bn-hint">
            Banner hiện ở sảnh sau khi người chơi đăng nhập. Thêm, sửa, tắt, xoá ở đây là có hiệu lực ở lần đăng nhập kế tiếp — không cần
            build lại client.
          </p>
        </div>
        <div className="bn-kpis">
          <div className="bn-kpi good"><strong>{showing.length}</strong><span>đang hiện</span></div>
          <div className="bn-kpi"><strong>{board.banners.length}/{board.rules.mostBanners}</strong><span>banner</span></div>
          <div className={`bn-kpi${board.support.chatUrl ? ' good' : ' warn'}`}>
            <strong>{board.support.chatUrl ? 'Có' : 'Chưa'}</strong><span>link CSKH</span>
          </div>
        </div>
      </header>

      <div className="bn-grid">
        <AddCard rules={board.rules} full={board.banners.length >= board.rules.mostBanners} busy={busy} act={act} say={say} />
        <SupportCard board={board} busy={busy} act={act} />
      </div>

      <section className="bn-card bn-wide">
        <div className="bn-ctitle">
          <div>
            <span className="bn-kicker">Theo thứ tự hiện ở sảnh</span>
            <h2>Các banner ({board.banners.length}/{board.rules.mostBanners})</h2>
          </div>
        </div>
        <ul className="bn-notes">
          <li>Ảnh ở màn đăng nhập (trước khi đăng nhập) là <strong>banner đầu tiên đang hiện</strong>; không có banner nào hiện thì là ô màu xám.</li>
          <li>Thứ tự chỉ gần đúng: sảnh xếp ảnh theo thứ tự tải xong, ảnh nhỏ có thể lên trước.</li>
          <li>Sảnh tự chuyển banner mỗi khoảng 7 giây; người chơi vuốt để xem banner kế.</li>
        </ul>

        {board.banners.length === 0 ? (
          <div className="bn-void">
            <span className="bn-void-orb"><Icon name="image" /></span>
            <strong>Chưa có banner nào</strong>
            <span>Sảnh đang dùng ảnh mặc định. Thêm banner đầu tiên ở trên.</span>
          </div>
        ) : (
          <ol className="bn-list">
            {board.banners.map((banner, i) => (
              <BannerRow
                key={`${banner.id}-${banner.imageHash}-${banner.updatedAt ?? ''}`}
                banner={banner}
                index={i}
                count={board.banners.length}
                firstShowing={showing[0]?.id === banner.id}
                rules={board.rules}
                openGames={openGames}
                busy={busy}
                act={act}
                say={say}
              />
            ))}
          </ol>
        )}
      </section>

      {toast && <div className={`bn-toast ${toast.tone}`} role="status">{toast.text}</div>}
    </div>
  )
}

type Act = (run: () => Promise<api.Result<{ id: number }>>, done: string) => Promise<boolean>

// The picture chosen on this machine, read here before it is sent: its size and sides, drawn into the lobby's frame on a canvas (the
// admin site's CSP takes no blob: or data: picture; a canvas fed by createImageBitmap needs none).
function useLocalPicture(): [File | null, { width: number; height: number } | null, string | null, (file: File | null) => void, RefObject<HTMLCanvasElement | null>] {
  const [file, setFile] = useState<File | null>(null)
  const [sides, setSides] = useState<{ width: number; height: number } | null>(null)
  const [problem, setProblem] = useState<string | null>(null)
  const canvas = useRef<HTMLCanvasElement>(null)

  const choose = useCallback((next: File | null) => {
    setFile(next)
    setSides(null)
    setProblem(null)
    if (!next) return
    if (next.type !== 'image/png' && next.type !== 'image/jpeg') {
      setProblem('not_an_image')
      return
    }
    void createImageBitmap(next)
      .then((bitmap) => {
        setSides({ width: bitmap.width, height: bitmap.height })
        const c = canvas.current
        const g = c?.getContext('2d')
        if (c && g) {
          g.clearRect(0, 0, c.width, c.height)
          g.drawImage(bitmap, 0, 0, c.width, c.height)
        }
        bitmap.close()
      })
      .catch(() => setProblem('unreadable'))
  }, [])

  return [file, sides, problem, choose, canvas]
}

// Why a picture chosen here cannot be a banner, or null: its kind, its size, whether the browser can draw it, its sides.
async function localProblem(rules: LobbyBannerRules, file: File): Promise<string | null> {
  if (file.type !== 'image/png' && file.type !== 'image/jpeg') return 'not_an_image'
  if (file.size > rules.mostBytes) return 'too_large'
  try {
    const bitmap = await createImageBitmap(file)
    const { width, height } = bitmap
    bitmap.close()
    return width < rules.leastSide || height < rules.leastSide || width > rules.mostSide || height > rules.mostSide ? 'bad_size' : null
  } catch {
    return 'unreadable'
  }
}

function PictureChecks({ rules, bytes, width, height }: { rules: LobbyBannerRules; bytes: number; width: number; height: number }): ReactNode {
  const tooBig = bytes > rules.mostBytes
  const heavy = !tooBig && bytes > rules.heavyBytes
  const badSides = width < rules.leastSide || height < rules.leastSide || width > rules.mostSide || height > rules.mostSide
  const off = !badSides && offFrame(rules, width, height)
  return (
    <div className="bn-checks">
      <span className="bn-tag">{width} × {height} · {kb(bytes)}</span>
      {tooBig && <span className="bn-tag bad">Quá 2 MB — không lưu được</span>}
      {heavy && <span className="bn-tag warn">Trên 500 KB — điện thoại tải chậm</span>}
      {badSides && <span className="bn-tag bad">Cạnh phải 100–2048 px</span>}
      {off && <span className="bn-tag warn">Lệch tỉ lệ khung — ảnh sẽ bị kéo giãn</span>}
    </div>
  )
}

function AddCard({ rules, full, busy, act, say }: { rules: LobbyBannerRules; full: boolean; busy: boolean; act: Act; say: Say }): ReactNode {
  const [file, sides, problem, choose, canvas] = useLocalPicture()
  const input = useRef<HTMLInputElement>(null)
  const blocked = !file || !sides || problem !== null || file.size > rules.mostBytes

  async function add(): Promise<void> {
    if (!file) return
    if (await act(() => api.addLobbyBanner(file), 'Đã thêm banner (đang tắt). Chọn lệnh bấm rồi bật nó lên.')) {
      choose(null)
      if (input.current) input.current.value = ''
    }
  }

  return (
    <section className="bn-card">
      <div className="bn-ctitle">
        <div>
          <span className="bn-kicker">Bước 1</span>
          <h2>Thêm banner</h2>
        </div>
      </div>
      <div className="bn-add">
        <div className={`bn-frame${file && sides ? ' filled' : ''}`}>
          <canvas ref={canvas} width={rules.frameWidth} height={rules.frameHeight} />
          {!(file && sides) && <span>Khung {rules.frameWidth} × {rules.frameHeight}</span>}
        </div>
        <div className="bn-add-side">
          <p className="bn-hint">
            Ảnh <strong>PNG hoặc JPEG</strong>, khuyến nghị <strong>{rules.suggestedWidth} × {rules.suggestedHeight} px</strong> (gấp đôi khung
            {' '}{rules.frameWidth} × {rules.frameHeight} của sảnh; ảnh luôn bị kéo giãn cho vừa khung). Tối đa 2 MB; nên dưới 500 KB để điện
            thoại tải nhanh.
          </p>
          <input
            ref={input}
            type="file"
            accept="image/png,image/jpeg"
            className="bn-file"
            onChange={(e) => choose(e.target.files?.[0] ?? null)}
          />
          {file && sides && <PictureChecks rules={rules} bytes={file.size} width={sides.width} height={sides.height} />}
          {problem && <p className="bn-warn">{errorText(problem)}</p>}
          <button
            className="bn-primary"
            disabled={busy || full || blocked}
            onClick={() => (full ? say('fail', errorText('full')) : void add())}
          >
            {busy ? <span className="bn-spin" aria-hidden="true" /> : <Icon name="image" />} {full ? 'Đã đủ 10 banner' : 'Tải ảnh lên'}
          </button>
        </div>
      </div>
    </section>
  )
}

function SupportCard({ board, busy, act }: { board: LobbyBannerBoard; busy: boolean; act: Act }): ReactNode {
  const [chat, setChat] = useState(board.support.chatUrl ?? '')
  const [vip, setVip] = useState(board.support.vipChatUrl ?? '')
  const changed = chat.trim() !== (board.support.chatUrl ?? '') || vip.trim() !== (board.support.vipChatUrl ?? '')

  return (
    <section className="bn-card">
      <div className="bn-ctitle">
        <div>
          <span className="bn-kicker">Nút chat ở sảnh</span>
          <h2>Link CSKH</h2>
        </div>
      </div>
      <label className="bn-field">
        <span>Link CSKH thường</span>
        <input value={chat} maxLength={board.rules.mostLinkLength + 20} onChange={(e) => setChat(e.target.value)} placeholder="https://…" />
      </label>
      <label className="bn-field">
        <span>Link CSKH cho người chơi VIP</span>
        <input value={vip} maxLength={board.rules.mostLinkLength + 20} onChange={(e) => setVip(e.target.value)} placeholder="Để trống = dùng link thường" />
      </label>
      <ul className="bn-notes">
        <li>Người có nhãn VIP mở link VIP; để trống thì họ mở link thường.</li>
        <li>Chưa đặt link nào thì bấm nút chat chỉ tải lại trang (hành vi gốc của client).</li>
        <li>Bấm nút là rời trang game sang link; đổi link có hiệu lực khi người chơi mở lại trang.</li>
      </ul>
      {board.support.updatedAt && (
        <p className="bn-meta">Sửa lần cuối {vnText(board.support.updatedAt)} bởi {board.support.updatedBy?.replace(/^admin:/, '')}</p>
      )}
      <button className="bn-primary" disabled={busy || !changed} onClick={() => void act(() => api.setLobbySupport(chat, vip), 'Đã lưu link CSKH.')}>
        {busy ? <span className="bn-spin" aria-hidden="true" /> : <Icon name="check" />} Lưu link
      </button>
    </section>
  )
}

function BannerRow(props: {
  banner: LobbyBanner
  index: number
  count: number
  firstShowing: boolean
  rules: LobbyBannerRules
  openGames: Map<number, boolean>
  busy: boolean
  act: Act
  say: Say
}): ReactNode {
  const { banner, index, count, firstShowing, rules, openGames, busy, act, say } = props
  const [action, setAction] = useState(banner.action)
  const [link, setLink] = useState(banner.link ?? '')
  const [gameId, setGameId] = useState<number | null>(banner.gameId)
  const [startsAt, setStartsAt] = useState(toVnInput(banner.startsAt))
  const [endsAt, setEndsAt] = useState(toVnInput(banner.endsAt))
  const [confirming, setConfirming] = useState(false)
  const replace = useRef<HTMLInputElement>(null)

  const lobbyGames = rules.lobbyGames.filter((g) => openGames.has(g))
  const settings = (enabled: boolean): api.LobbyBannerSettings => ({
    action,
    link: action === 1 ? link.trim() : null,
    gameId: action === 2 ? gameId : null,
    enabled,
    startsAt: fromVnInput(startsAt),
    endsAt: fromVnInput(endsAt),
  })
  // The switch turns the banner AS SAVED on or off: an edit not saved yet never goes live through it, nor blocks it.
  const saved = (enabled: boolean): api.LobbyBannerSettings => ({
    action: banner.action,
    link: banner.link,
    gameId: banner.gameId,
    enabled,
    startsAt: banner.startsAt,
    endsAt: banner.endsAt,
  })
  const dirty =
    action !== banner.action ||
    (action === 1 && link.trim() !== (banner.link ?? '')) ||
    (action === 2 && gameId !== banner.gameId) ||
    startsAt !== toVnInput(banner.startsAt) ||
    endsAt !== toVnInput(banner.endsAt)
  const incomplete = (action === 1 && !link.trim().startsWith('https://')) || (action === 2 && gameId === null)
  const now = Date.now()
  const state = !banner.enabled
    ? { tone: 'off', text: 'Đang tắt' }
    : banner.showing
      ? { tone: 'on', text: 'Đang hiện' }
      : banner.startsAt && Date.parse(banner.startsAt) > now
        ? { tone: 'wait', text: `Hiện từ ${vnText(banner.startsAt)}` }
        : { tone: 'off', text: 'Đã hết giờ' }
  const closedGame = banner.action === 2 && banner.gameId !== null && openGames.get(banner.gameId) === false

  async function changeImage(file: File | null): Promise<void> {
    if (!file) return
    // Checked here first, as "Thêm banner" is: a picture the browser cannot draw would stop the lobby's carousel (it moves on only
    // once every picture loaded). The server reads the header only.
    const problem = await localProblem(rules, file)
    if (problem) {
      say('fail', errorText(problem))
    } else {
      await act(() => api.setLobbyBannerImage(banner.id, file), 'Đã thay ảnh.')
    }
    if (replace.current) replace.current.value = ''
  }

  return (
    <li className={`bn-row ${state.tone}`}>
      <div className="bn-row-pic">
        <span className="bn-row-no">{index + 1}</span>
        <div className="bn-frame small filled">
          <img src={api.lobbyBannerImageUrl(banner)} alt={`Banner ${index + 1}`} />
        </div>
        <PictureChecks rules={rules} bytes={banner.bytes} width={banner.width} height={banner.height} />
      </div>

      <div className="bn-row-body">
        <div className="bn-row-head">
          <span className={`bn-state ${state.tone}`}>{state.text}</span>
          {firstShowing && <span className="bn-tag gold">Ảnh màn đăng nhập</span>}
          {closedGame && <span className="bn-tag warn">Game này đang đóng</span>}
          <span className="bn-meta">#{banner.id} · {vnText(banner.updatedAt ?? banner.createdAt)} · {(banner.updatedBy ?? banner.createdBy).replace(/^admin:/, '')}</span>
        </div>

        <div className="bn-form">
          <label className="bn-field">
            <span>Khi bấm vào banner</span>
            <select value={action} onChange={(e) => setAction(Number(e.target.value))}>
              {ACTIONS.map((a) => <option key={a.value} value={a.value}>{a.label}</option>)}
            </select>
          </label>
          {action === 1 && (
            <label className="bn-field">
              <span>Link (https://…) — bấm là rời trang game</span>
              <input value={link} maxLength={rules.mostLinkLength + 20} onChange={(e) => setLink(e.target.value)} placeholder="https://…" />
            </label>
          )}
          {action === 2 && (
            <label className="bn-field">
              <span>Game</span>
              <select value={gameId ?? ''} onChange={(e) => setGameId(e.target.value ? Number(e.target.value) : null)}>
                <option value="">— Chọn game —</option>
                {lobbyGames.map((g) => (
                  <option key={g} value={g}>{NAMES[g] ?? `Game ${g}`} ({g}){openGames.get(g) === false ? ' — đang đóng' : ''}</option>
                ))}
              </select>
            </label>
          )}
          {action === 5 && (
            <p className="bn-hint">Sảnh tự ẩn banner này với người đã kích hoạt số điện thoại hoặc có số dư trên 100.000.</p>
          )}
          <div className="bn-window">
            <label className="bn-field">
              <span>Hiện từ (giờ VN, để trống = ngay)</span>
              <input type="datetime-local" value={startsAt} onChange={(e) => setStartsAt(e.target.value)} />
            </label>
            <label className="bn-field">
              <span>Đến (để trống = mãi)</span>
              <input type="datetime-local" value={endsAt} onChange={(e) => setEndsAt(e.target.value)} />
            </label>
          </div>
        </div>

        <div className="bn-row-actions">
          <button className="bn-primary small" disabled={busy || !dirty || incomplete} onClick={() => void act(() => api.updateLobbyBanner(banner.id, settings(banner.enabled)), 'Đã lưu banner.')}>
            <Icon name="check" /> Lưu
          </button>
          <button
            className={`bn-switch${banner.enabled ? ' on' : ''}`}
            role="switch"
            aria-checked={banner.enabled}
            title={banner.enabled ? 'Đang bật — bấm để tắt' : 'Đang tắt — bấm để bật'}
            disabled={busy}
            onClick={() => void act(() => api.updateLobbyBanner(banner.id, saved(!banner.enabled)), banner.enabled ? 'Đã tắt banner.' : 'Đã bật banner.')}
          >
            <i />
          </button>
          <button className="bn-icon-btn" title="Lên" disabled={busy || index === 0} onClick={() => void act(() => api.moveLobbyBanner(banner.id, true), 'Đã đổi thứ tự.')}>↑</button>
          <button className="bn-icon-btn" title="Xuống" disabled={busy || index === count - 1} onClick={() => void act(() => api.moveLobbyBanner(banner.id, false), 'Đã đổi thứ tự.')}>↓</button>
          <label className="bn-ghost">
            Thay ảnh
            <input ref={replace} type="file" accept="image/png,image/jpeg" hidden onChange={(e) => void changeImage(e.target.files?.[0] ?? null)} />
          </label>
          {confirming ? (
            <span className="bn-confirm">
              Xoá banner này?
              <button className="bn-ghost danger" disabled={busy} onClick={() => void act(() => api.deleteLobbyBanner(banner.id), 'Đã xoá banner.').then(() => setConfirming(false))}>Xoá</button>
              <button className="bn-ghost" onClick={() => setConfirming(false)}>Không</button>
            </span>
          ) : (
            <button className="bn-ghost danger" disabled={busy} onClick={() => setConfirming(true)}>Xoá</button>
          )}
        </div>
      </div>
    </li>
  )
}
