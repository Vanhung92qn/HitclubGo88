import { useEffect, useState } from 'react'
import type { ReactNode } from 'react'
import { Icon } from './icons'
import * as api from './api'
import { CC30_SLOTS, CC30_SLOT_IDS, cc30SlotName } from './cc30Slots'

// Games that support auto-lose today. A new game plugs in by adding its gid here once its close-time logic lands
// (docs/THIET-KE-ADMIN-CAN-THIEP.md §9). gid -> name, as Games.tsx keeps it (game_switch carries no name).
const GAMES: Record<number, string> = {
  100: 'Tài Xỉu',
  2012: 'Bầu Cua 4 ô (Hitclub/Go88)',
  2009: 'Xóc Đĩa 7 cửa (Hitclub/Go88)',
  420: 'Baccarat Kim Tài',
  206: 'Trên Dưới',
  2506: 'Aviator (Hitclub/Go88)',
  407: 'Sicbo',
  400: 'Bắn Cá',
  2400: 'Bắn Cá Hải Thần',
  2100: 'Tài Xỉu MD5',
  2415: 'Keno 2415 (Hitclub/Go88)',
  2422: 'Xì Dách (Hitclub/Go88)',
  3012: 'Bầu Cua Bonus',
  601: 'Bát Môn (Hitclub/Go88)',
  602: 'Tam Hoa (Hitclub/Go88)',
  607: 'Đào Vàng (Hitclub/Go88)',
  609: 'Number Game (Hitclub/Go88)',
  610: 'Hắc Hồng (Hitclub/Go88)',
  611: 'Cò Quay Nga (Hitclub/Go88)',
  612: 'Long Tu (Hitclub/Go88)',
  2507: 'Rồng Hổ (Hitclub/Go88)',
}
const SUPPORTED: readonly number[] = [100, 2012, 2009, 420, 206, 2506, 407, 400, 2400]
// The games only some portals serve (docs/cong/README.md §6): a row only where this portal's hosts serve the game (/api/admin/portal-games).
const PORTAL_SUPPORTED: readonly number[] = [2100, 2415, 2422, 2507, 3012, 601, 602, 607, 609, 610, 611, 612]

// The mini slots keep their auto-lose apart (game.slot_lever, parts of ten thousand; docs/THIET-KE-MINI-SLOT.md §8): a spin is
// drawn again until it pays nothing, a bot's too. Read from the Mini Slot watch, written by the Mini Slot endpoint.
// The gen-B portals' slots (2202, 2204, 605, 606), each its own lever; a row for every portal until rows follow the portal.
const SLOTS: Record<number, string> = {
  199: 'Mini Poker',
  2202: 'Kim Cương AnyTwo (Hitclub/Go88)',
  2204: 'Thần Tài WildPops (Hitclub/Go88)',
  605: 'Mèo Tài Lộc (Hitclub/Go88)',
  606: 'Tây Du Ký (Hitclub/Go88)',
}
const SLOT_IDS: readonly number[] = [199, 2202, 2204, 605, 606]
// The big slots: a drawn-again spin takes its free spins with it, so the note says so.
const BIG_SLOTS: readonly number[] = [2204, 605, 606]

// Plinko 608 keeps its auto-lose the mini slots' way too — game.plinko_lever, parts of ten thousand
// (docs/cong/go88/HOP-DONG-PLINKO.md §14): the balls of a drawn-again drop come only from the losing bins (the middle one and the
// 0.2x pair). Read from the Plinko board, written by the Plinko endpoint; a row only where this portal's hosts serve it.
const PLINKO: Record<number, string> = { 608: 'Plinko (Hitclub/Go88)' }
const PLINKO_IDS: readonly number[] = [608]

// The cc30 slot family (Ktek) keeps its auto-lose apart again (game.cc30_slot_lever, parts of ten thousand; V282): its names and
// its gids come from cc30Slots.ts, so a new version of the family needs no line here. Only the portals whose hosts serve one get
// its row (/api/admin/portal-games), as PORTAL_SUPPORTED's games do; read and written through the family's own endpoints.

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
  // The portal's own games among PORTAL_SUPPORTED, PLINKO_IDS and the cc30 slots, as /api/admin/portal-games tells them.
  const [served, setServed] = useState<readonly number[]>([])
  const [servedPlinko, setServedPlinko] = useState<readonly number[]>([])
  const [servedCc30, setServedCc30] = useState<readonly number[]>([])
  const rows: readonly number[] = [...SUPPORTED, ...served, ...SLOT_IDS, ...servedPlinko, ...servedCc30]

  useEffect(() => {
    let alive = true
    setLoading(true)
    setError('')
    const today = vietnamToday()
    api.getPortalGames().then((portal) => {
      const own = portal.ok ? PORTAL_SUPPORTED.filter((id) => portal.value.includes(id)) : []
      const plinko = portal.ok ? PLINKO_IDS.filter((id) => portal.value.includes(id)) : []
      return Promise.all([
        portal,
        own,
        plinko,
        Promise.all([...SUPPORTED, ...own].map((id) => api.getAutoLose(id).then((r) => [id, r] as const))),
        api.getSlotWatch(undefined, today, today),
        plinko.length > 0 ? api.getPlinkoBoard(plinko[0], today, today) : null,
        portal.ok && CC30_SLOT_IDS.some((id) => portal.value.includes(id)) ? api.getCc30Slots() : null,
      ] as const)
    }).then(([portal, own, plinko, results, slots, plinkoBoard, cc30]) => {
      if (!alive) {
        return
      }
      if (!portal.ok && portal.status === 401) {
        onExpired()
        return
      }
      setServed(own)
      setServedPlinko(plinko)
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
      if (plinkoBoard !== null) {
        if (plinkoBoard.ok) {
          next[plinko[0]] = plinkoBoard.value.autoLoseBp / 100
        } else if (plinkoBoard.status === 401) {
          onExpired()
          return
        } else {
          setError('Không tải được % auto thua của Plinko.')
        }
      }
      const ownCc30: number[] = []
      if (cc30 === null) {
        // No version of the family runs on this portal.
      } else if (cc30.ok) {
        for (const game of cc30.value) {
          if (portal.ok && portal.value.includes(game.gameId)) {
            ownCc30.push(game.gameId)
            next[game.gameId] = game.autoLoseBp / 100
          }
        }
      } else if (cc30.status === 401) {
        onExpired()
        return
      } else {
        setError('Không tải được % auto thua của slot cc30.')
      }
      setServedCc30(ownCc30)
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
    const result = PLINKO[id]
      ? await api.setPlinkoAutoLose(id, n * 100)
      : SLOTS[id]
        ? await api.setSlotAutoLose(id, n * 100)
        : CC30_SLOTS[id]
          ? await api.setCc30SlotAutoLose(id, n * 100)
          : await api.setAutoLose(id, n)
    setBusy(null)
    if (result.ok) {
      setReload((x) => x + 1)
    } else if (result.status === 401) {
      onExpired()
    } else if (result.error === 'forbidden') {
      setError('Cần quyền Super Admin để đổi auto thua.')
    } else if (result.error === 'disabled') {
      setError('Auto thua của slot và của Plinko chỉ bật được khi đăng ký công khai đang đóng (chế độ lab); tắt (0%) thì lúc nào cũng được.')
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
            Slot cc30 (Ktek): như vậy, nhưng chỉ cho lượt <b>có tính tiền</b> — lượt miễn phí không bị rút lại.
            Plinko: % lần thả mà mọi bi chỉ rơi vào ô giữa hoặc ô 0.2×, nên lần thả đó chắc chắn trả về ít hơn tiền cược và không có
            vòng quay; lệnh đặt kết quả cho một người chơi được ưu tiên hơn.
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
                        <div className="nm">{GAMES[id] ?? SLOTS[id] ?? PLINKO[id] ?? (CC30_SLOTS[id] ? cc30SlotName(id) : `Game ${id}`)}</div>
                        <div className="id">
                          #{id}
                          {SLOTS[id] ? (BIG_SLOTS.includes(id) ? ' · Slot lớn (cả lượt miễn phí)' : ' · Mini Slot') : ''}
                          {PLINKO[id] ? ' · Plinko (bi chỉ rơi vào ô giữa và 0.2×)' : ''}
                          {CC30_SLOTS[id] ? ' · Slot cc30 (chỉ lượt có tính tiền)' : ''}
                        </div>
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
