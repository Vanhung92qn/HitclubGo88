// The player detail page, part A (docs/THIET-KE-CHI-TIET-NGUOI-CHOI.md §2): everything the database knows of one player, read only.
// Opened from Quản lý › Người chơi; the label, the money order and the phone reuse that page's own dialogs. Styles: playerdetail.css (pd-).

import { useCallback, useEffect, useRef, useState } from 'react'
import type { CSSProperties, ReactNode } from 'react'
import { Icon } from './icons'
import * as api from './api'
import type { AdminPlayer } from './api'
import * as pd from './playerDetailApi'
import type {
  AuditLine, GiftcodeLine, LoginLine, MailLine, PlayerDetail as Detail, Restriction, StatementLine, DetailNet, DetailProfile,
} from './playerDetailApi'
import { AdjustDialog } from './MoneyAdjust'
import { PhoneDrawer } from './PlayerPhone'
import { AccountActions, restrictionChip } from './PlayerActions'
import { REFERENCE_NAMES, TRANSACTION_NAMES, gameNameOf } from './gameNames'
import './playerdetail.css'

const KIND: Record<number, string> = { 1: 'Người thật', 2: 'Bot', 3: 'Ảo' }
const LABELS: Record<number, { name: string; cls: string }> = {
  1: { name: 'USER', cls: 'user' },
  2: { name: 'BOT', cls: 'bot' },
  3: { name: 'CROWD', cls: 'crowd' },
  5: { name: 'ADMIN', cls: 'admin' },
  6: { name: 'TEST', cls: 'test' },
  7: { name: 'VIP', cls: 'vip' },
}
const ACCOUNTS: Record<number, string> = { 1: 'Ví chính', 2: 'Két', 3: 'Ví bàn (bàn bài)', 69: 'Ví bàn Poker AOF' }
const FAMILY: Record<string, string> = {
  card: 'Bàn bài', poker: 'Bàn Poker AOF', chan: 'Bàn Chắn', coup: 'Bàn Cờ Úp', xidach: 'Bàn Xì Dách', blackjack: 'Phòng Blackjack',
  banca: 'Bàn Bắn Cá', trenduoi: 'Phiên Trên Dưới', daovang: 'Phiên Đào Vàng',
}
// identity.login.revoke_reason (V003, V005): why a login ended when it was revoked.
const REVOKED: Record<number, string> = { 1: 'Đăng xuất', 2: 'Thu hồi (token dùng lại)', 3: 'Đăng nhập nơi khác' }

/** The restrictions in force the hero names; the others are counted there, and all are in the "Hạn chế" tab. */
const MOST_CHIPS = 6

type Tab = 'statement' | 'logins' | 'orders' | 'giftcodes' | 'mail' | 'restrictions' | 'audit'

function money(n: number): string {
  return n.toLocaleString('vi-VN')
}

function signed(n: number): string {
  return n > 0 ? `+${money(n)}` : n < 0 ? `−${money(-n)}` : '0'
}

function when(at: string | null | undefined): string {
  return at ? new Date(at).toLocaleString('vi-VN') : '—'
}

function initials(name: string): string {
  return (name.replace(/[^a-z0-9]/gi, '').slice(0, 2) || '?').toUpperCase()
}

function Net({ value }: { value: number }): ReactNode {
  return <span className={`pd-net ${value > 0 ? 'up' : value < 0 ? 'down' : 'flat'}`}>{signed(value)}</span>
}

// The activation code open right now (V823). The generation-B sandbox sends no SMS: the code goes to the player's inbox and here,
// so an admin can read it out when the player cannot. Null for anyone but a superadmin, as the number itself is.
function phoneCode(phone: DetailProfile['phoneGenB']): ReactNode {
  if (!phone?.code || !phone.codeUntil) return <span className="pd-dim">—</span>
  const dead = new Date(phone.codeUntil).getTime() <= Date.now()
  return (
    <span className="pd-mono">
      {phone.code}
      <span className="pd-dim"> · {phone.codePhone} · {dead ? 'đã hết hạn' : `đến ${when(phone.codeUntil)}`}</span>
    </span>
  )
}

function netName(net: DetailNet): string {
  return net.gameId != null ? gameNameOf(net.gameId) : REFERENCE_NAMES[net.refKind ?? 0] ?? (net.refKind != null ? `Loại ${net.refKind}` : 'Khác')
}

const STILL = typeof window !== 'undefined' && window.matchMedia?.('(prefers-reduced-motion: reduce)').matches

// A number that runs up to its value (from the last one shown) in ~0.8 s, eased; at once when the system asks for less motion.
function useRunning(target: number, ms = 800): number {
  const [shown, setShown] = useState(STILL ? target : 0)
  const from = useRef(STILL ? target : 0)
  useEffect(() => {
    if (STILL) {
      setShown(target)
      return
    }
    const start = performance.now()
    const origin = from.current
    let frame = 0
    const step = (now: number): void => {
      const t = Math.min(1, (now - start) / ms)
      const eased = 1 - Math.pow(1 - t, 3)
      const value = Math.round(origin + (target - origin) * eased)
      setShown(value)
      from.current = value
      if (t < 1) frame = requestAnimationFrame(step)
    }
    frame = requestAnimationFrame(step)
    return () => cancelAnimationFrame(frame)
  }, [target, ms])
  return shown
}

function Running({ value }: { value: number }): ReactNode {
  return <>{money(useRunning(value))}</>
}

// The arrows of the money in and out (the sprite has none).
function Arrow({ out }: { out: boolean }): ReactNode {
  return (
    <svg className="ic" viewBox="0 0 24 24" aria-hidden="true">
      {out ? <path d="M12 19V5M5 12l7-7 7 7" /> : <path d="M12 5v14M19 12l-7 7-7-7" />}
    </svg>
  )
}

type Tone = 'main' | 'safe' | 'stack' | 'in' | 'out' | 'gift' | 'game' | 'held'

function Tile({ tone, label, value, sub, icon, index }: {
  tone: Tone
  label: string
  value: number
  sub?: ReactNode
  icon: ReactNode
  index: number
}): ReactNode {
  return (
    <div className={`pd-tile ${tone}`} style={{ '--i': index } as CSSProperties}>
      <span className="pd-tile-icon">{icon}</span>
      <span className="pd-kicker">{label}</span>
      <strong style={{ '--n': money(value).length } as CSSProperties}><Running value={value} /></strong>
      {sub ? <span className="pd-tile-sub">{sub}</span> : null}
    </div>
  )
}

export default function PlayerDetail({ id, onBack, onExpired }: { id: number; onBack: () => void; onExpired: () => void }): ReactNode {
  const [detail, setDetail] = useState<Detail | null>(null)
  const [restrictions, setRestrictions] = useState<Restriction[]>([])
  const [error, setError] = useState('')
  const [reload, setReload] = useState(0)
  const [tab, setTab] = useState<Tab>('statement')
  const [span, setSpan] = useState<'today' | 'week' | 'lifetime'>('today')
  const [adjusting, setAdjusting] = useState(false)
  const [phoneOpen, setPhoneOpen] = useState(false)

  useEffect(() => {
    let alive = true
    setError('')
    pd.getDetail(id).then((result) => {
      if (!alive) {
        return
      }
      if (result.ok) {
        setDetail(result.value)
        // The restrictions in force show on the hero; their history in its tab.
        void pd.getRestrictions(id).then((read) => {
          if (alive && read.ok) setRestrictions(read.value)
        })
      } else if (result.status === 401) {
        onExpired()
      } else {
        setError(result.status === 404 ? 'Không có người chơi này.' : 'Không tải được thông tin người chơi.')
      }
    })
    return () => {
      alive = false
    }
  }, [id, reload, onExpired])

  if (error) {
    return (
      <div className="pd">
        <button type="button" className="pd-back" onClick={onBack}>‹ Danh sách người chơi</button>
        <div className="card card-pad" role="alert" style={{ color: 'var(--danger)' }}>{error}</div>
      </div>
    )
  }

  if (!detail) {
    return (
      <div className="pd" aria-busy="true">
        <div className="pd-skeleton pd-skeleton-hero" />
        <div className="pd-skeleton-row">{[0, 1, 2, 3].map((i) => <div key={i} className="pd-skeleton pd-skeleton-tile" />)}</div>
      </div>
    )
  }

  const p = detail.profile
  const purse = detail.money
  const main = purse.accounts.find((a) => a.kind === 1)?.balance ?? 0
  // The list's row, for the dialogs the list opens: the same fields, read from this snapshot.
  const asRow: AdminPlayer = {
    id: p.id, username: p.username, displayName: p.displayName, kind: p.kind, label: p.label, effectiveLabel: p.effectiveLabel,
    status: p.status, isTestAccount: p.isTestAccount, createdAt: p.createdAt,
    balance: purse.accounts.filter((a) => a.kind === 1 || a.kind === 2).reduce((s, a) => s + a.balance, 0), main,
    phone: p.phone?.phone ?? null,
  }
  const label = LABELS[p.effectiveLabel]
  const nets = span === 'today' ? detail.today.nets : span === 'week' ? detail.week.nets : null
  const live = p.login?.live === true

  // The tiles, in order: the accounts, the money in and the money out (apart: the owner, 2026-11-27), the giftcodes, what a session holds.
  const tiles: { tone: Tone; label: string; value: number; sub?: ReactNode; icon: ReactNode }[] = [
    { tone: 'main', label: ACCOUNTS[1], value: main, icon: <Icon name="wallet" /> },
    { tone: 'safe', label: ACCOUNTS[2], value: purse.accounts.find((a) => a.kind === 2)?.balance ?? 0, icon: <Icon name="lock" /> },
  ]
  for (const kind of [3, 69]) {
    const account = purse.accounts.find((a) => a.kind === kind)
    if (account) tiles.push({ tone: 'stack', label: ACCOUNTS[kind], value: account.balance, icon: <Icon name="cube" /> })
  }
  tiles.push(
    { tone: 'in', label: 'Đã nạp', value: purse.orders.deposited, sub: `admin cộng ${money(purse.orders.added)}`, icon: <Arrow out={false} /> },
    { tone: 'out', label: 'Đã rút', value: purse.orders.withdrawn, sub: `admin trừ ${money(purse.orders.taken)}`, icon: <Arrow out /> },
    { tone: 'gift', label: 'Giftcode', value: purse.giftcodes.amount, sub: `${purse.giftcodes.count} mã`, icon: <Icon name="trophy" /> },
  )
  if (purse.banca) {
    tiles.push({
      tone: 'game', label: 'Phiên Bắn Cá đang mở', value: purse.banca.escrow ?? 0,
      sub: `bàn ${purse.banca.deskId} · từ ${when(purse.banca.openedAt)}`, icon: <Icon name="target" />,
    })
  }
  if (purse.trenDuoi) {
    tiles.push({ tone: 'game', label: 'Phiên Trên Dưới đang mở', value: purse.trenDuoi.credit, sub: `cược ${money(purse.trenDuoi.stake)}`, icon: <Icon name="bolt" /> })
  }
  if (purse.daoVang) {
    tiles.push({
      tone: 'game', label: 'Phiên Đào Vàng đang mở', value: purse.daoVang.stake,
      sub: `${purse.daoVang.gold} ô vàng · nhận ngay ${money(purse.daoVang.held)}`, icon: <Icon name="bolt" />,
    })
  }
  if (purse.withdrawalsHeld.length > 0) {
    tiles.push({
      tone: 'held', label: 'Rút đang chờ duyệt', value: purse.withdrawalsHeld.reduce((s, w) => s + w.held, 0),
      sub: `${purse.withdrawalsHeld.length} yêu cầu`, icon: <Icon name="shield" />,
    })
  }

  // The bars of the nets: each net against the largest one shown.
  const most = Math.max(1, ...(nets ?? []).map((n) => Math.abs(n.net)), ...detail.lifetime.map((l) => Math.abs(l.net)))
  const bar = (net: number): ReactNode => (
    <span className={`pd-bar ${net >= 0 ? 'up' : 'down'}`} style={{ '--w': `${Math.max(2, Math.round((Math.abs(net) / most) * 100))}%` } as CSSProperties} />
  )

  // What holds the whole account, or its chat everywhere, before what holds one game; a group banned at once is a chip a game.
  const bans = restrictions.filter((r) => r.inForce).sort((a, b) => Number(a.gameId != null) - Number(b.gameId != null))

  return (
    <div className="pd">
      <button type="button" className="pd-back" onClick={onBack}>‹ Danh sách người chơi</button>

      <section className={`pd-hero card${p.status !== 1 ? ' locked' : ''}`}>
        <span className="pd-aurora" aria-hidden="true" />
        <div className="pd-who">
          <span className={`pd-avatar${live ? ' pd-on' : ''}`}>{initials(p.displayName || p.username)}</span>
          <div>
            <h2 className="pd-name">{p.displayName}</h2>
            <div className="pd-handle">@{p.username} · #{p.id}</div>
            <div className="pd-chips">
              <span className={`pill ${p.status === 1 ? 'ok' : 'fail'}`}>{p.status === 1 ? 'Hoạt động' : p.status === 3 ? 'Đã đóng' : 'Khoá'}</span>
              {bans.slice(0, MOST_CHIPS).map((r) => <span key={r.id} className="pd-ban" title={r.reason}>{restrictionChip(r)}</span>)}
              {bans.length > MOST_CHIPS
                ? <span className="pd-ban" title={bans.slice(MOST_CHIPS).map(restrictionChip).join('\n')}>và {bans.length - MOST_CHIPS} mục khác</span>
                : null}
              <span className="tag">{KIND[p.kind] ?? p.kind}</span>
              {label ? <span className={`tag ${label.cls}`}>{label.name}</span> : null}
              {p.isTestAccount ? <span className="tag test">tài khoản thử</span> : null}
              {live ? <span className="pd-live"><i /> đang có phiên</span> : <span className="pd-off">không có phiên sống</span>}
            </div>
          </div>
        </div>
        <dl className="pd-facts">
          <div><dt>Ngày tạo</dt><dd>{when(p.createdAt)}</dd></div>
          {detail.full ? <div><dt>IP lúc tạo</dt><dd className="pd-mono pd-line" title={p.createdIp ?? undefined}>{p.createdIp ?? '—'}</dd></div> : null}
          <div><dt>SĐT</dt><dd>{p.phone ? <button type="button" className="pd-link" onClick={() => setPhoneOpen(true)}>{p.phone.phone}</button> : <span className="pd-dim">chưa có</span>}</dd></div>
          <div>
            <dt>Telegram</dt>
            <dd className="pd-mono">
              {p.phone?.telegramUserId != null
                ? p.phone.telegramUserId
                : <span className="pd-dim">{p.phone ? 'kích hoạt qua Hộp thư' : '—'}</span>}
            </dd>
          </div>
          <div><dt>Mã đang chờ</dt><dd>{phoneCode(p.phoneGenB)}</dd></div>
          <div><dt>Email</dt><dd className="pd-line" title={p.email?.email}>{p.email?.email ?? <span className="pd-dim">chưa có</span>}</dd></div>
          <div><dt>Dùng gần nhất</dt><dd>{when(p.login?.lastUsedAt)}</dd></div>
        </dl>
        <div className="pd-actions">
          {p.kind === 1 ? <button type="button" className="btn pd-cta" onClick={() => setAdjusting(true)}><Icon name="coins" /> Cộng / trừ tiền</button> : null}
          {p.kind === 1 ? <button type="button" className="btn" onClick={() => setPhoneOpen(true)}><Icon name="phone" /> SĐT</button> : null}
          {detail.full ? <AccountActions profile={p} restrictions={restrictions} onDone={() => setReload((x) => x + 1)} onExpired={onExpired} /> : null}
          <button type="button" className="btn ghost pd-refresh" onClick={() => setReload((x) => x + 1)}><span aria-hidden="true">⟳</span> Làm mới</button>
          {!detail.full ? <span className="pd-dim">SĐT, email, IP và thiết bị đầy đủ chỉ superadmin thấy.</span> : null}
        </div>
      </section>

      <section className="pd-tiles" key={`tiles-${reload}`}>
        {tiles.map((t, i) => <Tile key={t.label} index={i} {...t} />)}
      </section>

      <div className="pd-grid">
        <section className="card card-pad pd-card" style={{ '--i': 0 } as CSSProperties}>
          <div className="pd-head">
            <h3><span className="pd-head-icon"><Icon name="chart" /></span>Lãi lỗ theo game</h3>
            <div className="pd-seg" role="group" aria-label="Khoảng">
              <span className={`pd-seg-pill at-${span}`} aria-hidden="true" />
              <button type="button" className={span === 'today' ? 'on' : ''} onClick={() => setSpan('today')}>Hôm nay</button>
              <button type="button" className={span === 'week' ? 'on' : ''} onClick={() => setSpan('week')}>{detail.week.days} ngày</button>
              <button type="button" className={span === 'lifetime' ? 'on' : ''} onClick={() => setSpan('lifetime')}>Trọn đời</button>
            </div>
          </div>
          <div className="pd-swap" key={span}>
            {nets ? (
              nets.length === 0 ? <p className="pd-empty">Không có biến động nào trên ví chính.</p> : (
                <table className="tbl pd-tbl">
                  <thead><tr><th>Game / nguồn</th><th className="num">Ván / lần</th><th className="pd-barcol" aria-label="Tỉ lệ" /><th className="num">Ròng trên ví chính</th></tr></thead>
                  <tbody>
                    {nets.map((n) => (
                      <tr key={`${n.gameId ?? 'r'}-${n.refKind ?? ''}`}>
                        <td>{netName(n)}</td><td className="num">{money(n.references)}</td>
                        <td className="pd-barcol">{bar(n.net)}</td>
                        <td className="num"><Net value={n.net} /></td>
                      </tr>
                    ))}
                    <tr className="pd-total"><td>Tổng</td><td /><td /><td className="num"><Net value={nets.reduce((s, n) => s + n.net, 0)} /></td></tr>
                  </tbody>
                </table>
              )
            ) : detail.lifetime.length === 0 ? <p className="pd-empty">Chưa có ván nào trong thống kê.</p> : (
              <table className="tbl pd-tbl">
                <thead><tr><th>Game</th><th className="num">Ván</th><th className="num">Cược</th><th className="num">Phế</th><th className="pd-barcol" aria-label="Tỉ lệ" /><th className="num">Ròng</th></tr></thead>
                <tbody>
                  {detail.lifetime.map((l) => (
                    <tr key={l.gameId}>
                      <td>{gameNameOf(l.gameId)}</td><td className="num">{money(l.rounds)}</td><td className="num">{money(l.staked)}</td>
                      <td className="num">{money(l.rake)}</td>
                      <td className="pd-barcol">{bar(l.net)}</td>
                      <td className="num"><Net value={l.net} /></td>
                    </tr>
                  ))}
                  <tr className="pd-total"><td>Tổng</td><td /><td /><td /><td /><td className="num"><Net value={detail.lifetime.reduce((s, l) => s + l.net, 0)} /></td></tr>
                </tbody>
              </table>
            )}
          </div>
          <p className="pd-hint">
            {span === 'lifetime'
              ? 'Mọi ván đã kết thúc, ở mọi game, từ khi tạo tài khoản. Không gồm ván đang chơi, tiền chia hũ ở game bàn và tip.'
              : `Mọi bút toán trên ví chính từ ${when(span === 'today' ? detail.today.from : detail.week.from)} (sổ cái thô giữ 30 ngày).`}
          </p>
        </section>

        <section className="card card-pad pd-card" style={{ '--i': 1 } as CSSProperties}>
          <div className="pd-head"><h3><span className="pd-head-icon"><Icon name="online" /></span>Đang ở đâu</h3></div>
          {detail.seats.length === 0 ? <p className="pd-empty">Không ngồi bàn nào, không có phiên game đang mở.</p> : (
            <ul className="pd-seats">
              {detail.seats.map((s) => (
                <li key={`${s.family}-${s.tableId ?? s.deskId ?? s.room ?? 0}`}>
                  <i className="pd-pulse" aria-hidden="true" />
                  <strong>{gameNameOf(s.gameId)}</strong>
                  <span>{FAMILY[s.family]}{s.tableId != null ? ` #${s.tableId}` : ''}{s.deskId != null ? ` #${s.deskId}` : ''}{s.room != null ? ` phòng ${s.room}` : ''}{s.seat != null ? ` · ghế ${s.seat}` : ''}</span>
                  <span className="pd-dim">từ {when(s.since)}</span>
                </li>
              ))}
            </ul>
          )}
          <p className="pd-hint">Theo những gì DB biết: ghế đang ngồi, phiên đang mở. Đang xem game nào (không ngồi) thì chỉ game host biết.</p>
        </section>
      </div>

      <section className="card pd-tabs pd-card" style={{ '--i': 2 } as CSSProperties}>
        <nav className="pd-tabbar">
          {([
            ['statement', 'Sao kê ví chính'],
            ['logins', 'Phiên & thiết bị'],
            ['orders', 'Lệnh tiền'],
            ...(detail.full ? [['giftcodes', 'Giftcode'] as const] : []),
            ['mail', 'Thư'],
            ['restrictions', 'Hạn chế'],
            ['audit', 'Nhật ký admin'],
          ] as const).map(([key, name]) => (
            <button key={key} type="button" className={tab === key ? 'on' : ''} onClick={() => setTab(key)}>{name}</button>
          ))}
        </nav>
        <div className="card-pad pd-swap" key={tab}>
          {tab === 'statement' ? <StatementTab id={p.id} onExpired={onExpired} /> : null}
          {tab === 'logins' ? <LoginsTab id={p.id} full={detail.full} onExpired={onExpired} /> : null}
          {tab === 'orders' ? <OrdersTab id={p.id} onExpired={onExpired} /> : null}
          {tab === 'giftcodes' ? <GiftcodesTab id={p.id} onExpired={onExpired} /> : null}
          {tab === 'mail' ? <MailTab id={p.id} onExpired={onExpired} /> : null}
          {tab === 'restrictions' ? <RestrictionsTab rows={restrictions} /> : null}
          {tab === 'audit' ? <AuditTab id={p.id} onExpired={onExpired} /> : null}
        </div>
      </section>

      {adjusting ? (
        <AdjustDialog player={asRow} onClose={() => setAdjusting(false)} onAnswered={() => setReload((x) => x + 1)} onExpired={onExpired} />
      ) : null}
      {phoneOpen ? (
        <PhoneDrawer player={asRow} onClose={() => setPhoneOpen(false)} onChanged={() => setReload((x) => x + 1)} onExpired={onExpired} />
      ) : null}
    </div>
  )
}

// A page of rows read newest first, "Xem thêm" reading the next page before the last row's cursor.
function usePaged<T>(load: (before: number | null) => Promise<api.Result<T[]>>, cursorOf: (row: T) => number, onExpired: () => void) {
  const [rows, setRows] = useState<T[]>([])
  const [more, setMore] = useState(true)
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')

  const next = useCallback(async (from: T[]) => {
    setBusy(true)
    const result = await load(from.length > 0 ? cursorOf(from[from.length - 1]) : null)
    setBusy(false)
    if (result.ok) {
      setRows([...from, ...result.value])
      setMore(result.value.length >= 50)
    } else if (result.status === 401) {
      onExpired()
    } else {
      setError('Không tải được.')
    }
  }, [load, cursorOf, onExpired])

  useEffect(() => {
    setRows([])
    setMore(true)
    setError('')
    void next([])
  }, [next])

  const foot = (
    <div className="pd-more">
      {error ? <span style={{ color: 'var(--danger)' }}>{error}</span> : null}
      {more && !error ? <button type="button" className="btn sm" disabled={busy} onClick={() => void next(rows)}>{busy ? 'Đang tải…' : 'Xem thêm'}</button> : null}
    </div>
  )
  return { rows, busy, foot }
}

function StatementTab({ id, onExpired }: { id: number; onExpired: () => void }): ReactNode {
  const load = useCallback((before: number | null) => pd.getStatement(id, before), [id])
  const cursor = useCallback((row: StatementLine) => row.seq, [])
  const { rows, busy, foot } = usePaged(load, cursor, onExpired)
  return (
    <>
      <table className="tbl pd-tbl">
        <thead><tr><th>Lúc</th><th>Game / nguồn</th><th>Loại</th><th className="num">Số tiền</th><th className="num">Số dư sau</th></tr></thead>
        <tbody>
          {rows.map((r) => (
            <tr key={r.seq}>
              <td className="pd-mono">{when(r.at)}</td>
              <td>{r.gameId != null ? gameNameOf(r.gameId) : REFERENCE_NAMES[r.refKind ?? 0] ?? '—'}{r.refId != null ? <span className="pd-dim"> #{r.refId}</span> : null}</td>
              <td>{TRANSACTION_NAMES[r.txKind] ?? r.txKind}</td>
              <td className="num"><Net value={r.amount} /></td>
              <td className="num">{money(r.balanceAfter)}</td>
            </tr>
          ))}
          {!busy && rows.length === 0 ? <tr><td colSpan={5} className="tbl-empty">Chưa có bút toán nào.</td></tr> : null}
        </tbody>
      </table>
      {foot}
    </>
  )
}

function LoginsTab({ id, full, onExpired }: { id: number; full: boolean; onExpired: () => void }): ReactNode {
  const load = useCallback((before: number | null) => pd.getLogins(id, before), [id])
  const cursor = useCallback((row: LoginLine) => row.id, [])
  const { rows, busy, foot } = usePaged(load, cursor, onExpired)
  return (
    <>
      <table className="tbl pd-tbl">
        <thead>
          <tr>
            <th>Đăng nhập lúc</th><th>Dùng gần nhất</th><th>Trạng thái</th>
            {full ? <><th>IP</th><th>Thiết bị</th></> : null}
          </tr>
        </thead>
        <tbody>
          {rows.map((r) => (
            <tr key={r.id}>
              <td className="pd-mono">{when(r.createdAt)}</td>
              <td className="pd-mono">{when(r.lastUsedAt)}</td>
              <td>{r.live ? <span className="pd-live">● sống</span> : r.revokedAt ? `${REVOKED[r.revokeReason ?? 0] ?? 'Thu hồi'} · ${when(r.revokedAt)}` : 'Hết hạn / rảnh'}</td>
              {full ? (
                <>
                  <td className="pd-mono">{r.ip ?? '—'}</td>
                  <td><span className="pd-ua" title={r.userAgent ?? ''}>{r.userAgent ?? '—'}</span>{r.deviceId ? <span className="pd-dim"> · {r.deviceId}</span> : null}</td>
                </>
              ) : null}
            </tr>
          ))}
          {!busy && rows.length === 0 ? <tr><td colSpan={full ? 5 : 3} className="tbl-empty">Chưa đăng nhập lần nào (giữ 180 ngày).</td></tr> : null}
        </tbody>
      </table>
      {foot}
    </>
  )
}

function OrdersTab({ id, onExpired }: { id: number; onExpired: () => void }): ReactNode {
  const [rows, setRows] = useState<api.MoneyAdjustment[] | null>(null)
  useEffect(() => {
    let alive = true
    api.listMoneyAdjustments({ player: id, size: 50 }).then((result) => {
      if (!alive) return
      if (result.ok) setRows(result.value)
      else if (result.status === 401) onExpired()
      else setRows([])
    })
    return () => {
      alive = false
    }
  }, [id, onExpired])
  if (!rows) return <p className="pd-empty">Đang tải…</p>
  return (
    <table className="tbl pd-tbl">
      <thead><tr><th>Lúc</th><th>Nguồn</th><th className="num">Số tiền</th><th>Trạng thái</th><th>Lý do / ghi chú</th></tr></thead>
      <tbody>
        {rows.map((r) => (
          <tr key={r.id}>
            <td className="pd-mono">{when(r.createdAt)}</td>
            <td>{r.source === 2 ? (r.amount > 0 ? 'Người chơi nạp' : 'Người chơi rút') : r.amount > 0 ? 'Admin cộng' : 'Admin trừ'}</td>
            <td className="num"><Net value={r.amount} /></td>
            <td>{['Chờ duyệt', 'Chờ thực hiện', 'Đã làm', 'Từ chối', 'Kẹt'][r.status] ?? r.status}</td>
            <td><span className="pd-dim">{r.reason}</span></td>
          </tr>
        ))}
        {rows.length === 0 ? <tr><td colSpan={5} className="tbl-empty">Chưa có lệnh tiền nào.</td></tr> : null}
      </tbody>
    </table>
  )
}

function GiftcodesTab({ id, onExpired }: { id: number; onExpired: () => void }): ReactNode {
  const load = useCallback((before: number | null) => pd.getGiftcodes(id, before), [id])
  const cursor = useCallback((row: GiftcodeLine) => row.id, [])
  const { rows, busy, foot } = usePaged(load, cursor, onExpired)
  return (
    <>
      <table className="tbl pd-tbl">
        <thead><tr><th>Lúc</th><th>Chiến dịch</th><th>Mã</th><th className="num">Số tiền</th></tr></thead>
        <tbody>
          {rows.map((r) => (
            <tr key={r.id}>
              <td className="pd-mono">{when(r.redeemedAt)}</td><td>#{r.campaignId}</td><td className="pd-mono">#{r.codeId}</td><td className="num"><Net value={r.amount} /></td>
            </tr>
          ))}
          {!busy && rows.length === 0 ? <tr><td colSpan={4} className="tbl-empty">Chưa dùng giftcode nào.</td></tr> : null}
        </tbody>
      </table>
      {foot}
    </>
  )
}

function MailTab({ id, onExpired }: { id: number; onExpired: () => void }): ReactNode {
  const load = useCallback((before: number | null) => pd.getMail(id, before), [id])
  const cursor = useCallback((row: MailLine) => row.id, [])
  const { rows, busy, foot } = usePaged(load, cursor, onExpired)
  return (
    <>
      <table className="tbl pd-tbl">
        <thead><tr><th>Gửi lúc</th><th>Từ</th><th>Tiêu đề</th><th>Đã đọc</th></tr></thead>
        <tbody>
          {rows.map((r) => (
            <tr key={r.id}>
              <td className="pd-mono">{when(r.sentAt)}</td><td>{r.sender}</td><td>{r.title}</td><td>{r.readAt ? when(r.readAt) : <span className="pd-dim">chưa</span>}</td>
            </tr>
          ))}
          {!busy && rows.length === 0 ? <tr><td colSpan={4} className="tbl-empty">Hộp thư trống (thư người chơi đã xoá không còn ở đây).</td></tr> : null}
        </tbody>
      </table>
      {foot}
    </>
  )
}

const WHAT: Record<number, string> = { 1: 'Khoá tài khoản', 2: 'Cấm chơi game', 3: 'Khoá chat', 4: 'Đóng vĩnh viễn' }

function RestrictionsTab({ rows }: { rows: Restriction[] }): ReactNode {
  return (
    <table className="tbl pd-tbl">
      <thead><tr><th>Loại</th><th>Đặt lúc</th><th>Tới</th><th>Lý do</th><th>Trạng thái</th></tr></thead>
      <tbody>
        {rows.map((r) => (
          <tr key={r.id}>
            <td>{WHAT[r.what] ?? r.what}{r.gameId != null ? ` · ${gameNameOf(r.gameId)}` : r.what === 3 ? ' · mọi game' : ''}</td>
            <td className="pd-mono">{when(r.setAt)}</td>
            <td className="pd-mono">{r.until ? when(r.until) : r.what === 4 ? '—' : 'vĩnh viễn'}</td>
            <td><span className="pd-dim">{r.reason}</span></td>
            <td>{r.inForce ? <span className="pd-ban">đang hiệu lực</span> : r.liftedAt
              ? <span className="pd-dim">gỡ lúc {when(r.liftedAt)}{r.liftedBy == null ? ' (tới hạn)' : r.liftReason ? ` · ${r.liftReason}` : ''}</span>
              : <span className="pd-dim">hết hạn</span>}</td>
          </tr>
        ))}
        {rows.length === 0 ? <tr><td colSpan={5} className="tbl-empty">Chưa có hạn chế nào.</td></tr> : null}
      </tbody>
    </table>
  )
}

function AuditTab({ id, onExpired }: { id: number; onExpired: () => void }): ReactNode {
  const load = useCallback((before: number | null) => pd.getAudit(id, before), [id])
  const cursor = useCallback((row: AuditLine) => row.id, [])
  const { rows, busy, foot } = usePaged(load, cursor, onExpired)
  return (
    <>
      <table className="tbl pd-tbl">
        <thead><tr><th>Lúc</th><th>Admin</th><th>Thao tác</th><th>Chi tiết</th></tr></thead>
        <tbody>
          {rows.map((r) => (
            <tr key={r.id}>
              <td className="pd-mono">{when(r.at)}</td>
              <td>{r.actor ?? '—'}{r.ip ? <span className="pd-dim"> · {r.ip}</span> : null}</td>
              <td className="pd-mono">{r.action}</td>
              <td className="pd-mono pd-detail">{r.detail == null ? '—' : JSON.stringify(r.detail)}</td>
            </tr>
          ))}
          {!busy && rows.length === 0 ? <tr><td colSpan={4} className="tbl-empty">Chưa có thao tác admin nào lên người chơi này.</td></tr> : null}
        </tbody>
      </table>
      {foot}
    </>
  )
}
