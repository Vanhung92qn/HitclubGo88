import { useCallback, useEffect, useState } from 'react'
import type { FormEvent, MouseEvent, ReactNode } from 'react'
import * as api from './api'
import { when } from './Maintenance'
import './audit.css'

// Hệ thống › Nhật ký kiểm toán (B8, docs/THIET-KE-VONG-DOI-DU-LIEU.md §21; 3.3 of the review): every act audit.event holds — the logins,
// the step-ups, the results set, the money decided, the orders of the background tasks… — newest first, filtered by admin, action, target
// and business days. Read only: the log is append-only to every role, and the page only reads it. A superadmin's page (the acts carry the
// admins' addresses and the names typed at failed logins). A click on an admin, an action or a target filters by it. Classes all
// au-prefixed: the SPA's CSS is global. Motion is CSS only (CSP), and stops when the machine asks for less.

// The families of action codes (the part before the first dot), in the words of the menu.
const FAMILIES: Record<string, string> = {
  login: 'Đăng nhập admin',
  logout: 'Đăng xuất admin',
  step_up: 'Nhập lại mã TOTP',
  admin_user: 'Tài khoản admin',
  background: 'Tác vụ nền',
  maintenance: 'Lịch bảo trì',
  ops: 'Cảnh báo vận hành',
  opsalerts: 'Cảnh báo vận hành',
  telegram: 'Bot Telegram',
  telegrambot: 'Bot Telegram',
  player: 'Người chơi',
  money: 'Nạp – rút',
  giftcode: 'Giftcode',
  lobby: 'Sảnh',
  lobbybanner: 'Banner sảnh',
  newsmail: 'Tin tức & Thư',
  game: 'Game nhà cái',
  card: 'Game bài',
  slot: 'Mini Slot',
  cc30slot: 'Slot',
  jackpot: 'Hũ',
  baucua: 'Bầu Cua',
  xocdia: 'Xóc Đĩa',
  rongho: 'Rồng Hổ',
  sicbo: 'Sicbo',
  xidach: 'Xì Hoàng Gia',
  sunrong: 'Sun Rồng',
  qilin: 'Kỳ Lân',
  lode: 'Lô Đề',
  xeng: 'Xèng',
  keno: 'Keno',
  roulette: 'Roulette',
  aviator: 'Aviator',
  baccarat: 'Baccarat',
  trenduoi: 'Trên Dưới',
  pokeraof: 'Poker AOF',
  chan: 'Chắn',
  coup: 'Cờ Úp',
  banca: 'Bắn Cá',
}

// Whole codes worth their own words; the rest are told by their family and their last part.
const ACTIONS: Record<string, string> = {
  'login.success': 'Đăng nhập',
  'login.failure': 'Đăng nhập sai',
  logout: 'Đăng xuất',
  'step_up.success': 'Nhập lại mã đúng',
  'step_up.failure': 'Nhập lại mã sai',
  'admin_user.create': 'Tạo tài khoản admin',
  'background.order': 'Lệnh tác vụ nền',
  'maintenance.window.create': 'Đặt lịch bảo trì',
  'maintenance.window.cancel': 'Huỷ lịch bảo trì',
  'maintenance.pass.add': 'Thêm người được vào khi bảo trì',
  'maintenance.pass.remove': 'Bỏ người được vào khi bảo trì',
  'game.open': 'Mở game',
  'game.close': 'Đóng game',
  'player.money.adjust': 'Cộng / trừ tiền',
  'money.request.decide': 'Duyệt / từ chối nạp rút',
  'jackpot.pop.asked': 'Hẹn nổ hũ',
}

// The last parts of a code, in words: "sicbo.result.set" is Sicbo · Đặt kết quả.
const VERBS: [string, string][] = [
  ['.result.set', 'Đặt kết quả'],
  ['.result.clear', 'Huỷ kết quả'],
  ['.autolose.set', 'Đặt auto thua'],
  ['.bots.set', 'Cài bot'],
  ['.bias.set', 'Đặt bias'],
  ['.order.set', 'Đặt lệnh'],
  ['.order.cancel', 'Huỷ lệnh'],
  ['.open', 'Mở'],
  ['.close', 'Đóng'],
]

const ERRORS: Record<string, string> = {
  bad_actor: 'Người lọc không hợp lệ.',
  bad_action: 'Hành động lọc không hợp lệ.',
  bad_target: 'Đối tượng lọc quá dài.',
  bad_kind: 'Loại đối tượng không hợp lệ.',
  bad_range: 'Khoảng ngày không hợp lệ: ngày bắt đầu phải trước hoặc bằng ngày kết thúc.',
  bad_page: 'Trang không hợp lệ, tải lại trang.',
  bad_request: 'Yêu cầu không hợp lệ, tải lại trang.',
  forbidden: 'Chỉ superadmin xem được nhật ký kiểm toán.',
}

type Form = { actor: string; action: string; kind: string; id: string; from: string; to: string }

const EMPTY: Form = { actor: '', action: '', kind: '', id: '', from: '', to: '' }

/** The filters a form asks, or the words of what is wrong with it. */
function filtersOf(form: Form): api.AuditFilters | string {
  if (form.id.trim() !== '' && form.kind === '') return 'Chọn loại đối tượng trước khi nhập mã.'
  return {
    actor: form.actor || undefined,
    action: form.action || undefined,
    target: form.id.trim() !== '' ? `${form.kind}:${form.id.trim()}` : undefined,
    kind: form.id.trim() === '' && form.kind !== '' ? form.kind : undefined,
    from: form.from || undefined,
    to: form.to || undefined,
  }
}

/** A target split back into the form's kind and id. */
function formOfTarget(target: string): Pick<Form, 'kind' | 'id'> {
  const colon = target.indexOf(':')
  return colon < 0 ? { kind: target, id: '' } : { kind: target.slice(0, colon), id: target.slice(colon + 1) }
}

function familyOf(code: string): string {
  const dot = code.indexOf('.')
  return dot < 0 ? code : code.slice(0, dot)
}

/** An action in words: its family and its verb, or the family and its code's tail. */
export function actionWords(code: string): string {
  const own = ACTIONS[code]
  const family = FAMILIES[familyOf(code)]
  if (own) return own
  const refused = code.endsWith('.refused')
  const bare = refused ? code.slice(0, -'.refused'.length) : code
  const verb = VERBS.find(([tail]) => bare.endsWith(tail))?.[1]
  const words = family && verb ? `${family} · ${verb}` : family ? `${family} · ${bare.slice(familyOf(bare).length + 1) || bare}` : code
  return refused ? `${words} (bị từ chối)` : words
}

/** The detail in one line: up to four keys and their values, cut short. */
function brief(detail: unknown): string {
  if (detail === null || detail === undefined) return ''
  if (typeof detail !== 'object') return String(detail)
  const entries = Object.entries(detail as Record<string, unknown>)
  const shown = entries.slice(0, 4).map(([key, value]) => {
    const text = typeof value === 'string' ? value : JSON.stringify(value)
    return `${key}: ${text.length > 40 ? `${text.slice(0, 39)}…` : text}`
  })
  return entries.length > 4 ? `${shown.join(' · ')} · …` : shown.join(' · ')
}

export default function Audit({ onExpired }: { onExpired: () => void }): ReactNode {
  const [form, setForm] = useState<Form>(EMPTY)
  const [applied, setApplied] = useState<api.AuditFilters>({})
  const [rows, setRows] = useState<api.AuditLine[]>([])
  const [next, setNext] = useState<number | null>(null)
  const [matched, setMatched] = useState<number | null>(null)
  const [facets, setFacets] = useState<api.AuditFacets | null>(null)
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState<string | null>(null)
  const [open, setOpen] = useState<number | null>(null)

  const load = useCallback(
    async (filters: api.AuditFilters, before: number | null) => {
      setBusy(true)
      setError(null)
      const res = await api.getAudit(filters, before)
      setBusy(false)
      if (!res.ok) {
        if (res.status === 401) {
          onExpired()
          return
        }
        setError(ERRORS[res.error] ?? 'Không đọc được nhật ký kiểm toán.')
        return
      }
      setRows((old) => (before === null ? res.value.rows : [...old, ...res.value.rows]))
      setNext(res.value.next)
      if (before === null) {
        setMatched(res.value.matched)
        if (res.value.facets) setFacets(res.value.facets)
        setOpen(null)
      }
    },
    [onExpired],
  )

  useEffect(() => {
    void load({}, null)
  }, [load])

  const apply = (nextForm: Form) => {
    const filters = filtersOf(nextForm)
    if (typeof filters === 'string') {
      setError(filters)
      return
    }
    setForm(nextForm)
    setApplied(filters)
    void load(filters, null)
  }

  const submit = (e: FormEvent) => {
    e.preventDefault()
    apply(form)
  }

  const families = facets
    ? [...facets.actions.reduce((sum, { name, count }) => sum.set(familyOf(name), (sum.get(familyOf(name)) ?? 0) + count), new Map<string, number>())]
    : []

  return (
    <div className="au">
      <section className="au-card au-hero">
        <div className="au-ptitle">
          <div>
            <span className="au-kicker">Hệ thống</span>
            <h2>Nhật ký kiểm toán</h2>
          </div>
          {facets && (
            <span className="au-pill">
              {facets.total.toLocaleString('vi-VN')} sự kiện · {facets.admins.length} admin
            </span>
          )}
        </div>
        <p className="au-dim">
          Mọi thao tác ghi vào nhật ký: đăng nhập, nhập lại mã, đặt kết quả, duyệt nạp rút, lệnh tác vụ nền… Mới nhất trước, giờ Việt Nam.
          Nhật ký chỉ thêm, không sửa, không xoá. Bấm vào người, hành động hay đối tượng trong bảng để lọc theo nó.
        </p>

        <form className="au-filters" onSubmit={submit}>
          <label className="field">
            <span>Người</span>
            <select className="input" value={form.actor} onChange={(e) => setForm({ ...form, actor: e.target.value })}>
              <option value="">Mọi người</option>
              {facets?.admins.map((a) => (
                <option key={a.id} value={String(a.id)}>
                  {a.username} ({a.count.toLocaleString('vi-VN')})
                </option>
              ))}
              <option value="none">Không rõ người ({(facets?.noActor ?? 0).toLocaleString('vi-VN')})</option>
            </select>
          </label>
          <label className="field">
            <span>Hành động</span>
            <select className="input" value={form.action} onChange={(e) => setForm({ ...form, action: e.target.value })}>
              <option value="">Mọi hành động</option>
              <optgroup label="Theo nhóm">
                {families.map(([family, count]) => (
                  <option key={family} value={`${family}.`}>
                    {FAMILIES[family] ?? family} — {family}.* ({count.toLocaleString('vi-VN')})
                  </option>
                ))}
              </optgroup>
              <optgroup label="Từng hành động">
                {facets?.actions.map((a) => (
                  <option key={a.name} value={a.name}>
                    {actionWords(a.name)} — {a.name} ({a.count.toLocaleString('vi-VN')})
                  </option>
                ))}
              </optgroup>
            </select>
          </label>
          <label className="field">
            <span>Loại đối tượng</span>
            <select className="input" value={form.kind} onChange={(e) => setForm({ ...form, kind: e.target.value })}>
              <option value="">Mọi đối tượng</option>
              {facets?.targetKinds.map((k) => (
                <option key={k.name} value={k.name}>
                  {k.name} ({k.count.toLocaleString('vi-VN')})
                </option>
              ))}
            </select>
          </label>
          <label className="field">
            <span>Mã đối tượng</span>
            <input className="input" value={form.id} maxLength={190} placeholder="vd. 12" onChange={(e) => setForm({ ...form, id: e.target.value })} />
          </label>
          <label className="field">
            <span>Từ ngày</span>
            <input className="input" type="date" value={form.from} onChange={(e) => setForm({ ...form, from: e.target.value })} />
          </label>
          <label className="field">
            <span>Đến ngày</span>
            <input className="input" type="date" value={form.to} onChange={(e) => setForm({ ...form, to: e.target.value })} />
          </label>
          <div className="au-buttons">
            <button type="submit" className="btn primary" disabled={busy}>
              {busy ? 'Đang đọc…' : 'Lọc'}
            </button>
            <button type="button" className="btn" disabled={busy} onClick={() => apply(EMPTY)}>
              Xoá lọc
            </button>
          </div>
        </form>
        {error && <p className="au-error">{error}</p>}
      </section>

      <section className="au-card">
        <div className="au-ptitle">
          <h3>{matched === null ? 'Sự kiện' : `${matched.toLocaleString('vi-VN')} sự kiện khớp`}</h3>
          {Object.keys(applied).some((k) => applied[k as keyof api.AuditFilters] !== undefined) && (
            <span className="au-dim">Đang lọc</span>
          )}
        </div>
        {rows.length === 0 ? (
          <p className="au-dim">{busy ? 'Đang đọc…' : 'Không có sự kiện nào khớp.'}</p>
        ) : (
          <div className="au-table-wrap">
            <table className="au-table">
              <thead>
                <tr>
                  <th>Thời gian</th>
                  <th>Người</th>
                  <th>Hành động</th>
                  <th>Đối tượng</th>
                  <th>Chi tiết</th>
                  <th>IP</th>
                </tr>
              </thead>
              <tbody>
                {rows.map((row) => (
                  <AuditRow
                    key={row.id}
                    row={row}
                    open={open === row.id}
                    onToggle={() => setOpen(open === row.id ? null : row.id)}
                    onActor={() => apply({ ...form, actor: row.actorId === null ? 'none' : String(row.actorId) })}
                    onAction={() => apply({ ...form, action: row.action })}
                    onTarget={() => row.target !== null && apply({ ...form, ...formOfTarget(row.target) })}
                  />
                ))}
              </tbody>
            </table>
          </div>
        )}
        {next !== null && (
          <div className="au-more">
            <button type="button" className="btn" disabled={busy} onClick={() => void load(applied, next)}>
              {busy ? 'Đang đọc…' : 'Xem thêm'}
            </button>
          </div>
        )}
      </section>
    </div>
  )
}

function AuditRow({
  row,
  open,
  onToggle,
  onActor,
  onAction,
  onTarget,
}: {
  row: api.AuditLine
  open: boolean
  onToggle: () => void
  onActor: () => void
  onAction: () => void
  onTarget: () => void
}): ReactNode {
  const stop = (then: () => void) => (e: MouseEvent) => {
    e.stopPropagation()
    then()
  }
  const failed = row.action.endsWith('.failure') || row.action.endsWith('.refused') || row.action.endsWith('.denied')
  return (
    <>
      <tr className={open ? 'open' : undefined} onClick={onToggle}>
        <td className="au-when">{when(row.at)}</td>
        <td>
          <button type="button" className="au-link" onClick={stop(onActor)}>
            {row.actor ?? <span className="au-dim">không rõ</span>}
          </button>
        </td>
        <td>
          <button type="button" className={`au-link au-action${failed ? ' bad' : ''}`} onClick={stop(onAction)}>
            {actionWords(row.action)}
          </button>
          <span className="au-code">{row.action}</span>
        </td>
        <td>
          {row.target === null ? (
            <span className="au-dim">—</span>
          ) : (
            <button type="button" className="au-link au-code" onClick={stop(onTarget)}>
              {row.target}
            </button>
          )}
        </td>
        <td className="au-brief">{brief(row.detail)}</td>
        <td className="au-code">{row.ip ?? '—'}</td>
      </tr>
      {open && (
        <tr className="au-detail">
          <td colSpan={6}>
            <div className="au-detail-grid">
              <span className="au-kicker">Sự kiện #{row.id}</span>
              <pre className="au-json">{row.detail === null ? 'Không có chi tiết.' : JSON.stringify(row.detail, null, 2)}</pre>
            </div>
          </td>
        </tr>
      )}
    </>
  )
}
