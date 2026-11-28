// The player detail page's writes to an account, part B1 (docs/THIET-KE-CHI-TIET-NGUOI-CHOI.md §3; the owner, 2026-11-27, §9.0): lock
// (until a time or for good), unlock, forced logout, a new password shown once, a new display name, closing for good; part B2 (§4): a ban
// of games — one game, several, a family at once — until a time or for good, and its lift; part B3 (§5): a chat ban, everywhere or of
// games, and its lift. A superadmin's only; each asks a reason.
// Styles: playerdetail.css (pd-).

import { useState } from 'react'
import type { ReactNode } from 'react'
import { createPortal } from 'react-dom'
import { Icon } from './icons'
import { GAME_FAMILIES, gameNameOf } from './gameNames'
import * as pd from './playerDetailApi'
import type { DetailProfile, Restriction } from './playerDetailApi'

type Kind = 'lock' | 'unlock' | 'logout' | 'password' | 'rename' | 'close' | 'ban' | 'lift' | 'mute' | 'unmute'

// A chat ban's reach on the page: a game, or every game (null).
type Reach = number | null

const TITLES: Record<Kind, string> = {
  lock: 'Khoá tài khoản',
  unlock: 'Mở khoá tài khoản',
  logout: 'Đăng xuất cưỡng bức',
  password: 'Đặt lại mật khẩu',
  rename: 'Đổi tên hiển thị',
  close: 'Đóng tài khoản vĩnh viễn',
  ban: 'Cấm chơi game',
  lift: 'Gỡ cấm game',
  mute: 'Khoá chat',
  unmute: 'Gỡ khoá chat',
}

const HINTS: Record<Kind, string> = {
  lock: 'Mọi phiên đăng nhập bị chấm dứt ngay. Khoá có hạn thì máy tự mở khi tới giờ; mở khoá xong người chơi phải đăng nhập lại.',
  unlock: 'Tài khoản hoạt động lại. Phiên cũ đã bị chấm dứt lúc khoá: người chơi đăng nhập lại.',
  logout: 'Mọi phiên đăng nhập bị chấm dứt ngay; người chơi đăng nhập lại được ngay. Ván đang chơi kết thúc bình thường.',
  password: 'Máy sinh mật khẩu mới, hiện MỘT lần duy nhất ở đây để bạn báo người chơi. Mọi phiên bị chấm dứt.',
  rename: 'Tên mới: 6–15 chữ thường không dấu hoặc số, chưa ai dùng, khác tên đăng nhập. Mọi phiên bị chấm dứt để tên mới hiện ngay.',
  close: 'Khoá vĩnh viễn và ẩn khỏi bảng xếp hạng, danh sách. Không mở lại được từ trang này. Tiền trong ví giữ nguyên.',
  ban: 'Người chơi không cược, quay, ngồi bàn, mua vé được ở các game đã chọn. Ván đang chơi kết thúc bình thường (máy đánh hộ nếu cần); từ ván sau bị loại, tiền ví bàn / phiên về ví. Đăng nhập và các game khác vẫn bình thường.',
  lift: 'Người chơi chơi lại được các game đã chọn ngay (≤ 2 giây).',
  mute: 'Người chơi không gửi được dòng chat, biểu cảm, "khoe" Aviator ở mọi game hoặc các game đã chọn; người chơi thấy "Bạn đang bị khoá chat…" ở game có khung báo. Tip vẫn được. Dòng đã gửi trước vẫn ở lại.',
  unmute: 'Người chơi chat lại được ngay (≤ 2 giây) ở các mục đã chọn.',
}

// The admin host's refusals (AdminPlayerAccountEndpoints) in the page's words.
const ERRORS: Record<string, string> = {
  bad_reason: 'Cần ghi lý do (1–500 ký tự).',
  bad_until: 'Thời điểm mở khoá phải ở tương lai.',
  bad_name: 'Tên không hợp lệ: 6–15 chữ thường không dấu hoặc số, khác tên đăng nhập.',
  name_taken: 'Tên này đã có người dùng.',
  bad_confirm: 'Gõ đúng tên đăng nhập để xác nhận.',
  not_found: 'Không có người chơi này.',
  closed: 'Tài khoản đã đóng vĩnh viễn.',
  not_locked: 'Tài khoản đang không bị khoá.',
  bad_games: 'Chọn ít nhất một game (tối đa 64).',
  not_banned: 'Người chơi đang không bị cấm các game này.',
  forbidden: 'Chỉ superadmin được làm thao tác này.',
  csrf: 'Phiên làm việc hết hạn bảo vệ, tải lại trang.',
}

// The lock's lengths, in hours (0: for good; -1: a time chosen).
const SPANS: ReadonlyArray<{ hours: number; name: string }> = [
  { hours: 1, name: '1 giờ' },
  { hours: 6, name: '6 giờ' },
  { hours: 24, name: '1 ngày' },
  { hours: 72, name: '3 ngày' },
  { hours: 168, name: '7 ngày' },
  { hours: 720, name: '30 ngày' },
  { hours: 0, name: 'Vĩnh viễn' },
  { hours: -1, name: 'Chọn giờ' },
]

export function AccountActions({ profile, restrictions, onDone, onExpired }: {
  profile: DetailProfile
  restrictions: Restriction[]
  onDone: () => void
  onExpired: () => void
}): ReactNode {
  const [open, setOpen] = useState<Kind | null>(null)
  const closed = profile.status === 3
  const locked = profile.status === 2
  const banned = restrictions.filter((r) => r.what === 2 && r.inForce && r.gameId != null).map((r) => r.gameId as number)
  const muted: Reach[] = restrictions.filter((r) => r.what === 3 && r.inForce).map((r) => r.gameId ?? null)
  if (profile.kind !== 1) {
    return null
  }

  return (
    <>
      {!closed && !locked ? <button type="button" className="btn pd-danger" onClick={() => setOpen('lock')}><Icon name="lock" /> Khoá</button> : null}
      {locked ? <button type="button" className="btn pd-ok" onClick={() => setOpen('unlock')}><Icon name="key" /> Mở khoá</button> : null}
      {!closed ? <button type="button" className="btn" onClick={() => setOpen('logout')}><Icon name="logout" /> Đăng xuất</button> : null}
      {!closed ? <button type="button" className="btn" onClick={() => setOpen('password')}><Icon name="key" /> Đặt lại mật khẩu</button> : null}
      {!closed ? <button type="button" className="btn" onClick={() => setOpen('rename')}><Icon name="pencil" /> Đổi tên</button> : null}
      {!closed ? <button type="button" className="btn pd-danger ghost" onClick={() => setOpen('ban')}><Icon name="dice" /> Cấm game</button> : null}
      {banned.length > 0 ? <button type="button" className="btn pd-ok" onClick={() => setOpen('lift')}><Icon name="dice" /> Gỡ cấm game</button> : null}
      {!closed ? <button type="button" className="btn pd-danger ghost" onClick={() => setOpen('mute')}><Icon name="chat" /> Khoá chat</button> : null}
      {muted.length > 0 ? <button type="button" className="btn pd-ok" onClick={() => setOpen('unmute')}><Icon name="chat" /> Gỡ khoá chat</button> : null}
      {!closed ? <button type="button" className="btn pd-danger ghost" onClick={() => setOpen('close')}>Đóng vĩnh viễn</button> : null}
      {/* On document.body: the hero moves (a transform), and a fixed box inside it is fixed to the hero, cut by its edges. */}
      {open ? createPortal(
        <ActionDialog
          kind={open}
          profile={profile}
          banned={banned}
          muted={muted}
          onClose={(changed) => {
            setOpen(null)
            if (changed) onDone()
          }}
          onExpired={onExpired}
        />,
        document.body,
      ) : null}
    </>
  )
}

function ActionDialog({ kind, profile, banned, muted, onClose, onExpired }: {
  kind: Kind
  profile: DetailProfile
  banned: number[]
  muted: Reach[]
  onClose: (changed: boolean) => void
  onExpired: () => void
}): ReactNode {
  const [games, setGames] = useState<ReadonlySet<number>>(() => new Set(
    kind === 'lift' ? banned : kind === 'unmute' ? muted.filter((g): g is number => g != null) : []))
  // A chat ban everywhere (mute), or the lift of the everywhere one (unmute; chosen when there is one).
  const [everywhere, setEverywhere] = useState(kind === 'mute' || (kind === 'unmute' && muted.includes(null)))
  const [reason, setReason] = useState('')
  const [hours, setHours] = useState(24)
  const [chosen, setChosen] = useState('')
  const [name, setName] = useState('')
  const [confirm, setConfirm] = useState('')
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')
  const [password, setPassword] = useState<string | null>(null)
  const [copied, setCopied] = useState(false)

  async function submit(): Promise<void> {
    setError('')
    const why = reason.trim()
    if (!why) {
      setError(ERRORS.bad_reason)
      return
    }

    if (((kind === 'ban' || kind === 'lift') && games.size === 0) || ((kind === 'mute' || kind === 'unmute') && !everywhere && games.size === 0)) {
      setError(ERRORS.bad_games)
      return
    }

    let until: string | null = null
    if ((kind === 'lock' || kind === 'ban' || kind === 'mute') && hours !== 0) {
      const at = hours > 0 ? new Date(Date.now() + hours * 3_600_000) : new Date(chosen)
      if (Number.isNaN(at.getTime()) || at.getTime() <= Date.now()) {
        setError(ERRORS.bad_until)
        return
      }
      until = at.toISOString()
    }

    setBusy(true)
    const result = kind === 'lock' ? await pd.lockPlayer(profile.id, until, why)
      : kind === 'unlock' ? await pd.unlockPlayer(profile.id, why)
        : kind === 'logout' ? await pd.logoutPlayer(profile.id, why)
          : kind === 'password' ? await pd.resetPassword(profile.id, why)
            : kind === 'rename' ? await pd.renamePlayer(profile.id, name, why)
              : kind === 'ban' ? await pd.banGames(profile.id, [...games], until, why)
                : kind === 'lift' ? await pd.liftGameBans(profile.id, [...games], why)
                  : kind === 'mute' ? await pd.banChat(profile.id, everywhere, [...games], until, why)
                    : kind === 'unmute' ? await pd.liftChatBans(profile.id, everywhere, [...games], why)
                      : await pd.closePlayer(profile.id, why, confirm)
    setBusy(false)
    if (result.ok) {
      if (kind === 'password' && result.value.password) {
        setPassword(result.value.password)
        return
      }
      onClose(true)
    } else if (result.status === 401) {
      onExpired()
    } else {
      setError((kind === 'unmute' && result.error === 'not_banned' ? 'Người chơi đang không bị khoá chat ở các mục này.' : ERRORS[result.error]) ?? 'Không làm được, thử lại.')
    }
  }

  const danger = kind === 'lock' || kind === 'close' || kind === 'ban' || kind === 'mute'
  const toggle = (game: number) => setGames((was) => {
    const next = new Set(was)
    if (next.has(game)) next.delete(game)
    else next.add(game)
    return next
  })
  const toggleFamily = (family: readonly number[]) => setGames((was) => {
    const next = new Set(was)
    const all = family.every((g) => next.has(g))
    for (const g of family) {
      if (all) next.delete(g)
      else next.add(g)
    }
    return next
  })
  return (
    <div className="pd-back-drop" role="presentation" onMouseDown={(e) => { if (e.target === e.currentTarget && !busy && !password) onClose(false) }}>
      <div className={`pd-modal${danger ? ' danger' : ''}`} role="dialog" aria-modal="true" aria-labelledby="pd-modal-title">
        <h3 id="pd-modal-title">{TITLES[kind]}</h3>
        <div className="pd-modal-who">{profile.displayName} · @{profile.username} · #{profile.id}</div>

        {password ? (
          <div className="pd-password">
            <p>Mật khẩu mới — chỉ hiện <strong>một lần</strong>, đóng hộp này là không xem lại được:</p>
            <div className="pd-password-box">
              <code>{password}</code>
              <button type="button" className="btn sm" onClick={() => { void navigator.clipboard?.writeText(password).then(() => setCopied(true)) }}>
                {copied ? 'Đã chép' : 'Chép'}
              </button>
            </div>
            <div className="pd-modal-foot">
              <button type="button" className="btn pd-cta" onClick={() => onClose(true)}>Đã ghi lại</button>
            </div>
          </div>
        ) : (
          <>
            <p className="pd-modal-hint">{HINTS[kind]}</p>
            {kind === 'mute' ? (
              <div className="pd-field">
                <span>Khoá ở đâu</span>
                <div className="pd-spans">
                  <button type="button" className={everywhere ? 'on' : ''} onClick={() => setEverywhere(true)}>
                    Mọi game{muted.includes(null) ? ' · đang khoá' : ''}
                  </button>
                  <button type="button" className={everywhere ? '' : 'on'} onClick={() => setEverywhere(false)}>Chọn game</button>
                </div>
              </div>
            ) : null}
            {kind === 'ban' || (kind === 'mute' && !everywhere) ? (
              <div className="pd-field">
                <span>Game ({games.size} đã chọn) — bấm tên họ để chọn cả họ</span>
                <div className="pd-games">
                  {GAME_FAMILIES.map((family) => (
                    <div key={family.name} className="pd-family">
                      <button
                        type="button"
                        className={`pd-family-name${family.games.every((g) => games.has(g)) ? ' on' : ''}`}
                        onClick={() => toggleFamily(family.games)}
                      >
                        {family.name}
                      </button>
                      <div className="pd-spans">
                        {family.games.map((g) => (
                          <button key={g} type="button" className={games.has(g) ? 'on' : ''} onClick={() => toggle(g)}>
                            {gameNameOf(g)}{(kind === 'ban' ? banned.includes(g) : muted.includes(g)) ? (kind === 'ban' ? ' · đang cấm' : ' · đang khoá') : ''}
                          </button>
                        ))}
                      </div>
                    </div>
                  ))}
                </div>
              </div>
            ) : null}
            {kind === 'lift' ? (
              <div className="pd-field">
                <span>Game đang bị cấm</span>
                <div className="pd-spans">
                  {banned.map((g) => (
                    <button key={g} type="button" className={games.has(g) ? 'on' : ''} onClick={() => toggle(g)}>{gameNameOf(g)}</button>
                  ))}
                </div>
              </div>
            ) : null}
            {kind === 'unmute' ? (
              <div className="pd-field">
                <span>Đang khoá chat</span>
                <div className="pd-spans">
                  {muted.includes(null) ? (
                    <button type="button" className={everywhere ? 'on' : ''} onClick={() => setEverywhere((was) => !was)}>Mọi game</button>
                  ) : null}
                  {muted.filter((g): g is number => g != null).map((g) => (
                    <button key={g} type="button" className={games.has(g) ? 'on' : ''} onClick={() => toggle(g)}>{gameNameOf(g)}</button>
                  ))}
                </div>
              </div>
            ) : null}
            {kind === 'lock' || kind === 'ban' || kind === 'mute' ? (
              <div className="pd-field">
                <span>Thời hạn</span>
                <div className="pd-spans">
                  {SPANS.map((s) => (
                    <button key={s.hours} type="button" className={hours === s.hours ? 'on' : ''} onClick={() => setHours(s.hours)}>{s.name}</button>
                  ))}
                </div>
                {hours === -1 ? <input className="input" type="datetime-local" value={chosen} onChange={(e) => setChosen(e.target.value)} /> : null}
              </div>
            ) : null}
            {kind === 'rename' ? (
              <label className="pd-field">
                <span>Tên hiển thị mới</span>
                <input className="input" value={name} maxLength={15} onChange={(e) => setName(e.target.value)} placeholder={profile.displayName} autoFocus />
              </label>
            ) : null}
            <label className="pd-field">
              <span>Lý do (ghi vào nhật ký, người chơi không thấy)</span>
              <textarea className="input" rows={3} maxLength={500} value={reason} onChange={(e) => setReason(e.target.value)} autoFocus={kind !== 'rename'} />
            </label>
            {kind === 'close' ? (
              <label className="pd-field">
                <span>Gõ <code>{profile.username}</code> để xác nhận</span>
                <input className="input" value={confirm} onChange={(e) => setConfirm(e.target.value)} />
              </label>
            ) : null}
            {error ? <div className="pd-modal-error" role="alert">{error}</div> : null}
            <div className="pd-modal-foot">
              <button type="button" className="btn ghost" disabled={busy} onClick={() => onClose(false)}>Huỷ</button>
              <button
                type="button"
                className={`btn ${danger ? 'pd-danger-solid' : 'pd-cta'}`}
                disabled={busy || (kind === 'close' && confirm.trim() !== profile.username) || (kind === 'rename' && name.trim().length === 0)
                  || ((kind === 'ban' || kind === 'lift') && games.size === 0)
                  || ((kind === 'mute' || kind === 'unmute') && !everywhere && games.size === 0)}
                onClick={() => void submit()}
              >
                {busy ? 'Đang làm…' : TITLES[kind]}
              </button>
            </div>
          </>
        )}
      </div>
    </div>
  )
}

/** A restriction as the hero's chip says it: "Khoá tới 18:30 28/11", "Khoá vĩnh viễn", "Đã đóng vĩnh viễn". */
export function restrictionChip(r: pd.Restriction): string {
  const until = r.until ? new Date(r.until).toLocaleString('vi-VN', { hour: '2-digit', minute: '2-digit', day: '2-digit', month: '2-digit' }) : null
  switch (r.what) {
    case 1: return until ? `Khoá tới ${until}` : 'Khoá vĩnh viễn'
    case 4: return 'Đã đóng vĩnh viễn'
    case 2: return until ? `Cấm ${gameNameOf(r.gameId)} tới ${until}` : `Cấm ${gameNameOf(r.gameId)}`
    case 3: {
      const reach = r.gameId == null ? 'mọi game' : gameNameOf(r.gameId)
      return until ? `Khoá chat ${reach} tới ${until}` : `Khoá chat ${reach}`
    }
    default: return 'Hạn chế'
  }
}
