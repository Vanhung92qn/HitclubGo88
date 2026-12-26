import { useCallback, useEffect, useMemo, useRef, useState } from 'react'
import type { ReactNode, RefObject } from 'react'
import { Icon } from './icons'
import * as api from './api'
import type { LobbyBanner, LobbyBannerBoard, LobbyBannerRules } from './api'
import './banners.css'

// "Banner sảnh" (V530, V831; the owner 2026-12-26, ticket 01 of batch 4): the banners the Hitclub and Go88 lobby shows, changed here with no
// client build. A banner is uploaded OFF, given what a tap does, then turned on. The clients read the profile once, as the page loads, so a
// change reaches a player at their next load. Every player-facing word below is the client's own — this page adds none.
//
// The live-chat links of V531 are not here: for these two portals the lead's "Mùa & link sảnh" page holds them (the endpoint stays for
// Sunwin's line, which no portal of this repo serves).

// What a tap does, as game.lobby_banner.tap stores it (Platform.Infrastructure.Lobby.BannerTap). `where` is where the player lands, in the
// client's own words; `arg` names the field the tap needs.
type TapArg = 'none' | 'link' | 'tile' | 'setting'

const TAPS: { value: number; label: string; where: string; arg: TapArg }[] = [
  { value: 0, label: 'Không làm gì', where: 'Bấm vào banner không mở gì cả.', arg: 'none' },
  { value: 1, label: 'Mở link ngoài', where: 'Rời trang game sang địa chỉ đã đặt. Chỉ lệnh này mới bấm được khi chưa đăng nhập.', arg: 'link' },
  { value: 2, label: 'Mở game ở sảnh', where: 'Vào thẳng game, như bấm ô game đó ở sảnh.', arg: 'tile' },
  { value: 3, label: 'Mở nạp tiền', where: 'Popup Nạp, ở tab mặc định của client.', arg: 'none' },
  { value: 4, label: 'Mở thông tin tài khoản', where: 'Popup thông tin người chơi, tab đầu.', arg: 'none' },
  { value: 5, label: 'Mở hộp thư', where: 'Hộp thư sau nút chuông trên cùng.', arg: 'none' },
  { value: 6, label: 'Mở lịch sử cược', where: 'Bảng lịch sử cược.', arg: 'none' },
  { value: 7, label: 'Mở sảnh hũ', where: 'Danh sách hũ ở menu sảnh.', arg: 'none' },
  { value: 8, label: 'Mở két sắt', where: 'Popup Két sắt.', arg: 'none' },
  { value: 9, label: 'Mở đua top Tài Xỉu', where: 'Vào Tài Xỉu và mở bảng đua top của nó.', arg: 'none' },
  { value: 10, label: 'Mở sự kiện', where: 'Bảng sự kiện (tab thứ ba của popup nhiệm vụ).', arg: 'none' },
  { value: 11, label: 'Mở nhiệm vụ hằng ngày', where: 'Nhiệm vụ hằng ngày. Client chỉ mở cho người có số dư ≤ mốc VIP (1.000.000).', arg: 'none' },
  { value: 12, label: 'Mở nhiệm vụ chung', where: 'Nhiệm vụ chung. Cũng chỉ mở cho người có số dư ≤ mốc VIP.', arg: 'none' },
  { value: 13, label: 'Mở kích hoạt số điện thoại', where: 'Popup kích hoạt số điện thoại.', arg: 'none' },
  { value: 14, label: 'Mở menu hỗ trợ', where: 'Menu ba gạch trên cùng (CSKH, hotline…).', arg: 'none' },
  { value: 15, label: 'Mở trang cá nhân', where: 'Popup sau nút avatar.', arg: 'none' },
  { value: 16, label: 'Mở popup tải app', where: 'Popup "Tải app" trong game.', arg: 'none' },
  { value: 17, label: 'Mở cài đặt', where: 'Popup Cài đặt, cuộn tới đúng mục đã chọn.', arg: 'setting' },
]

const tapOf = (value: number): (typeof TAPS)[number] | undefined => TAPS.find((t) => t.value === value)

// The settings popup's keys (PopupSetting.ts:27-32), in the client's own labels.
const SETTINGS: Record<string, string> = {
  passcode: 'Mã bảo vệ (passcode)',
  autoReady: 'Tự động sẵn sàng',
  trustDevice: 'Thiết bị tin cậy',
  blockPublicChat: 'Chặn chat bàn chung',
  newSortMauBinh: 'Xếp bài mới (Mậu Binh)',
  blockLoginWeb: 'Chặn đăng nhập web',
}

// The lobby tiles a tap may open, by the id both clients use, grouped as the dropdown shows them. An id the server offers and this table
// does not name is offered by its id alone.
const TILES: { group: string; items: Record<string, string> }[] = [
  {
    group: 'Game bài · game bàn',
    items: {
      vgcg_11: 'Tiến Lên Miền Nam',
      vgcg_1: 'Tiến Lên Đếm Lá',
      vgcg_2: 'Sâm Lốc',
      vgcg_4: 'Mậu Binh',
      vgcg_5: 'Liêng',
      vgcg_6: 'Poker',
      vgcg_7: 'Xì Tố',
      vgcg_8: 'Phỏm',
      vgcg_9: 'Xóc Đĩa',
      vgcg_14: 'Bầu Cua',
      vgcg_15: 'Cào Rùa',
      vgcg_18: 'Catte',
      ktc_7994: 'Xì Dách',
    },
  },
  {
    group: 'Mini game',
    items: {
      vgmn_100: 'Tài Xỉu',
      vgmn_101: 'Tài Xỉu MD5',
      vgmn_199: 'Mini Poker',
      vgmn_202: 'Kim Cương',
      vgmn_206: 'Trên Dưới',
      vgmn_221: 'Aviator',
      vgmn_97: 'Bầu Cua Bonus',
      vgmn_99: 'Bát Môn',
      vgmn_89: 'Tam Hoa',
      vgmn_88: 'Hắc Hồng',
      vgmn_98: 'Rulet Nga',
      vgmn_203: 'Long Tứ',
      vgmn_230: 'Đào Vàng',
      vgmn_224: 'Mèo Tài Lộc',
      vgmn_108: 'Bầu Cua Live',
      ktmn_5998: 'Bầu Cua Mini',
      vgnb_1002: 'Number Game',
      mn_1005: 'Lô Đề Siêu Tốc MD5',
      vgld_1005: 'Lô Đề',
      vgkn_1003: 'Keno',
    },
  },
  {
    group: 'Slot · game một người',
    items: {
      vgs_204: 'Thần Tài',
      vgs_218: 'Tây Du Ký',
      vgs_270: 'Plinko',
      ktf_1999: 'Bắn Cá',
      'gp-slot-aztec': 'Aztec',
      kts_9697: 'Thỏ Quà Đường',
      kts_9710: 'Nhịp Điệu Sân Cỏ',
      kts_9809: 'Khủng Long',
      kts_9831: 'Wukong',
      kts_9848: 'Linh Châu Ất Tỵ',
      kts_9906: 'Tết Mèo Ú',
      kts_9968: 'Fortune Gong',
      kts_9985: 'The Witcher',
      kts_9987: '5 Dragon',
      kts_9988: 'Ai Cập',
      kts_9991: 'Tứ Linh',
      kts_9998: 'AKTV',
      kts_9999: 'Siêu Thị Thần Tài',
    },
  },
  {
    group: 'Live · trang ngoài game',
    items: {
      'qs_txgo-101': 'Tài Xỉu Live',
      'qs_xocdia-102': 'Xóc Đĩa Live',
      lctp_baccarat_77779: 'Baccarat Long Bảo',
      lctp_xocdia_77786: 'Xóc Đĩa Bigwin',
      lcvv_10011: 'Livestream',
      ktrng_3919: 'Rồng Hổ',
      ktrng_3932: 'Sicbo Super',
      ktrng_3997: 'Baccarat',
      ktrng_3998: 'Sicbo',
      sb_volta: 'Volta',
      sb_cockfight: 'Đá Gà',
      sbt_1000: 'Thể thao A',
      sbt_1004: 'Sportsbook',
      bop_1: 'Thể thao O',
    },
  },
]

const ERRORS: Record<string, string> = {
  empty: 'Tệp rỗng.',
  not_an_image: 'Không phải ảnh PNG hay JPEG.',
  unreadable: 'Ảnh hỏng, không đọc được kích thước.',
  bad_size: 'Mỗi cạnh ảnh phải từ 100 đến 2048 điểm ảnh.',
  too_large: 'Ảnh lớn hơn 2 MB.',
  full: 'Đã đủ 10 banner. Xoá bớt một cái trước.',
  link_not_https: 'Link phải bắt đầu bằng https:// và không có dấu cách.',
  link_too_long: 'Link dài quá 500 ký tự.',
  not_a_lobby_tile: 'Game này không mở được từ banner (sảnh của client không có ô đó).',
  not_a_setting: 'Mục cài đặt này client không có.',
  takes_no_argument: 'Lệnh bấm này không nhận tham số.',
  bad_tap: 'Lệnh bấm không hợp lệ.',
  bad_window: 'Giờ kết thúc phải sau giờ bắt đầu.',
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

const tileName = (id: string | null): string => {
  if (!id) return '—'
  for (const g of TILES) {
    if (g.items[id]) return g.items[id]
  }
  return id
}

// What a saved banner does, in one line — the stage shows it.
function tapText(banner: LobbyBanner): string {
  const tap = tapOf(banner.tap)
  if (!tap) return `Lệnh ${banner.tap}`
  if (tap.arg === 'link') return `Mở link ${banner.tapArg ?? ''}`
  if (tap.arg === 'tile') return `Mở ${tileName(banner.tapArg)}`
  if (tap.arg === 'setting') return `Mở cài đặt · ${SETTINGS[banner.tapArg ?? ''] ?? banner.tapArg}`
  return tap.label
}

type Say = (tone: 'ok' | 'fail', text: string) => void

export default function Banners({ onExpired }: { onExpired: () => void }): ReactNode {
  const [board, setBoard] = useState<LobbyBannerBoard | null>(null)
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
  const drawn = showing.slice(0, board.rules.mostShown)
  const dropped = showing.length - drawn.length

  return (
    <div className="bn">
      <header className="bn-hero">
        <div>
          <span className="bn-kicker">Sảnh game</span>
          <h1>Banner sảnh</h1>
          <p className="bn-hint">
            Banner hiện ở sảnh sau khi người chơi đăng nhập. Client đọc cấu hình <strong>một lần lúc tải trang</strong>, nên thêm, sửa, tắt,
            xoá ở đây có hiệu lực khi người chơi tải lại game — không cần build lại client.
          </p>
        </div>
        <div className="bn-kpis">
          <div className="bn-kpi good"><strong>{drawn.length}</strong><span>sảnh đang vẽ</span></div>
          <div className={`bn-kpi${dropped > 0 ? ' warn' : ''}`}><strong>{showing.length}</strong><span>bật &amp; đúng giờ</span></div>
          <div className="bn-kpi"><strong>{board.banners.length}/{board.rules.mostBanners}</strong><span>đã tải lên</span></div>
        </div>
      </header>

      {dropped > 0 && (
        <p className="bn-alarm" role="status">
          <Icon name="alert" /> Sảnh chỉ vẽ được <strong>{board.rules.mostShown}</strong> banner. {dropped} banner cuối đang bật nhưng người
          chơi không thấy — tắt bớt hoặc đổi thứ tự.
        </p>
      )}

      <div className="bn-grid">
        <Stage banners={drawn} rules={board.rules} empty={board.banners.length === 0} />
        <AddCard rules={board.rules} full={board.banners.length >= board.rules.mostBanners} busy={busy} act={act} say={say} />
      </div>

      <section className="bn-card bn-wide">
        <div className="bn-ctitle">
          <div>
            <span className="bn-kicker">Theo thứ tự hiện ở sảnh</span>
            <h2>Các banner ({board.banners.length}/{board.rules.mostBanners})</h2>
          </div>
        </div>
        <ul className="bn-notes">
          <li>Không banner nào đang hiện thì sảnh quay về <strong>bốn banner mặc định của bản phát hành</strong> (ảnh nhúng sẵn trong server).</li>
          <li>Sảnh tự chuyển banner mỗi 7 giây; người chơi vuốt để xem banner kế.</li>
          <li>Ảnh luôn bị <strong>kéo giãn</strong> cho vừa khung {board.rules.frameWidth} × {board.rules.frameHeight} của sảnh.</li>
        </ul>

        {board.banners.length === 0 ? (
          <div className="bn-void">
            <span className="bn-void-orb"><Icon name="image" /></span>
            <strong>Chưa có banner nào</strong>
            <span>Sảnh đang dùng bốn banner mặc định. Thêm banner đầu tiên ở trên.</span>
          </div>
        ) : (
          <ol className="bn-list">
            {board.banners.map((banner, i) => (
              <BannerRow
                key={`${banner.id}-${banner.imageHash}-${banner.updatedAt ?? ''}`}
                banner={banner}
                index={i}
                count={board.banners.length}
                drawn={drawn.some((b) => b.id === banner.id)}
                rules={board.rules}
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

// The lobby's own carousel, as the player sees it: the banners drawn now, in order, changing every 7 s as the client does. It stops while
// the tab is hidden and when the browser asks for less motion (the dots still move it by hand).
function Stage({ banners, rules, empty }: { banners: LobbyBanner[]; rules: LobbyBannerRules; empty: boolean }): ReactNode {
  const [page, setPage] = useState(0)
  const [running, setRunning] = useState(() => !document.hidden)
  const count = banners.length
  const still = useMemo(() => window.matchMedia('(prefers-reduced-motion: reduce)').matches, [])

  useEffect(() => {
    const onVisible = (): void => setRunning(!document.hidden)
    document.addEventListener('visibilitychange', onVisible)
    return () => document.removeEventListener('visibilitychange', onVisible)
  }, [])

  useEffect(() => {
    if (page >= count) setPage(0)
  }, [count, page])

  useEffect(() => {
    if (!running || still || count < 2) return undefined
    const t = window.setInterval(() => setPage((p) => (p + 1) % count), 7000)
    return () => window.clearInterval(t)
  }, [running, still, count])

  const at = count === 0 ? 0 : Math.min(page, count - 1)
  const current = banners[at]

  return (
    <section className="bn-card bn-stage">
      <div className="bn-ctitle">
        <div>
          <span className="bn-kicker">Người chơi thấy thế này</span>
          <h2>Sân khấu sảnh</h2>
        </div>
        {count > 1 && <span className="bn-tag">{at + 1}/{count}</span>}
      </div>

      <div className="bn-phone">
        <div className="bn-phone-frame">
          {count === 0 ? (
            <div className="bn-phone-void">
              <Icon name="image" />
              <span>{empty ? 'Bốn banner mặc định của bản phát hành' : 'Không banner nào đang hiện — sảnh quay về bốn banner mặc định'}</span>
            </div>
          ) : (
            <div className="bn-track" style={{ transform: `translateX(${at * -100}%)` }}>
              {banners.map((b) => (
                <img key={b.id} className="bn-slide" src={api.lobbyBannerImageUrl(b)} alt={`Banner #${b.id}`} draggable={false} />
              ))}
            </div>
          )}
        </div>
        {count > 1 && (
          <div className="bn-dots">
            {banners.map((b, i) => (
              <button
                key={b.id}
                type="button"
                className={`bn-dot${i === at ? ' on' : ''}`}
                aria-label={`Banner ${i + 1}`}
                aria-current={i === at}
                onClick={() => setPage(i)}
              />
            ))}
          </div>
        )}
      </div>

      {current ? (
        <p className="bn-stage-foot">
          <strong>#{current.id}</strong> · {tapText(current)} · {current.width} × {current.height} · {kb(current.bytes)}
          {offFrame(rules, current.width, current.height) && <span className="bn-tag warn">lệch tỉ lệ khung</span>}
        </p>
      ) : (
        <p className="bn-stage-foot">Khung {rules.frameWidth} × {rules.frameHeight} điểm, ảnh bị kéo giãn cho vừa.</p>
      )}
    </section>
  )
}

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
            {' '}{rules.frameWidth} × {rules.frameHeight} của sảnh). Tối đa 2 MB; nên dưới 500 KB để điện thoại tải nhanh.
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

function BannerRow(props: {
  banner: LobbyBanner
  index: number
  count: number
  drawn: boolean
  rules: LobbyBannerRules
  busy: boolean
  act: Act
  say: Say
}): ReactNode {
  const { banner, index, count, drawn, rules, busy, act, say } = props
  const was = tapOf(banner.tap)?.arg
  const [tap, setTap] = useState(banner.tap)
  const [link, setLink] = useState(was === 'link' ? banner.tapArg ?? '' : '')
  const [tile, setTile] = useState(was === 'tile' ? banner.tapArg ?? '' : '')
  const [setting, setSetting] = useState(was === 'setting' ? banner.tapArg ?? 'passcode' : 'passcode')
  const [startsAt, setStartsAt] = useState(toVnInput(banner.startsAt))
  const [endsAt, setEndsAt] = useState(toVnInput(banner.endsAt))
  const [confirming, setConfirming] = useState(false)
  const replace = useRef<HTMLInputElement>(null)

  const kind = tapOf(tap)?.arg ?? 'none'
  const argument = kind === 'link' ? link.trim() : kind === 'tile' ? tile : kind === 'setting' ? setting : ''
  const settings = (enabled: boolean): api.LobbyBannerTapSettings => ({
    tap,
    argument: argument === '' ? null : argument,
    enabled,
    startsAt: fromVnInput(startsAt),
    endsAt: fromVnInput(endsAt),
  })
  // The switch turns the banner AS SAVED on or off: an edit not saved yet never goes live through it, nor blocks it.
  const saved = (enabled: boolean): api.LobbyBannerTapSettings => ({
    tap: banner.tap,
    argument: banner.tapArg,
    enabled,
    startsAt: banner.startsAt,
    endsAt: banner.endsAt,
  })
  const dirty =
    tap !== banner.tap ||
    (argument === '' ? null : argument) !== banner.tapArg ||
    startsAt !== toVnInput(banner.startsAt) ||
    endsAt !== toVnInput(banner.endsAt)
  const incomplete = (kind === 'link' && !link.trim().startsWith('https://')) || (kind === 'tile' && tile === '')
  const now = Date.now()
  const state = !banner.enabled
    ? { tone: 'off', text: 'Đang tắt' }
    : banner.showing
      ? { tone: 'on', text: 'Đang hiện' }
      : banner.startsAt && Date.parse(banner.startsAt) > now
        ? { tone: 'wait', text: `Hiện từ ${vnText(banner.startsAt)}` }
        : { tone: 'off', text: 'Đã hết giờ' }
  const named = new Set(TILES.flatMap((g) => Object.keys(g.items)))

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
          {banner.showing && !drawn && <span className="bn-tag bad">Sảnh không vẽ — quá {rules.mostShown} banner</span>}
          <span className="bn-meta">#{banner.id} · {vnText(banner.updatedAt ?? banner.createdAt)} · {(banner.updatedBy ?? banner.createdBy).replace(/^admin:/, '')}</span>
        </div>

        <div className="bn-form">
          <label className="bn-field">
            <span>Khi bấm vào banner</span>
            <select value={tap} onChange={(e) => setTap(Number(e.target.value))}>
              {TAPS.map((t) => <option key={t.value} value={t.value}>{t.label}</option>)}
            </select>
          </label>
          {kind === 'link' && (
            <label className="bn-field">
              <span>Link (https://…)</span>
              <input value={link} maxLength={rules.mostLinkLength + 20} onChange={(e) => setLink(e.target.value)} placeholder="https://…" />
            </label>
          )}
          {kind === 'tile' && (
            <label className="bn-field">
              <span>Game</span>
              <select value={tile} onChange={(e) => setTile(e.target.value)}>
                <option value="">— Chọn game —</option>
                {TILES.map((g) => (
                  <optgroup key={g.group} label={g.group}>
                    {Object.keys(g.items)
                      .filter((id) => rules.lobbyTiles.includes(id))
                      .map((id) => <option key={id} value={id}>{g.items[id]}</option>)}
                  </optgroup>
                ))}
                {rules.lobbyTiles.some((id) => !named.has(id)) && (
                  <optgroup label="Ô khác của sảnh">
                    {rules.lobbyTiles.filter((id) => !named.has(id)).map((id) => <option key={id} value={id}>{id}</option>)}
                  </optgroup>
                )}
              </select>
            </label>
          )}
          {kind === 'setting' && (
            <label className="bn-field">
              <span>Mục cài đặt</span>
              <select value={setting} onChange={(e) => setSetting(e.target.value)}>
                {rules.settingKeys.map((k) => <option key={k} value={k}>{SETTINGS[k] ?? k}</option>)}
              </select>
            </label>
          )}
          <p className="bn-where">{tapOf(tap)?.where}</p>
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
          <button
            className="bn-primary small"
            disabled={busy || !dirty || incomplete}
            onClick={() => void act(() => api.setLobbyBannerTap(banner.id, settings(banner.enabled)), 'Đã lưu banner.')}
          >
            <Icon name="check" /> Lưu
          </button>
          <button
            className={`bn-switch${banner.enabled ? ' on' : ''}`}
            role="switch"
            aria-checked={banner.enabled}
            title={banner.enabled ? 'Đang bật — bấm để tắt' : 'Đang tắt — bấm để bật'}
            disabled={busy}
            onClick={() => void act(() => api.setLobbyBannerTap(banner.id, saved(!banner.enabled)), banner.enabled ? 'Đã tắt banner.' : 'Đã bật banner.')}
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
