import { useCallback, useEffect, useRef, useState } from 'react'
import type { FormEvent, ReactNode } from 'react'
import { Icon, IconSprite } from './icons'
import Players from './Players'
import Deposits from './Deposits'
import Withdrawals from './Withdrawals'
import MoneySettings from './MoneySettings'
import Coins from './Coins'
import GiftcodePage from './Giftcode'
import NewsMail from './NewsMail'
import Banners from './Banners'
import Games from './Games'
import GameResultPage from './GameResult'
import AutoLosePage from './AutoLose'
import BauCuaPage from './BauCua'
import RongHoPage from './RongHo'
import TrenDuoiPage from './TrenDuoi'
import BanCaPage from './BanCa'
import BanCaOverviewPage from './BanCaOverview'
import BanCaDesksPage from './BanCaDesks'
import BanCaSessionsPage from './BanCaSessions'
import BanCaStatsPage from './BanCaStats'
import BanCaPlayersPage from './BanCaPlayers'
import XocDiaPage from './XocDia'
import BaccaratPage from './Baccarat'
import RoulettePage from './Roulette'
import XengPage from './Xeng'
import SicboPage from './Sicbo'
import XiDachPage from './XiDach'
import PokerAofPage from './PokerAof'
import ChanPage from './Chan'
import CoUpPage from './CoUp'
import BotsPage from './Bots'
import TelegramBotPage from './TelegramBot'
import OpsAlertsPage from './OpsAlerts'
import BackgroundTasksPage from './BackgroundTasks'
import AuditPage from './Audit'
import MaintenanceSchedulePage from './MaintenanceSchedule'
import MaintenancePage from './Maintenance'
import ServerPage from './Server'
import StepUpDialog from './StepUp'
import KenoPage from './Keno'
import AviatorPage from './Aviator'
import SunRongPage from './SunRong'
import TaiXiuMd5Page from './TaiXiuMd5'
import QilinPage from './Qilin'
import LoDeClassicPage from './LoDeClassic'
import LoDeSieuTocPage from './LoDeSieuToc'
import MiniSlotPage from './MiniSlot'
import SlotOverviewPage from './SlotOverview'
import SlotLivePage from './SlotLive'
import SlotHistoryPage from './SlotHistory'
import type { SlotJump } from './SlotHistory'
import SlotStatsPage from './SlotStats'
import SlotPlayersPage from './SlotPlayers'
import SlotJackpotsPage from './SlotJackpots'
import SlotOpsPage from './SlotOps'
import CardDealPage from './CardDeal'
import CardBotsPage from './CardBots'
import CardOverviewPage from './CardOverview'
import CardTablesPage from './CardTables'
import CardRoundsPage from './CardRounds'
import CardStatsPage from './CardStats'
import CardPlayersPage from './CardPlayers'
import CardOperationsPage from './CardOperations'
import * as api from './api'
import type { AdminUser } from './api'

/* ---------------------------------------------------------------------------
   Platform Admin SPA (P8). On load it asks /api/admin/me: logged out shows the
   login screen (password + TOTP, wired to the auth API); logged in shows the
   shell (sidebar + topbar + content) on the locked design template. Phase 1
   builds the dashboard; the other sections are placeholders their phases fill.
   --------------------------------------------------------------------------- */

type Theme = 'light' | 'dark' | 'onedark' | 'system'
const THEME_KEY = 'admin-theme'

function applyTheme(theme: Theme): void {
  if (theme === 'system') {
    document.documentElement.removeAttribute('data-theme')
  } else {
    document.documentElement.setAttribute('data-theme', theme)
  }
  try {
    localStorage.setItem(THEME_KEY, theme)
  } catch {
    /* private mode / blocked storage: the theme simply does not persist */
  }
}

function readTheme(): Theme {
  try {
    const stored = localStorage.getItem(THEME_KEY)
    if (stored === 'light' || stored === 'dark' || stored === 'onedark' || stored === 'system') {
      return stored
    }
  } catch {
    /* ignore */
  }
  const attr = document.documentElement.getAttribute('data-theme')
  return attr === 'dark' || attr === 'onedark' ? attr : 'light'
}

function useTheme(): [Theme, (theme: Theme) => void] {
  const [theme, setThemeState] = useState<Theme>(readTheme)
  const setTheme = useCallback((next: Theme) => {
    applyTheme(next)
    setThemeState(next)
  }, [])
  return [theme, setTheme]
}

const THEME_OPTIONS: ReadonlyArray<{ id: Theme; icon: string; label: string }> = [
  { id: 'light', icon: 'sun', label: 'Sáng (mặc định)' },
  { id: 'dark', icon: 'moon', label: 'Tối' },
  { id: 'onedark', icon: 'palette', label: 'One Dark' },
  { id: 'system', icon: 'monitor', label: 'Theo hệ thống' },
]

function initials(name: string): string {
  const letters = name.replace(/[^a-z0-9]/gi, '')
  return (letters.slice(0, 2) || 'AD').toUpperCase()
}

export default function App(): ReactNode {
  const [user, setUser] = useState<AdminUser | null | 'loading' | 'retrying'>('loading')

  // Only the server saying the session is gone (401) shows the login form. A refusal for load (429), a server error or a
  // lost connection says nothing about the session: ask again, a little later each time.
  useEffect(() => {
    let alive = true
    let tries = 0
    let timer: number | undefined
    const later = (): void => {
      setUser('retrying')
      tries += 1
      timer = window.setTimeout(ask, Math.min(15_000, 2_000 * tries))
    }
    const ask = (): void => {
      api.me().then(
        (result) => {
          if (!alive) return
          if (result.ok) setUser(result.value)
          else if (result.status === 401) setUser(null)
          else later()
        },
        () => {
          if (alive) later()
        },
      )
    }
    ask()
    return () => {
      alive = false
      window.clearTimeout(timer)
    }
  }, [])

  return (
    <>
      <IconSprite />
      {user === 'loading' ? null : user === 'retrying' ? (
        <Reconnecting />
      ) : user === null ? (
        <Login onSignedIn={setUser} />
      ) : (
        <Shell user={user} onSignedOut={() => setUser(null)} />
      )}
    </>
  )
}

function Reconnecting(): ReactNode {
  return (
    <main className="login-wrap">
      <section className="login-card" role="status" aria-live="polite">
        <div className="login-head">
          <div className="brand-mark">P</div>
          <h1 className="t-display">Trang quản trị</h1>
          <p className="t-sub">Đang kết nối lại máy chủ…</p>
        </div>
      </section>
    </main>
  )
}

const LOGIN_ERRORS: Record<string, string> = {
  invalid_credentials: 'Tên đăng nhập, mật khẩu hoặc mã TOTP không đúng.',
  throttled: 'Quá nhiều lần thử. Vui lòng đợi rồi đăng nhập lại.',
  bad_request: 'Yêu cầu không hợp lệ.',
}

function Login({ onSignedIn }: { onSignedIn: (user: AdminUser) => void }): ReactNode {
  const [theme, setTheme] = useTheme()
  const [username, setUsername] = useState('')
  const [password, setPassword] = useState('')
  const [totp, setTotp] = useState('')
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')
  const [version, setVersion] = useState('…')

  useEffect(() => {
    let alive = true
    api.buildRevision().then((revision) => {
      if (alive) {
        setVersion(revision)
      }
    })
    return () => {
      alive = false
    }
  }, [])

  async function submit(event: FormEvent<HTMLFormElement>): Promise<void> {
    event.preventDefault()
    if (busy) {
      return
    }
    setBusy(true)
    setError('')
    const result = await api.login(username.trim(), password, totp)
    if (result.ok) {
      onSignedIn(result.value)
      return
    }
    setError(LOGIN_ERRORS[result.error] ?? 'Không đăng nhập được. Vui lòng thử lại.')
    setPassword('')
    setTotp('')
    setBusy(false)
  }

  return (
    <>
      <div className="theme-toggle" role="group" aria-label="Chọn giao diện">
        {THEME_OPTIONS.slice(0, 3).map((option) => (
          <button
            key={option.id}
            type="button"
            className={theme === option.id ? 'on' : ''}
            aria-label={option.label}
            aria-pressed={theme === option.id}
            onClick={() => setTheme(option.id)}
          >
            <Icon name={option.icon} />
          </button>
        ))}
      </div>

      <main className="login-wrap">
        <section className="login-card">
          <div className="login-head">
            <div className="brand-mark">P</div>
            <h1 className="t-display">Trang quản trị</h1>
            <p className="t-sub">Đăng nhập bằng mật khẩu + mã TOTP</p>
          </div>

          <form className="login-form" onSubmit={submit}>
            <div className="field">
              <label htmlFor="username">Tên đăng nhập</label>
              <div className="input-ic">
                <Icon name="user" />
                <input
                  id="username"
                  className="input"
                  autoComplete="username"
                  placeholder="admingame"
                  value={username}
                  onChange={(e) => setUsername(e.target.value)}
                  required
                />
              </div>
            </div>

            <div className="field">
              <label htmlFor="password">Mật khẩu</label>
              <div className="input-ic">
                <Icon name="lock" />
                <input
                  id="password"
                  className="input"
                  type="password"
                  autoComplete="current-password"
                  placeholder="••••••••"
                  value={password}
                  onChange={(e) => setPassword(e.target.value)}
                  required
                />
              </div>
            </div>

            <div className="field">
              <label htmlFor="totp">Mã TOTP</label>
              <input
                id="totp"
                className="otp"
                inputMode="numeric"
                autoComplete="one-time-code"
                maxLength={6}
                placeholder="••••••"
                value={totp}
                onChange={(e) => setTotp(e.target.value.replace(/\D/g, ''))}
                required
              />
            </div>

            {error ? (
              <p className="login-note" role="alert">
                {error}
              </p>
            ) : null}

            <button type="submit" className="btn primary block" disabled={busy}>
              <span className="sheen" />
              {busy ? 'Đang đăng nhập…' : 'Đăng nhập'}
            </button>
          </form>

          <div className="login-foot">build: {version}</div>
        </section>
      </main>
    </>
  )
}

type View = 'dashboard' | 'players' | 'games' | 'result' | 'taixiumd5' | 'autolose' | 'cardoverview' | 'cardtables' | 'cardrounds' | 'cardstats' | 'cardplayers' | 'cardops' | 'carddeal' | 'cardbots' | 'baucua' | 'xocdia' | 'rongho' | 'trenduoi' | 'banca' | 'bancaoverview' | 'bancadesks' | 'bancasessions' | 'bancastats' | 'bancaplayers' | 'sicbo' | 'xidach' | 'pokeraof' | 'chan' | 'coup' | 'baccarat' | 'roulette' | 'xeng' | 'keno' | 'aviator' | 'sunrong' | 'qilin' | 'lode' | 'lodesieutoc' | 'minislot' | 'slotoverview' | 'slotlive' | 'slothistory' | 'slotstats' | 'slotplayers' | 'slotjackpots' | 'slotops' | 'deposits' | 'withdrawals' | 'moneysettings' | 'coins' | 'giftcode' | 'newsmail' | 'banners' | 'reports' | 'bots' | 'telegrambot' | 'maintenance' | 'server' | 'opsalerts' | 'backgroundtasks' | 'maintenanceschedule' | 'audit' | 'settings'

// The "Chỉnh cầu" collapsible group: one page per game, each with that game's set-result / auto-lose / jackpot controls. portalGame: a game
// only some portals serve (docs/cong/README.md §6) — its page shows only where /api/admin/portal-games names it.
const CONTROL: ReadonlyArray<{ view: View; label: string; icon: string; portalGame?: number }> = [
  { view: 'result', label: 'Tài Xỉu', icon: 'dice' },
  { view: 'taixiumd5', label: 'Tài Xỉu MD5', icon: 'dice', portalGame: 2100 },
  { view: 'baucua', label: 'Bầu Cua', icon: 'bug' },
  { view: 'xocdia', label: 'Xóc Đĩa', icon: 'disc' },
  { view: 'rongho', label: 'Rồng Hổ', icon: 'target' },
  { view: 'trenduoi', label: 'Trên Dưới', icon: 'target' },
  { view: 'banca', label: 'Bắn Cá', icon: 'target' },
  { view: 'sicbo', label: 'Sicbo', icon: 'cube' },
  { view: 'xidach', label: 'Xì Hoàng Gia', icon: 'cube' },
  { view: 'pokeraof', label: 'Poker AOF', icon: 'cube' },
  { view: 'chan', label: 'Chắn', icon: 'cube' },
  { view: 'coup', label: 'Cờ Úp', icon: 'cube' },
  { view: 'baccarat', label: 'Baccarat', icon: 'cube' },
  { view: 'roulette', label: 'Roulette', icon: 'target' },
  { view: 'xeng', label: 'Xèng', icon: 'cube' },
  { view: 'keno', label: 'Keno', icon: 'target' },
  { view: 'aviator', label: 'Aviator', icon: 'bolt' },
  { view: 'sunrong', label: 'Sun Rồng', icon: 'target' },
  { view: 'qilin', label: 'Kỳ Lân', icon: 'target' },
  { view: 'lode', label: 'Lô Đề', icon: 'chart' },
  { view: 'lodesieutoc', label: 'Lô Đề Nhanh', icon: 'bolt' },
]

interface NavItem {
  view: View
  icon: string
  label: string
  group: string
}

const NAV: ReadonlyArray<NavItem> = [
  { view: 'dashboard', icon: 'grid', label: 'Bảng điều khiển', group: 'Tổng quan' },
  { view: 'players', icon: 'users', label: 'Người chơi', group: 'Quản lý' },
  { view: 'games', icon: 'dice', label: 'Đóng/mở game', group: 'Quản lý' },
  { view: 'autolose', icon: 'bolt', label: 'Auto thua', group: 'Quản lý' },
  // The players' deposit and withdrawal requests apart, their rules + banks apart, and the admin's own additions and takings (Cộng / trừ xu).
  { view: 'deposits', icon: 'wallet', label: 'Nạp tiền', group: 'Quản lý' },
  { view: 'withdrawals', icon: 'wallet', label: 'Rút tiền', group: 'Quản lý' },
  { view: 'moneysettings', icon: 'cog', label: 'Cài đặt nạp / rút', group: 'Quản lý' },
  { view: 'coins', icon: 'coins', label: 'Cộng / trừ tiền', group: 'Quản lý' },
  { view: 'giftcode', icon: 'key', label: 'Giftcode', group: 'Quản lý' },
  { view: 'newsmail', icon: 'bell', label: 'Tin tức & Thư', group: 'Quản lý' },
  { view: 'banners', icon: 'image', label: 'Banner & CSKH', group: 'Quản lý' },
  { view: 'reports', icon: 'chart', label: 'Báo cáo & P&L', group: 'Quản lý' },
  // The card games' own section (docs/THIET-KE-ADMIN-GAME-BAI.md): everything about the tables in one place.
  { view: 'cardoverview', icon: 'grid', label: 'Tổng quan', group: 'Game bài' },
  { view: 'cardtables', icon: 'play', label: 'Bàn & ván dở', group: 'Game bài' },
  { view: 'cardrounds', icon: 'search', label: 'Lịch sử ván', group: 'Game bài' },
  { view: 'cardstats', icon: 'chart', label: 'Thống kê', group: 'Game bài' },
  { view: 'cardplayers', icon: 'users', label: 'Người chơi', group: 'Game bài' },
  { view: 'cardops', icon: 'cog', label: 'Vận hành', group: 'Game bài' },
  { view: 'cardbots', icon: 'bot', label: 'Bot game bài', group: 'Game bài' },
  { view: 'carddeal', icon: 'trophy', label: 'Can thiệp game bài', group: 'Game bài' },
  // Bắn Cá's own section (docs/THIET-KE-BAN-CA.md §11.2): its day, desks, sessions, statistics, players, and its jackpots and levers —
  // the same page "Chỉnh cầu → Bắn Cá" opens.
  { view: 'slotoverview', icon: 'grid', label: 'Tổng quan', group: 'Slot' },
  { view: 'slotlive', icon: 'play', label: 'Đang chơi', group: 'Slot' },
  { view: 'slothistory', icon: 'search', label: 'Lịch sử lượt / phiên', group: 'Slot' },
  { view: 'slotstats', icon: 'chart', label: 'Thống kê', group: 'Slot' },
  { view: 'slotplayers', icon: 'users', label: 'Người chơi', group: 'Slot' },
  { view: 'slotjackpots', icon: 'trophy', label: 'Hũ', group: 'Slot' },
  { view: 'slotops', icon: 'cog', label: 'Vận hành', group: 'Slot' },
  { view: 'minislot', icon: 'trophy', label: 'Chỉnh cầu & cài đặt', group: 'Slot' },
  { view: 'bancaoverview', icon: 'grid', label: 'Tổng quan', group: 'Bắn Cá' },
  { view: 'bancadesks', icon: 'play', label: 'Bàn đang chơi', group: 'Bắn Cá' },
  { view: 'bancasessions', icon: 'search', label: 'Lịch sử phiên', group: 'Bắn Cá' },
  { view: 'bancastats', icon: 'chart', label: 'Thống kê', group: 'Bắn Cá' },
  { view: 'bancaplayers', icon: 'users', label: 'Người chơi', group: 'Bắn Cá' },
  { view: 'banca', icon: 'trophy', label: 'Hũ & cài đặt', group: 'Bắn Cá' },
  { view: 'bots', icon: 'bot', label: 'Bot & bàn ảo', group: 'Hệ thống' },
  { view: 'telegrambot', icon: 'bell', label: 'Bot Telegram', group: 'Hệ thống' },
  { view: 'maintenance', icon: 'monitor', label: 'Bảo trì', group: 'Hệ thống' },
  { view: 'server', icon: 'server', label: 'Máy chủ', group: 'Hệ thống' },
  { view: 'opsalerts', icon: 'alert', label: 'Cảnh báo vận hành', group: 'Hệ thống' },
  { view: 'backgroundtasks', icon: 'bolt', label: 'Tác vụ nền', group: 'Hệ thống' },
  { view: 'maintenanceschedule', icon: 'lock', label: 'Lịch bảo trì', group: 'Hệ thống' },
  { view: 'audit', icon: 'shield', label: 'Nhật ký kiểm toán', group: 'Hệ thống' },
  { view: 'settings', icon: 'cog', label: 'Cấu hình', group: 'Hệ thống' },
]

function Shell({ user, onSignedOut }: { user: AdminUser; onSignedOut: () => void }): ReactNode {
  const [theme, setTheme] = useTheme()
  const [view, setView] = useState<View>('dashboard')
  const [navOpen, setNavOpen] = useState(false)
  const [collapsed, setCollapsed] = useState(false)
  const [menu, setMenu] = useState<'theme' | 'user' | null>(null)
  const [ctrlOpen, setCtrlOpen] = useState(false)
  // Where a Slot page sends the history: a player, a game, a play to open.
  const [slotJump, setSlotJump] = useState<SlotJump | null>(null)
  // The games only this kind of portal serves (docs/cong/README.md §6): their pages show only when named here.
  const [portalGames, setPortalGames] = useState<readonly number[]>([])
  useEffect(() => {
    let live = true
    api.getPortalGames().then((result) => {
      if (live && result.ok) setPortalGames(result.value)
    }).catch(() => undefined)
    return () => {
      live = false
    }
  }, [])
  const control = CONTROL.filter((c) => c.portalGame === undefined || portalGames.includes(c.portalGame))
  // The players' money requests awaiting a decision (docs/THIET-KE-NAP-RUT.md §8–§9): the deposit and withdrawal counts on their nav items,
  // red — asked every half minute, and told at once by a money page whenever it reads them (api.AWAITING_EVENT: no request of its own).
  const [awaiting, setAwaiting] = useState({ deposits: 0, withdrawals: 0 })
  useEffect(() => {
    const told = (event: Event): void => {
      const counts = (event as CustomEvent<{ deposits?: number; withdrawals?: number }>).detail
      setAwaiting((a) => ({ deposits: counts.deposits ?? a.deposits, withdrawals: counts.withdrawals ?? a.withdrawals }))
    }
    window.addEventListener(api.AWAITING_EVENT, told)
    return () => window.removeEventListener(api.AWAITING_EVENT, told)
  }, [])
  useEffect(() => {
    let live = true
    const ask = (): void => {
      api.getMoneyRequestSettings().then((result) => {
        if (live && result.ok) setAwaiting({ deposits: result.value.awaitingDeposits, withdrawals: result.value.awaitingWithdrawals })
      }).catch(() => undefined)
    }
    ask()
    const timer = setInterval(ask, 30_000)
    return () => {
      live = false
      clearInterval(timer)
    }
  }, [view])
  const rootRef = useRef<HTMLDivElement>(null)

  useEffect(() => {
    document.documentElement.classList.toggle('nav-open', navOpen)
    document.documentElement.classList.toggle('nav-collapsed', collapsed)
    return () => {
      document.documentElement.classList.remove('nav-open', 'nav-collapsed')
    }
  }, [navOpen, collapsed])

  useEffect(() => {
    if (menu === null) {
      return
    }
    function onPointerDown(event: PointerEvent): void {
      if (!(event.target as Element).closest('.dd')) {
        setMenu(null)
      }
    }
    document.addEventListener('pointerdown', onPointerDown)
    return () => document.removeEventListener('pointerdown', onPointerDown)
  }, [menu])

  function go(next: View): void {
    setView(next)
    setNavOpen(false)
  }

  async function signOut(): Promise<void> {
    setMenu(null)
    await api.logout()
    onSignedOut()
  }

  const current = NAV.find((item) => item.view === view) ?? NAV[0]
  const groups = [...new Set(NAV.map((item) => item.group))]
  const role = user.isSuperadmin ? 'Super Admin' : 'Quản trị viên'

  return (
    <div className="app" ref={rootRef}>
      <aside className="sidebar" aria-label="Điều hướng">
        <div className="sidebar-head">
          <a className="brand" href="#" onClick={(e) => { e.preventDefault(); go('dashboard') }}>
            <span className="brand-mark">P</span>
            <span className="brand-text">
              <b>Platform</b>
              <span>Quản trị</span>
            </span>
          </a>
        </div>
        <nav className="sidebar-body">
          {groups.map((group) => (
            <div key={group}>
              <div className="nav-label">{group}</div>
              {NAV.filter((item) => item.group === group).map((item) => (
                <button
                  key={item.view}
                  type="button"
                  className={`nav-item${item.view === view ? ' active' : ''}`}
                  aria-current={item.view === view ? 'page' : undefined}
                  onClick={() => go(item.view)}
                >
                  <Icon name={item.icon} />
                  <span className="nav-text">{item.label}</span>
                  {item.view === 'deposits' && awaiting.deposits > 0 ? <span key={awaiting.deposits} className="nav-badge hot" title="Yêu cầu nạp chờ duyệt">{awaiting.deposits}</span> : null}
                  {item.view === 'withdrawals' && awaiting.withdrawals > 0 ? <span key={awaiting.withdrawals} className="nav-badge hot" title="Yêu cầu rút chờ duyệt">{awaiting.withdrawals}</span> : null}
                </button>
              ))}
              {group === 'Quản lý' ? (
                <>
                  <button
                    type="button"
                    className={`nav-item${CONTROL.some((c) => c.view === view) ? ' active' : ''}`}
                    aria-expanded={ctrlOpen || CONTROL.some((c) => c.view === view)}
                    onClick={() => setCtrlOpen((o) => !o)}
                  >
                    <Icon name="target" />
                    <span className="nav-text">Chỉnh cầu</span>
                    <span style={{ marginLeft: 'auto', opacity: 0.6 }}>{ctrlOpen || CONTROL.some((c) => c.view === view) ? '▾' : '▸'}</span>
                  </button>
                  {ctrlOpen || CONTROL.some((c) => c.view === view)
                    ? control.map((c) => (
                        <button
                          key={c.view}
                          type="button"
                          className={`nav-item${c.view === view ? ' active' : ''}`}
                          aria-current={c.view === view ? 'page' : undefined}
                          onClick={() => go(c.view)}
                          style={{ paddingLeft: '1.4rem' }}
                        >
                          <Icon name={c.icon} />
                          <span className="nav-text">{c.label}</span>
                        </button>
                      ))
                    : null}
                </>
              ) : null}
            </div>
          ))}
        </nav>
        <div className="sidebar-foot">
          <div className="userbox">
            <span className="avatar">{initials(user.displayName || user.username)}</span>
            <span className="u-meta">
              <span className="u-name">{user.displayName || user.username}</span>
              <span className="u-role">{role}</span>
            </span>
          </div>
        </div>
      </aside>
      <div
        className="backdrop"
        onClick={() => setNavOpen(false)}
        aria-hidden={!navOpen}
      />

      <div className="main">
        <header className="topbar">
          <button className="icon-btn menu-btn" aria-label="Mở menu" onClick={() => setNavOpen((v) => !v)}>
            <Icon name="menu" />
          </button>
          <button className="icon-btn collapse-btn" aria-label="Thu gọn menu" onClick={() => setCollapsed((v) => !v)}>
            <Icon name="panel" />
          </button>
          <div className="spacer" />

          <div className={`dd${menu === 'theme' ? ' open' : ''}`}>
            <button
              className="icon-btn"
              aria-label="Đổi giao diện"
              aria-expanded={menu === 'theme'}
              onClick={() => setMenu((m) => (m === 'theme' ? null : 'theme'))}
            >
              <Icon name="palette" />
            </button>
            <div className="dd-menu" role="menu">
              <div className="dd-head">Giao diện</div>
              {THEME_OPTIONS.map((option) => (
                <button
                  key={option.id}
                  type="button"
                  className={`dd-item${theme === option.id ? ' on' : ''}`}
                  role="menuitemradio"
                  aria-checked={theme === option.id}
                  onClick={() => { setTheme(option.id); setMenu(null) }}
                >
                  <Icon name={option.icon} />
                  {option.label}
                  <Icon name="check" className="ic chk" />
                </button>
              ))}
            </div>
          </div>

          <div className={`dd${menu === 'user' ? ' open' : ''}`}>
            <button
              className="userbox"
              style={{ padding: '.25rem .35rem', width: 'auto' }}
              aria-label="Tài khoản"
              aria-expanded={menu === 'user'}
              onClick={() => setMenu((m) => (m === 'user' ? null : 'user'))}
            >
              <span className="avatar" style={{ width: 32, height: 32, flexBasis: 32 }}>
                {initials(user.displayName || user.username)}
              </span>
            </button>
            <div className="dd-menu" role="menu">
              <div className="dd-head">{user.username} · {role}</div>
              <button type="button" className="dd-item" role="menuitem" onClick={() => go('settings')}>
                <Icon name="cog" />
                Tài khoản
              </button>
              <button type="button" className="dd-item" role="menuitem" onClick={() => go('settings')}>
                <Icon name="key" />
                Đổi khoá TOTP
              </button>
              <div className="dd-divider" />
              <button type="button" className="dd-item" role="menuitem" style={{ color: 'var(--danger)' }} onClick={signOut}>
                <Icon name="logout" />
                Đăng xuất
              </button>
            </div>
          </div>
        </header>

        <div className="content go" key={view}>
          {view === 'dashboard' ? (
            <Dashboard user={user} />
          ) : view === 'players' ? (
            <Players onExpired={onSignedOut} />
          ) : view === 'games' ? (
            <Games onExpired={onSignedOut} />
          ) : view === 'result' ? (
            <GameResultPage onExpired={onSignedOut} />
          ) : view === 'taixiumd5' ? (
            <TaiXiuMd5Page onExpired={onSignedOut} />
          ) : view === 'autolose' ? (
            <AutoLosePage onExpired={onSignedOut} />
          ) : view === 'cardoverview' ? (
            <CardOverviewPage onExpired={onSignedOut} />
          ) : view === 'cardtables' ? (
            <CardTablesPage onExpired={onSignedOut} />
          ) : view === 'cardrounds' ? (
            <CardRoundsPage onExpired={onSignedOut} />
          ) : view === 'cardstats' ? (
            <CardStatsPage onExpired={onSignedOut} />
          ) : view === 'cardplayers' ? (
            <CardPlayersPage onExpired={onSignedOut} />
          ) : view === 'cardops' ? (
            <CardOperationsPage onExpired={onSignedOut} />
          ) : view === 'carddeal' ? (
            <CardDealPage onExpired={onSignedOut} />
          ) : view === 'cardbots' ? (
            <CardBotsPage onExpired={onSignedOut} />
          ) : view === 'baucua' ? (
            <BauCuaPage onExpired={onSignedOut} />
          ) : view === 'xocdia' ? (
            <XocDiaPage onExpired={onSignedOut} />
          ) : view === 'rongho' ? (
            <RongHoPage onExpired={onSignedOut} />
          ) : view === 'trenduoi' ? (
            <TrenDuoiPage onExpired={onSignedOut} />
          ) : view === 'banca' ? (
            <BanCaPage onExpired={onSignedOut} />
          ) : view === 'bancaoverview' ? (
            <BanCaOverviewPage onExpired={onSignedOut} />
          ) : view === 'bancadesks' ? (
            <BanCaDesksPage onExpired={onSignedOut} />
          ) : view === 'bancasessions' ? (
            <BanCaSessionsPage onExpired={onSignedOut} />
          ) : view === 'bancastats' ? (
            <BanCaStatsPage onExpired={onSignedOut} />
          ) : view === 'bancaplayers' ? (
            <BanCaPlayersPage onExpired={onSignedOut} />
          ) : view === 'baccarat' ? (
            <BaccaratPage onExpired={onSignedOut} />
          ) : view === 'roulette' ? (
            <RoulettePage onExpired={onSignedOut} />
          ) : view === 'xeng' ? (
            <XengPage onExpired={onSignedOut} />
          ) : view === 'keno' ? (
            <KenoPage onExpired={onSignedOut} />
          ) : view === 'aviator' ? (
            <AviatorPage onExpired={onSignedOut} />
          ) : view === 'sunrong' ? (
            <SunRongPage onExpired={onSignedOut} />
          ) : view === 'qilin' ? (
            <QilinPage onExpired={onSignedOut} />
          ) : view === 'lode' ? (
            <LoDeClassicPage onExpired={onSignedOut} />
          ) : view === 'lodesieutoc' ? (
            <LoDeSieuTocPage onExpired={onSignedOut} />
          ) : view === 'slotoverview' ? (
            <SlotOverviewPage onExpired={onSignedOut} />
          ) : view === 'slotlive' ? (
            <SlotLivePage onExpired={onSignedOut} onJump={(jump) => { setSlotJump(jump); go('slothistory') }} />
          ) : view === 'slotjackpots' ? (
            <SlotJackpotsPage onExpired={onSignedOut} />
          ) : view === 'slotops' ? (
            <SlotOpsPage onExpired={onSignedOut} />
          ) : view === 'slotstats' ? (
            <SlotStatsPage onExpired={onSignedOut} />
          ) : view === 'slotplayers' ? (
            <SlotPlayersPage onExpired={onSignedOut} onJump={(jump) => { setSlotJump(jump); go('slothistory') }} />
          ) : view === 'slothistory' ? (
            <SlotHistoryPage key={JSON.stringify(slotJump)} onExpired={onSignedOut} jump={slotJump} />
          ) : view === 'minislot' ? (
            <MiniSlotPage onExpired={onSignedOut} />
          ) : view === 'sicbo' ? (
            <SicboPage onExpired={onSignedOut} />
          ) : view === 'xidach' ? (
            <XiDachPage onExpired={onSignedOut} />
          ) : view === 'pokeraof' ? (
            <PokerAofPage onExpired={onSignedOut} />
          ) : view === 'chan' ? (
            <ChanPage onExpired={onSignedOut} />
          ) : view === 'coup' ? (
            <CoUpPage onExpired={onSignedOut} />
          ) : view === 'bots' ? (
            <BotsPage onExpired={onSignedOut} />
          ) : view === 'telegrambot' ? (
            <TelegramBotPage onExpired={onSignedOut} />
          ) : view === 'maintenance' ? (
            <MaintenancePage onExpired={onSignedOut} />
          ) : view === 'server' ? (
            <ServerPage onExpired={onSignedOut} />
          ) : view === 'opsalerts' ? (
            <OpsAlertsPage onExpired={onSignedOut} />
          ) : view === 'backgroundtasks' ? (
            <BackgroundTasksPage onExpired={onSignedOut} />
          ) : view === 'maintenanceschedule' ? (
            <MaintenanceSchedulePage onExpired={onSignedOut} />
          ) : view === 'audit' ? (
            <AuditPage onExpired={onSignedOut} />
          ) : view === 'deposits' ? (
            <Deposits onExpired={onSignedOut} />
          ) : view === 'withdrawals' ? (
            <Withdrawals onExpired={onSignedOut} />
          ) : view === 'moneysettings' ? (
            <MoneySettings onExpired={onSignedOut} />
          ) : view === 'coins' ? (
            <Coins onExpired={onSignedOut} />
          ) : view === 'giftcode' ? (
            <GiftcodePage onExpired={onSignedOut} />
          ) : view === 'newsmail' ? (
            <NewsMail onExpired={onSignedOut} />
          ) : view === 'banners' ? (
            <Banners onExpired={onSignedOut} />
          ) : (
            <Placeholder title={current.label} icon={current.icon} />
          )}
        </div>
      </div>
      <StepUpDialog />
    </div>
  )
}

function Dashboard({ user }: { user: AdminUser }): ReactNode {
  const [version, setVersion] = useState('…')

  useEffect(() => {
    let alive = true
    api.buildRevision().then((revision) => {
      if (alive) {
        setVersion(revision)
      }
    })
    return () => {
      alive = false
    }
  }, [])

  const kpis: ReadonlyArray<{ icon: string; tone: string; label: string }> = [
    { icon: 'online', tone: '', label: 'Đang online' },
    { icon: 'play', tone: 'ok', label: 'Ván đang chạy' },
    { icon: 'coins', tone: 'warn', label: 'Doanh thu thật hôm nay' },
    { icon: 'bot', tone: 'dn', label: 'P&L bot (ròng)' },
  ]

  return (
    <>
      <div className="page-head">
        <div>
          <h1 className="page-title reveal">Bảng điều khiển</h1>
          <p className="page-sub reveal d1">Xin chào, {user.displayName || user.username} · giờ Việt Nam</p>
        </div>
        <div className="page-actions reveal d2">
          <span className="live"><span className="live-dot" />Hệ thống hoạt động</span>
        </div>
      </div>

      <div className="card reveal d1" style={{ marginBottom: '1rem' }}>
        <div className="card-pad hero">
          <span className="avatar">{initials(user.displayName || user.username)}</span>
          <div className="h-meta">
            <h2 className="t-h" style={{ margin: 0 }}>{user.displayName || user.username}</h2>
            <p className="t-sub" style={{ marginTop: '.2rem' }}>
              Đăng nhập quản trị · <span className={`tag ${user.isSuperadmin ? 'admin' : 'mkt'}`}>{user.isSuperadmin ? 'Super Admin' : 'Admin'}</span>
            </p>
          </div>
          <div style={{ marginLeft: 'auto', textAlign: 'right' }}>
            <div className="t-label">Phiên bản</div>
            <div className="num" style={{ fontSize: '.9rem' }}>{version}</div>
          </div>
        </div>
      </div>

      <div className="grid kpis">
        {kpis.map((kpi, i) => (
          <div key={kpi.label} className={`card hover card-pad reveal d${i + 1}`}>
            <div className="kpi-top">
              <div className={`kpi-ic${kpi.tone ? ` ${kpi.tone}` : ''}`}>
                <Icon name={kpi.icon} />
              </div>
              <div className="kpi-label">{kpi.label}</div>
            </div>
            <div className="kpi-value">—</div>
            <div className="kpi-foot">
              <span className="soon">Pha sau</span>
            </div>
          </div>
        ))}
      </div>

      <p className="page-sub" style={{ marginTop: '1rem' }}>
        Khung Pha 1 (đăng nhập + bố cục). Số liệu trực tiếp — online, ván đang chạy, doanh thu, P&L bot — được nối ở các pha sau.
      </p>
    </>
  )
}

function Placeholder({ title, icon }: { title: string; icon: string }): ReactNode {
  return (
    <>
      <div className="page-head">
        <div>
          <h1 className="page-title reveal">{title}</h1>
          <p className="page-sub reveal d1">Trang này được xây ở pha sau.</p>
        </div>
      </div>
      <div className="card reveal d1">
        <div className="placeholder">
          <Icon name={icon} />
          <span className="soon">Pha sau</span>
          <p className="t-sub" style={{ maxWidth: '26rem' }}>
            Mục “{title}” nằm trong kế hoạch P8 và sẽ xuất hiện ở đây khi tới pha của nó, trên cùng bộ giao diện này.
          </p>
        </div>
      </div>
    </>
  )
}
