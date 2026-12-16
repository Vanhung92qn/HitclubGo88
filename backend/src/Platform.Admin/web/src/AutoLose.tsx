import { useEffect, useState } from 'react'
import type { ReactNode } from 'react'
import { Icon } from './icons'
import * as api from './api'

// Games that support auto-lose today. A new game plugs in by adding its gid here once its close-time logic lands
// (docs/THIET-KE-ADMIN-CAN-THIEP.md §9). gid -> name, as Games.tsx keeps it (game_switch carries no name).
const GAMES: Record<number, string> = {
  100: 'Tài Xỉu',
  12: 'Bầu Cua thường',
  16: 'Bầu Cua Lộc Thú',
  2012: 'Bầu Cua 4 ô (Hitclub/Go88)',
  14: 'Xóc Đĩa Tứ Linh',
  9: 'Xóc Đĩa thường',
  2009: 'Xóc Đĩa 7 cửa (Hitclub/Go88)',
  507: 'Rồng Hổ',
  420: 'Baccarat Kim Tài',
  427: 'Roulette',
  404: 'Xèng Tài Xỉu',
  303: 'Lô Đề Nhanh',
  206: 'Trên Dưới',
  506: 'Aviator',
  2506: 'Aviator (Hitclub/Go88)',
  415: 'Keno',
  501: 'Sun Rồng',
  508: 'Kỳ Lân',
  407: 'Sicbo',
  422: 'Xì Hoàng Gia',
  426: 'Poker AOF',
  408: 'Chắn',
  400: 'Bắn Cá',
  2400: 'Bắn Cá Hải Thần',
  2100: 'Tài Xỉu MD5',
  2415: 'Keno 2415 (Hitclub/Go88)',
  2422: 'Xì Dách (Hitclub/Go88)',
  3012: 'Bầu Cua Bonus',
}
const SUPPORTED: readonly number[] = [100, 12, 16, 2012, 14, 9, 2009, 507, 420, 427, 404, 303, 206, 506, 2506, 415, 501, 508, 407, 422, 426, 408, 400, 2400]
// The games only some portals serve (docs/cong/README.md §6): a row only where this portal's hosts serve the game (/api/admin/portal-games).
const PORTAL_SUPPORTED: readonly number[] = [2100, 2415, 2422, 3012]

// The mini slots keep their auto-lose apart (game.slot_lever, parts of ten thousand; docs/THIET-KE-MINI-SLOT.md §8): a spin is
// drawn again until it pays nothing, a bot's too. Read from the Mini Slot watch, written by the Mini Slot endpoint.
// The gen-B portals' versions (2202, 2204) beside Sunwin's, each its own lever; a row for every portal until rows follow the portal.
const SLOTS: Record<number, string> = {
  199: 'Mini Poker',
  202: 'Kim Cương',
  2202: 'Kim Cương AnyTwo (Hitclub/Go88)',
  204: 'Thần Tài',
  2204: 'Thần Tài WildPops (Hitclub/Go88)',
  205: 'Thủy Cung',
  218: 'Avenger',
  219: 'Dragon Ball',
}
const SLOT_IDS: readonly number[] = [199, 202, 2202, 204, 2204, 205, 218, 219]
// The cc30 slot family keeps its own (game.cc30_slot_lever, parts of ten thousand; docs/THIET-KE-SLOT-CC30.md §9): a paid spin is
// drawn again until it opens nothing. Read from the family's board, written by its endpoint.
const CC30: Record<number, string> = { 421: 'Na Tra', 418: 'Ông Đồ', 429: 'Bí Ngô Ma Quái', 411: 'Tứ Thần Thú', 330: 'Lân Sinh Phú Quý', 433: 'Frankenstein', 412: 'Tây Du', 431: 'Santa Hậu Đậu', 432: 'Momotaro', 333: 'Lộc Mã Như Ý' }
const CC30_IDS: readonly number[] = [421, 418, 429, 411, 330, 433, 412, 431, 432, 333]

// Today's business day in Vietnam, "yyyy-MM-dd": the watch reads a span of days.
function vietnamToday(): string {
  const parts = new Intl.DateTimeFormat('en-CA', { timeZone: 'Asia/Ho_Chi_Minh', year: 'numeric', month: '2-digit', day: '2-digit' }).formatToParts(new Date())
  const part = (type: string): string => parts.find((p) => p.type === type)?.value ?? ''
  return `${part('year')}-${part('month')}-${part('day')}`
}

export default function AutoLose({ onExpired }: { onExpired: () => void }): ReactNode {
  const [percent, setPercent] = useState<Record<number, number> | null>(null)
  const [draft, setDraft] = useState<Record<number, string>>({})
  const [loading, setLoading] = useState(true)
  const [error, setError] = useState('')
  const [busy, setBusy] = useState<number | null>(null)
  const [reload, setReload] = useState(0)
  // The portal's own games among PORTAL_SUPPORTED, as /api/admin/portal-games tells them.
  const [served, setServed] = useState<readonly number[]>([])
  const rows: readonly number[] = [...SUPPORTED, ...served, ...SLOT_IDS, ...CC30_IDS]

  useEffect(() => {
    let alive = true
    setLoading(true)
    setError('')
    const today = vietnamToday()
    api.getPortalGames().then((portal) => {
      const own = portal.ok ? PORTAL_SUPPORTED.filter((id) => portal.value.includes(id)) : []
      return Promise.all([
        portal,
        own,
        Promise.all([...SUPPORTED, ...own].map((id) => api.getAutoLose(id).then((r) => [id, r] as const))),
        api.getSlotWatch(undefined, today, today),
        Promise.all(CC30_IDS.map((id) => api.getCc30SlotBoard(id, today, today).then((r) => [id, r] as const))),
      ] as const)
    }).then(([portal, own, results, slots, cc30]) => {
      if (!alive) {
        return
      }
      if (!portal.ok && portal.status === 401) {
        onExpired()
        return
      }
      setServed(own)
      const next: Record<number, number> = {}
      for (const [id, r] of results) {
        if (r.ok) {
          next[id] = r.value
        } else if (r.status === 401) {
          onExpired()
          return
        } else {
          setError('Không tải được % auto thua.')
          setPercent(null)
          setLoading(false)
          return
        }
      }
      if (slots.ok) {
        for (const game of slots.value.games) {
          if (SLOTS[game.gameId]) next[game.gameId] = game.autoLoseBp / 100
        }
      } else if (slots.status === 401) {
        onExpired()
        return
      } else {
        setError('Không tải được % auto thua của Mini Slot.')
      }
      for (const [id, r] of cc30) {
        if (r.ok) {
          next[id] = r.value.board.autoLoseBp / 100
        } else if (r.status === 401) {
          onExpired()
          return
        } else {
          setError('Không tải được % auto thua của slot cc30.')
        }
      }
      setPercent(next)
      setDraft(Object.fromEntries(Object.entries(next).map(([k, v]) => [k, String(v)])))
      setLoading(false)
    })
    return () => {
      alive = false
    }
  }, [reload, onExpired])

  async function save(id: number): Promise<void> {
    const n = Math.round(Number(draft[id]))
    if (!Number.isFinite(n) || n < 0 || n > 100) {
      setError('Nhập số 0–100.')
      return
    }
    setBusy(id)
    setError('')
    const result = SLOTS[id] ? await api.setSlotAutoLose(id, n * 100) : CC30[id] ? await api.setCc30SlotAutoLose(id, n * 100) : await api.setAutoLose(id, n)
    setBusy(null)
    if (result.ok) {
      setReload((x) => x + 1)
    } else if (result.status === 401) {
      onExpired()
    } else if (result.error === 'forbidden') {
      setError('Cần quyền Super Admin để đổi auto thua.')
    } else if (result.error === 'disabled') {
      setError('Auto thua của Mini Slot chỉ chạy khi đăng ký công khai đang đóng (chế độ lab).')
    } else if (result.error === 'csrf') {
      setError('Phiên bảo vệ đã cũ, tải lại trang rồi thử lại.')
    } else {
      setError('Không lưu được % auto thua.')
    }
  }

  return (
    <>
      <div className="page-head">
        <div>
          <h1 className="page-title reveal">Auto thua</h1>
          <p className="page-sub reveal d1">
            % số ván server cho kết quả về cửa/bên ÍT tiền nhất (người cược to thua). 0 = tắt · 100 = ép mọi ván · ở giữa =
            nhà cái “cắn dần” nhẹ (vd 20 ≈ 1/5 số ván). Chỉ áp khi đăng ký đóng; chỉnh cầu (một ván) được ưu tiên hơn.
            Mini Slot: % lượt quay bị rút lại tới khi không trúng, áp cả bot; lệnh ép một lượt được ưu tiên hơn.
          </p>
        </div>
      </div>

      {error ? (
        <div className="card card-pad reveal" style={{ color: 'var(--danger)', marginBottom: '1rem' }} role="alert">{error}</div>
      ) : null}

      <div className="table-wrap reveal d2">
        <table className="tbl">
          <thead>
            <tr>
              <th>Game</th>
              <th>% ép thua hiện tại</th>
              <th style={{ textAlign: 'right' }}>Đổi</th>
            </tr>
          </thead>
          <tbody>
            {rows.map((id) => {
              const cur = percent?.[id] ?? 0
              return (
                <tr key={id}>
                  <td>
                    <div className="acct">
                      <span className="av"><Icon name="dice" /></span>
                      <div>
                        <div className="nm">{GAMES[id] ?? SLOTS[id] ?? CC30[id] ?? `Game ${id}`}</div>
                        <div className="id">#{id}{SLOTS[id] ? (id === 204 || id === 2204 || id === 205 || id === 218 ? ' · Slot lớn (cả lượt miễn phí)' : ' · Mini Slot') : CC30[id] ? ' · Slot cc30 (lượt quay trả tiền)' : ''}</div>
                      </div>
                    </div>
                  </td>
                  <td><span className={`pill ${cur > 0 ? 'fail' : 'ok'}`}>{cur > 0 ? `Đang ép ${cur}%` : 'Tắt (0%)'}</span></td>
                  <td style={{ textAlign: 'right' }}>
                    <span className="row-confirm">
                      <input
                        className="input"
                        style={{ maxWidth: '5rem' }}
                        type="number"
                        min={0}
                        max={100}
                        inputMode="numeric"
                        value={draft[id] ?? ''}
                        disabled={busy === id || percent === null}
                        onChange={(e) => setDraft((d) => ({ ...d, [id]: e.target.value }))}
                      />
                      <span className="muted-sm">%</span>
                      <button type="button" className="btn sm primary" disabled={busy === id || percent === null} onClick={() => save(id)}>
                        {busy === id ? '…' : 'Lưu'}
                      </button>
                    </span>
                  </td>
                </tr>
              )
            })}
            {loading ? <tr><td colSpan={3} className="tbl-empty">Đang tải…</td></tr> : null}
          </tbody>
        </table>
      </div>
    </>
  )
}
