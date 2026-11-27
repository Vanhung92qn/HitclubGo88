import { useEffect, useState } from 'react'
import type { ReactNode } from 'react'
import { Icon } from './icons'
import * as api from './api'
import type { AdminPlayer, PlayersPage } from './api'
import { AdjustDialog } from './MoneyAdjust'
import { PhoneDrawer } from './PlayerPhone'
import PlayerDetail from './PlayerDetail'

// The label taxonomy (V034 identity.player_label): code -> Vietnamese name + the design-system tag class.
// Marketing's class is "mkt" in the CSS; the rest match their code name.
const LABELS: ReadonlyArray<{ code: number; name: string; cls: string }> = [
  { code: 1, name: 'USER', cls: 'user' },
  { code: 2, name: 'BOT', cls: 'bot' },
  { code: 3, name: 'CROWD', cls: 'crowd' },
  { code: 4, name: 'MARKETING', cls: 'mkt' },
  { code: 5, name: 'ADMIN', cls: 'admin' },
  { code: 6, name: 'TEST', cls: 'test' },
  { code: 7, name: 'VIP', cls: 'vip' },
]
const LABEL = new Map(LABELS.map((l) => [l.code, l]))
const KIND: Record<number, string> = { 1: 'Người thật', 2: 'Bot', 3: 'Ảo' }
const SIZE = 25

function initials(name: string): string {
  return (name.replace(/[^a-z0-9]/gi, '').slice(0, 2) || '?').toUpperCase()
}

export default function Players({ onExpired }: { onExpired: () => void }): ReactNode {
  const [search, setSearch] = useState('')
  const [applied, setApplied] = useState('')
  const [kind, setKind] = useState<number | ''>('')
  const [label, setLabel] = useState<number | ''>('')
  const [status, setStatus] = useState<number | ''>('')
  const [hasPhone, setHasPhone] = useState<'' | 'yes' | 'no'>('')
  const [page, setPage] = useState(1)
  const [data, setData] = useState<PlayersPage | null>(null)
  const [loading, setLoading] = useState(true)
  const [error, setError] = useState('')
  const [editing, setEditing] = useState<number | null>(null)
  const [reload, setReload] = useState(0)
  const [adjusting, setAdjusting] = useState<AdminPlayer | null>(null)
  const [phoneOf, setPhoneOf] = useState<AdminPlayer | null>(null)
  // The player detail page (docs/THIET-KE-CHI-TIET-NGUOI-CHOI.md §2): this page's filters stay as they were when it closes.
  const [opened, setOpened] = useState<number | null>(null)

  useEffect(() => {
    const t = setTimeout(() => {
      setApplied(search)
      setPage(1)
    }, 350)
    return () => clearTimeout(t)
  }, [search])

  useEffect(() => {
    let alive = true
    setLoading(true)
    setError('')
    api.listPlayers({
      search: applied || undefined,
      kind: kind === '' ? undefined : kind,
      label: label === '' ? undefined : label,
      status: status === '' ? undefined : status,
      hasPhone: hasPhone === '' ? undefined : hasPhone === 'yes',
      page,
      size: SIZE,
    }).then((result) => {
      if (!alive) {
        return
      }
      if (result.ok) {
        setData(result.value)
      } else if (result.status === 401) {
        onExpired()
      } else {
        setError('Không tải được danh sách người chơi.')
        setData(null)
      }
      setLoading(false)
    })
    return () => {
      alive = false
    }
  }, [applied, kind, label, status, hasPhone, page, reload, onExpired])

  const total = data?.total ?? 0
  const pages = Math.max(1, Math.ceil(total / SIZE))

  async function assign(id: number, value: number | null): Promise<void> {
    setEditing(null)
    const result = await api.setPlayerLabel(id, value)
    if (result.ok) {
      setReload((x) => x + 1)
    } else if (result.status === 401) {
      onExpired()
    } else {
      setError('Không đặt được nhãn cho tài khoản.')
    }
  }

  function filter<T>(setter: (value: T) => void, value: T): void {
    setter(value)
    setPage(1)
  }

  if (opened != null) {
    return <PlayerDetail id={opened} onBack={() => { setOpened(null); setReload((x) => x + 1) }} onExpired={onExpired} />
  }

  return (
    <>
      <div className="page-head">
        <div>
          <h1 className="page-title reveal">Người chơi</h1>
          <p className="page-sub reveal d1">{total.toLocaleString('vi-VN')} tài khoản · số dư = ví chính + két</p>
        </div>
      </div>

      <div className="toolbar reveal d1">
        <div className="input-ic">
          <Icon name="search" />
          <input
            className="input"
            placeholder="Tìm theo tên đăng nhập / hiển thị…"
            value={search}
            onChange={(e) => setSearch(e.target.value)}
          />
        </div>
        <select className="select" aria-label="Loại" value={kind} onChange={(e) => filter(setKind, e.target.value === '' ? '' : Number(e.target.value))}>
          <option value="">Mọi loại</option>
          <option value="1">Người thật</option>
          <option value="2">Bot</option>
          <option value="3">Ảo</option>
        </select>
        <select className="select" aria-label="Nhãn" value={label} onChange={(e) => filter(setLabel, e.target.value === '' ? '' : Number(e.target.value))}>
          <option value="">Mọi nhãn</option>
          {LABELS.map((l) => (
            <option key={l.code} value={l.code}>{l.name}</option>
          ))}
        </select>
        <select className="select" aria-label="Trạng thái" value={status} onChange={(e) => filter(setStatus, e.target.value === '' ? '' : Number(e.target.value))}>
          <option value="">Mọi trạng thái</option>
          <option value="1">Hoạt động</option>
          <option value="2">Khoá</option>
        </select>
        <select className="select" aria-label="SĐT" value={hasPhone} onChange={(e) => filter(setHasPhone, e.target.value as '' | 'yes' | 'no')}>
          <option value="">Mọi SĐT</option>
          <option value="yes">Đã kích hoạt SĐT</option>
          <option value="no">Chưa kích hoạt SĐT</option>
        </select>
      </div>

      {error ? (
        <div className="card card-pad reveal" style={{ color: 'var(--danger)', marginBottom: '1rem' }} role="alert">{error}</div>
      ) : null}

      <div className="table-wrap reveal d2">
        <table className="tbl">
          <thead>
            <tr>
              <th>Tài khoản</th>
              <th>Loại</th>
              <th>Nhãn</th>
              <th>SĐT</th>
              <th style={{ textAlign: 'right' }}>Số dư</th>
              <th>Trạng thái</th>
              <th>Ngày tạo</th>
              <th aria-label="Cộng / trừ tiền" />
            </tr>
          </thead>
          <tbody>
            {data?.items.map((p) => (
              <Row
                key={p.id}
                player={p}
                editing={editing === p.id}
                onEdit={() => setEditing(p.id)}
                onCancel={() => setEditing(null)}
                onAssign={assign}
                onAdjust={() => setAdjusting(p)}
                onPhone={() => setPhoneOf(p)}
                onOpen={() => setOpened(p.id)}
              />
            ))}
            {!loading && data && data.items.length === 0 ? (
              <tr><td colSpan={8} className="tbl-empty">Không có tài khoản nào khớp bộ lọc.</td></tr>
            ) : null}
            {loading ? <tr><td colSpan={8} className="tbl-empty">Đang tải…</td></tr> : null}
          </tbody>
        </table>
      </div>

      <div className="tbl-foot">
        <span className="muted">Trang {page} / {pages}</span>
        <div className="pager">
          <button type="button" disabled={page <= 1} onClick={() => setPage(1)} aria-label="Trang đầu">«</button>
          <button type="button" disabled={page <= 1} onClick={() => setPage((x) => x - 1)} aria-label="Trang trước">‹</button>
          <button type="button" disabled={page >= pages} onClick={() => setPage((x) => x + 1)} aria-label="Trang sau">›</button>
          <button type="button" disabled={page >= pages} onClick={() => setPage(pages)} aria-label="Trang cuối">»</button>
        </div>
      </div>

      {adjusting ? (
        <AdjustDialog
          player={adjusting}
          onClose={() => setAdjusting(null)}
          onAnswered={() => setReload((x) => x + 1)}
          onExpired={onExpired}
        />
      ) : null}

      {phoneOf ? (
        <PhoneDrawer
          player={phoneOf}
          onClose={() => setPhoneOf(null)}
          onChanged={() => setReload((x) => x + 1)}
          onExpired={onExpired}
        />
      ) : null}
    </>
  )
}

function Row({
  player,
  editing,
  onEdit,
  onCancel,
  onAssign,
  onAdjust,
  onPhone,
  onOpen,
}: {
  player: AdminPlayer
  editing: boolean
  onEdit: () => void
  onCancel: () => void
  onAssign: (id: number, value: number | null) => void
  onAdjust: () => void
  onPhone: () => void
  onOpen: () => void
}): ReactNode {
  const effective = LABEL.get(player.effectiveLabel)
  return (
    <tr>
      <td>
        <button type="button" className="acct pd-open" title="Xem chi tiết" onClick={onOpen}>
          <span className="av">{initials(player.displayName || player.username)}</span>
          <div>
            <div className="nm">{player.displayName || player.username}</div>
            <div className="id">@{player.username} · #{player.id}{player.isTestAccount ? ' · test' : ''}</div>
          </div>
        </button>
      </td>
      <td><span className="muted-sm">{KIND[player.kind] ?? player.kind}</span></td>
      <td>
        {editing ? (
          <select
            className="select"
            autoFocus
            defaultValue={player.label ?? ''}
            onChange={(e) => onAssign(player.id, e.target.value === '' ? null : Number(e.target.value))}
            onBlur={onCancel}
          >
            <option value="">— theo loại —</option>
            {LABELS.map((l) => (
              <option key={l.code} value={l.code}>{l.name}</option>
            ))}
          </select>
        ) : (
          <span className="label-cell">
            {effective ? <span className={`tag ${effective.cls}`}>{effective.name}</span> : <span className="muted-sm">—</span>}
            <button type="button" className="label-edit" aria-label="Đổi nhãn" onClick={onEdit}><Icon name="pencil" /></button>
          </span>
        )}
      </td>
      <td>
        {/* A person only: a bot or a crowd name never holds a number (V490). Masked here; the drawer has the rest. */}
        {player.kind !== 1 ? <span className="muted-sm">—</span> : player.phone ? (
          <button type="button" className="pp-chip" title="Xem SĐT" onClick={onPhone}>
            <Icon name="phone" /> {player.phone}
          </button>
        ) : (
          <button type="button" className="pp-chip-none" title="Chưa kích hoạt — xem nhật ký" onClick={onPhone}>chưa có</button>
        )}
      </td>
      <td className="num">{player.balance.toLocaleString('vi-VN')}</td>
      <td><span className={`pill ${player.status === 1 ? 'ok' : 'fail'}`}>{player.status === 1 ? 'Hoạt động' : 'Khoá'}</span></td>
      <td><span className="muted-sm">{new Date(player.createdAt).toLocaleDateString('vi-VN')}</span></td>
      <td>
        {/* A person only (kind 1, a test account among them): never a bot or a crowd name. */}
        {player.kind === 1 ? (
          <button type="button" className="btn sm mn-adjust" title="Cộng / trừ tiền" onClick={onAdjust}>
            <Icon name="coins" /> Tiền
          </button>
        ) : null}
      </td>
    </tr>
  )
}
